using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ReturnLabelPrinter.Core;

namespace ReturnLabelPrinter.Controls;

/// <summary>
/// Zoomable, pannable image view with an optional crop box.
/// Wheel = zoom at cursor; right/middle drag = pan; left drag on the page = new box;
/// drag inside the box = move; drag a handle = resize; arrow keys nudge (Shift = 10 px).
/// All crop coordinates are page pixels.
/// </summary>
public sealed class CropCanvas : FrameworkElement
{
    const double MinZoom = 0.02, MaxZoom = 16, HandleSize = 10, HandleHit = 9, MinCrop = 40;

    enum Mode { None, Draw, Move, Resize, Pan }
    enum Handle { None, TL, T, TR, R, BR, B, BL, L }

    BitmapSource? image;
    double zoom = 1, offX, offY;
    bool fitMode = true;

    RectD? crop;
    Mode mode;
    Handle activeHandle;
    Point downScreen, lastScreen;
    RectD? cropAtDown;
    Point downImage;

    public event Action? ZoomChanged;
    /// <summary>Live updates while dragging.</summary>
    public event Action<RectD?>? CropChanging;
    /// <summary>A finished change: (before, after). Use for undo.</summary>
    public event Action<RectD?, RectD?>? CropCommitted;

    public bool CropEnabled { get; set; }
    public bool LockRatio { get; set; } = true;
    /// <summary>Width / height of the label stock.</summary>
    public double Ratio { get; set; } = 2.0 / 3.0;

    public CropCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    // ------------------------------------------------------------------ image & zoom

    public BitmapSource? Image
    {
        get => image;
        set { image = value; FitToWindow(); }
    }

    /// <summary>Replaces the image keeping the current zoom and position (same-size images only).</summary>
    public void SwapImage(BitmapSource img)
    {
        bool same = image != null && image.PixelWidth == img.PixelWidth && image.PixelHeight == img.PixelHeight;
        image = img;
        if (same) InvalidateVisual(); else FitToWindow();
    }

    double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;
    /// <summary>Zoom as a percentage of the page's real pixels (100% = one page pixel per screen pixel).</summary>
    public double ZoomPercent => zoom * DpiScale * 100;

    public void FitToWindow()
    {
        fitMode = true;
        if (image != null && ActualWidth > 0 && ActualHeight > 0)
        {
            const double margin = 24;
            double aw = Math.Max(1, ActualWidth - 2 * margin), ah = Math.Max(1, ActualHeight - 2 * margin);
            zoom = Math.Clamp(Math.Min(aw / image.PixelWidth, ah / image.PixelHeight), MinZoom, MaxZoom);
            offX = (ActualWidth - image.PixelWidth * zoom) / 2;
            offY = (ActualHeight - image.PixelHeight * zoom) / 2;
        }
        UpdateScalingMode();
        InvalidateVisual();
        ZoomChanged?.Invoke();
    }

    public void SetZoom(double z, Point anchor)
    {
        if (image == null) return;
        z = Math.Clamp(z, MinZoom, MaxZoom);
        double ix = (anchor.X - offX) / zoom, iy = (anchor.Y - offY) / zoom;
        zoom = z;
        offX = anchor.X - ix * zoom;
        offY = anchor.Y - iy * zoom;
        fitMode = false;
        UpdateScalingMode();
        InvalidateVisual();
        ZoomChanged?.Invoke();
    }

    Point Center => new(ActualWidth / 2, ActualHeight / 2);
    public void ZoomBy(double f) => SetZoom(zoom * f, Center);
    public void ZoomToActual() => SetZoom(1 / DpiScale, Center);

    void UpdateScalingMode() =>
        RenderOptions.SetBitmapScalingMode(this, zoom * DpiScale >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

    Point ToScreen(double x, double y) => new(offX + x * zoom, offY + y * zoom);
    Point ToImage(Point p) => new((p.X - offX) / zoom, (p.Y - offY) / zoom);

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (fitMode) FitToWindow();
    }

    // ------------------------------------------------------------------ crop

    public RectD? Crop
    {
        get => crop;
        set { crop = value; InvalidateVisual(); }
    }

