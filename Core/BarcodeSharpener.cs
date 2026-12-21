using ZXing;
using ZXing.Common;

namespace ReturnLabelPrinter.Core;

public sealed record SharpenReport(int Found, int Sharpened, IReadOnlyList<string> Notes);

/// <summary>
/// Makes Code 128 barcodes (USPS, UPS, FedEx, Amazon tracking numbers) print with perfectly even bars.
///
/// Scaling a PDF page to the printer's 203 DPI dot grid leaves bar edges wherever they fall, so a 2-dot
/// bar can come out 1, 2 or 3 dots wide. Each barcode is decoded, then redrawn from the same codewords
/// (same start code, code sets and FNC1/GS1 markers) with every module a whole number of dots, centred
/// where the original was. The redraw is decoded again and kept only if it reads back identically;
/// otherwise the original pixels stay. 2-D codes (MaxiCode, Data Matrix, PDF417, QR) are left untouched.
/// </summary>
public static class BarcodeSharpener
{
    // Bar/space widths (in modules) for Code 128 symbols 0..105, then the stop pattern (106).
    static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];
    const int Stop = 106;

    /// <summary>
    /// Sharpens barcodes found in <paramref name="gray"/> (the scaled, not-yet-thresholded label) by drawing them into
    /// <paramref name="target"/> (same size, 8-bit, row-major, stride = width). Both buffers are <paramref name="w"/> x <paramref name="h"/>.
    /// </summary>
    public static SharpenReport Sharpen(byte[] gray, byte[] target, int w, int h)
    {
        var notes = new List<string>();
        Result[]? results;
        try
        {
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = false,
                Options = new DecodingOptions { TryHarder = true, PossibleFormats = [BarcodeFormat.CODE_128], ReturnCodabarStartEnd = false },
            };
            results = reader.DecodeMultiple(new RGBLuminanceSource(gray, w, h, RGBLuminanceSource.BitmapFormat.Gray8));
        }
        catch (Exception ex) { notes.Add("decode failed: " + ex.Message); results = null; }
        if (results == null || results.Length == 0) return new SharpenReport(0, 0, notes);

        int done = 0;
        var seen = new List<(string text, float x, float y)>();
        foreach (var r in results)
        {
            if (r.ResultPoints is not { Length: >= 2 } || r.RawBytes is not { Length: >= 3 }) continue;
            float cx = (r.ResultPoints[0].X + r.ResultPoints[1].X) / 2, cy = (r.ResultPoints[0].Y + r.ResultPoints[1].Y) / 2;
            if (seen.Any(s => s.text == r.Text && Math.Abs(s.x - cx) < 20 && Math.Abs(s.y - cy) < 20)) continue;
            seen.Add((r.Text, cx, cy));
            try
            {
                if (SharpenOne(gray, target, w, h, r, out string note)) done++;
                notes.Add(note);
            }
            catch (Exception ex) { notes.Add($"{r.Text}: skipped ({ex.Message})"); }
        }
        return new SharpenReport(seen.Count, done, notes);
    }

    /// <summary>View of an image, optionally transposed so a vertical barcode can be handled as a horizontal one.</summary>
    readonly struct View(byte[] d, int w, int h, bool t)
    {
        public int W => t ? h : w;
        public int H => t ? w : h;
        public byte this[int x, int y]
        {
            get => d[t ? x * w + y : y * w + x];
            set => d[t ? x * w + y : y * w + x] = value;
        }
    }

    static bool SharpenOne(byte[] grayBuf, byte[] targetBuf, int w, int h, Result r, out string note)
    {
        var p0 = r.ResultPoints[0]; var p1 = r.ResultPoints[1];
        bool vertical = Math.Abs(p1.Y - p0.Y) > Math.Abs(p1.X - p0.X);
        var g = new View(grayBuf, w, h, vertical);
        var t = new View(targetBuf, w, h, vertical);
        // Along-the-bars coordinates (u) and the scan row (v).
        double u0 = vertical ? p0.Y : p0.X, u1 = vertical ? p1.Y : p1.X;
        int row = (int)Math.Round(vertical ? (p0.X + p1.X) / 2 : (p0.Y + p1.Y) / 2);
        bool reversed = u1 < u0;               // read right-to-left (upside-down barcode)
        double left = Math.Min(u0, u1), right = Math.Max(u0, u1);

        // Codewords: start, data, checksum (+ stop).
        var codes = r.RawBytes.Select(b => (int)b).ToList();
        if (codes[^1] != Stop) codes.Add(Stop);
        if (codes[0] is < 103 or > 105 || codes.Take(codes.Count - 1).Any(c => c < 0 || c > 105))
        { note = $"{r.Text}: unexpected codewords"; return false; }
        int symbols = codes.Count - 1;                      // without stop
        int modules = symbols * 11 + 13;

        // ZXing reports the centres of the start and stop patterns.
        double m = (right - left) / (modules - 5.5 - 6.5);
        if (m < 0.8) { note = $"{r.Text}: bars too fine to redraw"; return false; }
        double estL = left - 5.5 * m, estR = right + 6.5 * m;
        if (reversed) { estL = left - 6.5 * m; estR = right + 5.5 * m; m = (right - left) / (modules - 12); }

        // Height of the bars: rows whose pattern matches the scan row.
        int a = Math.Max(0, (int)Math.Floor(estL)), b = Math.Min(g.W - 1, (int)Math.Ceiling(estR));
        if (row < 0 || row >= g.H || b - a < 20) { note = $"{r.Text}: outside the label"; return false; }
        bool Same(int y)
        {
            int agree = 0, n = 0;
            for (int x = a; x <= b; x++) { n++; if ((g[x, y] < 128) == (g[x, row] < 128)) agree++; }
            return agree >= n * 0.88;
        }
        int top = row, bottom = row;
        while (top > 0 && Same(top - 1)) top--;
        while (bottom < g.H - 1 && Same(bottom + 1)) bottom++;
        if (bottom - top < 8) { note = $"{r.Text}: bars too short"; return false; }

        // Averaged profile across the middle of the bars, for sub-pixel outer edges.
        int y0 = top + (bottom - top) / 6, y1 = bottom - (bottom - top) / 6;
        int pa = Math.Max(0, a - (int)(3 * m) - 2), pb = Math.Min(g.W - 1, b + (int)(3 * m) + 2);
        var prof = new double[pb - pa + 1];
        for (int x = pa; x <= pb; x++) { double s = 0; for (int y = y0; y <= y1; y++) s += g[x, y]; prof[x - pa] = s / (y1 - y0 + 1); }
        double lo = prof.Min(), hi = prof.Max(), thr = (lo + hi) / 2;
        double firstEdge = double.NaN, lastEdge = double.NaN;
        for (int i = 0; i + 1 < prof.Length; i++)
        {
            double v0 = prof[i] - thr, v1 = prof[i + 1] - thr;
            bool falling = v0 > 0 && v1 <= 0, rising = v0 < 0 && v1 >= 0; // white→bar, bar→white
            if (!falling && !rising) continue;
            double pos = pa + i + 0.5 + (prof[i] - thr) / (prof[i] - prof[i + 1]);
            if (falling && double.IsNaN(firstEdge) && Math.Abs(pos - estL) < 2.5 * m + 2) firstEdge = pos;
            if (rising && Math.Abs(pos - estR) < 2.5 * m + 2) lastEdge = pos;
        }
        double origL = double.IsNaN(firstEdge) ? estL : firstEdge;
        double origR = double.IsNaN(lastEdge) ? estR : lastEdge;
        double mod = (origR - origL) / modules;          // measured module width in dots
        double centre = (origL + origR) / 2;

        // Whole-dot module width. Nearest first (halves round up: wider bars scan better on thermal stock),
        // growing only into space that is blank on the label. Never shrink a bar to a single dot.
        int nearest = (int)Math.Floor(mod + 0.5), lower = (int)Math.Floor(mod), upper = (int)Math.Ceiling(mod);
        var candidates = new List<int> { nearest };
        if (upper != nearest) candidates.Add(upper);
        if (lower != nearest && (lower >= 2 || mod < 1.5)) candidates.Add(lower);
        int X = 0;
        foreach (int c in candidates)
        {
            if (c < 1) continue;
            double nw = c * modules;
            bool fits = nw <= origR - origL + 1 ||
                        (Blank(g, centre - nw / 2 - 2 * c, origL - 1.5, top, bottom) && Blank(g, origR + 1.5, centre + nw / 2 + 2 * c, top, bottom));
            if (fits) { X = c; break; }
        }
        if (X == 0) { note = $"{r.Text}: no room to redraw"; return false; }
        int newW = X * modules;
        int start = (int)Math.Round(centre - newW / 2.0);
        if (start < 0 || start + newW > g.W) { note = $"{r.Text}: would run off the label"; return false; }

        // Build the module sequence in reading order, then draw (mirrored if the code reads right-to-left).
        var bars = new List<bool>(modules);
        foreach (int c in codes)
        {
            bool bar = true;
            foreach (char ch in Patterns[c]) { for (int k = 0; k < ch - '0'; k++) bars.Add(bar); bar = !bar; }
        }
        if (bars.Count != modules) { note = $"{r.Text}: pattern length mismatch"; return false; }
        if (reversed) bars.Reverse();

        // Keep a copy so the change can be undone if the redraw doesn't read back.
        int clearL = Math.Max(0, Math.Min(start, (int)Math.Floor(origL)) - 1);
        int clearR = Math.Min(g.W - 1, Math.Max(start + newW - 1, (int)Math.Ceiling(origR)) + 1);
        var backup = new byte[(clearR - clearL + 1) * (bottom - top + 1)];
        for (int y = top, i = 0; y <= bottom; y++) for (int x = clearL; x <= clearR; x++) backup[i++] = t[x, y];

        for (int y = top; y <= bottom; y++)
        {
            for (int x = clearL; x <= clearR; x++) t[x, y] = 255;
            for (int k = 0; k < modules; k++)
                if (bars[k]) for (int d = 0; d < X; d++) t[start + k * X + d, y] = 0;
        }

        if (!ReadsBack(targetBuf, w, h, r))
        {
            for (int y = top, i = 0; y <= bottom; y++) for (int x = clearL; x <= clearR; x++) t[x, y] = backup[i++];
            note = $"{r.Text}: redraw didn't verify, kept original";
            return false;
        }
        note = $"{r.Text}: {mod:0.00} → {X} dots per module";
        return true;
    }

    static bool Blank(View g, double from, double to, int top, int bottom)
    {
        if (to <= from) return true;                 // nothing outside the original bars
        if (from < 0 || to > g.W - 1) return false;
        int a = (int)Math.Floor(from), b = (int)Math.Floor(to);
        int dark = 0, n = 0;
        for (int y = top; y <= bottom; y++) for (int x = a; x <= b; x++) { n++; if (g[x, y] < 160) dark++; }
        return n == 0 || dark <= n * 0.01;
    }

    static bool ReadsBack(byte[] buf, int w, int h, Result original)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,
            Options = new DecodingOptions { TryHarder = true, PossibleFormats = [BarcodeFormat.CODE_128] },
        };
        var all = reader.DecodeMultiple(new RGBLuminanceSource(buf, w, h, RGBLuminanceSource.BitmapFormat.Gray8));
        return all != null && all.Any(x => x.Text == original.Text && x.RawBytes != null && x.RawBytes.SequenceEqual(original.RawBytes));
    }
}
