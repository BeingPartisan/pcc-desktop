// Electron PCC's own Word code (evaluation-docx.js, word-tables.js), used by DocumentTests to check
// that native PCC writes and reads the same documents.
//   node docs-compat.js make <data json file> <out.docx>   -> Electron's evaluation pattern document
//   node docs-compat.js read <file.docx>                   -> prints Electron's reading of its tables
const fs = require('fs'), path = require('path');
let root = __dirname;
while (!fs.existsSync(path.join(root, 'evaluation-docx.js'))) {
  const up = path.dirname(root);
  if (up === root) { console.error('PCC repo not found'); process.exit(2); }
  root = up;
}
const [cmd, a, b] = process.argv.slice(2);
(async () => {
  if (cmd === 'make') {
    const { buildEvaluationDocx } = require(path.join(root, 'evaluation-docx.js'));
    fs.writeFileSync(b, await buildEvaluationDocx(JSON.parse(fs.readFileSync(a, 'utf8'))));
    console.log('ok');
  } else if (cmd === 'read') {
    const { readWordTables } = require(path.join(root, 'word-tables.js'));
    console.log(JSON.stringify(readWordTables(fs.readFileSync(a))));
  } else process.exit(2);
})().catch((e) => { console.error(e); process.exit(1); });
