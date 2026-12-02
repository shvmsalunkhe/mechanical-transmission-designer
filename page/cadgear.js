/* =====================================================================================
   CAD GEAR SOLIDS — real involute STEP from OpenCascade (CadQuery)
   -------------------------------------------------------------------------------------
   Additive module for Mechanical Transmission Designer. The page is not modified:
   this only adds a "Real STEP (OpenCascade)" button to the Gear pair and Rack &
   pinion cards and answers the desktop window's CADBUILD request.

   Why: the STL/STEP route from the 3D view starts from a triangle mesh. This one
   starts from the tooth mathematics the page already uses (involuteToothPts: same
   module, teeth, pressure angle, backlash) and builds the solid in a CAD kernel —
   spline flanks, circular tip and root arcs, extruded, optional bore and keyway —
   so the STEP is the parent file, not a conversion of a mesh.

   Where the work happens:
     • desktop app  -> HtmlAppHost runs `cq/step_service.py` with this app's Python
                       (CADBUILD → CADTARGET → CADDATA, same pattern as SAVE)
     • browser      -> the page asks for the gear parameters (no kernel available)
   ===================================================================================== */
(function () {
  'use strict';
  if (window.MTD_CADGEAR) return;

  const host = window.chrome && window.chrome.webview;

  function num(id, dflt) {
    const el = document.getElementById(id);
    const v = el ? Number(el.value) : NaN;
    return Number.isFinite(v) ? v : dflt;
  }
  function txt(id) { const el = document.getElementById(id); return el ? String(el.value) : ''; }

  /* ------------------------------------------------------------------ payloads */
  /* Gear pair card: the same inputs the profile data and SolidWorks cards read. */
  function gearPairJob() {
    const fam = txt('family') || 'spur';
    if (fam !== 'spur' && fam !== 'helical') {
      throw new Error('real gear solids are built for spur pairs; ' + fam +
        ' needs a different kernel path — use the STL/STEP buttons in the 3D view');
    }
    const m = num('m', 1), z1 = Math.round(num('z1', 20)), z2 = Math.round(num('z2', 40));
    const pa = num('pa', 20), face = num('face', 8), back = num('backlash', 0.15);
    const shaft1 = num('shaftDia1', 5), shaft2 = num('shaftDia2', 5);
    const clear = num('boreClearance', 0.2);
    const hexBore = (txt('boreType') || 'hex') === 'hex';
    // Hex bore: the STEP carries a round bore at the across-corners size, so the
    // printed hex socket still fits the hex shaft it was designed for.
    const bore1 = hexBore ? (shaft1 + clear) / Math.cos(Math.PI / 6) : shaft1 + clear;
    const bore2 = hexBore ? (shaft2 + clear) / Math.cos(Math.PI / 6) : shaft2 + clear;
    const notes = [];
    if (hexBore) notes.push('hex bore modelled round at across-corners ' +
      bore1.toFixed(2) + ' / ' + bore2.toFixed(2) + ' mm (hex socket is in the printed part)');
    if (fam === 'helical') notes.push('helical pair modelled as the transverse spur equivalent (β ' +
      num('beta', 20) + '°)');
    return {
      what: 'pair', name: 'gear_pair_m' + m + '_z' + z1 + 'x' + z2,
      m: m, z1: z1, z2: z2, pa: pa, face: face, back: back,
      bore1: bore1, bore2: bore2, keyway: 0, flankPts: 14, notes: notes,
      source: 'Gear pair card',
    };
  }

  /* Rack & pinion card: the pinion is the same involute, built the same way. */
  function rackPinionJob() {
    const m = num('m', 1.5), z = Math.round(num('z', 20));
    return {
      what: 'gear1', name: 'pinion_m' + m + '_z' + z,
      m: m, z1: z, z2: z, pa: 20, face: num('b', 10), back: num('bl', 0.1),
      bore1: 0, bore2: 0, keyway: 0, flankPts: 14,
      notes: ['pinion only — the rack is a linear cutter and is not built here yet'],
      source: 'Rack & pinion card',
    };
  }

  /* --------------------------------------------------------------- the buttons */
  function cardOf(el) {
    const c = el.closest ? el.closest('.card') : null;
    return c;
  }
  function addButton(anchorBtn, label, title, makeJob) {
    if (!anchorBtn || anchorBtn.dataset.cadgearWired) return;
    anchorBtn.dataset.cadgearWired = '1';
    const b = document.createElement('button');
    b.className = anchorBtn.className || 'btn small';
    b.textContent = label;
    b.title = title;
    b.style.marginLeft = '6px';
    b.onclick = ev => {
      ev.preventDefault(); ev.stopPropagation();
      run(makeJob, b);
    };
    anchorBtn.parentNode.insertBefore(b, anchorBtn.nextSibling);
  }

  function findAnchor(card, needles) {
    if (!card) return null;
    const btns = Array.from(card.querySelectorAll('button'));
    return btns.find(b => needles.some(n => (b.textContent || '').indexOf(n) >= 0)) || null;
  }

  function wire() {
    // Gear pair card: a card of its own in the gear tab's results, next to the 3D drawing.
    const gb = document.getElementById('cadGearBuild');
    if (gb && !gb.dataset.cadgearWired) {
      gb.dataset.cadgearWired = '1';
      gb.onclick = ev => { ev.preventDefault(); run(gearPairJob, gb); };
    }
    const go = document.getElementById('cadGearOne');
    if (go && !go.dataset.cadgearWired) {
      go.dataset.cadgearWired = '1';
      go.onclick = ev => {
        ev.preventDefault();
        run(() => { const j = gearPairJob(); j.what = 'gear1'; j.name = 'gear1_' + j.name; return j; }, go);
      };
    }
    // Rack & pinion card: the pinion.
    const rackSW = document.getElementById('rack-swcard');
    if (rackSW) {
      const anchor = findAnchor(rackSW, ['SolidWorks', 'Save', 'Export']) ||
        rackSW.querySelector('button');
      if (anchor) addButton(anchor, 'Real STEP (OpenCascade)',
        'Build the pinion in a CAD kernel and save a real STEP', rackPinionJob);
    }
  }

  /* ------------------------------------------------------------------ the run */
  let pending = null;   // { job, button }

  function status(msg) {
    if (window.toast) { try { window.toast(msg); } catch (e) { } }
    const note = document.getElementById('cadGearNote');
    if (note) note.textContent = msg;
    try { console.log('[cadgear] ' + msg); } catch (e) { }
  }

  function run(makeJob, button) {
    let job;
    try { job = makeJob(); } catch (e) { status('Real STEP: ' + e.message); return; }
    const label = button ? button.textContent : 'Real STEP (OpenCascade)';
    if (button) { button.disabled = true; button.textContent = 'Building…'; }
    setTimeout(() => { if (pending && pending.button === button) reset(); }, 300000);
    pending = { job: job, button: button, label: label };
    if (window.MTD_CADGEAR) window.MTD_CADGEAR.lastJob = job;
    if (host && typeof host.postMessage === 'function') {
      status('Building the ' + (job.what === 'pair' ? 'gear pair' : 'pinion') +
        ' in OpenCascade — a few seconds…');
      try { host.postMessage('CADBUILD|' + JSON.stringify(job)); }
      catch (e) { status('could not reach the desktop kernel: ' + e.message); reset(); }
      return;
    }
    // Browser: no CAD kernel here — show exactly what the desktop app would build.
    const lines = Object.keys(job).filter(k => k !== 'notes')
      .map(k => '  ' + k + ': ' + job[k]).join('\n');
    status('OpenCascade runs in the desktop app. Job this button sends:\n' + lines +
      (job.notes && job.notes.length ? '\n  notes: ' + job.notes.join('; ') : ''));
    pending = null;
  }

  /* Desktop answers: CADTARGET|path (a place has been chosen; the STEP is handed over
     with CADSAVE|base64), CADFAIL|message, or CADINFO|text. */
  if (host && typeof host.addEventListener === 'function') {
    host.addEventListener('message', ev => {
      const m = ev && ev.data;
      if (typeof m !== 'string') return;
      if (m.indexOf('CADINFO|') === 0) { status(m.slice(8)); return; }
      if (m.indexOf('CADFAIL|') === 0) {
        status('Real STEP failed: ' + m.slice(8));
        reset();
        return;
      }
      if (m.indexOf('CADTARGET|') === 0) {
        // The desktop has the place to write to; now it builds the job it kept.
        if (pending) { pending.target = m.slice(10); status('Building the gear in OpenCascade…'); }
      }
    });
  }

  function reset() {
    if (pending && pending.button) {
      pending.button.disabled = false;
      pending.button.textContent = pending.label || 'Real STEP (OpenCascade)';
    }
    pending = null;
  }

  /* Called by the page/desktop when the kernel has finished: hand the file over. */
  window.MTD_CADGEAR = {
    version: '1.0-opencascade',
    gearPairJob: gearPairJob,
    rackPinionJob: rackPinionJob,
    deliver: function (b64, report) {      try {
        const bin = atob(b64 || '');
        const bytes = new Uint8Array(bin.length);
        for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
        const blob = new Blob([bytes], { type: 'application/step' });
        const name = (pending && pending.job && pending.job.name ? pending.job.name : 'gear') + '.step';
        const a = document.createElement('a');
        a.href = URL.createObjectURL(blob);
        a.download = name;
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(a.href), 4000);
        const r = report || {};
        status('Real STEP saved: ' + name + ' — ' + (r.solids || 0) + ' solid(s), ' +
          (r.faces || 0) + ' faces, ' + (r.valid ? 'valid' : 'INVALID') +
          (r.centreDistance ? ', centre distance ' + Number(r.centreDistance).toFixed(3) + ' mm' : '') +
          (r.volume ? ', volume ' + Number(r.volume).toLocaleString() + ' mm³' : ''));
      } catch (e) {
        status('could not hand over the STEP: ' + e.message);
      }
      pending = null;
    },
    debug: () => ({ host: !!host, gearCard: !!document.getElementById('cadGearBuild'),
                    gearOne: !!document.getElementById('cadGearOne'),
                    rackSW: !!document.getElementById('rack-swcard') }),
  };

  const start = () => setInterval(() => { try { wire(); } catch (e) { } }, 800);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start);
  else start();
})();
