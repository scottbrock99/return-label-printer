using OpenCvSharp;

namespace ReturnLabelPrinter.Core;

public sealed record DetectionResult(RectD Rect, bool Landscape, string Method);

/// <summary>
/// Finds the shipping label on a rendered return-label page (Amazon, eBay / USPS, UPS, FedEx...).
/// 1. Look for the largest closed, rectangle-like frame with a label-like shape (labels are boxed).
/// 2. Otherwise take the largest cluster of printed content.
/// The result is padded slightly; the caller fits it to the stock's aspect ratio.
/// </summary>
public static class LabelDetector
{
    const double WorkSize = 1100; // long side of the analysis image, in pixels

    public static DetectionResult? Detect(Mat pageGray)
    {
        int W = pageGray.Width, H = pageGray.Height;
        double s = Math.Min(1.0, WorkSize / Math.Max(W, H));
        using var small = new Mat();
        Cv2.Resize(pageGray, small, new Size(Math.Max(1, (int)(W * s)), Math.Max(1, (int)(H * s))), 0, 0, InterpolationFlags.Area);
        double pageArea = (double)small.Width * small.Height;

        using var ink = new Mat();
        Cv2.Threshold(small, ink, 200, 255, ThresholdTypes.BinaryInv); // printed pixels = 255
        if (Cv2.CountNonZero(ink) < pageArea * 0.002) return null;     // blank page

        var frame = FindFrame(ink, pageArea);
        RectD r; string method;
        if (frame is Rect f) { r = new RectD(f.X, f.Y, f.Width, f.Height); method = "frame"; }
        else if (FindContentCluster(ink, pageArea) is Rect c) { r = new RectD(c.X, c.Y, c.Width, c.Height); method = "content"; }
        else return null;

        // Back to full resolution, with a small white margin so the border isn't clipped.
        r = new RectD(r.X / s, r.Y / s, r.W / s, r.H / s);
        double pad = Math.Max(r.W, r.H) * 0.015 + 4;
        r = RectD.FromLTRB(Math.Max(0, r.X - pad), Math.Max(0, r.Y - pad), Math.Min(W, r.Right + pad), Math.Min(H, r.Bottom + pad));
        return new DetectionResult(r, r.W > r.H * 1.05, method);
    }

    /// <summary>Largest closed rectangular outline whose shape looks like a shipping label.</summary>
    static Rect? FindFrame(Mat ink, double pageArea)
    {
        // Join small breaks in printed borders.
        using var closed = new Mat();
        using (var k = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3)))
            Cv2.MorphologyEx(ink, closed, MorphTypes.Close, k);

        Cv2.FindContours(closed, out Point[][] contours, out _, RetrievalModes.List, ContourApproximationModes.ApproxSimple);
        Rect? best = null; double bestScore = 0;
        foreach (var c in contours)
        {
            var br = Cv2.BoundingRect(c);
            double area = (double)br.Width * br.Height;
            if (area < pageArea * 0.06 || area > pageArea * 0.93) continue;
            // Rectangle-like: the outline fills its bounding box and simplifies to ~4 corners.
            double fill = Math.Abs(Cv2.ContourArea(c)) / area;
            if (fill < 0.85) continue;
            var approx = Cv2.ApproxPolyDP(c, 0.02 * Cv2.ArcLength(c, true), true);
            if (approx.Length < 4 || approx.Length > 8) continue;

            double aspect = (double)Math.Min(br.Width, br.Height) / Math.Max(br.Width, br.Height); // 4x6 = 0.667
            if (aspect < 0.45 || aspect > 0.92) continue;
            // Prefer big boxes shaped like 4 x 6.
            double shape = 1 - Math.Min(0.5, Math.Abs(aspect - 2.0 / 3.0));
            double score = area * shape;
            if (score > bestScore) { bestScore = score; best = br; }
        }
        return best;
    }

    /// <summary>Largest blob of printed content after merging nearby marks.</summary>
    static Rect? FindContentCluster(Mat ink, double pageArea)
    {
        using var merged = new Mat();
        using (var k = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(25, 25)))
            Cv2.MorphologyEx(ink, merged, MorphTypes.Close, k);
        Cv2.FindContours(merged, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? best = null; double bestArea = 0;
        foreach (var c in contours)
        {
            var br = Cv2.BoundingRect(c);
            double area = (double)br.Width * br.Height;
            if (area < pageArea * 0.02) continue;
            if (area > bestArea) { bestArea = area; best = br; }
        }
        return best;
    }
}
