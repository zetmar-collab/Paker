using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Collections.Generic;
using System.Security.Principal;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

partial class Preferences : BackupJob
{
    internal static string HomeOverride; // testy nie dotykają ustawień użytkownika
    internal static string Home => HomeOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Paker");
    static string Config => Path.Combine(Home, "settings.json");
    public static string Log => Path.Combine(Home, "history.log");
    public static string Damaged { get; private set; } // kopia uszkodzonych ustawień, jeśli powstała
    public string Seven { get; set; } = Find("7-Zip", "7z.exe");
    public string Rar { get; set; } = Find("WinRAR", "Rar.exe");
    public Dictionary<string, string> Tools { get; set; } = new();
    public int Limit { get; set; } = 100;
    public bool Dark { get; set; }
    public List<BackupJob> Jobs { get; set; } = new();
    public BackupJob FindJob(string id) => id == "" ? this : Jobs.FirstOrDefault(j => j.Id == id);
    static string Find(string product, string exe)
    {
        string[] paths = [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        var options = paths.Select(d => Path.Combine(d, product, exe));
        return options.FirstOrDefault(File.Exists) ?? options.First();
    }
    public static Preferences Load()
    {
        try
        {
            if (!File.Exists(Config)) return new();
            var loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Config)) ?? new();
            loaded.Tools ??= new();
            loaded.Jobs ??= new();
            return loaded;
        }
        catch (JsonException e)
        {
            try
            {
                Damaged = Config + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                File.Copy(Config, Damaged);
            }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { Damaged = null; }
            Record("Uszkodzone ustawienia: " + e.Message);
            return new();
        }
        catch (Exception e) { Record(e.Message); return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Home);
        string temp = Config + "." + Guid.NewGuid();
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, Config, true);
    }
    public static void Record(string msg)
    {
        try
        {
            Directory.CreateDirectory(Home);
            var info = new FileInfo(Log);
            if (info.Exists && info.Length > 1_000_000)
            {
                var old = File.ReadAllText(Log);
                File.WriteAllText(Log, old[Math.Max(0, old.Length - 500_000)..]);
            }
            File.AppendAllText(Log, $"{DateTime.Now:g}  {msg}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public Engine Build(CancellationToken token) => new(token) { Tools = new(Tools), Limit = (long)Limit << 30, Seven = Seven, Rar = Rar, Warning = Record };
    public string Backup(CancellationToken token, BackupJob job = null, Engine engine = null)
    {
        job ??= this;
        if (!Directory.Exists(job.Source) || !Directory.Exists(job.Destination)) throw new IOException("Sprawdź foldery kopii.");
        string name = BackupName(job.Source);
        engine ??= Build(token);
        engine.Password = job.GetPassword();
        engine.Exclude = Engine.ParseExclude(job.Exclude);
        var result = engine.Create(Path.Combine(job.Destination, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.7z"), [job.Source], 5, 0);
        try { Prune(job.Destination, name, job.Keep); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Record("Nie usunięto starych kopii: " + e.Message); }
        return result;
    }
    public static string BackupName(string source)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        return name == "" ? "Kopia" : name;
    }
    public bool RunBackup(string id)
    {
        var job = FindJob(id);
        if (job == null) { Record("Błąd kopii: brak zadania " + id); return false; }
        var previous = BackupStatus.Read(id);
        try
        {
            var made = Backup(default, job);
            Record("Kopia: " + made);
            new BackupStatus(DateTime.Now, DateTime.Now, true, made).Write(id);
            return true;
        }
        catch (Exception e)
        {
            Record("Błąd kopii: " + e.Message);
            new BackupStatus(DateTime.Now, previous?.LastSuccess, false, e.Message).Write(id);
            return false;
        }
    }
    static readonly (string Key, string Verb, string Text, string Argument, string Multi)[] Menu = BuildMenu();
    static (string, string, string, string, string)[] BuildMenu()
    {
        var items = new List<(string, string, string, string, string)>
        {
            ("*", "Paker.Archive", "Pakuj w Pakerze", "--pack", "Player"),
            ("Directory", "Paker.Archive", "Pakuj w Pakerze", "--pack", "Player")
        };
        foreach (var ext in new[] { ".zip", ".rar", ".7z", ".001", ".gz", ".tgz", ".bz2", ".xz" })
        {
            items.Add(("SystemFileAssociations\\" + ext, "Paker.Archive", "Wypakuj w Pakerze", "--unpack", "Single"));
            items.Add(("SystemFileAssociations\\" + ext, "Paker.Here", "Wypakuj tutaj w Pakerze", "--here", "Player"));
        }
        return items.ToArray();
    }
    public static void Shell(bool enable, RegistryKey root = null, string exe = null)
    {
        root ??= Registry.CurrentUser;
        exe ??= Environment.ProcessPath;
        foreach (var item in Menu)
        {
            string key = Associations.Classes + item.Key + @"\shell\" + item.Verb;
            if (!enable) { root.DeleteSubKeyTree(key, false); continue; }
            using var k = root.CreateSubKey(key);
            k.SetValue("", item.Text);
            k.SetValue("Icon", exe);
            k.SetValue("MultiSelectModel", item.Multi);
            using var cmd = k.CreateSubKey("command");
            cmd.SetValue("", $"\"{exe}\" {item.Argument} \"%1\"");
        }
    }
}
record Sfx(string Title, string Description, string Folder, string Icon);
partial class Engine
{
    public Sfx Custom { get; set; }
    void CustomPack(string file, string[] sources, int level)
    {
        Check(Password == "", "Własny wygląd EXE wymaga pustego hasła. Do szyfrowania wybierz zwykłe EXE.");
        Check(new[] { Custom.Title, Custom.Description, Custom.Folder }.All(s => !s.Any(char.IsControl)), "Użyj pojedynczych wierszy tekstu.");
        Check(Custom.Folder.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !Custom.Folder.Contains('%') && Custom.Folder.TrimEnd(' ', '.') == Custom.Folder, "Podaj nazwę podfolderu bez ścieżki.");
        if (Custom.Folder != "") Validate([new Entry(Custom.Folder, 0, "", true, false, "")]);
        var exe = Path.Combine(Path.GetDirectoryName(Rar), "WinRAR.exe");
        Check(File.Exists(exe), "Kreator wymaga WinRAR.exe obok Rar.exe.");
        using var tmp = new Work(file, Warning);
        var info = Path.Combine(tmp.Dir, "sfx.txt");
        var list = Path.Combine(tmp.Dir, "sources.txt");
        var text = "Title=" + Custom.Title + "\r\nText=" + Custom.Description + "\r\n";
        if (Custom.Folder != "") text += "Path=.\\" + Custom.Folder + "\r\n";
        File.WriteAllText(info, text, Encoding.Unicode);
        File.WriteAllLines(list, sources, Encoding.Unicode);
        var si = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = tmp.Dir };
        foreach (var arg in new[] { "a", "-cfg-", "-ibck", "-inul", "-y", "-sfx", "-ep1", "-scul", "-z" + info, "-m" + (level == 5 ? 3 : Math.Min(5, level)) }) si.ArgumentList.Add(arg);
        foreach (var skip in Exclude) foreach (var mask in new[] { "-x" + skip, "-x*\\" + skip, "-x*\\" + skip + "\\*" }) si.ArgumentList.Add(mask);
        if (Custom.Icon != "")
        {
            Check(File.Exists(Custom.Icon) && Custom.Icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase), "Wybierz ikonę .ico.");
            si.ArgumentList.Add("-iicon" + Custom.Icon);
        }
        si.ArgumentList.Add(file);
        si.ArgumentList.Add("@" + list);
        si.Environment.Remove("RAR");
        using var p = Process.Start(si);
        using var reg = token.Register(() => { try { p.Kill(true); } catch { } });
        p.WaitForExit();
        token.ThrowIfCancellationRequested();
        Check(p.ExitCode == 0, "WinRAR nie utworzył EXE. Kod " + p.ExitCode);
    }
}


