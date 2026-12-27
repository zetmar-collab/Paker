using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Microsoft.Win32;

public partial class MainWindow : Window
{
    [STAThread]
    public static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (args is ["--selftest"]) return Checks.Run();
        if (args is ["--register"])
        {
            try { Associations.Register(Environment.ProcessPath); return 0; }
            catch (Exception ex) { Preferences.Record(ex.Message); return 1; }
        }
        if (args.Length is 1 or 2 && args[0] == "--backup") return BackgroundBackup(args.Length == 2 ? args[1] : "");
        if (args is ["--notify", var note])
        {
            MessageBox.Show(note, "Paker • kopia zapasowa", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 0;
        }
        if (args is ["--uninstall"]) return Integration.Uninstall();
        bool shared = args.Length > 1 && args[0] is "--pack" or "--here";
        SingleInstance single = null;
        if (shared)
        {
            var paths = args.Skip(1).Select(Path.GetFullPath);
            single = SingleInstance.Claim(Integration.PipeName);
            if (single == null && SingleInstance.Send(Integration.PipeName, args[0] + "|" + string.Join("|", paths))) return 0;
        }
        using var owned = single;
        var w = new MainWindow();
        single?.Listen(message =>
        {
            var parts = message.Split('|');
            if (parts[0] is "--pack" or "--here")
                w.Dispatcher.InvokeAsync(() => { w.Accept(parts[0], parts[1..]); w.Activate(); });
        });
        w.Loaded += async (_, _) =>
        {
            var discovery = w.Discover();
            var repair = Task.Run(() => Integration.Repair(w.prefs));
            if (Preferences.Damaged != null)
                MessageBox.Show(w, "Plik ustawień był uszkodzony, więc wczytano domyślne. Kopia uszkodzonego pliku:\n" + Preferences.Damaged, "Paker", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (args is ["--manager"]) { w.Page(w.manage, null); return; }
            if (args.Length == 0) return;
            try
            {
                if (shared) w.Accept(args[0], args.Skip(1).Select(Path.GetFullPath).ToArray());
                else
                {
                    string f = Path.GetFullPath(args.Last());
                    if (Directory.Exists(f)) w.Queue([f]);
                    else if (File.Exists(f))
                    {
                        if (!File.Exists(w.prefs.Seven) || Engine.NativeKey(f) != "") await discovery;
                        await w.SelectFile(f);
                        if (args[0] == "--unpack" && w.rows.Length > 0) w.Unpack(null, null);
                    }
                }
            }
            catch (Exception e) { w.Error(e); }
        };
        return new Application().Run(w);
    }
    static int BackgroundBackup(string id)
    {
        if (Preferences.Load().RunBackup(id)) return 0;
        // Osobny proces, aby otwarte powiadomienie nie blokowało następnych uruchomień zadania.
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
        start.ArgumentList.Add("--notify");
        start.ArgumentList.Add("Automatyczna kopia nie powstała.\n" + (BackupStatus.Read(id)?.Message.Split('\n')[0] ?? "Sprawdź Historię w Pakerze."));
        try { System.Diagnostics.Process.Start(start); }
        catch (System.ComponentModel.Win32Exception e) { Preferences.Record(e.Message); }
        return 1;
    }
    System.Windows.Threading.DispatcherTimer hereTimer;
    readonly List<Item> here = new();
    // Pliki z menu Eksploratora: także te dosłane przez kolejne uruchomienia.
    void Accept(string verb, string[] paths)
    {
        if (verb == "--pack")
        {
            if (job == null) Page(make, null);
            Queue(paths);
            return;
        }
        if (job == null) Page(batch, null);
        foreach (var f in paths.Where(File.Exists)) here.Add(AddTask("x", f, Path.GetDirectoryName(f), ""));
        hereTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        hereTimer.Stop();
        hereTimer.Tick -= HereTick;
        hereTimer.Tick += HereTick;
        hereTimer.Start();
    }
    void HereTick(object s, EventArgs e)
    {
        if (job != null) return;
        hereTimer.Stop();
        var mine = here.ToArray();
        here.Clear();
        _ = RunQueue(mine); // tylko pliki z Eksploratora, nie reszta kolejki
    }
    readonly Preferences prefs = Preferences.Load();
    readonly HashSet<string> sources = new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource job;
    string file, folder = "", report = "";
    string passwordFile, passwordUsed = "";
    Entry[] rows = [];
    public MainWindow()
    {
        InitializeComponent();
        versionText.Text = Extras.Current.ToString(2);
        InitOptions();
        Page(make, null);
        Closing += (_, e) => { if (job != null) { e.Cancel = true; job.Cancel(); } };
    }
    void Page(object sender, RoutedEventArgs e)
    {
        foreach (var (button, page) in new (Button, FrameworkElement)[] { (make, create), (manage, existing), (batch, queuePage), (catalog, catalogPage), (options, settings) })
        {
            bool active = button == sender;
            page.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            button.Background = button.BorderBrush = active ? Brushes.Teal : new SolidColorBrush(Color.FromRgb(33, 62, 89));
        }
        status.Text = sender == make ? "Gotowy do pakowania" : sender == manage ? "Podaj hasło przed otwarciem zaszyfrowanego archiwum. Kliknij folder dwukrotnie, aby go otworzyć." : sender == batch ? "Zadania są wykonywane po kolei. Błąd jednego nie zatrzymuje pozostałych." : "Ustawienia dotyczą bieżącego użytkownika Windows.";
    }
    void Error(Exception e)
    {
        status.Text = "Operacja nie powiodła się.";
        Preferences.Record(e.Message);
        MessageBox.Show(this, e.Message, "Paker", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    async Task<bool> Work(Func<Engine, string> action, string password = "", Action done = null)
    {
        if (job != null) return false;
        using var current = new CancellationTokenSource();
        job = current;
        nav.IsEnabled = panel.IsEnabled = false;
        progress.Visibility = cancel.Visibility = Visibility.Visible;
        progress.IsIndeterminate = true;
        status.Text = "Trwa przetwarzanie…";
        var engine = prefs.Build(current.Token);
        engine.Password = password;
        var warnings = new List<string>();
        engine.Warning = warnings.Add;
        long last = 0;
        engine.Progress = (phase, pct, bytes, sec) =>
        {
            long now = Environment.TickCount64;
            if (now - last < 85 && pct != 100) return;
            last = now;
            Dispatcher.InvokeAsync(() =>
            {
                if (job != current) return;
                progress.IsIndeterminate = pct < 0;
                progress.Value = Math.Max(0, pct);
                status.Text = pct < 0 ? phase + "…" : $"{phase}   {pct}%";
                if (sec >= 1 && bytes > 0 && pct > 0 && pct < 100)
                {
                    var remaining = TimeSpan.FromSeconds(Math.Min(864000, sec * (100 - pct) / pct));
                    status.Text += $"   •   około {bytes * pct / 104857600d / sec:F1} MiB/s   •   pozostało ok. {remaining:g}";
                }
            });
        };
        try
        {
            var result = await Task.Run(() => action(engine));
            status.Text = result.Split('\n')[0];
            Preferences.Record(status.Text);
            if (result.Contains('\n')) MessageBox.Show(this, result, "Paker");
            done?.Invoke();
            return true;
        }
        catch (OperationCanceledException) { status.Text = "Anulowano operację."; return false; }
        catch (Exception ex) { Error(ex); return false; }
        finally
        {
            if (engine.Report != "") report = engine.Report;
            engine.Password = "";
            job = null;
            nav.IsEnabled = panel.IsEnabled = true;
            progress.IsIndeterminate = false;
            progress.Visibility = Visibility.Hidden; cancel.Visibility = Visibility.Collapsed;
            if (warnings.Count > 0)
            {
                warnings.ForEach(Preferences.Record);
                MessageBox.Show(this, string.Join("\n", warnings.Take(4)), "Paker • porządkowanie");
            }
        }
    }
    void Cancel(object s, RoutedEventArgs e) => job?.Cancel();
    void FormatChanged(object s, SelectionChangedEventArgs e)
    {
        if (volume == null) return;
        volume.IsEnabled = format.SelectedIndex < 3;
        bool custom = format.SelectedIndex == 4;
        customPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        encryptPanel.Visibility = format.SelectedIndex >= 4 ? Visibility.Collapsed : Visibility.Visible;
        profileHint.Visibility = format.SelectedIndex >= 5 ? Visibility.Visible : Visibility.Collapsed;
        level.IsEnabled = format.SelectedIndex < 5 || format.SelectedIndex >= 11;
        if (format.SelectedIndex >= 5) profileHint.Text = "Program zewnętrzny • " + Profile + "   |   Bez podziału i hasła. Dostępność sprawdzisz w zakładce Pakery.";
        cipherHint.Text = format.SelectedIndex switch { 0 => "ZIP ujawnia nazwy plików. Użyj znaków ASCII.", 2 => "RAR szyfruje nazwy plików. Użyj znaków ASCII.", _ => "Opcjonalne  •  z hasłem również nazwy plików są szyfrowane." };
    }
    void Queue(string[] items)
    {
        foreach (var f in items) if (sources.Add(f)) inputs.Items.Add(f);
        hint.Visibility = inputs.Items.Count == 0 ? Visibility.Visible : Visibility.Hidden;
        status.Text = "Liczba źródeł w kolejce – " + inputs.Items.Count;
    }
    void Dropped(object s, DragEventArgs e)
    {
        if (job != null || e.Data.GetData(DataFormats.FileDrop) is not string[] items) return;
        if (create.IsVisible) Queue(items);
        else if (existing.IsVisible && items.Length == 1 && File.Exists(items[0])) _ = SelectFile(items[0]);
        else if (queuePage.IsVisible) foreach (var f in items.Where(File.Exists)) jobs.Add(new("Test", f, ""));
    }
    string[] Pick()
    {
        var dialog = new OpenFileDialog { Multiselect = true };
        return dialog.ShowDialog(this) == true ? dialog.FileNames : [];
    }
    void Files(object s, RoutedEventArgs e) => Queue(Pick());
    void Folder(object s, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Multiselect = true };
        if (dialog.ShowDialog(this) == true) Queue(dialog.FolderNames);
    }
    void Remove(object s, RoutedEventArgs e)
    {
        foreach (var item in inputs.SelectedItems.Cast<string>().ToArray()) { sources.Remove(item); inputs.Items.Remove(item); }
        Queue([]);
    }
    void Clear(object s, RoutedEventArgs e) { inputs.Items.Clear(); sources.Clear(); Queue([]); }
    string Save(string name, string ext)
    {
        var dialog = new SaveFileDialog { FileName = name + (ext == null ? "" : "." + ext), DefaultExt = ext == null ? "" : "." + ext, Filter = ext == null ? "ZIP|*.zip|7z|*.7z|RAR|*.rar" : $"{ext.ToUpperInvariant()}|*.{ext}", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return null;
        ext ??= new[] { "zip", "7z", "rar" }[dialog.FilterIndex - 1];
        return dialog.FileName.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase) ? dialog.FileName : dialog.FileName + "." + ext;
    }
    void IconPick(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "Ikony|*.ico" };
        if (d.ShowDialog(this) == true) ico.Text = d.FileName;
    }
    void IconClear(object s, RoutedEventArgs e) => ico.Text = "";
    string Profile => format.SelectedIndex switch
    {
        5 => "tar.exe",
        6 => "arj32.exe",
        7 => "lha32.exe",
        8 => "uc.exe",
        9 => "WinAce.exe",
        10 => "pkzip.exe",
        11 => "zip.exe",
        12 => "7zG.exe",
        _ => ""
    };
    bool Available(string key)
    {
        if (key == "" || File.Exists(prefs.Tools.GetValueOrDefault(key))) return true;
        Page(catalog, null);
        status.Text = "Brak " + key + ". Wskaż program lub sprawdź źródło.";
        toolGrid.SelectedItem = providers.FirstOrDefault(x => x.Exe == key);
        if (toolGrid.SelectedItem != null) toolGrid.ScrollIntoView(toolGrid.SelectedItem);
        return false;
    }
    void GeneratePassword(object s, RoutedEventArgs e)
    {
        var generated = Extras.NewPassword();
        secret.Password = secret2.Password = generated;
        ShowText("Nowe hasło — zapisz je, zanim utworzysz archiwum", generated);
    }
    async void Pack(object s, RoutedEventArgs e)
    {
        var items = sources.ToArray();
        if (items.Length == 0) { status.Text = "Najpierw dodaj pliki lub foldery."; return; }
        int size = 0;
        if (volume.IsEnabled && volume.Text != "Bez podziału" && (!int.TryParse(volume.Text.Replace("MiB", "").Trim(), out size) || size < 1))
        {
            status.Text = "Wpisz dodatnią liczbę całkowitą w MiB lub wybierz „Bez podziału”."; return;
        }
        string key = Profile;
        bool encrypts = format.SelectedIndex < 4;
        if (encrypts && secret.Password != secret2.Password) { status.Text = "Hasła w obu polach muszą być takie same."; return; }
        string[] exclude;
        try { exclude = Engine.ParseExclude(excludeBox.Text); }
        catch (IOException ex) { status.Text = ex.Message; return; }
        if (!Available(key)) return;
        var target = Save(items.Length == 1 ? Engine.SuggestName(items[0]) : "Archiwum", new[] { "zip", "7z", "rar", "exe", "exe", "tar", "arj", "lzh", "uc2", "ace", "zip", "zip", "7z" }[format.SelectedIndex]);
        int compression = new[] { 0, 1, 5, 9 }[level.SelectedIndex];
        Sfx custom = format.SelectedIndex == 4 ? new(sfxTitle.Text, sfxText.Text, sfxFolder.Text, ico.Text) : null;
        bool sum = checksum.IsChecked == true;
        if (target != null && await Work(x =>
        {
            x.ProviderKey = key;
            x.Custom = custom;
            x.Exclude = exclude;
            var made = x.Create(target, items, compression, size);
            if (sum)
                try { Extras.WriteChecksum(x.Created); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { x.Warning?.Invoke("Archiwum gotowe, ale nie zapisano sumy SHA-256: " + ex.Message); }
            return "Utworzono i przetestowano " + made;
        }, encrypts ? secret.Password : "")) { secret.Clear(); secret2.Clear(); }
    }
    async void Open(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "Archiwa|*.7z;*.rar;*.zip;*.exe;*.001;*.arj;*.lzh;*.lha;*.tar;*.ace;*.uc2;*.gz;*.tgz;*.bz2;*.xz;*.txz;*.iso;*.cab|Wszystkie pliki|*.*" };
        if (d.ShowDialog(this) == true) await SelectFile(d.FileName);
    }
    async void Reload(object s, RoutedEventArgs e) { if (file != null) await SelectFile(file); }
    async Task SelectFile(string name)
    {
        Page(manage, null);
        // Hasło wpisane dla innego archiwum nie może po cichu trafić do następnej operacji.
        if (passwordFile != null && passwordFile != name && access.Password == passwordUsed) access.Clear();
        passwordFile = name;
        passwordUsed = access.Password;
        path.Text = file = name;
        path.ToolTip = file;
        rows = []; report = ""; folder = ""; search.Clear();
        entries.ItemsSource = null;
        actions.IsEnabled = true;
        delete.IsEnabled = add.IsEnabled = false;
        var native = Engine.NativeKey(name);
        nativeList.Visibility = native == "" ? Visibility.Collapsed : Visibility.Visible;
        nativeList.Text = "";
        entries.Visibility = native == "" ? Visibility.Visible : Visibility.Collapsed;
        convertBtn.IsEnabled = search.IsEnabled = extractSelected.IsEnabled = native == "";
        repairBtn.IsEnabled = native == "" && !Engine.IsStream(name);
        pkExtract.Visibility = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(prefs.Tools.GetValueOrDefault("pkunzip.exe")) ? Visibility.Visible : Visibility.Collapsed;
        if (native != "")
        {
            if (!Available(native)) { actions.IsEnabled = false; return; }
            string text = "";
            await Work(x => { text = x.Legacy(name, "l"); return "Lista programu " + native; }, "", () => nativeList.Text = text);
            return;
        }
        Entry[] data = [];
        await Work(x =>
        {
            data = x.Inspect(name);
            return $"Elementy: {data.Length:N0}   •   {data.Sum(r => r.Size):N0} B";
        }, access.Password, () =>
        {
            rows = data;
            delete.IsEnabled = add.IsEnabled = Engine.Editable(name) && !rows.Any(r => r.Locked);
            Browse();
        });
    }
    void Browse()
    {
        if (entries == null) return;
        crumb.Text = folder == "" ? "Katalog główny" : folder;
        if (search.Text != "")
        {
            entries.ItemsSource = rows.Where(r => r.Path.Contains(search.Text, StringComparison.OrdinalIgnoreCase)).ToArray();
            return;
        }
        var found = new Dictionary<string, Entry>();
        foreach (var row in rows)
        {
            if (!row.Path.StartsWith(folder, StringComparison.Ordinal)) continue;
            int pos = row.Path.IndexOf('\\', folder.Length);
            if (pos < 0) found[row.Path] = row;
            else
            {
                string prefix = row.Path[..pos];
                found.TryAdd(prefix, new Entry(prefix, 0, "", true, false, ""));
            }
        }
        entries.ItemsSource = found.Values.OrderByDescending(r => r.Folder).ThenBy(r => r.Name).ToArray();
    }
    async void OpenEntry(object s, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (entries.SelectedItem is not Entry entry) return;
        if (entry.Folder) { folder = entry.Path + "\\"; search.Clear(); Browse(); return; }
        if (!Extras.SafeToPreview(entry.Name)) { status.Text = "Tego typu pliku nie otwieram z podglądu. Użyj „Wypakuj zaznaczone” i oceń go sam."; return; }
        var dest = Path.Combine(Integration.PreviewRoot, Guid.NewGuid().ToString("N"));
        var source = file;
        if (await Work(x => { Directory.CreateDirectory(Integration.PreviewRoot); x.Extract(source, dest, [entry.Path]); return "Otwieram podgląd: " + entry.Name; }, access.Password))
        {
            var extracted = Engine.IsStream(source) && !File.Exists(Path.Combine(dest, entry.Path)) ? Directory.GetFiles(dest).FirstOrDefault() : Path.Combine(dest, entry.Path);
            Try(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(extracted) { UseShellExecute = true }), "Podgląd: " + entry.Name);
        }
    }
    void Up(object s, RoutedEventArgs e)
    {
        string parent = Path.GetDirectoryName(folder.TrimEnd('\\'));
        folder = string.IsNullOrEmpty(parent) ? "" : parent + "\\";
        search.Clear(); Browse();
    }
    void Search(object s, TextChangedEventArgs e) => Browse();
    async void Test(object s, RoutedEventArgs e) => await Work(x => { x.Test(file); return "Test zakończony. Nie wykryto błędów."; }, access.Password);
    async void Unpack(object s, RoutedEventArgs e)
    {
        string[] selected = null;
        if (s == extractSelected)
        {
            selected = entries.SelectedItems.Cast<Entry>().Select(x => x.Path).ToArray();
            if (selected.Length == 0) { status.Text = "Zaznacz elementy do wypakowania."; return; }
        }
        var d = new OpenFolderDialog { Title = "Wybierz miejsce na nowy folder z wypakowanymi plikami" };
        if (d.ShowDialog(this) != true) return;
        var dest = Path.Combine(d.FolderName, Engine.Name(file) + " - wypakowane");
        for (int i = 2; Path.Exists(dest); i++) dest = Path.Combine(d.FolderName, Engine.Name(file) + " - wypakowane " + i);
        string key = s == pkExtract ? "pkunzip.exe" : Engine.NativeKey(file);
        if (key != "" && MessageBox.Show(this, "Wypakowanie przez " + key + " działa poza kontrolą ścieżek Pakera. Limit rozmiaru zostanie sprawdzony dopiero po wypakowaniu. Kontynuować dla zaufanego archiwum?", "Paker", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await Work(x => { if (key == "") x.Extract(file, dest, selected); else x.Legacy(file, "x", dest, key); return "Wypakowano do " + dest; }, access.Password);
    }
    async void Repair(object s, RoutedEventArgs e)
    {
        var ext = Engine.Editable(file) ? Path.GetExtension(file)[1..].ToLowerInvariant() : "7z";
        var target = Save(Engine.Name(file) + " - odzyskane", ext);
        if (target == null) return;
        report = "";
        await Work(x => x.Repair(file, target), access.Password);
        if (report != "") ReportView(null, null);
    }
    async void ConvertFile(object s, RoutedEventArgs e)
    {
        var target = Save(Engine.Name(file) + " - konwersja", null);
        if (target == null) return;
        bool encrypt = true;
        if (access.Password != "")
        {
            var answer = MessageBox.Show(this, "Zaszyfrować nowe archiwum hasłem wpisanym w Menedżerze?\nTak — zaszyfruj. Nie — zapisz bez hasła.", "Paker", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            encrypt = answer == MessageBoxResult.Yes;
        }
        await Work(x => "Zapisano " + x.ConvertArchive(file, target, encrypt), access.Password);
    }
    async void Checksum(object s, RoutedEventArgs e)
    {
        var source = file;
        string hash = "";
        if (await Work(x => { hash = Extras.Sha256(source); return "Obliczono SHA-256"; }))
            ShowText("Suma SHA-256", hash + " *" + Path.GetFileName(source));
    }
    void Add(object s, RoutedEventArgs e) => Change(Pick(), false);
    void Delete(object s, RoutedEventArgs e) => Change(entries.SelectedItems.Cast<Entry>().Select(x => x.Path).ToArray(), true);
    async void Change(string[] items, bool remove)
    {
        if (items.Length == 0) { status.Text = "Wybierz elementy."; return; }
        if (MessageBox.Show(this, (remove ? "Usunąć zaznaczone elementy wraz z zawartością?" : "Dodać pliki do katalogu głównego i zastąpić istniejące o takich samych nazwach?") + "\nZachowam kopię .bak obok oryginału.", "Paker", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        string backup = "";
        if (await Work(x => { backup = x.Change(file, items, remove); return "Zapisano zmiany. Kopia oryginału w " + backup; }))
        {
            await SelectFile(file);
            status.Text = "Zapisano zmiany. Kopia: " + backup + (rows.Length == 0 ? " • Odśwież widok." : "");
        }
    }
}
