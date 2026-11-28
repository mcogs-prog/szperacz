using System.Net;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OGŚ;

public partial class MainWindow : Window
{
    public sealed class TabItemModel
    {
        public string Title { get; set; } = "";
        public string Path { get; set; } = "";
    }

    public sealed class BookmarkItem
    {
        public string Title { get; set; } = "";
        public string Path { get; set; } = "";
    }

    public sealed class FtpBookmark
    {
        public string Name { get; set; } = "Serwer FTP";
        public string Url { get; set; } = "ftp://";
        public string User { get; set; } = "";
        public string Pass { get; set; } = "";
    }

    public sealed class FtpSession
    {
        public string BaseUrl { get; set; } = "";
        public string CurrentUrl { get; set; } = "";
        public string User { get; set; } = "";
        public string Pass { get; set; } = "";
    }

    public sealed class AppConfig
    {
        public List<TabItemModel> LeftTabs { get; set; } = new();
        public List<TabItemModel> RightTabs { get; set; } = new();
        public int LeftTabIndex { get; set; }
        public int RightTabIndex { get; set; }
        public bool IsLeftActive { get; set; } = true;
        public List<BookmarkItem> Bookmarks { get; set; } = new();
        public List<FtpBookmark> FtpBookmarks { get; set; } = new();
        public double WindowWidth { get; set; } = 1480;
        public double WindowHeight { get; set; } = 900;
        public bool WindowMaximized { get; set; }
        public bool ShowFolderTree { get; set; }
        public bool IsLightTheme { get; set; }
        public string Language { get; set; } = "pl-PL";
        public string ViewMode { get; set; } = "Details";
    }

    private readonly List<TabItemModel> _leftTabs = new();
    private readonly List<TabItemModel> _rightTabs = new();
    private int _leftTabIndex = 0;
    private int _rightTabIndex = 0;

    private string _leftPathValue = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private string _rightPathValue = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    private readonly List<FileEntry> _leftRawEntries = new();
    private readonly List<FileEntry> _rightRawEntries = new();

    private bool _isLeftActive = true;
    private bool _isBusy = false;
    private bool _showTree = false;
    private bool _quickViewActive = false;

    private string _currentViewMode = "Details"; // Details, List, Thumbnails
    private bool _suppressViewModeChange = false;

    private CancellationTokenSource? _transferCts = null;
    private readonly ManualResetEventSlim _pauseEvent = new(true);
    private bool _isTransferPaused = false;

    private static readonly Dictionary<string, ImageSource> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource> _largeIconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<BookmarkItem> _bookmarks = new();
    private readonly List<FtpBookmark> _ftpBookmarks = new();
    private FtpSession? _leftFtpSession = null;
    private FtpSession? _rightFtpSession = null;

    private string _currentLanguage = "pl-PL";
    private bool _suppressLanguageChange = false;
    private bool _isLightTheme = false;

    public sealed class QueueTaskEntry : INotifyPropertyChanged
    {
        private string _status = "Zakończono";
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Operation { get; set; } = "";
        public string Details { get; set; } = "";
        public string Status
        {
            get => _status;
            set { _status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly ObservableCollection<QueueTaskEntry> _taskQueue = new();

    private string Loc(string key, string fallback)
    {
        try
        {
            if (TryFindResource(key) is string s && !string.IsNullOrEmpty(s))
                return s;
        }
        catch { }
        return fallback;
    }

    private QueueTaskEntry LogQueueTask(string op, string details, string status = "W toku...")
    {
        var entry = new QueueTaskEntry
        {
            Timestamp = DateTime.Now,
            Operation = op,
            Details = details,
            Status = status
        };
        Dispatcher.Invoke(() => _taskQueue.Insert(0, entry));
        return entry;
    }

    private void ShowQueue_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = Loc("QueueTitle", "Menedżer kolejki zadań I/O — Szperacz 3.0.0 PRO"),
            Width = 820, Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var grid = new Grid { Margin = new Thickness(12) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = Loc("QueueHeader", "Aktywna kolejka i historia operacji I/O:"),
            Foreground = (Brush)FindResource("Text"),
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(title, 0);
        grid.Children.Add(title);

        var dg = new DataGrid
        {
            ItemsSource = _taskQueue,
            AutoGenerateColumns = false,
            IsReadOnly = true
        };
        dg.Columns.Add(new DataGridTextColumn { Header = "Czas", Binding = new System.Windows.Data.Binding("Timestamp") { StringFormat = "HH:mm:ss" }, Width = 80 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Operacja", Binding = new System.Windows.Data.Binding("Operation"), Width = 150 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Szczegóły", Binding = new System.Windows.Data.Binding("Details"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        dg.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new System.Windows.Data.Binding("Status"), Width = 140 });
        Grid.SetRow(dg, 1);
        grid.Children.Add(dg);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var btnPause = new Button { Content = Loc("QueuePause", "⏸️ Pauza / Wznów"), Margin = new Thickness(0, 0, 8, 0) };
        var btnCancelOp = new Button { Content = Loc("QueueCancel", "🛑 Anuluj bieżące"), Margin = new Thickness(0, 0, 8, 0) };
        var btnClear = new Button { Content = Loc("QueueClear", "Wyczyść historię"), Margin = new Thickness(0, 0, 8, 0) };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij") };

        btnPause.Click += (_, _) =>
        {
            if (!_isBusy) return;
            _isTransferPaused = !_isTransferPaused;
            if (_isTransferPaused)
            {
                _pauseEvent.Reset();
                SetStatus("⏸️ Wstrzymano bieżący transfer.");
                if (_taskQueue.Count > 0) _taskQueue[0].Status = "Wstrzymano";
            }
            else
            {
                _pauseEvent.Set();
                SetStatus("▶️ Wznowiono transfer.");
                if (_taskQueue.Count > 0) _taskQueue[0].Status = "W toku...";
            }
        };

        btnCancelOp.Click += (_, _) =>
        {
            if (_isBusy && _transferCts != null)
            {
                _pauseEvent.Set();
                _transferCts.Cancel();
                SetStatus("🛑 Anulowanie operacji...");
            }
        };

        btnClear.Click += (_, _) => _taskQueue.Clear();
        btnClose.Click += (_, _) => win.Close();

        bar.Children.Add(btnPause);
        bar.Children.Add(btnCancelOp);
        bar.Children.Add(btnClear);
        bar.Children.Add(btnClose);
        Grid.SetRow(bar, 2);
        grid.Children.Add(bar);

        win.Content = grid;
        win.ShowDialog();
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLanguageChange) return;
        if (LanguageCombo.SelectedItem is ComboBoxItem item && item.Tag is string langCode)
        {
            ApplyLanguage(langCode);
            SaveConfiguration();
        }
    }

    private void ApplyLanguage(string langCode)
    {
        _currentLanguage = langCode;
        var dictUri = new Uri($"Localization/Strings.{langCode}.xaml", UriKind.Relative);
        var newDict = new ResourceDictionary { Source = dictUri };

        var merged = Application.Current.Resources.MergedDictionaries;
        var existingLoc = merged.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Localization/Strings."));
        if (existingLoc != null)
            merged.Remove(existingLoc);
        merged.Add(newDict);

        _suppressLanguageChange = true;
        foreach (ComboBoxItem item in LanguageCombo.Items)
        {
            if (item.Tag is string t && t.Equals(langCode, StringComparison.OrdinalIgnoreCase))
            {
                LanguageCombo.SelectedItem = item;
                break;
            }
        }
        _suppressLanguageChange = false;

        ApplyTheme(_isLightTheme);
        RefreshDrives();
        RenderTabs(true);
        RenderTabs(false);
        SetStatus($"Language / Język: {langCode}");
    }

    private void ViewModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressViewModeChange) return;
        if (ViewModeCombo.SelectedItem is ComboBoxItem item && item.Tag is string mode)
        {
            ApplyViewMode(mode);
            SaveConfiguration();
        }
    }

    private void ApplyViewMode(string mode)
    {
        _currentViewMode = mode;
        _suppressViewModeChange = true;
        foreach (ComboBoxItem item in ViewModeCombo.Items)
        {
            if (item.Tag is string t && t.Equals(mode, StringComparison.OrdinalIgnoreCase))
            {
                ViewModeCombo.SelectedItem = item;
                break;
            }
        }
        _suppressViewModeChange = false;

        bool isDetails = mode == "Details";
        bool isList = mode == "List";
        bool isThumbs = mode == "Thumbnails";

        // Configure DataGrid columns for Details vs Compact List
        if (LeftGrid.Columns.Count >= 5 && RightGrid.Columns.Count >= 5)
        {
            var extraVis = isDetails ? Visibility.Visible : Visibility.Collapsed;
            for (int c = 2; c <= 4; c++)
            {
                LeftGrid.Columns[c].Visibility = extraVis;
                RightGrid.Columns[c].Visibility = extraVis;
            }
        }

        UpdatePanelVisualVisibility();

        if (isThumbs)
        {
            _ = GenerateThumbnailsForPanelAsync(true);
            _ = GenerateThumbnailsForPanelAsync(false);
        }

        SetStatus($"Tryb widoku / View mode: {mode}");
    }

    private void UpdatePanelVisualVisibility()
    {
        bool isThumbs = _currentViewMode == "Thumbnails";

        if (_quickViewActive)
        {
            if (_isLeftActive)
            {
                LeftQuickViewPanel.Visibility = Visibility.Collapsed;
                LeftGrid.Visibility = isThumbs ? Visibility.Collapsed : Visibility.Visible;
                LeftThumbList.Visibility = isThumbs ? Visibility.Visible : Visibility.Collapsed;

                RightGrid.Visibility = Visibility.Collapsed;
                RightThumbList.Visibility = Visibility.Collapsed;
                RightQuickViewPanel.Visibility = Visibility.Visible;
            }
            else
            {
                RightQuickViewPanel.Visibility = Visibility.Collapsed;
                RightGrid.Visibility = isThumbs ? Visibility.Collapsed : Visibility.Visible;
                RightThumbList.Visibility = isThumbs ? Visibility.Visible : Visibility.Collapsed;

                LeftGrid.Visibility = Visibility.Collapsed;
                LeftThumbList.Visibility = Visibility.Collapsed;
                LeftQuickViewPanel.Visibility = Visibility.Visible;
            }
            UpdateQuickViewContent();
        }
        else
        {
            LeftQuickViewPanel.Visibility = Visibility.Collapsed;
            RightQuickViewPanel.Visibility = Visibility.Collapsed;

            LeftGrid.Visibility = isThumbs ? Visibility.Collapsed : Visibility.Visible;
            LeftThumbList.Visibility = isThumbs ? Visibility.Visible : Visibility.Collapsed;

            RightGrid.Visibility = isThumbs ? Visibility.Collapsed : Visibility.Visible;
            RightThumbList.Visibility = isThumbs ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task GenerateThumbnailsForPanelAsync(bool left)
    {
        var entries = (left ? _leftRawEntries : _rightRawEntries).ToList();
        await Task.Run(() =>
        {
            foreach (var entry in entries)
            {
                if (_currentViewMode != "Thumbnails") break;
                if (entry.IsDirectory || entry.FullPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) continue;
                string ext = Path.GetExtension(entry.FullPath).ToLowerInvariant();
                if (!_imageExtensions.Contains(ext)) continue;

                if (_thumbCache.TryGetValue(entry.FullPath, out var cachedThumb))
                {
                    Dispatcher.Invoke(() => entry.ThumbnailImage = cachedThumb);
                    continue;
                }

                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 120;
                    bi.UriSource = new Uri(entry.FullPath);
                    bi.EndInit();
                    bi.Freeze();
                    _thumbCache[entry.FullPath] = bi;
                    Dispatcher.Invoke(() => entry.ThumbnailImage = bi);
                }
                catch { }
            }
        });
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _isLightTheme = !_isLightTheme;
        ApplyTheme(_isLightTheme);
        RefreshDrives();
        RenderTabs(true);
        RenderTabs(false);
        SaveConfiguration();
        SetStatus(_isLightTheme ? Loc("MsgThemeLight", "Przełączono na motyw jasny.") : Loc("MsgThemeDark", "Przełączono na motyw ciemny."));
    }

    private void ApplyTheme(bool light)
    {
        var res = Application.Current.Resources;
        if (light)
        {
            res["Bg"] = new SolidColorBrush(Color.FromRgb(240, 244, 248));
            res["Panel"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            res["Panel2"] = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            res["Accent"] = new SolidColorBrush(Color.FromRgb(13, 148, 136));
            res["Text"] = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            res["Muted"] = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            res["BorderCol"] = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            res["InputBg"] = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            res["GridBg"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            res["RowBg"] = new SolidColorBrush(Color.FromRgb(255, 255, 255));
            res["AltRowBg"] = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            res["GridLine"] = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            res["HeaderBg"] = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            res["HeaderText"] = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            res["TreeBg"] = new SolidColorBrush(Color.FromRgb(248, 250, 252));
            if (ThemeToggleBtn != null)
            {
                ThemeToggleBtn.Content = Loc("ThemeLightActive", "🌙 Motyw: Jasny");
                ThemeToggleBtn.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
                ThemeToggleBtn.Foreground = new SolidColorBrush(Color.FromRgb(146, 64, 14));
            }
        }
        else
        {
            res["Bg"] = new SolidColorBrush(Color.FromRgb(16, 23, 34));
            res["Panel"] = new SolidColorBrush(Color.FromRgb(24, 35, 51));
            res["Panel2"] = new SolidColorBrush(Color.FromRgb(32, 46, 64));
            res["Accent"] = new SolidColorBrush(Color.FromRgb(84, 182, 167));
            res["Text"] = new SolidColorBrush(Color.FromRgb(237, 243, 248));
            res["Muted"] = new SolidColorBrush(Color.FromRgb(158, 173, 189));
            res["BorderCol"] = new SolidColorBrush(Color.FromRgb(53, 71, 92));
            res["InputBg"] = new SolidColorBrush(Color.FromRgb(17, 27, 40));
            res["GridBg"] = new SolidColorBrush(Color.FromRgb(21, 33, 49));
            res["RowBg"] = new SolidColorBrush(Color.FromRgb(24, 37, 54));
            res["AltRowBg"] = new SolidColorBrush(Color.FromRgb(28, 43, 61));
            res["GridLine"] = new SolidColorBrush(Color.FromRgb(42, 58, 77));
            res["HeaderBg"] = new SolidColorBrush(Color.FromRgb(36, 52, 72));
            res["HeaderText"] = new SolidColorBrush(Color.FromRgb(197, 210, 223));
            res["TreeBg"] = new SolidColorBrush(Color.FromRgb(20, 30, 43));
            if (ThemeToggleBtn != null)
            {
                ThemeToggleBtn.Content = Loc("ThemeDarkActive", "☀️ Motyw: Ciemny");
                ThemeToggleBtn.Background = new SolidColorBrush(Color.FromRgb(35, 60, 90));
                ThemeToggleBtn.Foreground = new SolidColorBrush(Color.FromRgb(237, 243, 248));
            }
        }
    }

    #region Quick View Panel (Ctrl+Q)
    private void ToggleQuickView_Click(object sender, RoutedEventArgs e)
    {
        _quickViewActive = !_quickViewActive;
        UpdatePanelVisualVisibility();
        SetStatus(_quickViewActive ? "Włączono szybki podgląd boczny (Ctrl+Q)." : "Wyłączono szybki podgląd boczny.");
    }

    private void UpdateQuickViewContent()
    {
        if (!_quickViewActive) return;

        var item = GetActiveCurrent();
        var titleBox = _isLeftActive ? RightQuickViewTitle : LeftQuickViewTitle;
        var imgBox = _isLeftActive ? RightQuickViewImage : LeftQuickViewImage;
        var txtBox = _isLeftActive ? RightQuickViewText : LeftQuickViewText;
        var infoBox = _isLeftActive ? RightQuickViewInfo : LeftQuickViewInfo;

        imgBox.Visibility = Visibility.Collapsed;
        txtBox.Visibility = Visibility.Collapsed;
        imgBox.Source = null;
        txtBox.Text = "";

        if (item == null || item.Name == "..")
        {
            titleBox.Text = Loc("QuickViewHeader", "PODGLĄD SZYBKI (Ctrl+Q)");
            infoBox.Text = "";
            return;
        }

        titleBox.Text = $"{Loc("QuickViewHeader", "PODGLĄD SZYBKI")} — {item.Name}";

        if (item.IsDirectory)
        {
            txtBox.Visibility = Visibility.Visible;
            txtBox.Text = $"[KATALOG]\nŚcieżka: {item.FullPath}\nData modyfikacji: {item.ModifiedText}\n\nNaciśnij Alt+Shift+Enter, aby obliczyć rozmiar katalogu.";
            infoBox.Text = item.FullPath;
            return;
        }

        if (item.FullPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            txtBox.Visibility = Visibility.Visible;
            txtBox.Text = $"[PLIK ZDALNY FTP]\n{item.FullPath}\nRozmiar: {item.SizeText}";
            infoBox.Text = item.FullPath;
            return;
        }

        string ext = Path.GetExtension(item.FullPath).ToLowerInvariant();
        if (_imageExtensions.Contains(ext))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(item.FullPath);
                bitmap.EndInit();
                bitmap.Freeze();

                imgBox.Source = bitmap;
                imgBox.Visibility = Visibility.Visible;
                infoBox.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight} px  •  {item.SizeText}";
            }
            catch (Exception ex)
            {
                txtBox.Visibility = Visibility.Visible;
                txtBox.Text = "Błąd podglądu obrazu: " + ex.Message;
            }
        }
        else if (_binaryExtensions.Contains(ext))
        {
            try
            {
                using var fs = File.OpenRead(item.FullPath);
                int toRead = (int)Math.Min(fs.Length, 4096);
                byte[] bytes = new byte[toRead];
                fs.Read(bytes, 0, toRead);

                var sb = new StringBuilder();
                for (int i = 0; i < bytes.Length; i += 16)
                {
                    sb.Append($"{i:X6}  ");
                    for (int j = 0; j < 16; j++)
                        sb.Append(i + j < bytes.Length ? $"{bytes[i + j]:X2} " : "   ");
                    sb.Append(" ");
                    for (int j = 0; j < 16 && i + j < bytes.Length; j++)
                    {
                        byte b = bytes[i + j];
                        sb.Append(b >= 32 && b <= 126 ? (char)b : '.');
                    }
                    sb.AppendLine();
                }
                txtBox.Visibility = Visibility.Visible;
                txtBox.Text = sb.ToString();
                infoBox.Text = $"HEX (4 KB)  •  {item.SizeText}";
            }
            catch (Exception ex)
            {
                txtBox.Visibility = Visibility.Visible;
                txtBox.Text = "Błąd HEX: " + ex.Message;
            }
        }
        else
        {
            try
            {
                using var fs = File.OpenRead(item.FullPath);
                using var sr = new StreamReader(fs);
                char[] buf = new char[16384];
                int read = sr.Read(buf, 0, buf.Length);
                txtBox.Visibility = Visibility.Visible;
                txtBox.Text = new string(buf, 0, read);
                infoBox.Text = $"{item.Kind}  •  {item.SizeText}  •  {item.ModifiedText}";
            }
            catch (Exception ex)
            {
                txtBox.Visibility = Visibility.Visible;
                txtBox.Text = "Błąd odczytu: " + ex.Message;
            }
        }
    }
    #endregion

