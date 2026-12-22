// Run with Electron (the same version as Electron PCC) to make a THROWAWAY Electron profile for
// the migration tests:  electron.exe electron-profile.js <empty folder>   (run it twice)
// It writes, in that folder only: secrets encrypted by Electron's safeStorage (a test sync code and
// a test mail password), and localStorage set by a real page (file:// origin, as PCC uses).
// The second run reopens the profile, which makes LevelDB turn its log into a compressed table,
// so the reader is tested on both kinds of file.
const { app, BrowserWindow, safeStorage } = require('electron');
const fs = require('fs'), path = require('path');
const dir = path.resolve(process.argv[process.argv.length - 1]);
app.setPath('userData', dir);
app.whenReady().then(async () => {
  const second = fs.existsSync(path.join(dir, 'page.html'));
  if (!second) {
    fs.writeFileSync(path.join(dir, 'sync-secret.b64'), safeStorage.encryptString('SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM').toString('base64'));
    const blob = safeStorage.encryptStringAsync ? await safeStorage.encryptStringAsync('abcdefghijklmnop') : safeStorage.encryptString('abcdefghijklmnop');
    fs.writeFileSync(path.join(dir, 'pcc-mail-secret.bin'), blob);
    fs.writeFileSync(path.join(dir, 'page.html'), '<!doctype html><title>t</title>');
  }
  const win = new BrowserWindow({ show: false });
  await win.loadFile(path.join(dir, 'page.html'));
  await win.webContents.executeJavaScript(second ? `
    localStorage.setItem('tasks', JSON.stringify([{ id: 't1', title: 'Godfather test task — ✓ (edited)', done: true }]));
    localStorage.removeItem('note5');
    'ok'` : `
    localStorage.setItem('tasks', JSON.stringify([{ id: 't1', title: 'Godfather test task — ✓', done: false }]));
    localStorage.setItem('settings', JSON.stringify({ name: 'TheLegendaryOne', weatherCity: 'Bengaluru' }));
    localStorage.setItem('gone', 'x'); localStorage.removeItem('gone');
    localStorage.setItem('__lastAutoBackup', '1');
    for (let i = 0; i < 300; i++) localStorage.setItem('note' + i, JSON.stringify({ text: 'Daddy Dom note number ' + i + ' '.repeat(300) + 'end' }));
    'ok'`);
  win.close();
  setTimeout(() => app.quit(), 2500);   // let Chromium write everything, then quit cleanly
});
