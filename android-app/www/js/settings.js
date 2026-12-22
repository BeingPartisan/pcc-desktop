/* ---------- Settings, in the new look (mockups/android-v1.html) ----------
   The More page becomes Settings: a profile card, a search box, and tinted tiles; each tile slides
   in a page with that group's cards. The cards themselves are the same as before (drawn by
   renderMore and friends), just moved into their group once. Android's back button closes a group. */

const SET_GROUPS = [
  { id: 'look', n: 'Look', h: '#FFB86B', wide: true, heads: ['Look'], i: '<circle cx="12" cy="12" r="8"/><path d="M12 4a8 8 0 0 0 0 16z" fill="currentColor" stroke="none"/>',
    st: () => (typeof currentPalette === 'function' ? (currentPalette() === 'custom' ? 'Your own colour' : THEMES[currentPalette()].name) : '') + (keepSimple() ? ', plain words' : ', PCC\'s voice') },
  { id: 'you', n: 'You', h: '#FF9EC7', heads: ['You'], i: '<circle cx="12" cy="8" r="4"/><path d="M4 20a8 8 0 0 1 16 0"/>', st: () => data.settings.weatherCity || say('Name and city', 'Who are you, really') },
  { id: 'island', n: 'Island', h: '#74D3F4', heads: ['Island'], i: '<rect x="4" y="9" width="16" height="6" rx="3"/>', st: () => say('Classes and deadlines', 'Lives in your status bar') },
  { id: 'deck', n: 'Deck', h: '#FF9B82', heads: ['Deck'], i: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>', st: () => `Trackpad: ${deckPrefs().speed}` },
  { id: 'notify', n: 'Notifications', h: '#A3E27C', heads: ['Notifications'], i: '<path d="M6 16V11a6 6 0 0 1 12 0v5l2 2H4z"/><path d="M10 20h4"/>', st: () => say('Messages and listening', 'Who gets to bother you') },
  { id: 'sounds', n: 'Sounds', h: '#B49CFF', heads: ['Sounds and actions'], i: '<path d="M4 9h4l5-4v14l-5-4H4z"/><path d="M17 9a4 4 0 0 1 0 6"/>', st: () => say('Charger, battery and more', 'Beeps with personality') },
  { id: 'campus', n: 'Digiicampus', h: '#6CC7FF', heads: ['Digiicampus'], i: '<path d="M3 9l9-5 9 5-9 5z"/><path d="M7 11v5c3 2 7 2 10 0v-5"/>', st: () => campusToken() ? 'Connected' : 'Not connected' },
  { id: 'sync', n: 'Sync', h: '#5EE0D6', heads: ['Sync with your computer'], i: '<path d="M4 12a8 8 0 0 1 14-5l2 2M20 12a8 8 0 0 1-14 5l-2-2"/><path d="M20 4v5h-5M4 20v-5h5"/>',
    st: () => !sync.code ? 'Not linked' : (Object.values(sync.devices).sort((a, b) => b.seen - a.seen)[0] || {}).name || 'Linked' },
  { id: 'mail', n: 'Mail', h: '#9FB3C8', heads: ['Mail'], i: '<rect x="3" y="5" width="18" height="14" rx="3"/><path d="M4 7l8 6 8-6"/>', st: () => mail.status && mail.status.configured ? 'Signed in' : 'Not set up' },
  { id: 'about', n: 'About', h: '#FFD45E', heads: ['About'], i: '<circle cx="12" cy="12" r="8"/><path d="M12 11v5M12 8h.01"/>', st: () => appVersion ? 'Version ' + appVersion : 'PCC for Android' },
  { id: 'dev', n: 'Developer', h: '#FF8C8C', heads: ['Developer'], i: '<path d="M8 8l-4 4 4 4M16 8l4 4-4 4"/>', st: () => 'Your device only', only: () => !document.getElementById('dev-eggs').hidden },
];
const settingsUi = { built: false, open: null, q: '' };

// Once: move each "section-head + its cards" into a group box, and add the home (profile, search, tiles).
function settingsBuild(){
  if(settingsUi.built) return; settingsUi.built = true;
  const pageEl = document.querySelector('.page[data-page="more"]');
  const kids = [...pageEl.children];
  const boxes = {};
  let current = null;
  for(const el of kids){
    if(el.classList.contains('section-head')){
      const title = (el.querySelector('h2') || {}).textContent || '';
      const g = SET_GROUPS.find(x => x.heads.includes(title.trim()));
      current = g ? (boxes[g.id] = boxes[g.id] || Object.assign(document.createElement('div'), { className: 'sgrp' })) : null;
      if(current){ current.dataset.g = g.id; el.classList.add('sgrp-head'); }
    }
    if(current) current.appendChild(el);
  }
  // the Deck's own settings (new)
  const deckBox = boxes.deck = Object.assign(document.createElement('div'), { className: 'sgrp' }); deckBox.dataset.g = 'deck';
  deckBox.innerHTML = `<div class="card form-card" id="deck-set"></div>`;
  const home = document.createElement('div'); home.id = 'set-home';
  home.innerHTML = `<div class="phead" style="--h:#9FB3C8"><div class="dk-ic"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M4.2 4.2l2.1 2.1M17.7 17.7l2.1 2.1M2 12h3M19 12h3M4.2 19.8l2.1-2.1M17.7 6.3l2.1-2.1"/></svg></div><div><h2>Settings</h2><p id="set-sub"></p></div></div>
    <div class="prof card"><div class="me big" id="set-me"></div><div><b id="set-pname"></b><span id="set-psync"></span></div></div>
    <div class="search"><svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="6"/><path d="M20 20l-4-4"/></svg><input id="set-q" placeholder="Search settings" oninput="settingsUi.q=this.value; settingsTiles()"></div>
    <div class="groups" id="set-groups"></div>
    <button class="set-moon" aria-label="PCC" onclick="this.firstElementChild.poke()"><calypso-mark id="set-moon" size="44"></calypso-mark></button>
    <p class="set-foot">PCC for Android. From Partisan's workshop, with Champ.</p>`;
  const sub = document.createElement('div'); sub.id = 'set-sub-page'; sub.hidden = true;
  sub.innerHTML = `<div class="chathead"><button class="back" onclick="settingsClose()" aria-label="Back to settings"><svg viewBox="0 0 24 24"><path d="M15 6l-6 6 6 6"/></svg></button><div class="tt"><b id="set-gname"></b><span id="set-gst"></span></div></div><div id="set-gbody"></div>`;
  pageEl.innerHTML = '';
  pageEl.appendChild(home); pageEl.appendChild(sub);
  const store = document.createElement('div'); store.id = 'set-store'; store.hidden = true;
  Object.values(boxes).forEach(b => store.appendChild(b));
  pageEl.appendChild(store);
}

function settingsDraw(){
  settingsBuild();
  renderDeckSettings();
  const name = data.settings.name || '';
  meTile(document.getElementById('set-me'), 30);
  meTile(document.getElementById('set-pic-preview'), 30);
  const rm = document.getElementById('pic-remove'); if(rm) rm.hidden = !Store.get('profilePhoto', null);
  document.getElementById('set-pname').textContent = name || say('Add your name', 'Nameless legend');
  document.getElementById('set-psync').textContent = sync.code ? `Synced with ${SET_GROUPS.find(g => g.id === 'sync').st()}` : say('Not linked to a computer yet', 'Flying solo. Link your PC in Sync.');
  document.getElementById('set-sub').textContent = say('Everything, in one place.', 'Tweak away. Nothing explodes.');
  settingsTiles();
  if(settingsUi.open) settingsShow(settingsUi.open, true);
  settingsMoons();
}
// The marks breathe (rest) only while they are on screen; otherwise they hold still and cost nothing.
function settingsMoons(){
  const onHome = page === 'more' && !settingsUi.open, onAbout = page === 'more' && settingsUi.open === 'about';
  const a = document.getElementById('set-moon'), b = document.getElementById('about-moon');
  if(a) a.mood = onHome ? 'rest' : 'still';
  if(b) b.mood = onAbout ? 'rest' : 'still';
}

function settingsTiles(){
  const q = settingsUi.q.trim().toLowerCase();
  const list = SET_GROUPS.filter(g => (!g.only || g.only()) && (!q || (g.n + ' ' + g.heads.join(' ') + ' ' + (document.querySelector(`.sgrp[data-g="${g.id}"]`)?.textContent || '')).toLowerCase().includes(q)));
  document.getElementById('set-groups').innerHTML = list.map(g => `<button class="grp2${g.wide && !q ? ' wide' : ''}" style="--h:${g.h}" onclick="settingsShow('${g.id}')"><div class="dk-ic"><svg viewBox="0 0 24 24">${g.i}</svg></div><b>${g.n}</b><span>${esc(String(g.st() || ''))}</span></button>`).join('')
    || `<p class="plate-empty">${say('Nothing matches.', 'Nothing. Try another word.')}</p>`;
}

function settingsShow(id, quiet){
  const g = SET_GROUPS.find(x => x.id === id), box = document.querySelector(`.sgrp[data-g="${id}"]`);
  if(!g || !box) return;
  settingsUi.open = id;
  document.getElementById('set-gname').textContent = g.n;
  document.getElementById('set-gst').textContent = String(g.st() || '');
  const body = document.getElementById('set-gbody');
  if(box.parentElement !== body){ [...body.children].forEach(c => document.getElementById('set-store').appendChild(c)); body.appendChild(box); }
  document.getElementById('set-home').hidden = true;
  const sub = document.getElementById('set-sub-page'); sub.hidden = false;
  if(!quiet){ sub.classList.remove('in'); void sub.offsetWidth; sub.classList.add('in'); window.scrollTo({ top: 0 }); }
  settingsMoons();
}
function settingsClose(){
  settingsUi.open = null;
  document.getElementById('set-sub-page').hidden = true;
  document.getElementById('set-home').hidden = false;
  settingsTiles(); window.scrollTo({ top: 0 }); settingsMoons();
}

// The Deck's settings: trackpad speed and a buzz on taps (saved in your synced settings).
function renderDeckSettings(){
  const el = document.getElementById('deck-set'); if(!el) return;
  const p = deckPrefs();
  el.innerHTML = `<div class="field-label">Trackpad speed</div>
    <div class="dk-seg">${['slow', 'normal', 'fast'].map(s => `<button aria-selected="${p.speed === s}" onclick="data.settings.deckSpeed='${s}'; save('settings'); renderDeckSettings()">${s[0].toUpperCase() + s.slice(1)}</button>`).join('')}</div>
    <div class="switch-row"><div><b>Buzz on taps</b><div class="note">A small vibration when you click or press a key.</div></div><button class="toggle ${p.buzz ? 'on' : ''}" aria-label="Buzz on taps" onclick="data.settings.deckBuzz=${!p.buzz}; save('settings'); renderDeckSettings()"><i></i></button></div>
    <div class="note">The Deck controls your PC: trackpad and keys on the same Wi-Fi, media and actions from anywhere through sync. Your PC can turn it off in Settings › Sync devices.</div>`;
}

/* ----- Your picture (Settings › You): a small photo, kept on this phone only. No picture: the Calypso mark. ----- */
function meTile(el, markSize){
  if(!el) return;
  const pic = Store.get('profilePhoto', null), tile = el.closest('.me') || el;
  tile.classList.toggle('has-pic', !!pic); tile.classList.toggle('calypso', !pic);
  const want = pic ? 'pic:' + pic.length : 'mark';
  if(el.dataset.shows === want) return;
  el.dataset.shows = want;
  el.innerHTML = pic ? `<img src="${pic}" alt="">` : `<calypso-mark identity size="${markSize}"></calypso-mark>`;
}
function profilePhotoPicked(input){
  const f = input.files && input.files[0]; input.value = '';
  if(!f) return;
  const img = new Image(), url = URL.createObjectURL(f);
  img.onload = () => {
    // square, centred, 256 px: small enough for local storage
    const s = Math.min(img.width, img.height), c = document.createElement('canvas'); c.width = c.height = 256;
    c.getContext('2d').drawImage(img, (img.width - s) / 2, (img.height - s) / 2, s, s, 0, 0, 256, 256);
    URL.revokeObjectURL(url);
    setProfilePhoto(c.toDataURL('image/jpeg', 0.85));
  };
  img.onerror = () => { URL.revokeObjectURL(url); toast(say('Couldn\'t open that picture.', 'That picture said no. Try another one.')); };
  img.src = url;
}
function setProfilePhoto(dataUrl){
  if(dataUrl) Store.set('profilePhoto', dataUrl); else localStorage.removeItem('profilePhoto');
  toast(dataUrl ? say('Picture set.', 'Looking good.') : say('Picture removed.', 'Back to the moon.'));
  render(true);
}
