/* =====================================================================================
   CAD KERNEL BRIDGE — analytic STEP for every part (desktop app)
   -------------------------------------------------------------------------------------
   Hands each part's own design data to the CAD kernel in the desktop window
   (cq/step_service.py, OpenCascade, separate process), which builds a real B-rep and
   writes the STEP. STEP is the parent file.

   What reaches the kernel, per part:
   - gears: the gear's PARAMETERS (module, teeth, pressure angle, backlash), tagged on
     the outline by G3.gearOutline / G3.internalOutline. The kernel builds the teeth
     with cq/mtd_gear.py: involute B-spline flanks, true tip and root arcs, and twists
     (helical, worm wheel) them as one smooth surface per flank; straight bevel gears
     by their parameters (cq/mtd_bevel.py: back-cone teeth, conical flanks, solid blank).
   - the worm: its parameters (m, q, starts, pressure angle, length, bore); the kernel
     builds the exact helicoid thread (twisted Archimedean section).
   - every other profile part: the page's own 2D profile (prism / stack / layered /
     stepped), curved runs fitted with arcs and B-splines in the kernel.
   - turned parts (spacers, pins) and bought bearings: revolved profiles / envelopes.

   v2 (2026-12): every G3 builder is wrapped at load, so a profile can only be claimed
   by the geometry built in the same call (the old lazy hook let a later builder that
   records nothing inherit the previous gear's outline — the "worm exports as a gear"
   bug). Answers come back as a FILE PATH the page fetches from its own local server;
   base64 over the message channel is still understood for older windows.
   ===================================================================================== */
