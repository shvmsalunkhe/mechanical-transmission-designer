"""Generates the Transmopal app icon (black T on an orange rounded square, the short form of the K wordmark).

Writes assets/logo.svg (badge), assets/logo-mark.svg (transparent), assets/logo-small.svg
(fewer, bolder teeth for 16-32 px), then rasterises with Edge headless and builds
app/app.ico (16,24,32,48,64,128,256) plus assets/logo-512.png and assets/logo-mark-512.png.

Run with the CadQuery python (has Pillow):  python scripts/make_logo.py
"""
import os, subprocess, struct, io, sys, tempfile
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "assets")
os.makedirs(ASSETS, exist_ok=True)

# Transmopal brand: black #0A0A0A and orange #FF5A00. The wordmark (assets/logo-wordmark-800.png, the "K" logo) is an
# orange block with black TRANSMOPAL and PRECISION MOTION under it. The app icon keeps the orange and black: an
# orange rounded square with a black gear that has a T cut out of it in orange.
def gear_icon(small=False, badge=True):
    teeth, tw, sw, r = (8, 150, 120, 370) if small else (12, 100, 92, 385)
    import math
    circ = 2 * math.pi * r
    pitch = circ / teeth
    dash = '%.2f %.2f' % (tw, pitch - tw)
    off = tw / 2           # centre a tooth on the top of the ring
    ink = '#0A0A0A' if badge else '#FF5A00'
    cut = '#FF5A00' if badge else '#0A0A0A'
    bg = '<rect width="1080" height="1080" rx="%d" fill="#FF5A00"/>' % (170 if small else 230) if badge else ''
    return ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1080 1080" width="1080" height="1080"><title>Transmopal</title>' + bg +
            '<g transform="translate(540 540) rotate(-90)">'
            '<circle r="%d" fill="none" stroke="%s" stroke-width="%d" stroke-dasharray="%s" stroke-dashoffset="%.2f"/>'
            '<circle r="%d" fill="%s"/></g>' % (r, ink, sw, dash, off, r - sw // 2 + 6, ink) +
            '<path d="M345 385 H735 V510 H602 V735 H478 V510 H345 Z" fill="%s"/></svg>\n' % cut)

def build(small=False, badge=True):
    return gear_icon(small, badge)

def write(name, text):
    with open(os.path.join(ASSETS, name), "w", encoding="utf-8") as f:
        f.write(text)

write("logo.svg", build(False, True))
write("logo-mark.svg", build(False, False))
write("logo-small.svg", build(True, True))

EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
tmp = tempfile.mkdtemp()

def raster(svg_name, size, out_png, transparent=True):
    svg = os.path.join(ASSETS, svg_name)
    html = os.path.join(tmp, "r_%s_%d.html" % (svg_name, size))
    with open(svg, encoding="utf-8") as f:
        data = f.read()
    with open(html, "w", encoding="utf-8") as f:
        f.write('<html><body style="margin:0;background:transparent">'
                '<div style="width:%dpx;height:%dpx">%s</div><style>svg{width:100%%;height:100%%;display:block}</style></body></html>'
                % (size, size, data))
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--default-background-color=00000000",
                    "--force-device-scale-factor=1", "--window-size=%d,%d" % (size, size + 120),
                    "--screenshot=" + out_png, "file:///" + html.replace("\\", "/")],
                   check=True, capture_output=True, timeout=120)
    im = Image.open(out_png).convert("RGBA").crop((0, 0, size, size))
    im.save(out_png)
    return im

big = raster("logo.svg", 1024, os.path.join(tmp, "big.png"))
small_big = raster("logo-small.svg", 1024, os.path.join(tmp, "smallbig.png"))
mark = raster("logo-mark.svg", 1024, os.path.join(tmp, "markbig.png"))
big.resize((512, 512), Image.LANCZOS).save(os.path.join(ASSETS, "logo-512.png"))
mark.resize((512, 512), Image.LANCZOS).save(os.path.join(ASSETS, "logo-mark-512.png"))
big.resize((256, 256), Image.LANCZOS).save(os.path.join(ASSETS, "logo-256.png"))
big.resize((128, 128), Image.LANCZOS).save(os.path.join(ASSETS, "logo-128.png"))

sizes = [16, 24, 32, 48, 64, 128, 256]
entries = []
for s in sizes:
    src = small_big if s <= 32 else big
    im = src.resize((s, s), Image.LANCZOS)
    buf = io.BytesIO(); im.save(buf, "PNG")
    entries.append((s, buf.getvalue()))
hdr = struct.pack("<HHH", 0, 1, len(entries))
off = 6 + 16 * len(entries)
dir_, blobs = b"", b""
for s, blob in entries:
    dir_ += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(blob), off + len(blobs))
    blobs += blob
ico = os.path.join(ROOT, "app", "app.ico")
with open(ico, "wb") as f:
    f.write(hdr + dir_ + blobs)
# contact sheet for review (dark + light backgrounds, several sizes)
sheet = Image.new("RGBA", (1100, 420), (255, 255, 255, 255))
dark = Image.new("RGBA", (550, 420), (14, 18, 24, 255)); sheet.paste(dark, (0, 0))
x = 20
for s in [256, 128, 64, 48, 32, 24, 16]:
    src = small_big if s <= 32 else big
    im = src.resize((s, s), Image.LANCZOS)
    sheet.alpha_composite(im, (x if x + s < 540 else 20, 20)); x += s + 14
sheet.alpha_composite(mark.resize((220, 220), Image.LANCZOS), (600, 20))
sheet.alpha_composite(mark.resize((220, 220), Image.LANCZOS), (850, 20))
for s, xx in [(256,20),(128,290),(64,430),(48,510),(32,570),(24,610),(16,640)]:
    src = small_big if s <= 32 else big
    sheet.alpha_composite(src.resize((s, s), Image.LANCZOS), (xx, 200))
for s, xx in [(256,600),(128,870),(64,1010),(32,1090)]:
    src = small_big if s <= 32 else big
    sheet.alpha_composite(src.resize((s, s), Image.LANCZOS), (xx - (xx - 1000 if xx > 1000 else 0), 260 if s > 64 else 340))
sheet.convert("RGB").save(os.path.join(tmp, "sheet.png"))
print("sheet:", os.path.join(tmp, "sheet.png"))
print("ico bytes", os.path.getsize(ico))