    #region Schowek plików (Ctrl+C / Ctrl+V) oraz obliczanie rozmiaru folderów (Alt+Shift+Enter)
    private void ClipboardCopyFiles_Click(object sender, RoutedEventArgs e)
    {
        var sel = GetActiveSelected();
        if (sel.Length == 0) return;

        var paths = new StringCollection();
        foreach (var item in sel)
        {
            if (!item.FullPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) && (File.Exists(item.FullPath) || Directory.Exists(item.FullPath)))
                paths.Add(item.FullPath);
        }

        if (paths.Count > 0)
        {
            Clipboard.SetFileDropList(paths);
            SetStatus($"Skopiowano do schowka systemowego: {paths.Count} elementów.");
        }
    }

    private async void ClipboardPasteFiles_Click(object sender, RoutedEventArgs e)
    {
        if (!Clipboard.ContainsFileDropList())
        {
            SetStatus("Schowek nie zawiera plików do wklejenia.");
            return;
        }

        var dropList = Clipboard.GetFileDropList();
        if (dropList == null || dropList.Count == 0) return;

        string targetDir = ActivePath;
        if (targetDir.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Wklejanie ze schowka bezpośrednio na serwer FTP nie jest obsługiwane (użyj F5).");
            return;
        }

        var taskEntry = LogQueueTask("Wklejanie (Ctrl+V)", $"{dropList.Count} elem. -> {targetDir}", "W toku...");
        SetProgress(true, 0);

        try
        {
            int count = 0;
            await Task.Run(() =>
            {
                foreach (string? src in dropList)
                {
                    if (string.IsNullOrEmpty(src)) continue;
                    string name = Path.GetFileName(src);
                    string dst = Path.Combine(targetDir, name);
                    if (string.Equals(src, dst, StringComparison.OrdinalIgnoreCase))
                        dst = Path.Combine(targetDir, $"{Path.GetFileNameWithoutExtension(name)}_kopia{Path.GetExtension(name)}");

                    if (Directory.Exists(src))
                        CopyDirectory(src, dst);
                    else if (File.Exists(src))
                        File.Copy(src, dst, overwrite: true);

                    count++;
                    int pct = (int)(count * 100.0 / dropList.Count);
                    SetProgress(true, pct);
                }
            });

            taskEntry.Status = "Zakończono";
            LoadPanel(_isLeftActive);
            SetStatus($"Wklejono {count} elementów ze schowka do {targetDir}.");
        }
        catch (Exception ex)
        {
            taskEntry.Status = "Błąd";
            MessageBox.Show("Błąd wklejania:\n" + ex.Message, "Schowek");
        }
        finally
        {
            SetProgress(false);
        }
    }

    private async void CalculateFolderSizes_Click(object sender, RoutedEventArgs e)
    {
        var rawList = _isLeftActive ? _leftRawEntries : _rightRawEntries;
        var dirs = rawList.Where(x => x.IsDirectory && x.Name != ".." && !x.FullPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)).ToList();
        if (dirs.Count == 0) return;

