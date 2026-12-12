// "Human lens" tester: looks at the designer the way a person would, not only at rules.
// Free, local, no AI, no internet. Needs playwright-core (run-tester.ps1 -Human installs it).
//   node human.js [--baseline]
// Writes report-human.md. Screens are saved in shots\; the first run (or --baseline) stores them in
// baseline\, later runs report screens that changed.
const fs = require('fs'), path = require('path');
const { chromium } = require('playwright-core');

const PAGE = 'file:///' + path.resolve(__dirname, '../../page/app.html').replace(/\\/g, '/').replace(/ /g, '%20');
const MECHS = ['spur', 'helical', 'bevel', 'worm', 'compound', 'planetary', 'cycloidal', 'harmonic', 'timing', 'chain', 'vbelt', 'capstan'];
const VIEWPORTS = [{ name: '1440x900', width: 1440, height: 900 }, { name: '1100x700', width: 1100, height: 700 }];
const STEPS = [1, 2, 3, 4, 5, 6, 7, 8];
const UPDATE_BASELINE = process.argv.includes('--baseline');
const SHOTS = path.join(__dirname, 'shots'), BASE = path.join(__dirname, 'baseline');
fs.mkdirSync(SHOTS, { recursive: true }); fs.mkdirSync(BASE, { recursive: true });

// ---- findings, grouped so one cause is one line
const found = new Map();   // key -> { sev, title, count, examples:[] }
function add(sev, title, where, detail) {
  const key = sev + '|' + title + '|' + (detail || '').slice(0, 60);
  let f = found.get(key);
  if (!f) found.set(key, f = { sev, title, detail: detail || '', count: 0, examples: [] });
  f.count++;
  if (f.examples.length < 4 && !f.examples.includes(where)) f.examples.push(where);
}

