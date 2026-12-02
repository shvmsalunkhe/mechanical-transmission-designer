"""Rebuild app.html from the page plus the separate script files.

    python assemble.py app.html            (in place)

- the CAD KERNEL BRIDGE block is replaced by cadkernel.js
- the DESIGN PATCHES block (design.js) is inserted before </body> (or replaced)
Every other byte of the page is kept.
"""
import re, sys, io
p = sys.argv[1]
s = io.open(p, encoding='utf-8').read()
here = __file__.rsplit('/', 1)[0] if '/' in __file__ else '.'
def block(marker, new_js, required=True):
    global s
    for m in re.finditer(r'<script\b[^>]*>', s):
        end = s.find('</script>', m.end())
        body = s[m.end():end]
        if marker in body[:400]:
            s = s[:m.end()] + '\n' + new_js.strip() + '\n' + s[end:]
            return True
    if required:
        raise SystemExit('block not found: ' + marker)
    return False
block('CAD KERNEL BRIDGE', io.open(here + '/cadkernel.js', encoding='utf-8').read())
d = io.open(here + '/design.js', encoding='utf-8').read()
if not block('DESIGN PATCHES', d, required=False):
    i = s.rfind('</body>')
    s = s[:i] + '<script>\n' + d.strip() + '\n</script>\n' + s[i:]
io.open(p, 'w', encoding='utf-8', newline='').write(s)
print('assembled', p, len(s))
