"""Write THIRD-PARTY-NOTICES.txt: every third-party component the installer ships, its
license, and the full license text.

Run with the CadQuery Python (the one that builds the kernel), from the repo root:

    python scripts/gen_notices.py            # rewrite THIRD-PARTY-NOTICES.txt
    python scripts/gen_notices.py --check    # exit 1 if the file is out of date or a
                                             # bundled Python package is not listed below

License texts of the Python packages are read from their installed metadata; the texts of
the C/C++ libraries, runtimes and the page's JavaScript are kept in
legal/third-party/licenses/ (copied from each project's own repository).
"""
from __future__ import annotations

import importlib.metadata as md
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LIC = ROOT / "legal" / "third-party" / "licenses"
OUT = ROOT / "THIRD-PARTY-NOTICES.txt"
KERNEL_TOC = ROOT / "kernel" / "build" / "mtd-kernel"

# --------------------------------------------------------------------------------------
# Components that are not Python packages: (name, version, license, where it is shipped,
# project URL, [license text files in legal/third-party/licenses], extra note)
# --------------------------------------------------------------------------------------
STATIC = [
    # ---- the Windows app
    (".NET 8 runtime (self-contained in MechanicalTransmissionDesigner.exe)", "8.0", "MIT",
     "MechanicalTransmissionDesigner.exe", "https://github.com/dotnet/runtime",
     ["dotnet.txt", "dotnet-third-party-notices.txt"], ""),
    ("Microsoft Edge WebView2 SDK (Microsoft.Web.WebView2)", "1.0.2903.40", "BSD-3-Clause (Microsoft)",
     "MechanicalTransmissionDesigner.exe", "https://www.nuget.org/packages/Microsoft.Web.WebView2",
     ["webview2-sdk.txt", "webview2-sdk-notice.txt"], ""),
    ("Microsoft Edge WebView2 Runtime", "evergreen", "Microsoft software license terms",
     "NOT shipped: part of Windows 11; on older PCs the installer downloads Microsoft's own installer",
     "https://developer.microsoft.com/microsoft-edge/webview2/", [],
     "Installed and licensed by Microsoft under its own terms."),
    # ---- the designer page
    ("three.js (subset: core, OrbitControls, RoomEnvironment, BufferGeometryUtils)", "r187", "MIT",
     "embedded in the app page (app.html)", "https://github.com/mrdoob/three.js", ["threejs.txt"], ""),
    # ---- the CAD kernel runtime
    ("Python", "3.13", "PSF-2.0 (Python Software Foundation License)",
     "kernel\\_internal (python313.dll, python3.dll, standard library)", "https://www.python.org",
     ["python.txt", "python-components.txt"],
     "python-components.txt lists the licenses of code inside the Python runtime "
     "(expat, libffi, libmpdec, OpenSSL, zlib, SipHash, mimalloc, ...)."),
    ("OpenSSL", "3.x", "Apache-2.0", "kernel\\_internal (libcrypto-3-x64.dll, libssl-3-x64.dll)",
     "https://www.openssl.org", ["openssl.txt"], ""),
    ("libffi", "3.x", "MIT", "kernel\\_internal (libffi-8.dll)", "https://github.com/libffi/libffi", ["libffi.txt"], ""),
    ("Expat", "2.x", "MIT", "kernel\\_internal (pyexpat.pyd)", "https://github.com/libexpat/libexpat", ["expat.txt"], ""),
    ("Microsoft Visual C++ Runtime", "14.x", "Microsoft Visual C++ Redistributable license terms",
     "kernel\\_internal (MSVCP140.dll, VCRUNTIME140*.dll, vcomp140.dll and copies in *.libs)",
     "https://learn.microsoft.com/cpp/windows/redistributing-visual-cpp-files", [],
     "Redistributable files under the Microsoft Visual Studio license terms; shipped unmodified."),
    # ---- OpenCascade and the libraries bundled with it in the cadquery-ocp wheel
    ("Open CASCADE Technology (OCCT)", "7.9.3", "LGPL-2.1 with the Open CASCADE exception 1.0",
     "kernel\\_internal\\cadquery_ocp.libs (TK*.dll)", "https://github.com/Open-Cascade-SAS/OCCT",
     ["LGPL-2.1.txt", "occt-lgpl-exception.txt"],
     "This application makes use of facilities provided by the Open CASCADE Technology software. "
     "OCCT is used unmodified as separate dynamic libraries (DLLs) that you may replace with your own "
     "build of the same version. Its complete source code is available from "
     "https://github.com/Open-Cascade-SAS/OCCT (tag V7_9_3) and on request from the licensor (see the end of this file)."),
    ("FreeImage", "3.18", "FreeImage Public License 1.0 (or GPL-2.0/GPL-3.0, at the recipient's choice)",
     "kernel\\_internal\\cadquery_ocp.libs (FreeImage-*.dll)", "https://freeimage.sourceforge.io", [],
     "Used under the FreeImage Public License - Version 1.0, full text at "
     "https://freeimage.sourceforge.io/freeimage-license.txt . This software uses the FreeImage open source "
     "image library. See http://freeimage.sourceforge.net for details. "
     "Source code: https://sourceforge.net/projects/freeimage/files/Source%20Distribution/"),
    ("OpenEXR (OpenEXR, OpenEXRCore, Iex, IlmThread)", "3.x", "BSD-3-Clause",
     "kernel\\_internal\\cadquery_ocp.libs", "https://github.com/AcademySoftwareFoundation/openexr", ["openexr.txt"], ""),
    ("Imath", "3.x", "BSD-3-Clause", "kernel\\_internal\\cadquery_ocp.libs",
     "https://github.com/AcademySoftwareFoundation/Imath", ["imath.txt"], ""),
    ("LERC", "4.x", "Apache-2.0", "kernel\\_internal\\cadquery_ocp.libs", "https://github.com/Esri/lerc", ["lerc.txt"], ""),
    ("libdeflate", "1.x", "MIT", "kernel\\_internal\\cadquery_ocp.libs", "https://github.com/ebiggers/libdeflate", ["libdeflate.txt"], ""),
    ("FreeType", "2.x", "FreeType License (FTL), chosen from its FTL/GPL-2.0 dual license",
     "kernel\\_internal\\cadquery_ocp.libs, vtk.libs", "https://freetype.org", ["freetype.txt", "freetype-ftl.txt"],
     "Portions of this software are copyright (c) The FreeType Project (www.freetype.org). All rights reserved."),
    ("libjpeg-turbo / IJG libjpeg", "8 API", "IJG License, BSD-3-Clause, Zlib",
     "kernel\\_internal\\cadquery_ocp.libs, vtk.libs", "https://github.com/libjpeg-turbo/libjpeg-turbo", ["libjpeg-turbo.txt"],
     "This software is based in part on the work of the Independent JPEG Group."),
    ("Little CMS (lcms2)", "2.x", "MIT", "kernel\\_internal\\cadquery_ocp.libs", "https://github.com/mm2/Little-CMS", ["lcms2.txt"], ""),
    ("XZ Utils / liblzma", "5.x", "0BSD", "kernel\\_internal (cadquery_ocp.libs, _lzma.pyd)", "https://github.com/tukaani-project/xz", ["xz.txt"], ""),
    ("libpng", "1.6", "libpng License v2 (PNG Reference Library License)", "kernel\\_internal\\cadquery_ocp.libs, vtk.libs",
     "https://github.com/pnggroup/libpng", ["libpng.txt"], ""),
    ("libwebp (libwebp, libwebpmux, libsharpyuv)", "1.x", "BSD-3-Clause", "kernel\\_internal\\cadquery_ocp.libs",
     "https://github.com/webmproject/libwebp", ["libwebp.txt"], ""),
    ("OpenJPEG", "2.x", "BSD-2-Clause", "kernel\\_internal\\cadquery_ocp.libs", "https://github.com/uclouvain/openjpeg", ["openjpeg.txt"], ""),
    ("OpenJPH", "0.x", "BSD-2-Clause", "kernel\\_internal\\cadquery_ocp.libs", "https://github.com/aous72/OpenJPH", ["openjph.txt"], ""),
    ("LibRaw", "0.2x", "LGPL-2.1 (chosen from its LGPL-2.1/CDDL-1.0 dual license)", "kernel\\_internal\\cadquery_ocp.libs (raw-*.dll)",
     "https://github.com/LibRaw/LibRaw", ["libraw-copyright.txt", "libraw-lgpl.txt"],
     "Used unmodified as a separate DLL that you may replace. Source: https://github.com/LibRaw/LibRaw"),
    ("LibTIFF", "4.x", "libtiff License (BSD-like)", "kernel\\_internal\\cadquery_ocp.libs, vtk.libs",
     "https://gitlab.com/libtiff/libtiff", ["libtiff.txt"], ""),
    ("zlib", "1.3", "Zlib", "kernel\\_internal (cadquery_ocp.libs, vtk.libs, python313.dll)", "https://github.com/madler/zlib", ["zlib.txt"], ""),
    ("Zstandard", "1.5", "BSD-3-Clause (chosen from its BSD/GPL-2.0 dual license)", "kernel\\_internal\\cadquery_ocp.libs",
     "https://github.com/facebook/zstd", ["zstd.txt"], ""),
    # ---- VTK native libraries (the Python package's own license is further down)
    ("Viskores", "9.6", "BSD-3-Clause", "kernel\\_internal\\vtk.libs (viskores*.dll)", "https://github.com/Viskores/viskores", ["viskores.txt"], ""),
    ("OpenXR loader", "1.x", "Apache-2.0", "kernel\\_internal\\vtk.libs (openxr_loader-*.dll)", "https://github.com/KhronosGroup/OpenXR-SDK", ["openxr.txt"], ""),
]

