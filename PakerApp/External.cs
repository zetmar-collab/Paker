using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

partial class Engine
{
    public Dictionary<string, string> Tools = new();
    public string ProviderKey = "";
    public static string NativeKey(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".ace" => "WinAce.exe",
        ".uc2" => "uc.exe",
        _ => ""
    };
    string External(string key, string dir, params string[] args)
    {
        var exe = Tools.GetValueOrDefault(key);
        Check(File.Exists(exe) && Catalog.Compatible(exe), "Brakuje zgodnego programu " + key + ". Sprawdź zakładkę Pakery.");
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.GetEncoding(852),
            StandardErrorEncoding = Encoding.GetEncoding(852)
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        token.ThrowIfCancellationRequested();
        using var p = Process.Start(start);
        using var registration = token.Register(() => { try { p.Kill(true); } catch { } });
        p.StandardInput.Close();
        async Task<string> Read(StreamReader input)
        {
            char[] buf = new char[4096]; var text = new StringBuilder();
            int n;
            while ((n = await input.ReadAsync(buf).ConfigureAwait(false)) > 0)
                if (text.Length < 262144) text.Append(buf, 0, n);
            return text.ToString();
        }
        var stdout = Read(p.StandardOutput); var stderr = Read(p.StandardError);
        p.WaitForExit(); token.ThrowIfCancellationRequested();
        var output = (stdout.GetAwaiter().GetResult() + "\n" + stderr.GetAwaiter().GetResult()).Trim();
        Check(p.ExitCode == 0, $"{key} — kod {p.ExitCode}\n" + output[..Math.Min(1200, output.Length)]);
        return output;
    }
    void Stage(string path, string dest)
    {
        token.ThrowIfCancellationRequested();
        if (Excluded(path)) return;
        if (File.Exists(path)) Copy(path, dest);
        else
        {
            Directory.CreateDirectory(dest);
            foreach (string item in Directory.EnumerateFileSystemEntries(path)) Stage(item, Path.Combine(dest, Path.GetFileName(item)));
        }
    }
    void ExternalPack(string file, string[] sources, int level, int volume)
    {
        string key = ProviderKey;
        Check(Password == "" && volume == 0, "Ten profil nie obsługuje szyfrowania ani podziału.");
        Check(Tools.TryGetValue(key, out var exe) && File.Exists(exe), "Wskaż " + key + " w zakładce Pakery.");
        using var tmp = new Work(file, Warning);
        Space(file, checked(workload * 2));
        foreach (var item in sources) Stage(item, Path.Combine(tmp.Dir, Path.GetFileName(item)));
        string[] names = sources.Select(x => ".\\" + Path.GetFileName(x)).ToArray();
        string[] args = key switch
        {
            "7zG.exe" => ["a", "-t7z", "-mx=" + level, "-y", file, .. names],
            "arj32.exe" => ["a", "-r", "-y", file, .. names],
            "lha32.exe" => ["a", "/r", file, .. names],
            "uc.exe" => ["as", file, .. names],
            "WinAce.exe" => ["a", "-r", file, .. names],
            "zip.exe" => ["-r", "-" + level, file, .. names],
            "pkzip.exe" when Path.GetFileName(exe).Equals("pkzipc.exe", StringComparison.OrdinalIgnoreCase) => ["-add", "-rec", "-path=relative", file, .. names],
            "pkzip.exe" => ["-r", "-p", file, .. names],
            "tar.exe" => ["-cf", file, .. names.Select(n => n[2..])],
            _ => throw new IOException("Nieznany profil pakera.")
        };
        Progress?.Invoke("Pakowanie • " + key, -1, 0, 0);
        External(key, tmp.Dir, args);
        Check(File.Exists(file), "Program nie utworzył oczekiwanego archiwum.");
        if (NativeKey(file) == "")
        {
            var actual = Inspect(file).Where(x => !x.Folder).ToDictionary(x => x.Path, x => x.Size, Names);
            foreach (var input in Directory.EnumerateFiles(tmp.Dir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(tmp.Dir, input);
                Check(actual.Remove(rel, out long size) && size == new FileInfo(input).Length, "Paker zmienił nazwę lub pominął plik: " + rel);
            }
            Check(actual.Count == 0, "W archiwum są dodatkowe pliki.");
        }
    }
    public string Legacy(string file, string op, string target = null, string key = null)
    {
        key ??= NativeKey(file);
        Check(key != "", "Nieznany format.");
        Check(Password == "", "Wyczyść hasło przed użyciem zewnętrznego profilu.");
        using var tmp = new Work(target ?? Path.Combine(Path.GetTempPath(), "paker"), Warning);
        bool pk = key == "pkunzip.exe";
        bool modern = pk && string.Equals(Path.GetFileName(Tools.GetValueOrDefault(key)), "pkzipc.exe", StringComparison.OrdinalIgnoreCase);
        string[] args = (key, op) switch
        {
            ("pkunzip.exe", "x") when modern => ["-extract", "-directories", file],
            ("pkunzip.exe", "x") => ["-d", file],
            ("uc.exe", "x") => ["es", file],
            (_, "x") => ["x", file],
            (_, "l") => ["l", file],
            (_, "t") => ["t", file],
            _ => throw new IOException("Nieznana operacja.")
        };
        var result = External(key, tmp.Dir, args);
        if (op == "x")
        {
            Check(Directory.EnumerateFileSystemEntries(tmp.Dir).Any() && Scan(tmp.Dir) <= Limit, "Brak plików lub przekroczono limit.");
            token.ThrowIfCancellationRequested();
            PropagateZone(file, tmp.Dir);
            Directory.Move(tmp.Dir, target);
        }
        return result;
    }
}
