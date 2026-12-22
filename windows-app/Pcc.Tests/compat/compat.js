// Electron PCC's own crypto (the same calls as sync.js, messaging.js, feedback.js), used by
// CompatTests to check that native PCC speaks exactly the same language.
//   node compat.js make [file]     -> writes vectors.json (fresh throwaway test keys; never real ones)
//   node compat.js open-sync <code> <sealed>          -> prints the opened JSON
//   node compat.js open-feedback <pem file> <payload json file> -> prints the opened report
//   node compat.js verify <spki b64> <message> <sig b64>         -> prints true/false
const crypto = require('crypto'), zlib = require('zlib'), fs = require('fs'), path = require('path');
const syncKey = (code) => Buffer.from(crypto.hkdfSync('sha256', code, 'pcc-sync-salt', 'pcc-sync-key', 32));
const hex = (s, n) => crypto.createHash('sha256').update(s).digest('hex').slice(0, n);
function seal(key, obj) {
  const iv = crypto.randomBytes(12), c = crypto.createCipheriv('aes-256-gcm', key, iv);
  const body = Buffer.concat([c.update(zlib.deflateRawSync(Buffer.from(JSON.stringify(obj)))), c.final()]);
  return Buffer.concat([iv, body, c.getAuthTag()]).toString('base64url');
}
function open(key, text) {
  const raw = Buffer.from(text, 'base64url'), d = crypto.createDecipheriv('aes-256-gcm', key, raw.subarray(0, 12));
  d.setAuthTag(raw.subarray(raw.length - 16));
  return JSON.parse(zlib.inflateRawSync(Buffer.concat([d.update(raw.subarray(12, raw.length - 16)), d.final()])).toString('utf8'));
}
function sealFeedback(pubB64, report) {
  const recipient = crypto.createPublicKey({ key: Buffer.from(pubB64, 'base64'), format: 'der', type: 'spki' });
  const one = crypto.generateKeyPairSync('x25519');
  const key = Buffer.from(crypto.hkdfSync('sha256', crypto.diffieHellman({ privateKey: one.privateKey, publicKey: recipient }), Buffer.alloc(0), 'pcc-feedback', 32));
  const nonce = crypto.randomBytes(12), c = crypto.createCipheriv('aes-256-gcm', key, nonce);
  const sealed = Buffer.concat([c.update(zlib.deflateRawSync(Buffer.from(JSON.stringify(report)))), c.final()]);
  return { v: 1, fb: 1, id: report.id, e: one.publicKey.export({ type: 'spki', format: 'der' }).toString('base64'), n: nonce.toString('base64'), c: sealed.toString('base64'), g: c.getAuthTag().toString('base64') };
}
function openFeedback(pem, p) {
  const secret = crypto.diffieHellman({ privateKey: crypto.createPrivateKey(pem), publicKey: crypto.createPublicKey({ key: Buffer.from(p.e, 'base64'), format: 'der', type: 'spki' }) });
  const key = Buffer.from(crypto.hkdfSync('sha256', secret, Buffer.alloc(0), 'pcc-feedback', 32));
  const d = crypto.createDecipheriv('aes-256-gcm', key, Buffer.from(p.n, 'base64'));
  d.setAuthTag(Buffer.from(p.g, 'base64'));
  return JSON.parse(zlib.inflateRawSync(Buffer.concat([d.update(Buffer.from(p.c, 'base64')), d.final()])).toString());
}
const [cmd, a, b, c] = process.argv.slice(2);
if (cmd === 'make') {
  const code = 'SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM';
  const msg = { type: 'changes', items: [{ c: 'tasks', id: 't1', title: 'Moot memo — draft ✓', due: '2026-12-12' }], from: 'phone-1', name: 'Champ' };
  const ed = crypto.generateKeyPairSync('ed25519'), x = crypto.generateKeyPairSync('x25519');
  const ts = 1765270000000, text = 'Test announcement from TheLegendaryOne';
  const out = {
    note: 'Throwaway keys made for these tests only. Not PCC\'s real keys.',
    code, topic: 'pccsync' + hex(code + '|topic', 24), profileId: hex(code + '|profile', 20), readTopic: 'pccread' + hex(code + '|read', 24),
    keyHex: syncKey(code).toString('hex'), message: msg, sealed: seal(syncKey(code), msg),
    edPublic: ed.publicKey.export({ type: 'spki', format: 'der' }).toString('base64'), edPrivatePem: ed.privateKey.export({ type: 'pkcs8', format: 'pem' }),
    signedText: `${ts}|${text}`, signature: crypto.sign(null, Buffer.from(`${ts}|${text}`), ed.privateKey).toString('base64'),
    xPublic: x.publicKey.export({ type: 'spki', format: 'der' }).toString('base64'), xPrivatePem: x.privateKey.export({ type: 'pkcs8', format: 'pem' }),
  };
  out.feedback = sealFeedback(out.xPublic, { id: 'AbCdEf123', type: 'idea', text: 'Daddy Dom wants a darker island', name: 'Andy', version: '2.10.1', os: 'Windows_NT 10.0.26200', sentAt: ts });
  fs.writeFileSync(a || path.join(__dirname, 'vectors.json'), JSON.stringify(out, null, 2));
  console.log('written');
} else if (cmd === 'open-sync') console.log(JSON.stringify(open(syncKey(a), b)));
else if (cmd === 'open-feedback') console.log(JSON.stringify(openFeedback(fs.readFileSync(a, 'utf8'), JSON.parse(fs.readFileSync(b, 'utf8')))));
else if (cmd === 'verify') console.log(crypto.verify(null, Buffer.from(b), crypto.createPublicKey({ key: Buffer.from(a, 'base64'), format: 'der', type: 'spki' }), Buffer.from(c, 'base64')));