    void SetLive(RectD? r) { crop = r; InvalidateVisual(); CropChanging?.Invoke(r); }

    /// <summary>Moves the crop by whole page pixels (keyboard nudge).</summary>
    public void Nudge(double dx, double dy)
    {
        if (crop is not RectD c || image == null) return;
        var n = CropMath.ClampInto(c with { X = c.X + dx, Y = c.Y + dy }, image.PixelWidth, image.PixelHeight);
        if (n == c) return;
        crop = n; InvalidateVisual();
        CropCommitted?.Invoke(c, n);
    }

    IEnumerable<(Handle h, Point p)> Handles(RectD c)
    {
        var a = ToScreen(c.X, c.Y); var b = ToScreen(c.Right, c.Bottom);
        double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
        yield return (Handle.TL, a); yield return (Handle.TR, new Point(b.X, a.Y));
        yield return (Handle.BR, b); yield return (Handle.BL, new Point(a.X, b.Y));
        if (!LockRatio)
        {
            yield return (Handle.T, new Point(mx, a.Y)); yield return (Handle.R, new Point(b.X, my));
            yield return (Handle.B, new Point(mx, b.Y)); yield return (Handle.L, new Point(a.X, my));
        }
    }

    Handle HitHandle(Point p)
    {
        if (crop is not RectD c) return Handle.None;
        foreach (var (h, hp) in Handles(c))
            if (Math.Abs(p.X - hp.X) <= HandleHit && Math.Abs(p.Y - hp.Y) <= HandleHit) return h;
        return Handle.None;
    }

    bool InsideCrop(Point imagePt) => crop is RectD c && imagePt.X >= c.X && imagePt.X <= c.Right && imagePt.Y >= c.Y && imagePt.Y <= c.Bottom;

    static Cursor CursorFor(Handle h) => h switch
    {
        Handle.TL or Handle.BR => Cursors.SizeNWSE,
        Handle.TR or Handle.BL => Cursors.SizeNESW,
        Handle.T or Handle.B => Cursors.SizeNS,
        Handle.L or Handle.R => Cursors.SizeWE,
        _ => Cursors.Arrow,
    };

    // ------------------------------------------------------------------ input

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (image == null) return;
        SetZoom(zoom * Math.Pow(1.2, e.Delta / 120.0), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (image == null) return;
        var p = e.GetPosition(this);
        downScreen = lastScreen = p;
        downImage = ToImage(p);
        cropAtDown = crop;

        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            mode = Mode.Pan; Cursor = Cursors.SizeAll;
        }
        else if (e.ChangedButton == MouseButton.Left && CropEnabled)
        {
            activeHandle = HitHandle(p);
            if (activeHandle != Handle.None) mode = Mode.Resize;
            else if (InsideCrop(downImage)) { mode = Mode.Move; Cursor = Cursors.SizeAll; }
            else if (downImage.X >= 0 && downImage.Y >= 0 && downImage.X <= image.PixelWidth && downImage.Y <= image.PixelHeight) mode = Mode.Draw;
            else mode = Mode.Pan; // dragging on the empty canvas pans
        }
        else if (e.ChangedButton == MouseButton.Left) { mode = Mode.Pan; Cursor = Cursors.SizeAll; }

