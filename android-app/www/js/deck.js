/* ---------- The Deck: this phone as a remote for your PC ----------
   Linked by sync, no QR code. Opening the Deck says hello through the relay; the PC answers with its
   name, what's playing and, on the same Wi-Fi, a one-off address for a live link (plugins/DeckPlugin).
   Live link: trackpad, typing, keys, media and actions, instantly.
   No live link (not the same Wi-Fi): media keys and actions still go through the relay (a second or so);
   the trackpad and keys need the Wi-Fi.
   The PC side is windows-app/Pcc.App/Island/Deck.cs. */

const deck = {
  pc: '', id: '', np: null,
  link: 'off',          // off | looking | relay | wifi | connecting | away (PC didn't answer) | disabled
  noLan: '', lan: '',
  helloAt: 0, lookTimer: null, idleTimer: null, wired: false, shutdownTimer: null,
};
const DeckNative = () => window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Deck;

function deckPrefs(){ const s = Store.get('settings', {}) || {}; return { speed: ['slow', 'normal', 'fast'].includes(s.deckSpeed) ? s.deckSpeed : 'normal', buzz: s.deckBuzz !== false }; }
function buzz(ms = 12){ if(deckPrefs().buzz && navigator.vibrate) navigator.vibrate(ms); }

/* ----- Finding the PC ----- */
function deckOpen(){
  deckWire();
  clearTimeout(deck.idleTimer);
  if(!sync.code){ deck.link = 'off'; renderDeck(); return; }
  if(deck.link === 'wifi' || deck.link === 'connecting') { renderDeck(); return; }
  if(Date.now() - deck.helloAt < 15000 && deck.link !== 'away') { renderDeck(); return; }
  deck.helloAt = Date.now();
  deck.link = 'looking'; renderDeck();
  syncSend({ type: 'deck', act: 'hello' });
  clearTimeout(deck.lookTimer);
  deck.lookTimer = setTimeout(() => { if(deck.link === 'looking'){ deck.link = 'away'; renderDeck(); } }, 12000);
}

// Leaving the Deck: keep the link a little while (popping over to Chats and back is common).
function deckLeave(){
  clearTimeout(deck.idleTimer);
  deck.idleTimer = setTimeout(deckClose, 90000);
}
function deckClose(){
  const n = DeckNative(); if(n) n.close().catch(() => {});
  if(deck.link === 'wifi' || deck.link === 'connecting') deck.link = deck.id ? 'relay' : 'off';
  deck.helloAt = 0;
}

function deckReceived(msg){
  if(msg.to && msg.to !== sync.deviceId) return;     // another phone's Deck
  if(msg.act === 'off'){ clearTimeout(deck.lookTimer); deck.link = 'disabled'; deck.pc = msg.name || deck.pc; renderDeck(); return; }
  if(msg.act !== 'here') return;
  clearTimeout(deck.lookTimer);
  deck.pc = msg.pc || msg.name || 'Your PC'; deck.id = msg.id || msg.from || ''; deck.np = msg.np || null;
  Store.set('__deckPc', { pc: deck.pc, id: deck.id });   // the Deck widget drives this PC
  if(msg.shelf){ Store.set('__shelfUrl', msg.shelf); if(!document.getElementById('dk-shelf').hidden) shelfLoad(true); }   // the island's Shelf, no QR needed
  deck.noLan = msg.noLan || ''; deck.lan = msg.lan || '';
  deck.link = 'relay';
  if(deck.lan && DeckNative()) deckConnect();
  renderDeck();
}

async function deckConnect(){
  const n = DeckNative();
  deck.link = 'connecting'; renderDeck();
  try { await n.connect({ url: deck.lan }); deck.link = 'wifi'; }
  catch(e){ deck.link = 'relay'; deck.noLan = 'unreachable'; }
  renderDeck();
}

