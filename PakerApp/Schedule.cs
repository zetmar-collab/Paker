using System;
using System.IO;
using System.Globalization;
using System.Security.Principal;

enum BackupMode { Daily, Weekly, Monthly, Once }

partial class Preferences
{
    public BackupMode Frequency { get; set; } = BackupMode.Daily;
    public DayOfWeek Weekday { get; set; } = DayOfWeek.Monday;
    public int MonthDay { get; set; } = 1; // 0 oznacza koniec miesiąca
    public DateTime? OnceDate { get; set; }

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

    internal object Definition(object scheduler, DateTime now)
    {
        DateTime first = Next(now);
        dynamic task = ((dynamic)scheduler).NewTask(0);
        task.RegistrationInfo.Description = "Paker — automatyczna kopia 7z";
        task.Principal.UserId = WindowsIdentity.GetCurrent().User.Value;
        task.Principal.LogonType = 3; // InteractiveToken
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
        action.Path = Environment.ProcessPath;
        action.Arguments = "--backup";
        return task;
    }

    public void Schedule(bool enable)
    {
        string sid = WindowsIdentity.GetCurrent().User.Value;
        string id = "Paker-" + sid;
        dynamic service = Scheduler();
        dynamic root = service.GetFolder("\\");
        if (!enable) { root.DeleteTask(id, 0); return; }
        dynamic task = Definition((object)service, DateTime.Now);
        root.RegisterTaskDefinition(id, task, 6, sid, null, 3);
    }
}
