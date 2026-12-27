using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class Checks
{
    public static int Run()
    {
        var root = Directory.CreateTempSubdirectory("paker-test").FullName;
        var log = new StringBuilder();
        var engine = new Engine(default);
        int errors = 0;
        try
        {
            Preferences.HomeOverride = Path.Combine(root, "home");
            var window = new MainWindow();
            var panel = (FrameworkElement)window.Content;
            panel.Measure(new Size(920, 640));
            panel.Arrange(new Rect(0, 0, 920, 640));
            panel.UpdateLayout();
            var bitmap = new RenderTargetBitmap(920, 640, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(panel);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(Path.Combine(AppContext.BaseDirectory, "preview.png"))) encoder.Save(output);
            void Show(string pageName)
            {
                panel.Measure(new Size(920, 640));
                panel.Arrange(new Rect(0, 0, 920, 640));
                panel.UpdateLayout();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                panel.UpdateLayout();
                var shot = new RenderTargetBitmap(920, 640, 96, 96, PixelFormats.Pbgra32);
                shot.Render(panel);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(shot));
                using var output = File.Create(Path.Combine(AppContext.BaseDirectory, pageName + ".png"));
                png.Save(output);
            }
            // Formularz harmonogramu musi mieć pełne listy i oddawać to, co pokazuje.
            var shownJob = new BackupJob { Frequency = BackupMode.Weekly, Weekday = DayOfWeek.Friday, MonthDay = 0, At = "07:15" };
            window.ShowJob(shownJob);
            var read = window.CurrentSchedule();
            if (window.weekDay.Items.Count == 7 && window.monthDay.Items.Count == 32 && read.Weekday == DayOfWeek.Friday && read.MonthDay == 0 && read.At == "07:15")
                log.AppendLine("Formularz harmonogramu OK");
            else { log.AppendLine("BŁĄD Formularz harmonogramu"); errors++; }
            window.ShowJob(new Preferences());
            window.format.SelectedIndex = 4;
            Show("creator");
            window.manage.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.entries.ItemsSource = new[] { new Entry("Dokumenty", 0, "", true, false, ""), new Entry("Plik.txt", 43, "2026-01-01", false, false, "") };
            Show("manager");
            window.batch.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Show("batch");
            window.catalog.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var catalog = Catalog.New();
            var detected = Catalog.Scan(new Preferences());
            foreach (var p in catalog) if (detected.TryGetValue(p.Exe, out string location)) { p.Location = location; p.Online = "Na dysku"; }
            window.toolGrid.ItemsSource = catalog;
            window.scanState.Text = "Wykryto narzędzia lokalne";
            Show("catalog");
            window.options.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.source.Clear();
            window.destination.Clear();
            window.frequency.SelectedIndex = 1;
            window.weekDay.SelectedIndex = 4;
            window.dark.IsChecked = true;
            window.Theme(null, null);
            Show("settings");
            window.settings.ScrollToEnd();
            window.frequency.SelectedIndex = 2;
            window.monthDay.SelectedIndex = 31;
            Show("schedule");
            window.frequency.SelectedIndex = 3;
            Show("once");
            var folder = Directory.CreateDirectory(Path.Combine(root, "żółć")).FullName;
            var data = new byte[2200000];
            new Random(5).NextBytes(data);
            File.WriteAllBytes(Path.Combine(folder, "plik ę.bin"), data);
            var extra = Path.Combine(root, "drugi.txt");
            File.WriteAllText(extra, "abcd");
            foreach (string format in new[] { "zip", "7z", "rar", "exe", "split.zip", "split.7z", "split.rar" })
            {
                try
                {
                    bool multi = format.StartsWith("split");
                    var archive = engine.Create(Path.Combine(root, "plik." + format), [folder, extra], 1, multi ? 1 : 0);
                    var list = engine.List(archive);
                    if (!list.Contains(@"żółć\plik ę.bin") || !list.Contains("drugi.txt")) throw new Exception(string.Join(",", list));
                    if (multi && !Engine.Multi(archive)) throw new Exception("No volumes");
                    var dest = archive + "-out";
                    engine.Extract(archive, dest);
                    if (!File.ReadAllBytes(Path.Combine(dest, "żółć", "plik ę.bin")).SequenceEqual(data)) throw new Exception("Mismatch");
                    if (Engine.Editable(archive))
                    {
                        engine.Change(archive, ["drugi.txt"], true);
                        if (engine.List(archive).Contains("drugi.txt")) throw new Exception("Delete failed");
                        engine.Change(archive, [extra], false);
                        if (!engine.List(archive).Contains("drugi.txt")) throw new Exception("Add failed");
                        {
                            var bytes = File.ReadAllBytes(archive);
                            bytes[14000] ^= 1;
                            File.WriteAllBytes(archive, bytes);
                            try { engine.Test(archive); throw new Exception("Damage missed"); } catch (IOException) { }
                        }
                        var copy = Path.Combine(root, "copy." + format);
                        var message = engine.Repair(archive, copy);
                        if (!engine.List(copy).Contains("drugi.txt")) throw new Exception("Recovery incomplete");
                        if (format != "rar" && !message.Contains("częściowy")) throw new Exception("Missing warning");
                    }
                    log.AppendLine(format + " OK");
                }
                catch (Exception e) { log.AppendLine(format + " " + e); errors++; }
            }
            errors += Regression.Run(root, extra, folder, log);
            errors += FeatureTests.Run(root, log);
        }
        finally
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "checks.log"), log.ToString());
            Directory.Delete(root, true);
        }
        return errors;
    }
}