(function () {
  'use strict';
  if (window.MTD_CADKERNEL) return;

  /* ------------------------------------------------------------------ recording
     A builder that records a profile (__mtdRec) hands it to finish(), which stores it
     on the geometry (userData.mtdRec). Every G3 builder is wrapped once, now (this
     block runs after the page script), and clears the record when it returns, so the
     next builder — which may record nothing (radial, sweep, hull …) — cannot inherit
     it. Defined in the browser too: the worm builder calls __mtdRec unconditionally. */
  window.__mtdRec = function (rec) { if (rec && rec.shape) window.__mtdLast = rec; };

  const GEARTAG = '__mtdGear';
  function tag(arr, info) {
    try { if (Array.isArray(arr)) Object.defineProperty(arr, GEARTAG, { value: info, enumerable: false }); } catch (e) { }
    return arr;
  }
  (function wrapG3(G3) {
    if (!G3 || G3.__cadwrapped) return;
    const gO = G3.gearOutline, iO = G3.internalOutline;
    if (typeof gO === 'function') G3.gearOutline = function (m, z, pa, back) {
      return tag(gO.apply(this, arguments), { k: 'g', m: +m, z: Math.max(3, Math.round(+z)), pa: pa == null ? 20 : +pa, back: +back || 0 });
    };
    if (typeof iO === 'function') G3.internalOutline = function (m, z, pa) {
      return tag(iO.apply(this, arguments), { k: 'gi', m: +m, z: Math.max(3, Math.round(+z)), pa: pa == null ? 20 : +pa, back: 0 });
    };
    ['prism', 'stack', 'layered', 'stepped', 'lathe', 'radial', 'radialTube', 'sweep', 'tube', 'cyl'].forEach(k => {
      const fn = G3[k];
      if (typeof fn !== 'function') return;
      G3[k] = function (a0, a1, a2, a3) {
        // prism(…, {rec:false}) skips the page's own recording: record it here, so the part
        // (the cycloidal disc) keeps its real outline instead of a neighbour's
        if (k === 'prism' && a3 && a3.rec === false)
          window.__mtdRec({ shape: 'prism', outer: a0, holes: a1 || [], h: a2 == null ? 1 : a2, z0: a3.z0 || 0, twist: a3.twist || 0, scaleTop: a3.scaleTop ?? 1 });
        try { return fn.apply(this, arguments); }
        finally { window.__mtdLast = null; }
      };
    });
    G3.__cadwrapped = true;
  })(window.G3);

  if (!window.chrome || !window.chrome.webview) return;   // browser: no kernel to talk to

  const host = window.chrome.webview;
  const jobs = new Map();        // jobId → {resolve, reject, timer}
  let seq = 0;
  const say = s => { try { if (window.__agentSay) window.__agentSay(s); } catch (e) { } };

  function ask(msg) {
    return new Promise((resolve, reject) => {
      const id = 'j' + (++seq) + '_' + Date.now().toString(36);
      const timer = setTimeout(() => {
        jobs.delete(id);
        reject(new Error('the CAD kernel did not answer in time'));
      }, 600000);
      jobs.set(id, { resolve, reject, timer });
      try { host.postMessage(msg.replace('{{ID}}', id)); }
      catch (e) { clearTimeout(timer); jobs.delete(id); reject(e); }
    });
  }

  /* ------------------------------------------------------------------ loops */
  const num = v => (Number.isFinite(+v) ? +v : 0);
  function toLoop(L) {
    if (!L) return null;
    if (Array.isArray(L)) {
      const g = L[GEARTAG];
      const pts = L.map(p => [+(+p[0]).toFixed(5), +(+p[1]).toFixed(5)]);
      if (g) return Object.assign({}, g, { pts });      // kernel builds it with mtd_gear; pts = fallback
      return { k: 'p', pts };
    }
    if (typeof L !== 'object') return null;
    if (L.k === 'c') return { k: 'c', cx: num(L.cx), cy: num(L.cy), r: num(L.r) };
    if (L.k === 'o' && L.loop) return { k: 'o', loop: toLoop(L.loop), dx: num(L.dx), dy: num(L.dy) };
    if (L.k === 'b' && L.w) return { k: 'b', w: num(L.w), h: num(L.h), r: num(L.r), cx: num(L.cx), cy: num(L.cy) };
    if (L.loop) return toLoop(L.loop);                 // layered levels: {k, loop}
    if (L.pts) return toLoop(L.pts);
    return null;
  }
  const loops = arr => (arr || []).map(toLoop).filter(Boolean);

  /* A recorded profile → the layer description the kernel extrudes. */
  function layersOf(rec) {
    if (!rec) return null;
    if (rec.shape === 'prism') {
      return [{
        z0: num(rec.z0), z1: num(rec.z0) + num(rec.h), outer: toLoop(rec.outer), holes: loops(rec.holes),
        twist: num(rec.twist), scaleTop: rec.scaleTop == null ? 1 : num(rec.scaleTop),
      }];
    }
    if (rec.shape === 'layers') {           // a part merged from several builders (bevel gear + back body)
      return (rec.layers || []).map(L => ({
        z0: num(L.z0), z1: num(L.z1), outer: toLoop(L.outer), holes: loops(L.holes),
        twist: num(L.twist), scaleTop: L.scaleTop == null ? 1 : num(L.scaleTop), holesFinal: !!L.holesFinal,
      }));
    }
    if (rec.shape === 'stack') {
      const holes = loops(rec.holes);
      return (rec.layers || []).map(L => ({ z0: num(L.z0), z1: num(L.z1), outer: toLoop(L.outer), holes }));
    }
    if (rec.shape === 'layered') {
      return (rec.levels || []).map(L => ({ z0: num(L.z0), z1: num(L.z1), outer: toLoop(L.outer), holes: loops(L.holes) }));
    }
    if (rec.shape === 'stepped') {
      const b = rec.base || {}, z0 = num(b.z0), z1 = num(b.z1);
      const out = [{ z0, z1, outer: toLoop(b.outer), holes: loops(rec.baseHoles) }];
      (rec.islands || []).forEach(I => {
        const top = I.side > 0, za = top ? z1 : z0 - num(I.h), zb = top ? z1 + num(I.h) : z0;
        // an island's holes run through the island AND the base under it
        const ih = loops(I.holes).map(h => Object.assign({}, h, { z0: top ? z0 : za, z1: top ? zb : z1 }));
        out.push({ z0: za, z1: zb, outer: toLoop(I.outer), holes: ih });
      });
      return out;
    }
    return null;
  }

  const recOf = geo => (geo && geo.userData && geo.userData.mtdRec) || null;
  function ringEnvelope(items) {
    // a bought bearing: one revolved envelope ring (bore d, OD D, width w) — the usual
    // simplified bearing body in CAD, light and easy to mate
    let r0 = Infinity, r1 = -Infinity, z0 = Infinity, z1 = -Infinity;
    items.forEach(it => {
      const r = recOf(it.geo);
      if (!r || r.shape !== 'lathe' || it.inst) return;
      (r.loop || []).forEach(([rr, zz]) => { r0 = Math.min(r0, rr); r1 = Math.max(r1, rr); z0 = Math.min(z0, zz); z1 = Math.max(z1, zz); });
    });
    if (!(r1 > r0 && z1 > z0)) return null;
    return { kind: 'revolve', loop: [[r0, z0], [r1, z0], [r1, z1], [r0, z1]] };
  }
  const xfOf = e => ({ R: [e[0], e[1], e[2], e[4], e[5], e[6], e[8], e[9], e[10]], T: [e[12], e[13], e[14]] });

  /* A part's own design data → kernel spec (in the part's own frame). */
  function partSpec(part) {
    if (!part) return null;
    const name = part.name || 'part';
    // the worm: built from its design parameters (exact helicoid), never from a mesh
    if (part.wormJob && part.wormJob.m) {
      const j = part.wormJob;
      return {
        kind: 'worm', name, m: j.m, q: j.q, starts: j.starts, pa: j.pa || 20, back: j.back || 0,
        z0: j.z0, z1: j.z1, bore: j.bore || 0, flat: j.flat || 0, phase: j.phase || 0, holes: loops(j.holes),
      };
    }
    if (part.wormJob && part.wormJob.pitchDiameter) {           // older page: derive m and q
      const j = part.wormJob, m = j.lead / (Math.max(1, j.starts) * Math.PI);
      return { kind: 'worm', name, m, q: j.pitchDiameter / m, starts: j.starts, pa: 20, z0: j.z0, z1: j.z1, bore: j.bore || 0 };
    }
    const rec = recOf(part.geo);
    if (rec) {
      if (rec.shape === 'lathe') return { kind: 'revolve', name, loop: rec.loop };
      // straight bevel gear (R8): built from its parameters by cq/mtd_bevel.py, the same tooth the page draws
      if (rec.shape === 'bevel') {
        return {
          kind: 'bevel', name, m: num(rec.m), z: Math.round(num(rec.z)), pa: num(rec.pa) || 20, delta: num(rec.delta),
          face: num(rec.face), x: num(rec.x), back: num(rec.back), tbk: num(rec.tbk), holes: loops(rec.holes),
        };
      }
      const layers = layersOf(rec);
      if (layers && layers.length && layers.every(L => L.outer)) {
        return {
          kind: part.kind || 'disc', name,
          z0: Math.min(...layers.map(L => L.z0)), z1: Math.max(...layers.map(L => L.z1)),
          layers,
        };
      }
    }
    // parts drawn as several items (bearings, pin sets)
    const items = (part.items || []).filter(it => it && it.geo);
    if (items.length) {
      if (part.cat === 'bearing' || part.role === 'bearing') {
        const env = ringEnvelope(items);
        if (env) return Object.assign(env, { name });
      }
      const THREE = window.THREE, subs = [];
      items.forEach(it => {
        const r = recOf(it.geo);
        if (!r) return;
        let base = null;
        if (r.shape === 'lathe') base = { kind: 'revolve', loop: r.loop };
        else {
          const L = layersOf(r);
          if (L && L.length && L.every(x => x.outer)) base = { kind: 'disc', layers: L, z0: Math.min(...L.map(x => x.z0)), z1: Math.max(...L.map(x => x.z1)) };
        }
        if (!base) return;
        const inst = it.inst ? Array.from({ length: Math.min(64, it.inst.length) }, (_, i) => {
          const m = new THREE.Matrix4();
          if (it.mesh && it.mesh.getMatrixAt) it.mesh.getMatrixAt(i, m); else m.copy(it.inst[i]);
          return m;
        }) : [null];
        inst.forEach(mi => {
          const T = new THREE.Matrix4();
          if (it.matrix) T.copy(it.matrix);
          if (mi) T.multiply(mi);
          subs.push(Object.assign({}, base, { xf: xfOf(T.elements) }));
        });
      });
      if (subs.length) return { kind: 'multi', name, parts: subs };
    }
    return null;
  }

  /* A placed copy of a part: the solid built in its own frame, then moved there. */
  function place(part, base, THREE, flip) {
    const spec = partSpec(part);
    if (!spec) return null;
    const m = base.clone();
    if (flip) m.premultiply(new THREE.Matrix4().makeRotationX(Math.PI / 2));
    return Object.assign({}, spec, { xf: xfOf(m.elements) });
  }

  /* Every part of the current 3D assembly, or just the one clicked. */
  function buildJob(what, part, J) {
    const THREE = window.THREE;
    if (!THREE) throw new Error('the 3D view has not been opened yet');
    const parts = [], skipped = [];
    if (what === 'part') {
      if (!part) throw new Error('no part selected');
      // a single part is exported in its OWN frame (part axis = Z), ready to print
      const s = place(part, new THREE.Matrix4(), THREE, false);
      if (!s) return null;
      parts.push(s);
      say('part spec: ' + JSON.stringify({ name: s.name, kind: s.kind, layers: (s.layers || []).length, gear: (s.layers || []).some(L => L.outer && /^g/.test(L.outer.k)) }));
    } else {
      const asm = J && J.asm;
      if (!asm || !asm.parts) return null;
      asm.parts.forEach(p => {
        if (p.visible === false) return;
        if (p.dyn && p.dyn.updateMatrix) p.dyn.updateMatrix();
        const base = new THREE.Matrix4();
        if (p.obj && p.obj.matrix) { if (p.obj.updateMatrix) p.obj.updateMatrix(); base.copy(p.obj.matrix); }
        else if (p.pos || p.rot) {
          base.compose(new THREE.Vector3(...(p.pos || [0, 0, 0])),
            new THREE.Quaternion().setFromEuler(new THREE.Euler(...(p.rot || [0, 0, 0]))),
            new THREE.Vector3(1, 1, 1));
        }
        if (p.exOff) base.premultiply(new THREE.Matrix4().makeTranslation(-p.exOff[0], -p.exOff[1], -p.exOff[2]));
        if (p.dyn) base.multiply(p.dyn.matrix);
        const s = place(p, base, THREE, true);
        if (s) parts.push(s); else skipped.push(p.name || '?');
      });
      if (!parts.length) return null;
    }
    return {
      what: what === 'part' ? 'part' : 'assembly',
      name: what === 'part' ? (part.name || 'part') : 'assembly',
      parts, skipped, source: 'app', reply: 'path',
    };
  }

  /* The STEP text of a finished job, fetched from the window's local page server. */
  async function fetchStep(ref) {
    const r = await fetch(ref, { cache: 'no-store' });
    if (!r.ok) throw new Error('could not read the STEP the kernel wrote (' + r.status + ')');
    return await r.text();
  }

  window.MTD_CADKERNEL = {
    version: '2.0',
    job: buildJob,
    spec: partSpec,
    /* Build the job in the window and return the STEP text. */
    build: function (job) {
      return ask('CADBUILD|{{ID}}|' + JSON.stringify(job));
    },
    canBuild: function (what, part, J) {
      try { return !!buildJob(what, part, J); } catch (e) { return false; }
    },
  };

  /* Answers from the window:
       CADOK|id|file:<path relative to the page>   (v2: the window wrote the file)
       CADOK|id|<base64>                           (v1)
       CADERR|id|message                                                            */
  const done = new Set();
  const onMsg = ev => {
    const m = ev && ev.data;
    if (typeof m !== 'string') return;
    const ok = m.indexOf('CADOK|') === 0, err = m.indexOf('CADERR|') === 0;
    if (!ok && !err) return;
    const rest = m.slice(ok ? 6 : 7), bar = rest.indexOf('|');
    const id = rest.slice(0, bar), body = rest.slice(bar + 1);
    const j = jobs.get(id);
    if (!j || done.has(id)) return;          // the same answer can arrive on both channels
    done.add(id); jobs.delete(id); clearTimeout(j.timer);
    if (err) { j.reject(new Error(body)); return; }
    if (body.indexOf('file:') === 0) { fetchStep(body.slice(5)).then(j.resolve, j.reject); return; }
    try {
      const bin = atob(body);
      const bytes = new Uint8Array(bin.length);
      for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
      j.resolve(new TextDecoder('utf-8').decode(bytes));
    } catch (e) { j.reject(e); }
  };
  if (typeof host.addEventListener === 'function') host.addEventListener('message', onMsg);
  window.addEventListener('message', ev => { try { onMsg(ev); } catch (e) { } });
})();
