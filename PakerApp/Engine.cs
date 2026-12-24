using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

partial class Engine(CancellationToken token)
{
    static string Tool(string path) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), path);
    public static bool Multi(string file) => Regex.IsMatch(file, @"(\.\d{3,}|\.part\d+\.rar)$", RegexOptions.IgnoreCase);
    public static bool Editable(string file) => !Multi(file) && new[] { ".rar", ".zip", ".7z" }.Contains(Path.GetExtension(file).ToLowerInvariant());
    public static string Name(string file) => Regex.Replace(Path.GetFileName(file), @"(?i)(\.part\d+)?\.(rar|zip|7z|exe|tar|arj|lzh|lha|uc2|ace)(\.\d+)?$", "");
    static bool IsRar(string file) => file.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);
    static void Check(bool ok, string msg) { if (!ok) throw new IOException(msg); }
    static string Require((int code, string log) result)
    {
        Check(result.code == 0, "Kod " + result.code + "\n" + result.log.Substring(Math.Max(0, result.log.Length - 1400)));
        return result.log;
    }
    public string Test(string file)
    {
        workload = 0;
        if (NativeKey(file) != "") return Legacy(file, "t");
        return Require(Run(false, Path.GetDirectoryName(file), "t", "-bso0", "--", file));
    }
    public string[] List(string file) => Inspect(file).Select(x => x.Path).ToArray();
    public Action<string> Warning;
    sealed class Work : IDisposable
    {
        public readonly string Dir;
        readonly Action<string> warn;
        public Work(string target, Action<string> warning)
        {
            warn = warning;
            Dir = Path.Combine(Path.GetDirectoryName(target), ".paker-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
        }
        public void Dispose()
        {
            if (!Directory.Exists(Dir)) return;
            try { Directory.Delete(Dir, true); } catch (Exception e) { warn?.Invoke("Pozostał katalog roboczy " + Dir + " — " + e.Message); }
        }
    }
    void Pack(string file, string[] sources, int level, int volume)
    {
        bool r = IsRar(file);
        bool zip = file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var args = new List<string>();
        if (r)
        {
            args.AddRange(["-ep1", "-rr5p", "-m" + (level switch { 0 => 0, 1 => 1, 9 => 5, _ => 3 })]);
            if (Password != "")
            {
                Check(Password.All(c => c >= 32 && c <= 126), "Hasło RAR wymaga drukowalnych znaków ASCII. Dla polskich znaków wybierz 7z.");
                args.Add("-hp");
            }
        }
        else
        {
            args.Add(zip ? "-tzip" : "-t7z");
            args.Add("-mx=" + level);
            if (zip) Check(Password.All(c => c >= 32 && c <= 126), "Hasło ZIP wymaga drukowalnych znaków ASCII. Dla polskich znaków wybierz 7z.");
            if (Password != "") args.AddRange(["-p", zip ? "-mem=AES256" : "-mhe=on"]);
            if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) args.Add("-sfx7z.sfx");
        }
        if (volume > 0) args.Add("-v" + volume + "m");
        using var temp = new Work(file, Warning);
        string list = Path.Combine(temp.Dir, "files.txt");
        File.WriteAllLines(list, sources, new UTF8Encoding(false));
        args.Add(r ? "-scfl" : "-scsUTF-8");
        if (r) args.Add("--");
        args.Add(file);
        args.Add("@" + list);
        Require(Run(r, Path.GetDirectoryName(file), "a", args.ToArray()));
    }
    public string Create(string target, string[] sources, int level, int volume)
    {
        Check(sources.Length > 0, "Dodaj pliki lub foldery.");
        foreach (var s in sources)
            Check(!target.StartsWith(s.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase), "Zapisz archiwum poza pakowanym folderem.");
        Check(sources.Select(Path.GetFileName).Distinct(Names).Count() == sources.Length, "Źródła mają powtarzające się nazwy.");
        Check(!Path.Exists(target), "Wybierz nową nazwę archiwum.");
        workload = sources.Sum(Scan);
        Space(target, workload);
        using var work = new Work(target, Warning);
        var output = Path.Combine(work.Dir, Path.GetFileName(target));
        if (Custom != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) CustomPack(output, sources, level);
        else if (ProviderKey != "") ExternalPack(output, sources, level, volume);
        else Pack(output, sources, level, volume);
        var files = Directory.GetFiles(work.Dir).OrderBy(f => f.Length).ThenBy(f => f).ToArray();
        Check(files.Length > 0, "Nie utworzono archiwum.");
        Test(files[0]);
        if (Password != "")
        {
            var payload = Inspect(files[0]).Where(e => !e.Folder && e.Size > 0).ToArray();
            Check(payload.Length > 0 && payload.All(e => e.Locked), "Nie potwierdzono szyfrowania wszystkich plików.");
        }
        token.ThrowIfCancellationRequested();
        Publish(files, target);
        return Path.Combine(Path.GetDirectoryName(target), Path.GetFileName(files[0]));
    }
    public string Change(string file, string[] items, bool remove)
    {
        Check(Editable(file), "Edycja wymaga pojedynczego ZIP, 7z lub RAR.");
        Check(items.Length > 0, "Zaznacz elementy.");
        using var guard = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var timestamp = File.GetLastWriteTimeUtc(file);
        var before = Inspect(file);
        Check(!before.Any(x => x.Locked), "Zaszyfrowane archiwum wypakuj i utwórz ponownie.");
        var expected = before.Select(x => x.Path).ToHashSet(Names);
        if (remove)
        {
            var selected = items.ToHashSet(Names);
            var available = new HashSet<string>(expected, Names);
            foreach (var name in expected)
                for (var p = Path.GetDirectoryName(name); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p)) available.Add(p);
            Check(selected.IsSubsetOf(available), "Lista jest nieaktualna. Otwórz ponownie.");
            expected.RemoveWhere(name =>
            {
                for (string p = name; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
                    if (selected.Contains(p)) return true;
                return false;
            });
            Check(expected.Count > 0, "Nie można usunąć całej zawartości.");
        }
        else
        {
            Check(items.All(File.Exists) && items.Select(Path.GetFileName).Distinct(Names).Count() == items.Length, "Wybierz pliki o różnych nazwach.");
            expected.UnionWith(items.Select(Path.GetFileName));
        }
        Space(file, checked(guard.Length * 2 + (remove ? 0 : items.Sum(Scan))));
        Test(file);
        using var work = new Work(file, Warning);
        string copy = Path.Combine(work.Dir, Path.GetFileName(file));
        Copy(file, copy);
        if (remove)
        {
            string list = Path.Combine(work.Dir, Guid.NewGuid() + ".txt");
            File.WriteAllLines(list, before.Select(e => e.Path).Where(p => !expected.Contains(p)), new UTF8Encoding(false));
            bool rar = IsRar(file);
            Require(Run(rar, work.Dir, "d", rar ? "-scfl" : "-scsUTF-8", copy, "@" + list));
        }
        else Pack(copy, items, 3, 0);
        Check(File.Exists(copy) && expected.SetEquals(List(copy)), "Lista po edycji różni się od oczekiwanej. Zachowano oryginał.");
        Test(copy);
        Check(File.GetLastWriteTimeUtc(file) == timestamp, "Archiwum zostało zmienione podczas pracy. Otwórz je ponownie.");
        var backup = file + "." + Guid.NewGuid().ToString("N")[..8] + ".bak";
        token.ThrowIfCancellationRequested();
        guard.Dispose();
        File.Replace(copy, file, backup);
        return backup;
    }
    void Budget(Entry[] rows, string target)
    {
        workload = rows.Sum(e => e.Size);
        Check(workload <= Limit, "Archiwum przekracza ustawiony limit rozpakowania.");
        Space(target, workload);
    }
    public string Extract(string file, string target)
    {
        Check(!Path.Exists(target), "Folder docelowy już istnieje.");
        using var guard = File.OpenRead(file);
        var rows = Inspect(file);
        Budget(rows, target);
        using var work = new Work(target, Warning);
        Require(Run(false, work.Dir, "x", "-aos", "-bso0", "-o" + work.Dir, "--", file));
        Check(Scan(work.Dir) == rows.Sum(x => x.Size), "Rozmiar danych po rozpakowaniu jest niezgodny.");
        foreach (var e in rows)
        {
            string path = Path.Combine(work.Dir, e.Path);
            Check(e.Folder ? Directory.Exists(path) : File.Exists(path) && new FileInfo(path).Length == e.Size, "Brak lub błędny rozmiar: " + e.Path);
        }
        token.ThrowIfCancellationRequested();
        Directory.Move(work.Dir, target);
        return "";
    }
    public string ConvertArchive(string file, string target)
    {
        using var work = new Work(target, Warning);
        var dir = Path.Combine(work.Dir, "data");
        Check(Password != "" || !Inspect(file).Any(e => e.Locked), "Podaj hasło do zaszyfrowanego archiwum.");
        Extract(file, dir);
        return Create(target, Directory.GetFileSystemEntries(dir), 5, 0);
    }
    public string Report = "";
    public string Repair(string file, string target)
    {
        using var work = new Work(target, Warning);
        Check(!Path.Exists(target), "Wybierz nową nazwę.");
        if (IsRar(file) && !Multi(file))
        {
            var input = Path.Combine(work.Dir, "input.rar");
            Space(target, checked(new FileInfo(file).Length * 2));
            Copy(file, input);
            var result = Run(true, work.Dir, "r", "input.rar");
            var fixedFile = Directory.GetFiles(work.Dir, "*.input.rar").FirstOrDefault();
            if (fixedFile == null) { Require(result); throw new IOException("RAR nie odtworzył archiwum."); }
            Test(fixedFile);
            Report = "Po naprawie RAR sprawdzono poniższe wpisy. Porównaj je z oryginalnym spisem.\n" + string.Join("\n", List(fixedFile));
            File.Move(fixedFile, target);
            return "Naprawiono i przetestowano kopię RAR.";
        }
        using var guard = File.OpenRead(file);
        var rows = Inspect(file);
        Budget(rows, target);
        var data = Directory.CreateDirectory(Path.Combine(work.Dir, "data")).FullName;
        var report = new StringBuilder();
        int bad = 0, good = 0;
        foreach (var row in rows.Where(e => !e.Folder))
        {
            token.ThrowIfCancellationRequested();
            using var stage = new Work(data, Warning);
            var result = Run(false, stage.Dir, "x", "-spd", "-bso0", "-o" + stage.Dir, "--", file, row.Path);
            string src = Path.Combine(stage.Dir, row.Path), dest = Path.Combine(data, row.Path);
            if (result.code == 0 && File.Exists(src) && new FileInfo(src).Length == row.Size && Scan(stage.Dir) == row.Size)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Move(src, dest);
                report.AppendLine("OK   " + row.Path);
                good++;
            }
            else
            {
                bad++;
                report.AppendLine((File.Exists(src) ? "USZKODZONY   " : "BRAK   ") + row.Path + "   " + result.log[..Math.Min(result.log.Length, 300)]);
            }
        }
        Report = report.ToString();
        Check(good > 0, "Nie odzyskano żadnego pliku. Sprawdź hasło i raport.");
        Create(target, Directory.GetFileSystemEntries(data), 3, 0);
        return (bad > 0 ? "Odzysk częściowy" : "Odzysk zakończony") + $" • poprawne {good} • pominięte {bad}";
    }
}