/* ----- Sending ----- */
// Live link: everything. Otherwise only what the relay can carry (it's slow and counts messages).
function deckSend(obj){
  if(deck.link === 'wifi'){ DeckNative().send({ text: JSON.stringify(obj) }); return true; }
  if(obj.t === 'media' && deck.id){ syncSend({ type: 'deck', act: 'media', k: obj.k, to: deck.id }); return true; }
  if(obj.t === 'do' && deck.id){ syncSend({ type: 'deck', act: 'do', a: obj.a, to: deck.id }); return true; }
  toast(deck.id ? say('The trackpad and keys need the same Wi-Fi as your PC.', 'Trackpad needs the same Wi-Fi. The internet is too slow for your cursor.') : say('Your PC isn\'t answering yet.', 'Your PC is ghosting the Deck. Is PCC open?'));
  return false;
}

/* ----- Drawing ----- */
const DECK_ACTS = [
  ['lock', 'Lock the PC', 'Right now', '#74D3F4', '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>'],
  ['focus', 'Focus timer', 'Start or pause it', '#FFB86B', '<circle cx="12" cy="12" r="8"/><path d="M12 8v4l3 2"/>'],
  ['desktop', 'Show desktop', 'Everything minimised', '#9FB3C8', '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8"/>'],
  ['screenshot', 'Screenshot', 'Sent to this phone', '#F59BC9', '<path d="M4 8V5h3M17 5h3v3M20 16v3h-3M7 19H4v-3"/><circle cx="12" cy="12" r="3"/>'],
  ['mute', 'Mute', 'Sound on or off', '#A3E27C', '<path d="M4 9h4l5-4v14l-5-4H4zM17 9l5 6M22 9l-5 6"/>'],
  ['sleep', 'Sleep', 'Hold to confirm', '#FFD45E', '<path d="M20 14A8 8 0 1 1 10 4a6 6 0 0 0 10 10z"/>', 1],
  ['shutdown', 'Shut down', 'Hold to confirm', '#FF8C8C', '<path d="M12 3v8M6.5 6.5a8 8 0 1 0 11 0"/>', 1],
];

function deckLinkText(){
  switch(deck.link){
    case 'off': return ['Not linked', say('Link this phone to your PC in More › Sync, then come back.', 'No PC linked. More › Sync, then come back and be the boss.'), ''];
    case 'looking': return ['Looking for your PC…', say('Asking through sync.', 'Knocking on its door.'), 'wait'];
    case 'away': return ['Your PC didn\'t answer', say('Is PCC open on it? Tap to try again.', 'Asleep, closed or ignoring you. Tap to try again.'), 'bad'];
    case 'disabled': return [deck.pc || 'Your PC', say('The Deck is off on this PC (Settings › Sync devices).', 'Your PC said no. Turn the Deck on in its Settings › Sync devices.'), 'bad'];
    case 'connecting': return [deck.pc, 'Connecting over Wi-Fi…', 'wait'];
    case 'wifi': return [deck.pc, 'Same Wi-Fi, linked by sync', 'ok'];
    case 'relay': return [deck.pc, deck.noLan === 'public' ? say('Through sync. Public Wi-Fi: no trackpad here.', 'Through sync. Public Wi-Fi, so no trackpad. Safety first.')
      : say('Through sync: media and actions only.', 'Through sync: media and actions only. Trackpad wants the same Wi-Fi.'), 'mid'];
  }
  return ['', '', ''];
}

function renderDeck(){
  const root = document.getElementById('deck-conn'); if(!root) return;
  const [t, s, cls] = deckLinkText();
  const label = { ok: 'Connected', mid: 'Remote', wait: '', bad: 'Retry' }[cls] || '';
  root.className = 'dk-conn ' + cls;
  root.innerHTML = `<div class="pc"><svg viewBox="0 0 24 24"><path d="M2 9a15 15 0 0 1 20 0M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0"/><circle cx="12" cy="19" r="1"/></svg></div>
    <div class="txt"><b>${esc(t)}</b><span>${esc(s)}</span></div>${label ? `<div class="dot"><i></i>${label}</div>` : '<div class="spin"></div>'}`;
  const np = deck.np, playing = !!(np && np.playing);
  document.getElementById('dk-np-t').textContent = np && np.title ? np.title : say('Nothing playing', 'Silence. Suspicious.');
  document.getElementById('dk-np-s').textContent = np && np.title ? [np.artist, np.app ? 'on ' + np.app : ''].filter(Boolean).join(' · ') : say('Media keys still work.', 'Media keys still work, go on.');
  document.getElementById('dk-play-i').innerHTML = playing ? '<path d="M8 5v14M16 5v14"/>' : '<path d="M7 5l12 7-12 7z"/>';
  const live = deck.link === 'wifi';
  document.getElementById('deck-page').classList.toggle('no-live', !live);
}

