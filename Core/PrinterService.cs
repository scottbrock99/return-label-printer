using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using OpenCvSharp;

namespace ReturnLabelPrinter.Core;

/// <summary>A paper size reported by a printer driver, normalised to portrait.</summary>
public sealed record PaperInfo(string Name, int WidthHundredths, int HeightHundredths, PaperSize Raw)
{
    /// <summary>Short side in inches.</summary>
    public double WidthIn => Math.Min(WidthHundredths, HeightHundredths) / 100.0;
    /// <summary>Long side in inches.</summary>
    public double HeightIn => Math.Max(WidthHundredths, HeightHundredths) / 100.0;
    public double WidthMm => WidthIn * 25.4;
    public double HeightMm => HeightIn * 25.4;
    /// <summary>The driver lists it with the long side across, so the job must be landscape to come out portrait.</summary>
    public bool ListedSideways => WidthHundredths > HeightHundredths;
    public double Ratio => WidthIn / HeightIn;
    public string SizeText => $"{WidthIn:0.00} × {HeightIn:0.00} in  ·  {WidthMm:0} × {HeightMm:0} mm";
    public override string ToString() => Name;
}

public sealed record PrinterInfo(string Name, IReadOnlyList<PaperInfo> Papers, int Dpi, PaperInfo? BestMatch);

public static class PrinterService
{
    public const int FallbackDpi = 203;
    static readonly ConcurrentDictionary<string, PrinterInfo> cache = new();

    public static IReadOnlyList<string> InstalledPrinters() =>
        PrinterSettings.InstalledPrinters.Cast<string>().ToList();

    public static string? DefaultPrinter()
    {
        try { var p = new PrinterSettings(); return p.IsValid ? p.PrinterName : null; }
        catch { return null; }
    }

    /// <summary>Reads the driver's paper sizes and resolution. Slow on network printers, so call off the UI thread; results are cached.</summary>
    public static PrinterInfo GetInfo(string printer, bool refresh = false)
    {
        if (!refresh && cache.TryGetValue(printer, out var hit)) return hit;
        var ps = new PrinterSettings { PrinterName = printer };
        if (!ps.IsValid) throw new InvalidOperationException($"\"{printer}\" isn't available. Check that it's on and connected.");

        var papers = ps.PaperSizes.Cast<PaperSize>()
            .Where(p => p.Width > 0 && p.Height > 0)
            .Select(p => new PaperInfo(p.PaperName.Trim(), p.Width, p.Height, p))
            .ToList();

        int dpi = 0;
        try
        {
            // The device context's resolution is what GDI will actually print at.
            ps.DefaultPageSettings.PaperSize = (BestLabelStock(papers) ?? papers.FirstOrDefault())?.Raw ?? ps.DefaultPageSettings.PaperSize;
            using var mg = ps.CreateMeasurementGraphics(ps.DefaultPageSettings);
            dpi = (int)Math.Round(mg.DpiX);
        }
        catch { /* fall back to the advertised resolutions */ }
        if (dpi < 150 || dpi > 600)
        {
            try
            {
                var r = ps.DefaultPageSettings.PrinterResolution;
                dpi = r.Kind == PrinterResolutionKind.Custom && r.X > 0 ? r.X : 0;
            }
            catch { dpi = 0; }
        }
        if (dpi < 150 || dpi > 600) dpi = FallbackDpi;

        var info = new PrinterInfo(printer, papers, dpi, BestLabelStock(papers));
        cache[printer] = info;
        return info;
    }

