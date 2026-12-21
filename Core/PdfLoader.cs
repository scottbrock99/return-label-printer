using OpenCvSharp;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace ReturnLabelPrinter.Core;

/// <summary>
/// Renders PDF pages with Windows.Data.Pdf, the PDF engine built into Windows 10/11
/// (no native pdfium DLL to ship). Pages come back as 8-bit grayscale OpenCV Mats.
/// </summary>
public sealed class PdfLoader : IDisposable
{
    readonly PdfDocument doc;
    readonly IRandomAccessStream stream;
    readonly SemaphoreSlim gate = new(1, 1); // thumbnails and the main page render one at a time

    public string Path { get; }
    public int PageCount => (int)doc.PageCount;

    PdfLoader(string path, PdfDocument doc, IRandomAccessStream stream)
    {
        Path = path; this.doc = doc; this.stream = stream;
    }

    public static async Task<PdfLoader> OpenAsync(string path)
    {
        // Read the whole file into memory so the file is not kept locked (OneDrive, Downloads cleanup, etc.).
        byte[] bytes = await File.ReadAllBytesAsync(path);
        var mem = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(mem.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        mem.Seek(0);
        PdfDocument d;
        try
        {
            d = await PdfDocument.LoadFromStreamAsync(mem);
        }
        catch (Exception ex)
        {
            mem.Dispose();
            // 0x8007052B = wrong password; Windows reports protected PDFs this way.
            if ((uint)ex.HResult == 0x8007052B)
                throw new InvalidOperationException("This PDF is password-protected. Open it in a PDF viewer, print it to a new PDF without a password, and try again.", ex);
            throw new InvalidOperationException("This file couldn't be read as a PDF.", ex);
        }
        if (d.PageCount < 1) { mem.Dispose(); throw new InvalidOperationException("This PDF has no pages."); }
        return new PdfLoader(path, d, mem);
    }

    /// <summary>Renders one page (0-based) to an 8-bit grayscale Mat at the given DPI, on white.</summary>
    public async Task<Mat> RenderGrayAsync(int index, double dpi)
    {
        byte[] encoded;
        await gate.WaitAsync();
        try { encoded = await RenderEncodedAsync(index, dpi); }
        finally { gate.Release(); }
        return await Task.Run(() =>
        {
            var m = Cv2.ImDecode(encoded, ImreadModes.Grayscale);
            if (m.Empty()) { m.Dispose(); throw new InvalidOperationException("The PDF page couldn't be rendered."); }
            return m;
        });
    }

    async Task<byte[]> RenderEncodedAsync(int index, double dpi)
    {
        using var page = doc.GetPage((uint)index);
        // page.Size is in device-independent pixels (1/96 in) and already accounts for the page's rotation.
        uint w = (uint)Math.Max(1, Math.Round(page.Size.Width * dpi / 96.0));
        uint h = (uint)Math.Max(1, Math.Round(page.Size.Height * dpi / 96.0));
        var opts = new PdfPageRenderOptions
        {
            DestinationWidth = w,
            DestinationHeight = h,
            BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
            BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId, // fastest to encode/decode
        };
        using var outStream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(outStream, opts);

        byte[] encoded = new byte[outStream.Size];
        outStream.Seek(0);
        using (var reader = new DataReader(outStream.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)outStream.Size);
            reader.ReadBytes(encoded);
        }
        return encoded;
    }

    public void Dispose() => stream.Dispose();
}
