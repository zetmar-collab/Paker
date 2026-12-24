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
        source.Text = prefs.Source;
        destination.Text = prefs.Destination;
        at.Text = prefs.At;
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
    Preferences BackupOptions()
    {
        if (!Directory.Exists(source.Text) || !Directory.Exists(destination.Text) ||
            (destination.Text.TrimEnd('\\') + "\\").StartsWith(source.Text.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Wybierz folder źródłowy i miejsce kopii poza nim.");
        if (!TimeOnly.TryParseExact(at.Text, "HH:mm", out var time)) throw new IOException("Podaj godzinę w formacie HH:mm.");
        return new Preferences
        {
            Source = source.Text,
            Destination = destination.Text,
            At = time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            Tools = new(prefs.Tools),
            Seven = prefs.Seven,
            Rar = prefs.Rar,
            Limit = prefs.Limit,
            Dark = prefs.Dark
        };
    }
    async void Backup(object s, RoutedEventArgs e)
    {
        try
        {
            var oneTime = BackupOptions();
            var src = oneTime.Source;
            var target = Path.Combine(oneTime.Destination, Path.GetFileName(src) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".7z");
            await Work(x => "Zapisano kopię " + x.Create(target, [src], 5, 0));
        }
        catch (Exception ex) { Error(ex); }
    }
    void Schedule(object sender, RoutedEventArgs e)
    {
        bool enable = ((Button)sender).Tag == null;
        Try(() =>
        {
            if (!enable) { prefs.Schedule(false); return; }
            var next = BackupOptions();
            next.Save();
            try { next.Schedule(true); }
            catch { prefs.Save(); throw; }
            prefs.Source = next.Source; prefs.Destination = next.Destination; prefs.At = next.At;
        }, enable ? "Zaplanowano kopię dzienną o " + at.Text : "Wyłączono harmonogram.");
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
        foreach (string f in files)
        {
            string dest = "";
            if (kind != null)
            {
                string prefix = Path.Combine(dir, Engine.Name(f) + (kind == "x" ? " - wypakowane" : " - konwersja"));
                dest = prefix + ext;
                for (int i = 2; Path.Exists(dest) || jobs.Any(j => string.Equals(j.Target, dest, StringComparison.OrdinalIgnoreCase)); i++) dest = prefix + " " + i + ext;
            }
            jobs.Add(new(kind switch { "x" => "Wypakuj", "c" => "Konwersja", _ => "Test" }, f, dest));
        }
    }
    void DropTasks(object s, RoutedEventArgs e)
    {
        foreach (var j in tasks.SelectedItems.Cast<Item>().ToArray()) jobs.Remove(j);
    }
    async void StartBatch(object s, RoutedEventArgs e)
    {
        var pending = jobs.Where(j => j.Result != "Gotowe").ToArray();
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

