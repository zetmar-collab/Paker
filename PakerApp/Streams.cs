using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// Formaty strumieniowe (gz, bz2, xz i tar w nich) oraz kontrola dowiązań.
partial class Engine
{
    static readonly string[] Streams = [".gz", ".bz2", ".xz", ".tgz", ".tbz", ".tbz2", ".txz"];
    public long Reserve = 256L << 20; // tyle zostaje wolne, gdy rozmiar strumienia nie jest znany z góry
    public static bool IsStream(string file) => Streams.Contains(Path.GetExtension(file).ToLowerInvariant());

    static string InnerName(string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        string name = Path.GetFileNameWithoutExtension(file);
        return ext is ".tgz" or ".tbz" or ".tbz2" or ".txz" ? name + ".tar" : name;
    }

    static bool IsTar(string file)
    {
        using var input = File.OpenRead(file);
        if (input.Length < 512) return false;
        input.Position = 257;
        Span<byte> magic = stackalloc byte[5];
        input.ReadExactly(magic);
        return magic.SequenceEqual("ustar"u8);
    }

    // Rozpakowuje strumień przez standardowe wyjście, więc limit działa podczas zapisu.
    string Unstream(string file, string dir)
    {
        token.ThrowIfCancellationRequested();
        Check(File.Exists(Seven), "Brakuje programu " + Seven);
        string output = Path.Combine(dir, InnerName(file));
        Validate([new Entry(InnerName(file), 0, "", false, false, "")]);
        var si = new ProcessStartInfo(Seven) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true };
        foreach (var a in new[] { "x", "-so", "-y", "--", file }) si.ArgumentList.Add(a);
        Progress?.Invoke("Rozpakowanie", -1, 0, 0);
        using var p = Process.Start(si);
        using var reg = token.Register(() => { try { p.Kill(true); } catch { } });
        p.StandardInput.Close();
        try
        {
            using var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
            byte[] buffer = new byte[1024 * 1024];
            long total = 0;
            int n;
            while ((n = p.StandardOutput.BaseStream.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                total += n;
                Check(total <= Limit, "Archiwum przekracza ustawiony limit rozpakowania.");
                Space(output, n + Reserve);
                target.Write(buffer, 0, n);
            }
        }
        catch { try { p.Kill(true); } catch { } throw; }
        p.WaitForExit();
        token.ThrowIfCancellationRequested();
        Check(p.ExitCode == 0, "Nie udało się rozpakować strumienia. Kod " + p.ExitCode);
        CopyZone(file, output);
        return output;
    }

    // Przenosi znacznik „pobrane z internetu” (Mark-of-the-Web).
    static void CopyZone(string source, string destination)
    {
        try
        {
            string zone = File.ReadAllText(source + ":Zone.Identifier");
            File.WriteAllText(destination + ":Zone.Identifier", zone);
        }
        catch (FileNotFoundException) { }
        catch (NotSupportedException) { }
        catch (IOException) { } // system plików bez strumieni alternatywnych (np. FAT32)
    }

    public static void PropagateZone(string archive, string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) CopyZone(archive, file);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FindData
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh, SizeHigh, SizeLow, Tag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindFirstFileW(string name, out FindData data);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr handle);

    // Dowiązania i punkty montowania są odrzucane; pliki chmurowe (np. OneDrive) nie są dowiązaniami.
    static bool IsLink(string path, FileAttributes attributes)
    {
        if (!attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var handle = FindFirstFileW(path, out var data);
        if (handle == new IntPtr(-1)) return true;
        FindClose(handle);
        const uint NameSurrogate = 0x20000000;
        return (data.Tag & NameSurrogate) != 0;
    }
}
