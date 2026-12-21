using OpenCvSharp;

namespace ReturnLabelPrinter.Core;

/// <summary>Turns a crop of a rendered page into the exact pixel grid of the label stock.</summary>
public static class LabelProcessor
{
    /// <summary>
    /// Crops <paramref name="pageGray"/>, scales it to fit <paramref name="outW"/> x <paramref name="outH"/>
    /// (Area when shrinking, Cubic when enlarging) and centres it on white. Returns 8-bit grayscale.
    /// </summary>
    public static Mat Compose(Mat pageGray, Rect crop, int outW, int outH)
    {
        crop = crop.Intersect(new Rect(0, 0, pageGray.Width, pageGray.Height));
        if (crop.Width < 1 || crop.Height < 1) throw new ArgumentException("The crop is outside the page.");
        using var src = new Mat(pageGray, crop);
        var o = new Mat(outH, outW, MatType.CV_8UC1, Scalar.White);
        double z = Math.Min((double)outW / src.Width, (double)outH / src.Height);
        int w = Math.Clamp((int)Math.Round(src.Width * z), 1, outW);
        int h = Math.Clamp((int)Math.Round(src.Height * z), 1, outH);
        using var rez = new Mat();
        Cv2.Resize(src, rez, new Size(w, h), 0, 0, z < 1.0 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        using (var dst = new Mat(o, new Rect((outW - w) / 2, (outH - h) / 2, w, h))) rez.CopyTo(dst);
        return o;
    }

    /// <summary>
    /// Pure black/white. The cut-off starts at Otsu's automatic value and is moved by <paramref name="darkness"/>
    /// (-50..50): positive makes more pixels black (darker, thicker), negative makes the label lighter.
    /// </summary>
    public static Mat ToBlackAndWhite(Mat gray, int darkness)
    {
        using var scratch = new Mat();
        double otsu = Cv2.Threshold(gray, scratch, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
        double t = Math.Clamp(otsu + darkness, 1, 254);
        var bw = new Mat();
        Cv2.Threshold(gray, bw, t, 255, ThresholdTypes.Binary);
        return bw;
    }

    /// <summary>Grayscale with a darkness adjustment (gamma), used when black and white is off.</summary>
    public static Mat AdjustGray(Mat gray, int darkness)
    {
        if (darkness == 0) return gray.Clone();
        double gamma = Math.Pow(2, darkness / 50.0); // +50 => gamma 2 (darker midtones)
        var lut = new byte[256];
        for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Clamp(Math.Round(255 * Math.Pow(i / 255.0, gamma)), 0, 255);
        var o = new Mat();
        using var lutMat = Mat.FromArray(lut);
        Cv2.LUT(gray, lutMat, o);
        return o;
    }

    /// <summary>
    /// The full label pipeline: crop + scale to the dot grid, black/white or grey, then (optionally) redraw
    /// Code 128 barcodes with whole-dot bars.
    /// </summary>
    public static (Mat Label, SharpenReport? Report) Build(Mat pageGray, Rect crop, int outW, int outH, bool blackAndWhite, int darkness, bool sharpenBarcodes)
    {
        using var gray = Compose(pageGray, crop, outW, outH);
        var label = blackAndWhite ? ToBlackAndWhite(gray, darkness) : AdjustGray(gray, darkness);
        if (!sharpenBarcodes) return (label, null);
        try
        {
            byte[] g = ToBytes(gray), t = ToBytes(label);
            var report = BarcodeSharpener.Sharpen(g, t, outW, outH);
            if (report.Sharpened > 0)
            {
                label.Dispose();
                label = FromBytes(t, outW, outH);
            }
            return (label, report);
        }
        catch { return (label, null); } // sharpening is a bonus; never block printing
    }

    public static byte[] ToBytes(Mat m)
    {
        if (m.Type() != MatType.CV_8UC1) throw new ArgumentException("8-bit grayscale expected.");
        var b = new byte[m.Width * m.Height];
        for (int y = 0; y < m.Height; y++) System.Runtime.InteropServices.Marshal.Copy(m.Ptr(y), b, y * m.Width, m.Width);
        return b;
    }

    public static Mat FromBytes(byte[] b, int w, int h)
    {
        var m = new Mat(h, w, MatType.CV_8UC1);
        for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(b, y * w, m.Ptr(y), w);
        return m;
    }

    public static Mat Rotate(Mat m, bool clockwise)
    {
        var o = new Mat();
        Cv2.Rotate(m, o, clockwise ? RotateFlags.Rotate90Clockwise : RotateFlags.Rotate90Counterclockwise);
        return o;
    }
}
