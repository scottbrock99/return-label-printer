# Version history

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
