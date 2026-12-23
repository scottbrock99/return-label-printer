using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ReturnLabelPrinter.Controls;
using ReturnLabelPrinter.Core;
using Mat = OpenCvSharp.Mat;

namespace ReturnLabelPrinter;

public sealed class PageThumb(int index, string label) : System.ComponentModel.INotifyPropertyChanged
{
    BitmapSource? thumb;
    public int Index { get; } = index;
    public string Label { get; } = label;
    public BitmapSource? Thumb
    {
        get => thumb;
        set { thumb = value; PropertyChanged?.Invoke(this, new(nameof(Thumb))); }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public sealed record RecentItem(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

public partial class MainWindow : Window
{
    // 300 DPI is plenty of source detail for a 203 DPI printer. Together with Area downscaling and the
    // Otsu black/white step this is the pipeline that made barcodes scan reliably in 1.0.2: keep it.
    const double RenderDpi = 300;
    static readonly (double W, double H) Default4x6 = (4.0, 6.0);

    readonly AppSettings settings;
    readonly DispatcherTimer previewTimer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    readonly DispatcherTimer infoTimer = new() { Interval = TimeSpan.FromSeconds(9) };
    readonly ObservableCollection<PageThumb> pages = new();

    PdfLoader? pdf;
    int pageIndex;
    Mat? page;                // current page, 8-bit gray at RenderDpi (never disposed while a preview may read it)
    Mat? label;               // final label at the printer's dot grid
    int labelDpi;
    readonly Stack<RectD?> undo = new();
    readonly Stack<RectD?> redo = new();
    PrinterInfo? printerInfo;
    PaperInfo? paper;
    UpdateResult? update;     // last answer from the update check, if any
    bool printedThisFile;
    bool loadingUi;
    int previewVersion, loadVersion;
    bool dragging;            // live crop drag: skip the (slower) barcode sharpening until the mouse is released
    SharpenReport? lastReport;

    public MainWindow(AppSettings settings)
    {
        this.settings = settings;
        InitializeComponent();
        loadingUi = true;

        RestorePlacement();
        BwCheck.IsChecked = settings.BlackAndWhite;
        SharpenCheck.IsChecked = settings.SharpenBarcodes;
        DarknessSlider.Value = Math.Clamp(settings.Darkness, -50, 50);
        LockRatioToggle.IsChecked = settings.LockRatio;
        CropView.LockRatio = settings.LockRatio;
        MenuAutoDetect.IsChecked = settings.AutoDetect;
        UpdateThemeChecks();
        UpdateDarknessText();
        PagesList.ItemsSource = pages;
        loadingUi = false;

        Wire();
        RefreshRecent();
        UpdateUi();
        Loaded += async (_, _) => await LoadPrintersAsync();
        Loaded += async (_, _) => await CheckForUpdatesQuietlyAsync();
        App.ThemeChanged += () => { UpdateUi(); CropView.InvalidateVisual(); PreviewView.InvalidateVisual(); };
    }

    // =================================================================== wiring

    void Wire()
    {
        OpenButton.Click += async (_, _) => await OpenWithDialogAsync();
        EmptyOpenButton.Click += async (_, _) => await OpenWithDialogAsync();
        MoreButton.Click += (_, _) => { MoreMenu.PlacementTarget = MoreButton; MoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; MoreMenu.IsOpen = true; };
        MenuPaperSizes.Click += (_, _) => ShowPaperSizes();
        MenuCalibration.Click += async (_, _) => await PrintCalibrationAsync();
        MenuRefreshPrinters.Click += async (_, _) => await LoadPrintersAsync(refresh: true);
        MenuAutoDetect.Click += (_, _) => { settings.AutoDetect = MenuAutoDetect.IsChecked; settings.Save(); };
        foreach (var m in new[] { MenuThemeSystem, MenuThemeLight, MenuThemeDark })
            m.Click += (s, _) => SetTheme((string)((MenuItem)s).Tag);
        MenuShortcuts.Click += (_, _) => ShowShortcuts();
        MenuAbout.Click += (_, _) => ShowAbout();
        MenuUpdates.Click += (_, _) => ShowAbout(checkNow: true);
        UpdateButton.Click += (_, _) => ShowAbout();

        RotateLeftButton.Click += (_, _) => RotatePage(clockwise: false);
        RotateRightButton.Click += (_, _) => RotatePage(clockwise: true);
        DetectButton.Click += async (_, _) => await DetectAsync(automatic: false);
        LockRatioToggle.Click += (_, _) => SetLockRatio(LockRatioToggle.IsChecked == true);
        UndoButton.Click += (_, _) => Undo();
        RedoButton.Click += (_, _) => Redo();
        ClearButton.Click += (_, _) => CommitCrop(null);
        PreviewToggle.Click += (_, _) => ShowPreview(PreviewToggle.IsChecked == true);
        ThumbFrame.MouseLeftButtonUp += (_, _) => { if (label != null) ShowPreview(true); };

        ZoomInButton.Click += (_, _) => ActiveView.ZoomBy(1.25);
        ZoomOutButton.Click += (_, _) => ActiveView.ZoomBy(1 / 1.25);
        FitButton.Click += (_, _) => ActiveView.FitToWindow();
        ActualButton.Click += (_, _) => ActiveView.ZoomToActual();
        CropView.ZoomChanged += UpdateZoomText;
        PreviewView.ZoomChanged += UpdateZoomText;

        CropView.CropChanging += _ => { dragging = Mouse.LeftButton == MouseButtonState.Pressed; SchedulePreview(); };
        CropView.CropCommitted += (before, after) =>
        {
            dragging = false;
            undo.Push(before); redo.Clear();
            SchedulePreview(); UpdateUi();
        };
        CropView.LostMouseCapture += (_, _) => { if (dragging) { dragging = false; SchedulePreview(); } };

        PrinterBox.SelectionChanged += async (_, _) => { if (!loadingUi) await SelectPrinterAsync(); };
        PaperBox.SelectionChanged += (_, _) => { if (!loadingUi) OnPaperChanged(userChoice: true); };
        BwCheck.Click += (_, _) => { settings.BlackAndWhite = BwCheck.IsChecked == true; settings.Save(); SchedulePreview(); };
        SharpenCheck.Click += (_, _) => { settings.SharpenBarcodes = SharpenCheck.IsChecked == true; settings.Save(); SchedulePreview(); };
        DarknessSlider.ValueChanged += (_, _) =>
        {
            if (loadingUi) return;
            settings.Darkness = (int)DarknessSlider.Value; UpdateDarknessText(); SchedulePreview();
        };
        DarknessSlider.MouseDoubleClick += (_, _) => DarknessSlider.Value = 0;
        PrintButton.Click += async (_, _) => await PrintAsync();

        PagesList.SelectionChanged += async (_, _) =>
        {
            if (loadingUi || PagesList.SelectedItem is not PageThumb t || t.Index == pageIndex) return;
            await LoadPageAsync(t.Index);
        };

        InfoClose.Click += (_, _) => HideInfo();
        infoTimer.Tick += (_, _) => HideInfo();
        previewTimer.Tick += async (_, _) => { previewTimer.Stop(); await BuildLabelAsync(); };

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => DropOverlay.Visibility = Visibility.Collapsed;
        Drop += async (_, e) =>
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            var f = DroppedPdf(e);
            if (f != null) await OpenAsync(f);
            else ShowInfo(InfoKind.Warning, "Only PDF files can be opened.");
        };

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) => SavePlacement();
        Closed += (_, _) => pdf?.Dispose();
    }

    CropCanvas ActiveView => PreviewView.Visibility == Visibility.Visible ? PreviewView : CropView;

    // =================================================================== opening files

    async Task OpenWithDialogAsync()
    {
        var d = new OpenFileDialog { Filter = "PDF files (*.pdf)|*.pdf", Title = "Open a return label PDF" };
        if (settings.RecentFiles.FirstOrDefault() is string last && Directory.Exists(Path.GetDirectoryName(last)))
            d.InitialDirectory = Path.GetDirectoryName(last);
        if (d.ShowDialog(this) == true) await OpenAsync(d.FileName);
    }

    public void OpenFromCommandLine(string path) => _ = Dispatcher.InvokeAsync(async () => await OpenAsync(path), DispatcherPriority.ApplicationIdle);

    /// <summary>Called when a second launch hands over a file (or "" just to show this window).</summary>
    public async void BringToFrontAndOpen(string path)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;
        Focus();
        if (!string.IsNullOrEmpty(path)) await OpenAsync(path);
    }