# Python packages frozen into the kernel: distribution name -> note
PY = {
    "cadquery": "",
    "cadquery-ocp": "Python bindings (OCP) for Open CASCADE Technology; OCCT itself is listed above.",
    "casadi": "LGPL-3.0 or later. Shipped unmodified as separate DLLs/.pyd files that you may replace. "
              "Source: https://github.com/casadi/casadi (tag 3.8.2). Its plugins load third-party solvers; "
              "the solvers' licenses are included below. Adaptors for commercial solvers (CPLEX, Gurobi, KNITRO, "
              "SNOPT, WORHP, HSL) contain no code of those products, which are not shipped.",
    "ezdxf": "",
    "fonttools": "",
    "matplotlib": "Only the 'pylab' stub module is frozen into the kernel; matplotlib itself is not shipped.",
    "multimethod": "",
    "nlopt": "NLopt's license file lists the licenses of its individual algorithms.",
    "numpy": "Includes OpenBLAS and the GCC runtime library (GPL-3.0 with the GCC Runtime Library Exception); see the texts below.",
    "pyparsing": "",
    "PyYAML": "",
    "runtype": "",
    "typing_extensions": "",
    "vtk": "VTK bundles further third-party libraries (HDF5, NetCDF, libxml2, SQLite, PROJ, ...); their licenses are "
           "listed in VTK's source tree under ThirdParty/: https://gitlab.kitware.com/vtk/vtk/-/tree/v9.6.2/ThirdParty",
    "pyinstaller": "Only the PyInstaller bootloader (mtd-kernel.exe) is shipped. GPL-2.0 with the PyInstaller "
                   "bootloader exception, which allows distributing it with programs under any license.",
}

