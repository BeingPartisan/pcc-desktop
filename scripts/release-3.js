// PCC Calypso 3.0 release: one draft GitHub release v3.0.0 with everything on it.
// Run with:  npm run release:3   (GH_TOKEN set in the terminal first; it never leaves this computer)
//
// What goes on the release, and why:
//   - PCC-win-Setup.exe, PCC-<v>-full.nupkg, releases.win.json, the portable zip: PCC Calypso (windows-app/,
//     built by build.ps1 on the real "win" channel). Installed copies update from these.
//   - PCC-Android-<v>.apk: PCC for Android; the phone looks for this name on the latest release.
//   - Electron 2.11's latest.yml + installer + .blockmap: old 2.10 copies read latest.yml from the latest
//     release and update to 2.11, whose native-switch.js then finds this same release (3.0 or later, with
//     PCC-win-Setup.exe) and moves them to PCC Calypso by itself. 2.11 is built from its own commit
//     (BRIDGE_COMMIT) in a temporary folder, so the old app keeps the pages it was tested with.
// The release is left as a DRAFT: read it over on GitHub, then publish it yourself.
//
//   --skip-bridge / --skip-pc / --skip-android   skip a part (e.g. when re-running after a failure)
//   --dry   build everything and list the files, but need no token, don't require a push, upload nothing

const { spawnSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const ROOT = path.join(__dirname, '..');
const OWNER = 'BeingPartisan', REPO = 'pcc-desktop';
const BRIDGE_COMMIT = 'bridge-2.11';           // 2.11.0: cd174d9 plus the WMI install step (01500f6); push this branch too
const SIGN_OFF = "From Partisan's workshop, with Champ.";
const args = new Set(process.argv.slice(2));
const token = process.env.GH_TOKEN || process.env.GITHUB_TOKEN;
const dry = args.has('--dry');

const stop = (why) => { console.error(`\nStopped: ${why}\n`); process.exit(1); };
const run = (cmd, cwd, opts = {}) => { console.log(`\n> ${cmd}`); return spawnSync(cmd, { cwd, stdio: 'inherit', shell: true, ...opts }).status === 0; };
const out = (cmd, cwd) => (spawnSync(cmd, { cwd, shell: true, encoding: 'utf8' }).stdout || '').trim();
const read = (p) => fs.readFileSync(path.join(ROOT, p), 'utf8').replace(/\r\n/g, '\n');

// ---------- versions and checks ----------
const pcVersion = /<Version>([^<]+)<\/Version>/.exec(read('windows-app/Directory.Build.props'))[1];
const androidVersion = JSON.parse(read('android-app/package.json')).version;
const tag = 'v' + pcVersion;

function notes() {
  const readme = read('README.md');
  const start = readme.indexOf(`\n### ${pcVersion}\n`);
  if (start < 0) stop(`the README's changelog has no "### ${pcVersion}" section.`);
  const rest = readme.slice(start + 1), end = rest.indexOf('\n### ', 4);
  const section = (end < 0 ? rest : rest.slice(0, end)).split('\n').slice(1).join('\n').trim();
  return `${section}\n\n**Installing:** Windows: download and run \`PCC-win-Setup.exe\` (PCC 2.x moves over by itself). Android: \`PCC-Android-${androidVersion}.apk\`.\n\n${SIGN_OFF}`;
}

function checks() {
  if (!token && !dry) stop('GH_TOKEN is not set. In PowerShell:  $env:GH_TOKEN="your token"');
  if (!/^3\./.test(pcVersion)) stop(`windows-app/Directory.Build.props says ${pcVersion}, not 3.x.`);
  if (!dry && out('git status --porcelain --untracked-files=no', ROOT)) stop('there are uncommitted changes. Commit them first.');
  if (!dry) out('git fetch origin main', ROOT);
  if (!dry && out('git ls-remote origin refs/heads/bridge-2.11', ROOT) === '') stop('the bridge-2.11 branch (2.11 with the install fix) is not on GitHub. Push it too:  git push origin bridge-2.11');
  if (!dry && out('git rev-parse HEAD', ROOT) !== out('git rev-parse origin/main', ROOT)) stop('main is not pushed (or is behind GitHub). Push first, so the release points at the code it was built from.');
  if (/webContentsDebuggingEnabled/.test(read('android-app/capacitor.config.json'))) stop('android-app/capacitor.config.json still turns on the page debugger (a test build setting). Remove it.');
  notes();
  console.log(`PCC Calypso ${pcVersion}, Android ${androidVersion}, bridge 2.11 from ${BRIDGE_COMMIT}. Checks passed.`);
}

// ---------- GitHub ----------
const api = `https://api.github.com/repos/${OWNER}/${REPO}/releases`;
async function github(url, options = {}) {
  const res = await fetch(url, { ...options, headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json', 'User-Agent': 'pcc-release-3', ...(options.body ? { 'Content-Type': 'application/json' } : {}) } });
  if (res.status === 401) stop('GitHub rejected the token. Check GH_TOKEN (it needs the "repo" scope).');
  if (!res.ok && res.status !== 404) stop(`GitHub answered ${res.status} for ${url}: ${await res.text()}`);
  return res.status === 204 ? null : res.json();
}
async function draft() {
  const all = await github(`${api}?per_page=50`);
  const mine = all.filter((r) => r.tag_name === tag);
  if (mine.some((r) => !r.draft)) stop(`${tag} is already published.`);
  if (mine.length > 1) stop(`there are ${mine.length} drafts for ${tag}. Delete the extras on GitHub and run this again.`);
  const body = JSON.stringify({ tag_name: tag, target_commitish: 'main', name: `PCC Calypso ${pcVersion}`, body: notes(), draft: true });
  if (mine.length) { console.log(`Using the existing draft for ${tag} (notes updated).`); return github(mine[0].url, { method: 'PATCH', body }); }
  console.log(`Created the draft release ${tag}.`);
  return github(api, { method: 'POST', body });
}
async function upload(release, file, name = path.basename(file)) {
  for (const a of release.assets || []) if (a.name === name) await github(`${api}/assets/${a.id}`, { method: 'DELETE' });
  const data = fs.readFileSync(file);
  console.log(`Uploading ${name} (${(data.length / 1048576).toFixed(1)} MB)...`);
  const res = await fetch(`https://uploads.github.com/repos/${OWNER}/${REPO}/releases/${release.id}/assets?name=${encodeURIComponent(name)}`, {
    method: 'POST', body: data,
    headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json', 'User-Agent': 'pcc-release-3', 'Content-Type': 'application/octet-stream' },
  });
  if (!res.ok) stop(`GitHub answered ${res.status} when uploading ${name}: ${await res.text()}`);
}

// ---------- builds ----------
// Electron 2.11, from its own commit, in a temporary worktree that borrows this repo's node_modules.
function buildBridge() {
  const tmp = path.join(ROOT, '..', 'pcc-bridge-2.11');
  if (fs.existsSync(tmp)) run(`git worktree remove --force "${tmp}"`, ROOT);
  if (!run(`git worktree add --detach "${tmp}" ${BRIDGE_COMMIT}`, ROOT)) stop('could not check out the 2.11 commit.');
  try {
    if (!run(`cmd /c mklink /J "${path.join(tmp, 'node_modules')}" "${path.join(ROOT, 'node_modules')}"`, tmp)) stop('could not link node_modules for the 2.11 build.');
    if (!run('npx electron-builder --win --publish never', tmp)) stop('the 2.11 build failed (see above).');
    const dist = path.join(tmp, 'dist'), keep = path.join(ROOT, 'windows-app', 'releases', 'bridge');
    fs.rmSync(keep, { recursive: true, force: true }); fs.mkdirSync(keep, { recursive: true });
    const yml = fs.readFileSync(path.join(dist, 'latest.yml'), 'utf8');
    const name = /^path:\s*(.+)$/m.exec(yml)[1].trim();                   // the name latest.yml expects on GitHub
    const exe = fs.readdirSync(dist).find((f) => f.endsWith('.exe') && /2\.11\.0/.test(f));
    if (!exe) stop('the 2.11 installer is missing from the build.');
    fs.copyFileSync(path.join(dist, 'latest.yml'), path.join(keep, 'latest.yml'));
    fs.copyFileSync(path.join(dist, exe), path.join(keep, name));
    fs.copyFileSync(path.join(dist, exe + '.blockmap'), path.join(keep, name + '.blockmap'));
    console.log(`2.11 bridge ready: ${name}`);
  } finally {
    fs.rmSync(path.join(tmp, 'node_modules'), { force: true, recursive: false });   // the junction only, never the real folder
    run(`git worktree remove --force "${tmp}"`, ROOT);
  }
}

function buildPc() {
  // The packer refuses a version it has already packed: an unpublished earlier build of this same version
  // (a dry run, a failed attempt) is cleared first. Published versions are never rebuilt (the checks stop that).
  const win = path.join(ROOT, 'windows-app', 'releases', 'win');
  if (fs.existsSync(path.join(win, `PCC-${pcVersion}-full.nupkg`))) { fs.rmSync(win, { recursive: true, force: true }); console.log(`Cleared an earlier unpublished ${pcVersion} build.`); }
  const ps = `powershell -NoProfile -ExecutionPolicy Bypass -File "${path.join(ROOT, 'windows-app', 'build.ps1')}" -Channel win -Version ${pcVersion}`;
  if (!run(ps, path.join(ROOT, 'windows-app'))) stop('the PCC Calypso build failed (see above).');
}

function buildAndroid() {
  const app = path.join(ROOT, 'android-app'), gradlew = path.join(app, 'android', 'gradlew.bat');
  if (!fs.existsSync(path.join(app, 'android', 'keystore.properties'))) stop('android-app/android/keystore.properties is missing (the signing key).');
  if (!run('npx cap sync android', app)) stop('Capacitor sync failed.');
  // the same Java 21 the old release script uses (Gradle needs 11 or newer; Windows' own java may be 8)
  const JAVA_HOME = process.env.PCC_JAVA_HOME || 'D:/Dev/jdk/jdk-21.0.13.1+2';
  if (!fs.existsSync(JAVA_HOME)) stop(`Java 21 isn't at ${JAVA_HOME}. Set PCC_JAVA_HOME to its folder.`);
  if (!run(`"${gradlew}" assembleRelease --console=plain`, path.join(app, 'android'), { env: { ...process.env, JAVA_HOME } })) stop('the Android build failed (see above).');
}

// ---------- go ----------
(async () => {
  checks();
  if (!args.has('--skip-bridge')) buildBridge();
  if (!args.has('--skip-pc')) buildPc();
  if (!args.has('--skip-android')) buildAndroid();

  const files = [];
  const win = path.join(ROOT, 'windows-app', 'releases', 'win');
  // everything Velopack made for this version on the win channel (installer, portable zip, packages, feeds)
  for (const f of fs.readdirSync(win))
    if (/^PCC-win-(Setup\.exe|Portable\.zip)$/.test(f) || /^(releases|assets)\.win\.json$/.test(f) || f === 'RELEASES-win' || f === 'RELEASES' || (f.endsWith('.nupkg') && f.includes(pcVersion))) files.push([path.join(win, f)]);
  const bridge = path.join(ROOT, 'windows-app', 'releases', 'bridge');
  if (fs.existsSync(bridge)) for (const f of fs.readdirSync(bridge)) files.push([path.join(bridge, f)]);
  const apk = path.join(ROOT, 'android-app', 'android', 'app', 'build', 'outputs', 'apk', 'release', 'app-release.apk');
  if (fs.existsSync(apk)) files.push([apk, `PCC-Android-${androidVersion}.apk`]);
  for (const need of ['PCC-win-Setup.exe', 'releases.win.json', 'latest.yml', `PCC-Android-${androidVersion}.apk`])
    if (!files.some(([f, n]) => (n || path.basename(f)) === need)) stop(`${need} is missing; nothing was uploaded.`);

  if (dry) { console.log('\nDry run: these would go on the draft:'); for (const [f, n] of files) console.log(`  ${n || path.basename(f)}  (${(fs.statSync(f).size / 1048576).toFixed(1)} MB)`); return; }
  const release = await draft();
  for (const [f, n] of files) await upload(release, f, n);
  console.log(`\nDone. The draft ${tag} has ${files.length} files. Read it over, then publish it:\nhttps://github.com/${OWNER}/${REPO}/releases\n`);
})().catch((e) => stop(e.message));