    async void Recent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path })
        {
            if (File.Exists(path)) await OpenAsync(path);
            else
            {
                settings.RecentFiles.Remove(path); settings.Save(); RefreshRecent();
                ShowInfo(InfoKind.Warning, $"{Path.GetFileName(path)} has been moved or deleted.");
            }
        }
    }

    async Task OpenAsync(string path)
    {
        int version = ++loadVersion;
        SetBusy(true);
        HideInfo();
        try
        {
            var loaded = await PdfLoader.OpenAsync(path);
            if (version != loadVersion) { loaded.Dispose(); return; }
            pdf?.Dispose();
            pdf = loaded;
            printedThisFile = false;
            settings.AddRecent(path); settings.Save(); RefreshRecent();
            FileText.Text = pdf.PageCount > 1 ? $"{Path.GetFileName(path)}  ·  {pdf.PageCount} pages" : Path.GetFileName(path);
            Title = $"{Path.GetFileName(path)} - Return Label Printer";

            loadingUi = true;
            pages.Clear();
            for (int i = 0; i < pdf.PageCount; i++) pages.Add(new PageThumb(i, $"Page {i + 1}"));
            PagesList.SelectedIndex = 0;
            loadingUi = false;

            await LoadPageAsync(0);
            if (version == loadVersion) _ = RenderThumbsAsync(pdf, version);
        }
        catch (Exception ex)
        {
            ShowInfo(InfoKind.Error, $"Couldn't open {Path.GetFileName(path)}. {ex.Message}");
        }
        finally
        {
            if (version == loadVersion) SetBusy(false);
            UpdateUi();
        }
    }

    async Task RenderThumbsAsync(PdfLoader doc, int version)
    {
        if (doc.PageCount < 2) return;
        for (int i = 0; i < Math.Min(doc.PageCount, 40); i++)
        {
            if (version != loadVersion) return;
            try
            {
                using var m = await doc.RenderGrayAsync(i, 28);
                if (version != loadVersion) return;
                pages[i].Thumb = ToBitmapSource(m);
            }
            catch { /* thumbnails are optional */ }
        }
    }

    async Task LoadPageAsync(int index)
    {
        if (pdf == null) return;
        int version = loadVersion;
        SetBusy(true);
        try
        {
            var m = await pdf.RenderGrayAsync(index, RenderDpi);
            if (version != loadVersion) return;
            // A landscape page is turned upright; rotate buttons fix anything else.
            if (m.Width > m.Height) m = LabelProcessor.Rotate(m, clockwise: true);
            pageIndex = index;
            page = m;
            undo.Clear(); redo.Clear();
            CropView.Crop = null;
            CropView.Image = ToBitmapSource(m);
            ShowPreview(false);
            ClearLabel();
            if (settings.AutoDetect) await DetectAsync(automatic: true);
            else ShowInfo(InfoKind.Info, "Drag a box around the shipping label.");
        }
        catch (Exception ex)
        {
            ShowInfo(InfoKind.Error, $"Couldn't show page {index + 1}. {ex.Message}");
        }
        finally { SetBusy(false); UpdateUi(); }
    }

    // =================================================================== crop editing

    double Ratio => paper?.Ratio ?? Default4x6.W / Default4x6.H;

    void CommitCrop(RectD? r)
    {
        if (r == CropView.Crop) return;
        undo.Push(CropView.Crop); redo.Clear();
        CropView.Crop = r;
        SchedulePreview(); UpdateUi();
    }

    void Undo()
    {
        if (undo.Count == 0) return;
        redo.Push(CropView.Crop); CropView.Crop = undo.Pop();
        SchedulePreview(); UpdateUi();
    }

    void Redo()
    {
        if (redo.Count == 0) return;
        undo.Push(CropView.Crop); CropView.Crop = redo.Pop();
        SchedulePreview(); UpdateUi();
    }

    void SetLockRatio(bool on)
    {
        settings.LockRatio = on; settings.Save();
        CropView.LockRatio = on;
        LockRatioToggle.IsChecked = on;
        if (on && page != null && CropView.Crop is RectD c) CommitCrop(CropMath.FitRatio(c, Ratio, page.Width, page.Height));
        CropView.InvalidateVisual();
    }

    void RotatePage(bool clockwise)
    {
        if (page == null) return;
        int W = page.Width, H = page.Height;
        page = LabelProcessor.Rotate(page, clockwise);
        RectD? c = CropView.Crop is RectD r ? (clockwise ? CropMath.RotateCW(r, W, H) : CropMath.RotateCCW(r, W, H)) : null;
        // The crop turns with the page, but it now has the wrong shape for the stock; re-fit it.
        if (c is RectD rc && settings.LockRatio) c = CropMath.FitRatio(rc, Ratio, page.Width, page.Height);
        undo.Clear(); redo.Clear(); // old coordinates no longer apply
        CropView.Image = ToBitmapSource(page);
        CropView.Crop = c;
        SchedulePreview(); UpdateUi();
    }

    async Task DetectAsync(bool automatic)
    {
        if (page == null) return;
        var src = page;
        DetectionResult? found;
        try { found = await Task.Run(() => LabelDetector.Detect(src)); }
        catch { found = null; }
        if (src != page) return;

        if (found == null)
        {
            ShowInfo(automatic ? InfoKind.Info : InfoKind.Warning,
                "Couldn't find the label automatically. Drag a box around it.");
            return;
        }

        var r = found.Rect;
        bool turned = false;
        if (found.Landscape)
        {
            // The label is printed sideways on the page; turn the page so the label is upright.
            int W = page.Width, H = page.Height;
            page = LabelProcessor.Rotate(page, clockwise: true);
            r = CropMath.RotateCW(r, W, H);
            CropView.Image = ToBitmapSource(page);
            undo.Clear(); redo.Clear();
            turned = true;
        }
        if (settings.LockRatio) r = CropMath.FitRatio(r, Ratio, page.Width, page.Height);
        if (turned) { CropView.Crop = r; SchedulePreview(); UpdateUi(); }
        else CommitCrop(r);

        ShowInfo(InfoKind.Success, turned
            ? "Label found and turned upright. If it's upside down, press Rotate right twice."
            : "Label found. Adjust the box if needed, then print.");
    }

    // =================================================================== label output

    void SchedulePreview() { previewTimer.Stop(); previewTimer.Start(); }

    (int W, int H, int Dpi) OutputSize()
    {
        int dpi = printerInfo?.Dpi ?? PrinterService.FallbackDpi;
        if (paper != null) { var (w, h) = PrinterService.LabelPixels(paper, dpi); return (w, h, dpi); }
        return ((int)Math.Round(Default4x6.W * dpi), (int)Math.Round(Default4x6.H * dpi), dpi);
    }

    static (Mat, SharpenReport?) MakeLabel(Mat src, RectD crop, int w, int h, bool bw, int darkness, bool sharpen) =>
        LabelProcessor.Build(src, crop.ToCv(src.Width, src.Height), w, h, bw, darkness, sharpen);

    async Task BuildLabelAsync()
    {
        int version = ++previewVersion;
        if (page == null || CropView.Crop is not RectD crop) { ClearLabel(); UpdateUi(); return; }
        var src = page;
        var (w, h, dpi) = OutputSize();
        bool bw = BwCheck.IsChecked == true;
        int dark = (int)DarknessSlider.Value;
        bool sharpen = SharpenCheck.IsChecked == true && !dragging;
        Mat result; SharpenReport? report;
        try { (result, report) = await Task.Run(() => MakeLabel(src, crop, w, h, bw, dark, sharpen)); }
        catch (Exception ex) { ShowInfo(InfoKind.Error, $"Couldn't build the label. {ex.Message}"); return; }
        if (version != previewVersion) { result.Dispose(); return; }
        if (!dragging) lastReport = report;

        label?.Dispose();
        label = result;
        labelDpi = dpi;
        var bmp = ToBitmapSource(result);
        LabelThumb.Source = bmp;
        ThumbPlaceholder.Visibility = Visibility.Collapsed;
        PreviewView.SwapImage(bmp);
        string stock = paper != null ? $"{paper.WidthIn:0.00} × {paper.HeightIn:0.00} in" : "4 × 6 in";
        string bars = SharpenCheck.IsChecked != true ? ""
            : dragging ? "\nBarcodes are sharpened when you let go"
            : report == null ? ""
            : report.Found == 0 ? "\nNo Code 128 barcode found to sharpen"
            : report.Sharpened == report.Found ? $"\n{Plural(report.Sharpened, "barcode")} sharpened to whole dots"
            : $"\n{report.Sharpened} of {Plural(report.Found, "barcode")} sharpened (others left as they are)";
        OutputText.Text = $"{stock}  ·  {w} × {h} dots at {dpi} DPI{bars}";
        UpdateUi();
    }

    static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    void ClearLabel()
    {
        previewVersion++;
        label?.Dispose(); label = null;
        LabelThumb.Source = null;
        ThumbPlaceholder.Visibility = Visibility.Visible;
        OutputText.Text = "";
        PreviewView.Image = null;
    }

    void ShowPreview(bool on)
    {
        if (on && label == null) on = false;
        PreviewToggle.IsChecked = on;
        PreviewView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CropView.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = on
            ? "This is exactly what will print, dot for dot · wheel to zoom"
            : "Drag corners to resize · drag inside to move · arrows nudge · right-drag to pan";
        if (on) PreviewView.FitToWindow();
        UpdateZoomText();
        UpdateUi();
    }

    // =================================================================== printers

    async Task LoadPrintersAsync(bool refresh = false)
    {
        IReadOnlyList<string> names; string? def;
        try
        {
            (names, def) = await Task.Run(() => (PrinterService.InstalledPrinters(), PrinterService.DefaultPrinter()));
        }
        catch (Exception ex) { ShowInfo(InfoKind.Error, $"Couldn't list printers. {ex.Message}"); return; }

        loadingUi = true;
        PrinterBox.ItemsSource = names;
        string? pick = names.FirstOrDefault(n => n == settings.Printer)
            ?? names.FirstOrDefault(n => n.Contains("Y813", StringComparison.OrdinalIgnoreCase))
            ?? names.FirstOrDefault(n => new[] { "label", "thermal", "zebra", "rollo", "munbyn", "phomemo", "jadens", "itari", "4x6" }
                    .Any(k => n.Contains(k, StringComparison.OrdinalIgnoreCase)))
            ?? def ?? names.FirstOrDefault();
        PrinterBox.SelectedItem = pick;
        loadingUi = false;

        if (names.Count == 0) { ShowStockChip(InfoKind.Error, "No printers are installed."); UpdateUi(); return; }
        await SelectPrinterAsync(refresh);
    }

    async Task SelectPrinterAsync(bool refresh = false)
    {
        if (PrinterBox.SelectedItem is not string name) return;
        settings.Printer = name; settings.Save();
        PaperBox.IsEnabled = false;
        ShowStockChip(InfoKind.Info, "Reading paper sizes…");
        try
        {
            var info = await Task.Run(() => PrinterService.GetInfo(name, refresh));
            if (PrinterBox.SelectedItem as string != name) return;
            printerInfo = info;
            loadingUi = true;
            PaperBox.ItemsSource = info.Papers;
            PaperInfo? chosen = null;
            if (settings.PaperByPrinter.TryGetValue(name, out var saved)) chosen = info.Papers.FirstOrDefault(p => p.Name == saved);
            chosen ??= info.BestMatch;
            PaperBox.SelectedItem = chosen;
            loadingUi = false;
            PaperBox.IsEnabled = info.Papers.Count > 0;
            OnPaperChanged(userChoice: false);
        }
        catch (Exception ex)
        {
            printerInfo = null; paper = null;
            PaperBox.ItemsSource = null;
            ShowStockChip(InfoKind.Error, ex.Message);
            UpdateUi();
        }
    }

    void OnPaperChanged(bool userChoice)
    {
        paper = PaperBox.SelectedItem as PaperInfo;
        if (userChoice && paper != null && printerInfo != null)
        {
            settings.PaperByPrinter[printerInfo.Name] = paper.Name; settings.Save();
        }
        UpdateStockChip();
        CropView.Ratio = Ratio;
        if (settings.LockRatio && page != null && CropView.Crop is RectD c)
        {
            var fitted = CropMath.FitRatio(c, Ratio, page.Width, page.Height);
            if (Math.Abs(fitted.W / fitted.H - c.W / c.H) > 0.002) CommitCrop(fitted);
        }
        CropView.InvalidateVisual();
        SchedulePreview(); UpdateUi();
    }

    void UpdateStockChip()
    {
        if (printerInfo == null) return;
        if (printerInfo.Papers.Count == 0) { ShowStockChip(InfoKind.Error, "This printer reports no paper sizes. Check its driver."); return; }
        if (paper == null)
        {
            ShowStockChip(InfoKind.Warning, "No 4 × 6 size found. Pick your label stock below, or add a 4 × 6 / 100 × 150 mm size in the printer's settings.");
            return;
        }
        bool near4x6 = Math.Abs(paper.WidthMm - 101.6) + Math.Abs(paper.HeightMm - 152.4) <= 8.5;
        if (near4x6) ShowStockChip(InfoKind.Success, $"Label stock ready · {printerInfo.Dpi} DPI");
        else ShowStockChip(InfoKind.Warning, "This isn't 4 × 6 stock. The label will be scaled to fit it.");
    }

    void ShowStockChip(InfoKind kind, string text)
    {
        Tint(StockChip, StockChipIcon, StockChipText, kind);
        StockChipText.Text = text;
        StockChip.Visibility = Visibility.Visible;
    }

    // =================================================================== printing

    async Task PrintAsync()
    {
        if (label == null || paper == null || PrinterBox.SelectedItem is not string printer || page == null || CropView.Crop is not RectD crop) return;
        var p = paper; int dpi = OutputSize().Dpi; var src = page;
        bool bw = BwCheck.IsChecked == true; int dark = (int)DarknessSlider.Value;
        bool sharpen = SharpenCheck.IsChecked == true;
        var pp = p;
        Mat Recompose(int d)
        {
            var (w, h) = PrinterService.LabelPixels(pp, d);
            return MakeLabel(src, crop, w, h, bw, dark, sharpen).Item1;
        }
        SetBusy(true);
        PrintButton.IsEnabled = false;
        Mat? lbl = null;
        try
        {
            // Always build from the current crop and settings, so a pending preview can never be what prints.
            lbl = await Task.Run(() => Recompose(dpi));
            await Task.Run(() => PrinterService.PrintLabel(printer, p, lbl, dpi, Recompose));
            printedThisFile = true;
            ShowInfo(InfoKind.Success, $"Label sent to {printer}.");
        }
        catch (Exception ex)
        {
            ShowInfo(InfoKind.Error, $"Couldn't print. Check that {printer} is on, connected and not paused. ({ex.Message})");
        }
        finally { lbl?.Dispose(); SetBusy(false); UpdateUi(); }
    }

    async Task PrintCalibrationAsync()
    {
        if (PrinterBox.SelectedItem is not string printer) { ShowInfo(InfoKind.Warning, "Choose a printer first."); return; }
        if (paper == null) { ShowInfo(InfoKind.Warning, "Choose the label stock first."); return; }
        var p = paper; int dpi = printerInfo?.Dpi ?? PrinterService.FallbackDpi;
        SetBusy(true);
        try
        {
            await Task.Run(() => PrinterService.PrintCalibration(printer, p, dpi));
            ShowInfo(InfoKind.Success, $"Calibration test sent to {printer}.");
        }
        catch (Exception ex) { ShowInfo(InfoKind.Error, $"Couldn't print the test. ({ex.Message})"); }
        finally { SetBusy(false); }
    }

    // =================================================================== dialogs

    void ShowPaperSizes()
    {
        if (printerInfo == null) { ShowInfo(InfoKind.Warning, "Choose a printer first."); return; }
        var w = new PaperSizesWindow(printerInfo, paper) { Owner = this };
        if (w.ShowDialog() == true && w.Selected != null)
        {
            PaperBox.SelectedItem = w.Selected; // raises OnPaperChanged(userChoice: true)
        }
    }

    void ShowShortcuts() => MessageBox.Show(this,
        "Ctrl+O\tOpen a PDF\n" +
        "Ctrl+P\tPrint the label\n" +
        "Ctrl+D\tFind the label automatically\n" +
        "Ctrl+L / Ctrl+R\tRotate left / right\n" +
        "Ctrl+Z / Ctrl+Y\tUndo / redo the crop\n" +
        "Tab\tSwitch between crop and preview\n" +
        "Arrow keys\tNudge the crop (Shift = 10 px)\n" +
        "+ / − / 0 / 1\tZoom in / out / fit / actual pixels\n\n" +
        "Mouse: wheel zooms at the cursor, right- or middle-drag pans.",
        "Keyboard shortcuts", MessageBoxButton.OK, MessageBoxImage.None);

    void ShowAbout(bool checkNow = false)
    {
        var w = new AboutWindow(settings, update, checkNow) { Owner = this };
        w.ShowDialog();
        if (w.Result != null) SetUpdate(w.Result);
    }

    /// <summary>Start-up check. Being offline is normal, so this never shows an error.</summary>
    async Task CheckForUpdatesQuietlyAsync()
    {
        if (!settings.CheckForUpdates) return;
        try { SetUpdate(await UpdateChecker.CheckAsync()); }
        catch { /* try again next time */ }
    }

    void SetUpdate(UpdateResult r)
    {
        update = r;
        UpdateButton.Visibility = r.IsNewer ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.ToolTip = $"Version {r.Latest} is available";
    }

    void SetTheme(string theme)
    {
        settings.Theme = theme; settings.Save();
        App.ApplyTheme(theme);
        UpdateThemeChecks();
        UpdateUi();
        CropView.InvalidateVisual();
        PreviewView.InvalidateVisual();
    }

    void UpdateThemeChecks()
    {
        MenuThemeSystem.IsChecked = settings.Theme is not ("Light" or "Dark");
        MenuThemeLight.IsChecked = settings.Theme == "Light";
        MenuThemeDark.IsChecked = settings.Theme == "Dark";
    }

    // =================================================================== keyboard & drag-drop

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        bool inInput = Keyboard.FocusedElement is ComboBox or System.Windows.Controls.Primitives.TextBoxBase or Slider || IsInsideComboBox(Keyboard.FocusedElement as DependencyObject);

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.O: _ = OpenWithDialogAsync(); e.Handled = true; return;
                case Key.P: if (PrintButton.IsEnabled) _ = PrintAsync(); e.Handled = true; return;
                case Key.D: if (page != null) _ = DetectAsync(false); e.Handled = true; return;
                case Key.L: RotatePage(false); e.Handled = true; return;
                case Key.R: RotatePage(true); e.Handled = true; return;
                case Key.Z when shift: Redo(); e.Handled = true; return;
                case Key.Z: Undo(); e.Handled = true; return;
                case Key.Y: Redo(); e.Handled = true; return;
            }
            return;
        }
        if (inInput) return;
        switch (e.Key)
        {
            case Key.Tab when label != null && Keyboard.FocusedElement is CropCanvas or Window or null:
                ShowPreview(PreviewView.Visibility != Visibility.Visible); e.Handled = true; break;
            case Key.Add or Key.OemPlus: ActiveView.ZoomBy(1.25); e.Handled = true; break;
            case Key.Subtract or Key.OemMinus: ActiveView.ZoomBy(1 / 1.25); e.Handled = true; break;
            case Key.D0 or Key.NumPad0: ActiveView.FitToWindow(); e.Handled = true; break;
            case Key.D1 or Key.NumPad1: ActiveView.ZoomToActual(); e.Handled = true; break;
            case Key.Left or Key.Right or Key.Up or Key.Down when CropView.Visibility == Visibility.Visible && CropView.Crop != null:
                double s = shift ? 10 : 1;
                CropView.Nudge(e.Key == Key.Left ? -s : e.Key == Key.Right ? s : 0, e.Key == Key.Up ? -s : e.Key == Key.Down ? s : 0);
                e.Handled = true; break;
        }
    }

    static bool IsInsideComboBox(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is ComboBox or ComboBoxItem or ListBox or ListBoxItem or MenuItem) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    static string? DroppedPdf(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            : null;

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool ok = DroppedPdf(e) != null;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    // =================================================================== UI state

    void UpdateUi()
    {
        bool hasPage = page != null;
        bool hasCrop = CropView.Crop != null;
        EmptyState.Visibility = hasPage ? Visibility.Collapsed : Visibility.Visible;
        Toolbar.Visibility = ZoomPill.Visibility = HintPill.Visibility = hasPage ? Visibility.Visible : Visibility.Collapsed;
        PagesPanel.Visibility = pdf != null && pdf.PageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        RecentPanel.Visibility = PagesPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        bool inPreview = PreviewView.Visibility == Visibility.Visible;
        RotateLeftButton.IsEnabled = RotateRightButton.IsEnabled = DetectButton.IsEnabled = LockRatioToggle.IsEnabled = !inPreview && hasPage;
        UndoButton.IsEnabled = !inPreview && undo.Count > 0;
        RedoButton.IsEnabled = !inPreview && redo.Count > 0;
        ClearButton.IsEnabled = !inPreview && hasCrop;
        PreviewToggle.IsEnabled = label != null;

        bool canPrint = label != null && paper != null && PrinterBox.SelectedItem is string && Busy.Visibility != Visibility.Visible;
        PrintButton.IsEnabled = canPrint;
        PrintHint.Text = canPrint ? "Ctrl+P"
            : !hasPage ? "Open a PDF to get started"
            : !hasCrop ? "Draw a box around the label"
            : paper == null ? "Choose the label stock above"
            : "Ctrl+P";
        // When printing is possible the hint becomes daisyUI .kbd keys instead of text.
        PrintKbd.Visibility = canPrint ? Visibility.Visible : Visibility.Collapsed;
        PrintHint.Visibility = canPrint ? Visibility.Collapsed : Visibility.Visible;

        SetStep(Step1Badge, Step1Mark, Step1Text, 1, hasPage ? StepState.Done : StepState.Current);
        SetStep(Step2Badge, Step2Mark, Step2Text, 2, !hasPage ? StepState.Todo : hasCrop ? StepState.Done : StepState.Current);
        SetStep(Step3Badge, Step3Mark, Step3Text, 3, printedThisFile ? StepState.Done : hasCrop ? StepState.Current : StepState.Todo);
        SetStepLine(Step1Line, hasPage);
        SetStepLine(Step2Line, hasCrop);
    }

    enum StepState { Todo, Current, Done }

    // daisyUI .steps: reached steps (done or current) use the primary colour, the rest base-300.
    void SetStep(Border badge, TextBlock mark, TextBlock text, int n, StepState s)
    {
        bool reached = s != StepState.Todo;
        badge.SetResourceReference(Border.BackgroundProperty, reached ? "D.Primary" : "D.Base300");
        mark.SetResourceReference(TextBlock.ForegroundProperty, reached ? "D.PrimaryContent" : "D.BaseContent");
        if (s == StepState.Done) { mark.FontFamily = (FontFamily)FindResource("IconFont"); mark.Text = "\uE73E"; }
        else { mark.FontFamily = FontFamily; mark.Text = n.ToString(); }
        text.SetResourceReference(TextBlock.ForegroundProperty, reached ? "D.BaseContent" : "D.BaseContentMuted");
        text.FontWeight = s == StepState.Current ? FontWeights.SemiBold : FontWeights.Normal;
    }

    void SetStepLine(Border line, bool reached) =>
        line.SetResourceReference(Border.BackgroundProperty, reached ? "D.Primary" : "D.Base300");


    void SetBusy(bool on)
    {
        Busy.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateUi();
    }

    void UpdateZoomText() => ZoomText.Text = ActiveView.Image == null ? "–" : $"{ActiveView.ZoomPercent:0}%";

    void UpdateDarknessText()
    {
        int v = (int)DarknessSlider.Value;
        DarknessValue.Text = v == 0 ? "Auto" : v > 0 ? $"+{v}" : v.ToString();
    }

    void RefreshRecent()
    {
        var items = settings.RecentFiles.Select(p => new RecentItem(p)).ToList();
        RecentList.ItemsSource = items;
        NoRecentText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // =================================================================== info bar

    enum InfoKind { Info, Success, Warning, Error }

    // daisyUI .alert-soft / .badge-soft colours, as resource keys so they follow theme changes.
    static (string bg, string border, string fg, string glyph) Palette(InfoKind k) => k switch
    {
        InfoKind.Success => ("D.SuccessSoft", "D.SuccessSoftBorder", "D.SuccessSoftText", "\uE930"),
        InfoKind.Warning => ("D.WarningSoft", "D.WarningSoftBorder", "D.WarningSoftText", "\uE7BA"),
        InfoKind.Error => ("D.ErrorSoft", "D.ErrorSoftBorder", "D.ErrorSoftText", "\uEA39"),
        _ => ("D.InfoSoft", "D.InfoSoftBorder", "D.InfoSoftText", "\uE946"),
    };

    static void Tint(Border b, TextBlock icon, TextBlock text, InfoKind kind)
    {
        var (bg, border, fg, glyph) = Palette(kind);
        b.SetResourceReference(Border.BackgroundProperty, bg);
        b.SetResourceReference(Border.BorderBrushProperty, border);
        icon.SetResourceReference(TextBlock.ForegroundProperty, fg);
        text.SetResourceReference(TextBlock.ForegroundProperty, fg);
        icon.Text = glyph;
    }

    void ShowInfo(InfoKind kind, string text)
    {
        Tint(InfoTint, InfoIcon, InfoText, kind);
        InfoText.Text = text;
        InfoBar.Visibility = Visibility.Visible;
        infoTimer.Stop();
        if (kind is InfoKind.Info or InfoKind.Success) infoTimer.Start();
    }

    void HideInfo() { infoTimer.Stop(); InfoBar.Visibility = Visibility.Collapsed; }

    // =================================================================== window placement

    void RestorePlacement()
    {
        if (settings.Width is double w && settings.Height is double h && settings.Left is double l && settings.Top is double t)
        {
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var wanted = new Rect(l, t, Math.Max(MinWidth, w), Math.Max(MinHeight, h));
            if (screen.IntersectsWith(new Rect(l + 40, t + 10, Math.Max(1, w - 80), 40)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = wanted.Left; Top = wanted.Top; Width = wanted.Width; Height = wanted.Height;
            }
        }
        if (settings.Maximized) WindowState = WindowState.Maximized;
    }

    void SavePlacement()
    {
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!b.IsEmpty) { settings.Left = b.Left; settings.Top = b.Top; settings.Width = b.Width; settings.Height = b.Height; }
        settings.Maximized = WindowState == WindowState.Maximized;
        settings.Darkness = (int)DarknessSlider.Value;
        settings.Save();
    }

    // =================================================================== helpers

    /// <summary>8-bit grayscale Mat to a frozen WPF bitmap (copies the pixels).</summary>
    static BitmapSource ToBitmapSource(Mat gray)
    {
        using var c = gray.IsContinuous() ? null : gray.Clone();
        var m = c ?? gray;
        int stride = (int)m.Step();
        var bs = BitmapSource.Create(m.Width, m.Height, 96, 96, PixelFormats.Gray8, null, m.Data, stride * m.Height, stride);
        bs.Freeze();
        return bs;
    }
}
