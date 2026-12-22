/* ---------- Listening in the background ---------- */
// ListenService (Android) keeps one quiet connection to the relay so messages (and, soon, files
// from your PC) arrive straight away with the app closed; class changes run on exact alarms.
// On by default. More › Notifications has the switch; a welcome screen explains it once, to new
// people and to everyone updating to 1.0 (with a Skip).

const LISTEN_INTRO_KEY = '__listenIntro';
const LISTEN_INTRO_VERSION = '1';
let listen = { on: true, running: false, batteryFree: false, maker: '' };

const listenPlugin = () => window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Listen;
const listenPicky = () => /realme|oppo|oneplus|xiaomi|redmi|poco|vivo|iqoo|huawei|honor/.test(listen.maker || '');

async function listenRefresh(){
  const p = listenPlugin();
  if(!p) return;
  try { Object.assign(listen, await p.state()); } catch(e){}
  if(typeof renderNotifyCard === 'function') renderNotifyCard();
  const intro = document.getElementById('listen-intro');
  if(intro) renderListenIntro();
}

async function setListenOn(on){
  const p = listenPlugin();
  if(!p) return;
  try { Object.assign(listen, await p.setOn({ on })); } catch(e){}
  if(typeof renderNotifyCard === 'function') renderNotifyCard();
  if(document.getElementById('listen-intro')) renderListenIntro();
}

function listenAskBattery(){ const p = listenPlugin(); if(p) p.askBattery().catch(() => {}); }
// Realme/OPPO keep "Allow background activity" to themselves: no app can read it back. So once
// you've been to that page we take your word for it, and the step shows Done (with a way back).
const LISTEN_BG_KEY = '__listenBgVisited';
function listenAutoLaunch(){
  Store.set(LISTEN_BG_KEY, true);
  const p = listenPlugin(); if(p) p.openAppSettings({ autoLaunch: true }).catch(() => {});
}
const listenBgDone = () => !!Store.get(LISTEN_BG_KEY, false);

// The rows at the top of More › Notifications.
function listenRowsHtml(){
  if(!listenPlugin()) return '';
  const note = listen.on
    ? (listen.batteryFree ? say('Messages arrive the moment they\'re sent, even with PCC closed.', 'Messages land the second they\'re sent, PCC closed or not. Barely sips battery.')
                          : say('On, but Android may pause it to save battery. Let PCC run in the background below.', 'On, but Android keeps putting it to sleep. Let it stay up below.'))
    : say('Off: PCC checks for messages about every 15 minutes instead.', 'Off: PCC peeks for messages every 15 minutes or so. Fashionably late.');
  return `<div class="switch-row"><div><b>Listen in the background</b><div class="note">${note}</div></div>
      <button class="toggle ${listen.on ? 'on' : ''}" aria-label="Listen in the background" onclick="setListenOn(${!listen.on})"><i></i></button></div>`
    + (listen.on && !listen.batteryFree ? `<div class="listen-fix"><button class="btn" onclick="listenAskBattery()">Let PCC run in the background</button></div>` : '')
    + (listen.on && listenPicky() ? `<div class="listen-fix"><div class="note">${esc(listenMakerName())} phones also need: App info › Battery usage › <b>Allow background activity</b> (not Smart mode).${listenBgDone() ? ' Done that? You\'re set.' : ''}</div><button class="link" onclick="listenAutoLaunch()">${listenBgDone() ? 'Check it again' : 'Open App info'}</button></div>` : '');
}

function listenMakerName(){
  const m = listen.maker || '';
  return m === 'oneplus' ? 'OnePlus' : m === 'iqoo' ? 'iQOO' : m ? m.charAt(0).toUpperCase() + m.slice(1) : 'Your';
}

/* ----- The welcome screen ----- */
function maybeShowListenIntro(){
  if(!listenPlugin() || Store.get(LISTEN_INTRO_KEY, '') === LISTEN_INTRO_VERSION) return;
  if(document.getElementById('listen-intro')) return;
  const el = document.createElement('div');
  el.id = 'listen-intro'; el.className = 'listen-intro';
  document.body.appendChild(el);
  renderListenIntro();
  requestAnimationFrame(() => el.classList.add('in'));
}

function renderListenIntro(){
  const el = document.getElementById('listen-intro');
  if(!el) return;
  const picky = listenPicky();
  el.innerHTML = `<div class="listen-sheet" role="dialog" aria-label="Listening in the background">
    <div class="listen-badge"><svg viewBox="0 0 24 24"><path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/></svg></div>
    <h2>${esc(say('PCC can listen in the background', 'Let PCC keep an ear out?'))}</h2>
    <p class="note">${esc(say('Messages, class changes and files from your PC arrive the moment they happen, even with PCC closed. It keeps one quiet connection open and sleeps in between, so it barely uses battery.',
      'Messages, class changes and stuff from your PC show up the second they happen, even with PCC closed. One quiet connection, mostly napping. Your battery won\'t even notice.'))}</p>
    <div class="switch-row"><div><b>Listen in the background</b><div class="note">A small "PCC is listening" notification stays in your shade while it's on.</div></div>
      <button class="toggle ${listen.on ? 'on' : ''}" aria-label="Listen in the background" onclick="setListenOn(${!listen.on})"><i></i></button></div>
    ${listen.on ? `<ol class="listen-steps">
      <li><span><b>Let PCC run in the background</b><br><span class="note">Android asks once. Say Allow, or it puts PCC to sleep to save battery.</span></span>
        ${listen.batteryFree ? '<span class="listen-ok">Done</span>' : '<button class="btn" onclick="listenAskBattery()">Allow</button>'}</li>
      ${picky ? `<li><span><b>Allow background activity</b><br><span class="note">${esc(listenMakerName())} phones stop apps on their own. Tap Open, then Battery usage, and pick Allow background activity (Smart mode still puts PCC to sleep). On some phones it's called Auto launch.</span></span>
        ${listenBgDone() ? '<span class="listen-ok">Done <button class="link" onclick="listenAutoLaunch()">Open again</button></span>' : '<button class="btn" onclick="listenAutoLaunch()">Open</button>'}</li>` : ''}
    </ol>` : ''}
    <div class="listen-actions"><button class="link" onclick="closeListenIntro()">${esc(say('Skip', 'Skip for now'))}</button>
      <button class="btn primary" onclick="closeListenIntro()">${listen.on ? 'Done' : 'Continue'}</button></div>
  </div>`;
}

function closeListenIntro(){
  Store.set(LISTEN_INTRO_KEY, LISTEN_INTRO_VERSION);
  const el = document.getElementById('listen-intro');
  if(!el) return;
  el.classList.remove('in');
  setTimeout(() => el.remove(), 260);
}

async function initListen(){
  if(!listenPlugin()) return;
  await listenRefresh();
  maybeShowListenIntro();
  // Coming back from Android's own pages (battery, auto launch): show what changed.
  document.addEventListener('visibilitychange', () => { if(!document.hidden) listenRefresh(); });
}
