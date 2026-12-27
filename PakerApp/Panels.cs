using System;
using System.IO;
using System.Linq;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

public partial class MainWindow
{
    void ChooseDefaults(object sender, RoutedEventArgs e) => Try(() =>
    {
        Associations.Register(Environment.ProcessPath);
        var uri = "ms-settings:defaultapps";
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            uri += "?registeredAppUser=Paker";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
    }, "W ustawieniach Windows wybierz rozszerzenie i zatwierdź program Paker.");

    sealed record Item(string Label, string File, string Target)
    {
        public string Result { get; set; } = "Oczekuje";
    }
    readonly ObservableCollection<Item> jobs = new();
    void InitOptions()
    {
        tasks.ItemsSource = jobs;
        dark.IsChecked = prefs.Dark;
        sevenPath.Text = prefs.Seven;
        rarPath.Text = prefs.Rar;
        weekDay.ItemsSource = new[] { "Poniedziałek", "Wtorek", "Środa", "Czwartek", "Piątek", "Sobota", "Niedziela" };
        monthDay.ItemsSource = Enumerable.Range(1, 31).Select(n => n.ToString()).Append("Ostatni dzień").ToArray();
        FillJobList("");
        maxSize.Text = prefs.Limit.ToString();
        Versions(); Theme(null, null);
    }
    void Versions() { v7.Text = Engine.Version(sevenPath.Text); vr.Text = Engine.Version(rarPath.Text); }
    internal void Theme(object sender, RoutedEventArgs e)
    {
        bool on = dark.IsChecked == true;
        void Set(string key, string day, string night) => Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(on ? night : day));
        Set("Ink", "#18334B", "#F2F6FB"); Set("Canvas", "#EFF3F8", "#101D2D"); Set("Card", "#FFFFFF", "#1A2E43");
        Set("Line", "#C6D4E1", "#455D77"); Set("Muted", "#46617C", "#C4D8EC");
        if (sender != null) Try(() => { prefs.Dark = on; prefs.Save(); }, "Zapisano motyw.");
    }
    void Try(Action a, string text)
    {
        try { a(); status.Text = text; } catch (Exception ex) { Error(ex); }
    }
    void PickTool(object sender, RoutedEventArgs e)
    {
        bool rar = ((Button)sender).Tag != null;
        string tool = rar ? "Rar.exe" : "7z.exe";
        var d = new OpenFileDialog { Filter = tool + "|" + tool };
        if (d.ShowDialog(this) != true) return;
        if (!Path.GetFileName(d.FileName).Equals(tool, StringComparison.OrdinalIgnoreCase)) { status.Text = "Wybierz " + tool; return; }
        (rar ? rarPath : sevenPath).Text = d.FileName;
        Versions();
    }
    void PickDir(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog();
        if (d.ShowDialog(this) == true) (((Button)sender).Tag == null ? source : destination).Text = d.FolderName;
    }
    void SaveOptions(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (!int.TryParse(maxSize.Text, out int n) || n < 1) throw new IOException("Podaj dodatni limit w GiB.");
        prefs.Limit = n; prefs.Rar = rarPath.Text; prefs.Seven = sevenPath.Text;
        prefs.Save(); Versions();
    }, "Zapisano ustawienia narzędzi i limit.");
    void DateError(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        onceDate.SelectedDate = null;
        nextRun.Text = "Wybierz prawidłową datę z kalendarza.";
    }
    void UpdateSchedule(object sender, RoutedEventArgs e)
    {
        if (nextRun == null || frequency.SelectedIndex < 0) return;
        var mode = (BackupMode)frequency.SelectedIndex;
        weekBox.Visibility = mode == BackupMode.Weekly ? Visibility.Visible : Visibility.Collapsed;
        monthBox.Visibility = mode == BackupMode.Monthly ? Visibility.Visible : Visibility.Collapsed;
        dateBox.Visibility = mode == BackupMode.Once ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var selection = CurrentSchedule();
            var date = selection.Next(DateTime.Now);
            nextRun.Text = $"Po zapisaniu najbliższa kopia przypada {date:dd.MM.yyyy} o {date:HH:mm}." +
                (mode == BackupMode.Monthly && selection.MonthDay > 28 ? " Krótsze miesiące bez tego dnia zostaną pominięte." : "");
        }
        catch (IOException ex) { nextRun.Text = ex.Message; }
    }
    BackupJob editing;
    bool filling;
    void FillJobList(string select)
    {
        filling = true;
        jobList.Items.Clear();
        foreach (var item in prefs.Jobs.Prepend(prefs))
            jobList.Items.Add(new ComboBoxItem { Content = item.Id == "" ? "Główna kopia" : item.Label, Tag = item.Id });
        jobList.SelectedIndex = Math.Max(0, jobList.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == select));
        filling = false;
        ShowJob(prefs.FindJob(select) ?? prefs);
    }
    void JobSelected(object s, SelectionChangedEventArgs e)
    {
        if (!filling && jobList.SelectedItem is ComboBoxItem { Tag: string id }) ShowJob(prefs.FindJob(id) ?? prefs);
    }
    internal void ShowJob(BackupJob shown)
    {
        editing = shown;
        source.Text = shown.Source;
        destination.Text = shown.Destination;
        weekDay.SelectedIndex = ((int)shown.Weekday + 6) % 7;
        monthDay.SelectedIndex = shown.MonthDay == 0 ? 31 : shown.MonthDay - 1;
        onceDate.SelectedDate = shown.OnceDate ?? DateTime.Today.AddDays(1);
        at.Text = shown.At;
        frequency.SelectedIndex = (int)shown.Frequency;
        jobName.Text = shown.Label;
        jobName.IsEnabled = removeJob.IsEnabled = shown.Id != "";
        jobExclude.Text = shown.Exclude;
        jobKeep.Text = shown.Keep.ToString();
        jobEncrypt.IsChecked = shown.ProtectedPassword != "";
        jobPass.Clear(); jobPass2.Clear();
        jobPassHint.Text = shown.ProtectedPassword != "" ? "Puste pola = bez zmiany hasła" : "";
        ShowStatus();
        UpdateSchedule(null, null);
    }
    void ShowStatus()
    {
        var last = BackupStatus.Read(editing.Id);
        jobStatus.Text = last == null ? "Brak wykonanych kopii." :
            (last.Ok ? $"Ostatnia kopia udana: {last.LastRun:dd.MM.yyyy HH:mm}" :
            $"Ostatnia próba {last.LastRun:dd.MM.yyyy HH:mm} nieudana: {last.Message.Split('\n')[0]}" +
            (last.LastSuccess == null ? "" : $" • ostatnia udana: {last.LastSuccess:dd.MM.yyyy HH:mm}"));
    }
    internal BackupJob CurrentSchedule() => new()
    {
        Id = editing?.Id ?? "",
        Label = editing is { Id: not "" } ? jobName.Text.Trim() : "",
        At = at.Text.Trim(),
        Frequency = (BackupMode)frequency.SelectedIndex,
        Weekday = (DayOfWeek)((weekDay.SelectedIndex + 1) % 7),
        MonthDay = (monthDay.SelectedIndex + 1) % 32,
        OnceDate = onceDate.SelectedDate
    };
    // Kompletne zadanie z pól formularza, po sprawdzeniu poprawności.
    BackupJob ReadJob()
    {
        ValidateFolders();
        var next = CurrentSchedule();
        next.Source = source.Text;
        next.Destination = destination.Text;
        next.Exclude = jobExclude.Text.Trim();
        Engine.ParseExclude(next.Exclude);
        if (!int.TryParse(jobKeep.Text, out int keep) || keep < 0) throw new IOException("Liczba zachowywanych kopii to 0 lub więcej.");
        next.Keep = keep;
        if (next.Id != "" && next.Label == "") throw new IOException("Podaj nazwę zadania.");
        if (jobEncrypt.IsChecked == true)
        {
            if (jobPass.Password != jobPass2.Password) throw new IOException("Hasła w obu polach muszą być takie same.");
            if (jobPass.Password != "") next.SetPassword(jobPass.Password);
            else if (editing.ProtectedPassword != "") next.ProtectedPassword = editing.ProtectedPassword;
            else throw new IOException("Wpisz hasło kopii albo wyłącz szyfrowanie.");
        }
        // Dwa zadania z tą samą nazwą plików w jednym folderze usuwałyby sobie kopie.
        if (prefs.Jobs.Prepend(prefs).Any(o => o.Id != next.Id && o.Source != "" && (o.Keep > 0 || next.Keep > 0) &&
            string.Equals(Preferences.BackupName(o.Source), Preferences.BackupName(next.Source), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(Path.TrimEndingDirectorySeparator(o.Destination), Path.TrimEndingDirectorySeparator(next.Destination), StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Inne zadanie zapisuje kopie o tej samej nazwie w tym folderze. Wybierz inne miejsce kopii.");
        return next;
    }
    void AddJob(object s, RoutedEventArgs e) => Try(() =>
    {
        var added = new BackupJob { Id = Guid.NewGuid().ToString("N")[..8], Label = "Zadanie " + (prefs.Jobs.Count + 2) };
        prefs.Jobs.Add(added);
        prefs.Save();
        FillJobList(added.Id);
    }, "Uzupełnij nowe zadanie i kliknij Włącz / zmień termin.");
    void RemoveJob(object s, RoutedEventArgs e)
    {
        if (editing.Id == "" || MessageBox.Show(this, "Usunąć zadanie „" + editing.Label + "” i jego harmonogram? Utworzone kopie pozostaną.", "Paker", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Try(() =>
        {
            editing.Schedule(false);
            prefs.Jobs.Remove(editing);
            prefs.Save();
            FillJobList("");
        }, "Usunięto zadanie.");
    }
    void ValidateFolders()
    {
        if (!Directory.Exists(source.Text) || !Directory.Exists(destination.Text) ||
            (destination.Text.TrimEnd('\\') + "\\").StartsWith(source.Text.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Wybierz folder źródłowy i miejsce kopii poza nim.");
    }
    async void Backup(object s, RoutedEventArgs e)
    {
        try
        {
            var now = ReadJob();
            var previous = BackupStatus.Read(now.Id);
            await Work(x =>
            {
                try
                {
                    var made = prefs.Backup(default, now, x);
                    new BackupStatus(DateTime.Now, DateTime.Now, true, made).Write(now.Id);
                    return "Zapisano kopię " + made;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    new BackupStatus(DateTime.Now, previous?.LastSuccess, false, ex.Message).Write(now.Id);
                    throw;
                }
            });
            ShowStatus();
        }
        catch (Exception ex) { Error(ex); }
    }
    void Schedule(object sender, RoutedEventArgs e)
    {
        bool enable = ((Button)sender).Tag == null;
        Try(() =>
        {
            if (!enable) { editing.Schedule(false); return; }
            var next = ReadJob();
            next.Next(DateTime.Now);
            var before = new BackupJob();
            before.Apply(editing);
            editing.Apply(next);
            try
            {
                prefs.Save();
                editing.Schedule(true);
            }
            catch
            {
                editing.Apply(before);
                prefs.Save();
                throw;
            }
            var saved = editing.Id;
            FillJobList(saved);
        }, enable ? "Zapisano harmonogram • " + frequency.Text + " • " + at.Text : "Wyłączono harmonogram.");
    }
    async void CheckUpdates(object s, RoutedEventArgs e)
    {
        updates.IsEnabled = false;
        status.Text = "Sprawdzam najnowsze wydanie…";
        try
        {
            var tag = await Extras.LatestTag();
            if (!Extras.Newer(Extras.Current, tag)) status.Text = $"Masz aktualną wersję ({Extras.Current}).";
            else if (MessageBox.Show(this, "Dostępna jest wersja " + tag + ". Otworzyć stronę pobierania?", "Paker", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Try(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Extras.Releases) { UseShellExecute = true }), "Otwarto stronę wydań.");
        }
        catch (Exception ex) { status.Text = "Nie udało się sprawdzić aktualizacji: " + ex.Message; }
        finally { updates.IsEnabled = true; }
    }
    void Shell(object sender, RoutedEventArgs e)
    {
        bool on = ((Button)sender).Tag == null;
        Try(() => Preferences.Shell(on), on ? "Dodano polecenia do menu." : "Usunięto polecenia Pakera.");
    }
    void ReportView(object s, RoutedEventArgs e) => ShowText("Raport odzysku", report == "" ? "Brak raportu. Uruchom odzyskiwanie." : report);
    void History(object s, RoutedEventArgs e) => Try(() => ShowText("Historia", File.Exists(Preferences.Log) ? string.Join("\n", File.ReadLines(Preferences.Log).TakeLast(500)) : "Brak historii."), "Historia w " + Preferences.Log);
    void ShowText(string title, string text)
    {
        var box = new TextBox { Text = text, IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dock = new DockPanel { Margin = new Thickness(16) };
        var save = new Button { Content = "Zapisz jako TXT", Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(save, Dock.Bottom); dock.Children.Add(save); dock.Children.Add(box);
        var win = new Window { Title = title, Owner = this, Width = 740, Height = 510, Content = dock, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        save.Click += (_, _) =>
        {
            var d = new SaveFileDialog { FileName = title + ".txt", Filter = "Tekst|*.txt" };
            if (d.ShowDialog(win) == true) Try(() => File.WriteAllText(d.FileName, text), "Zapisano raport.");
        };
        win.ShowDialog();
    }
    void Enqueue(object sender, RoutedEventArgs e)
    {
        string kind = ((Button)sender).Tag as string;
        var files = Pick();
        if (files.Length == 0) return;
        string dir = "", ext = "";
        if (kind != null)
        {
            var d = new OpenFolderDialog { Title = "Katalog wynikowy" };
            if (d.ShowDialog(this) != true) return;
            dir = d.FolderName;
            if (kind == "c")
            {
                var formatPicker = new ComboBox { ItemsSource = new[] { "zip", "7z", "rar" }, SelectedIndex = 0, Margin = new Thickness(16) };
                var ok = new Button { Content = "Wybierz format", Margin = new Thickness(16, 0, 16, 16) };
                var win = new Window
                {
                    Owner = this,
                    Title = "Format docelowy",
                    Width = 330,
                    SizeToContent = SizeToContent.Height,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = new StackPanel { Children = { formatPicker, ok } }
                };
                ok.Click += (_, _) => win.DialogResult = true;
                if (win.ShowDialog() != true) return;
                ext = "." + formatPicker.SelectedItem;
            }
        }
        foreach (string f in files) AddTask(kind, f, dir, ext);
    }
    Item AddTask(string kind, string f, string dir, string ext)
    {
        string dest = "";
        if (kind != null)
        {
            string prefix = Path.Combine(dir, Engine.Name(f) + (kind == "x" ? " - wypakowane" : " - konwersja"));
            dest = prefix + ext;
            for (int i = 2; Path.Exists(dest) || jobs.Any(j => string.Equals(j.Target, dest, StringComparison.OrdinalIgnoreCase)); i++) dest = prefix + " " + i + ext;
        }
        var item = new Item(kind switch { "x" => "Wypakuj", "c" => "Konwersja", _ => "Test" }, f, dest);
        jobs.Add(item);
        return item;
    }
    void DropTasks(object s, RoutedEventArgs e)
    {
        foreach (var j in tasks.SelectedItems.Cast<Item>().ToArray()) jobs.Remove(j);
    }
    async void StartBatch(object s, RoutedEventArgs e) => await RunQueue(jobs.ToArray());
    async System.Threading.Tasks.Task RunQueue(Item[] chosen)
    {
        var pending = chosen.Where(j => j.Result != "Gotowe").ToArray();
        if (pending.Length == 0) { status.Text = "Dodaj nowe zadania."; return; }
        int errors = 0;
        await Work(x =>
        {
            foreach (var item in pending)
            {
                Dispatcher.Invoke(() => { item.Result = "W toku"; tasks.Items.Refresh(); tasks.ScrollIntoView(item); });
                string result = "Gotowe";
                try
                {
                    if (item.Label == "Test") x.Test(item.File);
                    else if (item.Label == "Wypakuj") x.Extract(item.File, item.Target);
                    else x.ConvertArchive(item.File, item.Target);
                }
                catch (OperationCanceledException) { result = "Anulowano"; throw; }
                catch (Exception ex) { result = ex.Message.Split('\n')[0]; errors++; Preferences.Record(item.File + " — " + ex.Message); }
                finally { Dispatcher.Invoke(() => { item.Result = result; tasks.Items.Refresh(); }); }
            }
            return $"Zakończono kolejkę   •   poprawne {pending.Length - errors}   •   błędy {errors}";
        }, batchKey.Password);
        batchKey.Clear();
    }
}

