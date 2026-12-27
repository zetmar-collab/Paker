using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public record Entry(string Path, long Size, string Modified, bool Folder, bool Locked, string Crc)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Raw { get; init; } = Path; // nazwa dokładnie taka, jak w archiwum
    public string Kind => Folder ? "Folder" : Locked ? "Szyfrowany" : "Plik";
}
partial class Engine
{
    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    public long Limit = 100L << 30;
    public static void Validate(IEnumerable<Entry> entries)
    {
        var seen = new HashSet<string>(Names);
        var kinds = new Dictionary<string, bool>(Names);
        foreach (var e in entries)
        {
            Check(seen.Add(e.Path), "Konflikt nazw. Operacja przerwana bez zmian: " + e.Path);
            var parts = e.Path.Split('\\');
            string path = "";
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                Check(part.Length > 0 && part.TrimEnd(' ', '.') == part && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                    !Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase), "Nieobsługiwana ścieżka: " + e.Path);
                path = Path.Combine(path, part);
                bool dir = i < parts.Length - 1 || e.Folder;
                Check(!kinds.TryGetValue(path, out var prior) || prior == dir, "Konflikt folderu z plikiem: " + path);
                kinds[path] = dir;
            }
        }
    }
    public Entry[] Inspect(string file)
    {
        if (IsStream(file)) return InspectStream(file);
        var rows = new List<Entry>();
        var fields = new Dictionary<string, string>();
        void Flush()
        {
            if (!fields.TryGetValue("Path", out string path)) return;
            string Get(string key) => fields.GetValueOrDefault(key, "");
            string attr = Get("Attributes");
            Check(!fields.Any(p => p.Key.EndsWith(" Link") && p.Value != "") && Get("Alternate Stream") != "+" &&
                !attr.Contains('L') && !attr.Contains(" l") && !attr.StartsWith('l'), "Pominięto operację z dowiązaniem lub strumieniem: " + path);
            string clean = string.Join("\\", path.Replace('/', '\\').Split('\\').Where(part => part != "."));
            if (clean == "") { fields.Clear(); return; }
            bool folder = Get("Folder") == "+" || attr.StartsWith('D') || attr.StartsWith("d");
            long size = 0;
            Check(folder || long.TryParse(Get("Size"), out size) && size >= 0, "Nieznany rozmiar: " + path);
            rows.Add(new Entry(clean, size, Get("Modified").Split('.')[0], folder, Get("Encrypted") == "+", Get("CRC")) { Raw = path });
            Check(rows.Count <= 1000000, "Limit miliona wpisów.");
            fields.Clear();
        }
        void Read(string line)
        {
            if (line == "") return;
            int pos = line.IndexOf(" = ", StringComparison.Ordinal);
            if (pos < 0) return;
            if (line.StartsWith("Path = ")) Flush();
            fields[line[..pos]] = line[(pos + 3)..];
        }
        Require(Execute(false, Path.GetDirectoryName(file), "l", ["-slt", "-ba", "--", file], Read));
        Flush();
        Validate(rows);
        return rows.ToArray();
    }
    Entry[] InspectStream(string file)
    {
        using var work = new Work(Path.Combine(Path.GetTempPath(), "paker-stream"), Warning);
        string inner = Unstream(file, work.Dir);
        if (IsTar(inner)) return Inspect(inner);
        var info = new FileInfo(inner);
        return [new Entry(info.Name, info.Length, "", false, false, "")];
    }
    static void Space(string dest, long bytes)
    {
        if (GetDiskFreeSpaceEx(Path.GetDirectoryName(dest), out ulong free, out _, out _))
            Check(free >= (ulong)bytes, "Za mało wolnego miejsca na dysku docelowym.");
        else throw new IOException("Nie można sprawdzić dostępnego miejsca w katalogu docelowym.");
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetDiskFreeSpaceEx(string folder, out ulong available, out ulong total, out ulong free);
    long Scan(string item)
    {
        token.ThrowIfCancellationRequested();
        var attr = File.GetAttributes(item);
        Check(!IsLink(item, attr), "Źródło zawiera dowiązanie lub plik wirtualny: " + item);
        return attr.HasFlag(FileAttributes.Directory) ? Directory.EnumerateFileSystemEntries(item).Sum(Scan) : new FileInfo(item).Length;
    }
    static void Publish(string[] files, string target)
    {
        string Dest(string f) => Path.Combine(Path.GetDirectoryName(target), Path.GetFileName(f));
        Check(files.All(f => !Path.Exists(Dest(f))), "Istnieje już część lub katalog o tej nazwie.");
        var moved = new Stack<string>();
        try
        {
            foreach (var f in files.Reverse()) { File.Move(f, Dest(f)); moved.Push(f); }
        }
        catch
        {
            var left = new List<string>();
            foreach (var f in moved) try { File.Move(Dest(f), f); } catch { left.Add(Dest(f)); }
            Check(left.Count == 0, "Nie udało się wycofać części: " + string.Join(", ", left));
            throw;
        }
    }
}

