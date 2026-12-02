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
})();
