using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Security.Principal;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

class Preferences
{
    static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Paker");
    static string Config => Path.Combine(Home, "settings.json");
    public static string Log => Path.Combine(Home, "history.log");
    public string Seven { get; set; } = Find("7-Zip", "7z.exe");
    public string Rar { get; set; } = Find("WinRAR", "Rar.exe");
    public System.Collections.Generic.Dictionary<string, string> Tools { get; set; } = new();
    public int Limit { get; set; } = 100;
    public bool Dark { get; set; }
    public string Source { get; set; } = "";
    public string Destination { get; set; } = "";
    public string At { get; set; } = "18:00";
    static string Find(string product, string exe)
    {
        string[] paths = [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        var options = paths.Select(d => Path.Combine(d, product, exe));
        return options.FirstOrDefault(File.Exists) ?? options.First();
    }
    public static Preferences Load()
    {
        try { return File.Exists(Config) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Config)) ?? new() : new(); }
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
            File.AppendAllText(Log, $"{DateTime.Now:g}  {msg}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public Engine Build(CancellationToken token) => new(token) { Tools = new(Tools), Limit = (long)Limit << 30, Seven = Seven, Rar = Rar, Warning = Record };
    public string Backup(CancellationToken token)
    {
        if (!Directory.Exists(Source) || !Directory.Exists(Destination)) throw new IOException("Sprawdź foldery kopii.");
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Source));
        return Build(token).Create(Path.Combine(Destination, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.7z"), [Source], 5, 0);
    }
    public static void Shell(bool enable)
    {
        foreach (var item in new[]{("*","Pakuj w Pakerze","--pack"),("Directory","Pakuj w Pakerze","--pack"),
              ("SystemFileAssociations\\.zip","Wypakuj w Pakerze","--unpack"),("SystemFileAssociations\\.rar","Wypakuj w Pakerze","--unpack"),
              ("SystemFileAssociations\\.7z","Wypakuj w Pakerze","--unpack"),("SystemFileAssociations\\.001","Wypakuj w Pakerze","--unpack")})
        {
            string key = @"Software\Classes\" + item.Item1 + @"\shell\Paker.Archive";
            if (!enable) { Registry.CurrentUser.DeleteSubKeyTree(key, false); continue; }
            using var k = Registry.CurrentUser.CreateSubKey(key);
            k.SetValue("", item.Item2);
            k.SetValue("Icon", Environment.ProcessPath);
            k.SetValue("MultiSelectModel", "Single");
            using var cmd = k.CreateSubKey("command");
            cmd.SetValue("", $"\"{Environment.ProcessPath}\" {item.Item3} \"%1\"");
        }
    }
    public void Schedule(bool enable)
    {
        string id = "Paker-" + WindowsIdentity.GetCurrent().User.Value;
        var si = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.GetEncoding(852)
        };
        string[] args = enable ? ["/Create", "/TN", id, "/SC", "DAILY", "/ST", At, "/TR", "\"" + Environment.ProcessPath + "\" --backup", "/IT", "/F"] :
            ["/Delete", "/TN", id, "/F"];
        foreach (var arg in args) si.ArgumentList.Add(arg);
        using var p = Process.Start(si);
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new IOException("Harmonogram Windows: " + err);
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

