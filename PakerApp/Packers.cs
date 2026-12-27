using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

record Provider(string Label, string Exe, string Url, string Marker, params string[] Alternatives)
{
    public IEnumerable<string> Names => new[] { Exe }.Concat(Alternatives);
    public string Location { get; set; } = "";
    public string State => Location == "" ? "Brak na dysku" : Location;
    public string Online { get; set; } = "";
    public bool Found => Location != "";
    public string Source => Url;
}
static class Catalog
{
    const string TC = "https://www.ghisler.com/tools.htm";
    const string Seven = "https://www.7-zip.org/download.html";
    const string Pk = "https://www.pkware.com/products/pkzip";
    public static Provider[] New() => [
        new("7-Zip","7z.exe",Seven,"7-Zip"),
        new("7-Zip GUI","7zG.exe",Seven,"7-Zip"),
        new("RAR","Rar.exe","https://www.rarlab.com/download.htm","WinRAR"),
        new("PKZIP","pkzip.exe",Pk,"PKZIP","pkzipc.exe"),
        new("PKUNZIP","pkunzip.exe",Pk,"PKZIP","pkzipc.exe"),
        new("ZIP-NT","zip.exe",TC,"infozip.sourceforge.net"),
        new("ARJ","arj32.exe",TC,"arjsoftware.com","arj.exe"),
        new("LHA / LZH","lha32.exe",TC,"lha32.zip","lha.exe"),
        new("UC2","uc.exe","https://github.com/klauspost/uc2","UltraCompressor","uc2.exe"),
        new("ACE","WinAce.exe","https://en.wikipedia.org/wiki/WinAce","WinAce","ace32.exe"),
        new("TAR","tar.exe","https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/tar","tar"),
        new("WCX przez TC","TOTALCMD64.EXE","https://www.ghisler.com/plugins.htm","Packer","TOTALCMD.EXE")
    ];
    public static bool Compatible(string file)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(file));
            if (r.ReadUInt16() != 0x5a4d) return false;
            r.BaseStream.Position = 60;
            r.BaseStream.Position = r.ReadUInt32();
            return r.ReadUInt32() == 0x4550 && r.ReadUInt16() is 0x8664 or 0x14c;
        }
        catch { return false; }
    }
    public static Dictionary<string, string> Scan(Preferences prefs, string extra = null)
    {
        var tools = New();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Include(string path)
        {
            if (!string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") && Directory.Exists(path)) dirs.Add(path);
        }
        Include(Path.GetDirectoryName(prefs.Seven));
        Include(Path.GetDirectoryName(prefs.Rar));
        Include(Environment.SystemDirectory);
        Include(Path.Combine(AppContext.BaseDirectory, "Packers"));
        Include(@"C:\totalcmd");
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
        {
            foreach (var sub in new[] { "7-Zip", "WinRAR", "WinAce", "PKWARE", "PKZIP", "Info-ZIP", "ARJ", "LHA", "UC2", "totalcmd", "Total Commander", "PKWARE\\PKZIPC", "PKWARE\\PKZIP", "PKWARE\\SecureZIP" }) Include(Path.Combine(root, sub));
        }
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) Include(dir.Trim('"'));
        string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GHISLER", "wincmd.ini");
        try
        {
            if (File.Exists(ini)) foreach (string line in File.ReadLines(ini))
            {
                int pos = line.IndexOf('=');
                if (pos < 0 || !line.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                string path = Environment.ExpandEnvironmentVariables(line[(pos + 1)..]);
                if (tools.Any(p => p.Names.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))) Include(Path.GetDirectoryName(path));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        foreach (var p in tools)
        {
            string set = p.Exe switch { "7z.exe" => prefs.Seven, "Rar.exe" => prefs.Rar, _ => prefs.Tools.GetValueOrDefault(p.Exe, "") };
            var candidates = dirs.SelectMany(d => p.Names.Select(n => Path.Combine(d, n))).Prepend(set);
            var match = candidates.FirstOrDefault(f => Path.IsPathFullyQualified(f) && p.Names.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase) && File.Exists(f) && Compatible(f));
            if (match != null) result[p.Exe] = match;
        }
        if (!string.IsNullOrEmpty(extra))
        {
            var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 32 };
            foreach (var f in Directory.EnumerateFiles(extra, "*.exe", opt))
            {
                foreach (var p in tools.Where(p => !result.ContainsKey(p.Exe) && p.Names.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)))
                    if (Compatible(f)) result[p.Exe] = f;
            }
        }
        return result;
    }
    static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(9), MaxResponseContentBufferSize = 4000000 };
    public static async Task Lookup(IEnumerable<Provider> rows)
    {
        await Task.WhenAll(rows.Where(x => !x.Found).GroupBy(x => x.Url).Select(async group =>
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, group.Key);
                req.Headers.UserAgent.ParseAdd("Paker/" + Extras.Current + " (Windows; packer catalog)");
                using var res = await Web.SendAsync(req);
                var html = await res.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
                foreach (var item in group) item.Online = html.Contains(item.Marker, StringComparison.OrdinalIgnoreCase) ?
                    item.Exe == "WinAce.exe" ? "Opis ACE" : item.Url == TC ? "Katalog TC" : item.Exe == "uc.exe" ? "Port UC2" : "Strona produktu" : "Sprawdź ręcznie";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { foreach (var item in group) item.Online = "Brak odpowiedzi"; }
        }));
    }
}
public partial class MainWindow
{
    readonly Provider[] providers = Catalog.New();
    bool scanning;
    async Task Discover(string extra = null, bool online = false)
    {
        if (scanning) return;
        scanning = true;
        scanTools.IsEnabled = scanFolder.IsEnabled = false;
        scanState.Text = "Sprawdzam programy na dysku…";
        try
        {
            var found = await Task.Run(() => Catalog.Scan(prefs, extra));
            foreach (var p in providers)
            {
                p.Location = found.GetValueOrDefault(p.Exe, "");
                p.Online = p.Found ? "Na dysku" : online ? "Szukam online…" : "Kliknij Wykryj ponownie";
            }
            SyncProviders();
            if (online)
            {
                scanState.Text = "Sprawdzam źródła brakujących programów…";
                await Catalog.Lookup(providers);
            }
            toolGrid.Items.Refresh();
            scanState.Text = $"Dostępne lokalnie: {providers.Count(p => p.Found)} z {providers.Length}. Źródła otwierają się w przeglądarce.";
        }
        catch (Exception e) { scanState.Text = e.Message; }
        finally { scanning = false; scanTools.IsEnabled = scanFolder.IsEnabled = true; }
    }
    void SyncProviders()
    {
        foreach (var p in providers.Where(p => p.Found))
        {
            if (p.Exe == "7z.exe") { prefs.Seven = p.Location; sevenPath.Text = p.Location; }
            else if (p.Exe == "Rar.exe") { prefs.Rar = p.Location; rarPath.Text = p.Location; }
            else prefs.Tools[p.Exe] = p.Location;
        }
        Versions(); toolGrid.ItemsSource = providers; toolGrid.Items.Refresh();
    }
    async void Rescan(object sender, RoutedEventArgs e) => await Discover(online: true);
    async void ScanFolder(object s, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Wybierz folder lub dysk do przeszukania" };
        if (d.ShowDialog(this) == true) { await Discover(d.FolderName, true); Try(prefs.Save, "Zapisano wykryte ścieżki."); }
    }
    void LocateTool(object sender, RoutedEventArgs e)
    {
        var p = (Provider)((Button)sender).DataContext;
        var d = new OpenFileDialog { Filter = p.Label + "|" + string.Join(";", p.Names), Title = "Wskaż zaufany program " + p.Label };
        if (d.ShowDialog(this) != true) return;
        if (!p.Names.Contains(Path.GetFileName(d.FileName), StringComparer.OrdinalIgnoreCase) || !Catalog.Compatible(d.FileName)) { status.Text = "Wybierz zgodny program Windows x86 lub x64 o właściwej nazwie."; return; }
        p.Location = d.FileName; p.Online = "Na dysku";
        SyncProviders(); Try(prefs.Save, "Zapisano narzędzie.");
    }
    void WebTool(object sender, RoutedEventArgs e)
    {
        var b = (Button)sender;
        var p = (Provider)b.DataContext;
        var url = b.Tag == null ? p.Url : "https://www.bing.com/search?q=" + Uri.EscapeDataString(p.Label + " " + p.Exe + " Windows x64 official archiver");
        Try(() => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }), "Otwarto źródło dla " + p.Label);
    }
    void OpenCommander(object s, RoutedEventArgs e)
    {
        Try(() =>
        {
            var exe = prefs.Tools.GetValueOrDefault("TOTALCMD64.EXE");
            if (!File.Exists(exe)) throw new IOException("Wskaż Total Commandera na liście pakerów.");
            var si = new ProcessStartInfo(exe) { UseShellExecute = false };
            si.ArgumentList.Add("/O");
            if (file != null) si.ArgumentList.Add("/L=" + file);
            Process.Start(si);
        }, "Wtyczki WCX obsługuje Total Commander.");
    }
}
