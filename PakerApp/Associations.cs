using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Shared by the WPF app and the .NET Framework installer.
internal static class Associations
{
    internal const string Capabilities = @"Software\Paker\Capabilities";
    internal const string Registered = @"Software\RegisteredApplications";
    internal const string Classes = @"Software\Classes\";
    internal static readonly string[] Extensions = { ".zip", ".7z", ".rar", ".tar", ".arj", ".lha", ".lzh", ".001", ".gz", ".tgz", ".bz2", ".xz" };

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    internal static void Register(string exe)
    {
        if (!File.Exists(exe)) throw new FileNotFoundException("Nie znaleziono aplikacji Paker.", exe);
        Write(Registry.CurrentUser, Path.GetFullPath(exe));
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    internal static void Remove(RegistryKey root, string exe)
    {
        root.DeleteSubKeyTree(Classes + @"Applications\" + Path.GetFileName(exe), false);
        foreach (string ext in Extensions)
        {
            root.DeleteSubKeyTree(Classes + "Paker.Archive" + ext, false);
            using (var choices = root.OpenSubKey(Classes + ext + @"\OpenWithProgids", true))
                if (choices != null) choices.DeleteValue("Paker.Archive" + ext, false);
        }
        root.DeleteSubKeyTree(Capabilities, false);
        using (var apps = root.OpenSubKey(Registered, true))
            if (apps != null) apps.DeleteValue("Paker", false);
    }

    internal static void Write(RegistryKey root, string exe)
    {
        string command = "\"" + exe + "\" --open \"%1\"";
        string icon = "\"" + exe + "\",0";
        string application = Classes + @"Applications\" + Path.GetFileName(exe);
        using (var app = root.CreateSubKey(application))
        using (var types = app.CreateSubKey("SupportedTypes"))
        using (var caps = root.CreateSubKey(Capabilities))
        using (var formats = caps.CreateSubKey("FileAssociations"))
        {
            app.SetValue("FriendlyAppName", "Paker");
            using (var open = app.CreateSubKey(@"shell\open\command")) open.SetValue("", command);
            using (var image = app.CreateSubKey("DefaultIcon")) image.SetValue("", icon);
            caps.SetValue("ApplicationName", "Paker");
            caps.SetValue("ApplicationDescription", "Otwieranie, testowanie i rozpakowywanie archiwów.");
            caps.SetValue("ApplicationIcon", icon);
            foreach (string ext in Extensions)
            {
                string id = "Paker.Archive" + ext;
                using (var prog = root.CreateSubKey(Classes + id))
                {
                    prog.SetValue("", "Archiwum " + ext.Substring(1).ToUpperInvariant());
                    using (var image = prog.CreateSubKey("DefaultIcon")) image.SetValue("", icon);
                    using (var open = prog.CreateSubKey(@"shell\open\command")) open.SetValue("", command);
                    using (var info = prog.CreateSubKey("Application"))
                    {
                        info.SetValue("ApplicationName", "Paker");
                        info.SetValue("ApplicationIcon", icon);
                    }
                }
                using (var choices = root.CreateSubKey(Classes + ext + @"\OpenWithProgids"))
                    choices.SetValue(id, new byte[0], RegistryValueKind.None);
                types.SetValue(ext, "");
                formats.SetValue(ext, id);
            }
        }
        using (var apps = root.CreateSubKey(Registered)) apps.SetValue("Paker", Capabilities);
    }
}
