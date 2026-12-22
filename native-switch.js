// Moving to PCC 3.0 (the native Windows app), with nothing for the user to do.
//
// PCC 3.0 is a different program (C#/.NET, installed by Velopack to %LOCALAPPDATA%\PCC), so
// electron-updater can't install it. Instead, on Windows, every update check first asks GitHub
// whether the latest release is 3.0 or later with PCC-win-Setup.exe attached. If it is:
//   1. the installer is downloaded to the temp folder (quietly, in the background);
//   2. a note is left in this app's data folder (switch-to-3.json), which tells 3.0 it may take over;
//   3. a notification says PCC is moving to 3.0, the data is flushed to disk and this app quits;
//   4. a small hidden PowerShell step waits for it to close, installs 3.0 silently and opens it.
// 3.0 then brings everything across (it reads this app's data folder), moves "Start with Windows"
// over and uninstalls this app quietly. This app's data folder is left alone, as a backup.
// If anything fails before step 3 nothing changes and the next check tries again.

const { app, net, Notification, session } = require('electron');
const { spawn, spawnSync } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

const RELEASES = 'https://api.github.com/repos/BeingPartisan/pcc-desktop/releases/latest';
const ASSET = 'PCC-win-Setup.exe';

module.exports = function nativeSwitch({ logEvent, iconPath, beforeQuit }) {
  let busy = false;
  let started = false;

  async function getJson(url) {
    const res = await net.fetch(url, { headers: { 'User-Agent': 'PCC', Accept: 'application/vnd.github+json' } });
    if (!res.ok) throw new Error('GitHub said ' + res.status);
    return res.json();
  }

  // Resolves to the 3.0 release ({ version, url, size }) or null.
  async function find() {
    const r = await getJson(RELEASES);
    const m = /^v?(\d+)\.(\d+)\.(\d+)/.exec(r.tag_name || '');
    if (!m || Number(m[1]) < 3) return null;
    const asset = (r.assets || []).find((a) => a.name === ASSET);
    return asset ? { version: m[0].replace(/^v/, ''), url: asset.browser_download_url, size: asset.size } : null;
  }

  async function download(url, size, to) {
    const res = await net.fetch(url, { headers: { 'User-Agent': 'PCC' } });
    if (!res.ok) throw new Error('download failed: ' + res.status);
    const buf = Buffer.from(await res.arrayBuffer());
    if (size && buf.length !== size) throw new Error(`download incomplete (${buf.length} of ${size} bytes)`);
    if (buf.subarray(0, 2).toString() !== 'MZ') throw new Error('download is not a Windows program');
    fs.writeFileSync(to, buf);
  }

  // Quote a path for a single-quoted PowerShell string.
  const ps = (s) => "'" + String(s).replace(/'/g, "''") + "'";

  async function switchNow(rel) {
    const setup = path.join(os.tmpdir(), `PCC-${rel.version}-Setup.exe`);
    logEvent('info', `Moving to PCC ${rel.version}: downloading the installer...`);
    await download(rel.url, rel.size, setup);

    fs.writeFileSync(path.join(app.getPath('userData'), 'switch-to-3.json'),
      JSON.stringify({ from: app.getVersion(), to: rel.version, at: new Date().toISOString() }));

    if (Notification.isSupported()) {
      new Notification({ title: `PCC is moving to ${rel.version}`, body: 'PCC will close and open again in a moment, faster and lighter. Everything comes with you.', icon: iconPath }).show();
    }
    logEvent('info', `Moving to PCC ${rel.version}: installing and handing over`);

    // Waits for this app to close (so its data is all on disk), installs 3.0 silently and opens it.
    // The step is a script file started by Windows itself (WMI), not as a child of this app: a child can be
    // ended along with its parent (a switch test found exactly that), and then 3.0 would never arrive.
    // It writes what it did to %TEMP%\pcc-move-to-3.log.
    const local = process.env.LOCALAPPDATA || '';
    const stubs = ['PCC Calypso.exe', 'PCC.exe'].map((n) => path.join(local, 'PCC', n));
    const log = path.join(os.tmpdir(), 'pcc-move-to-3.log');
    const step = path.join(os.tmpdir(), 'pcc-move-to-3.ps1');
    fs.writeFileSync(step, [
      `Start-Transcript -LiteralPath ${ps(log)} -Force | Out-Null`,
      `Wait-Process -Id ${process.pid} -Timeout 60 -ErrorAction SilentlyContinue`,
      `Start-Sleep -Seconds 1`,
      `$p = Start-Process -FilePath ${ps(setup)} -ArgumentList '--silent' -PassThru -Wait`,
      `"installer exit code: $($p.ExitCode)"`,
      `Start-Sleep -Seconds 3`,
      // Velopack's silent install doesn't open 3.0: open it here, unless it's already running.
      // only this user's own PCC counts (another signed-in user's PCC must not stop this one opening)
      `$me = (Get-Process -Id $PID).SessionId`,
      `if (-not (Get-Process -Name PCC -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $me })) { foreach ($s in @(${stubs.map(ps).join(', ')})) { if (Test-Path -LiteralPath $s) { Start-Process -FilePath $s; "opened $s"; break } } }`,
      `Remove-Item -LiteralPath ${ps(setup)} -ErrorAction SilentlyContinue`,
      `Stop-Transcript | Out-Null`,
    ].join('\r\n'), 'utf8');
    const line = `powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "${step}"`;
    const wmi = `$r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = ${ps(line)} }; exit $r.ReturnValue`;
    const viaWmi = spawnSync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-Command', wmi], { windowsHide: true, timeout: 20000 });
    if (viaWmi.status !== 0) {
      // WMI not available: fall back to a detached child (works in a normal session).
      spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', step], { detached: true, stdio: 'ignore', windowsHide: true }).unref();
    }

    started = true;
    try { await session.defaultSession.flushStorageData(); } catch { /* best effort */ }
    setTimeout(() => { beforeQuit(); app.quit(); }, 1500);
  }

  // True when 3.0 was found (the caller then skips electron-updater, which can't read a 3.0 release).
  async function check() {
    if (process.platform !== 'win32' || !app.isPackaged || busy || started) return started;
    busy = true;
    try {
      const rel = await find();
      if (!rel) return false;
      await switchNow(rel);
      return true;
    } catch (err) {
      logEvent('error', 'Moving to PCC 3.0 failed (will try again later)', String(err && err.message || err));
      return false;
    } finally {
      busy = false;
    }
  }

  return { check, get started() { return started; } };
};
