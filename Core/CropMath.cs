namespace ReturnLabelPrinter.Core;

/// <summary>A rectangle in page-pixel coordinates (double precision). UI-framework independent.</summary>
public readonly record struct RectD(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public bool IsEmpty => W <= 0 || H <= 0;

    public static RectD FromLTRB(double l, double t, double r, double b) =>
        new(Math.Min(l, r), Math.Min(t, b), Math.Abs(r - l), Math.Abs(b - t));

    public OpenCvSharp.Rect ToCv(int maxW, int maxH)
    {
        int x = Math.Clamp((int)Math.Round(X), 0, Math.Max(0, maxW - 1));
        int y = Math.Clamp((int)Math.Round(Y), 0, Math.Max(0, maxH - 1));
        int w = Math.Clamp((int)Math.Round(W), 1, maxW - x);
        int h = Math.Clamp((int)Math.Round(H), 1, maxH - y);
        return new OpenCvSharp.Rect(x, y, w, h);
    }
}

public static class CropMath
{
    /// <summary>
    /// A ratio-locked rectangle anchored at (ax, ay) growing toward (bx, by), shrunk (keeping the ratio)
    /// so it stays inside a <paramref name="boundsW"/> x <paramref name="boundsH"/> page.
    /// </summary>
    public static RectD RatioFromAnchor(double ax, double ay, double bx, double by, double ratio, double boundsW, double boundsH)
    {
        double dx = bx - ax, dy = by - ay;
        int sx = dx >= 0 ? 1 : -1, sy = dy >= 0 ? 1 : -1;
        double w = Math.Abs(dx), h = Math.Abs(dy);
        if (w == 0 && h == 0) return default;
        if (h == 0 || w / h > ratio) h = w / ratio; else w = h * ratio;

        double maxW = sx > 0 ? boundsW - ax : ax;
        double maxH = sy > 0 ? boundsH - ay : ay;
        if (w > maxW) { w = maxW; h = w / ratio; }
        if (h > maxH) { h = maxH; w = h * ratio; }
        if (w <= 0 || h <= 0) return default;
        return new RectD(sx > 0 ? ax : ax - w, sy > 0 ? ay : ay - h, w, h);
    }

    /// <summary>
    /// Grows the shorter side of <paramref name="r"/> about its centre until it has the given ratio (w/h),
    /// then shifts it inside the page; if it still doesn't fit, shrinks it about its centre.
    /// </summary>
    public static RectD FitRatio(RectD r, double ratio, double pageW, double pageH)
    {
        double w = r.W, h = r.H;
        if (w / h > ratio) h = w / ratio; else w = h * ratio;
        if (w > pageW) { w = pageW; h = w / ratio; }
        if (h > pageH) { h = pageH; w = h * ratio; }
        double x = Math.Clamp(r.CenterX - w / 2, 0, pageW - w);
        double y = Math.Clamp(r.CenterY - h / 2, 0, pageH - h);
        return new RectD(x, y, w, h);
    }

    /// <summary>Clamps a rectangle into the page without changing its size (unless it is bigger than the page).</summary>
    public static RectD ClampInto(RectD r, double pageW, double pageH)
    {
        double w = Math.Min(r.W, pageW), h = Math.Min(r.H, pageH);
        return new RectD(Math.Clamp(r.X, 0, pageW - w), Math.Clamp(r.Y, 0, pageH - h), w, h);
    }

    /// <summary>Where a rectangle ends up after the page (oldW x oldH) is rotated 90° clockwise.</summary>
    public static RectD RotateCW(RectD r, double oldW, double oldH) => new(oldH - r.Bottom, r.X, r.H, r.W);

    /// <summary>Where a rectangle ends up after the page (oldW x oldH) is rotated 90° counter-clockwise.</summary>
    public static RectD RotateCCW(RectD r, double oldW, double oldH) => new(r.Y, oldW - r.Right, r.H, r.W);
}
