using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

enum BackupMode { Daily, Weekly, Monthly, Once }

// Jedno zadanie kopii. Ustawienia główne (Preferences) są zadaniem o pustym identyfikatorze,
// dzięki czemu starszy settings.json i zadanie "Paker-<SID>" działają bez zmian.
class BackupJob
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Source { get; set; } = "";
    public string Destination { get; set; } = "";
    public string At { get; set; } = "18:00";
    public BackupMode Frequency { get; set; } = BackupMode.Daily;
    public DayOfWeek Weekday { get; set; } = DayOfWeek.Monday;
    public int MonthDay { get; set; } = 1; // 0 oznacza koniec miesiąca
    public DateTime? OnceDate { get; set; }
    public int Keep { get; set; } // 0 oznacza: zachowuj wszystkie
    public string Exclude { get; set; } = "";
    public string ProtectedPassword { get; set; } = "";

    // DPAPI: hasło odczyta tylko to samo konto Windows na tym komputerze.
    public void SetPassword(string password) => ProtectedPassword = password == "" ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));
    public string GetPassword()
    {
        if (ProtectedPassword == "") return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            throw new IOException("Nie można odczytać hasła kopii. Wpisz je ponownie w Ustawieniach.");
        }
    }

    public void Apply(BackupJob from)
    {
        Label = from.Label; Source = from.Source; Destination = from.Destination; At = from.At;
        Frequency = from.Frequency; Weekday = from.Weekday; MonthDay = from.MonthDay; OnceDate = from.OnceDate;
        Keep = from.Keep; Exclude = from.Exclude; ProtectedPassword = from.ProtectedPassword;
    }

    internal DateTime Next(DateTime now)
    {
        if (!TimeOnly.TryParseExact(At, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new IOException("Podaj godzinę w formacie HH:mm, np. 18:00.");
        DateTime candidate = now.Date.Add(time.ToTimeSpan());
        if (Frequency == BackupMode.Once)
        {
            if (OnceDate == null) throw new IOException("Wybierz datę kopii.");
            candidate = OnceDate.Value.Date.Add(time.ToTimeSpan());
            if (candidate <= now || TimeZoneInfo.Local.IsInvalidTime(candidate))
                throw new IOException("Wybierz przyszłą datę i prawidłową godzinę lokalną.");
            return candidate;
        }
        if (candidate <= now) candidate = candidate.AddDays(1);
        for (int i = 0; i < 100; i++, candidate = candidate.AddDays(1))
        {
            if (Frequency == BackupMode.Daily ||
                Frequency == BackupMode.Weekly && candidate.DayOfWeek == Weekday ||
                Frequency == BackupMode.Monthly && candidate.Day == (MonthDay == 0 ? DateTime.DaysInMonth(candidate.Year, candidate.Month) : MonthDay))
                return candidate;
        }
        throw new IOException("Sprawdź wybrany termin kopii.");
    }

    internal static dynamic Scheduler()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
        service.Connect();
        return service;
    }

    internal static string TaskName(string sid, string id) => id == "" ? "Paker-" + sid : "Paker-" + sid + "-" + id;

    internal object Definition(object scheduler, DateTime now, string exe = null)
    {
        DateTime first = Next(now);
        dynamic task = ((dynamic)scheduler).NewTask(0);
        task.RegistrationInfo.Description = "Paker — automatyczna kopia 7z" + (Label == "" ? "" : " • " + Label);
        task.Principal.UserId = WindowsIdentity.GetCurrent().User.Value;
        task.Principal.LogonType = 3; // InteractiveToken
        task.Settings.StartWhenAvailable = true; // nadrabia termin, gdy komputer był wyłączony
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        int kind = Frequency switch { BackupMode.Once => 1, BackupMode.Daily => 2, BackupMode.Weekly => 3, _ => 4 };
        dynamic trigger = task.Triggers.Create(kind);
        trigger.StartBoundary = first.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        switch (Frequency)
        {
            case BackupMode.Daily:
                trigger.DaysInterval = (short)1;
                break;
            case BackupMode.Weekly:
                trigger.WeeksInterval = (short)1;
                trigger.DaysOfWeek = (short)(1 << (int)Weekday);
                break;
            case BackupMode.Monthly:
                trigger.MonthsOfYear = (short)4095;
                if (MonthDay == 0) trigger.RunOnLastDayOfMonth = true;
                else trigger.DaysOfMonth = 1 << (MonthDay - 1);
                break;
        }
        dynamic action = task.Actions.Create(0);
        action.Path = exe ?? Environment.ProcessPath;
        action.Arguments = Id == "" ? "--backup" : "--backup " + Id;
        return task;
    }

    public void Schedule(bool enable)
    {
        string sid = WindowsIdentity.GetCurrent().User.Value;
        string name = TaskName(sid, Id);
        dynamic service = Scheduler();
        dynamic root = service.GetFolder("\\");
        if (!enable)
        {
            try { root.DeleteTask(name, 0); }
            catch (FileNotFoundException) { } // harmonogram nie był włączony
            return;
        }
        dynamic task = Definition((object)service, DateTime.Now);
        root.RegisterTaskDefinition(name, task, 6, sid, null, 3);
    }

    // Program i opcja nadrabiania w istniejącym zadaniu; (null, false), gdy zadania nie ma.
    public (string Exe, bool CatchesUp) Scheduled()
    {
        try
        {
            dynamic root = Scheduler().GetFolder("\\");
            dynamic task = root.GetTask(TaskName(WindowsIdentity.GetCurrent().User.Value, Id));
            return ((string)task.Definition.Actions.Item(1).Path, (bool)task.Definition.Settings.StartWhenAvailable);
        }
        catch (FileNotFoundException) { return (null, false); }
    }

    // Usuwa wyłącznie pliki o nazwie nadawanej przez kopię: <nazwa>-rrrrMMdd-GGmmss.7z
    public static void Prune(string destination, string name, int keep)
    {
        if (keep <= 0) return;
        var pattern = new Regex("^" + Regex.Escape(name) + @"-\d{8}-\d{6}\.7z$", RegexOptions.IgnoreCase);
        foreach (var file in Directory.GetFiles(destination)
            .Where(f => pattern.IsMatch(Path.GetFileName(f)))
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .Skip(keep))
            File.Delete(file);
    }
}

record BackupStatus(DateTime? LastRun, DateTime? LastSuccess, bool Ok, string Message)
{
    static string StatusFile(string id) => Path.Combine(Preferences.Home, "status-" + (id == "" ? "main" : id) + ".json");

    public static BackupStatus Read(string id)
    {
        try { return File.Exists(StatusFile(id)) ? JsonSerializer.Deserialize<BackupStatus>(File.ReadAllText(StatusFile(id))) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    // Osobny plik, aby kopia w tle i otwarte okno nie nadpisywały sobie ustawień.
    public void Write(string id)
    {
        try
        {
            Directory.CreateDirectory(Preferences.Home);
            File.WriteAllText(StatusFile(id), JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Preferences.Record(e.Message); }
    }
}
