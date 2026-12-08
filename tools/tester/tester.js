// Robot tester: uses the designer like a person (types into the fields, clicks the buttons) in a
// hidden Edge window, for every mechanism with a ratio, and checks rules that must always hold.
// No AI and no internet. Writes report.md next to this file.
//   node tester.js [rounds-per-mechanism=40] [seed=1]
const fs = require('fs'), path = require('path');
const { chromium } = require('playwright-core');

const ROUNDS = Number(process.argv[2]) || 40;
const SEED = Number(process.argv[3]) || 1;
const PAGE = 'file:///' + path.resolve(__dirname, '../../page/app.html').replace(/\\/g, '/').replace(/ /g, '%20');
const MECHS = ['spur', 'helical', 'bevel', 'worm', 'compound', 'planetary', 'cycloidal', 'harmonic', 'timing', 'chain', 'vbelt', 'capstan'];

// what a user might type: [lowest, highest] per field
const RANGE = {
  z1: [12, 60], z2: [20, 150], starts: [1, 4], stages: [1, 3], a0: [12, 24], b0: [30, 80], a1: [12, 24], b1: [30, 80],
  sunZ: [12, 40], ringZ: [48, 120], cyN: [8, 40], cyLobes: [7, 39], fs: [60, 200], cs: [62, 202],
  'timing-z1': [14, 40], 'timing-z2': [20, 100], 'chain-z1': [11, 30], 'chain-z2': [20, 80],
  'vbelt-d1': [40, 100], 'vbelt-d2': [60, 250], 'capstan-D': [8, 30], 'capstan-D2': [30, 150]
};

