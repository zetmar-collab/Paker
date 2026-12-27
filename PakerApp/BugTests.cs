using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

// Testy regresyjne błędów z audytu (uruchamiane przez Paker.exe --selftest).
static class BugTests
{
    public static int Run(string root, StringBuilder log)
    {
        int errors = 0;
        string dir = Directory.CreateDirectory(Path.Combine(root, "bugs")).FullName;
        string P(string name) => Path.Combine(dir, name);
        void Case(string name, Action action)
        {
            try { action(); log.AppendLine(name + " OK"); } catch (Exception e) { log.AppendLine("BŁĄD " + name + " — " + e.Message.Split('\n')[0]); errors++; }
        }
        void Assert(bool ok) { if (!ok) throw new Exception("Asercja niespełniona."); }
        var x = new Engine(default);
        var text = P("a.txt");
        File.WriteAllText(text, "abcd");
        string Seven(params string[] args)
        {
            var si = new System.Diagnostics.ProcessStartInfo(x.Seven) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir, RedirectStandardOutput = true };
            foreach (var a in args) si.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(si);
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return output;
        }
        Case("Znacznik pobrania z internetu po wypakowaniu", () =>
        {
            using (var z = ZipFile.Open(P("net.zip"), ZipArchiveMode.Create)) z.CreateEntryFromFile(text, "setup.cmd");
            File.WriteAllText(P("net.zip:Zone.Identifier"), "[ZoneTransfer]\r\nZoneId=3\r\n");
            x.Extract(P("net.zip"), P("motw"));
            Assert(File.Exists(P(@"motw\setup.cmd:Zone.Identifier")));
        });
        Case("Plik otwarty do zapisu nie przerywa pakowania", () =>
        {
            var live = Directory.CreateDirectory(P("live")).FullName;
            File.WriteAllText(Path.Combine(live, "ok.txt"), "ok");
            using var busy = new FileStream(Path.Combine(live, "open.log"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            busy.Write(new byte[10]);
            busy.Flush();
            foreach (var ext in new[] { "7z", "zip", "rar" })
                Assert(x.List(x.Create(P("live." + ext), [live], 5, 0)).Contains(@"live\open.log"));
        });
        Case("TAR z wpisami ./", () =>
        {
            var content = Directory.CreateDirectory(P("dot")).FullName;
            File.WriteAllText(Path.Combine(content, "b.txt"), "b");
            var si = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe")) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-cf", P("dot.tar"), "-C", content, "." }) si.ArgumentList.Add(a);
            using (var p = System.Diagnostics.Process.Start(si)) p.WaitForExit();
            Assert(x.List(P("dot.tar")).SequenceEqual(["b.txt"]));
            x.Extract(P("dot.tar"), P("dot-out"));
            Assert(File.ReadAllText(P(@"dot-out\b.txt")) == "b");
        });
        foreach (var (type, ext) in new[] { ("gzip", "gz"), ("bzip2", "bz2"), ("xz", "xz") })
            Case("Wypakowanie ." + ext, () =>
            {
                Seven("a", "-t" + type, P("one.txt." + ext), text);
                x.Extract(P("one.txt." + ext), P("out-" + ext));
                Assert(Directory.GetFiles(P("out-" + ext)).Select(File.ReadAllText).SequenceEqual(["abcd"]));
            });
        Case("Wypakowanie tar.gz i tar.xz jednym krokiem", () =>
        {
            Seven("a", "-ttar", P("pack.tar"), text);
            foreach (var (type, name) in new[] { ("gzip", "pack.tar.gz"), ("xz", "pack.txz") })
            {
                Seven("a", "-t" + type, P(name), P("pack.tar"));
                Assert(x.List(P(name)).SequenceEqual(["a.txt"]));
                x.Extract(P(name), P("u-" + type));
                Assert(File.ReadAllText(P("u-" + type + @"\a.txt")) == "abcd");
            }
        });
        Case("Limit dla formatów strumieniowych", () =>
        {
            File.WriteAllBytes(P("big.bin"), new byte[3000000]);
            Seven("a", "-tbzip2", P("big.bin.bz2"), P("big.bin"));
            try { new Engine(default) { Limit = 1000 }.Extract(P("big.bin.bz2"), P("bomb")); throw new Exception("Brak blokady."); }
            catch (IOException) { }
            Assert(!Path.Exists(P("bomb")));
        });
        Case("Hasło i same puste pliki", () =>
        {
            File.WriteAllText(P("empty.txt"), "");
            new Engine(default) { Password = "abc-123" }.Create(P("empty.7z"), [P("empty.txt")], 5, 0);
        });
        Case("Harmonogram nadrabia pominięty termin", () =>
        {
            dynamic definition = new Preferences().Definition((object)Preferences.Scheduler(), DateTime.Now);
            string xml = definition.XmlText;
            Assert(xml.Contains("<StartWhenAvailable>true</StartWhenAvailable>"));
        });
        Case("Stare zestawy części nie są edytowalne", () =>
        {
            File.WriteAllText(P("old.zip"), ""); File.WriteAllText(P("old.z01"), "");
            File.WriteAllText(P("vol.rar"), ""); File.WriteAllText(P("vol.r00"), "");
            Assert(!Engine.Editable(P("old.zip")) && !Engine.Editable(P("vol.rar")) && Engine.Editable(P("single.zip")));
        });
        Case("Dowiązanie katalogu w źródle jest odrzucane", () =>
        {
            var src = Directory.CreateDirectory(P("linked")).FullName;
            var outside = Directory.CreateDirectory(P("outside")).FullName;
            var si = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "/c", "mklink", "/J", Path.Combine(src, "j"), outside }) si.ArgumentList.Add(a);
            using (var p = System.Diagnostics.Process.Start(si)) p.WaitForExit();
            try
            {
                Assert(Directory.Exists(Path.Combine(src, "j")));
                try { x.Create(P("linked.7z"), [src], 1, 0); throw new Exception("Brak blokady."); } catch (IOException) { }
            }
            finally { Directory.Delete(Path.Combine(src, "j")); }
        });
        Case("Domyślna nazwa folderu z kropką", () =>
        {
            var v2 = Directory.CreateDirectory(P("projekt.v2")).FullName;
            Assert(Engine.SuggestName(v2) == "projekt.v2" && Engine.SuggestName(text) == "a");
        });
        return errors;
    }
}
