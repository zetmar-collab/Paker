using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
static class Regression
{
    public static int Run(string root, string extra, string folder, StringBuilder log)
    {
        int errors = 0;
        string P(string name) => Path.Combine(root, name);
        void Case(string name, Action action)
        {
            try { action(); log.AppendLine(name + " OK"); } catch (Exception e) { log.AppendLine(name + " " + e); errors++; }
        }
        void Assert(bool ok) { if (!ok) throw new Exception("Test nie powiódł się."); }
        void Block(Action a) { try { a(); } catch (IOException) { return; } throw new Exception("Brak blokady."); }
        var x = new Engine(default);
        var now = new DateTime(2028, 2, 1, 18, 30, 0);
        void CheckPlan(Preferences plan, DateTime first, string pattern)
        {
            Assert(plan.Next(now) == first);
            dynamic definition = plan.Definition((object)Preferences.Scheduler(), now);
            string xml = definition.XmlText;
            Assert(xml.Contains(pattern) && xml.Contains(first.ToString("yyyy-MM-dd'T'HH:mm:ss")) && xml.Contains("--backup"));
        }
        Case("Harmonogram dzienny ze starszych ustawień", () =>
        {
            var old = System.Text.Json.JsonSerializer.Deserialize<Preferences>("{\"At\":\"18:00\"}");
            CheckPlan(old, new DateTime(2028, 2, 2, 18, 0, 0), "ScheduleByDay");
        });
        Case("Kopia co tydzień", () =>
        {
            var p = new Preferences { Frequency = BackupMode.Weekly, Weekday = DayOfWeek.Sunday };
            CheckPlan(p, new DateTime(2028, 2, 6, 18, 0, 0), "<Sunday");
            p.Weekday = now.DayOfWeek;
            Assert(p.Next(now) == now.Date.AddDays(7).AddHours(18));
        });
        Case("Kopia co miesiąc i ostatni dzień lutego", () =>
        {
            var p = new Preferences { Frequency = BackupMode.Monthly, MonthDay = 31 };
            CheckPlan(p, new DateTime(2028, 3, 31, 18, 0, 0), "<Day>31</Day>");
            p.MonthDay = 0;
            CheckPlan(p, new DateTime(2028, 2, 29, 18, 0, 0), "<Day>Last</Day>");
        });
        Case("Jednorazowa kopia i odrzucenie minionej daty", () =>
        {
            var p = new Preferences { Frequency = BackupMode.Once, OnceDate = now.Date.AddDays(5) };
            CheckPlan(p, new DateTime(2028, 2, 6, 18, 0, 0), "TimeTrigger");
            Block(() => p.Next(now.AddDays(6)));
            p.OnceDate = null;
            Block(() => p.Next(now));
            Block(() => new Preferences { At = "25:09" }.Next(now));
        });
        Case("Rejestracja i zachowanie dotychczasowych skojarzeń", () =>
        {
            string sandbox = @"Software\Paker\Tests-" + Guid.NewGuid().ToString("N");
            var user = Microsoft.Win32.Registry.CurrentUser;
            try
            {
                using var scope = user.CreateSubKey(sandbox);
                using var zip = scope.CreateSubKey(Associations.Classes + ".zip");
                zip.SetValue("", "Other.Zip");
                string path = P(@"Aplikacja z odstępem\Paker.exe");
                Associations.Write(scope, P("Paker.exe"));
                Associations.Write(scope, path);
                Assert((string)zip.GetValue("") == "Other.Zip");
                using var apps = scope.OpenSubKey(Associations.Registered);
                using var formats = scope.OpenSubKey((string)apps.GetValue("Paker") + @"\FileAssociations");
                Assert(formats.ValueCount == 12 && formats.GetValue(".exe") == null);
                foreach (string ext in Associations.Extensions)
                {
                    string id = (string)formats.GetValue(ext);
                    using var command = scope.OpenSubKey(Associations.Classes + id + @"\shell\open\command");
                    Assert((string)command.GetValue("") == "\"" + path + "\" --open \"%1\"");
                    using var choices = scope.OpenSubKey(Associations.Classes + ext + @"\OpenWithProgids");
                    Assert(choices.GetValueNames().Contains(id));
                }
            }
            finally { user.DeleteSubKeyTree(sandbox, false); }
        });
        Case("Konflikt nazw i usuwanie", () =>
        {
            using (var z = ZipFile.Open(P("duplicate.zip"), ZipArchiveMode.Create)) { z.CreateEntry("a.txt"); z.CreateEntry("A.txt"); }
            Block(() => x.Extract(P("duplicate.zip"), P("ambiguous")));
            Block(() => x.Change(P("duplicate.zip"), ["a.txt"], true));
            Assert(!Path.Exists(P("ambiguous")));
        });
        Case("Ostatni wpis i limit", () =>
        {
            var archive = x.Create(P("last.zip"), [extra], 5, 0);
            Block(() => x.Change(archive, ["drugi.txt"], true));
            Block(() => new Engine(default) { Limit = 1 }.Extract(archive, P("limit")));
            Assert(x.List(archive).Length == 1);
        });
        Case("Konflikt drugiej części", () =>
        {
            Directory.CreateDirectory(P("set.zip.002"));
            Block(() => x.Create(P("set.zip"), [folder], 1, 1));
            Assert(!File.Exists(P("set.zip.001")));
        });
        Case("Uszkodzony CRC", () =>
        {
            using (var z = ZipFile.Open(P("crc.zip"), ZipArchiveMode.Create))
            {
                using (var data = z.CreateEntry("bad.txt", CompressionLevel.NoCompression).Open()) data.Write("abcdef"u8);
                z.CreateEntryFromFile(extra, "ok.txt");
            }
            var b = File.ReadAllBytes(P("crc.zip"));
            b[b.AsSpan().IndexOf("abcdef"u8)] ^= 1;
            File.WriteAllBytes(P("crc.zip"), b);
            x.Repair(P("crc.zip"), P("good.zip"));
            Assert(x.List(P("good.zip")).SequenceEqual(["ok.txt"]) && x.Report.Contains("bad.txt"));
        });
        foreach (var ext in new[] { "zip", "7z", "rar", "exe" }) Case("Hasło " + ext, () =>
        {
            var e = new Engine(default) { Password = ext is "rar" or "zip" ? "example-2026" : "róża-2026" };
            string f = e.Create(P("secret." + ext), [extra], 5, 0);
            e.Extract(f, P("plain-" + ext));
            Assert(File.ReadAllText(P("plain-" + ext + "\\drugi.txt")) == "abcd");
            Block(() => x.Test(f));
        });
        Case("Konwersja", () => Assert(x.List(x.ConvertArchive(P("last.zip"), P("converted.7z"))).Contains("drugi.txt")));
        Case("Edycja folderu i przywracanie kopii", () =>
        {
            using (var z = ZipFile.Open(P("tree.zip"), ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(extra, "Dane/a.txt");
                z.CreateEntryFromFile(extra, "Dane/b.txt");
                z.CreateEntryFromFile(extra, "keep.txt");
            }
            var backup = x.Change(P("tree.zip"), ["Dane"], true);
            Assert(x.List(P("tree.zip")).SequenceEqual(["keep.txt"]));
            File.Copy(backup, P("restored.zip"));
            Assert(x.List(P("restored.zip")).Length == 3);
        });
        Case("Brak woluminu", () =>
        {
            var f = x.Create(P("missing.7z"), [folder], 1, 1);
            File.Move(P("missing.7z.002"), P("spare"));
            Block(() => x.Test(f));
        });
        Case("Ścieżki i limit miejsca", () =>
        {
            Block(() => Engine.Validate([new Entry("..\\a.txt", 0, "", false, false, "")]));
            Block(() => Engine.Validate([new Entry("CON", 0, "", false, false, "")]));
            Block(() => x.Create(Path.Combine(folder, "recursive.zip"), [folder], 1, 0));
        });
        Case("Blokada równoczesnej zmiany", () =>
        {
            using var busy = File.Open(P("tree.zip"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Block(() => x.Change(P("tree.zip"), [extra], false));
        });
        Case("Kreator EXE", () =>
        {
            var e = new Engine(default) { Custom = new("Archiwum", "Opis", "Zdjęcia", "") };
            Assert(e.List(e.Create(P("custom.exe"), [extra, folder], 5, 0)).Contains("drugi.txt"));
        });
        Case("Kopia na żądanie", () =>
        {
            var p = new Preferences { Source = folder, Destination = root };
            Assert(x.List(p.Backup(default)).Contains(@"żółć\plik ę.bin"));
        });
        Case("Anulowanie", () =>
        {
            try { new Engine(new CancellationToken(true)).Create(P("cancel.zip"), [extra], 1, 0); throw new Exception(); }
            catch (OperationCanceledException) { Assert(!File.Exists(P("cancel.zip"))); }
        });
        var local = Catalog.Scan(new Preferences());
        Case("Wykrywanie programów Windows", () =>
        {
            Assert(local.ContainsKey("7z.exe") && local.ContainsKey("Rar.exe"));
            Assert(!Catalog.Compatible(extra));
            Assert(Catalog.New().Select(p => p.Exe).Distinct().Count() == 12);
        });
        foreach (var key in new[] { "tar.exe", "7zG.exe" }) Case("Profil " + key, () =>
        {
            var e = new Engine(default) { Tools = local, ProviderKey = key };
            string result = e.Create(P(key == "tar.exe" ? "external.tar" : "external.7z"), [extra, folder], 5, 0);
            e.Extract(result, P("out-" + key));
            Assert(File.ReadAllBytes(Path.Combine(folder, "plik ę.bin")).SequenceEqual(
                File.ReadAllBytes(Path.Combine(P("out-" + key), "żółć", "plik ę.bin"))));
        });
        Case("Brak pakera", () =>
        {
            var e = new Engine(default) { ProviderKey = "arj32.exe" };
            Block(() => e.Create(P("absent.arj"), [extra], 5, 0));
            Assert(!File.Exists(P("absent.arj")));
        });
        errors += BugTests.Run(root, log);
        return errors;
    }
}