    /// <summary>
    /// The stock closest to a 4 x 6 in shipping label (101.6 x 152.4 mm), allowing metric
    /// 100 x 150 mm stock and driver rounding. Null when nothing is within about 8 mm.
    /// </summary>
    public static PaperInfo? BestLabelStock(IEnumerable<PaperInfo> papers)
    {
        PaperInfo? best = null; double bestScore = double.MaxValue;
        foreach (var p in papers)
        {
            double score = Math.Abs(p.WidthMm - 101.6) + Math.Abs(p.HeightMm - 152.4);
            // Slight preference for a plainly named size over a carrier-branded one at the same distance.
            if (!char.IsDigit(p.Name.FirstOrDefault())) score += 0.6;
            if (score < bestScore) { bestScore = score; best = p; }
        }
        return bestScore <= 8.5 ? best : null;
    }

    /// <summary>Label pixel size for the stock at the printer's resolution.</summary>
    public static (int W, int H) LabelPixels(PaperInfo paper, int dpi) =>
        ((int)Math.Round(paper.WidthIn * dpi), (int)Math.Round(paper.HeightIn * dpi));

    /// <summary>What the print callback knows about the page.</summary>
    public sealed record PageGeometry(double WidthIn, double HeightIn, float HardMarginX, float HardMarginY, float DpiX, float DpiY);

    /// <summary>World units = inches from the paper's top-left corner (not the printable-area corner).</summary>
    public static void UseInches(Graphics g, PageGeometry p)
    {
        g.ResetTransform();
        g.PageUnit = GraphicsUnit.Inch;
        // The Graphics origin sits at the printer's hard margin (reported in 1/100 in); shift back to the paper corner.
        g.TranslateTransform(-p.HardMarginX / 100f, -p.HardMarginY / 100f);
    }

    /// <summary>World units = printer dots from the paper's top-left corner.</summary>
    public static void UseDots(Graphics g, PageGeometry p)
    {
        g.ResetTransform();
        g.PageUnit = GraphicsUnit.Pixel;
        g.TranslateTransform(-p.HardMarginX * p.DpiX / 100f, -p.HardMarginY * p.DpiY / 100f);
    }

    /// <summary>Prints one portrait page on <paramref name="paper"/> with zero margins.</summary>
    public static void Print(string printer, PaperInfo paper, string title, Action<Graphics, PageGeometry> draw)
    {
        using var d = new PrintDocument { DocumentName = title };
        d.PrintController = new StandardPrintController(); // no "Printing page 1" pop-up
        d.PrinterSettings.PrinterName = printer;
        if (!d.PrinterSettings.IsValid) throw new InvalidOperationException($"\"{printer}\" isn't available.");
        d.DefaultPageSettings.PaperSize = paper.Raw;
        // If the driver lists the stock sideways, landscape turns it back into a portrait page.
        d.DefaultPageSettings.Landscape = paper.ListedSideways;
        d.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        d.OriginAtMargins = false;
        Exception? inner = null;
        d.PrintPage += (_, e) =>
        {
            try
            {
                var g = e.Graphics!;
                var geo = new PageGeometry(paper.WidthIn, paper.HeightIn, e.PageSettings.HardMarginX, e.PageSettings.HardMarginY, g.DpiX, g.DpiY);
                UseInches(g, geo);
                draw(g, geo);
            }
            catch (Exception ex) { inner = ex; }
            e.HasMorePages = false;
        };
        d.Print();
        if (inner != null) throw inner;
    }