        if (mode != Mode.None) { CaptureMouse(); e.Handled = true; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (mode == Mode.None)
        {
            if (!CropEnabled || image == null) { Cursor = Cursors.Arrow; return; }
            var h = HitHandle(p);
            Cursor = h != Handle.None ? CursorFor(h) : InsideCrop(ToImage(p)) ? Cursors.SizeAll : Cursors.Cross;
            return;
        }
        if (image == null) return;
        double W = image.PixelWidth, H = image.PixelHeight;
        var ip = ToImage(p);
        switch (mode)
        {
            case Mode.Pan:
                offX += p.X - lastScreen.X; offY += p.Y - lastScreen.Y;
                fitMode = false; InvalidateVisual();
                break;
            case Mode.Draw:
                if ((p - downScreen).Length < 4) break;
                SetLive(Selection(downImage.X, downImage.Y, ip.X, ip.Y, W, H));
                break;
            case Mode.Move when cropAtDown is RectD c:
                SetLive(CropMath.ClampInto(c with { X = c.X + ip.X - downImage.X, Y = c.Y + ip.Y - downImage.Y }, W, H));
                break;
            case Mode.Resize when cropAtDown is RectD c:
                SetLive(Resize(c, activeHandle, ip, W, H));
                break;
        }
        lastScreen = p;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (mode == Mode.None) return;
        var finished = mode;
        mode = Mode.None;
        ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
        if (finished is Mode.Draw or Mode.Move or Mode.Resize)
        {
            if (crop is RectD c && (c.W < MinCrop || c.H < MinCrop)) { crop = cropAtDown; InvalidateVisual(); CropChanging?.Invoke(crop); }
            if (crop != cropAtDown) CropCommitted?.Invoke(cropAtDown, crop);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (mode is Mode.Draw or Mode.Move or Mode.Resize) { crop = cropAtDown; InvalidateVisual(); CropChanging?.Invoke(crop); }
        mode = Mode.None;
    }

    RectD Selection(double ax, double ay, double bx, double by, double W, double H)
    {
        if (LockRatio) return CropMath.RatioFromAnchor(ax, ay, bx, by, Ratio, W, H);
        bx = Math.Clamp(bx, 0, W); by = Math.Clamp(by, 0, H);
        return RectD.FromLTRB(ax, ay, bx, by);
    }

    RectD Resize(RectD c, Handle h, Point p, double W, double H)
    {
        double px = Math.Clamp(p.X, 0, W), py = Math.Clamp(p.Y, 0, H);
        if (LockRatio)
        {
            // Corner handles only: grow from the opposite corner.
            var (ax, ay) = h switch
            {
                Handle.TL => (c.Right, c.Bottom),
                Handle.TR => (c.X, c.Bottom),
                Handle.BL => (c.Right, c.Y),
                _ => (c.X, c.Y),
            };
            var r = CropMath.RatioFromAnchor(ax, ay, px, py, Ratio, W, H);
            return r.IsEmpty ? c : r;
        }
        double l = c.X, t = c.Y, rr = c.Right, b = c.Bottom;
        if (h is Handle.TL or Handle.L or Handle.BL) l = px;
        if (h is Handle.TR or Handle.R or Handle.BR) rr = px;
        if (h is Handle.TL or Handle.T or Handle.TR) t = py;
        if (h is Handle.BL or Handle.B or Handle.BR) b = py;
        return RectD.FromLTRB(l, t, rr, b);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!CropEnabled || crop == null) return;
        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        switch (e.Key)
        {
            case Key.Left: Nudge(-step, 0); e.Handled = true; break;
            case Key.Right: Nudge(step, 0); e.Handled = true; break;
            case Key.Up: Nudge(0, -step); e.Handled = true; break;
            case Key.Down: Nudge(0, step); e.Handled = true; break;
        }
    }

    // ------------------------------------------------------------------ drawing

    static readonly Brush Scrim = Freeze(new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)));
    static readonly Pen PageEdge = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), 1));
    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    Brush Accent => TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.DodgerBlue;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // hit-testable
        if (image == null) return;

        var imgRect = new Rect(offX, offY, image.PixelWidth * zoom, image.PixelHeight * zoom);
        dc.DrawRectangle(Brushes.White, PageEdge, imgRect);
        dc.DrawImage(image, imgRect);

        if (!CropEnabled || crop is not RectD c) return;
        var a = ToScreen(c.X, c.Y); var b = ToScreen(c.Right, c.Bottom);
        var cr = new Rect(a, b);
        var scrim = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(imgRect), new RectangleGeometry(cr));
        dc.DrawGeometry(Scrim, null, scrim);

        var accent = Accent;
        var border = new Pen(accent, 2);
        dc.DrawRectangle(null, border, cr);
        var white = new Pen(Brushes.White, 1);
        dc.DrawRectangle(null, white, new Rect(cr.X - 1.5, cr.Y - 1.5, cr.Width + 3, cr.Height + 3));

        var hp = new Pen(accent, 2);
        foreach (var (_, p) in Handles(c))
            dc.DrawRectangle(Brushes.White, hp, new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize));
    }
}