// ---- what a person can see on one screen (runs inside the page)
function lens() {
  const out = [];
  const vis = e => {
    const r = e.getBoundingClientRect(), s = getComputedStyle(e);
    const d = e.closest('details:not([open])');          // folded away: not on screen
    if (d && !(e.closest('summary') && e.closest('summary').parentElement === d)) return false;
    return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none' && Number(s.opacity) > 0.05;
  };
  const sel = e => e.tagName.toLowerCase() + (e.id ? '#' + e.id : '') +
    (typeof e.className === 'string' && e.className.trim() ? '.' + e.className.trim().split(/\s+/).slice(0, 2).join('.') : '');
  const textOf = e => (e.innerText || e.textContent || e.value || e.getAttribute('aria-label') || e.title || '').replace(/\s+/g, ' ').trim().slice(0, 50);
  const scrollsX = e => { for (let p = e.parentElement; p; p = p.parentElement) { const o = getComputedStyle(p).overflowX; if ((o === 'auto' || o === 'scroll') && p.scrollWidth > p.clientWidth) return true; } return false; };

  if (document.documentElement.scrollWidth > innerWidth + 2)
    out.push(['major', 'page scrolls sideways', 'width ' + document.documentElement.scrollWidth + ' > window ' + innerWidth]);

  // a control scrolled out of its panel is not on screen, whatever its rectangle says
  const clippedAway = e => {
    const r = e.getBoundingClientRect();
    for (let p = e.parentElement; p && p !== document.body; p = p.parentElement) {
      const s = getComputedStyle(p);
      if (s.overflowX === 'visible' && s.overflowY === 'visible') continue;
      const c = p.getBoundingClientRect();
      const w = Math.min(r.right, c.right) - Math.max(r.left, c.left), h = Math.min(r.bottom, c.bottom) - Math.max(r.top, c.top);
      if (w <= 0 || h <= 0 || (w * h) / (r.width * r.height) < 0.6) return true;
    }
    return false;
  };
  const ctl = [...document.querySelectorAll('button,input,select,textarea,a[href],[role=button]')]
    .filter(e => e.type !== 'hidden' && vis(e) && !clippedAway(e));
  for (const e of ctl) {
    const r = e.getBoundingClientRect();
    if ((r.right > innerWidth + 2 || r.left < -2) && !scrollsX(e)) out.push(['major', 'control outside the window', sel(e) + ' "' + textOf(e) + '"']);
    if ((r.height < 22 || r.width < 22) && e.type !== 'checkbox' && e.type !== 'radio' && e.type !== 'range' && !e.closest('canvas'))
      out.push(['minor', 'very small click target (<22 px)', sel(e) + ' "' + textOf(e) + '" ' + Math.round(r.width) + 'x' + Math.round(r.height)]);
    if (/^(INPUT|SELECT|TEXTAREA)$/.test(e.tagName) && e.type !== 'checkbox' && e.type !== 'radio' && e.type !== 'range' && e.type !== 'file') {
      const labelled = e.getAttribute('aria-label') || e.getAttribute('aria-labelledby') || e.title || e.placeholder ||
        (e.id && document.querySelector('label[for="' + CSS.escape(e.id) + '"]')) || e.closest('label') ||
        (e.closest('.field') && e.closest('.field').querySelector('label'));
      if (!labelled) out.push(['minor', 'field without a label (screen readers, clarity)', sel(e)]);
    }
    if (e.tagName === 'BUTTON' && !textOf(e) && !e.title && !e.getAttribute('aria-label') && !e.querySelector('svg,img'))
      out.push(['minor', 'button with no text or name', sel(e) + ' ' + e.outerHTML.slice(0, 90)]);
    if (Number(e.getAttribute('tabindex')) > 0) out.push(['minor', 'positive tabindex (odd keyboard order)', sel(e)]);
  }
  // controls drawn on top of each other
  for (let i = 0; i < ctl.length; i++) for (let j = i + 1; j < ctl.length; j++) {
    const a = ctl[i], b = ctl[j];
    if (a.contains(b) || b.contains(a)) continue;
    const A = a.getBoundingClientRect(), B = b.getBoundingClientRect();
    const w = Math.min(A.right, B.right) - Math.max(A.left, B.left), h = Math.min(A.bottom, B.bottom) - Math.max(A.top, B.top);
    if (w > 4 && h > 4 && (w * h) / Math.min(A.width * A.height, B.width * B.height) > 0.35)
      out.push(['major', 'two controls overlap', sel(a) + ' "' + textOf(a) + '"  /  ' + sel(b) + ' "' + textOf(b) + '"']);
  }
  // text that is cut off
  for (const e of document.querySelectorAll('button,label,.b,.kpi,.dl,h1,h2,h3,td,th,span,div')) {
    if (!vis(e) || e.children.length > 3) continue;
    const s = getComputedStyle(e);
    if ((s.overflow === 'hidden' || s.overflowX === 'hidden') && e.scrollWidth > e.clientWidth + 3 && (e.innerText || '').trim().length > 3 && !e.title)
      out.push(['minor', 'text cut off with no tooltip', sel(e) + ' "' + textOf(e) + '"']);
  }
  // words a person should never see
  const body = document.body.innerText;
  const bad = body.match(/\b(NaN|undefined|Infinity|\[object Object\]|null)\b/g);
  if (bad) out.push(['major', 'broken text on screen (' + [...new Set(bad)].join(', ') + ')', (body.match(/.{0,40}\b(NaN|undefined|Infinity|\[object Object\])\b.{0,20}/) || [''])[0].replace(/\s+/g, ' ')]);
  // text that is hard to read
  const parse = c => { const n = (c.match(/[\d.]+/g) || []).map(Number); return c.startsWith('color(') ? [n[0] * 255, n[1] * 255, n[2] * 255, n[3] ?? 1] : [n[0], n[1], n[2], n[3] ?? 1]; };
  const lum = c => { const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]); };
  const over = (top, bot) => [top[0] * top[3] + bot[0] * (1 - top[3]), top[1] * top[3] + bot[1] * (1 - top[3]), top[2] * top[3] + bot[2] * (1 - top[3]), 1];
  let checked = 0;
  for (const e of document.querySelectorAll('body *')) {
    if (checked > 900) break;
    if (/^(SCRIPT|STYLE|CANVAS|SVG|PATH|OPTION)$/i.test(e.tagName) || e.closest('svg') || e.disabled || !vis(e)) continue;
    const own = [...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim().length > 1);
    if (!own) continue;
    checked++;
    const layers = []; let opaque = false;
    let unknownBg = false;
    for (let p = e; p && !opaque; p = p.parentElement) { const ps = getComputedStyle(p); if (ps.backgroundImage !== 'none') { unknownBg = true; break; } const c = parse(ps.backgroundColor); if (c[3] > 0) { layers.push(c); if (c[3] >= 0.99) opaque = true; } }
    if (unknownBg) continue;
    let bg = opaque ? layers.pop() : [18, 20, 24, 1];
    while (layers.length) bg = over(layers.pop(), bg);
    const cs = getComputedStyle(e);
    const fg = over(parse(cs.color), bg);
    const L1 = lum(fg), L2 = lum(bg), ratio = (Math.max(L1, L2) + 0.05) / (Math.min(L1, L2) + 0.05);
    const px = parseFloat(cs.fontSize), large = px >= 24 || (px >= 18.66 && Number(cs.fontWeight) >= 700);
    if (ratio < (large ? 2.2 : 3.0))
      out.push(['minor', 'text hard to read (contrast ' + ratio.toFixed(1) + ':1)', sel(e) + ' "' + (e.innerText || '').replace(/\s+/g, ' ').trim().slice(0, 40) + '"']);
  }
  return out;
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true });
  const t0 = Date.now();
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  let errors = [];
  page.on('pageerror', e => errors.push(String(e).slice(0, 160)));
  await page.addInitScript(() => {
    window.__long = [];
    try { new PerformanceObserver(l => l.getEntries().forEach(e => window.__long.push(Math.round(e.duration)))).observe({ entryTypes: ['longtask'] }); } catch (e) { }
  });
  const boot = async () => {
    await page.goto(PAGE);
    await page.waitForFunction(() => window.Journey && window.MTD_DRIVE, null, { timeout: 60000 });
  };
  await boot();
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.waitForFunction(() => window.Journey && window.MTD_DRIVE, null, { timeout: 60000 });
  const fresh = async mech => {
    await page.evaluate(() => localStorage.clear());
    await page.reload();
    await page.waitForFunction(() => window.Journey && window.MTD_DRIVE, null, { timeout: 60000 });
    await page.evaluate(m => { Journey.choose(m); }, mech);
  };
  const shots = [];
  let screens = 0;

  // ---------- 1+2. walk the journey the way a person does (Next, Next, ...) at two window sizes
  for (const mech of MECHS) {
    for (const vp of VIEWPORTS) {
      await fresh(mech);
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await page.evaluate(() => Journey.go(1));
      let blocked = 0;
      for (let step = 1; step <= 8; step++) {
        await page.waitForTimeout(350);
        const cur = await page.evaluate(() => Journey.J.step);
        const where = `${mech}, step ${cur}, ${vp.name}`;
        screens++;
        (await page.evaluate(lens)).forEach(([sev, title, detail]) => add(sev, title, where, detail));
        if (vp.width === 1440 && (cur === 3 || cur === 8)) {
          const name = `${mech}-step${cur}.png`;
          try {
            await page.locator('#stepHost').screenshot({ path: path.join(SHOTS, name), animations: 'disabled', mask: [page.locator('canvas')] });
            shots.push(name);
          } catch (e) { /* not on screen */ }
        }
        if (step === 8) break;
        const btn = page.locator('#stepNext');
        const before = cur;
        if (await btn.isVisible() && !(await btn.isDisabled())) await btn.click({ timeout: 3000 }).catch(() => { });
        await page.waitForTimeout(250);
        const after = await page.evaluate(() => Journey.J.step);
        if (after === before) {
          const why = await page.evaluate(() => ((document.getElementById('toast') || {}).textContent || (document.querySelector('.notice.bad') || {}).innerText || 'no message shown').slice(0, 120));
          add('major', 'a person cannot get past a step with the default values', `${mech}, step ${before}, ${vp.name}`, why);
          blocked++; if (blocked > 1) break;
          await page.evaluate(s => Journey.go(s + 1), before);   // keep looking at the later screens
        }
      }
      if (vp.width === 1440) {
        const stat = await page.evaluate(() => {
          const vis = e => e.offsetParent !== null;
          const rows = [...document.querySelectorAll('#allChecks .b.fail, #allChecks .b.warn')].filter(vis).map(e => ({ k: e.classList.contains('fail') ? 'fail' : 'warn', t: (e.closest('.chk,.row,div') || e.parentElement).innerText.replace(/\s+/g, ' ').slice(0, 110) }));
          return rows;
        });
        for (const r of stat) add(r.k === 'fail' ? 'major' : 'minor',
          r.k === 'fail' ? 'the default design finishes with a FAIL check' : 'the default design finishes with a WARN check', mech, r.t);
      }
    }
    console.log('journey ok:', mech);
  }

  // ---------- 3. keyboard only, speed, flicker, rough handling
  const JUNK = ['', '-5', '0', '99999', 'abc', '1e9', '0.0001', '   '];
  for (const mech of MECHS) {
    await fresh(mech);
    await page.evaluate(() => { Journey.go(3); });
    await page.waitForTimeout(500);
    // keyboard
    await page.evaluate(() => document.activeElement && document.activeElement.blur());
    const seen = new Set();
    for (let i = 0; i < 45; i++) {
      await page.keyboard.press('Tab');
      seen.add(await page.evaluate(() => { const a = document.activeElement; return a ? a.tagName + '#' + a.id + '.' + (a.className || '') + a.textContent.slice(0, 12) : ''; }));
    }
    if (seen.size < 12) add('major', 'keyboard Tab gets stuck or skips most controls', mech + ', step 3', seen.size + ' distinct controls in 45 Tab presses');

    // speed + flicker + rough input
    const fields = await page.evaluate(m => window.MTD_DRIVE.fields[m].filter(id => { const e = document.getElementById(id); return e && e.offsetParent && !e.disabled && !e.readOnly; }), mech);
    for (const id of fields.slice(0, 4)) {
      const orig = await page.evaluate(i => document.getElementById(i).value, id);
      const where = `${mech}, field ${id}`;
      const m = await page.evaluate(async i => {
        const el = document.getElementById(i), t = performance.now();
        const v = Number(el.value) || 20;
        el.value = String(v + 1); el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true }));
        const sync = performance.now() - t;
        const anim = document.getAnimations().filter(a => a.effect && a.effect.getComputedTiming().iterations !== Infinity && a.animationName)
          .map(a => a.animationName);
        await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
        return { sync: Math.round(sync), total: Math.round(performance.now() - t), anim: [...new Set(anim)], nanim: anim.length };
      }, id);
      if (m.total > 350) add('major', 'the screen is slow to react after typing (over 350 ms)', where, m.total + ' ms');
      else if (m.total > 180) add('minor', 'the screen is a little slow after typing (over 180 ms)', where, m.total + ' ms');
      if (m.nanim > 0) add('minor', 'things animate again after every keystroke (flicker)', where, m.anim.join(', ') + ' x' + m.nanim);
      for (const junk of JUNK) {
        errors = [];
        const el = page.locator('#' + id);
        await el.fill(junk, { timeout: 3000 }).catch(() => { });
        await el.press('Tab').catch(() => { });
        await page.waitForTimeout(120);
        const txt = await page.evaluate(() => document.body.innerText.match(/\b(NaN|undefined|Infinity|\[object Object\])\b/g));
        if (errors.length) add('major', 'a script error appears after odd input', where + ` = "${junk}"`, errors[0]);
        if (txt) add('major', 'odd input leaves broken text (NaN / undefined) on screen', where + ` = "${junk}"`, [...new Set(txt)].join(', '));
      }
      await page.locator('#' + id).fill(orig).catch(() => { });
      await page.locator('#' + id).press('Tab').catch(() => { });
    }
    const long = await page.evaluate(() => window.__long.slice());
    const worst = Math.max(0, ...long);
    if (worst > 250) add('minor', 'the page freezes for a moment (long task)', mech, worst + ' ms');
    console.log('behaviour ok:', mech);
  }

  // ---------- 4. does work survive a reload?
  for (const [mech, field] of [['spur', 'z1'], ['helical', 'z1'], ['compound', 'a0']]) {
    await fresh(mech);
    await page.evaluate(() => Journey.go(3)); await page.waitForTimeout(400);
    const el = page.locator('#' + field);
    if (!(await el.isVisible().catch(() => false))) continue;
    await el.fill('23'); await el.press('Tab'); await page.waitForTimeout(1800);
    await page.reload();
    await page.waitForFunction(() => window.Journey, null, { timeout: 60000 });
    await page.evaluate(() => { try { Journey.go(3); } catch (e) { } }); await page.waitForTimeout(500);
    const v = await page.locator('#' + field).inputValue().catch(() => null);
    if (v !== '23') add('major', 'a typed value is lost after reloading the page', `${mech}, ${field}`, `typed 23, found ${v}`);
  }

  // ---------- 5. screens that changed since the last baseline
  const changed = [];
  const diffPage = await browser.newPage();
  for (const name of shots) {
    const base = path.join(BASE, name);
    if (UPDATE_BASELINE || !fs.existsSync(base)) { fs.copyFileSync(path.join(SHOTS, name), base); continue; }
    const pct = await diffPage.evaluate(async ([a, b]) => {
      const load = src => new Promise((res, rej) => { const i = new Image(); i.onload = () => res(i); i.onerror = rej; i.src = src; });
      const [A, B] = await Promise.all([load(a), load(b)]);
      if (A.width !== B.width || A.height !== B.height) return 100;
      const px = i => { const c = document.createElement('canvas'); c.width = i.width; c.height = i.height; const x = c.getContext('2d'); x.drawImage(i, 0, 0); return x.getImageData(0, 0, i.width, i.height).data; };
      const d1 = px(A), d2 = px(B); let n = 0;
      for (let k = 0; k < d1.length; k += 4) if (Math.abs(d1[k] - d2[k]) + Math.abs(d1[k + 1] - d2[k + 1]) + Math.abs(d1[k + 2] - d2[k + 2]) > 60) n++;
      return Math.round(1000 * n / (d1.length / 4)) / 10;
    }, ['data:image/png;base64,' + fs.readFileSync(path.join(SHOTS, name)).toString('base64'), 'data:image/png;base64,' + fs.readFileSync(base).toString('base64')]);
    if (pct > 0.5) changed.push(`${name} (${pct}% of the screen differs)`);
  }
  await browser.close();

  // ---------- report
  const sevOrder = { major: 0, minor: 1 };
  const list = [...found.values()].sort((a, b) => sevOrder[a.sev] - sevOrder[b.sev] || b.count - a.count);
  const lines = [];
  const major = list.filter(f => f.sev === 'major'), minor = list.filter(f => f.sev === 'minor');
  lines.push('# Human-lens report', '',
    `${new Date().toISOString().slice(0, 16)} UTC, ${screens} screens in 2 window sizes, ${MECHS.length} mechanisms, ${Math.round((Date.now() - t0) / 1000)} s.`,
    `**${major.length} kinds of serious problem, ${minor.length} kinds of minor problem, ${changed.length} screens changed since the baseline.**`, '');
  const block = (title, arr) => {
    if (!arr.length) return;
    lines.push('## ' + title, '');
    arr.forEach(f => lines.push(`- **${f.title}** (${f.count}x)${f.detail ? ': ' + f.detail : ''}`, `  - e.g. ${f.examples.join(' | ')}`));
    lines.push('');
  };
  block('Serious: a person would be blocked or misled', major);
  block('Minor: a person would be annoyed or confused', minor);
  if (changed.length) { lines.push('## Screens that changed since the baseline', '', ...changed.map(c => '- ' + c), '', 'If the change was intended, run `node human.js --baseline` to accept it.', ''); }
  if (!list.length && !changed.length) lines.push('Nothing found.');
  fs.writeFileSync(path.join(__dirname, 'report-human.md'), lines.join('\n'));
  console.log(`done: ${major.length} serious, ${minor.length} minor, ${changed.length} changed screens`);
})().catch(e => { console.error(e); process.exit(1); });
