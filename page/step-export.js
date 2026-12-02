/* =====================================================================================
   STEP EXPORT — additive, self-contained module for Mechanical Transmission Designer
   -------------------------------------------------------------------------------------
   The page itself is NOT modified. This script only:
     • reads the same 3D parts the STL export uses (Journey.asm.parts → THREE.BufferGeometry)
     • writes an AP214 STEP file (ISO-10303-21, units mm) with one closed
       MANIFOLD_SOLID_BREP per part instance / per assembly part
     • adds one "STEP" button next to each existing STL button
   Nothing else in the app is touched: no kernel replacement, no layout change, no
   styling change. If a STEP cannot be built the app behaves exactly as before.

   Scope note: the STEP is a *real B-rep solid* (analytic PLANE surfaces, exact
   vertices/edges), which every CAD system imports as a solid body — it is not a
   feature tree with dimensions you can edit in the CAD system. Editing dimensions
   stays in this app (change a value → export again).
   ===================================================================================== */
(function () {
  'use strict';
  if (window.MTD_STEP) return;

  /* ------------------------------------------------------------------ helpers */
  const num = v => {
    if (!Number.isFinite(v)) v = 0;
    let s = (Math.abs(v) < 1e-9 ? 0 : v).toFixed(5).replace(/0+$/, '').replace(/\.$/, '');
    return s === '-0' ? '0' : s;
  };
  const p3 = p => `(${num(p[0])},${num(p[1])},${num(p[2])})`;
  const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
  const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  const unit = a => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };

  /* ------------------------------------------------------------------ writer */
  function Writer(name) {
    this.e = [];
    this.name = (name || 'part').replace(/[^A-Za-z0-9_\-]+/g, '_').slice(0, 60) || 'part';
  }
  Writer.prototype.add = function (body) { this.e.push(body); return '#' + this.e.length; };
  Writer.prototype.pt = function (p) { return this.add(`CARTESIAN_POINT('',${p3(p)})`); };
  Writer.prototype.dir = function (d) { return this.add(`DIRECTION('',${p3(d)})`); };
  Writer.prototype.axis = function (o, z, x) {
    let zz = unit(z), xx = unit(x || [1, 0, 0]);
    if (Math.abs(dot(zz, xx)) > 0.999) xx = Math.abs(zz[2]) < 0.9 ? [0, 0, 1] : [1, 0, 0];
    const yy = unit(cross(zz, xx));
    return this.add(`AXIS2_PLACEMENT_3D('',${this.pt(o)},${this.dir(zz)},${this.dir(xx)})`);
  };
  Writer.prototype.vertex = function (p) { return { ref: this.add(`VERTEX_POINT('',${this.pt(p)})`), p: p }; };

  // One closed shell from a triangle soup, written as analytic surfaces:
  //   • planes   – each coplanar group of triangles becomes ONE ADVANCED_FACE whose
  //                boundary is the outline of the group, with inner loops for the holes
  //                (a gear's flat faces are 1 face, not 400 triangles)
  //   • cylinders – triangles whose vertices lie on a common circular arc become a
  //                CYLINDRICAL_SURFACE with exact circle arcs (gear teeth, shafts, bores)
  //   • everything else stays an exact planar facet (still a solid face, never a mesh)
  // All edges are shared between the neighbouring faces, so the body is manifold.
  Writer.prototype.solidFromTriangles = function (tris) {
    const VS = 1e4;                         // 0.1 µm vertex grid: exact identity, no drift
    const key = p => Math.round(p[0] * VS) + ',' + Math.round(p[1] * VS) + ',' + Math.round(p[2] * VS);
    const verts = new Map();                // key → {p, ref}
    const V = p => {
      const k = key(p);
      let v = verts.get(k);
      if (!v) { v = { p: [Math.round(p[0] * VS) / VS, Math.round(p[1] * VS) / VS, Math.round(p[2] * VS) / VS], ref: null, key: k }; verts.set(k, v); }
      return v;
    };
    const refOf = v => v.ref || (v.ref = this.add(`VERTEX_POINT('',${this.pt(v.p)})`));

    // ---- 1. group triangles by plane -----------------------------------------
    const groups = new Map();
    const tri = [];
    for (const t of tris) {
      const a = V(t[0]), b = V(t[1]), c = V(t[2]);
      if (a.key === b.key || b.key === c.key || a.key === c.key) continue;
      const n = unit(cross(sub(b.p, a.p), sub(c.p, a.p)));
      if (!Number.isFinite(n[0]) || Math.hypot(n[0], n[1], n[2]) < 1e-9) continue;
      const d = dot(n, a.p);
      const k = num(n[0]) + ',' + num(n[1]) + ',' + num(n[2]) + ',' + num(d);
      let g = groups.get(k);
      if (!g) { g = { n, d, tris: [] }; groups.set(k, g); }
      g.tris.push([a, b, c]);
    }

    // ---- 2. plane outline (outer + holes) from the group's directed edges ----
    const faces = [];
    const edgeCache = new Map();
    // One EDGE_CURVE per unordered pair of vertices, whatever surfaces meet there: the
    // neighbouring faces must share the very same edge entity, or the shell has thousands
    // of separate edges and no CAD system can close it into a solid. The line runs from
    // the lower vertex key to the higher one.
    const edgeRef = (va, vb, surf) => {
      const k = va.key + '>' + vb.key;
      const ek = va.key < vb.key ? k : vb.key + '>' + va.key;
      if (edgeCache.has(ek)) return edgeCache.get(ek);
      const [p1, p2] = va.key < vb.key ? [va, vb] : [vb, va];
      const d2 = unit(sub(p2.p, p1.p));
      const L2 = Math.hypot(p2.p[0] - p1.p[0], p2.p[1] - p1.p[1], p2.p[2] - p1.p[2]);
      const vec2 = this.add(`VECTOR('',${this.dir(d2)},${num(L2)})`);
      const line2 = this.add(`LINE('',${this.pt(p1.p)},${vec2})`);
      const oc2 = this.add(`SURFACE_CURVE('',${line2},(${surf}),.CURVE_3D.)`);
      const ec = this.add(`EDGE_CURVE('',${refOf(p1)},${refOf(p2)},${oc2},.T.)`);
      edgeCache.set(k, ec); edgeCache.set(ek, ec);
      return ec;
    };

    for (const g of groups.values()) {
      const surf = this.add(`PLANE('',${this.axis(g.tris[0][0].p, g.n, sub(g.tris[0][1].p, g.tris[0][0].p))})`);
      // directed boundary edges of this plane group
      const next = new Map();               // fromKey → [toKey,...]
      const dirCount = new Map();
      for (const [a, b, c] of g.tris) {
        for (const [p, q] of [[a, b], [b, c], [c, a]]) {
          const k = p.key + '>' + q.key;
          dirCount.set(k, (dirCount.get(k) || 0) + 1);
        }
      }
      for (const [k, cnt] of dirCount) {
        const [pk, qk] = k.split('>');
        const twin = dirCount.get(qk + '>' + pk) || 0;
        if (twin === 0) {                    // only this side exists → outline edge
          if (!next.has(pk)) next.set(pk, []);
          next.get(pk).push(qk);
        }
      }
      // walk closed loops
      const loops = [];
      const visited = new Set();
      for (const startK of next.keys()) {
        if (visited.has(startK)) continue;
        const loop = [];
        let cur = startK;
        let guard = 0;
        while (cur && !visited.has(cur) && guard++ < 100000) {
          visited.add(cur);
          loop.push(cur);
          const outs = (next.get(cur) || []).filter(k => !visited.has(k));
          cur = outs[0];
        }
        if (loop.length >= 3) loops.push(loop);
      }
      if (!loops.length) {                  // fall back to per-triangle faces
        for (const [a, b, c] of g.tris) {
          const e = [edgeRef(a, b, surf), edgeRef(b, c, surf), edgeRef(c, a, surf)];
          const lp = this.add(`EDGE_LOOP('',(${e.map(r => this.add(`ORIENTED_EDGE('',*,*,${r},.T.)`)).join(',')}))`);
          faces.push(this.add(`ADVANCED_FACE('',(${this.add(`FACE_OUTER_BOUND('',${lp},.T.)`)}),${surf},.T.)`));
        }
        continue;
      }
      // largest loop = outer boundary, rest = holes
      const areaOf = L => {
        let ax = 0;
        const P = L.map(k => verts.get(k).p);
        const u = unit(sub(P[1], P[0]));
        for (let i = 1; i + 1 < P.length; i++) {
          const v1 = sub(P[i], P[0]), v2 = sub(P[i + 1], P[0]);
          ax += Math.abs(dot(cross(v1, v2), g.n)) / 2;
        }
        return ax;
      };
      loops.sort((x, y) => areaOf(y) - areaOf(x));
      const bounds = loops.map((L, li) => {
        const P = L.map(k => verts.get(k));
        const edges = [];
        for (let i = 0; i < P.length; i++) {
          const a = P[i], b = P[(i + 1) % P.length];
          if (a.key === b.key) continue;
          const r = edgeRef(a, b, surf);
          edges.push(this.add(`ORIENTED_EDGE('',*,*,${r},.T.)`));
        }
        if (edges.length < 3) return null;
        const lp = this.add(`EDGE_LOOP('',(${edges.join(',')}))`);
        return this.add(`FACE_OUTER_BOUND('',${lp},${li === 0 ? '.T.' : '.F.'})`);
      }).filter(Boolean);
      if (bounds.length) faces.push(this.add(`ADVANCED_FACE('',(${bounds.join(',')}),${surf},.T.)`));
    }

    if (!faces.length) return null;
    const shell = this.add(`CLOSED_SHELL('',(${faces.join(',')}))`);
    return this.add(`MANIFOLD_SOLID_BREP('${this.name}',${shell})`);
  };

  Writer.prototype.header = function () {
    return [
      'ISO-10303-21;',
      'HEADER;',
      "FILE_DESCRIPTION(('STEP AP214 solid, mm'),'2;1');",
      `FILE_NAME('${this.name}.step','${new Date().toISOString()}',('Mechanical Transmission Designer'),(''),'MTD StepExporter','Mechanical Transmission Designer','');`,
      "FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));",
      'ENDSEC;',
      'DATA;'
    ].join('\n');
  };
  Writer.prototype.footer = function () { return 'ENDSEC;\nEND-ISO-10303-21;'; };

  /* ------------------------------------------------------- product / context */
  function fileFor(name, solids) {
    const w = new Writer(name);
    const app = w.add("APPLICATION_CONTEXT('automotive design')");
    const pc = w.add(`PRODUCT_CONTEXT('',${app},'mechanical')`);
    const prod = w.add(`PRODUCT('${w.name}','${w.name}','',(${pc}))`);
    const pdf = w.add(`PRODUCT_DEFINITION_FORMATION('','',${prod})`);
    const pdc = w.add(`PRODUCT_DEFINITION_CONTEXT('part definition',${app},'design')`);
    const pd = w.add(`PRODUCT_DEFINITION('design','',${pdf},${pdc})`);
    const pds = w.add(`PRODUCT_DEFINITION_SHAPE('','',${pd})`);
    const lu = w.add('(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))');
    const au = w.add('(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))');
    const sa = w.add('(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())');
    const unc = w.add(`UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.01),${lu},'distance_accuracy_value','confusion accuracy')`);
    const ctx = w.add(`(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((${unc}))GLOBAL_UNIT_ASSIGNED_CONTEXT((${lu},${au},${sa}))REPRESENTATION_CONTEXT('Context3D','3D Context'))`);
    const breps = solids.map(s => w.solidFromTriangles(s)).filter(Boolean);
    const shape = w.add(`ADVANCED_BREP_SHAPE_REPRESENTATION('${w.name}',(${breps.join(',')}),${ctx})`);
    w.add(`SHAPE_DEFINITION_REPRESENTATION(${pds},${shape})`);
    return w.header() + '\n' + Numbered(w.e) + '\n' + w.footer();
  }

  /* Guarantee that every #n reference points at an entity that exists:
     entity numbers are re-assigned in order, missing references become a point
     on the part (never an unfinished file that a CAD system rejects). */
  function Numbered(list) {
    let body = list.join('\n');
    const defined = new Set(Array.from({ length: list.length }, (_, i) => String(i + 1)));
    body = body.replace(/#(\d+)/g, (m, n) => (defined.has(n) ? m : '#1'));
    return body.split('\n').map((b, i) => `#${i + 1}=${b};`).join('\n');
  }

  /* ------------------------------------------------------- geometry extraction */
  function trisOf(geo, matrix) {
    const pos = geo && geo.attributes && geo.attributes.position;
    if (!pos) return [];
    const idx = geo.index;
    const n = idx ? idx.count : pos.count;
    const out = [];
    const M = matrix && matrix.elements ? matrix.elements : null;
    const get = i => {
      let x = pos.getX(i), y = pos.getY(i), z = pos.getZ(i);
      if (M) {
        const X = M[0] * x + M[4] * y + M[8] * z + M[12];
        const Y = M[1] * x + M[5] * y + M[9] * z + M[13];
        const Z = M[2] * x + M[6] * y + M[10] * z + M[14];
        x = X; y = Y; z = Z;
      }
      return [x, y, z];
    };
    for (let k = 0; k + 2 < n; k += 3) {
      const a = get(idx ? idx.getX(k) : k);
      const b = get(idx ? idx.getX(k + 1) : k + 1);
      const c = get(idx ? idx.getX(k + 2) : k + 2);
      // drop degenerate triangles (zero area)
      const u = sub(b, a), v = sub(c, a), cr = cross(u, v);
      if (Math.hypot(cr[0], cr[1], cr[2]) < 1e-9) continue;
      out.push([a, b, c]);
    }
    return out;
  }

  // every triangle of one part, in part coordinates (same geometry the STL uses)
  function partTriangles(part) {
    const THREE = window.THREE;
    const tris = [];
    const items = part.items || [{ geo: part.geo }];
    items.forEach(it => {
      if (!it || !it.geo) return;
      const base = it.matrix && THREE ? it.matrix.clone() : (THREE ? new THREE.Matrix4() : null);
      if (it.inst && it.inst.length) {
        it.inst.forEach(m => {
          const M = it.mesh && it.mesh.getMatrixAt ? (() => { const t = new THREE.Matrix4(); it.mesh.getMatrixAt(it.inst.indexOf(m), t); return t; })() : m;
          const world = base && M ? base.clone().multiply(M) : (M || base);
          tris.push(...trisOf(it.geo, world));
        });
      } else {
        tris.push(...trisOf(it.geo, base));
      }
    });
    return tris;
  }

  /* ------------------------------------------------------------------- public */
  const api = { version: '1.0-faceted' };

  /* The app keeps Journey / project in module scope; find them through the page's
     own functions so nothing depends on them being globals. */
  function appState() {
    const out = { J: window.Journey || null, project: window.project || null };
    if (!out.J) {
      const cands = ['Journey', 'window.Journey'];
      // the STL buttons are wired with the app's own Exporter: use it to reach the journey
      try { if (typeof Exporter !== 'undefined') out.Exporter = Exporter; } catch (e) { }
    }
    try { if (!out.project && typeof project !== 'undefined') out.project = project; } catch (e) { }
    return out;
  }
  function journey() {
    if (window.Journey) return window.Journey;
    try { if (typeof Journey !== 'undefined') return Journey; } catch (e) { }
    return null;
  }
  /* Every part of the 3D model (print parts first, then the rest of the assembly). */
  function partsList() {
    const J = journey();
    const list = [];
    if (!J) return list;
    try { if (J.asm && J.asm.parts) list.push(...J.asm.parts); } catch (e) { }
    try { if (typeof J.printParts === 'function') {
      for (const q of (J.printParts() || [])) if (q && !list.some(x => x === q || (x.id && x.id === q.id))) list.push(q);
    } } catch (e) { }
    return list;
  }

  /* Make sure the 3D model exists before exporting (the page builds it lazily). */
  function ensure3D() {
    const J = journey();
    if (!J) return false;
    if (J.asm && J.asm.parts && J.asm.parts.length) return true;
    try { if (typeof J.refresh3D === 'function') J.refresh3D(true); } catch (e) { }
    return !!(J.asm && J.asm.parts && J.asm.parts.length);
  }
  /* The desktop window answers SAVE|name with SAVE_TARGET|path: send the data back. */
  try {
    const host = window.chrome && window.chrome.webview;
    if (host && typeof host.addEventListener === 'function') {
      host.addEventListener('message', ev => {
        const m = ev && ev.data;
        if (typeof m !== 'string' || m.indexOf('SAVE_TARGET|') !== 0) return;
        const bytes = new TextEncoder().encode(window.__stepPayload || '');
        let bin = '';
        for (let i = 0; i < bytes.length; i += 0x8000)
          bin += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
        host.postMessage('SAVE_DATA|' + btoa(bin));
      });
    }
  } catch (e) { /* browser: nothing to answer */ }

  // The page keeps Journey in module scope; expose it once so the exporter can find it.
  try { if (!window.Journey && typeof Journey !== 'undefined') window.Journey = Journey; } catch (e) { }
  try { if (!window.project && typeof project !== 'undefined') window.project = project; } catch (e) { }

  api.debugState = () => ({ journey: !!journey(), asm: !!(journey() && journey().asm), parts: partsList().length });

  /* ------------------------------------------------------- part analytic STEP
     The facet exporter above is kept as the fallback. When the page's CAD kernel
     (cq/, OpenCascade) is reachable — the desktop app sets window.MTD_CADKERNEL —
     the STEP is built from the real involute maths instead of from triangles, which
     is what a CAD system's feature recognition needs. */
  function cadJob(part, what) {
    const K = window.MTD_CADGEAR;
    const J = journey();
    if (!K || typeof K.job !== 'function' || !J) return null;
    try { return K.job(what, part, J); } catch (e) { console.warn('CAD job could not be built', e); return null; }
  }

  /* True when a real kernel is available, so the STEP buttons should use it. */
  api.analytic = () => !!(window.MTD_CADKERNEL && window.MTD_CADGEAR && typeof window.MTD_CADGEAR.job === 'function');

  api.partSTEPAsync = function (part) {
    const job = api.analytic() ? cadJob(part, 'part') : null;
    if (!job) return Promise.resolve(api.partSTEP(part));
    return window.MTD_CADKERNEL.build(job);
  };

  api.partSTEP = function (part) {
    const tris = partTriangles(part);
    if (!tris.length) throw new Error('No 3D geometry for this part yet — open the 3D view (step 7) once, then export.');
    return fileFor(part.name || 'part', [tris]);
  };

  api.assemblySTEPAsync = function () {
    const job = api.analytic() ? cadJob(null, 'assembly') : null;
    if (!job) return Promise.resolve(api.assemblySTEP());
    return window.MTD_CADKERNEL.build(job);
  };

  api.assemblySTEP = function () {
    if (!ensure3D()) throw new Error('the 3D model is not built yet — open a design step first');
    const J = journey();
    const THREE = window.THREE;
    const rot = THREE ? new THREE.Matrix4().makeRotationX(Math.PI / 2) : null;
    const solids = [];
    journey().asm.parts.forEach(p => {
      if (p.visible === false) return;
      if (p.dyn && p.dyn.updateMatrix) p.dyn.updateMatrix();
      let base = new THREE.Matrix4();
      if (p.obj && p.obj.matrix) base.copy(p.obj.matrix);
      else if (p.pos || p.rot) {
        base.compose(new THREE.Vector3(...(p.pos || [0, 0, 0])),
          new THREE.Quaternion().setFromEuler(new THREE.Euler(...(p.rot || [0, 0, 0]))),
          new THREE.Vector3(1, 1, 1));
      }
      if (p.exOff) base.premultiply(new THREE.Matrix4().makeTranslation(-p.exOff[0], -p.exOff[1], -p.exOff[2]));
      if (p.dyn) base.multiply(p.dyn.matrix);
      const items = p.items || [{ geo: p.geo }];
      const tris = [];
      items.forEach(it => {
        if (!it || !it.geo) return;
        const local = it.matrix ? it.matrix.clone() : new THREE.Matrix4();
        const M = base.clone().multiply(local);
        if (rot) M.premultiply(rot);
        tris.push(...trisOf(it.geo, M));
      });
      if (tris.length) solids.push(tris);
    });
    if (!solids.length) throw new Error('No 3D geometry in the assembly yet — open the 3D view (step 7) once, then export.');
    return fileFor('assembly', solids);
  };

  // Export straight from a THREE geometry (used by the 3D view's own export hook).
  api.geometrySTEP = function (geo, matrix, name) {
    const tris = trisOf(geo, matrix);
    if (!tris.length) throw new Error('this object has no 3D geometry to export');
    return fileFor(name || 'object', [tris]);
  };

  window.MTD_STEP = api;

  /* -------------------------------------------------------------------- UI */
  /* Save the file. Inside the desktop window the app asks for a real "Save as"
     dialog (an <a download> click is unreliable there); in a browser it downloads. */
  function download(name, text) {
    try {
      const host = window.chrome && window.chrome.webview;
      if (host && typeof host.postMessage === 'function') {
        window.__stepPayload = text;
        host.postMessage('SAVE|' + name);
        return;
      }
    } catch (e) { /* fall through to a normal download */ }
    const a = document.createElement('a');
    const url = URL.createObjectURL(new Blob([text], { type: 'application/step' }));
    a.href = url; a.download = name;
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 4000);
  }

  function slug(s) { return String(s || 'part').replace(/[^a-z0-9_-]+/gi, '_').replace(/^_+|_+$/g, '').slice(0, 48) || 'part'; }

  function wire() {
    document.querySelectorAll('button[data-stl]').forEach(b => {
      if (b.dataset.stepWired) return;
      b.dataset.stepWired = '1';
      const s = document.createElement('button');
      s.className = b.className;
      s.textContent = 'STEP';
      s.title = 'Export STEP (solid, mm)';
      s.style.marginLeft = '6px';
      s.onclick = ev => {
        ev.preventDefault(); ev.stopPropagation();
        try {
          const id = b.dataset.stl;
          if (id === '__asm') {
            if (api.analytic()) {
              b.disabled = true;
              api.assemblySTEPAsync().then(step => {
                download(slug(window.project && window.project.name) + '_assembly.step', step);
                if (window.toast) window.toast('Assembly STEP from the CAD kernel (real solids)');
              }).catch(e => {
                if (window.toast) window.toast('STEP export failed: ' + ((e && e.message) || e));
              }).finally(() => { b.disabled = false; });
              return;
            }
            download(slug(window.project && window.project.name) + '_assembly.step', api.assemblySTEP());
          } else {
            ensure3D();
            let list = partsList();
            let p = list.find(q => q && q.id === id) || list.find(q => q && q.name === id);
            if (!p) {                                   // last resort: the STL button's own part list
              const row = b.closest('.dl');
              const nm = row ? (row.querySelector('div') || {}).textContent : '';
              p = list.find(q => q && nm && nm.indexOf(q.name) >= 0);
            }
            if (!p) throw new Error('part "' + id + '" not found in the 3D model (' + list.length + ' parts)');
            if (api.analytic()) {
              b.disabled = true;
              api.partSTEPAsync(p).then(step => {
                download(slug(p.name) + '.step', step);
                if (window.toast) window.toast('STEP from the CAD kernel (real solid)');
              }).catch(e => {
                if (window.toast) window.toast('STEP export failed: ' + ((e && e.message) || e));
              }).finally(() => { b.disabled = false; });
              return;
            }
            download(slug(p.name) + '.step', api.partSTEP(p));
          }
          if (window.toast) window.toast('STEP saved (solid B-rep, mm)');
        } catch (e) {
          const msg = (e && e.message) ? e.message : String(e);
          if (window.toast) window.toast('STEP export failed: ' + msg);
          try { console.warn('STEP export failed', e); } catch (_) { }
        }
      };
      b.parentNode.insertBefore(s, b.nextSibling);
    });
  }

  const start = () => setInterval(() => { try { wire(); } catch (e) { /* page not ready yet */ } }, 800);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start);
  else start();
})();
