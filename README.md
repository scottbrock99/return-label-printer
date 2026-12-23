# Return Label Printer

A free Windows app that prints Amazon, eBay, UPS, USPS and FedEx return labels on a 4x6 thermal label printer. Open the
return-label PDF, and it finds the label, crops it and prints it at the right size, with barcodes kept sharp for scanning.

Built for the Y813BT at 203 DPI, but works with any printer whose driver lists a label-size paper, such as 4 × 6 in or
100 × 150 mm.

![Return Label Printer with a return label PDF open: the label is found, cropped and ready to print](screenshots/return-label-printer.png)

## Download

Get the installer from the [latest release](https://github.com/scottbrock99/return-label-printer/releases/latest).
It needs Windows 10 or 11 and installs without an administrator password.

## Using it
1. **Open the PDF**: Open PDF, Ctrl+O, drag the file onto the window, or right-click a PDF → Open with → Return Label Printer.
   Multi-page PDFs show page thumbnails on the left.
2. **Check the crop**: the label is found automatically (the page is turned upright if the label is printed sideways).
   Drag the corners to resize, drag inside the box to move it, arrow keys nudge it. *Find label* re-runs detection;
   the lock keeps the box the shape of your label stock. Rotate, Undo, Redo and Clear are on the toolbar.
3. **Print**: pick the printer and label stock on the right. *Preview* (or Tab, or clicking the thumbnail) shows exactly
   what will print. Print label (Ctrl+P).

The ⋯ menu has the paper-size list, a calibration test print, the light/dark theme setting and keyboard shortcuts.
*About* shows the version you have and checks for a newer one.

**Updates:** each time it starts, the app asks GitHub for the newest release number. If yours is older, an *Update available*
button appears at the top; it leads to the download page in your browser. Nothing is downloaded or installed by itself.
Turn the start-up check off in *About*.

Settings are remembered in `%LocalAppData%\ReturnLabelPrinter\settings.json`.

## How the label is made (barcode legibility)
1. The page is rendered at 300 DPI (Windows' built-in PDF engine) in grayscale.
2. The crop is scaled to the exact dot grid of the selected stock at the printer's resolution (e.g. 100 × 150 mm at
   203 DPI = 800 × 1200 dots); OpenCV Area when shrinking, Cubic when enlarging; centred on white.
3. **Black and white** (default) thresholds with Otsu's automatic cut-off, so the driver never dithers grey. The
   *Darkness* slider moves that cut-off.
4. **Sharpen barcodes** (default) finds Code 128 barcodes (USPS, UPS, FedEx and Amazon tracking numbers), and redraws
   them from the same codewords so every bar and space is a whole number of printer dots, centred where the original
   was. The redraw is decoded again and kept only if it reads back identically; otherwise the original pixels stay.
   2-D codes (MaxiCode, Data Matrix, QR, PDF417) are left as they are.
5. Printing uses the driver's real resolution and sends the bitmap **dot-for-dot** (no scaling by GDI or the driver),
   with zero margins and the hard-margin offset corrected.

Steps 1–3 are the 1.0.2 pipeline that fixed scanning, unchanged.

## Interface and themes
- Blue app icon (label with QR code, barcode and red-orange arrow), with matching installer artwork.
- Interface restyled after [daisyUI](https://github.com/saadeghi/daisyui) 5: a custom light and dark daisyUI theme
  taken from the icon (blue primary, red-orange accent), with daisyUI's buttons, cards, steps, select boxes, toggles,
  range slider, soft alerts and badges, keyboard keys and tooltips recreated as WPF styles in `Themes/`.
- "Use Windows setting" now follows Windows switching between light and dark while the app is open.

To change the theme colours, edit the oklch values in `tools/theme/theme.py`, then run
`python tools/theme/theme.py > tools/theme/colors.json` and `python tools/theme/palette.py tools/theme/colors.json Themes`.

## Building
Run `build-installer.cmd`. Requires any .NET 10 SDK and Inno Setup 6.3 or newer.
The version number lives only in `ReturnLabelPrinter.csproj`; the installer picks it up automatically.
The installer installs per user (no administrator prompt) and offers to remove the old "Amazon Return Label Printer".

Update checks read the newest GitHub Release, so publish each version as a release tagged `v` + the version number
(for example `v1.1.0`) with the installer attached.

## License
The source code is under the [MIT License](LICENSE). The libraries it uses keep their own licenses: OpenCvSharp and ZXing.Net
are Apache 2.0, System.Drawing.Common is MIT.

## Version history
See [CHANGELOG.md](CHANGELOG.md).
