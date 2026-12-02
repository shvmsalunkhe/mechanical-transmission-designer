"""Stage-1 parity test: the frozen kernel exe must give the same result as the Python
kernel on the same jobs. Run with the CadQuery Python:
    python parity_kernel.py <cq folder> <mtd-kernel.exe>
Jobs: every case of cq/test_parts.py as a 'part' job, all of them as one 'assembly',
a spur 'pair' and a single gear. Compared: ok, solids, valid, faces, face types,
volumes, bbox. Then 'mtd-kernel.exe check' must import every STEP back valid."""
import json, os, subprocess, sys, tempfile

cq_dir, exe = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
sys.path.insert(0, cq_dir)
from test_parts import CASES  # noqa: E402

jobs = []
for i, (name, spec, _) in enumerate(CASES):
    jobs.append({"what": "part", "name": f"p{i}", "parts": [dict(spec, name=name)]})
jobs.append({"what": "assembly", "name": "asm", "parts": [dict(s, name=n) for n, s, _ in CASES]})
jobs.append({"what": "pair", "name": "pair", "m": 1.5, "z1": 18, "z2": 41, "face": 8, "bore1": 5})
jobs.append({"what": "gear1", "name": "g1", "m": 2, "z1": 24, "z2": 40, "face": 10, "bore1": 6})

KEYS = ["solids", "valid", "faces", "faceTypes", "volumes", "volume", "bbox", "parts", "skipped", "kinds"]
root = tempfile.mkdtemp(prefix="mtdk_")
fails, steps = [], []
for j in jobs:
    res = {}
    for who, cmd in (("py", [sys.executable, "-I", os.path.join(cq_dir, "step_service.py")]), ("exe", [exe])):
        out = os.path.join(root, who)
        r = subprocess.run(cmd, input=json.dumps(dict(j, outDir=out)), capture_output=True, text=True, timeout=600)
        line = (r.stdout.strip().splitlines() or ["{}"])[-1]
        res[who] = json.loads(line)
    a, b = res["py"], res["exe"]
    ra, rb = a.get("report", {}), b.get("report", {})
    diff = [k for k in KEYS if ra.get(k) != rb.get(k)]
    ok = a.get("ok") and b.get("ok") and not diff
    print(f"{j['what']:9s} {j['name']:5s} py={a.get('ok')} exe={b.get('ok')} solids={rb.get('solids')} "
          f"faces={rb.get('faces')} vol={rb.get('volumes') or rb.get('volume')} {'SAME' if ok else 'DIFF ' + str(diff) + ' ' + str(b.get('error'))}")
    if not ok:
        fails.append(j["name"])
    if b.get("step"):
        steps.append(b["step"])

r = subprocess.run([exe, "check", *steps], capture_output=True, text=True, timeout=600)
print(r.stdout.strip())
bad_import = r.returncode != 0
print(f"RESULT jobs={len(jobs)} same={len(jobs) - len(fails)} diff={fails} import_check={'OK' if not bad_import else 'FAIL'}")
sys.exit(1 if fails or bad_import else 0)