let seed = SEED;
const rnd = () => ((seed = (seed * 16807) % 2147483647) / 2147483647);
const pick = a => a[Math.floor(rnd() * a.length)];
const int = ([a, b]) => a + Math.floor(rnd() * (b - a + 1));

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const found = new Map();   // "mech | rule" -> { count, detail, steps }
  let actions = 0, checks = 0;

  for (const mech of MECHS) {
    const page = await browser.newPage({ viewport: { width: 1500, height: 950 } });
    let pageErrors = [];
    page.on('pageerror', e => pageErrors.push(String(e).slice(0, 200)));
    await page.goto(PAGE);
    await page.waitForFunction(() => window.Journey && window.MTD_DRIVE, null, { timeout: 60000 });
    await page.evaluate(() => localStorage.clear());
    await page.reload();
    await page.waitForFunction(() => window.Journey && window.MTD_DRIVE, null, { timeout: 60000 });
    await page.evaluate(m => { Journey.choose(m); Journey.go(2); Journey.applyReq(); Journey.go(3); }, mech);
    await page.waitForTimeout(400);
    const steps = [];
    const fail = (rule, detail) => {
      const key = mech + ' | ' + rule;
      const f = found.get(key);
      if (f) f.count++; else found.set(key, { count: 1, detail, steps: steps.slice(-5) });
    };

    for (let i = 0; i < ROUNDS; i++) {
      const fields = await page.evaluate(m => window.MTD_DRIVE.fields[m].filter(id => { const e = document.getElementById(id); return e && e.offsetParent && !e.disabled && !e.readOnly; }), mech);
      const roll = rnd();
      let typed = null;
      try {
        if (roll < 0.55 && fields.length) {
          const id = pick(fields), value = int(RANGE[id] || [12, 60]);
          const el = page.locator('#' + id);
          steps.push(`type ${value} into ${id}`);
          const isSelect = await el.evaluate(e => e.tagName === 'SELECT');
          if (isSelect) await el.selectOption(String(value)).catch(() => {}); else await el.fill(String(value), { timeout: 4000 });
          await el.press('Tab').catch(() => {});
          typed = isSelect ? null : { id, value };
        } else if (roll < 0.75) {
          const value = mech === 'worm' ? int([5, 80]) : mech === 'cycloidal' ? int([6, 60]) : mech === 'harmonic' ? int([30, 120]) : mech === 'planetary' ? int([3, 9]) : int([1, 12]);
          steps.push(`type target ratio ${value}`);
          await page.locator('#rp-ratio').fill(String(value), { timeout: 4000 });
          await page.locator('#rp-ratio').press('Tab');
        } else if (roll < 0.88) {
          const v = pick(['ratio', 'teeth']);
          steps.push(`choose "driven by ${v}"`);
          await page.locator('#driveSelect').selectOption(v, { timeout: 4000 });
        } else {
          const button = pick(['#driveAccept', '#rpRestore', '#solveRatio']);
          if (!(await page.locator(button).isVisible())) continue;
          steps.push(`click ${button}`);
          await page.locator(button).click({ timeout: 4000 });
        }
      } catch (e) {
        fail('a control could not be used', `${steps[steps.length - 1]}: ${String(e.message).split('\n')[0]}`);
        continue;
      }
      actions++;
      await page.waitForTimeout(450);

      const s = await page.evaluate(({ m, typed }) => {
        const r = Journey.ratioState(m);
        const panel = document.getElementById('panel') ? document.getElementById('panel').innerText : '';
        let build = '';
        try { Journey.build(m); } catch (e) { build = String(e.message || e); }
        return {
          drive: MTD_DRIVE.of(m), status: r.status, actual: r.actual, target: r.target, why: r.why, none: r.none, infeas: r.infeas,
          kept: typed ? (document.getElementById(typed.id) || {}).value : null,
          bad: (panel.match(/[^\n]{0,40}\b(NaN|undefined|Infinity)\b[^\n]{0,40}/) || [''])[0],
          wayOut: !!(document.getElementById('driveAccept') || document.getElementById('rpAccept')),
          driveUi: !!document.getElementById('driveSelect'), build,
          log: (window.MTD_LOG || []).splice(0).map(a => a.map(String).join(' ')).filter(x => /error/i.test(x)).slice(0, 2)
        };
      }, { m: mech, typed });
      checks++;
      if (typed && s.drive === 'ratio' && s.status !== 'pass') {
        // could the OTHER count have held the target with the typed one kept?
        const best = await page.evaluate(({ m, typed }) => {
          const ctx = Journey.ratioCtx(m); if (!ctx || m === 'compound') return null;
          const key = typed.id in ctx.fixed ? typed.id : null; if (!key) return null;
          const res = RatioSolver.solve(m, { ...ctx, fixed: { [key]: typed.value } });
          return res.best && res.best.feasible && Math.abs(res.best.err) <= Journey.ratioTol() ? res.best.label : null;
        }, { m: mech, typed });
        if (best) fail('the other value did not adjust to hold the target', `typed ${typed.id}=${typed.value}; "${best}" would meet ${(+s.target).toFixed(3)} but app shows ${(+s.actual).toFixed(3)}`);
      }

      const now = `target ${(+s.target).toFixed(3)}, actual ${(+s.actual).toFixed(3)}, ${s.status}, driven by ${s.drive}${s.why && s.why.length ? ', ' + s.why.join('; ') : ''}`;
      if (pageErrors.length) { fail('script error', pageErrors[0]); pageErrors = []; }
      if (s.log.length) fail('error in the app log', s.log[0]);
      if (s.build) fail('3D model failed to build', s.build);
      if (s.bad) fail('panel shows NaN / undefined', s.bad.trim());
      if (!s.driveUi) fail('"Design driven by" control missing', now);
      if (typed && Number(s.kept) !== typed.value) fail('a typed value was changed by the app', `${typed.id}: typed ${typed.value}, field now ${s.kept} (${now})`);
      if (!Number.isFinite(s.actual) || s.actual <= 0) fail('ratio is not a number', now);
      if (s.drive === 'teeth' && Math.abs(s.actual - s.target) / s.target > 0.001) fail('driven by teeth but the target did not follow', now);
      if (s.drive === 'ratio' && s.status !== 'pass' && !s.wayOut && !s.none) fail('ratio error with no way to clear it', now);
    }
    await page.close();
    console.log(`${mech}: done`);
  }
  await browser.close();

  const list = [...found.entries()].sort((a, b) => b[1].count - a[1].count);
  const lines = [`# Robot test report`, ``, `${new Date().toISOString().slice(0, 16)} UTC, seed ${SEED}, ${actions} actions, ${checks} checks, **${list.length} kinds of problem**.`, ``];
  for (const [key, f] of list) lines.push(`## ${key} (${f.count}×)`, f.detail, `Last steps: ${f.steps.join(' → ')}`, ``);
  if (!list.length) lines.push('No rule was broken.');
  fs.writeFileSync(path.join(__dirname, 'report.md'), lines.join('\n'));
  console.log(lines.slice(0, 3).join('\n'));
})();
