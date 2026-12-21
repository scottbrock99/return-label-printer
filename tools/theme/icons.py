import sys
from PIL import Image, ImageFilter, ImageDraw, ImageFont
src, out = sys.argv[1], sys.argv[2]
im = Image.open(src).convert('RGBA')
def size(n):
    r = im.resize((n, n), Image.LANCZOS)
    if n <= 48:  # small sizes: a touch of sharpening keeps the label/arrow edges crisp
        a = r.getchannel('A'); rgb = r.convert('RGB').filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=1)); r = rgb.convert('RGBA'); r.putalpha(a)
    return r
sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
imgs = [size(n) for n in sizes]
imgs[-1].save(f'{out}/AppIcon.ico', format='ICO', sizes=[(n, n) for n in sizes], append_images=imgs[:-1])
size(64).save(f'{out}/AppIcon64.png')
im.save(f'{out}/AppIcon.png')
# Installer images, Inno "modern" style @ 400%: 656x1256 side panel and 256x256 small image.
burg_top, burg_bot = (0x2A, 0x7B, 0xE6), (0x0A, 0x35, 0x8C)
W, H = 656, 1256
bg = Image.new('RGB', (W, H))
d = ImageDraw.Draw(bg)
for y in range(H):
    t = y / (H - 1); d.line([(0, y), (W, y)], fill=tuple(round(a + (b - a) * t) for a, b in zip(burg_top, burg_bot)))
# soft light glow behind the icon
glow = Image.new('L', (W, H), 0); ImageDraw.Draw(glow).ellipse([W/2-300, 300, W/2+300, 900], fill=70)
glow = glow.filter(ImageFilter.GaussianBlur(90))
bg = Image.composite(Image.new('RGB', (W, H), (0x8F, 0xC2, 0xFF)), bg, glow)
ic = im.resize((448, 448), Image.LANCZOS)
shadow = Image.new('RGBA', (W, H), (0, 0, 0, 0)); sh = Image.new('RGBA', ic.size, (0, 0, 0, 150)); sh.putalpha(ic.getchannel('A').point(lambda v: v * 0.55))
shadow.alpha_composite(sh, ((W - 448) // 2, 380 + 22)); shadow = shadow.filter(ImageFilter.GaussianBlur(24))
bg = bg.convert('RGBA'); bg.alpha_composite(shadow); bg.alpha_composite(ic, ((W - 448) // 2, 380))
dr = ImageDraw.Draw(bg)
def font(sz, bold=True):
    for p in ['/usr/share/fonts/truetype/crosextra/Carlito-Bold.ttf']:
        try: return ImageFont.truetype(p, sz)
        except Exception: pass
    return ImageFont.load_default()
for text, y, f, col in [('Return Label', 930, font(78), (0xFF, 0xFF, 0xFF)), ('Printer', 1006, font(78), (0xFF, 0xFF, 0xFF))]:
    w = dr.textlength(text, font=f); dr.text(((W - w) / 2, y), text, font=f, fill=col)
dr.rounded_rectangle([W/2-40, 1100, W/2+40, 1106], radius=3, fill=(0xFD, 0x62, 0x4C))
bg.convert('RGB').save(f'{out}/WizardImage.png')
small = Image.new('RGBA', (256, 256), (255, 255, 255, 255)); small.alpha_composite(im.resize((232, 232), Image.LANCZOS), (12, 12))
small.convert('RGB').save(f'{out}/WizardSmall.png')
