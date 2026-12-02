// node check_blocks.js app.html  — syntax-checks every <script> block (same parser as node --check)
const fs = require('fs'), vm = require('vm');
const s = fs.readFileSync(process.argv[2] || 'app.html', 'utf8');
const re = /<script\b[^>]*>/g; let m, i = 0, bad = 0;
while ((m = re.exec(s))) {
  const end = s.indexOf('</script>', m.index + m[0].length);
  const code = s.slice(m.index + m[0].length, end);
  try { new vm.Script(code, { filename: 'block' + i + '.js' }); console.log('block ' + i + ' ok (' + code.length + ' chars)'); }
  catch (e) { bad++; console.log('block ' + i + ' SYNTAX ERROR: ' + e.message); }
  i++;
}
process.exit(bad ? 1 : 0);