/* ----- Wiring (once) ----- */
function deckWire(){
  if(deck.wired) return; deck.wired = true;
  const $ = id => document.getElementById(id);
  const n = DeckNative();
  if(n){
    n.addListener('state', e => { if(!e.open && deck.link === 'wifi'){ deck.link = deck.id ? 'relay' : 'off'; deck.noLan = 'lost'; renderDeck(); } });
    n.addListener('message', e => { try { const m = JSON.parse(e.text); if('np' in m){ deck.np = m.np; renderDeck(); } if(m.hi){ deck.pc = m.hi; } } catch(_){} });
  }
  $('deck-conn').onclick = () => { if(['away', 'disabled', 'relay'].includes(deck.link)){ deck.helloAt = 0; deck.link = 'off'; deckOpen(); } };

  // segmented control
  document.querySelectorAll('#dk-seg button').forEach(b => b.onclick = () => {
    document.querySelectorAll('#dk-seg button').forEach(x => x.setAttribute('aria-selected', x === b));
    ['pad', 'keys', 'acts', 'shelf'].forEach(t => $('dk-' + t).hidden = t !== b.dataset.t);
    if(b.dataset.t === 'shelf') shelfLoad(false);
  });

  // media
  document.querySelectorAll('[data-media]').forEach(b => b.onclick = () => {
    buzz();
    if(deckSend({ t: 'media', k: b.dataset.media }) && b.dataset.media === 'play' && deck.np){ deck.np.playing = !deck.np.playing; renderDeck(); }
  });

  // Trackpad, like a laptop's:
  //  - one finger moves; tap = left click; two-finger tap = right click; two fingers scroll
  //  - tap, then press again and move = drag (select text, move windows); let go to drop
  //  - press and hold still for a moment, then move = drag too
  //  - or hold the Left click button with one thumb and move with the other finger
  const pad = $('dk-padarea'), speed = { slow: 1.1, normal: 1.8, fast: 2.7 };
  let pts = new Map(), moved = 0, start = 0, origin = [0, 0], maxPts = 0, acc = [0, 0], frame = 0, dragging = false, holdTimer = null, lastTap = { at: 0, x: 0, y: 0 }, buttonDown = false;
  const flush = () => { frame = 0; if(acc[0] || acc[1]){ deckSend({ t: 'm', dx: +acc[0].toFixed(1), dy: +acc[1].toFixed(1) }); acc = [0, 0]; } };
  const dot = (cls, x, y) => { const d = document.createElement('i'); d.className = cls; d.style.left = x + 'px'; d.style.top = y + 'px'; pad.appendChild(d); setTimeout(() => d.remove(), 520); };
  const startDrag = () => { if(dragging) return; flush(); dragging = true; buzz(30); deckSend({ t: 'd', down: true, b: 'l' }); pad.classList.add('drag'); };
  const endDrag = () => { if(!dragging) return; flush(); dragging = false; pad.classList.remove('drag'); deckSend({ t: 'd', down: false, b: 'l' }); };
  pad.addEventListener('contextmenu', e => e.preventDefault());   // Android's long-press menu would end the gesture
  pad.addEventListener('pointerdown', e => {
    e.preventDefault();
    if(deck.link !== 'wifi'){ deckSend({ t: 'm' }); return; }
    pad.setPointerCapture(e.pointerId);
    pts.set(e.pointerId, [e.clientX, e.clientY]);
    maxPts = Math.max(maxPts, pts.size);
    if(pts.size !== 1){ clearTimeout(holdTimer); return; }
    moved = 0; start = performance.now(); origin = [e.clientX, e.clientY]; $('dk-hint').style.opacity = 0;
    // tap, then press again close by: drag straight away
    if(!buttonDown && start - lastTap.at < 350 && Math.hypot(e.clientX - lastTap.x, e.clientY - lastTap.y) < 60){ lastTap.at = 0; startDrag(); return; }
    clearTimeout(holdTimer);
    holdTimer = setTimeout(() => { if(pts.size === 1 && !buttonDown && Math.hypot(...[...pts.values()][0].map((v, i) => v - origin[i])) < 16) startDrag(); }, 420);
  });
  pad.addEventListener('pointermove', e => {
    const p = pts.get(e.pointerId); if(!p) return;
    const dx = e.clientX - p[0], dy = e.clientY - p[1];
    pts.set(e.pointerId, [e.clientX, e.clientY]);
    moved += Math.hypot(dx, dy);
    if(pts.size >= 2){ if(e.pointerId === [...pts.keys()][0]) deckSend({ t: 's', dy: -dy / 3, dx: -dx / 3 }); return; }   // two fingers scroll
    const k = speed[deckPrefs().speed] * (1 + Math.min(Math.hypot(dx, dy) / 18, 1.2));   // faster swipes go further
    acc[0] += dx * k; acc[1] += dy * k;
    if(!frame) frame = requestAnimationFrame(flush);
    const r = pad.getBoundingClientRect();
    if(Math.random() < .35) dot('trail', e.clientX - r.left, e.clientY - r.top);
  });
  const up = e => {
    if(!pts.has(e.pointerId)) return;
    const p = pts.get(e.pointerId); pts.delete(e.pointerId);
    clearTimeout(holdTimer);
    if(pts.size) return;
    const quick = moved < 12 && performance.now() - start < 300;
    if(dragging){ endDrag(); if(quick) lastTap.at = 0; }   // tap + tap without moving = a double click (the drag's down and up)
    else if(quick && !buttonDown){
      const r = pad.getBoundingClientRect(); dot('rip', p[0] - r.left, p[1] - r.top); buzz();
      deckSend({ t: 'c', b: maxPts >= 2 ? 'r' : 'l' });
      if(maxPts < 2) lastTap = { at: performance.now(), x: p[0], y: p[1] };
    }
    maxPts = 0;
  };
  pad.addEventListener('pointerup', up); pad.addEventListener('pointercancel', up);

  // the scroll strip
  const strip = $('dk-scroll'); let sy = null;
  strip.addEventListener('pointerdown', e => { e.stopPropagation(); strip.setPointerCapture(e.pointerId); sy = e.clientY; });
  strip.addEventListener('pointermove', e => { if(sy === null) return; const d = e.clientY - sy; sy = e.clientY; deckSend({ t: 's', dy: -d / 2.5 }); });
  strip.addEventListener('pointerup', () => sy = null);

  // The click buttons press and let go like real buttons: hold Left click and move on the pad to drag.
  document.querySelectorAll('[data-click]').forEach(b => {
    const btn = b.dataset.click;
    b.addEventListener('contextmenu', e => e.preventDefault());
    b.addEventListener('pointerdown', e => { e.preventDefault(); if(!deckSend({ t: 'd', down: true, b: btn })) return; buzz(); if(btn === 'l') buttonDown = true; b.classList.add('down'); });
    const release = () => { if(!b.classList.contains('down')) return; b.classList.remove('down'); flush(); deckSend({ t: 'd', down: false, b: btn }); if(btn === 'l') buttonDown = false; };
    b.addEventListener('pointerup', release); b.addEventListener('pointercancel', release); b.addEventListener('pointerleave', release);
  });

  // keys
  // Live typing: whatever changes in the box happens on the PC as you type. New letters are typed,
  // deleted ones are backspaced, and an autocorrect swap backspaces the old word and types the new one.
  // Enter (the keyboard's or the arrow button) presses Enter on the PC and clears the box.
  const box = $('dk-type-in'); let shown = '';
  box.addEventListener('input', () => {
    const now = box.value;
    if(deck.link !== 'wifi'){ deckSend({ t: 'k' }); box.value = shown = ''; return; }
    let same = 0; while(same < shown.length && same < now.length && shown[same] === now[same]) same++;
    for(let i = shown.length; i > same; i--) deckSend({ t: 'key', k: 'back' });
    if(now.length > same) deckSend({ t: 'k', text: now.slice(same) });
    shown = now;
  });
  $('dk-type').onsubmit = e => {
    e.preventDefault();
    if(deckSend({ t: 'key', k: 'enter' })){ box.value = shown = ''; buzz(); }
  };
  document.querySelectorAll('[data-key]').forEach(b => b.onclick = () => {
    const [k, mod] = b.dataset.key.split('+').reverse();
    b.classList.add('hit'); setTimeout(() => b.classList.remove('hit'), 150); buzz(8);
    deckSend({ t: 'key', k, mod: mod || '' });
  });

  // actions
  $('dk-acts').innerHTML = DECK_ACTS.map(([a, t, s, c, ic, hold]) => `<button class="act" data-a="${a}" style="--h:${c}"><div class="dk-ic"><svg viewBox="0 0 24 24">${ic}</svg></div><b>${t}</b><span>${s}</span>${hold ? '<div class="hold"></div>' : ''}</button>`).join('')
    + `<button class="act cancel" id="dk-cancel" hidden style="--h:#FF8C8C"><b>Cancel shut down</b><span id="dk-cancel-s">10 s left</span></button>`;
  document.querySelectorAll('#dk-acts .act[data-a]').forEach(b => {
    const [a, t, , , , hold] = DECK_ACTS.find(x => x[0] === b.dataset.a);
    const fire = () => {
      if(!deckSend({ t: 'do', a })) return;
      buzz(25);
      toast({ lock: say('Locked.', 'Locked. Nobody saw anything.'), focus: say('Focus timer toggled.', 'Focus mode. Phone down. Oh wait.'), desktop: say('Desktop shown.', 'Windows yeeted.'),
        screenshot: say('Screenshot coming to this phone.', 'Snap. It\'s on its way to you.'), mute: say('Mute toggled.', 'Shhh.'), sleep: say('Your PC is going to sleep.', 'Night night, PC.'),
        shutdown: say('Shutting down in 10 seconds.', 'Shutting down in 10. Last words?') }[a]);
      if(a === 'shutdown') deckShutdownCountdown();
    };
    if(!hold){ b.onclick = fire; return; }
    let t2 = null;
    const stop = () => { clearTimeout(t2); b.classList.remove('holding'); };
    b.addEventListener('pointerdown', () => { b.classList.add('holding'); t2 = setTimeout(() => { stop(); fire(); }, 1200); });
    b.addEventListener('pointerup', () => { if(b.classList.contains('holding')) toast(say('Keep holding to ' + t.toLowerCase() + '.', 'Hold it. Commitment issues?')); stop(); });
    b.addEventListener('pointerleave', stop); b.addEventListener('pointercancel', stop);
  });
  $('dk-cancel').onclick = () => { deckSend({ t: 'do', a: 'cancel-shutdown' }); clearInterval(deck.shutdownTimer); $('dk-cancel').hidden = true; toast(say('Shut down cancelled.', 'Phew. Cancelled.')); };
}

