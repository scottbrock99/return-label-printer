# Return Label Printer

Crops a return-label PDF (Amazon, eBay, UPS, USPS, FedEx…) and prints it dot-for-dot on thermal label stock
such as 4 × 6 in or 100 × 150 mm. Built for the Y813BT at 203 DPI, but works with any printer whose driver lists
a label-size paper.

Version 1.1.0. Windows 10/11, .NET 10, WPF.

## Interface
- Blue app icon (label with QR code, barcode and red-orange arrow), with matching installer artwork.
- Interface restyled after [daisyUI](https://github.com/saadeghi/daisyui) 5: a custom light and dark daisyUI theme
  taken from the icon (blue primary, red-orange accent), with daisyUI's buttons, cards, steps, select boxes, toggles,
  range slider, soft alerts and badges, keyboard keys and tooltips recreated as WPF styles in `Themes/`.
- "Use Windows setting" now follows Windows switching between light and dark while the app is open.

To change the theme colours, edit the oklch values in `tools/theme/theme.py`, then run
`python tools/theme/theme.py > tools/theme/colors.json` and `python tools/theme/palette.py tools/theme/colors.json Themes`.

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

## Building
Run `build-installer.cmd`. Requires any .NET 10 SDK and Inno Setup 6.3 or newer.
The version number lives only in `ReturnLabelPrinter.csproj`; the installer picks it up automatically.
The installer installs per user (no administrator prompt) and offers to remove the old "Amazon Return Label Printer".

Update checks read the newest GitHub Release, so publish each version as a release tagged `v` + the version number
(for example `v1.1.0`) with the installer attached.

## License
The source code is under the [MIT License](LICENSE). The libraries it uses keep their own licenses: OpenCvSharp and ZXing.Net
are Apache 2.0, System.Drawing.Common is MIT.

## History
### 1.1.0
- About screen in the app's own style, with the version and a link to the project page.
- Update check at start-up (can be turned off) and on request.

### 1.0.0
- First public release.

## History before GitHub
These were private builds; 1.0.0 on GitHub corresponds to private build 1.2.1.

### 1.2.1
- daisyUI-styled interface, blue QR-sticker icon and matching theme.

### 1.1.0
- Renamed to **Return Label Printer**; new icon without third-party branding; Amazon and eBay labels both supported.
- New interface (WPF with the Windows 11 Fluent theme, light/dark following Windows): single window with
  steps, crop canvas, live label preview and printer panel. No more pop-up crop window or message boxes.
- **Fix:** printers whose 4 × 6 stock is metric (e.g. Y813BT "100mm x 150mm" = 3.94 × 5.91 in) were rejected, so Print
  stayed disabled. Any listed paper size can now be used; the closest 4 × 6 / 100 × 150 mm size is picked automatically
  and the label is sized to that stock exactly.
- Automatic label detection, including labels printed sideways (common on eBay letter-size labels).
- Crop box with resize handles, move, keyboard nudge, and a dimmed area outside the crop; rotation keeps the crop.
- Barcode sharpening (see above) and dot-for-dot printing at the driver's real resolution.
- Hard-margin offset is now applied in the right units (1.0.x only worked because thermal printers report 0).
- Darkness slider; grayscale mode also honours it.
- Drag and drop, recent files, multi-page thumbnails, Open with, single instance (a second launch hands its file to
  the open window), remembered printer, stock per printer, options and window position.
- Printer paper sizes are read in the background and cached, so the window never freezes on network printers.
- PDF rendering uses Windows' built-in engine (Windows.Data.Pdf); pdfium is no longer needed.
- Installer: per-user install without an administrator prompt, "Open with" registration, removes 1.0.x on request.

### 1.0.2
- Zoom in the crop window and label preview; crop in page-pixel coordinates; B&W toggle keeps zoom.

### 1.0.1
- Build fix for OpenCvSharp 4.10; installer reads Inno Setup version from Compil32.exe.
