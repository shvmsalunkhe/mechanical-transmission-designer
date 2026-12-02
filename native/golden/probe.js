// Opens the v2 page headless in Edge and runs one expression: node probe.js "<js expr>"
const { chromium } = require('playwright-core');
const path = require('path');
const PAGE = 'file:///' + path.resolve(__dirname, '../../v2/mtd-patch/app.html').replace(/\\/g, '/');
const FAKE = `window.chrome=window.chrome||{};window.chrome.webview={postMessage(m){(window.__sent=window.__sent||[]).push(m);},addEventListener(){},removeEventListener(){}};`;
async function open() {
  const b = await chromium.launch({ channel: 'msedge', headless: true });
  const p = await b.newPage();
  const errs = [];
  p.on('pageerror', e => errs.push(String(e)));
  await p.addInitScript(FAKE);
  await p.goto(PAGE);
  await p.waitForFunction(() => window.Journey && window.MTD_CADKERNEL, null, { timeout: 60000 });
  return { b, p, errs };
}
module.exports = { open };
if (require.main === module) (async () => {
  const { b, p, errs } = await open();
  const r = await p.evaluate(process.argv[2]);
  console.log(typeof r === 'string' ? r : JSON.stringify(r, null, 1));
  if (errs.length) console.error('page errors:', errs.slice(0, 5));
  await b.close();
})();
