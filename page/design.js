/* =====================================================================================
   DESIGN PATCHES — additive (2026-12, R7)
   -------------------------------------------------------------------------------------
   1. Worm: editing the diameter factor q never re-runs the ratio solver, so the wheel's
      tooth count and the number of starts (the ratio) stay as they are. q only changes
      the worm's size and the centre distance.
   2. Worm: one manufacturable radius rule. The worm is always a printed sleeve on the
      through input shaft, with a D-bore; its root wall over that bore must be at least
      max(1.6 mm, 1.2·m). When q is too small for that, q is raised to the smallest value
      that fits (the ratio is untouched) and the design notes say so.
   3. Bevel: "Bevel back thickness" field next to the shaft angle (default 1.5·m, ≥ 2 mm;
      0 = teeth only, as before).
   4. "Design driven by": target ratio (the other tooth count adjusts) or the tooth
      counts (the ratio follows). The worm's z1 box is its number of starts.
   ===================================================================================== */
(function () {
  'use strict';
  const J = window.Journey;
  if (!J || J.__r7) return;
  J.__r7 = true;
  const $ = id => document.getElementById(id);

  /* 1 — q is a size parameter, not a ratio parameter */
  const trackEdit = J.trackEdit;
  if (typeof trackEdit === 'function') J.trackEdit = function (e) {
    const had = this._reapply;
    const out = trackEdit.apply(this, arguments);
    try {
      const id = e && e.target && e.target.id, mech = this.viewMech || this.mech();
      if (mech === 'worm' && id === 'q') this._reapply = had;     // no re-solve of z2 / starts
    } catch (x) { }
    return out;
  };

  /* 2 — the smallest q that leaves a printable root wall over the worm's D-bore */
  const qMinFor = (m, boreD) => {
    const wMin = Math.max(1.6, 1.2 * m);
    return Math.ceil((2 * (boreD / 2 + wMin) + 2.5 * m) / m - 1e-9);
  };
  window.MTD_WORM_QMIN = qMinFor;
  const spec = J.spec;
  if (typeof spec === 'function') J.spec = function (mech) {
    const S = spec.apply(this, arguments);
    try {
      if (S && S.builder === 'worm' && S.g && S.B1) {
        const m = S.g.m, boreD = S.B1[1] + Math.max(.2, S.clr || 0), qMin = qMinFor(m, boreD);
        if (S.g.q < qMin) {
          const from = S.g.q;
          S.g.q = qMin; S.g.d1 = qMin * m; S.g.cd = (S.g.d1 + m * S.g.z2) / 2; S.g.qRaised = [from, qMin];
          const el = $('q');
          if (el && Number(el.value) !== qMin) {
            el.value = String(qMin);
            try { if (typeof toast === 'function') toast(`Worm q raised from ${from} to ${qMin}: the printed worm needs a root wall over its Ø${boreD.toFixed(1)} bore (ratio unchanged)`); } catch (x) { }
          }
        }
      }
    } catch (x) { }
    return S;
  };

  /* 3 — bevel back thickness field (shown with the shaft angle, i.e. for bevel pairs) */
  function addBevelField() {
    const box = $('bevelBox');
    if (!box || $('bevelBack')) return;
    const f = document.createElement('div');
    f.className = 'field'; f.id = 'bevelBackBox'; f.style.display = box.style.display;
    let v = '';
    try { v = localStorage.getItem('mtd.bevelBack') || ''; } catch (x) { }
    f.innerHTML = '<label for="bevelBack">Bevel back thickness (mm; solid body behind the teeth, 0 = teeth only, empty = 1.5·m)</label>' +
      '<input id="bevelBack" type="number" min="0" max="60" step="0.5" placeholder="auto">';
    f.querySelector('input').value = v;
    box.after(f);
    new MutationObserver(() => { f.style.display = box.style.display; }).observe(box, { attributes: true, attributeFilter: ['style'] });
    $('bevelBack').addEventListener('input', e => {
      try { localStorage.setItem('mtd.bevelBack', e.target.value); } catch (x) { }
      try { if (J.refresh3D) J.refresh3D(true); } catch (x) { }
    });
  }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', addBevelField); else addBevelField();

  /* 4 — design from the ratio OR from the tooth counts ("Design driven by")
     ratio: the target is held; typing one tooth count adjusts the other one.
     teeth: every typed tooth count is kept; the target follows what the teeth give. */
  const TEETH = {
    spur: ['z1', 'z2'], helical: ['z1', 'z2'], bevel: ['z1', 'z2'], worm: ['starts', 'z2'],
    compound: ['stages', 'a0', 'b0', 'a1', 'b1', 'a2', 'b2', 'a3', 'b3'], planetary: ['sunZ', 'ringZ'],
    cycloidal: ['cyN', 'cyLobes'], harmonic: ['fs', 'cs'], timing: ['timing-z1', 'timing-z2'],
    chain: ['chain-z1', 'chain-z2'], vbelt: ['vbelt-d1', 'vbelt-d2'], capstan: ['capstan-D', 'capstan-D2']
  };
  const RATIO_INPUTS = ['targetRatio', 'rp-ratio', 'rq-ratio'];
  const current = () => J.viewMech || J.mech();
  const driveOf = mech => (J.J.drive && J.J.drive[mech]) || 'ratio';
  const markDrive = (mech, v) => { J.J.drive = J.J.drive || {}; J.J.drive[mech] = v; };
  const release = (mech, keep) => { const o = J.ovr(mech); (TEETH[mech] || []).forEach(k => { if (k !== keep) delete o[k]; }); };
  const val = id => Number($(id) && $(id).value);

  /* keep the tooth counts as they are and make their ratio the target */
  function adopt(mech) {
    J.calcTab();
    const o = J.ovr(mech);
    if (mech === 'compound') o.stages = String(val('stages'));
    else (RATIO_FIELDS[mech] || []).forEach(id => { if (id !== 'hm' && $(id)) o[id] = $(id).value; });
    const r = J.actualRatio(mech);
    if (!(Number.isFinite(r) && r > 0)) return;
    J.J.req.ratio = r;
    J.J.reqM = J.J.reqM || {};
    (J.J.reqM[mech] = J.J.reqM[mech] || {}).ratio = r;
    setVal('targetRatio', fu(r, 3), true);
  }
  function setDrive(mech, v) {
    markDrive(mech, v);
    if (v === 'teeth') adopt(mech); else release(mech);
    J.applyReq(true);
    J.recompute('design driven by ' + v);
  }
  window.MTD_DRIVE = { of: driveOf, set: setDrive, fields: TEETH };

  /* compound: remember each stage's ratio before a field is edited */
  const stageRatio = {};
  document.addEventListener('focusin', e => {
    const m = /^[ab]([0-3])$/.exec(e.target && e.target.id || '');
    if (m && val('a' + m[1]) > 0) stageRatio[m[1]] = val('b' + m[1]) / val('a' + m[1]);
  }, true);

  const track4 = J.trackEdit;
  J.trackEdit = function (e) {
    const out = track4.apply(this, arguments);
    try {
      if (!e || !e.isTrusted) return out;
      const id = e.target && e.target.id, mech = current(), list = TEETH[mech];
      if (!list) return out;
      if (RATIO_INPUTS.includes(id)) { markDrive(mech, 'ratio'); release(mech); this._adopt = null; return out; }
      if (!list.includes(id)) return out;
      const v = Number(e.target.value);
      if (!(v > 0)) return out;
      /* counts that only exist as a pair */
      if (id === 'cyN') setVal('cyLobes', v - 1, true);
      if (id === 'cyLobes') setVal('cyN', v + 1, true);
      if (id === 'fs') setVal('cs', v + 2, true);
      if (id === 'cs') setVal('fs', v - 2, true);
      this._reapply = true;
      if (driveOf(mech) === 'teeth') this._adopt = mech;
      else if (mech !== 'compound') release(mech, id);      /* the OTHER count is free to hold the ratio */
      else {
        const m = /^([ab])([0-3])$/.exec(id);
        if (m && stageRatio[m[2]] > 0) {
          if (m[1] === 'a') setVal('b' + m[2], Math.max(6, Math.round(v * stageRatio[m[2]])), true);
          else setVal('a' + m[2], Math.max(8, Math.round(v / stageRatio[m[2]])), true);
        }
      }
    } catch (x) { mtdLog(x); }
    return out;
  };

  const after4 = J.afterEdit;
  J.afterEdit = function (target) {
    if (this._adopt) { const mech = this._adopt; this._adopt = null; try { adopt(mech); } catch (x) { mtdLog(x); } }
    return after4.apply(this, arguments);
  };

  const restore4 = J.restoreAuto;
  J.restoreAuto = function (mech, id) { markDrive(mech || this.mech(), 'ratio'); return restore4.apply(this, arguments); };

  const panel4 = J.renderRatioPanel;
  J.renderRatioPanel = function () {
    const out = panel4.apply(this, arguments);
    try {
      const host = $('ratioBody'), mech = this.mech();
      if (!host || !TEETH[mech] || !this.ratioState(mech)) return out;
      const d = driveOf(mech), what = mech === 'vbelt' || mech === 'capstan' ? 'diameters' : 'tooth counts';
      const row = document.createElement('div');
      row.className = 'chk'; row.id = 'driveRow'; row.style.marginBottom = '8px'; row.style.flexWrap = 'wrap';
      row.innerHTML = '<b>Design driven by</b>' +
        '<label><input type="radio" name="drive" id="drive-ratio"' + (d === 'ratio' ? ' checked' : '') + '> Target ratio (the other value adjusts to hold it)</label>' +
        '<label><input type="radio" name="drive" id="drive-teeth"' + (d === 'teeth' ? ' checked' : '') + '> My ' + what + ' (the ratio follows)</label>';
      host.prepend(row);
      $('drive-ratio').onchange = () => setDrive(mech, 'ratio');
      $('drive-teeth').onchange = () => setDrive(mech, 'teeth');
      fieldBox(mech);
      const s = this.ratioState(mech);
      if (s.status !== 'pass' && d === 'ratio' && Number.isFinite(s.actual) && s.actual > 0) {
        const b = document.createElement('button');
        b.type = 'button'; b.className = 'btn small'; b.id = 'rpAccept'; b.style.marginTop = '6px';
        b.textContent = 'Keep these ' + what + ': make ' + fu(s.actual, 3) + ' : 1 the target';
        b.onclick = () => setDrive(mech, 'teeth');
        const note = host.querySelector('.notice');
        if (note) { note.appendChild(document.createElement('br')); note.appendChild(b); } else row.after(b);
      }
    } catch (x) { mtdLog(x); }
    return out;
  };

  /* the same choice right beside the tooth fields, with the live ratio and the way out of a conflict */
  function fieldBox(mech) {
    document.querySelectorAll('#driveField').forEach(x => { if (x.dataset.mech !== mech) x.remove(); });
    const first = mech === 'worm' ? $('m') : $((TEETH[mech] || [])[0]);
    const field = first && first.closest('.field');
    const s = J.ratioState(mech);
    if (!field || !s) return;
    let box = $('driveField');
    if (!box) {
      box = document.createElement('div');
      box.className = 'field'; box.id = 'driveField'; box.dataset.mech = mech; box.style.gridColumn = '1 / -1';
      box.innerHTML = '<label for="driveSelect">Design driven by</label><select id="driveSelect"><option value="ratio">Target ratio (the other value adjusts to hold it)</option><option value="teeth">My tooth counts / sizes (the ratio follows)</option></select><div id="driveState" class="mini-note" style="margin-top:5px"></div>';
      field.before(box);
      box.querySelector('select').onchange = e => setDrive(mech, e.target.value);
    }
    box.querySelector('select').value = driveOf(mech);
    const st = box.querySelector('#driveState');
    const ok = s.status === 'pass';
    st.textContent = 'Ratio now ' + fu(s.actual, 3) + ' : 1, target ' + fu(s.target, 3) + ' : 1' + (ok ? '' : s.infeas ? ' — not buildable: ' + s.why.join('; ') : ' — off target');
    st.style.color = ok ? '' : '#ffb454';
    if (!ok && driveOf(mech) === 'ratio' && s.actual > 0) {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'btn small'; b.id = 'driveAccept'; b.style.marginLeft = '8px';
      b.textContent = 'Use ' + fu(s.actual, 3) + ' : 1';
      b.onclick = () => setDrive(mech, 'teeth');
      st.appendChild(b);
    }
  }

  /* a worm's "teeth" are its starts: show one z1 box for it, not a second box that does nothing */
  const famSync = window.syncGearFamilyFields;
  function wormFields() {
    const z1 = $('z1'), box = $('wormBox'), fam = $('family');
    if (!z1 || !box || !fam) return;
    const z1Field = z1.closest('.field'), worm = fam.value === 'worm';
    if (box.previousElementSibling !== z1Field) z1Field.after(box);
    const lab = box.querySelector('label');
    if (lab && lab.firstChild) lab.firstChild.textContent = 'Worm teeth z1 (number of starts, 1–4)';
    z1Field.style.display = worm ? 'none' : '';
    if (worm && Number(z1.value) < 6) z1.value = '20';
  }
  if (typeof famSync === 'function') window.syncGearFamilyFields = function () { const r = famSync.apply(this, arguments); wormFields(); return r; };
  wormFields();
})();
