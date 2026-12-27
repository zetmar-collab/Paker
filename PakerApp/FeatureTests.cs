using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// Testy funkcji dodanych w wersji 2.4.
static class FeatureTests
{
    public static int Run(string root, StringBuilder log)
    {
        int errors = 0;
        string dir = Directory.CreateDirectory(Path.Combine(root, "features")).FullName;
        string P(string name) => Path.Combine(dir, name);
        void Case(string name, Action action)
        {
            try { action(); log.AppendLine(name + " OK"); } catch (Exception e) { log.AppendLine("BŁĄD " + name + " — " + e.Message.Split('\n')[0]); errors++; }
        }
        void Assert(bool ok) { if (!ok) throw new Exception("Asercja niespełniona."); }
        void Block(Action a) { try { a(); } catch (IOException) { return; } throw new Exception("Brak blokady."); }

        var x = new Engine(default);
        var data = Directory.CreateDirectory(P("data")).FullName;
        File.WriteAllText(Path.Combine(data, "a.txt"), "a");
        File.WriteAllText(Path.Combine(data, "b.tmp"), "bb");
        Directory.CreateDirectory(Path.Combine(data, "docs"));
        File.WriteAllText(Path.Combine(data, "docs", "c.txt"), "ccc");
        File.WriteAllText(Path.Combine(data, "docs", "[x] d.txt"), "d");
        Directory.CreateDirectory(Path.Combine(data, "node_modules", "m"));
        File.WriteAllText(Path.Combine(data, "node_modules", "m", "e.js"), "e");

        Case("Wypakowanie wybranych elementów", () =>
        {
            foreach (var ext in new[] { "zip", "7z", "rar" })
            {
                var f = x.Create(P("sel." + ext), [data], 1, 0);
                x.Extract(f, P("sel-" + ext), [@"data\docs"]);
                var got = Directory.GetFiles(P("sel-" + ext), "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n).ToArray();
                Assert(got.SequenceEqual(["[x] d.txt", "c.txt"]));
            }
            Block(() => x.Extract(P("sel.zip"), P("none"), ["brak.txt"]));
        });
        foreach (var ext in new[] { "zip", "7z", "rar", "tar", "arj" }.Take(3))
            Case("Wykluczenia " + ext, () =>
            {
                var e = new Engine(default) { Exclude = Engine.ParseExclude("node_modules; *.tmp") };
                var list = e.List(e.Create(P("ex." + ext), [data], 1, 0));
                Assert(list.Contains(@"data\docs\c.txt") && !list.Any(n => n.Contains("node_modules") || n.EndsWith(".tmp")));
            });
        Case("Wykluczenia w profilu TAR", () =>
        {
            var e = new Engine(default) { Exclude = Engine.ParseExclude("*.tmp"), ProviderKey = "tar.exe", Tools = Catalog.Scan(new Preferences()) };
            var list = e.List(e.Create(P("ex.tar"), [data], 1, 0));
            Assert(list.Contains(@"data\a.txt") && !list.Any(n => n.EndsWith(".tmp")));
        });
        Case("Niedozwolone wzorce wykluczeń", () =>
        {
            Assert(Engine.ParseExclude("  ").Length == 0);
            Block(() => Engine.ParseExclude(@"a\b"));
        });
        Case("Anulowanie w trakcie pakowania", () =>
        {
            using var stop = new CancellationTokenSource();
            var e = new Engine(stop.Token) { Progress = (_, _, _, _) => stop.Cancel() };
            try { e.Create(P("mid.7z"), [data], 5, 0); throw new Exception("Nie anulowano."); }
            catch (OperationCanceledException) { Assert(!File.Exists(P("mid.7z")) && Directory.GetDirectories(dir, ".paker-*").Length == 0); }
        });
        Case("Odzysk zdrowego archiwum", () =>
        {
            var f = x.Create(P("healthy.7z"), [data], 1, 0);
            Assert(x.Repair(f, P("healthy-fixed.7z")).Contains("zakończony") && x.List(P("healthy-fixed.7z")).Contains(@"data\docs\c.txt"));
        });
        Case("Konwersja bez szyfrowania wyniku", () =>
        {
            var secret = new Engine(default) { Password = "abc-123" };
            var f = secret.Create(P("locked.7z"), [data], 1, 0);
            var plain = secret.ConvertArchive(f, P("unlocked.zip"), false);
            Assert(x.Inspect(plain).All(r => !r.Locked) && secret.Password == "abc-123");
        });
        Case("Znacznik z internetu po konwersji, naprawie i zewnętrznym wypakowaniu", () =>
        {
            var f = x.Create(P("zone.zip"), [data], 1, 0);
            File.WriteAllText(f + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
            Assert(File.Exists(x.ConvertArchive(f, P("zone-conv.7z")) + ":Zone.Identifier"));
            x.Repair(f, P("zone-fixed.zip"));
            Assert(File.Exists(P("zone-fixed.zip:Zone.Identifier")));
            var loose = Directory.CreateDirectory(P("loose")).FullName;
            File.WriteAllText(Path.Combine(loose, "x.exe"), "x");
            Engine.PropagateZone(f, loose);
            Assert(File.Exists(Path.Combine(loose, "x.exe:Zone.Identifier")));
        });
        Case("Strumień nie zapełnia dysku", () =>
        {
            var f = P("space.txt.gz");
            using (var gz = new System.IO.Compression.GZipStream(File.Create(f), System.IO.Compression.CompressionLevel.Fastest)) gz.Write("abc"u8);
            Block(() => new Engine(default) { Reserve = long.MaxValue / 2 }.Extract(f, P("no-space")));
            Assert(!Path.Exists(P("no-space")));
        });
        Case("Podgląd nie otworzy innego pliku niż wybrany", () =>
        {
            var f = P("evil.exe.gz");
            using (var gz = new System.IO.Compression.GZipStream(File.Create(f), System.IO.Compression.CompressionLevel.Fastest)) gz.Write("MZ"u8);
            // archiwum podmienione po odczytaniu spisu: wybrano a.txt, a w środku jest program
            Block(() => x.Extract(f, P("swapped"), ["a.txt"]));
            x.Extract(f, P("same"), ["evil.exe"]);
            Block(() => Extras.PreviewFile(P("same"), "evil.exe"));
            Block(() => Extras.PreviewFile(P("same"), "a.txt"));
            File.WriteAllText(Path.Combine(P("same"), "ok.txt"), "ok");
            Assert(Extras.PreviewFile(P("same"), "ok.txt") == Path.Combine(P("same"), "ok.txt"));
        });
        Case("Sumy SHA-256", () =>
        {
            File.WriteAllText(P("abc.txt"), "abc");
            const string hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            Assert(Extras.Sha256(P("abc.txt")) == hash);
            Extras.WriteChecksum(P("abc.txt"));
            Assert(File.ReadAllText(P("abc.txt.sha256")).Trim() == hash + " *abc.txt");
        });
        Case("Generator haseł", () =>
        {
            var a = Extras.NewPassword();
            Assert(a.Length == 20 && a != Extras.NewPassword() && a.All(c => c > 32 && c < 127));
        });
        Case("Podgląd tylko bezpiecznych typów", () =>
        {
            Assert(Extras.SafeToPreview("a.TXT") && Extras.SafeToPreview("b.pdf") && Extras.SafeToPreview("c.jpg"));
            Assert(!new[] { "a.exe", "a.cmd", "a.js", "a.lnk", "a.html", "a.svg", "a.docm", "a", "a.txt.scr" }.Any(Extras.SafeToPreview));
        });
        Case("Porównywanie wersji", () =>
        {
            Assert(Extras.Newer(new Version(2, 4, 0), "v2.5.0") && !Extras.Newer(new Version(2, 4, 0), "v2.4.0") && !Extras.Newer(new Version(2, 4, 0), "bzdura"));
        });
        Case("Starsze ustawienia i dodatkowe zadania", () =>
        {
            var p = System.Text.Json.JsonSerializer.Deserialize<Preferences>("{\"At\":\"07:30\",\"Source\":\"C:\\\\x\"}");
            Assert(p.At == "07:30" && p.Source == @"C:\x" && p.Jobs.Count == 0 && p.FindJob("") == p);
            p.Jobs.Add(new BackupJob { Id = "ab12", Label = "Zdjęcia", Keep = 3 });
            var again = System.Text.Json.JsonSerializer.Deserialize<Preferences>(System.Text.Json.JsonSerializer.Serialize(p));
            Assert(again.FindJob("ab12").Label == "Zdjęcia" && again.FindJob("ab12").Keep == 3 && again.FindJob("nie") == null);
        });
        Case("Hasło zadania chronione przez Windows", () =>
        {
            var job = new BackupJob();
            job.SetPassword("żółw-123");
            Assert(job.ProtectedPassword != "" && !job.ProtectedPassword.Contains("123") && job.GetPassword() == "żółw-123");
            job.SetPassword("");
            Assert(job.ProtectedPassword == "" && job.GetPassword() == "");
        });
        Case("Zadanie harmonogramu dla dodatkowej kopii", () =>
        {
            var job = new BackupJob { Id = "ab12" };
            dynamic definition = job.Definition((object)Preferences.Scheduler(), DateTime.Now);
            string xml = definition.XmlText;
            Assert(xml.Contains("--backup ab12") && BackupJob.TaskName("S-1", "ab12") == "Paker-S-1-ab12" && BackupJob.TaskName("S-1", "") == "Paker-S-1");
        });
        Case("Odświeżanie istniejącego zadania harmonogramu", () =>
        {
            string me = P("moj.exe"), other = P("inny.exe");
            File.WriteAllText(me, ""); File.WriteAllText(other, "");
            Assert(Integration.NeedsRefresh(me, false, me));                 // zadanie ze starszej wersji
            Assert(Integration.NeedsRefresh(P("usuniety.exe"), true, me));   // program przeniesiony
            Assert(!Integration.NeedsRefresh(me, true, me));
            Assert(!Integration.NeedsRefresh(other, false, me));             // należy do innej, istniejącej kopii programu
            Assert(!Integration.NeedsRefresh(null, false, me));              // brak zadania
        });
        Case("Retencja usuwa tylko własne starsze kopie", () =>
        {
            var dest = Directory.CreateDirectory(P("keep")).FullName;
            foreach (var n in new[] { "data-20260101-000000.7z", "data-20260102-000000.7z", "data-20260103-000000.7z", "data-reczna.7z", "inne-20260101-000000.7z", "data-20260101-000000.zip" })
                File.WriteAllText(Path.Combine(dest, n), n);
            BackupJob.Prune(dest, "data", 0);
            Assert(Directory.GetFiles(dest).Length == 6);
            BackupJob.Prune(dest, "data", 2);
            Assert(!File.Exists(Path.Combine(dest, "data-20260101-000000.7z")) && Directory.GetFiles(dest).Length == 5);
        });
        Case("Kopia zapisuje status, szyfruje i pomija wykluczone", () =>
        {
            var dest = Directory.CreateDirectory(P("jobs")).FullName;
            var p = new Preferences();
            var job = new BackupJob { Id = "j1", Source = data, Destination = dest, Exclude = "node_modules", Keep = 1 };
            job.SetPassword("tajne-hasło");
            p.Jobs.Add(job);
            p.Save();
            Assert(Preferences.Load().RunBackup("j1"));
            var made = Directory.GetFiles(dest, "*.7z").Single();
            var e = new Engine(default) { Password = "tajne-hasło" };
            Assert(e.Inspect(made).Where(r => !r.Folder).All(r => r.Locked) && !e.List(made).Any(n => n.Contains("node_modules")));
            var status = BackupStatus.Read("j1");
            Assert(status.Ok && status.LastSuccess != null);
            job.Source = P("nie-ma");
            p.Save();
            Assert(!Preferences.Load().RunBackup("j1"));
            var failed = BackupStatus.Read("j1");
            Assert(!failed.Ok && failed.LastSuccess == status.LastSuccess && failed.Message != "");
            Assert(!Preferences.Load().RunBackup("nie-ma"));
        });
        Case("Uszkodzone ustawienia zostają zachowane", () =>
        {
            File.WriteAllText(Path.Combine(Preferences.Home, "settings.json"), "{to nie json");
            Assert(Preferences.Load().At == "18:00");
            Assert(Directory.GetFiles(Preferences.Home, "settings.json.broken-*").Any(f => File.ReadAllText(f) == "{to nie json"));
        });
        Case("Historia ma ograniczony rozmiar", () =>
        {
            File.WriteAllText(Preferences.Log, new string('x', 2_000_000) + "\n");
            Preferences.Record("ostatni");
            Assert(new FileInfo(Preferences.Log).Length < 1_100_000 && File.ReadAllText(Preferences.Log).Contains("ostatni"));
        });
        Case("Menu Eksploratora i usuwanie rejestracji", () =>
        {
            string sandbox = @"Software\Paker\Tests-" + Guid.NewGuid().ToString("N");
            try
            {
                using var scope = Registry.CurrentUser.CreateSubKey(sandbox);
                string exe = P("Paker.exe");
                Preferences.Shell(true, scope, exe);
                using (var here = scope.OpenSubKey(Associations.Classes + @"SystemFileAssociations\.zip\shell\Paker.Here\command"))
                    Assert((string)here.GetValue("") == "\"" + exe + "\" --here \"%1\"");
                using (var pack = scope.OpenSubKey(Associations.Classes + @"*\shell\Paker.Archive"))
                    Assert((string)pack.GetValue("MultiSelectModel") == "Player");
                Associations.Write(scope, exe);
                Preferences.Shell(false, scope, exe);
                Associations.Remove(scope, exe);
                Assert(scope.OpenSubKey(Associations.Classes + @"SystemFileAssociations\.zip\shell\Paker.Here") == null);
                Assert(scope.OpenSubKey(Associations.Classes + "Paker.Archive.zip") == null && scope.OpenSubKey(Associations.Capabilities) == null);
                using var apps = scope.OpenSubKey(Associations.Registered);
                Assert(apps.GetValue("Paker") == null);
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(sandbox, false); }
        });
        Case("Jedna instancja przekazuje pliki", () =>
        {
            string name = "Paker-test-" + Guid.NewGuid().ToString("N");
            var got = new List<string>();
            using var signal = new ManualResetEventSlim();
            using var first = SingleInstance.Claim(name);
            Assert(first != null && SingleInstance.Claim(name) == null);
            first.Listen(message => { got.Add(message); signal.Set(); });
            Assert(SingleInstance.Send(name, "--pack|C:\\a ż.txt"));
            Assert(signal.Wait(5000) && got.Single() == "--pack|C:\\a ż.txt");
        });
        return errors;
    }
}