function deckShutdownCountdown(){
  const b = document.getElementById('dk-cancel'), s = document.getElementById('dk-cancel-s');
  let left = 10; b.hidden = false; s.textContent = left + ' s left';
  clearInterval(deck.shutdownTimer);
  deck.shutdownTimer = setInterval(() => { left--; s.textContent = left + ' s left'; if(left <= 0){ clearInterval(deck.shutdownTimer); b.hidden = true; } }, 1000);
}

document.addEventListener('visibilitychange', () => { if(document.hidden) deckClose(); else if(page === 'deck') deckOpen(); });

/* ----- Deck › Shelf: the PC's Shelf inside the app (ShelfPlugin), over the same Wi-Fi ----- */
// The address comes with the Deck's hello (the PC starts its sharing), or from the island's QR code.
const ShelfNative = () => window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Shelf;
const shelfUrl = () => Store.get('__shelfUrl', '');
let shelfFiles = [], shelfBusy = false;
const shelfSize = n => n < 1024 ? n + ' B' : n < 1048576 ? Math.round(n / 1024) + ' KB' : (n / 1048576).toFixed(1) + ' MB';

async function shelfLoad(force){
  const el = document.getElementById('shelf-list'), n = ShelfNative(), url = shelfUrl();
  if(!n){ el.innerHTML = '<p class="plate-empty">The Shelf works in the installed app.</p>'; return; }
  if(!url){ el.innerHTML = `<p class="plate-empty">${say('Open the Deck on the same Wi-Fi as your PC, or scan the island\'s code.', 'Same Wi-Fi as your PC, or scan the island\'s code. Then your Shelf lands here.')}</p>`; return; }
  if(shelfBusy) return; shelfBusy = true;
  if(force || !shelfFiles.length) el.innerHTML = skeletonRows(2);
  try {
    const r = await n.list({ url });
    shelfFiles = r.files || [];
    el.innerHTML = shelfFiles.length ? shelfFiles.map(f => `<button class="shelf-row" onclick="shelfGet(${f.i})"><svg viewBox="0 0 24 24"><path d="M12 4v12M7 11l5 5 5-5M5 20h14"/></svg><span>${esc(f.name)}</span><small>${shelfSize(f.size)}</small></button>`).join('')
      : `<p class="plate-empty">${say('Nothing on the Shelf. Drop files on the island on your PC.', 'Shelf\'s empty. Drop files on the island on your PC.')}</p>`;
  } catch(e){
    const gone = String(e && e.message || e).includes('gone');
    el.innerHTML = `<p class="plate-empty">${gone ? say('That address has expired. Open the Deck again or scan the new code.', 'That link expired. Open the Deck again or scan the new code.') : say('Couldn\'t reach your PC. Same Wi-Fi?', 'Your PC isn\'t answering. Same Wi-Fi?')}</p>`;
    if(gone) localStorage.removeItem('__shelfUrl');
  } finally { shelfBusy = false; }
}
async function shelfGet(i){
  const f = shelfFiles.find(x => x.i === i); if(!f) return;
  toast(say('Downloading ' + f.name + '…', 'Grabbing ' + f.name + '…'));
  try { await ShelfNative().download({ url: shelfUrl(), i, name: f.name, open: true }); toast(say('Saved to Downloads/PCC.', 'In Downloads/PCC. Yours now.')); }
  catch(e){ toast(say('Couldn\'t download it.', 'Download failed. Same Wi-Fi?')); }
}
async function shelfUpload(input){
  const files = [...(input.files || [])]; input.value = '';
  if(!files.length || !shelfUrl()) return;
  let sent = 0;
  for(const f of files){
    if(f.size > 200 * 1024 * 1024){ toast(f.name + ' is too big (200 MB max)'); continue; }
    toast(say('Sending ' + f.name + '…', 'Yeeting ' + f.name + ' to your PC…'));
    const data = await new Promise((res, rej) => { const rd = new FileReader(); rd.onload = () => res(String(rd.result).split(',')[1] || ''); rd.onerror = rej; rd.readAsDataURL(f); });
    try { await ShelfNative().upload({ url: shelfUrl(), name: f.name, data }); sent++; } catch(e){ toast(say('Couldn\'t send ' + f.name, 'Your PC didn\'t catch ' + f.name)); return; }
  }
  if(sent) toast(sent === 1 ? say('Sent to your PC.', 'Landed on your PC.') : sent + ' files sent to your PC');
}
async function shelfText(e){
  e.preventDefault();
  const box = document.getElementById('shelf-text'), t = box.value.trim(); if(!t || !shelfUrl()) return;
  try { await ShelfNative().text({ url: shelfUrl(), text: t }); box.value = ''; toast(say('Copied on your PC.', 'Copied on your PC. Paste away.')); }
  catch(err){ toast(say('Couldn\'t send it.', 'Your PC missed that. Same Wi-Fi?')); }
}
// The island's Phone tab shows a QR code with its sharing address: scanning it here opens the Shelf.
async function shelfScan(){
  const sc = window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Scanner;
  if(!sc){ toast('Scanning works in the installed app'); return; }
  let r; try { r = await sc.scan(); } catch(e){ toast(say('The scanner isn\'t ready yet. Try again in a minute.', 'Scanner\'s still waking up. Try again in a minute.')); return; }
  if(!r || r.canceled) return;
  shelfOpenUrl(String(r.text || ''));
}
function shelfOpenUrl(u){
  if(!/^http:\/\/[\d.]+:\d+\/[\w-]+\/?$/.test(u)){ toast(say('That isn\'t the island\'s code.', 'That QR isn\'t from the island. Nice try.')); return; }
  Store.set('__shelfUrl', u.endsWith('/') ? u : u + '/');
  go('deck'); deckWire(); document.querySelector('#dk-seg [data-t="shelf"]').click();
}
