// Copies the page's catalogue / constant tables verbatim into native/src/Mtd.Core/Data/catalog.json,
// so the native app uses exactly the same numbers (no hand transcription).
const fs = require('fs'), path = require('path');
const { open } = require('./probe');
(async () => {
  const { b, p } = await open();
  const data = await p.evaluate(() => {
    const pick = {};
    const names = ['BEARING_CAT', 'BTYPE', 'DIN471', 'SCREW', 'NEMA', 'MOTORS', 'XY_COMP', 'L10H_DEFAULT', 'DGBB_EY',
      'MATDB', 'CREEP_K', 'PRINT_MATERIALS', 'MAT_TYP', 'BEARING_SRC', 'THRUST', 'BELTS', 'ORIENT_DB', 'C_INDICATIVE_FACTOR'];
    for (const n of names) { try { pick[n] = eval(n); } catch (e) { pick[n] = null; } }
    return JSON.parse(JSON.stringify(pick));
  });
  const out = path.resolve(__dirname, '../src/Mtd.Core/Data/catalog.json');
  fs.mkdirSync(path.dirname(out), { recursive: true });
  fs.writeFileSync(out, JSON.stringify(data, null, 1));
  console.log(Object.entries(data).map(([k, v]) => k + ':' + (v == null ? 'MISSING' : Array.isArray(v) ? v.length : typeof v === 'object' ? Object.keys(v).length : v)).join('  '));
  await b.close();
})();