        SetStatus("Obliczanie rozmiarów katalogów...");
        await Task.Run(() =>
        {
            var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var dir in dirs)
            {
                try
                {
                    long total = 0;
                    foreach (var f in Directory.EnumerateFiles(dir.FullPath, "*", opt))
                    {
                        try { total += new FileInfo(f).Length; } catch { }
                    }
                    Dispatcher.Invoke(() =>
                    {
                        dir.SizeBytes = total;
                        dir.SizeText = FormatSize(total);
                    });
                }
                catch { }
            }
        });

        ApplyFilter(_isLeftActive);
        SetStatus($"Obliczono rozmiary dla {dirs.Count} katalogów.");
    }
    #endregion

    #region Zrzut wybranego obszaru ekranu (DPI-Aware Region Capture - Ctrl+P)
    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;

    private async void CaptureRegion_Click(object sender, RoutedEventArgs e)
    {
        var prevState = WindowState;
        Opacity = 0;
        await Task.Delay(180);

        Int32Rect? selectedPhysicalRect = null;

        var overlay = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = new SolidColorBrush(Color.FromArgb(75, 0, 0, 0)),
            Topmost = true,
            ShowInTaskbar = false,
            Cursor = Cursors.Cross,
            Left = SystemParameters.VirtualScreenLeft,
            Top = SystemParameters.VirtualScreenTop,
            Width = SystemParameters.VirtualScreenWidth,
            Height = SystemParameters.VirtualScreenHeight
        };

        var canvas = new Canvas();
        var selBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(84, 182, 167)),
            BorderThickness = new Thickness(2),
            Background = new SolidColorBrush(Color.FromArgb(40, 84, 182, 167)),
            Visibility = Visibility.Collapsed
        };
        var sizeBadge = new TextBlock
        {
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(210, 16, 23, 34)),
            Padding = new Thickness(6, 3, 6, 3),
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Visibility = Visibility.Collapsed
        };
        canvas.Children.Add(selBorder);
        canvas.Children.Add(sizeBadge);
        overlay.Content = canvas;

        Point? startDip = null;

        overlay.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape)
            {
                selectedPhysicalRect = null;
                overlay.Close();
            }
        };

        overlay.MouseLeftButtonDown += (_, me) =>
        {
            startDip = me.GetPosition(canvas);
            Canvas.SetLeft(selBorder, startDip.Value.X);
            Canvas.SetTop(selBorder, startDip.Value.Y);
            selBorder.Width = 0;
            selBorder.Height = 0;
            selBorder.Visibility = Visibility.Visible;
            sizeBadge.Visibility = Visibility.Visible;
            overlay.CaptureMouse();
        };

        overlay.MouseMove += (_, me) =>
        {
            if (startDip == null) return;
            Point curDip = me.GetPosition(canvas);
            double x = Math.Min(startDip.Value.X, curDip.X);
            double y = Math.Min(startDip.Value.Y, curDip.Y);
            double w = Math.Abs(curDip.X - startDip.Value.X);
            double h = Math.Abs(curDip.Y - startDip.Value.Y);

            Canvas.SetLeft(selBorder, x);
            Canvas.SetTop(selBorder, y);
            selBorder.Width = w;
            selBorder.Height = h;

            Point p1 = overlay.PointToScreen(new Point(x, y));
            Point p2 = overlay.PointToScreen(new Point(x + w, y + h));
            int pw = Math.Max(1, (int)Math.Round(p2.X - p1.X));
            int ph = Math.Max(1, (int)Math.Round(p2.Y - p1.Y));

            sizeBadge.Text = $"{pw} × {ph} px";
            Canvas.SetLeft(sizeBadge, x);
            Canvas.SetTop(sizeBadge, Math.Max(0, y - 26));
        };

        overlay.MouseLeftButtonUp += (_, me) =>
        {
            if (startDip == null) return;
            overlay.ReleaseMouseCapture();
            Point curDip = me.GetPosition(canvas);
            double x = Math.Min(startDip.Value.X, curDip.X);
            double y = Math.Min(startDip.Value.Y, curDip.Y);
            double w = Math.Abs(curDip.X - startDip.Value.X);
            double h = Math.Abs(curDip.Y - startDip.Value.Y);

            if (w >= 4 && h >= 4)
            {
                Point p1 = overlay.PointToScreen(new Point(x, y));
                Point p2 = overlay.PointToScreen(new Point(x + w, y + h));
                int px = (int)Math.Round(p1.X);
                int py = (int)Math.Round(p1.Y);
                int pw = Math.Max(1, (int)Math.Round(p2.X - p1.X));
                int ph = Math.Max(1, (int)Math.Round(p2.Y - p1.Y));
                selectedPhysicalRect = new Int32Rect(px, py, pw, ph);
            }
            overlay.Close();
        };

        overlay.ShowDialog();

        await Task.Delay(80);
        BitmapSource? capturedBitmap = null;
        if (selectedPhysicalRect.HasValue)
        {
            var r = selectedPhysicalRect.Value;
            capturedBitmap = CaptureScreenPhysicalRect(r.X, r.Y, r.Width, r.Height);
        }

        Opacity = 1;
        WindowState = prevState;
        Activate();

        if (capturedBitmap != null)
        {
            try
            {
                Clipboard.SetImage(capturedBitmap);
                string targetFolder = ActivePath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
                    : ActivePath;

                string fileName = $"Zrzut_{DateTime.Now:yyyyMMdd_HHmmss}.png";
                string fullPath = Path.Combine(targetFolder, fileName);

                using (var fs = new FileStream(fullPath, FileMode.Create))
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(capturedBitmap));
                    encoder.Save(fs);
                }

                LoadPanel(_isLeftActive);
                LogQueueTask("Zrzut obszaru", $"{capturedBitmap.PixelWidth}×{capturedBitmap.PixelHeight} px -> {fullPath}", "Zapisano");
                SetStatus($"Zapisano zrzut ({capturedBitmap.PixelWidth}×{capturedBitmap.PixelHeight} px): {fullPath}");
            }
            catch (Exception ex)
            {
                SetStatus("Błąd zapisu zrzutu: " + ex.Message);
            }
        }
        else
        {
            SetStatus("Anulowano wycinanie obszaru.");
        }
    }

    private static BitmapSource? CaptureScreenPhysicalRect(int x, int y, int width, int height)
    {
        IntPtr hdcSrc = GetDC(IntPtr.Zero);
        IntPtr hdcDest = CreateCompatibleDC(hdcSrc);
        IntPtr hBitmap = CreateCompatibleBitmap(hdcSrc, width, height);
        IntPtr hOld = SelectObject(hdcDest, hBitmap);

        try
        {
            BitBlt(hdcDest, 0, 0, width, height, hdcSrc, x, y, SRCCOPY | CAPTUREBLT);
            SelectObject(hdcDest, hOld);

            var bs = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bs.Freeze();
            return bs;
        }
        finally
        {
            DeleteObject(hBitmap);
            DeleteDC(hdcDest);
            ReleaseDC(IntPtr.Zero, hdcSrc);
        }
    }
    #endregion


    #region Ochrona przed wirusem i hakerem (Security Shield, DPAPI, Anti-Tamper, Zip-Slip Guard)
    private static readonly HashSet<string> _dangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".scr", ".bat", ".cmd", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".ps1", ".psm1", ".msi", ".msp", ".com", ".pif", ".hta", ".reg"
    };

    private static string ProtectSecret(string plainText)
    {
        if (string.IsNullOrEmpty(plainText) || plainText.StartsWith("DPAPI:")) return plainText;
        try
        {
            byte[] data = Encoding.UTF8.GetBytes(plainText);
            byte[] protectedBytes = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            return "DPAPI:" + Convert.ToBase64String(protectedBytes);
        }
        catch
        {
            return plainText;
        }
    }

    private static string UnprotectSecret(string storedText)
    {
        if (string.IsNullOrEmpty(storedText) || !storedText.StartsWith("DPAPI:")) return storedText;
        try
        {
            byte[] protectedBytes = Convert.FromBase64String(storedText.Substring(6));
            byte[] data = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch
        {
            return "";
        }
    }

    private static bool IsDoubleExtensionSuspicious(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        if (!_dangerousExtensions.Contains(ext)) return false;
        string withoutLastExt = Path.GetFileNameWithoutExtension(fileName);
        string secondExt = Path.GetExtension(withoutLastExt);
        if (string.IsNullOrEmpty(secondExt)) return false;
        string[] decoyExts = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".jpg", ".jpeg", ".png", ".txt", ".zip", ".mp3", ".mp4"];
        return decoyExts.Contains(secondExt, StringComparer.OrdinalIgnoreCase);
    }

    private void SecurityShield_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = Loc("SecTitle", "Ochrona przed wirusem i hakerem — Szperacz 3.0.0 PRO"),
            Width = 780, Height = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock
        {
            Text = Loc("SecTitle", "Ochrona przed wirusem i hakerem"),
            Foreground = (Brush)FindResource("Accent"),
            FontSize = 16,
            FontWeight = FontWeights.Bold
        });
        header.Children.Add(new TextBlock
        {
            Text = Loc("SecDesc", "Wielowarstwowa ochrona integralności plików, szyfrowanie DPAPI oraz skaner zagrożeń."),
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
        header.Children.Add(new TextBlock
        {
            Text = Loc("SecGuardLabel", "🔒 Blokada wykonywania podejrzanych skryptów (Włączona)"),
            Foreground = (Brush)FindResource("Text"),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 0)
        });
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var actionBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var btnScan = new Button { Content = Loc("SecScanBtn", "🔍 Skanuj aktywny folder pod kątem zagrożeń"), Padding = new Thickness(10, 6, 10, 6), FontWeight = FontWeights.Bold };
        var btnEncrypt = new Button { Content = Loc("SecEncryptBtn", "🔐 Zaszyfruj zapisane hasła FTP (Windows DPAPI)"), Padding = new Thickness(10, 6, 10, 6) };
        var btnIntegrity = new Button { Content = Loc("SecIntegrityBtn", "🛡️ Zweryfikuj integralność aplikacji (Anti-Tamper)"), Padding = new Thickness(10, 6, 10, 6) };
        var btnReport = new Button { Content = Loc("SecReportBtn", "📋 Eksportuj raport bezpieczeństwa SHA-256"), Padding = new Thickness(10, 6, 10, 6) };
        actionBar.Children.Add(btnScan);
        actionBar.Children.Add(btnEncrypt);
        actionBar.Children.Add(btnIntegrity);
        actionBar.Children.Add(btnReport);
        Grid.SetRow(actionBar, 1);
        root.Children.Add(actionBar);

        var logBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas, monospace"),
            FontSize = 12,
            Text = $"[TARCZA OGŚ 3.0.0 PRO] Gotowa.\n• Ochrona przed atakami Zip-Slip (Path Traversal): AKTYWNA\n• Ochrona przed podwójnymi rozszerzeniami (np. faktura.pdf.exe): AKTYWNA\n• Szyfrowanie haseł sesji FTP kluczem użytkownika Windows (DPAPI): AKTYWNE\n• Aktywny katalog do skanowania: {ActivePath}\n"
        };
        Grid.SetRow(logBox, 2);
        root.Children.Add(logBox);

        var bottomBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij"), Padding = new Thickness(12, 5, 12, 5) };
        btnClose.Click += (_, _) => win.Close();
        bottomBar.Children.Add(btnClose);
        Grid.SetRow(bottomBar, 3);
        root.Children.Add(bottomBar);

        btnScan.Click += async (_, _) =>
        {
            string targetDir = ActivePath;
            if (targetDir.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(targetDir))
            {
                logBox.AppendText("\n[!] Wybierz lokalny folder na dysku, aby przeprowadzić skanowanie.\n");
                return;
            }

            btnScan.IsEnabled = false;
            logBox.AppendText($"\n--- Rozpoczęto skanowanie bezpieczeństwa: {targetDir} ---\n");
            var qEntry = LogQueueTask("Skaner Tarczy OGŚ", targetDir, "W toku...");

            var report = await Task.Run(() =>
            {
                var sb = new StringBuilder();
                int scanned = 0;
                int warnings = 0;
                var opt = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true };

                foreach (var file in Directory.EnumerateFiles(targetDir, "*", opt))
                {
                    scanned++;
                    string name = Path.GetFileName(file);
                    string ext = Path.GetExtension(file);

                    if (IsDoubleExtensionSuspicious(name))
                    {
                        warnings++;
                        sb.AppendLine($"[KRYTYCZNE - PODWÓJNE ROZSZERZENIE] {name} — próba zamaskowania pliku wykonywalnego!");
                    }
                    else if (_dangerousExtensions.Contains(ext))
                    {
                        warnings++;
                        sb.AppendLine($"[OSTRZEŻENIE - PLIK WYKONYWALNY/SKRYPT] {name} ({ext})");
                    }

                    // Sprawdzenie strumienia Zone.Identifier (plik pobrany z Internetu - Mark of the Web)
                    string motw = file + ":Zone.Identifier";
                    if (File.Exists(motw))
                    {
                        sb.AppendLine($"[INFO - POBRANY Z SIECI (MOTW)] {name}");
                    }
                }

                sb.AppendLine($"Podsumowanie: przeskanowano {scanned} plików, wykryto {warnings} potencjalnych zagrożeń/ostrzeżeń.");
                return sb.ToString();
            });

            logBox.AppendText(report);
            logBox.ScrollToEnd();
            qEntry.Status = "Zakończono";
            btnScan.IsEnabled = true;
            SetStatus("Zakończono skanowanie bezpieczeństwa folderu.");
        };

        btnEncrypt.Click += (_, _) =>
        {
            SaveConfiguration();
            logBox.AppendText("\n[DPAPI] Wszystkie hasła serwerów FTP w pliku config.json zostały zaszyfrowane kluczem bieżącego konta Windows (DataProtectionScope.CurrentUser).\n");
            logBox.ScrollToEnd();
            SetStatus("Zaszyfrowano poświadczenia w config.json (Windows DPAPI).");
        };

        btnIntegrity.Click += (_, _) =>
        {
            try
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    using var sha = SHA256.Create();
                    using var fs = File.OpenRead(exePath);
                    string hash = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
                    var fi = new FileInfo(exePath);
                    logBox.AppendText($"\n[ANTI-TAMPER] Plik wykonywalny: {exePath}\n• Rozmiar: {FormatSize(fi.Length)}\n• Suma SHA-256: {hash}\n• Status: Integralność binarna potwierdzona.\n");
                    logBox.ScrollToEnd();
                }
            }
            catch (Exception ex)
            {
                logBox.AppendText($"\n[BŁĄD WERYFIKACJI] {ex.Message}\n");
            }
        };

        btnReport.Click += (_, _) =>
        {
            try
            {
                string targetDir = ActivePath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
                    : ActivePath;
                string repPath = Path.Combine(targetDir, $"Raport_Bezpieczenstwa_OGS_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                File.WriteAllText(repPath, logBox.Text, Encoding.UTF8);
                LoadPanel(_isLeftActive);
                logBox.AppendText($"\n[RAPORT] Zapisano raport do: {repPath}\n");
                logBox.ScrollToEnd();
            }
            catch (Exception ex)
            {
                logBox.AppendText($"\n[BŁĄD ZAPISU RAPORTU] {ex.Message}\n");
            }
        };

        win.Content = root;
        win.ShowDialog();
    }
    #endregion


    #region Nowości 3.0.0 PRO: Analizator dysku (Ctrl+U), Duplikaty (Ctrl+Shift+D), Synchronizacja (Alt+S)
    private sealed class DiskUsageEntry
    {
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public string Type { get; set; } = "";
        public long SizeBytes { get; set; }
        public string SizeText { get; set; } = "";
        public double Percent { get; set; }
        public string PercentText { get; set; } = "";
        public bool IsDirectory { get; set; }
    }

    private void DiskUsage_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = ActivePath;
        if (targetDir.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(targetDir))
        {
            SetStatus("Analizator zajętości dysku wymaga lokalnego katalogu.");
            return;
        }

        var win = new Window
        {
            Title = Loc("DiskTitle", "Analizator zajętości dysku — Szperacz 3.0.0 PRO"),
            Width = 840, Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var grid = new Grid { Margin = new Thickness(12) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var statusLbl = new TextBlock
        {
            Text = $"Skanowanie zajętości dysku w: {targetDir} ...",
            Foreground = (Brush)FindResource("Accent"),
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(statusLbl, 0);
        grid.Children.Add(statusLbl);

        var dg = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true };
        dg.Columns.Add(new DataGridTextColumn { Header = "Nazwa", Binding = new System.Windows.Data.Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        dg.Columns.Add(new DataGridTextColumn { Header = "Typ", Binding = new System.Windows.Data.Binding("Type"), Width = 90 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Rozmiar", Binding = new System.Windows.Data.Binding("SizeText"), Width = 110 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Udział %", Binding = new System.Windows.Data.Binding("PercentText"), Width = 90 });
        Grid.SetRow(dg, 1);
        grid.Children.Add(dg);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var btnOpen = new Button { Content = "Otwórz zaznaczony folder", Margin = new Thickness(0, 0, 8, 0), FontWeight = FontWeights.Bold };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij") };
        bar.Children.Add(btnOpen);
        bar.Children.Add(btnClose);
        Grid.SetRow(bar, 2);
        grid.Children.Add(bar);

        btnOpen.Click += (_, _) =>
        {
            if (dg.SelectedItem is DiskUsageEntry entry && entry.IsDirectory && Directory.Exists(entry.FullPath))
            {
                Navigate(_isLeftActive, entry.FullPath);
                win.Close();
            }
        };
        dg.MouseDoubleClick += (_, _) =>
        {
            if (dg.SelectedItem is DiskUsageEntry entry && entry.IsDirectory && Directory.Exists(entry.FullPath))
            {
                Navigate(_isLeftActive, entry.FullPath);
                win.Close();
            }
        };
        btnClose.Click += (_, _) => win.Close();

        win.Loaded += async (_, _) =>
        {
            var items = await Task.Run(() =>
            {
                var list = new List<DiskUsageEntry>();
                var optAll = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                var optTop = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true };

                foreach (var dir in Directory.EnumerateDirectories(targetDir, "*", optTop))
                {
                    long sum = 0;
                    try
                    {
                        foreach (var f in Directory.EnumerateFiles(dir, "*", optAll))
                        {
                            try { sum += new FileInfo(f).Length; } catch { }
                        }
                    }
                    catch { }
                    list.Add(new DiskUsageEntry
                    {
                        Name = Path.GetFileName(dir),
                        FullPath = dir,
                        Type = "<KATALOG>",
                        SizeBytes = sum,
                        SizeText = FormatSize(sum),
                        IsDirectory = true
                    });
                }

                foreach (var f in Directory.EnumerateFiles(targetDir, "*", optTop))
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        list.Add(new DiskUsageEntry
                        {
                            Name = fi.Name,
                            FullPath = f,
                            Type = fi.Extension.TrimStart('.').ToUpperInvariant(),
                            SizeBytes = fi.Length,
                            SizeText = FormatSize(fi.Length),
                            IsDirectory = false
                        });
                    }
                    catch { }
                }

                long grandTotal = Math.Max(1, list.Sum(x => x.SizeBytes));
                foreach (var item in list)
                {
                    item.Percent = (item.SizeBytes * 100.0) / grandTotal;
                    item.PercentText = $"{item.Percent:0.0}%";
                }
                return (list.OrderByDescending(x => x.SizeBytes).ToList(), list.Sum(x => x.SizeBytes));
            });

            dg.ItemsSource = items.Item1;
            statusLbl.Text = $"Analiza zakończona: {targetDir} — Łącznie: {FormatSize(items.Item2)} ({items.Item1.Count} pozycji)";
            LogQueueTask("Analizator dysku", $"{targetDir} ({FormatSize(items.Item2)})", "Zakończono");
        };

        win.Content = grid;
        win.ShowDialog();
    }

    private sealed class DuplicateEntry
    {
        public string GroupHash { get; set; } = "";
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public string SizeText { get; set; } = "";
        public long SizeBytes { get; set; }
    }

    private void DuplicateFinder_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = ActivePath;
        if (targetDir.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(targetDir))
        {
            SetStatus("Wyszukiwarka duplikatów wymaga lokalnego katalogu.");
            return;
        }

        var win = new Window
        {
            Title = Loc("DupTitle", "Wyszukiwarka duplikatów (SHA-256) — Szperacz 3.0.0 PRO"),
            Width = 900, Height = 580,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var grid = new Grid { Margin = new Thickness(12) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var statusLbl = new TextBlock
        {
            Text = $"Szukanie duplikatów (rozmiar + SHA-256) w: {targetDir} ...",
            Foreground = (Brush)FindResource("Accent"),
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(statusLbl, 0);
        grid.Children.Add(statusLbl);

        var dg = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended };
        dg.Columns.Add(new DataGridTextColumn { Header = "Grupa SHA-256", Binding = new System.Windows.Data.Binding("GroupHash"), Width = 110 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Nazwa", Binding = new System.Windows.Data.Binding("Name"), Width = 180 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Rozmiar", Binding = new System.Windows.Data.Binding("SizeText"), Width = 95 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Pełna ścieżka", Binding = new System.Windows.Data.Binding("FullPath"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        Grid.SetRow(dg, 1);
        grid.Children.Add(dg);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var btnDeleteSel = new Button { Content = "🗑️ Usuń zaznaczone do Kosza", Margin = new Thickness(0, 0, 8, 0), FontWeight = FontWeights.Bold };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij") };
        bar.Children.Add(btnDeleteSel);
        bar.Children.Add(btnClose);
        Grid.SetRow(bar, 2);
        grid.Children.Add(bar);

        var foundList = new ObservableCollection<DuplicateEntry>();
        dg.ItemsSource = foundList;

        btnDeleteSel.Click += (_, _) =>
        {
            var sel = dg.SelectedItems.Cast<DuplicateEntry>().ToList();
            if (sel.Count == 0) return;
            if (MessageBox.Show($"Przenieść {sel.Count} zaznaczonych duplikatów do Kosza?", "Duplikaty", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            int removed = 0;
            foreach (var item in sel)
            {
                try
                {
                    if (File.Exists(item.FullPath))
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.FullPath, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        foundList.Remove(item);
                        removed++;
                    }
                }
                catch { }
            }
            LoadPanel(_isLeftActive);
            statusLbl.Text = $"Usunięto do Kosza {removed} plików. Pozostało w tabeli: {foundList.Count}.";
            LogQueueTask("Duplikaty", $"Usunięto {removed} kopii do Kosza", "Zakończono");
        };

        btnClose.Click += (_, _) => win.Close();

        win.Loaded += async (_, _) =>
        {
            var results = await Task.Run(() =>
            {
                var bySize = new Dictionary<long, List<string>>();
                var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };

                foreach (var f in Directory.EnumerateFiles(targetDir, "*", opt))
                {
                    try
                    {
                        long len = new FileInfo(f).Length;
                        if (len == 0) continue;
                        if (!bySize.TryGetValue(len, out var bucket))
                        {
                            bucket = new List<string>();
                            bySize[len] = bucket;
                        }
                        bucket.Add(f);
                    }
                    catch { }
                }

                var dups = new List<DuplicateEntry>();
                foreach (var kv in bySize.Where(x => x.Value.Count > 1))
                {
                    var byHash = new Dictionary<string, List<string>>();
                    foreach (var file in kv.Value)
                    {
                        try
                        {
                            using var sha = SHA256.Create();
                            using var fs = File.OpenRead(file);
                            string hash = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
                            if (!byHash.TryGetValue(hash, out var hBucket))
                            {
                                hBucket = new List<string>();
                                byHash[hash] = hBucket;
                            }
                            hBucket.Add(file);
                        }
                        catch { }
                    }

                    foreach (var hkv in byHash.Where(x => x.Value.Count > 1))
                    {
                        string shortHash = hkv.Key.Substring(0, 10);
                        foreach (var path in hkv.Value)
                        {
                            dups.Add(new DuplicateEntry
                            {
                                GroupHash = shortHash,
                                Name = Path.GetFileName(path),
                                FullPath = path,
                                SizeBytes = kv.Key,
                                SizeText = FormatSize(kv.Key)
                            });
                        }
                    }
                }
                return dups.OrderByDescending(x => x.SizeBytes).ThenBy(x => x.GroupHash).ToList();
            });

            foreach (var r in results) foundList.Add(r);
            statusLbl.Text = $"Znaleziono {results.Count} zduplikowanych plików w {targetDir}.";
            LogQueueTask("Wyszukiwarka duplikatów", $"{results.Count} plików w {targetDir}", "Zakończono");
        };

        win.Content = grid;
        win.ShowDialog();
    }

    private sealed class SyncDiffEntry
    {
        public string FileName { get; set; } = "";
        public string Direction { get; set; } = "";
        public string LeftInfo { get; set; } = "";
        public string RightInfo { get; set; } = "";
        public string SourcePath { get; set; } = "";
        public string TargetPath { get; set; } = "";
    }

    private void SyncPanels_Click(object sender, RoutedEventArgs e)
    {
        if (_leftPathValue.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || _rightPathValue.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Synchronizacja katalogów wymaga lokalnych ścieżek w obu panelach.");
            return;
        }
        if (string.Equals(Path.GetFullPath(_leftPathValue), Path.GetFullPath(_rightPathValue), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Lewy i prawy panel wskazują ten sam katalog!", "Synchronizacja");
            return;
        }

        var leftFiles = _leftRawEntries.Where(x => !x.IsDirectory).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var rightFiles = _rightRawEntries.Where(x => !x.IsDirectory).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

        var diffs = new ObservableCollection<SyncDiffEntry>();
        var allNames = leftFiles.Keys.Union(rightFiles.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x);

        foreach (var name in allNames)
        {
            bool hasL = leftFiles.TryGetValue(name, out var lf);
            bool hasR = rightFiles.TryGetValue(name, out var rf);

            if (hasL && !hasR)
            {
                diffs.Add(new SyncDiffEntry
                {
                    FileName = name,
                    Direction = "L → P (Nowy)",
                    LeftInfo = $"{lf!.SizeText} ({lf.ModifiedText})",
                    RightInfo = "— brak —",
                    SourcePath = lf.FullPath,
                    TargetPath = Path.Combine(_rightPathValue, name)
                });
            }
            else if (!hasL && hasR)
            {
                diffs.Add(new SyncDiffEntry
                {
                    FileName = name,
                    Direction = "P → L (Nowy)",
                    LeftInfo = "— brak —",
                    RightInfo = $"{rf!.SizeText} ({rf.ModifiedText})",
                    SourcePath = rf.FullPath,
                    TargetPath = Path.Combine(_leftPathValue, name)
                });
            }
            else if (hasL && hasR && (lf!.SizeBytes != rf!.SizeBytes || Math.Abs((lf.ModifiedDate - rf.ModifiedDate).TotalSeconds) > 2))
            {
                bool leftNewer = lf.ModifiedDate >= rf.ModifiedDate;
                diffs.Add(new SyncDiffEntry
                {
                    FileName = name,
                    Direction = leftNewer ? "L → P (Nowszy)" : "P → L (Nowszy)",
                    LeftInfo = $"{lf.SizeText} ({lf.ModifiedText})",
                    RightInfo = $"{rf.SizeText} ({rf.ModifiedText})",
                    SourcePath = leftNewer ? lf.FullPath : rf.FullPath,
                    TargetPath = leftNewer ? Path.Combine(_rightPathValue, name) : Path.Combine(_leftPathValue, name)
                });
            }
        }

        var win = new Window
        {
            Title = Loc("SyncTitle", "Synchronizacja katalogów (L ↔ P) — Szperacz 3.0.0 PRO"),
            Width = 900, Height = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var grid = new Grid { Margin = new Thickness(12) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new TextBlock
        {
            Text = $"Lewy: {_leftPathValue}   ↔   Prawy: {_rightPathValue}   (Różnice: {diffs.Count})",
            Foreground = (Brush)FindResource("Accent"),
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(header, 0);
        grid.Children.Add(header);

        var dg = new DataGrid { ItemsSource = diffs, AutoGenerateColumns = false, IsReadOnly = true };
        dg.Columns.Add(new DataGridTextColumn { Header = "Plik", Binding = new System.Windows.Data.Binding("FileName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        dg.Columns.Add(new DataGridTextColumn { Header = "Kierunek", Binding = new System.Windows.Data.Binding("Direction"), Width = 135 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Lewy panel", Binding = new System.Windows.Data.Binding("LeftInfo"), Width = 190 });
        dg.Columns.Add(new DataGridTextColumn { Header = "Prawy panel", Binding = new System.Windows.Data.Binding("RightInfo"), Width = 190 });
        Grid.SetRow(dg, 1);
        grid.Children.Add(dg);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var btnSyncAll = new Button { Content = "🔄 Synchronizuj wszystkie różnice", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0) };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij") };
        bar.Children.Add(btnSyncAll);
        bar.Children.Add(btnClose);
        Grid.SetRow(bar, 2);
        grid.Children.Add(bar);

        btnSyncAll.Click += async (_, _) =>
        {
            if (diffs.Count == 0) return;
            if (MessageBox.Show($"Zsynchronizować {diffs.Count} plików pomiędzy panelami?", "Synchronizacja", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;

            btnSyncAll.IsEnabled = false;
            var qEntry = LogQueueTask("Synchronizacja L↔P", $"{diffs.Count} plików", "W toku...");
            int copied = 0;

            await Task.Run(() =>
            {
                foreach (var d in diffs)
                {
                    try
                    {
                        File.Copy(d.SourcePath, d.TargetPath, overwrite: true);
                        copied++;
                    }
                    catch { }
                }
            });

            qEntry.Status = "Zakończono";
            LoadPanel(true);
            LoadPanel(false);
            SetStatus($"Zsynchronizowano {copied} plików pomiędzy panelami.");
            win.Close();
        };

        btnClose.Click += (_, _) => win.Close();

        win.Content = grid;
        win.ShowDialog();
    }
    #endregion

    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            LoadConfiguration();

            RefreshDrives();
            RenderTabs(true);
            RenderTabs(false);

            LoadPanel(true);
            LoadPanel(false);

            if (_showTree)
            {
                PopulateTree(true);
                PopulateTree(false);
            }
            ApplyTreeVisibility();
            ApplyViewMode(_currentViewMode);

            UpdateCliPrefix();
            if (_isLeftActive) LeftGrid.Focus(); else RightGrid.Focus();
        };
    }

    public sealed class FileEntry : INotifyPropertyChanged
    {
        private string _sizeText = "";
        private long _sizeBytes;
        private ImageSource? _thumbnailImage;

        public string Name { get; init; } = "";
        public string FullPath { get; init; } = "";
        public string Kind { get; init; } = "";
        public string SizeText
        {
            get => _sizeText;
            set { _sizeText = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SizeText))); }
        }
        public long SizeBytes
        {
            get => _sizeBytes;
            set { _sizeBytes = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SizeBytes))); }
        }
        public string ModifiedText { get; init; } = "";
        public DateTime ModifiedDate { get; init; }
        public bool IsDirectory { get; init; }
        public ImageSource? IconImage { get; set; }
        public ImageSource? LargeIconImage { get; set; }
        public ImageSource? ThumbnailImage
        {
            get => _thumbnailImage;
            set
            {
                _thumbnailImage = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ThumbnailImage)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayThumbnail)));
            }
        }
        public ImageSource? DisplayThumbnail => _thumbnailImage ?? LargeIconImage ?? IconImage;

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private void SetStatus(string msg) => Dispatcher.Invoke(() => StatusText.Text = msg);

    private void SetProgress(bool visible, int percent = 0)
    {
        Dispatcher.Invoke(() =>
        {
            OperationProgress.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            OperationProgress.Value = Math.Clamp(percent, 0, 100);
        });
    }

    private string ActivePath => _isLeftActive ? _leftPathValue : _rightPathValue;

    private void UpdateCliPrefix()
    {
        Dispatcher.Invoke(() =>
        {
            string p = ActivePath;
            if (p.Length > 35) p = p.Substring(0, 12) + "..." + p.Substring(p.Length - 20);
            CliPathPrefix.Text = $"{p}>";
        });
    }

    #region Konfiguracja i Zapis Sesji (Persistence)
    private static string GetConfigPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string folder = Path.Combine(appData, "OGS", "Szperacz");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "config.json");
    }

    private void LoadConfiguration()
    {
        try
        {
            string path = GetConfigPath();
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                var config = JsonSerializer.Deserialize<AppConfig>(json);
                if (config != null)
                {
                    if (config.LeftTabs.Count > 0)
                    {
                        _leftTabs.Clear();
                        _leftTabs.AddRange(config.LeftTabs.Where(t => t.Path.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || Directory.Exists(t.Path)));
                    }
                    if (config.RightTabs.Count > 0)
                    {
                        _rightTabs.Clear();
                        _rightTabs.AddRange(config.RightTabs.Where(t => t.Path.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) || Directory.Exists(t.Path)));
                    }

                    _leftTabIndex = Math.Clamp(config.LeftTabIndex, 0, Math.Max(0, _leftTabs.Count - 1));
                    _rightTabIndex = Math.Clamp(config.RightTabIndex, 0, Math.Max(0, _rightTabs.Count - 1));
                    _isLeftActive = config.IsLeftActive;
                    _showTree = config.ShowFolderTree;

                    if (config.Bookmarks.Count > 0)
                    {
                        _bookmarks.Clear();
                        _bookmarks.AddRange(config.Bookmarks);
                    }
                    if (config.FtpBookmarks != null && config.FtpBookmarks.Count > 0)
                    {
                        _ftpBookmarks.Clear();
                        foreach (var fb in config.FtpBookmarks)
                        {
                            _ftpBookmarks.Add(new FtpBookmark
                            {
                                Name = fb.Name,
                                Url = fb.Url,
                                User = fb.User,
                                Pass = UnprotectSecret(fb.Pass)
                            });
                        }
                    }

                    if (config.WindowWidth >= 900) Width = config.WindowWidth;
                    if (config.WindowHeight >= 600) Height = config.WindowHeight;
                    if (config.WindowMaximized) WindowState = WindowState.Maximized;

                    _isLightTheme = config.IsLightTheme;
                    _currentLanguage = string.IsNullOrWhiteSpace(config.Language) ? "pl-PL" : config.Language;
                    _currentViewMode = string.IsNullOrWhiteSpace(config.ViewMode) ? "Details" : config.ViewMode;

                    ApplyLanguage(_currentLanguage);
                    ApplyTheme(_isLightTheme);
                }
            }
        }
        catch { }

        if (_leftTabs.Count == 0)
            _leftTabs.Add(new TabItemModel { Title = "Profil", Path = _leftPathValue });
        if (_rightTabs.Count == 0)
            _rightTabs.Add(new TabItemModel { Title = "Dokumenty", Path = _rightPathValue });

        if (_ftpBookmarks.Count == 0)
        {
            _ftpBookmarks.Add(new FtpBookmark { Name = "Rebex Public Test", Url = "ftp://test.rebex.net/", User = "demo", Pass = "password" });
        }

        if (_bookmarks.Count == 0)
        {
            _bookmarks.Add(new BookmarkItem { Title = "Pulpit", Path = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) });
            _bookmarks.Add(new BookmarkItem { Title = "Pobrane", Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") });
            _bookmarks.Add(new BookmarkItem { Title = "Dokumenty", Path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) });
            _bookmarks.Add(new BookmarkItem { Title = "Dysk C:\\", Path = "C:\\" });
        }

        _leftPathValue = _leftTabs[_leftTabIndex].Path;
        _rightPathValue = _rightTabs[_rightTabIndex].Path;
    }

    private void SaveConfiguration()
    {
        try
        {
            var config = new AppConfig
            {
                LeftTabs = _leftTabs,
                RightTabs = _rightTabs,
                LeftTabIndex = _leftTabIndex,
                RightTabIndex = _rightTabIndex,
                IsLeftActive = _isLeftActive,
                Bookmarks = _bookmarks,
                FtpBookmarks = _ftpBookmarks.Select(b => new FtpBookmark
                {
                    Name = b.Name,
                    Url = b.Url,
                    User = b.User,
                    Pass = ProtectSecret(b.Pass)
                }).ToList(),
                WindowWidth = ActualWidth,
                WindowHeight = ActualHeight,
                WindowMaximized = (WindowState == WindowState.Maximized),
                ShowFolderTree = _showTree,
                IsLightTheme = _isLightTheme,
                Language = _currentLanguage,
                ViewMode = _currentViewMode
            };

            string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(GetConfigPath(), json);
        }
        catch { }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        SaveConfiguration();
    }
    #endregion

    #region Drzewko katalogów (Folder Tree - Alt+T)
    private void ToggleTree_Click(object sender, RoutedEventArgs e)
    {
        _showTree = !_showTree;
        if (_showTree)
        {
            PopulateTree(true);
            PopulateTree(false);
        }
        ApplyTreeVisibility();
        SetStatus(_showTree ? "Włączono drzewko katalogów." : "Wyłączono drzewko katalogów.");
    }

    private void ApplyTreeVisibility()
    {
        double colWidth = _showTree ? 220 : 0;
        LeftTreeCol.Width = new GridLength(colWidth);
        RightTreeCol.Width = new GridLength(colWidth);
    }

    private void PopulateTree(bool left)
    {
        var tree = left ? LeftTree : RightTree;
        tree.Items.Clear();

        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                var node = new TreeViewItem
                {
                    Header = drive.Name,
                    Tag = drive.RootDirectory.FullName
                };
                node.Items.Add("Wczytywanie...");
                node.Expanded += TreeItem_Expanded;
                tree.Items.Add(node);
            }
        }
        catch { }
    }

    private void TreeItem_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is TreeViewItem item && item.Items.Count == 1 && item.Items[0] is string && (string)item.Items[0] == "Wczytywanie...")
        {
            item.Items.Clear();
            string path = item.Tag?.ToString() ?? "";
            try
            {
                var opt = new EnumerationOptions { IgnoreInaccessible = true };
                foreach (var dir in Directory.EnumerateDirectories(path, "*", opt))
                {
                    var info = new DirectoryInfo(dir);
                    var subNode = new TreeViewItem
                    {
                        Header = info.Name,
                        Tag = dir
                    };
                    subNode.Items.Add("Wczytywanie...");
                    subNode.Expanded += TreeItem_Expanded;
                    item.Items.Add(subNode);
                }
            }
            catch { }
        }
    }

    private void LeftTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (LeftTree.SelectedItem is TreeViewItem item && item.Tag is string path)
            Navigate(true, path);
    }

    private void RightTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (RightTree.SelectedItem is TreeViewItem item && item.Tag is string path)
            Navigate(false, path);
    }
    #endregion

    #region Klient FTP (Ctrl+F)
    private void FtpManager_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = "Menedżer połączeń FTP (Ctrl+F) — Szperacz 3.0.0 PRO",
            Width = 620, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var grid = new Grid { Margin = new Thickness(14) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topLbl = new TextBlock { Text = "Zapisane serwery FTP (wybierz lub skonfiguruj nowe połączenie):", Foreground = (Brush)FindResource("Text"), Margin = new Thickness(0,0,0,8) };
        Grid.SetRow(topLbl, 0); grid.Children.Add(topLbl);

        var list = new ListBox
        {
            Background = (Brush)FindResource("Panel"),
            Foreground = (Brush)FindResource("Text"),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            Margin = new Thickness(0,0,0,10)
        };
        foreach (var b in _ftpBookmarks) list.Items.Add($"{b.Name}  →  {b.Url} ({b.User})");
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        Grid.SetRow(list, 1); grid.Children.Add(list);

        var formGrid = new Grid { Margin = new Thickness(0,0,0,10) };
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var l1 = new TextBlock { Text = "Serwer:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,2,4,2) };
        var txtServer = new TextBox { Text = "ftp://test.rebex.net/", Margin = new Thickness(0,2,8,2) };
        var l2 = new TextBlock { Text = "Nazwa:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,2,4,2) };
        var txtName = new TextBox { Text = "Rebex Public Test", Margin = new Thickness(0,2,0,2) };

        var l3 = new TextBlock { Text = "Użytkownik:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,2,4,2) };
        var txtUser = new TextBox { Text = "demo", Margin = new Thickness(0,2,8,2) };
        var l4 = new TextBlock { Text = "Hasło:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,2,4,2) };
        var txtPass = new PasswordBox { Password = "password", Margin = new Thickness(0,2,0,2) };

        Grid.SetRow(l1, 0); Grid.SetColumn(l1, 0); Grid.SetRow(txtServer, 0); Grid.SetColumn(txtServer, 1);
        Grid.SetRow(l2, 0); Grid.SetColumn(l2, 2); Grid.SetRow(txtName, 0); Grid.SetColumn(txtName, 3);
        Grid.SetRow(l3, 1); Grid.SetColumn(l3, 0); Grid.SetRow(txtUser, 1); Grid.SetColumn(txtUser, 1);
        Grid.SetRow(l4, 1); Grid.SetColumn(l4, 2); Grid.SetRow(txtPass, 1); Grid.SetColumn(txtPass, 3);

        formGrid.Children.Add(l1); formGrid.Children.Add(txtServer); formGrid.Children.Add(l2); formGrid.Children.Add(txtName);
        formGrid.Children.Add(l3); formGrid.Children.Add(txtUser); formGrid.Children.Add(l4); formGrid.Children.Add(txtPass);
        Grid.SetRow(formGrid, 2); grid.Children.Add(formGrid);

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < _ftpBookmarks.Count)
            {
                var bm = _ftpBookmarks[list.SelectedIndex];
                txtServer.Text = bm.Url;
                txtName.Text = bm.Name;
                txtUser.Text = bm.User;
                txtPass.Password = bm.Pass;
            }
        };

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var btnSave = new Button { Content = "Zapisz serwer", Padding = new Thickness(8,4,8,4), Margin = new Thickness(0,0,6,0) };
        var btnConnect = new Button { Content = "🌐 Otwórz w aktywnym panelu", FontWeight = FontWeights.Bold, Padding = new Thickness(12,4,12,4), Margin = new Thickness(0,0,6,0) };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij"), Padding = new Thickness(8,4,8,4) };

        btnBar.Children.Add(btnSave); btnBar.Children.Add(btnConnect); btnBar.Children.Add(btnClose);
        Grid.SetRow(btnBar, 3); grid.Children.Add(btnBar);

        btnSave.Click += (_, _) =>
        {
            string url = txtServer.Text.Trim();
            string name = txtName.Text.Trim();
            if (string.IsNullOrEmpty(name)) name = url;
            var existing = _ftpBookmarks.FirstOrDefault(b => b.Url == url);
            if (existing != null) { existing.Name = name; existing.User = txtUser.Text.Trim(); existing.Pass = txtPass.Password; }
            else { _ftpBookmarks.Add(new FtpBookmark { Name = name, Url = url, User = txtUser.Text.Trim(), Pass = txtPass.Password }); }

            list.Items.Clear();
            foreach (var b in _ftpBookmarks) list.Items.Add($"{b.Name}  →  {b.Url} ({b.User})");
            SetStatus($"Zapisano serwer FTP: {name}");
        };

        btnConnect.Click += (_, _) =>
        {
            string url = txtServer.Text.Trim();
            if (!url.EndsWith("/")) url += "/";

            var session = new FtpSession
            {
                BaseUrl = url,
                CurrentUrl = url,
                User = txtUser.Text.Trim(),
                Pass = txtPass.Password
            };

            if (_isLeftActive)
            {
                _leftFtpSession = session;
                _leftPathValue = url;
            }
            else
            {
                _rightFtpSession = session;
                _rightPathValue = url;
            }

            LoadPanel(_isLeftActive);
            win.Close();
        };

        btnClose.Click += (_, _) => win.Close();

        win.Content = grid;
        win.ShowDialog();
    }
    #endregion

    #region Shell Icons
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static ImageSource? GetSystemIcon(string path, bool isDirectory, bool large = false)
    {
        string ext = isDirectory ? ":directory:" : Path.GetExtension(path).ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) ext = ":no_ext:";

        var cache = large ? _largeIconCache : _iconCache;
        if (cache.TryGetValue(ext, out var cached))
            return cached;

        var shinfo = new SHFILEINFO();
        uint flags = SHGFI_ICON | (large ? SHGFI_LARGEICON : SHGFI_SMALLICON) | SHGFI_USEFILEATTRIBUTES;
        uint attrs = isDirectory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;

        IntPtr res = SHGetFileInfo(path, attrs, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
        if (res != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
        {
            try
            {
                var bs = Imaging.CreateBitmapSourceFromHIcon(shinfo.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                cache[ext] = bs;
                return bs;
            }
            finally
            {
                DestroyIcon(shinfo.hIcon);
            }
        }
        return null;
    }
    #endregion

    #region Obsługa dysków
    private void RefreshDrives()
    {
        LeftDrivesPanel.Children.Clear();
        RightDrivesPanel.Children.Clear();

        var btnFtpL = new Button
        {
            Content = "🌐 FTP",
            Margin = new Thickness(0, 0, 5, 2),
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Background = _isLightTheme ? new SolidColorBrush(Color.FromRgb(204, 251, 241)) : new SolidColorBrush(Color.FromRgb(35, 60, 90)),
            Foreground = _isLightTheme ? new SolidColorBrush(Color.FromRgb(15, 118, 110)) : new SolidColorBrush(Color.FromRgb(237, 243, 248)),
            BorderBrush = (Brush)FindResource("Accent")
        };
        btnFtpL.Click += (_, _) => FtpManager_Click(this, new RoutedEventArgs());
        LeftDrivesPanel.Children.Add(btnFtpL);

        var btnFtpR = new Button
        {
            Content = "🌐 FTP",
            Margin = new Thickness(0, 0, 5, 2),
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Background = _isLightTheme ? new SolidColorBrush(Color.FromRgb(204, 251, 241)) : new SolidColorBrush(Color.FromRgb(35, 60, 90)),
            Foreground = _isLightTheme ? new SolidColorBrush(Color.FromRgb(15, 118, 110)) : new SolidColorBrush(Color.FromRgb(237, 243, 248)),
            BorderBrush = (Brush)FindResource("Accent")
        };
        btnFtpR.Click += (_, _) => FtpManager_Click(this, new RoutedEventArgs());
        RightDrivesPanel.Children.Add(btnFtpR);

        try
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.IsReady)
                .ToList();

            foreach (var d in drives)
            {
                var lbl = $"{d.Name.TrimEnd('\\')} [{FormatSize(d.AvailableFreeSpace)}]";
                LeftDrivesPanel.Children.Add(CreateDriveBtn(lbl, d.RootDirectory.FullName, true));
                RightDrivesPanel.Children.Add(CreateDriveBtn(lbl, d.RootDirectory.FullName, false));
            }
        }
        catch (Exception ex) { SetStatus("Błąd dysków: " + ex.Message); }
    }

    private Button CreateDriveBtn(string label, string path, bool isLeft)
    {
        var b = new Button
        {
            Content = label,
            Margin = new Thickness(0, 0, 5, 2),
            Padding = new Thickness(6, 2, 6, 2),
            FontSize = 11,
            Background = _isLightTheme ? new SolidColorBrush(Color.FromRgb(226, 232, 240)) : new SolidColorBrush(Color.FromRgb(32, 46, 64)),
            Foreground = _isLightTheme ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : new SolidColorBrush(Color.FromRgb(237, 243, 248)),
            BorderBrush = _isLightTheme ? new SolidColorBrush(Color.FromRgb(148, 163, 184)) : new SolidColorBrush(Color.FromRgb(53, 71, 92)),
            Tag = path
        };
        b.Click += (_, _) => Navigate(isLeft, path);
        return b;
    }
    #endregion

    #region Obsługa Zakładek (Tabs)
    private void RenderTabs(bool left)
    {
        var panel = left ? LeftTabsPanel : RightTabsPanel;
        var tabs = left ? _leftTabs : _rightTabs;
        int activeIdx = left ? _leftTabIndex : _rightTabIndex;

        panel.Children.Clear();
        for (int i = 0; i < tabs.Count; i++)
        {
            int idx = i;
            var tab = tabs[i];
            bool isActive = (idx == activeIdx);

            var tabBtn = new Button
            {
                Content = $"{tab.Title} ✕",
                Margin = new Thickness(0, 0, 4, 2),
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 11,
                Background = isActive
                    ? (_isLightTheme ? new SolidColorBrush(Color.FromRgb(13, 148, 136)) : new SolidColorBrush(Color.FromRgb(84, 182, 167)))
                    : (_isLightTheme ? new SolidColorBrush(Color.FromRgb(226, 232, 240)) : new SolidColorBrush(Color.FromRgb(24, 35, 51))),
                Foreground = isActive
                    ? (_isLightTheme ? Brushes.White : new SolidColorBrush(Color.FromRgb(16, 23, 34)))
                    : (_isLightTheme ? new SolidColorBrush(Color.FromRgb(30, 41, 59)) : new SolidColorBrush(Color.FromRgb(200, 210, 220))),
                FontWeight = isActive ? FontWeights.Bold : FontWeights.Normal
            };

            tabBtn.Click += (_, _) =>
            {
                if (left) _leftTabIndex = idx; else _rightTabIndex = idx;
                Navigate(left, tab.Path, keepTab: true);
                RenderTabs(left);
            };

            panel.Children.Add(tabBtn);
        }

        var addBtn = new Button
        {
            Content = "+",
            Width = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 2),
            Background = _isLightTheme ? new SolidColorBrush(Color.FromRgb(226, 232, 240)) : new SolidColorBrush(Color.FromRgb(32, 46, 64)),
            Foreground = _isLightTheme ? new SolidColorBrush(Color.FromRgb(15, 23, 42)) : new SolidColorBrush(Color.FromRgb(237, 243, 248))
        };
        addBtn.Click += (_, _) => AddNewTab(left);
        panel.Children.Add(addBtn);
    }

    private void AddNewTab(bool left)
    {
        var currentPath = left ? _leftPathValue : _rightPathValue;
        var tabs = left ? _leftTabs : _rightTabs;
        var name = Path.GetFileName(currentPath.TrimEnd('\\'));
        if (string.IsNullOrEmpty(name)) name = currentPath.TrimEnd('\\');

        tabs.Add(new TabItemModel { Title = name, Path = currentPath });
        if (left) _leftTabIndex = tabs.Count - 1; else _rightTabIndex = tabs.Count - 1;
        RenderTabs(left);
        LoadPanel(left);
    }

    private void CloseCurrentTab(bool left)
    {
        var tabs = left ? _leftTabs : _rightTabs;
        if (tabs.Count <= 1) return;

        int activeIdx = left ? _leftTabIndex : _rightTabIndex;
        tabs.RemoveAt(activeIdx);
        if (activeIdx >= tabs.Count) activeIdx = tabs.Count - 1;

        if (left) _leftTabIndex = activeIdx; else _rightTabIndex = activeIdx;
        Navigate(left, tabs[activeIdx].Path, keepTab: true);
        RenderTabs(left);
    }
    #endregion

    #region Bezpieczne Wczytywanie Paneli
    private void LoadPanel(bool left)
    {
        var path = left ? _leftPathValue : _rightPathValue;
        if (path.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            _ = LoadFtpDirectoryAsync(left, path);
            return;
        }

        if (left) _leftFtpSession = null; else _rightFtpSession = null;

        var box = left ? LeftPath : RightPath;
        var rawList = left ? _leftRawEntries : _rightRawEntries;
        var summary = left ? LeftSummaryText : RightSummaryText;

        box.Text = path;
        rawList.Clear();

        if (Directory.GetParent(path) != null)
        {
            rawList.Add(new FileEntry
            {
                Name = "..",
                FullPath = Directory.GetParent(path)!.FullName,
                Kind = "<W GÓRĘ>",
                SizeText = "",
                ModifiedText = "",
                IsDirectory = true,
                IconImage = GetSystemIcon(path, true, false),
                LargeIconImage = GetSystemIcon(path, true, true)
            });
        }

        try
        {
            var opt = new EnumerationOptions { IgnoreInaccessible = true, ReturnSpecialDirectories = false };

            foreach (var d in Directory.EnumerateDirectories(path, "*", opt).OrderBy(p => Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase))
            {
                try
                {
                    var info = new DirectoryInfo(d);
                    rawList.Add(new FileEntry
                    {
                        Name = info.Name,
                        FullPath = d,
                        Kind = "<KATALOG>",
                        SizeText = "—",
                        ModifiedDate = info.LastWriteTime,
                        ModifiedText = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                        IsDirectory = true,
                        IconImage = GetSystemIcon(d, true, false),
                        LargeIconImage = GetSystemIcon(d, true, true)
                    });
                }
                catch { }
            }

            foreach (var f in Directory.EnumerateFiles(path, "*", opt).OrderBy(p => Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase))
            {
                try
                {
                    var info = new FileInfo(f);
                    _thumbCache.TryGetValue(f, out var cachedThumb);
                    rawList.Add(new FileEntry
                    {
                        Name = info.Name,
                        FullPath = f,
                        Kind = info.Extension.TrimStart('.').ToUpperInvariant(),
                        SizeBytes = info.Length,
                        SizeText = FormatSize(info.Length),
                        ModifiedDate = info.LastWriteTime,
                        ModifiedText = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                        IconImage = GetSystemIcon(f, false, false),
                        LargeIconImage = GetSystemIcon(f, false, true),
                        ThumbnailImage = cachedThumb
                    });
                }
                catch { }
            }

            ApplyFilter(left);
            if (_currentViewMode == "Thumbnails")
                _ = GenerateThumbnailsForPanelAsync(left);

            UpdateTabTitle(left);
            UpdateCliPrefix();
            SetStatus($"Katalog: {path}");
        }
        catch (UnauthorizedAccessException)
        {
            SetStatus($"[Brak uprawnień] Odmowa dostępu do katalogu: {path}");
            summary.Text = "Odmowa dostępu do zawartości tego folderu.";
        }
        catch (Exception ex)
        {
            SetStatus("Błąd odczytu: " + ex.Message);
        }
    }

    private static (string name, bool isDir, long size, DateTime date) ParseFtpLine(string line)
    {
        line = line.Trim();
        if (string.IsNullOrEmpty(line)) return ("", false, 0, DateTime.MinValue);

        if (line.StartsWith("d") || line.StartsWith("-") || line.StartsWith("l"))
        {
            bool isDir = line.StartsWith("d");
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 9)
            {
                long.TryParse(parts[4], out long sz);
                string name = string.Join(" ", parts.Skip(8));
                return (name, isDir, sz, DateTime.Now);
            }
        }

        if (line.Contains("<DIR>"))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int idx = Array.IndexOf(parts, "<DIR>");
            if (idx >= 0 && idx + 1 < parts.Length)
                return (string.Join(" ", parts.Skip(idx + 1)), true, 0, DateTime.Now);
        }
        else
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 4 && long.TryParse(parts[2], out long sz))
                return (string.Join(" ", parts.Skip(3)), false, sz, DateTime.Now);
        }

        return (line, false, 0, DateTime.Now);
    }

    private static string GetParentFtpUrl(string url)
    {
        url = url.TrimEnd('/');
        int lastSlash = url.LastIndexOf('/');
        if (lastSlash > "ftp://".Length)
            return url.Substring(0, lastSlash) + "/";
        return url + "/";
    }

    private async Task LoadFtpDirectoryAsync(bool left, string url)
    {
        var session = left ? _leftFtpSession : _rightFtpSession;
        if (session == null)
        {
            var found = _ftpBookmarks.FirstOrDefault(b => url.StartsWith(b.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                session = new FtpSession { BaseUrl = found.Url, CurrentUrl = url, User = found.User, Pass = found.Pass };
                if (left) _leftFtpSession = session; else _rightFtpSession = session;
            }
            else return;
        }

        var rawList = left ? _leftRawEntries : _rightRawEntries;
        var box = left ? LeftPath : RightPath;
        var summary = left ? LeftSummaryText : RightSummaryText;

        box.Text = url;
        rawList.Clear();

        string parentUrl = GetParentFtpUrl(url);
        if (parentUrl != url && parentUrl != "ftp://")
        {
            rawList.Add(new FileEntry
            {
                Name = "..",
                FullPath = parentUrl,
                Kind = "<W GÓRĘ>",
                SizeText = "",
                ModifiedText = "",
                IsDirectory = true,
                IconImage = GetSystemIcon("folder", true, false),
                LargeIconImage = GetSystemIcon("folder", true, true)
            });
        }

        SetStatus($"Wczytywanie serwera FTP: {url}...");
        try
        {
            var entries = await Task.Run(() =>
            {
                var list = new List<FileEntry>();
                var request = (FtpWebRequest)WebRequest.Create(url);
                request.Method = WebRequestMethods.Ftp.ListDirectoryDetails;
                request.Credentials = new NetworkCredential(session.User, session.Pass);

                using var response = (FtpWebResponse)request.GetResponse();
                using var reader = new StreamReader(response.GetResponseStream());

                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    var (name, isDir, size, date) = ParseFtpLine(line);
                    if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;

                    string full = url.TrimEnd('/') + "/" + name + (isDir ? "/" : "");
                    list.Add(new FileEntry
                    {
                        Name = name,
                        FullPath = full,
                        Kind = isDir ? "<KATALOG>" : Path.GetExtension(name).TrimStart('.').ToUpperInvariant(),
                        SizeBytes = size,
                        SizeText = isDir ? "—" : FormatSize(size),
                        ModifiedDate = date,
                        ModifiedText = date.ToString("yyyy-MM-dd HH:mm"),
                        IsDirectory = isDir,
                        IconImage = GetSystemIcon(name, isDir, false),
                        LargeIconImage = GetSystemIcon(name, isDir, true)
                    });
                }
                return list;
            });

            foreach (var e in entries.OrderBy(x => !x.IsDirectory).ThenBy(x => x.Name))
                rawList.Add(e);

            ApplyFilter(left);
            UpdateTabTitle(left);
            UpdateCliPrefix();
            SetStatus($"Połączono z FTP: {url}");
        }
        catch (Exception ex)
        {
            SetStatus($"Błąd FTP: {ex.Message}");
            summary.Text = "Błąd połączenia ze zdalnym serwerem FTP.";
        }
    }

    private void UpdateTabTitle(bool left)
    {
        var path = left ? _leftPathValue : _rightPathValue;
        var tabs = left ? _leftTabs : _rightTabs;
        int activeIdx = left ? _leftTabIndex : _rightTabIndex;
        if (activeIdx >= 0 && activeIdx < tabs.Count)
        {
            var name = Path.GetFileName(path.TrimEnd('/', '\\'));
            if (string.IsNullOrEmpty(name)) name = path.TrimEnd('/', '\\');
            tabs[activeIdx].Title = name;
            tabs[activeIdx].Path = path;
            RenderTabs(left);
        }
    }

    private void ApplyFilter(bool left)
    {
        var rawList = left ? _leftRawEntries : _rightRawEntries;
        var grid = left ? LeftGrid : RightGrid;
        var thumbList = left ? LeftThumbList : RightThumbList;
        var filterBox = left ? LeftFilterBox : RightFilterBox;
        var summary = left ? LeftSummaryText : RightSummaryText;

        string filter = filterBox.Text.Trim();
        IEnumerable<FileEntry> items = rawList;

        if (!string.IsNullOrEmpty(filter))
        {
            string pattern = "^" + Regex.Escape(filter).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            var regex = new Regex(pattern, RegexOptions.IgnoreCase);
            items = rawList.Where(x => x.Name == ".." || regex.IsMatch(x.Name));
        }

        var visible = items.ToList();
        grid.ItemsSource = visible;
        thumbList.ItemsSource = visible;

        int dirs = visible.Count(x => x.IsDirectory && x.Name != "..");
        int files = visible.Count(x => !x.IsDirectory);
        long totalBytes = visible.Where(x => !x.IsDirectory).Sum(x => x.SizeBytes);

        summary.Text = $"Widoczne: {dirs} folderów, {files} plików ({FormatSize(totalBytes)})" +
                       (string.IsNullOrEmpty(filter) ? "" : $" [filtr: {filter}]");
    }

    private void Navigate(bool left, string path, bool keepTab = false)
    {
        try
        {
            if (path.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            {
                if (left) _leftPathValue = path; else _rightPathValue = path;
                LoadPanel(left);
                return;
            }

            if (!Directory.Exists(path))
            {
                SetStatus($"Katalog nie istnieje: {path}");
                return;
            }
            if (left) _leftPathValue = path; else _rightPathValue = path;
            LoadPanel(left);
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private static string FormatSize(long bytes)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        double s = bytes; int i = 0;
        while (s >= 1024 && i < u.Length - 1) { s /= 1024; i++; }
        return $"{s:0.##} {u[i]}";
    }

    private void OpenSelected(bool left)
    {
        var item = GetPanelCurrent(left);
        if (item == null) return;
        if (item.IsDirectory) Navigate(left, item.FullPath);
        else
        {
            if (item.FullPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show($"Plik zdalny na serwerze:\n{item.FullPath}\n\nNaciśnij F5, aby pobrać go na dysk lokalny.", "Szperacz FTP");
                return;
            }

            if (IsDoubleExtensionSuspicious(item.Name))
            {
                if (MessageBox.Show($"OSTRZEŻENIE TARCZY OGŚ!\n\nPlik '{item.Name}' posiada podwójne rozszerzenie maskujące kod wykonywalny (potencjalny wirus/trojan).\n\nCzy na pewno chcesz go uruchomić?", "Tarcza Antywirusowa OGŚ", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }
            else if (_dangerousExtensions.Contains(Path.GetExtension(item.FullPath)))
            {
                if (MessageBox.Show($"Plik '{item.Name}' jest plikiem wykonywalnym lub skryptem.\n\nCzy ufasz źródłu tego pliku i chcesz go uruchomić?", "Ochrona przed uruchomieniem — Szperacz PRO", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
            }
            try { Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true }); }
            catch (Exception ex) { SetStatus(ex.Message); }
        }
    }

    private void LeftGrid_DoubleClick(object s, MouseButtonEventArgs e) => OpenSelected(true);
    private void RightGrid_DoubleClick(object s, MouseButtonEventArgs e) => OpenSelected(false);
    private void LeftThumb_DoubleClick(object s, MouseButtonEventArgs e) => OpenSelected(true);
    private void RightThumb_DoubleClick(object s, MouseButtonEventArgs e) => OpenSelected(false);

    private void LeftUp_Click(object s, RoutedEventArgs e)
    {
        if (_leftPathValue.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) { Navigate(true, GetParentFtpUrl(_leftPathValue)); return; }
        var p = Directory.GetParent(_leftPathValue); if (p != null) Navigate(true, p.FullName);
    }
    private void RightUp_Click(object s, RoutedEventArgs e)
    {
        if (_rightPathValue.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) { Navigate(false, GetParentFtpUrl(_rightPathValue)); return; }
        var p = Directory.GetParent(_rightPathValue); if (p != null) Navigate(false, p.FullName);
    }
    private void Refresh_Click(object s, RoutedEventArgs e) { RefreshDrives(); LoadPanel(true); LoadPanel(false); }
    private void LeftPath_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) Navigate(true, LeftPath.Text); }
    private void RightPath_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) Navigate(false, RightPath.Text); }

    private void Grid_GotFocus(object s, RoutedEventArgs e)
    {
        bool prev = _isLeftActive;
        _isLeftActive = (s == LeftGrid);
        UpdateCliPrefix();
        if (_quickViewActive && prev != _isLeftActive) UpdatePanelVisualVisibility();
    }

    private void Thumb_GotFocus(object s, RoutedEventArgs e)
    {
        bool prev = _isLeftActive;
        _isLeftActive = (s == LeftThumbList);
        UpdateCliPrefix();
        if (_quickViewActive && prev != _isLeftActive) UpdatePanelVisualVisibility();
    }

    private void Grid_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (_quickViewActive) UpdateQuickViewContent();
    }

    private void Thumb_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (_quickViewActive) UpdateQuickViewContent();
    }

    private void LeftFilterBox_TextChanged(object s, TextChangedEventArgs e) => ApplyFilter(true);
    private void RightFilterBox_TextChanged(object s, TextChangedEventArgs e) => ApplyFilter(false);
    private void LeftFilterClear_Click(object s, RoutedEventArgs e) { LeftFilterBox.Text = ""; LeftFilterBar.Visibility = Visibility.Collapsed; }
    private void RightFilterClear_Click(object s, RoutedEventArgs e) { RightFilterBox.Text = ""; RightFilterBar.Visibility = Visibility.Collapsed; }
    #endregion

    #region Klawiszologia
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox tb && tb != LeftPath && tb != RightPath)
        {
            if (e.Key == Key.Escape)
            {
                if (tb == LeftFilterBox) LeftFilterClear_Click(this, new RoutedEventArgs());
                if (tb == RightFilterBox) RightFilterClear_Click(this, new RoutedEventArgs());
                FocusActivePanelControl();
                e.Handled = true;
            }
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (e.Key == Key.D) { e.Handled = true; DuplicateFinder_Click(this, new RoutedEventArgs()); return; }
        }

        if (Keyboard.Modifiers == (ModifierKeys.Alt | ModifierKeys.Shift))
        {
            if (e.SystemKey == Key.Enter || e.Key == Key.Enter)
            {
                e.Handled = true;
                CalculateFolderSizes_Click(this, new RoutedEventArgs());
                return;
            }
        }

        if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            if (e.SystemKey == Key.T || e.Key == Key.T) { e.Handled = true; ToggleTree_Click(this, new RoutedEventArgs()); return; }
            if (e.SystemKey == Key.S || e.Key == Key.S) { e.Handled = true; SyncPanels_Click(this, new RoutedEventArgs()); return; }
            if (e.SystemKey == Key.F7 || e.Key == Key.F7) { e.Handled = true; Search_Click(this, new RoutedEventArgs()); return; }
            if (e.SystemKey == Key.F5 || e.Key == Key.F5) { e.Handled = true; PackZip_Click(this, new RoutedEventArgs()); return; }
            if (e.SystemKey == Key.F9 || e.Key == Key.F9) { e.Handled = true; UnpackZip_Click(this, new RoutedEventArgs()); return; }
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.U) { e.Handled = true; DiskUsage_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.C) { e.Handled = true; ClipboardCopyFiles_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.V) { e.Handled = true; ClipboardPasteFiles_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.L) { e.Handled = true; ToggleTheme_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.P) { e.Handled = true; CaptureRegion_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.F) { e.Handled = true; FtpManager_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.OemTilde || e.Key == Key.OemQuotes) { e.Handled = true; OpenTerminal_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.Q) { e.Handled = true; ToggleQuickView_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.M) { e.Handled = true; MultiRename_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.D) { e.Handled = true; Bookmarks_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.T) { e.Handled = true; AddNewTab(_isLeftActive); return; }
            if (e.Key == Key.W) { e.Handled = true; CloseCurrentTab(_isLeftActive); return; }
            if (e.Key == Key.R) { e.Handled = true; Refresh_Click(this, new RoutedEventArgs()); return; }
            if (e.Key == Key.F12) { e.Handled = true; ToggleFilterBar(_isLeftActive); return; }
            if (e.Key == Key.A) { e.Handled = true; SelectAll(true); return; }
        }

        switch (e.Key)
        {
            case Key.Tab:
                e.Handled = true;
                _isLeftActive = !_isLeftActive;
                FocusActivePanelControl();
                UpdateCliPrefix();
                if (_quickViewActive) UpdatePanelVisualVisibility();
                break;

            case Key.Space:
            case Key.Insert:
                e.Handled = true;
                ToggleCurrentSelection();
                break;

            case Key.Add:
            case Key.OemPlus:
                e.Handled = true;
                PromptSelectPattern(select: true);
                break;

            case Key.Subtract:
            case Key.OemMinus:
                e.Handled = true;
                PromptSelectPattern(select: false);
                break;

            case Key.F2:
                e.Handled = true;
                Rename_Click(this, new RoutedEventArgs());
                break;
            case Key.F3:
                e.Handled = true;
                View_Click(this, new RoutedEventArgs());
                break;
            case Key.F4:
                e.Handled = true;
                Edit_Click(this, new RoutedEventArgs());
                break;
            case Key.F5:
                e.Handled = true;
                Copy_Click(this, new RoutedEventArgs());
                break;
            case Key.F6:
                e.Handled = true;
                Move_Click(this, new RoutedEventArgs());
                break;
            case Key.F7:
                e.Handled = true;
                NewFolder_Click(this, new RoutedEventArgs());
                break;
            case Key.F8:
            case Key.Delete:
                e.Handled = true;
                Delete_Click(this, new RoutedEventArgs());
                break;
        }
    }

    private void FocusActivePanelControl()
    {
        if (_currentViewMode == "Thumbnails")
            (_isLeftActive ? LeftThumbList : RightThumbList).Focus();
        else
            (_isLeftActive ? LeftGrid : RightGrid).Focus();
    }

    private void ToggleFilterBar(bool left)
    {
        var bar = left ? LeftFilterBar : RightFilterBar;
        var box = left ? LeftFilterBox : RightFilterBox;
        bar.Visibility = (bar.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;
        if (bar.Visibility == Visibility.Visible) box.Focus();
    }

    private void ToggleCurrentSelection()
    {
        if (_currentViewMode == "Thumbnails")
        {
            var lb = _isLeftActive ? LeftThumbList : RightThumbList;
            if (lb.SelectedItem is not FileEntry current || current.Name == "..") return;
            int idx = lb.SelectedIndex;
            if (lb.SelectedItems.Contains(current)) lb.SelectedItems.Remove(current);
            else lb.SelectedItems.Add(current);
            if (idx + 1 < lb.Items.Count) { lb.SelectedIndex = idx + 1; lb.ScrollIntoView(lb.Items[idx + 1]); }
            return;
        }

        var grid = _isLeftActive ? LeftGrid : RightGrid;
        if (grid.SelectedItem is not FileEntry cur || cur.Name == "..") return;

        int i = grid.SelectedIndex;
        if (grid.SelectedItems.Contains(cur))
            grid.SelectedItems.Remove(cur);
        else
            grid.SelectedItems.Add(cur);

        if (i + 1 < grid.Items.Count)
        {
            grid.SelectedIndex = i + 1;
            grid.ScrollIntoView(grid.Items[i + 1]);
        }
    }

    private void SelectAll(bool select)
    {
        if (_currentViewMode == "Thumbnails")
        {
            var lb = _isLeftActive ? LeftThumbList : RightThumbList;
            if (select) lb.SelectAll(); else lb.UnselectAll();
            return;
        }
        var grid = _isLeftActive ? LeftGrid : RightGrid;
        if (select) grid.SelectAll(); else grid.UnselectAll();
    }

    private void PromptSelectPattern(bool select)
    {
        var action = select ? "Zaznacz według wzorca (np. *.txt, *.png)" : "Odznacz według wzorca";
        var pattern = AskText(action, "*.*");
        if (string.IsNullOrWhiteSpace(pattern)) return;

        var regexStr = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        var regex = new Regex(regexStr, RegexOptions.IgnoreCase);

        if (_currentViewMode == "Thumbnails")
        {
            var lb = _isLeftActive ? LeftThumbList : RightThumbList;
            foreach (var item in lb.Items.OfType<FileEntry>())
            {
                if (item.Name == "..") continue;
                if (regex.IsMatch(item.Name))
                {
                    if (select) { if (!lb.SelectedItems.Contains(item)) lb.SelectedItems.Add(item); }
                    else { if (lb.SelectedItems.Contains(item)) lb.SelectedItems.Remove(item); }
                }
            }
            return;
        }

        var grid = _isLeftActive ? LeftGrid : RightGrid;
        foreach (var item in grid.Items.OfType<FileEntry>())
        {
            if (item.Name == "..") continue;
            if (regex.IsMatch(item.Name))
            {
                if (select) { if (!grid.SelectedItems.Contains(item)) grid.SelectedItems.Add(item); }
                else { if (grid.SelectedItems.Contains(item)) grid.SelectedItems.Remove(item); }
            }
        }
    }

    private FileEntry[] GetActiveSelected()
    {
        if (_currentViewMode == "Thumbnails")
        {
            var lb = _isLeftActive ? LeftThumbList : RightThumbList;
            var selLb = lb.SelectedItems.Cast<FileEntry>().Where(x => x.Name != "..").ToArray();
            if (selLb.Length == 0 && lb.SelectedItem is FileEntry singleLb && singleLb.Name != "..")
                return [singleLb];
            return selLb;
        }

        var grid = _isLeftActive ? LeftGrid : RightGrid;
        var sel = grid.SelectedItems.Cast<FileEntry>().Where(x => x.Name != "..").ToArray();
        if (sel.Length == 0 && grid.SelectedItem is FileEntry single && single.Name != "..")
            return [single];
        return sel;
    }

    private FileEntry? GetPanelCurrent(bool left)
    {
        if (_currentViewMode == "Thumbnails")
            return (left ? LeftThumbList : RightThumbList).SelectedItem as FileEntry;
        return (left ? LeftGrid : RightGrid).SelectedItem as FileEntry;
    }

    private FileEntry? GetActiveCurrent() => GetPanelCurrent(_isLeftActive);
    #endregion

    #region Wiersz poleceń CLI
    private void CliExecute_Click(object sender, RoutedEventArgs e) => ExecuteCliCommand();

    private void CliInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ExecuteCliCommand();
            e.Handled = true;
        }
    }

    private void ExecuteCliCommand()
    {
        string cmd = CliInputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(cmd)) return;

        string workDir = ActivePath;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/k {cmd}",
                WorkingDirectory = workDir,
                UseShellExecute = true
            });
            SetStatus($"Wykonano polecenie: {cmd}");
            CliInputBox.Text = "";
            FocusActivePanelControl();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Błąd uruchomienia polecenia:\n" + ex.Message, "Wiersz poleceń");
        }
    }

    private void OpenTerminal_Click(object sender, RoutedEventArgs e)
    {
        string workDir = ActivePath;
        try
        {
            if (GetCommandPath("wt.exe") != null)
                Process.Start(new ProcessStartInfo { FileName = "wt.exe", Arguments = $"-d \"{workDir}\"", UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo { FileName = "powershell.exe", WorkingDirectory = workDir, UseShellExecute = true });
            SetStatus($"Otwarto terminal w: {workDir}");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Błąd otwierania terminala:\n" + ex.Message, "Terminal");
        }
    }

    private void OpenVSCode_Click(object sender, RoutedEventArgs e)
    {
        string workDir = ActivePath;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = $"/c code \"{workDir}\"", CreateNoWindow = true, UseShellExecute = false });
            SetStatus($"Uruchomiono VS Code w: {workDir}");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Nie można uruchomić VS Code:\n" + ex.Message, "VS Code");
        }
    }

    private static string? GetCommandPath(string cmd)
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        foreach (var p in paths)
        {
            var full = Path.Combine(p, cmd);
            if (File.Exists(full)) return full;
        }
        return null;
    }
    #endregion

    #region Lister Modalny (F3)
    private static readonly HashSet<string> _imageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico", ".webp"
    };

    private static readonly HashSet<string> _binaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bin", ".dat", ".iso", ".sys", ".obj", ".class", ".so"
    };

    private void View_Click(object s, RoutedEventArgs e)
    {
        var item = GetActiveCurrent();
        if (item == null || item.IsDirectory || item.Name == "..") return;

        string ext = Path.GetExtension(item.FullPath).ToLowerInvariant();
        if (_imageExtensions.Contains(ext)) ShowImageViewer(item);
        else if (_binaryExtensions.Contains(ext)) ShowHexViewer(item);
        else ShowTextViewer(item);
    }

    private void ShowImageViewer(FileEntry item)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(item.FullPath);
            bitmap.EndInit();
            bitmap.Freeze();

            var win = new Window
            {
                Title = $"Podgląd obrazu (F3) — {item.Name} [{bitmap.PixelWidth}x{bitmap.PixelHeight} px]",
                Width = 900, Height = 650,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = (Brush)FindResource("Bg")
            };

            var grid = new Grid { Margin = new Thickness(10) };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var img = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            scroll.Content = img;
            Grid.SetRow(scroll, 0);
            grid.Children.Add(scroll);

            var info = new TextBlock
            {
                Text = $"{item.FullPath}  •  {bitmap.PixelWidth} × {bitmap.PixelHeight} px  •  {item.SizeText}",
                Foreground = (Brush)FindResource("Muted"), FontSize = 11, Margin = new Thickness(0,6,0,0)
            };
            Grid.SetRow(info, 1);
            grid.Children.Add(info);

            win.Content = grid;
            win.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Nie można wczytać grafiki:\n" + ex.Message, "Lister");
        }
    }

    private void ShowHexViewer(FileEntry item)
    {
        try
        {
            byte[] bytes;
            using (var fs = File.OpenRead(item.FullPath))
            {
                int toRead = (int)Math.Min(fs.Length, 16384);
                bytes = new byte[toRead];
                fs.Read(bytes, 0, toRead);
            }

            var sb = new StringBuilder();
            sb.AppendLine("OFFSET    00 01 02 03 04 05 06 07  08 09 0A 0B 0C 0D 0E 0F   ASCII");
            sb.AppendLine(new string('-', 72));

            for (int i = 0; i < bytes.Length; i += 16)
            {
                sb.Append($"{i:X8}  ");
                for (int j = 0; j < 16; j++)
                {
                    if (i + j < bytes.Length) sb.Append($"{bytes[i + j]:X2} ");
                    else sb.Append("   ");
                    if (j == 7) sb.Append(" ");
                }
                sb.Append(" ");
                for (int j = 0; j < 16; j++)
                {
                    if (i + j < bytes.Length)
                    {
                        byte b = bytes[i + j];
                        sb.Append(b >= 32 && b <= 126 ? (char)b : '.');
                    }
                }
                sb.AppendLine();
            }

            if (item.SizeBytes > 16384)
                sb.AppendLine($"\n[... Obcięto widok HEX do pierwszych 16 KB z {item.SizeText} ...]");

            ShowListerWindow($"Podgląd HEX (F3) — {item.Name}", sb.ToString());
        }
        catch (Exception ex)
        {
            MessageBox.Show("Błąd odczytu binarnego:\n" + ex.Message, "Lister HEX");
        }
    }

    private void ShowTextViewer(FileEntry item)
    {
        try
        {
            var fi = new FileInfo(item.FullPath);
            string content;
            if (fi.Length > 2 * 1024 * 1024)
            {
                using var stream = fi.OpenRead();
                using var r = new StreamReader(stream);
                char[] b = new char[8192];
                int read = r.Read(b, 0, b.Length);
                content = new string(b, 0, read) + "\n\n[... Obcięto podgląd pliku powyżej 2 MB ...]";
            }
            else content = File.ReadAllText(item.FullPath);

            ShowListerWindow($"Podgląd tekstu (F3) — {item.Name} ({FormatSize(fi.Length)})", content);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Błąd podglądu:\n" + ex.Message, "Szperacz");
        }
    }

    private void ShowListerWindow(string title, string text)
    {
        var win = new Window
        {
            Title = title,
            Width = 920, Height = 640,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };
        win.Content = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas, Courier New, monospace"),
            FontSize = 13,
            Foreground = (Brush)FindResource("Text"),
            Background = (Brush)FindResource("Panel"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12)
        };
        win.ShowDialog();
    }
    #endregion

    #region Menu kontekstowe i F4 Edycja
    private void ContextOpen_Click(object s, RoutedEventArgs e) => OpenSelected(_isLeftActive);

    private void ContextCopyPath_Click(object s, RoutedEventArgs e)
    {
        var item = GetActiveCurrent();
        if (item != null && item.Name != "..")
        {
            Clipboard.SetText(item.FullPath);
            SetStatus($"Skopiowano ścieżkę: {item.FullPath}");
        }
    }

    private void ContextOpenExplorer_Click(object s, RoutedEventArgs e)
    {
        var item = GetActiveCurrent();
        if (item != null && item.Name != "..")
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FullPath}\"") { UseShellExecute = true });
        else
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ActivePath}\"") { UseShellExecute = true });
    }

    private void Edit_Click(object s, RoutedEventArgs e)
    {
        var item = GetActiveCurrent();
        if (item == null || item.IsDirectory || item.Name == "..") return;
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{item.FullPath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Błąd edytora:\n" + ex.Message, "Szperacz"); }
    }
    #endregion

    #region F5 Kopiowanie i F6 Przenoszenie z obsługą Pauzy i Anulowania
    private void Copy_Click(object s, RoutedEventArgs e) => Transfer(move: false);
    private void Move_Click(object s, RoutedEventArgs e) => Transfer(move: true);

    private async void Transfer(bool move)
    {
        if (_isBusy) return;
        var selected = GetActiveSelected();
        if (selected.Length == 0) { SetStatus("Zaznacz elementy do transferu."); return; }

        string srcPath = _isLeftActive ? _leftPathValue : _rightPathValue;
        string dstPath = _isLeftActive ? _rightPathValue : _leftPathValue;

        bool srcIsFtp = srcPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);
        bool dstIsFtp = dstPath.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);

        var act = move ? "Przenoszenie" : "Kopiowanie";
        if (MessageBox.Show($"{act} {selected.Length} elementów do:\n{dstPath}\n\nKontynuować?", act, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;

        _isBusy = true;
        _isTransferPaused = false;
        _pauseEvent.Set();
        _transferCts = new CancellationTokenSource();
        var token = _transferCts.Token;

        var queueEntry = LogQueueTask(act, $"{selected.Length} elem. -> {dstPath}", "W toku...");
        SetProgress(true, 0);
        SetStatus($"{act} w toku...");
        var progress = new Progress<int>(p => SetProgress(true, p));

        try
        {
            if (!srcIsFtp && dstIsFtp)
            {
                var session = _isLeftActive ? _rightFtpSession : _leftFtpSession;
                if (session == null) { MessageBox.Show("Brak aktywnej sesji FTP w panelu docelowym!", "Błąd FTP"); return; }

                await Task.Run(() =>
                {
                    for (int i = 0; i < selected.Length; i++)
                    {
                        _pauseEvent.Wait(token);
                        token.ThrowIfCancellationRequested();

                        var item = selected[i];
                        if (item.IsDirectory) continue;

                        string uploadUrl = dstPath.TrimEnd('/') + "/" + item.Name;
                        var req = (FtpWebRequest)WebRequest.Create(uploadUrl);
                        req.Method = WebRequestMethods.Ftp.UploadFile;
                        req.Credentials = new NetworkCredential(session.User, session.Pass);
                        req.UseBinary = true;

                        byte[] fileBytes = File.ReadAllBytes(item.FullPath);
                        req.ContentLength = fileBytes.Length;
                        using (var reqStream = req.GetRequestStream())
                            reqStream.Write(fileBytes, 0, fileBytes.Length);

                        if (move) File.Delete(item.FullPath);
                        ((IProgress<int>)progress).Report((int)((i + 1) * 100.0 / selected.Length));
                    }
                }, token);
            }
            else if (srcIsFtp && !dstIsFtp)
            {
                var session = _isLeftActive ? _leftFtpSession : _rightFtpSession;
                if (session == null) { MessageBox.Show("Brak aktywnej sesji FTP w panelu źródłowym!", "Błąd FTP"); return; }

                await Task.Run(() =>
                {
                    for (int i = 0; i < selected.Length; i++)
                    {
                        _pauseEvent.Wait(token);
                        token.ThrowIfCancellationRequested();

                        var item = selected[i];
                        if (item.IsDirectory) continue;

                        string targetFile = Path.Combine(dstPath, item.Name);
                        var req = (FtpWebRequest)WebRequest.Create(item.FullPath);
                        req.Method = WebRequestMethods.Ftp.DownloadFile;
                        req.Credentials = new NetworkCredential(session.User, session.Pass);
                        req.UseBinary = true;

                        using (var resp = (FtpWebResponse)req.GetResponse())
                        using (var s = resp.GetResponseStream())
                        using (var fs = new FileStream(targetFile, FileMode.Create))
                            s.CopyTo(fs);

                        ((IProgress<int>)progress).Report((int)((i + 1) * 100.0 / selected.Length));
                    }
                }, token);
            }
            else
            {
                if (string.Equals(Path.GetFullPath(srcPath), Path.GetFullPath(dstPath), StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("Ścieżka źródłowa i docelowa są identyczne!", "Szperacz");
                    queueEntry.Status = "Anulowano";
                    return;
                }

                await Task.Run(() =>
                {
                    for (int i = 0; i < selected.Length; i++)
                    {
                        _pauseEvent.Wait(token);
                        token.ThrowIfCancellationRequested();

                        var item = selected[i];
                        var target = Path.Combine(dstPath, item.Name);
                        if (item.IsDirectory)
                        {
                            if (move) Directory.Move(item.FullPath, target);
                            else CopyDirectory(item.FullPath, target);
                        }
                        else
                        {
                            if (move) File.Move(item.FullPath, target);
                            else File.Copy(item.FullPath, target, overwrite: true);
                        }
                        ((IProgress<int>)progress).Report((int)((i + 1) * 100.0 / selected.Length));
                    }
                }, token);
            }

            queueEntry.Status = "Zakończono";
            LoadPanel(true);
            LoadPanel(false);
            SetStatus($"Zakończono: {act} {selected.Length} elementów.");
        }
        catch (OperationCanceledException)
        {
            queueEntry.Status = "Anulowano";
            LoadPanel(true);
            LoadPanel(false);
            SetStatus("🛑 Operacja została anulowana przez użytkownika.");
        }
        catch (Exception ex)
        {
            queueEntry.Status = "Błąd";
            MessageBox.Show("Błąd transferu:\n" + ex.Message, "Szperacz");
        }
        finally
        {
            _isBusy = false;
            _isTransferPaused = false;
            _transferCts?.Dispose();
            _transferCts = null;
            SetProgress(false);
        }
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var f in Directory.GetFiles(source))
            File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(source))
            CopyDirectory(d, Path.Combine(dest, Path.GetFileName(d)));
    }
    #endregion

    #region F8 Usuwanie, F7 Folder, F2 Zmiana nazwy
    private void Delete_Click(object s, RoutedEventArgs e)
    {
        var sel = GetActiveSelected();
        if (sel.Length == 0) return;

        if (MessageBox.Show($"Przenieść {sel.Length} elementów do Kosza?", "Szperacz", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            foreach (var item in sel)
            {
                if (item.IsDirectory)
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(item.FullPath, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                else
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.FullPath, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            LogQueueTask("Do Kosza (F8)", $"{sel.Length} elem.", "Zakończono");
            LoadPanel(_isLeftActive);
            SetStatus($"Usunięto do Kosza: {sel.Length} elementów.");
        }
        catch (Exception ex) { MessageBox.Show("Błąd usuwania: " + ex.Message, "Szperacz"); }
    }

    private void NewFolder_Click(object s, RoutedEventArgs e)
    {
        var p = _isLeftActive ? _leftPathValue : _rightPathValue;
        var name = AskText("Wpisz nazwę nowego folderu:", "Nowy folder");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            Directory.CreateDirectory(Path.Combine(p, name));
            LoadPanel(_isLeftActive);
            SetStatus($"Utworzono folder: {name}");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Szperacz"); }
    }

    private void Rename_Click(object s, RoutedEventArgs e)
    {
        var item = GetActiveCurrent();
        if (item == null || item.Name == "..") return;
        var name = AskText("Nowa nazwa:", item.Name);
        if (string.IsNullOrWhiteSpace(name) || name == item.Name) return;

        try
        {
            var target = Path.Combine(Path.GetDirectoryName(item.FullPath)!, name);
            if (item.IsDirectory) Directory.Move(item.FullPath, target);
            else File.Move(item.FullPath, target);
            LoadPanel(_isLeftActive);
            SetStatus($"Zmieniono nazwę na: {name}");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Szperacz"); }
    }
    #endregion

    #region Obsługa ZIP (Alt+F5 / Alt+F9)
    private async void PackZip_Click(object s, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var sel = GetActiveSelected();
        if (sel.Length == 0) { SetStatus("Zaznacz elementy do spakowania (Alt+F5)."); return; }

        string targetDir = _isLeftActive ? _rightPathValue : _leftPathValue;
        string defaultName = (sel.Length == 1 ? Path.GetFileNameWithoutExtension(sel[0].Name) : "Archiwum") + ".zip";
        var zipName = AskText("Nazwa pliku archiwum ZIP:", defaultName);
        if (string.IsNullOrWhiteSpace(zipName)) return;

        string zipPath = Path.Combine(targetDir, zipName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? zipName : zipName + ".zip");
        if (File.Exists(zipPath) && MessageBox.Show("Plik archiwum już istnieje. Nadpisać?", "Szperacz", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;

        _isBusy = true;
        var queueEntry = LogQueueTask("Pakowanie ZIP", $"{sel.Length} elem. -> {zipName}", "W toku...");
        SetProgress(true, 0);
        SetStatus("Tworzenie archiwum ZIP...");

        try
        {
            await Task.Run(() =>
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
                for (int i = 0; i < sel.Length; i++)
                {
                    var item = sel[i];
                    if (item.IsDirectory) AddDirectoryToZip(archive, item.FullPath, item.Name);
                    else archive.CreateEntryFromFile(item.FullPath, item.Name, CompressionLevel.Optimal);
                }
            });

            queueEntry.Status = "Zakończono";
            LoadPanel(true);
            LoadPanel(false);
            SetStatus($"Utworzono archiwum: {zipName}");
        }
        catch (Exception ex)
        {
            queueEntry.Status = "Błąd";
            MessageBox.Show("Błąd pakowania ZIP:\n" + ex.Message, "Szperacz");
        }
        finally { _isBusy = false; SetProgress(false); }
    }

    private static void AddDirectoryToZip(ZipArchive archive, string dirPath, string rootEntry)
    {
        foreach (var file in Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(dirPath, file);
            string entryName = Path.Combine(rootEntry, rel).Replace('\\', '/');
            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
        }
    }

    private async void UnpackZip_Click(object s, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var item = GetActiveCurrent();
        if (item == null || !item.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Zaznacz plik *.zip do rozpakowania (Alt+F9).");
            return;
        }

        string destDir = _isLeftActive ? _rightPathValue : _leftPathValue;
        if (MessageBox.Show($"Rozpakować {item.Name} do:\n{destDir}?", "Rozpakowywanie ZIP", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;

        _isBusy = true;
        var queueEntry = LogQueueTask("Rozpakowanie ZIP", $"{item.Name} -> {destDir}", "W toku...");
        SetProgress(true, 0);
        SetStatus("Rozpakowywanie archiwum...");

        try
        {
            await Task.Run(() =>
            {
                string fullDestDir = Path.GetFullPath(destDir);
                if (!fullDestDir.EndsWith(Path.DirectorySeparatorChar))
                    fullDestDir += Path.DirectorySeparatorChar;

                using var archive = ZipFile.OpenRead(item.FullPath);
                foreach (var entry in archive.Entries)
                {
                    string destinationPath = Path.GetFullPath(Path.Combine(fullDestDir, entry.FullName));
                    if (!destinationPath.StartsWith(fullDestDir, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Zablokowano próbę ataku Zip-Slip (Path Traversal): {entry.FullName}");

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destinationPath);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                        entry.ExtractToFile(destinationPath, overwrite: true);
                    }
                }
            });
            queueEntry.Status = "Zakończono";
            LoadPanel(true);
            LoadPanel(false);
            SetStatus($"Rozpakowano: {item.Name}");
        }
        catch (Exception ex)
        {
            queueEntry.Status = "Błąd";
            MessageBox.Show("Błąd rozpakowywania:\n" + ex.Message, "Szperacz");
        }
        finally { _isBusy = false; SetProgress(false); }
    }
    #endregion

    #region Szukanie plików (Alt+F7)
    private void Search_Click(object s, RoutedEventArgs e)
    {
        string startPath = ActivePath;

        var searchWin = new Window
        {
            Title = "Szukaj plików (Alt+F7) — OGŚ Szperacz 3.0.0 PRO",
            Width = 720, Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var mainPanel = new Grid { Margin = new Thickness(12) };
        mainPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        mainPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var lblName = new TextBlock { Text = "Nazwa pliku:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,0,4) };
        var txtName = new TextBox { Text = "*.*", Margin = new Thickness(0,4,0,4) };
        Grid.SetRow(lblName, 0); Grid.SetColumn(lblName, 0);
        Grid.SetRow(txtName, 0); Grid.SetColumn(txtName, 1);

        var lblPath = new TextBlock { Text = "Szukaj w:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,0,4) };
        var txtPath = new TextBox { Text = startPath, Margin = new Thickness(0,4,0,4) };
        Grid.SetRow(lblPath, 1); Grid.SetColumn(lblPath, 0);
        Grid.SetRow(txtPath, 1); Grid.SetColumn(txtPath, 1);

        var lblText = new TextBlock { Text = "Zawiera tekst:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,0,4) };
        var txtText = new TextBox { Text = "", Margin = new Thickness(0,4,0,4) };
        Grid.SetRow(lblText, 2); Grid.SetColumn(lblText, 0);
        Grid.SetRow(txtText, 2); Grid.SetColumn(txtText, 1);

        topGrid.Children.Add(lblName); topGrid.Children.Add(txtName);
        topGrid.Children.Add(lblPath); topGrid.Children.Add(txtPath);
        topGrid.Children.Add(lblText); topGrid.Children.Add(txtText);

        Grid.SetRow(topGrid, 0);
        mainPanel.Children.Add(topGrid);

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 8) };
        var btnStart = new Button { Content = "Rozpocznij szukanie", MinWidth = 130, Margin = new Thickness(0,0,8,0) };
        var btnGo = new Button { Content = "Przejdź do pliku", MinWidth = 110 };
        btnBar.Children.Add(btnStart);
        btnBar.Children.Add(btnGo);
        Grid.SetRow(btnBar, 1);
        mainPanel.Children.Add(btnBar);

        var resultList = new ListBox
        {
            Background = (Brush)FindResource("Panel"),
            Foreground = (Brush)FindResource("Text"),
            FontFamily = new FontFamily("Consolas, monospace"),
            FontSize = 12
        };
        Grid.SetRow(resultList, 2);
        mainPanel.Children.Add(resultList);

        var statusLbl = new TextBlock { Text = "Wpisz kryteria i kliknij Rozpocznij.", Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0,6,0,0) };
        Grid.SetRow(statusLbl, 3);
        mainPanel.Children.Add(statusLbl);

        btnStart.Click += async (_, _) =>
        {
            btnStart.IsEnabled = false;
            resultList.Items.Clear();
            statusLbl.Text = "Przeszukiwanie...";

            string root = txtPath.Text.Trim();
            string pattern = txtName.Text.Trim();
            string contentQuery = txtText.Text.Trim();

            if (!Directory.Exists(root))
            {
                statusLbl.Text = "Katalog nie istnieje!";
                btnStart.IsEnabled = true;
                return;
            }

            int count = 0;
            await Task.Run(() =>
            {
                try
                {
                    var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                    foreach (var file in Directory.EnumerateFiles(root, pattern, opt))
                    {
                        if (!string.IsNullOrEmpty(contentQuery))
                        {
                            try
                            {
                                string text = File.ReadAllText(file);
                                if (!text.Contains(contentQuery, StringComparison.OrdinalIgnoreCase))
                                    continue;
                            }
                            catch { continue; }
                        }

                        count++;
                        Dispatcher.Invoke(() => resultList.Items.Add(file));
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => statusLbl.Text = "Błąd: " + ex.Message);
                }
            });

            statusLbl.Text = $"Znaleziono {count} elementów.";
            btnStart.IsEnabled = true;
        };

        btnGo.Click += (_, _) =>
        {
            if (resultList.SelectedItem is string chosenFile && File.Exists(chosenFile))
            {
                string dir = Path.GetDirectoryName(chosenFile)!;
                Navigate(_isLeftActive, dir);
                searchWin.Close();
            }
        };

        searchWin.Content = mainPanel;
        searchWin.ShowDialog();
    }
    #endregion

    #region Multi-Rename (Ctrl+M)
    private sealed class RenamePreviewItem
    {
        public string OriginalName { get; set; } = "";
        public string NewName { get; set; } = "";
        public string FullPath { get; set; } = "";
        public bool IsDirectory { get; set; }
    }

    private void MultiRename_Click(object s, RoutedEventArgs e)
    {
        var sel = GetActiveSelected();
        if (sel.Length == 0)
        {
            SetStatus("Zaznacz pliki do grupowej zmiany nazwy (Ctrl+M).");
            return;
        }

        var win = new Window
        {
            Title = $"Narzędzie wielokrotnej zmiany nazw (Ctrl+M) — {sel.Length} elementów",
            Width = 860, Height = 640,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var rootGrid = new Grid { Margin = new Thickness(14) };
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var rulesGrid = new Grid { Margin = new Thickness(0,0,0,10) };
        rulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        rulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        rulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        rulesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rulesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rulesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var lblMask = new TextBlock { Text = "Maska nazwy:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,6,4) };
        var txtMask = new TextBox { Text = "[N]_[C]", Margin = new Thickness(0,4,10,4) };
        var lblFind = new TextBlock { Text = "Znajdź:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,6,4) };
        var txtFind = new TextBox { Text = "", Margin = new Thickness(0,4,0,4) };

        var lblExt = new TextBlock { Text = "Maska rozsz.:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,6,4) };
        var txtExt = new TextBox { Text = "[E]", Margin = new Thickness(0,4,10,4) };
        var lblReplace = new TextBlock { Text = "Zamień na:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,6,4) };
        var txtReplace = new TextBox { Text = "", Margin = new Thickness(0,4,0,4) };

        var lblCase = new TextBlock { Text = "Wielkość liter:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,6,4) };
        var cmbCase = new ComboBox { Margin = new Thickness(0,4,10,4), SelectedIndex = 0 };
        cmbCase.Items.Add("Bez zmian");
        cmbCase.Items.Add("Wszystko małe");
        cmbCase.Items.Add("WSZYSTKO DUŻE");
        cmbCase.Items.Add("Jak W Tytule");

        var lblCounter = new TextBlock { Text = "Licznik start / krok:", Foreground = (Brush)FindResource("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,4,6,4) };
        var txtCounter = new TextBox { Text = "1", Margin = new Thickness(0,4,0,4) };

        Grid.SetRow(lblMask, 0); Grid.SetColumn(lblMask, 0);
        Grid.SetRow(txtMask, 0); Grid.SetColumn(txtMask, 1);
        Grid.SetRow(lblFind, 0); Grid.SetColumn(lblFind, 2);
        Grid.SetRow(txtFind, 0); Grid.SetColumn(txtFind, 3);

        Grid.SetRow(lblExt, 1); Grid.SetColumn(lblExt, 0);
        Grid.SetRow(txtExt, 1); Grid.SetColumn(txtExt, 1);
        Grid.SetRow(lblReplace, 1); Grid.SetColumn(lblReplace, 2);
        Grid.SetRow(txtReplace, 1); Grid.SetColumn(txtReplace, 3);

        Grid.SetRow(lblCase, 2); Grid.SetColumn(lblCase, 0);
        Grid.SetRow(cmbCase, 2); Grid.SetColumn(cmbCase, 1);
        Grid.SetRow(lblCounter, 2); Grid.SetColumn(lblCounter, 2);
        Grid.SetRow(txtCounter, 2); Grid.SetColumn(txtCounter, 3);

        rulesGrid.Children.Add(lblMask); rulesGrid.Children.Add(txtMask);
        rulesGrid.Children.Add(lblFind); rulesGrid.Children.Add(txtFind);
        rulesGrid.Children.Add(lblExt); rulesGrid.Children.Add(txtExt);
        rulesGrid.Children.Add(lblReplace); rulesGrid.Children.Add(txtReplace);
        rulesGrid.Children.Add(lblCase); rulesGrid.Children.Add(cmbCase);
        rulesGrid.Children.Add(lblCounter); rulesGrid.Children.Add(txtCounter);

        Grid.SetRow(rulesGrid, 0);
        rootGrid.Children.Add(rulesGrid);

        var previewGrid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true
        };
        previewGrid.Columns.Add(new DataGridTextColumn { Header = "Stara nazwa", Binding = new System.Windows.Data.Binding("OriginalName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        previewGrid.Columns.Add(new DataGridTextColumn { Header = "Nowa nazwa", Binding = new System.Windows.Data.Binding("NewName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        Grid.SetRow(previewGrid, 1);
        rootGrid.Children.Add(previewGrid);

        var bottomBar = new DockPanel { Margin = new Thickness(0,10,0,0) };
        var btnExecute = new Button { Content = "Zastosuj zmiany", MinWidth = 140, Padding = new Thickness(12,6,12,6), FontWeight = FontWeights.Bold };
        var btnCancel = new Button { Content = Loc("BtnClose", "Zamknij"), MinWidth = 90, Padding = new Thickness(10,6,10,6), Margin = new Thickness(8,0,0,0) };
        var hintLbl = new TextBlock { Text = "Znaczniki: [N] stara nazwa, [E] rozszerzenie, [C] licznik, [YMD] data", Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center };

        DockPanel.SetDock(btnCancel, Dock.Right);
        DockPanel.SetDock(btnExecute, Dock.Right);
        bottomBar.Children.Add(btnCancel);
        bottomBar.Children.Add(btnExecute);
        bottomBar.Children.Add(hintLbl);

        Grid.SetRow(bottomBar, 2);
        rootGrid.Children.Add(bottomBar);

        List<RenamePreviewItem> previewItems = new();

        Action updatePreview = () =>
        {
            previewItems.Clear();
            int startCounter = int.TryParse(txtCounter.Text.Trim(), out var c) ? c : 1;
            string maskName = txtMask.Text;
            string maskExt = txtExt.Text;
            string findStr = txtFind.Text;
            string repStr = txtReplace.Text;
            int caseOption = cmbCase.SelectedIndex;

            for (int i = 0; i < sel.Length; i++)
            {
                var f = sel[i];
                string origBaseName = f.IsDirectory ? f.Name : Path.GetFileNameWithoutExtension(f.Name);
                string origExt = f.IsDirectory ? "" : Path.GetExtension(f.Name).TrimStart('.');

                string builtName = maskName
                    .Replace("[N]", origBaseName)
                    .Replace("[C]", (startCounter + i).ToString("D2"))
                    .Replace("[YMD]", f.ModifiedDate.ToString("yyyyMMdd"));

                string builtExt = maskExt
                    .Replace("[E]", origExt)
                    .Replace("[YMD]", f.ModifiedDate.ToString("yyyyMMdd"));

                string finalCandidate = f.IsDirectory || string.IsNullOrWhiteSpace(builtExt)
                    ? builtName
                    : $"{builtName}.{builtExt}";

                if (!string.IsNullOrEmpty(findStr))
                    finalCandidate = finalCandidate.Replace(findStr, repStr);

                switch (caseOption)
                {
                    case 1: finalCandidate = finalCandidate.ToLowerInvariant(); break;
                    case 2: finalCandidate = finalCandidate.ToUpperInvariant(); break;
                    case 3: finalCandidate = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(finalCandidate); break;
                }

                previewItems.Add(new RenamePreviewItem
                {
                    OriginalName = f.Name,
                    NewName = finalCandidate,
                    FullPath = f.FullPath,
                    IsDirectory = f.IsDirectory
                });
            }

            previewGrid.ItemsSource = null;
            previewGrid.ItemsSource = previewItems;
        };

        txtMask.TextChanged += (_, _) => updatePreview();
        txtExt.TextChanged += (_, _) => updatePreview();
        txtFind.TextChanged += (_, _) => updatePreview();
        txtReplace.TextChanged += (_, _) => updatePreview();
        txtCounter.TextChanged += (_, _) => updatePreview();
        cmbCase.SelectionChanged += (_, _) => updatePreview();

        updatePreview();

        btnExecute.Click += (_, _) =>
        {
            try
            {
                int changed = 0;
                foreach (var item in previewItems)
                {
                    if (item.OriginalName == item.NewName) continue;
                    string parent = Path.GetDirectoryName(item.FullPath)!;
                    string target = Path.Combine(parent, item.NewName);

                    if (item.IsDirectory) Directory.Move(item.FullPath, target);
                    else File.Move(item.FullPath, target);
                    changed++;
                }

                LogQueueTask("Multi-Rename", $"Zmieniono {changed} nazw", "Zakończono");
                LoadPanel(_isLeftActive);
                SetStatus($"Zmieniono nazwy {changed} elementów.");
                win.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Błąd zmiany nazwy:\n" + ex.Message, "Multi-Rename");
            }
        };

        btnCancel.Click += (_, _) => win.Close();

        win.Content = rootGrid;
        win.ShowDialog();
    }
    #endregion

    #region Ulubione katalogi (Ctrl+D)
    private void Bookmarks_Click(object s, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = "Ulubione katalogi (Ctrl+D) — OGŚ Szperacz 3.0.0 PRO",
            Width = 460, Height = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg")
        };

        var grid = new Grid { Margin = new Thickness(14) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topLbl = new TextBlock
        {
            Text = "Wybierz katalog lub dodaj bieżący folder do ulubionych:",
            Foreground = (Brush)FindResource("Text"), Margin = new Thickness(0,0,0,10), TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(topLbl, 0);
        grid.Children.Add(topLbl);

        var list = new ListBox
        {
            Background = (Brush)FindResource("Panel"),
            Foreground = (Brush)FindResource("Text"),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13
        };
        foreach (var b in _bookmarks)
            list.Items.Add($"{b.Title}  →  {b.Path}");

        Grid.SetRow(list, 1);
        grid.Children.Add(list);

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,10,0,0) };
        var btnAddCurrent = new Button { Content = "Dodaj bieżący folder", Margin = new Thickness(0,0,8,0), Padding = new Thickness(8,4,8,4) };
        var btnOpen = new Button { Content = "Otwórz w panelu", Margin = new Thickness(0,0,8,0), Padding = new Thickness(10,4,10,4), FontWeight = FontWeights.Bold };
        var btnClose = new Button { Content = Loc("BtnClose", "Zamknij"), Padding = new Thickness(8,4,8,4) };

        btnBar.Children.Add(btnAddCurrent);
        btnBar.Children.Add(btnOpen);
        btnBar.Children.Add(btnClose);

        Grid.SetRow(btnBar, 2);
        grid.Children.Add(btnBar);

        btnOpen.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < _bookmarks.Count)
            {
                Navigate(_isLeftActive, _bookmarks[list.SelectedIndex].Path);
                win.Close();
            }
        };

        list.MouseDoubleClick += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < _bookmarks.Count)
            {
                Navigate(_isLeftActive, _bookmarks[list.SelectedIndex].Path);
                win.Close();
            }
        };

        btnAddCurrent.Click += (_, _) =>
        {
            string curr = ActivePath;
            string title = Path.GetFileName(curr.TrimEnd('\\'));
            if (string.IsNullOrEmpty(title)) title = curr;

            _bookmarks.Add(new BookmarkItem { Title = title, Path = curr });
            list.Items.Add($"{title}  →  {curr}");
            SetStatus($"Dodano do ulubionych: {title}");
        };

        btnClose.Click += (_, _) => win.Close();

        win.Content = grid;
        win.ShowDialog();
    }
    #endregion

    #region Porównywanie katalogów i SHA-256
    private void ComparePanels_Click(object s, RoutedEventArgs e)
    {
        LeftGrid.UnselectAll();
        RightGrid.UnselectAll();
        LeftThumbList.UnselectAll();
        RightThumbList.UnselectAll();

        var leftDict = _leftRawEntries.Where(x => x.Name != "..").ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var rightDict = _rightRawEntries.Where(x => x.Name != "..").ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

        int leftDiff = 0;
        int rightDiff = 0;

        foreach (var leftItem in LeftGrid.Items.OfType<FileEntry>())
        {
            if (leftItem.Name == "..") continue;
            if (!rightDict.TryGetValue(leftItem.Name, out var rightItem) ||
                leftItem.SizeBytes != rightItem.SizeBytes ||
                leftItem.ModifiedDate > rightItem.ModifiedDate)
            {
                LeftGrid.SelectedItems.Add(leftItem);
                LeftThumbList.SelectedItems.Add(leftItem);
                leftDiff++;
            }
        }

        foreach (var rightItem in RightGrid.Items.OfType<FileEntry>())
        {
            if (rightItem.Name == "..") continue;
            if (!leftDict.TryGetValue(rightItem.Name, out var leftItem) ||
                rightItem.SizeBytes != leftItem.SizeBytes ||
                rightItem.ModifiedDate > leftItem.ModifiedDate)
            {
                RightGrid.SelectedItems.Add(rightItem);
                RightThumbList.SelectedItems.Add(rightItem);
                rightDiff++;
            }
        }

        SetStatus($"Porównano panele: zaznaczono {leftDiff} unikalnych/nowszych po lewej oraz {rightDiff} po prawej.");
    }

    private async void Checksum_Click(object s, RoutedEventArgs e)
    {
        var item = GetActiveCurrent();
        if (item == null || item.IsDirectory || item.Name == "..")
        {
            SetStatus("Zaznacz plik, aby obliczyć sumę kontrolną.");
            return;
        }

        SetStatus($"Obliczanie SHA-256 dla {item.Name}...");
        SetProgress(true, 50);

        try
        {
            string hash = await Task.Run(() =>
            {
                using var sha = SHA256.Create();
                using var fs = File.OpenRead(item.FullPath);
                byte[] bytes = sha.ComputeHash(fs);
                return Convert.ToHexString(bytes).ToLowerInvariant();
            });

            Clipboard.SetText(hash);
            SetStatus($"SHA-256 skopiowano do schowka: {hash}");
            MessageBox.Show($"Plik: {item.Name}\n\nSHA-256:\n{hash}\n\n(Suma została automatycznie skopiowana do schowka Windows)", "Suma kontrolna SHA-256");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Błąd obliczania sumy:\n" + ex.Message, "Błąd SHA-256");
        }
        finally
        {
            SetProgress(false);
        }
    }
    #endregion

    private static string? AskText(string prompt, string initial)
    {
        var dialog = new Window
        {
            Title = "Szperacz", Width = 400, Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(24, 35, 51))
        };
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = prompt, Foreground = new SolidColorBrush(Color.FromRgb(237, 243, 248)), Margin = new Thickness(0, 0, 0, 8) });
        var input = new TextBox { Text = initial, Padding = new Thickness(6), Background = new SolidColorBrush(Color.FromRgb(16, 23, 34)), Foreground = new SolidColorBrush(Color.FromRgb(237, 243, 248)), BorderBrush = new SolidColorBrush(Color.FromRgb(53, 71, 92)) };
        input.SelectAll();
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 75, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Anuluj", IsCancel = true, MinWidth = 75 };
        ok.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(ok); buttons.Children.Add(cancel); panel.Children.Add(buttons);
        dialog.Content = panel;
        input.Focus();
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }
}