    /// <summary>
    /// Sends the label dot-for-dot when its pixel grid matches the printer's resolution, so barcode bars
    /// are never resampled by GDI or the driver. Otherwise it is scaled with nearest-neighbour (no grey edges).
    /// </summary>
    public static void PrintLabel(string printer, PaperInfo paper, Mat label, int dpi, Func<int, Mat>? recompose = null)
    {
        Print(printer, paper, "Return label", (g, p) =>
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.None;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.CompositingMode = CompositingMode.SourceCopy;
            int devDpi = (int)Math.Round(p.DpiX);
            bool square = Math.Abs(p.DpiX - p.DpiY) < 0.5f;
            Mat? rebuilt = null;
            try
            {
                // If the driver turned out to print at a different resolution, rebuild the label on its dot grid.
                if (square && devDpi != dpi && recompose != null && devDpi >= 150 && devDpi <= 600) { rebuilt = recompose(devDpi); dpi = devDpi; }
                using var bmp = ToBitmap(rebuilt ?? label, dpi);
                if (square && devDpi == dpi)
                {
                    UseDots(g, p); // dot-for-dot: barcode bars are never resampled
                    g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height), new Rectangle(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
                }
                else
                {
                    g.DrawImage(bmp, new RectangleF(0, 0, (float)p.WidthIn, (float)p.HeightIn), new RectangleF(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
                }
            }
            finally { rebuilt?.Dispose(); }
        });
    }

    public static void PrintCalibration(string printer, PaperInfo paper, int dpi) =>
        Print(printer, paper, "Calibration test", (g, p) =>
        {
            float w = (float)p.WidthIn, h = (float)p.HeightIn, px = 1f / p.DpiX;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.Clear(Color.White);
            using var thin = new Pen(Color.Black, px);
            using var med = new Pen(Color.Black, 2 * px);
            using var thick = new Pen(Color.Black, 4 * px);
            using var font = new Font("Segoe UI", 9, FontStyle.Regular, GraphicsUnit.Point);
            using var bold = new Font("Segoe UI", 11, FontStyle.Bold, GraphicsUnit.Point);
            float sy = h / 6f; // spread the blocks over the page height
            g.DrawString($"{paper.Name} · {dpi} DPI test", bold, Brushes.Black, 0.25f, 0.2f * sy);
            g.DrawRectangle(med, 0.1f, 0.1f, w - 0.2f, h - 0.2f);
            for (int i = 0; i < 20; i++) { float x = 0.3f + i * 0.04f; g.DrawLine(i % 3 == 0 ? thick : i % 3 == 1 ? med : thin, x, 0.8f * sy, x, 2.0f * sy); }
            g.DrawString("Fine / medium / thick lines", font, Brushes.Black, 0.25f, 2.08f * sy);
            for (int i = 0; i < 16; i++) { float bw = (i % 4 + 1f) * px; g.FillRectangle(Brushes.Black, 0.35f + i * 0.12f, 2.55f * sy, bw, 1.05f * sy); }
            g.DrawString("Barcode-width bars", font, Brushes.Black, 0.25f, 3.68f * sy);
            for (int y = 0; y < 6; y++) for (int x = 0; x < 20; x++) if ((x + y) % 2 == 0) g.FillRectangle(Brushes.Black, 0.3f + x * 0.08f, 4.12f * sy + y * 0.08f, 0.08f, 0.08f);
            g.DrawString("Checker", font, Brushes.Black, 2.05f, 4.2f * sy);
            g.DrawString("Lines should be solid, separate and sharp. If faint, raise the printer's darkness or lower its speed. If bars merge, lower the darkness. The outer box should sit evenly inside the label edges.",
                font, Brushes.Black, new RectangleF(0.25f, 4.85f * sy, w - 0.5f, h - 4.85f * sy - 0.15f));
        });

    /// <summary>8-bit grayscale Mat to a 24bpp GDI+ bitmap tagged with the printer DPI.</summary>
    public static Bitmap ToBitmap(Mat gray, int dpi)
    {
        using var bgr = new Mat();
        Cv2.CvtColor(gray, bgr, ColorConversionCodes.GRAY2BGR);
        var bmp = new Bitmap(bgr.Width, bgr.Height, PixelFormat.Format24bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int rowBytes = bgr.Width * 3;
            var row = new byte[rowBytes];
            for (int y = 0; y < bgr.Height; y++)
            {
                Marshal.Copy(bgr.Ptr(y), row, 0, rowBytes);
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, rowBytes);
            }
        }
        finally { bmp.UnlockBits(data); }
        bmp.SetResolution(dpi, dpi);
        return bmp;
    }
}
