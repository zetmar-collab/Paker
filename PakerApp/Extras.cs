using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

static class Extras
{
    public const string Releases = "https://github.com/zetmar-collab/Paker/releases/latest";
    const string Latest = "https://api.github.com/repos/zetmar-collab/Paker/releases/latest";

    public static Version Current
    {
        get
        {
            var v = typeof(Extras).Assembly.GetName().Version;
            return new Version(v.Major, v.Minor, v.Build);
        }
    }

    public static string Sha256(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
    }

    // Zapisuje obok pierwszego pliku listę sum w formacie zgodnym z sha256sum.
    public static string WriteChecksum(params string[] files)
    {
        string target = files[0] + ".sha256";
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(output, new UTF8Encoding(false));
        foreach (var file in files) writer.Write(Sha256(file) + " *" + Path.GetFileName(file) + "\n");
        return target;
    }

    // Drukowalne ASCII bez znaków łatwych do pomylenia, więc hasło działa też w ZIP i RAR.
    public static string NewPassword() =>
        RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789-_.!@#%+=", 20);

    // Lista dozwolonych typów: programy, skrypty i dokumenty z makrami nigdy nie są uruchamiane z podglądu.
    static readonly string[] Previewable = [".txt", ".log", ".md", ".csv", ".json", ".xml", ".ini", ".pdf",
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".mp3", ".wav", ".mp4", ".mkv"];
    public static bool SafeToPreview(string name) => Previewable.Contains(Path.GetExtension(name).ToLowerInvariant());

    // Ścieżka do otwarcia: dokładnie wybrany plik i tylko bezpiecznego typu, bez zgadywania zamienników.
    public static string PreviewFile(string folder, string entry)
    {
        string path = Path.Combine(folder, entry);
        if (!File.Exists(path)) throw new IOException("Wypakowany plik różni się od wybranego. Otwórz archiwum ponownie.");
        if (!SafeToPreview(path)) throw new IOException("Tego typu pliku nie otwieram z podglądu.");
        return path;
    }

    public static bool Newer(Version current, string tag) =>
        Version.TryParse((tag ?? "").TrimStart('v', 'V'), out var latest) && latest > current;

    // Wywoływane wyłącznie po kliknięciu. Do GitHuba nie trafiają żadne dane użytkownika.
    public static async Task<string> LatestTag()
    {
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(9), MaxResponseContentBufferSize = 1000000 };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("Paker/" + Current);
        using var json = JsonDocument.Parse(await web.GetStringAsync(Latest));
        return json.RootElement.GetProperty("tag_name").GetString();
    }
}
