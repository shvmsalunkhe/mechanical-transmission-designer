"""Generates the Mechanical Transmission Designer logo (original artwork: two meshing gears).

Writes assets/logo.svg (badge), assets/logo-mark.svg (transparent), assets/logo-small.svg
(fewer, bolder teeth for 16-32 px), then rasterises with Edge headless and builds
app/app.ico (16,24,32,48,64,128,256) plus assets/logo-512.png and assets/logo-mark-512.png.

Run with the CadQuery python (has Pillow):  python scripts/make_logo.py
"""
import math, os, subprocess, struct, io, sys, tempfile
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "assets")
os.makedirs(ASSETS, exist_ok=True)

def gear_path(cx, cy, n, r_tip, r_root, phase, tip_w=0.19, root_w=0.34):
    """Trapezoid-tooth spur gear outline. phase = angle (rad) of a tooth centre."""
    p = 2 * math.pi / n
    d = []
    for k in range(n):
        a = phase + k * p
        pts = [(r_root, a - root_w * p), (r_tip, a - tip_w * p), (r_tip, a + tip_w * p), (r_root, a + root_w * p)]
        xy = [(cx + r * math.cos(t), cy + r * math.sin(t)) for r, t in pts]
        d.append(("M" if k == 0 else "A%.2f %.2f 0 0 1 " % (r_root, r_root)) + "%.2f %.2f" % xy[0])
        d.append("L%.2f %.2f L%.2f %.2f L%.2f %.2f" % (*xy[1], *xy[2], *xy[3]))
    d.append("Z")
    return "".join(d)

def ring(cx, cy, r):
    return "M%.2f %.2f a%.2f %.2f 0 1 0 %.2f 0 a%.2f %.2f 0 1 0 %.2f 0Z" % (cx - r, cy, r, r, 2 * r, r, r, -2 * r)

def build(small=False, badge=True):
    # Geometry: module m, gear 1 (big, lower left) and gear 2 (small, upper right).
    n1, n2, m = (10, 7, 28) if small else (14, 9, 20)
    add, ded = (0.72 * m, 0.85 * m)
    r1, r2 = m * n1 / 2, m * n2 / 2
    dist = r1 + r2
    ang = math.radians(-38)
    c1 = (190.0, 330.0)
    if small:
        c1 = (186.0, 334.0)
    c2 = (c1[0] + dist * math.cos(ang), c1[1] + dist * math.sin(ang))
    # Teeth: gear 1 has a tooth on the line of centres, gear 2 a gap there -> they mesh.
    g1 = gear_path(*c1, n1, r1 + add, r1 - ded, ang)
    g2 = gear_path(*c2, n2, r2 + add, r2 - ded, ang + math.pi + math.pi / n2)
    hole1, hole2 = r1 * 0.34, r2 * 0.34
    hub1 = ring(*c1, hole1)
    hub2 = ring(*c2, hole2)
    # Lightening holes on the big gear (omitted in the small variant)
    extra = ""
    if not small:
        extra = "".join(ring(c1[0] + (r1 * 0.66) * math.cos(a), c1[1] + (r1 * 0.66) * math.sin(a), r1 * 0.115)
                        for a in [ang + k * 2 * math.pi / 5 + math.pi / 5 for k in range(5)])
    bg = ""
    if badge:
        bg = ('<rect width="512" height="512" rx="112" fill="url(#bg)"/>'
              '<rect x="3" y="3" width="506" height="506" rx="109" fill="none" stroke="#ffffff" stroke-opacity=".10" stroke-width="2"/>')
    defs = ('<defs><linearGradient id="g1" x1="0" y1="1" x2="1" y2="0"><stop offset="0" stop-color="#2de2c8"/><stop offset="1" stop-color="#38bdf8"/></linearGradient>'
            '<linearGradient id="g2" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#7dd3fc"/><stop offset="1" stop-color="#2de2c8"/></linearGradient>'
            '<linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#121a24"/><stop offset="1" stop-color="#06080b"/></linearGradient></defs>')
    title = '<title>Mechanical Transmission Designer</title>'
    body = ('<path fill="url(#g1)" fill-rule="evenodd" d="%s%s%s"/>' % (g1, hub1, extra) +
            '<path fill="url(#g2)" fill-rule="evenodd" d="%s%s"/>' % (g2, hub2))
    return ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">'
            + title + defs + bg + body + '</svg>\n')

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
