using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using Microsoft.Win32;

// Powiązanie z systemem: naprawa ścieżek po przeniesieniu programu i dezinstalacja.
static class Integration
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Paker";
    public static string PipeName => "Paker-ui-" + WindowsIdentity.GetCurrent().User.Value;
    public static string PreviewRoot => Path.Combine(Path.GetTempPath(), "Paker", "podglad");

    static string CommandExe(string key)
    {
        using var command = Registry.CurrentUser.OpenSubKey(key);
        var value = command?.GetValue("") as string;
        return value is ['"', ..] ? value[1..value.IndexOf('"', 1)] : null;
    }

    public static bool NeedsRefresh(string scheduled, bool catchesUp, string current) =>
        scheduled != null && (!File.Exists(scheduled) || !catchesUp && scheduled.Equals(current, StringComparison.OrdinalIgnoreCase));

    public static void Repair(Preferences prefs)
    {
        try
        {
            CleanPreviews();
            string exe = Environment.ProcessPath;
            var menu = CommandExe(Associations.Classes + @"*\shell\Paker.Archive\command");
            bool oldMenu = menu != null && menu.Equals(exe, StringComparison.OrdinalIgnoreCase) &&
                CommandExe(Associations.Classes + @"SystemFileAssociations\.zip\shell\Paker.Here\command") == null;
            if (menu != null && (!File.Exists(menu) || oldMenu)) Preferences.Shell(true);
            var opener = CommandExe(Associations.Classes + @"Applications\" + Path.GetFileName(exe) + @"\shell\open\command");
            if (opener != null && !File.Exists(opener)) Associations.Register(exe);
            foreach (var job in prefs.Jobs.Prepend(prefs).ToArray())
            {
                var (scheduled, catchesUp) = job.Scheduled();
                if (NeedsRefresh(scheduled, catchesUp, exe)) job.Schedule(true);
            }
        }
        catch (Exception e) { Preferences.Record("Nie naprawiono integracji z Windows: " + e.Message); }
    }

    // Sprząta wyłącznie własne podglądy starsze niż doba.
    static void CleanPreviews()
    {
        if (!Directory.Exists(PreviewRoot)) return;
        foreach (var dir in Directory.GetDirectories(PreviewRoot).Where(d => Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-1)))
            try { Directory.Delete(dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static int Uninstall()
    {
        if (MessageBox.Show("Odinstalować Pakera?\nZostaną usunięte harmonogramy, polecenia menu, skojarzenia i skróty. Ustawienia, historia i utworzone kopie pozostaną.",
            "Paker", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 1;
        try
        {
            string exe = Environment.ProcessPath;
            var prefs = Preferences.Load();
            foreach (var job in prefs.Jobs.Prepend(prefs)) job.Schedule(false);
            Preferences.Shell(false);
            Associations.Remove(Registry.CurrentUser, exe);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Paker");
            if (!string.Equals(Path.GetDirectoryName(exe), home, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Usunięto integrację z Windows. Plik programu poza folderem instalacji usuń ręcznie.", "Paker");
                return 0;
            }
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            foreach (var link in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Paker.lnk"),
                Path.Combine(desktop, "Paker.lnk"), Path.Combine(desktop, "Paker - Menedżer archiwów.lnk") })
                File.Delete(link);
            MessageBox.Show("Odinstalowano Pakera.", "Paker");
            // Działający EXE nie może usunąć sam siebie. Kasujemy tylko pliki instalatora; rmdir nie ruszy niepustego folderu.
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
            start.Arguments = "/d /c ping 127.0.0.1 -n 3 >nul & del /q \"" + exe + "\" \"" + Path.Combine(home, "Instrukcja.txt") + "\" \"" +
                Path.Combine(home, "Paker.exe.*.bak") + "\" \"" + Path.Combine(home, "Instrukcja.txt.*.bak") + "\" & rmdir \"" + home + "\"";
            Process.Start(start);
            return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "Paker", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }
}
