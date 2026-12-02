// Golden files for the native port: runs the ORIGINAL v2 page (headless Edge) and writes, per mechanism,
//   out/<mech>.json = { S: the builder state, parts: [...summary], asmJob: kernel job for the assembly,
//                       partJobs: {name: kernel job spec in the part's own frame} }
// Usage: node extract.js [mech ...]      (default: all eight gear mechanisms)
const fs = require('fs'), path = require('path');
const { open } = require('./probe');
const MECHS = process.argv.slice(2).length ? process.argv.slice(2) : ['spur', 'helical', 'bevel', 'worm', 'compound', 'planetary', 'cycloidal', 'harmonic'];

(async () => {
  const { b, p, errs } = await open();
  fs.mkdirSync(path.join(__dirname, 'out'), { recursive: true });
  for (const mech of MECHS) {
    const g = await p.evaluate((mech) => {
      const J = window.Journey, K = window.MTD_CADKERNEL;
      J.viewMech = mech;
      const S = J.spec(mech);
      J.asm = J.build(mech, true);
      const plain = (o, d = 0) => {               // JSON-safe copy of S (no geometry, no functions)
        if (o == null || typeof o !== 'object') return typeof o === 'function' ? undefined : o;
        if (d > 6) return undefined;
        if (Array.isArray(o)) return o.map(x => plain(x, d + 1));
        if (o.isBufferGeometry || o.isObject3D) return undefined;
        const r = {}; for (const k of Object.keys(o)) { const v = plain(o[k], d + 1); if (v !== undefined) r[k] = v; } return r;
      };
      const parts = (J.asm ? J.asm.parts : []).map(q => ({
        name: q.name, role: q.role, kind: q.kind, cat: q.cat, toothed: !!q.toothed, printable: !!q.printable,
        bought: !!q.bought, std: q.std, pos: q.pos, rot: q.rot, group: q.group,
        verts: (q.items || [{ geo: q.geo }]).reduce((n, it) => n + (it.geo ? it.geo.attributes.position.count : 0), 0),
        bbox: (() => { const gg = q.geo; if (!gg) return null; gg.computeBoundingBox(); const bb = gg.boundingBox; return [bb.min.x, bb.min.y, bb.min.z, bb.max.x, bb.max.y, bb.max.z]; })(),
      }));
      let asmJob = null, partJobs = {};
      try { asmJob = K.job('assembly', null, J); } catch (e) { asmJob = { error: String(e) }; }
      for (const q of (J.asm ? J.asm.parts : [])) { try { const j = K.job('part', q, J); partJobs[q.name] = j ? j.parts[0] : null; } catch (e) { partJobs[q.name] = { error: String(e) }; } }
      return { mech, S: plain(S), parts, asmJob, partJobs, plan: plain(S && S.plan) };
    }, mech);
    fs.writeFileSync(path.join(__dirname, 'out', mech + '.json'), JSON.stringify(g));
    console.log(mech, 'parts', g.parts.length, 'asmJob parts', g.asmJob && g.asmJob.parts ? g.asmJob.parts.length : g.asmJob);
  }
  if (errs.length) console.error('page errors:', errs.slice(0, 5));
  await b.close();
})();