LICENSE_FILE = re.compile(r"(LICEN[CS]E|COPYING|NOTICE|COPYRIGHT)", re.I)
RULE = "=" * 88


def py_license_files(dist: md.Distribution) -> list[tuple[str, str]]:
    out = []
    for f in dist.files or []:
        p = str(f)
        if not LICENSE_FILE.search(p.rsplit("/", 1)[-1]) and "/licenses/" not in p.replace("\\", "/"):
            continue
        if p.endswith((".py", ".pyc", ".pyi")):
            continue
        try:
            text = Path(f.locate()).read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        out.append((p, text))
    return out


def bundled_python_dists() -> set[str] | None:
    """Distributions whose modules ended up in the frozen kernel (None if no kernel build here)."""
    tocs = [KERNEL_TOC / "PYZ-00.toc", KERNEL_TOC / "COLLECT-00.toc"]
    if not all(t.exists() for t in tocs):
        return None
    tops = set()
    for t in tocs:
        for m in re.finditer(r"\('([A-Za-z0-9_.\\/-]+)',", t.read_text(encoding="utf-8", errors="replace")):
            tops.add(re.split(r"[\\/.]", m.group(1))[0])
    pd = md.packages_distributions()
    return {d for t in tops for d in pd.get(t, [])}


def build() -> str:
    parts = [
        "THIRD-PARTY NOTICES — Mechanical Transmission Designer",
        "",
        "Mechanical Transmission Designer is Copyright (c) 2026 Shivam Kishor Salunkhe and is licensed under the",
        "terms in LICENSE / EULA.txt. Those terms do NOT apply to the third-party components listed below:",
        "each is licensed to you under its own license, reproduced in full in this file, and nothing in the",
        "app's license or EULA limits the rights those licenses give you (including, for LGPL components,",
        "the right to replace them with modified versions and to reverse engineer the app as far as needed",
        "to debug such modifications).",
        "",
        "This application makes use of facilities provided by the Open CASCADE Technology software.",
        "",
        "Generated by scripts/gen_notices.py.",
        "",
        "SUMMARY",
        "-------",
    ]
    py = []
    for name in sorted(PY, key=str.lower):
        d = md.distribution(name)
        m = d.metadata
        lic = (m.get("License-Expression") or "").strip()
        if not lic:
            raw = (m.get("License") or "").strip()
            lic = raw if raw and "\n" not in raw and len(raw) < 80 else ""
        if not lic:
            cls = [c.split("::")[-1].strip() for c in (m.get_all("Classifier") or []) if c.startswith("License ::")]
            lic = ", ".join(cls) or "see text below"
        py.append((name, d.version, lic, d))
    for n, v, lic, *_ in STATIC:
        parts.append(f"  {n} {v} — {lic}")
    for n, v, lic, _ in py:
        parts.append(f"  {n} {v} (Python package, kernel) — {lic}")
    parts += ["", "Not shipped (build tools only): Inno Setup (installer builder), PyInstaller (except its bootloader),",
              "the .NET SDK, Node.js and esbuild. The native/ folder in the source repository is not part of the installer.", ""]

    for n, v, lic, where, url, files, note in STATIC:
        parts += [RULE, f"{n} {v}", f"License: {lic}", f"Shipped as: {where}", f"Project: {url}"]
        if note:
            parts.append(f"Note: {note}")
        for fn in files:
            parts += ["", f"--- {fn} ---", "", (LIC / fn).read_text(encoding="utf-8", errors="replace").rstrip()]
        parts.append("")

    for n, v, lic, d in py:
        url = d.metadata.get("Home-page") or ""
        if not url:
            for pu in d.metadata.get_all("Project-URL") or []:
                url = pu.split(",", 1)[-1].strip()
                break
        parts += [RULE, f"{n} {v} (Python package)", f"License: {lic}", f"Shipped as: kernel\\_internal", f"Project: {url}"]
        if PY[n]:
            parts.append(f"Note: {PY[n]}")
        if n == "cadquery-ocp":
            parts += ["", "--- OCP license (Apache-2.0) ---", "", (LIC / "Apache-2.0.txt").read_text(encoding="utf-8").rstrip()]
        if n == "casadi":
            parts += ["", "--- GNU LGPL 3.0 ---", "", (LIC / "LGPL-3.0.txt").read_text(encoding="utf-8").rstrip()]
        files = py_license_files(d)
        if n == "casadi":   # solver licenses live in the source package next to the headers
            root = Path(d.locate_file("casadi/include/licenses"))
            files += [(str(p.relative_to(root.parent.parent)), p.read_text(encoding="utf-8", errors="replace"))
                      for p in sorted(root.rglob("*")) if p.is_file()]
        seen = set()
        for path, text in files:
            if path in seen:
                continue
            seen.add(path)
            parts += ["", f"--- {path} ---", "", text.rstrip()]
        parts.append("")

    parts += [RULE, "SOURCE CODE OFFER FOR LGPL COMPONENTS", "",
              "The LGPL-licensed components above (Open CASCADE Technology, CasADi, LibRaw) are shipped unmodified,",
              "as separate DLL/.pyd files in the kernel folder. Their complete corresponding source code is available",
              "from the project links above for the exact versions listed. For at least three years after the last",
              "release that shipped them, the licensor will also provide a copy of that source on request, for no",
              "more than the cost of physically providing it: write to shvmsalunkhe@gmail.com.", ""]
    return "\n".join(parts).replace("\r\n", "\n") + "\n"


def main() -> int:
    check = "--check" in sys.argv
    found = bundled_python_dists()
    missing = sorted(found - set(PY), key=str.lower) if found is not None else []
    if missing:
        print("Bundled Python packages missing from scripts/gen_notices.py:", ", ".join(missing))
        if check:
            return 1
    text = build()
    if check:
        cur = OUT.read_text(encoding="utf-8") if OUT.exists() else ""
        if cur != text:
            print("THIRD-PARTY-NOTICES.txt is out of date: run python scripts/gen_notices.py")
            return 1
        print("THIRD-PARTY-NOTICES.txt is up to date")
        return 0
    OUT.write_text(text, encoding="utf-8", newline="\n")
    print(f"wrote {OUT} ({len(text) // 1024} KB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
