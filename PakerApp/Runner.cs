using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text.RegularExpressions;

partial class Engine
{
    public string Password = "";
    public Action<string, int, long, double> Progress;
    public string Seven = Tool(@"7-Zip\7z.exe"), Rar = Tool(@"WinRAR\Rar.exe");
    long workload;
    public static string Version(string exe)
    {
        if (!File.Exists(exe)) return "Brak programu";
        return FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "Nieznana wersja";
    }
    (int code, string log) Run(bool r, string dir, string op, params string[] args) => Execute(r, dir, op, args, null);
    (int code, string log) Execute(bool r, string dir, string op, string[] args, Action<string> line)
    {
        token.ThrowIfCancellationRequested();
        string exe = r ? Rar : Seven;
        Check(File.Exists(exe), "Brakuje programu " + exe);
        var version = FileVersionInfo.GetVersionInfo(exe);
        Check(version.FileMajorPart >= (r ? 7 : 23), "Wymagany jest RAR 7 lub 7-Zip 23 albo nowszy. Sprawdź ustawienia.");
        Check(!Password.Any(char.IsControl), "Hasło zawiera znak sterujący.");
        string phase = op switch { "a" => "Pakowanie", "t" => "Testowanie", "l" => "Odczyt", "x" => "Rozpakowanie", "r" => "Naprawa", _ => "Edycja" };
        Progress?.Invoke(phase, -1, 0, 0);
        var si = new ProcessStartInfo(exe)
        {
            WorkingDirectory = dir,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = r ? Encoding.GetEncoding(852) : new UTF8Encoding(false),
            StandardOutputEncoding = r ? Encoding.GetEncoding(852) : Encoding.UTF8
        };
        si.StandardErrorEncoding = si.StandardOutputEncoding;
        si.Environment.Remove("RAR");
        si.ArgumentList.Add(op);
        foreach (var a in r ? new[] { "-cfg-", "-y" } : new[] { "-sccUTF-8", "-y", op == "l" ? "-bd" : "-bsp2" }) si.ArgumentList.Add(a);
        foreach (var a in args) si.ArgumentList.Add(a);
        using var p = Process.Start(si);
        using var reg = token.Register(() => { try { p.Kill(true); } catch { } });
        var timer = Stopwatch.StartNew();
        async Task<string> Drain(StreamReader stream, Action<string> consume, bool meter)
        {
            var log = new StringBuilder();
            var row = new StringBuilder();
            char[] buffer = new char[4096];
            int count, last = -1;
            try
            {
                while ((count = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        char c = buffer[i];
                        if (c == '\r' || c == '\n' || c == '\b')
                        {
                            if (c == '\n' || row.Length > 0)
                            {
                                if (consume != null) consume(row.ToString());
                                else if (row.Length > 0)
                                {
                                    log.AppendLine(row.ToString());
                                    if (log.Length > 16384) log.Remove(0, 8192);
                                }
                                row.Clear();
                            }
                        }
                        else
                        {
                            if (row.Length < 65536) row.Append(c);
                            if (meter && c == '%')
                            {
                                var m = Regex.Match(row.ToString(), @"^\s*(\d{1,3})%$");
                                if (m.Success && int.TryParse(m.Groups[1].Value, out int percent) && percent > last && percent <= 100)
                                {
                                    last = percent;
                                    Progress?.Invoke(phase, percent, workload, timer.Elapsed.TotalSeconds);
                                }
                            }
                        }
                    }
                }
                if (row.Length > 0) { consume?.Invoke(row.ToString()); log.Append(row); }
                return log.ToString();
            }
            catch { try { p.Kill(true); } catch { } throw; }
        }
        var output = Drain(p.StandardOutput, line, r);
        var error = Drain(p.StandardError, null, !r);
        try
        {
            if (Password != "") p.StandardInput.Write(Password + "\n");
            p.StandardInput.Close();
        }
        catch (IOException) { }
        p.WaitForExit();
        token.ThrowIfCancellationRequested();
        string result = (output.GetAwaiter().GetResult() + "\n" + error.GetAwaiter().GetResult()).Trim();
        if (Password != "") result = result.Replace(Password, "••••");
        return (p.ExitCode, result);
    }
    void Copy(string source, string destination)
    {
        using var input = File.OpenRead(source);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        byte[] buffer = new byte[1024 * 1024];
        int n, last = -1;
        var timer = Stopwatch.StartNew();
        while ((n = input.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            output.Write(buffer, 0, n);
            int pct = (int)(100d * input.Position / input.Length);
            if (pct != last) Progress?.Invoke("Kopiowanie", last = pct, input.Length, timer.Elapsed.TotalSeconds);
        }
    }
}

