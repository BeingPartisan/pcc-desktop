/* ---------- Appearance and layout preferences ---------- */
// Everything the user can customise lives in one object, state.settings.prefs
// (saved with the rest of the settings). Two functions do the work:
//
//   applyAppearance()          - makes the live app match the preferences:
//                                sets CSS variables and data-* attributes on
//                                <html> (the stylesheet does the rest), and
//                                arranges the rail and the Today page.
//   renderAppearanceSettings() - makes the Settings controls show the
//                                current preferences.
//
// setPref(key, value) is the single way a control changes a preference: it
// saves, applies and re-renders.

const ACCENT_PRESETS = [
  { name: 'Lime',   value: '#C9F26C' },
  { name: 'Sky',    value: '#86C6FF' },
  { name: 'Violet', value: '#B9A5FF' },
  { name: 'Coral',  value: '#FF8A73' },
  { name: 'Amber',  value: '#F4B860' },
  { name: 'Mint',   value: '#7FE0C4' },
  { name: 'Pink',   value: '#FF8FC7' },
];

// The cards on Today that can be hidden and reordered.
const TODAY_CARDS = {
  classes:   { label: "Today's classes", el: 'card-today-classes',   needs: ['uni', 'timetable'] },
  timer:     { label: 'Focus timer',     el: 'card-today-timer',     needs: ['planner', 'tasks'] },
  tasks:     { label: 'Tasks',           el: 'card-today-tasks',     needs: ['planner', 'tasks'] },
  deadlines: { label: 'Deadlines',       el: 'card-today-deadlines', needs: ['planner', 'tasks'] },
  mail:      { label: 'Mail',            el: 'card-today-mail',      needs: ['inbox', 'mail'] },
};

const PREF_DEFAULTS = {
  theme: 'dark',              // 'dark' | 'light' | 'system'
  keepSimple: false,          // plain words instead of PCC's jokes (voice.js)
  classicLook: false,         // PCC 3.0 shows the "Moon and lamp" look (moon.js, moon.css); this brings back the old one.
                              // (A new name on purpose: the old preview switch, newLook, was saved off for everyone.)
  palette: 'calypso',         // colour theme (themes.js): a theme id, 'wallpaper' or 'custom' (just `accent`)
  accent: '#C9F26C',
  accentFromWindows: false,   // use the Windows accent colour instead of `accent`
  background: 'blur',         // 'blur' | 'solid' | 'image'
  density: 'comfortable',     // 'comfortable' | 'compact'
  textSize: 100,              // percent
  reduceMotion: false,
  a11yContrast: false,        // Settings > Accessibility: stronger dim text and lines
  a11yRings: false,           // focus rings even on click
  a11yBig: false,             // more room around buttons and rows
  logoText: '',               // '' shows the PCC icon; otherwise one or two characters on the accent colour
  appName: 'PCC Calypso',
  clock24: false,
  startPage: 'today',
  rememberTab: false,         // pages open on their first tab unless this is on (nav.js)
  hiddenTabs: [],             // 'page/tab' ids hidden in Settings > Pages and cards
  showStatusChips: true,
  focusMinutes: 25,
  breakMinutes: 5,
  quotesOnline: true,         // top up the quote pool from the internet (quotes.js)
  quoteKinds: ['motivation'], // which kinds of quotes: motivation, wisdom, funny, anime, animeOwn, own (quotes.js)
  quoteAnime: '',             // for animeOwn: the anime to quote, e.g. "Naruto, One Piece"
  quoteOwn: '',               // for own: your own quotes, one per line
  islandEnabled: true,        // the floating island (see island-feed.js)
  perfMode: 'balanced',       // Settings > Performance: 'saver' | 'balanced' | 'best' (see performance.js)
  perfBatterySaver: true,     // use Battery saver while on battery
  perfPauseGaming: true,      // the visualiser stops listening while a full-screen app is in front
  desktopMode: false,         // a PCC dashboard drawn on the desktop wallpaper (see desktop-feed.js)
  desktopIcons: 'left',       // which side the desktop icons are on, so the dashboard leaves them room: 'left' | 'right' | 'both'
  islandMedia: true,          // show and control what's playing
  islandPosition: 'center',   // 'left' | 'center' | 'right'
  islandShrinkBusy: true,     // with shrink / slim: stay full while a timer, call or music is on
  islandHide: 'shrink',       // when another app's window is in front: 'never' | 'fullscreen' (hide for full screen) |
                              // 'shrink' (that, and become a small handle over maximised windows) | 'maximized' (hide for both)
                              // | 'slim' (a thin strip over maximised windows) | 'hover' (invisible until the pointer comes near; native only)
  islandStyle: 'classic',     // 'classic' (black and white) | 'theme' (your colour theme; native only)
  islandBlur: false,          // frosted glass behind the island (native only; the island's default look is solid)
  islandCapture: false,       // the island's text box (note, task, sum, remind); off unless wanted
  // The native app's island (PCC 3): where and how it shows. Electron PCC ignores these.
  islandEdge: 'top',          // 'top' | 'left' | 'right' (a small tab in the middle of a side edge)
  islandAllScreens: false,    // an island on every screen
  islandTabs: ['web', 'notifications', 'shelf', 'clipboard', 'launcher', 'phone', 'call'],   // the island's extra tabs that are on (native only; Agents is opt-in)
  islandShots: true,          // screenshots land on the island's Shelf (native only)
  deckAllowed: true,          // the phone app's Deck may drive this PC (linked by sync; native only)
  islandPhoneRemote: false,   // the Phone tab's page can be a trackpad/keyboard/media remote (native only, opt-in)
  taskbarOn: false,          // PCC's own taskbar instead of Windows' (native only, opt-in)
  taskbarStyle: 'notch',     // 'notch' hangs from the bottom edge | 'island' floats above it
  taskbarDock: true,         // apps swell under the pointer
  taskbarAutoHide: true,     // steps aside for maximised windows
  taskbarStart: true,        // the Start button and Windows key open PCC's Start
  taskbarEveryScreen: true,  // a bar on each screen
  taskbarOwnScreen: false,   // each screen's bar shows only its own windows
  altTabOn: false,           // PCC's Alt+Tab instead of Windows' (native only, opt-in)
  altTabStyle: 'ring',       // 'ring' | 'polaroid' | 'spotlight'
  liveWallOn: false,         // a video looping on the wallpaper (native only, opt-in)
  liveWallBrightness: 1,     // 1 | 0.8 | 0.6 | 0.4
  liveWallBattery: false,    // hold the frame while unplugged
  islandPet: 'off',           // a pixel pet on the resting island: 'off' | 'cat' | 'dog' | 'bunny' (native only)
  islandRest: 'strip',        // when nothing's up: 'strip' (a thin bar at the top) | 'line' (a quote and the clock)
  islandPopups: true,         // Caps Lock, Copied, mic, brightness, battery and Bluetooth pop-ups
  islandLyrics: false,        // synced lyrics from LRCLIB (sends the song's title, artist and length)
  islandIgnoreApps: '',       // music from these apps (comma-separated, e.g. "chrome, msedge") stays off the island
  musicBars: true,            // little bars that move to the music in the island's line
  soundsOn: true,             // Settings > Sounds: rules that play a sound or celebrate when something happens (sounds.js)
  soundsVolume: 70,
  soundsQuiet: true,          // no sounds 11 PM to 7 AM
  islandMusicLookOn: true,    // the island itself moves with the music (the wave button on the island)
  islandMusicLook: 'wave',    // 'wave' | 'bars' | 'glow'
  islandMusicColors: 'album', // 'album' (from the cover) | 'accent' | 'rainbow'
  visualizerPlace: 'raised',  // 'raised' (just above the taskbar) | 'edge' (the screen's bottom edge)
  visualizerLayer: 'wallpaper', // 'wallpaper' (behind icons and windows) | 'top' (over every window, clicks pass through)
  visualizer: 'off',          // 'off' | 'bars' | 'wave' | 'ring' | 'nebula' | 'orbit' | 'album': music visualiser on the desktop        // a text box on the island for quick notes and tasks
  islandBreaks: true,         // glow softly after a long stretch of continuous use
  islandBreakMinutes: 90,
  workspacesEnabled: false,   // sets of Quick launch items that open together (workspaces.js)
  nudges: ['Thinking of you', 'Call me when you\'re free', 'Studying, talk later', 'Good night'], // one-tap messages on the island (moments.js)
  msgNotify: true,            // Windows notification for messages when the island is off (messages.js)
  todayCards: Object.keys(TODAY_CARDS).map(id => ({ id, visible: true })),
  pages: Object.keys(PAGES).map(id => ({ id, visible: true })),
};

let systemAccent = null;                             // Windows accent colour, once known
const customImages = { logo: null, wallpaper: null, avatar: null }; // file URLs of user-chosen images

function prefs(){ return state.settings.prefs; }
function use24Hour(){ return !!(state.settings.prefs && state.settings.prefs.clock24); }

// A saved ordered list may predate a newly added page or card: keep the
// saved order and visibility, drop unknown ids, append new ones.
function reconcileOrder(saved, ids){
  const list = (Array.isArray(saved) ? saved : []).filter(item => item && ids.includes(item.id))
    .map(item => ({ id: item.id, visible: item.visible !== false }));
  ids.forEach((id, i) => {
    if(list.some(item => item.id === id)) return;
    const after = i ? list.findIndex(item => item.id === ids[i - 1]) : -1;
    list.splice(after + 1, 0, { id, visible: true });
  });
  return list;
}

function initPrefs(){
  const saved = state.settings.prefs || {};
  const p = { ...PREF_DEFAULTS, ...saved };
  p.todayCards = reconcileOrder(saved.todayCards, Object.keys(TODAY_CARDS));
  // Before 2.10 there were ten pages; now six with tabs. An old saved order starts over in the
  // new default order, keeping a page hidden if it was hidden before.
  const OLD_IDS = ['messages', 'focus', 'study', 'academics', 'money', 'system'];
  const savedPages = Array.isArray(saved.pages) && saved.pages.some(item => item && OLD_IDS.includes(item.id))
    ? Object.keys(PAGES).map(id => ({ id, visible: (saved.pages.find(item => item.id === id) || { visible: true }).visible !== false }))
    : saved.pages;
  p.pages = reconcileOrder(savedPages, Object.keys(PAGES));
  for(const id of LOCKED_PAGES) p.pages.find(item => item.id === id).visible = true; // Today, Inbox and Uni can't be hidden
  // The logo used to default to the letter P; that default is now the PCC icon itself.
  if(saved.logoText === 'P') p.logoText = '';
  // Before the three-way islandHide there was an on/off switch.
  if('islandHideFullscreen' in saved){ if(!('islandHide' in saved)) p.islandHide = saved.islandHideFullscreen ? 'fullscreen' : 'never'; delete p.islandHideFullscreen; }
  // Before colour themes there was only the accent colour: keep it for anyone who already had PCC.
  if(Object.keys(saved).length && !('palette' in saved)) p.palette = 'custom';
  // PCC 3.0 (Calypso): everyone starts on the Calypso theme once; after that their choice stays.
  if(!localStorage.getItem('__calypsoTheme')){ p.palette = 'calypso'; if(!p.appName || p.appName === 'Personal Command Center') p.appName = 'PCC Calypso'; localStorage.setItem('__calypsoTheme', '1'); state.settings.prefs = p; Store.set('settings', state.settings); }
  state.settings.prefs = p;
  if(p.palette === 'wallpaper') loadWallpaperTheme().then(() => { applyAppearance(); renderAppearanceSettings(); pushIsland(); });
}

// Big changes redraw most of PCC: they apply under Calypso's loading screen instead of flashing (calypso.js).
const BIG_PREFS = new Set(['palette', 'theme', 'classicLook', 'density', 'hiddenTabs']);
function setPref(key, value){
  if(BIG_PREFS.has(key) && window.Calypso && JSON.stringify(prefs()[key]) !== JSON.stringify(value)) return Calypso.change(() => setPrefNow(key, value));
  setPrefNow(key, value);
}
function setPrefNow(key, value){
  prefs()[key] = value;
  Store.set('settings', state.settings);
  applyAppearance();
  renderAppearanceSettings();
  if(key === 'clock24'){ updateClock(); renderTimetable(); }
  if(key === 'keepSimple'){ applyVoice(); renderGreeting(); renderTodayAll(); renderInbox && renderInbox(); }
  if(key === 'classicLook' || key === 'palette' || key === 'theme' || key === 'accent'){ renderTimetable(); renderAcademics(); renderMoonToday(); }
  if(key === 'quotesOnline') initQuotes();
  if(key === 'quoteKinds' || key === 'quoteAnime' || key === 'quoteOwn') quotesChanged();
  if(key === 'workspacesEnabled') workspacesSwitched();
  if(key.startsWith('perf')) configurePerformance();
  else if(key.startsWith('desktop')) configureDesktop();
  else if(key.startsWith('island') || key === 'deckAllowed' || key.startsWith('visualizer') || key.startsWith('taskbar') || key.startsWith('altTab') || key.startsWith('liveWall')) configureIsland();
  else pushIsland(); // accent and clock changes show on the island too
}

function setBreakMinutes(value){
  const minutes = Math.min(240, Math.max(20, Math.round(Number(value)) || PREF_DEFAULTS.islandBreakMinutes));
  setPref('islandBreakMinutes', minutes);
}

/* ----- Applying ----- */

// Dark text on light accents, light text on dark ones.
function inkForAccent(hex){
  const n = parseInt(hex.slice(1), 16);
  const [r, g, b] = [n >> 16 & 255, n >> 8 & 255, n & 255].map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.4 ? '#151A07' : '#FFFFFF';
}

function currentAccent(){
  const p = prefs();
  if(typeof moonOn === 'function' && moonOn() && typeof moonPair === 'function') return moonPair().moon;   // the new look: the theme's moonlight (moon.js)
  if(p.palette && p.palette !== 'custom'){
    const dark = p.theme === 'dark' || (p.theme === 'system' && window.matchMedia('(prefers-color-scheme: dark)').matches);
    return themeColours(dark)[4];
  }
  const hex = p.accentFromWindows && systemAccent ? systemAccent : p.accent;
  return /^#[0-9a-f]{6}$/i.test(hex) ? hex : PREF_DEFAULTS.accent;
}

function applyAppearance(){
  const p = prefs();
  const root = document.documentElement;

  const dark = p.theme === 'dark' || (p.theme === 'system' && window.matchMedia('(prefers-color-scheme: dark)').matches);
  root.dataset.theme = dark ? 'dark' : 'light';

  const accent = currentAccent();
  root.style.setProperty('--accent', accent);
  root.style.setProperty('--accent-ink', inkForAccent(accent));
  // The rest of the theme's colours (themes.js), or the new look's moon and lamp (moon.js)
  if(typeof moonOn === 'function' && moonOn()) applyMoonLook(root, dark);
  else { clearMoonLook(root); applyThemeColours(root, dark, accent); }

  // An image background needs an image; fall back to the blur until one is chosen.
  root.dataset.background = p.background === 'image' && !customImages.wallpaper ? 'blur' : p.background;
  root.style.setProperty('--wallpaper', customImages.wallpaper ? `url("${customImages.wallpaper}")` : 'none');

  root.dataset.density = p.density;
  root.dataset.motion = p.reduceMotion ? 'reduced' : 'full';
  root.classList.toggle('a11y-contrast', !!p.a11yContrast);
  root.classList.toggle('a11y-rings', !!p.a11yRings);
  root.classList.toggle('a11y-big', !!p.a11yBig);
  root.style.setProperty('--zoom', String(p.textSize / 100));

  // Logo: your own image, else your characters, else the PCC icon.
  const logo = document.querySelector('.rail-logo');
  const logoImage = customImages.logo || (p.logoText ? '' : '../assets/icon.png');
  logo.classList.toggle('has-image', !!logoImage);
  logo.style.backgroundImage = logoImage ? `url("${logoImage}")` : '';
  logo.textContent = logoImage ? '' : p.logoText;

  const name = (p.appName || '').trim() || PREF_DEFAULTS.appName;
  document.title = name; // the window title follows this
  if(window.pcc && window.pcc.setAppName){ window.pcc.setAppName(name); window.pcc.setThemeSource(p.theme); }

  if(POMO_MINUTES.focus !== p.focusMinutes || POMO_MINUTES.break !== p.breakMinutes) setPomoMinutes(p.focusMinutes, p.breakMinutes);

  applyTodayLayout();
  applyRailLayout();
}

function applyTodayLayout(){
  const p = prefs();
  p.todayCards.forEach((item, i) => {
    const el = document.getElementById(TODAY_CARDS[item.id].el);
    el.style.order = i;
    el.style.display = item.visible && shown(...TODAY_CARDS[item.id].needs) ? '' : 'none';
  });
  if(typeof renderTodayStatus === 'function') try { renderTodayStatus(); } catch(e){}   // chips follow hidden tabs
  try { pushDesktop(); pushIsland(); } catch(e){}   // and so do Desktop mode and the island
  document.getElementById('today-status').style.display = p.showStatusChips ? '' : 'none';
}

function applyRailLayout(){
  const rail = document.querySelector('.rail');
  const spacer = rail.querySelector('.rail-spacer');
  for(const item of prefs().pages){
    const btn = rail.querySelector(`.rail-btn[data-page="${item.id}"]`);
    rail.insertBefore(btn, spacer);
    btn.style.display = item.visible ? '' : 'none';
  }
  PAGE_ORDER = prefs().pages.filter(item => item.visible).map(item => item.id);
  if(!PAGE_ORDER.includes(currentPage)) navigate('today');
}

/* ----- Things that arrive after startup ----- */

// Follow Windows when the theme is set to System.
window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => {
  if(state.settings.prefs && prefs().theme === 'system') applyAppearance();
});

async function loadAppearanceExtras(){
  if(!window.pcc || !window.pcc.getSystemAccent) return;
  [systemAccent, customImages.logo, customImages.wallpaper, customImages.avatar] = await Promise.all([
    window.pcc.getSystemAccent(), window.pcc.getCustomImage('logo'), window.pcc.getCustomImage('wallpaper'), window.pcc.getCustomImage('avatar'),
  ]);
  if(typeof renderSettingsMe === 'function') renderSettingsMe();
  applyAppearance();
}

/* ----- Settings controls ----- */

async function chooseCustomImage(kind){
  const result = await window.pcc.pickCustomImage(kind);
  if(!result.ok){ if(!result.canceled) showToast(sayAny('Could not use that image', 'Couldn’t use that image. Try another one, bro.', 'That image said no. Pick a different one.')); return; }
  customImages[kind] = result.url;
  if(kind === 'wallpaper') setPref('background', 'image');
  else { applyAppearance(); renderAppearanceSettings(); }
}

// The live wallpaper's video (native PCC): the file is picked and remembered on the PC itself.
async function showLiveWallpaperName(){
  const el = document.getElementById('livewall-name');
  if(!el || !window.pcc || !window.pcc.getLiveWallpaper) return;
  const r = await window.pcc.getLiveWallpaper();
  const remove = document.getElementById('livewall-remove-btn');
  if(remove) remove.hidden = !r.name;
  if(!r.name) return;
  el.textContent = r.missing ? `${r.name} — the file has moved or been deleted. Choose it again.` : r.name;
  el.removeAttribute('data-fun');
}

async function chooseLiveWallpaper(){
  const r = await window.pcc.pickLiveWallpaper();
  if(!r.ok) return;
  if(!prefs().liveWallOn) setPref('liveWallOn', true);
  showLiveWallpaperName();
}

async function removeLiveWallpaper(){
  await window.pcc.removeLiveWallpaper();
  setPref('liveWallOn', false);
  const el = document.getElementById('livewall-name');
  if(el) el.textContent = 'None chosen. MP4 works best. The file stays where it is, so keep it there.';
  showLiveWallpaperName();
}

async function removeCustomImage(kind){
  await window.pcc.removeCustomImage(kind);
  customImages[kind] = null;
  if(kind === 'wallpaper' && prefs().background === 'image') setPref('background', 'blur');
  else { applyAppearance(); renderAppearanceSettings(); }
}

function setLogoText(value){
  // Up to two characters; spreading keeps an emoji in one piece.
  setPref('logoText', [...value.trim()].slice(0, 2).join('') || PREF_DEFAULTS.logoText);
}

function setAccent(hex){
  prefs().accentFromWindows = false;
  prefs().palette = 'custom';   // picking a colour dot means a colour of your own
  setPref('accent', hex);
}

function setTimerPref(key, value, max){
  const minutes = Math.round(Number(value));
  if(!(minutes >= 1 && minutes <= max)){ showToast(sayAny(`Enter between 1 and ${max} minutes`, `Enter between 1 and ${max} minutes. Nice try though.`, `Between 1 and ${max} minutes, bro. Be realistic.`)); renderAppearanceSettings(); return; }
  setPref(key, minutes);
}

// Reordering and showing/hiding items in the Today-cards and pages lists.
function movePrefItem(key, index, delta){
  const list = prefs()[key];
  const target = index + delta;
  if(target < 0 || target >= list.length) return;
  [list[index], list[target]] = [list[target], list[index]];
  setPref(key, list);
}
function togglePrefItem(key, index, visible){
  const list = prefs()[key];
  list[index].visible = visible;
  if(key === 'pages' && window.Calypso) Calypso.change(() => setPrefNow(key, list));   // hiding or showing a page is a big change
  else setPref(key, list);
}

// Settings > Pages and cards > Tabs: a switch for every tab of every page on the rail.
function toggleTab(key, on){
  const hidden = new Set(prefs().hiddenTabs || []);
  if(on) hidden.delete(key); else hidden.add(key);
  const [page] = key.split('/');
  if(PAGE_TABS[page].every(t => hidden.has(page + '/' + t.id))){ showToast(say('Each page keeps at least one tab', 'Nope, a page needs at least one tab. Rules are rules.')); renderTabsList(); return; }
  setPref('hiddenTabs', [...hidden]);
  if(currentSection === page) navigate(page, currentTab); else renderPageTabs();
}
function renderTabsList(){
  const el = document.getElementById('tabs-order');
  if(!el) return;
  const hidden = prefs().hiddenTabs || [];
  el.innerHTML = Object.keys(PAGES).filter(p => PAGE_TABS[p].length > 1).map(p => PAGE_TABS[p].map(t => {
    const key = p + '/' + t.id, on = !hidden.includes(key);
    return `<div class="order-item ${on ? '' : 'off'}"><span class="order-name">${esc(PAGES[p])} › ${esc(t.name)}</span>
      <input type="checkbox" class="switch" ${on ? 'checked' : ''} onchange="toggleTab('${key}', this.checked)" aria-label="Show ${esc(PAGES[p])} ${esc(t.name)}" /></div>`;
  }).join('')).join('');
}

function renderOrderList(elId, key, labels, lockedId){
  const list = prefs()[key];
  document.getElementById(elId).innerHTML = list.map((item, i) => `
    <div class="order-item ${item.visible ? '' : 'off'}">
      <span class="order-name">${esc(labels[item.id])}</span>
      <button class="order-move" onclick="movePrefItem('${key}', ${i}, -1)" ${i === 0 ? 'disabled' : ''} aria-label="Move ${esc(labels[item.id])} up">&uarr;</button>
      <button class="order-move" onclick="movePrefItem('${key}', ${i}, 1)" ${i === list.length - 1 ? 'disabled' : ''} aria-label="Move ${esc(labels[item.id])} down">&darr;</button>
      <input type="checkbox" class="switch" ${item.visible ? 'checked' : ''} ${[].concat(lockedId || []).includes(item.id) ? 'disabled' : ''}
        onchange="togglePrefItem('${key}', ${i}, this.checked)" aria-label="Show ${esc(labels[item.id])}" />
    </div>`).join('');
}

function renderAppearanceSettings(){
  if(!document.getElementById('accent-swatches')) return;
  const p = prefs();

  // Segmented controls mark the button whose value matches the preference.
  document.querySelectorAll('.segmented[data-pref]').forEach(group => {
    const value = String(p[group.dataset.pref]);
    group.querySelectorAll('button').forEach(b => b.classList.toggle('active', b.dataset.value === value));
  });
  // Pick-several controls: every button whose value is in the list is lit.
  document.querySelectorAll('.segmented[data-multi]').forEach(group => {
    const list = Array.isArray(p[group.dataset.multi]) ? p[group.dataset.multi] : [];
    group.querySelectorAll('button').forEach(b => b.classList.toggle('active', list.includes(b.dataset.value)));
  });
  // Switches
  document.querySelectorAll('input.switch[data-pref]').forEach(input => { input.checked = !!p[input.dataset.pref]; });
  showLiveWallpaperName();
  const ignoreApps = document.getElementById('pref-island-ignore-apps');
  if(ignoreApps && document.activeElement !== ignoreApps) ignoreApps.value = p.islandIgnoreApps || '';

  const accent = currentAccent();
  const usingPreset = !p.accentFromWindows && ACCENT_PRESETS.some(a => a.value.toLowerCase() === p.accent.toLowerCase());
  document.getElementById('accent-swatches').innerHTML =
    ACCENT_PRESETS.map(a => `<button class="swatch ${!p.accentFromWindows && a.value.toLowerCase() === p.accent.toLowerCase() ? 'active' : ''}"
      style="background:${a.value}" onclick="setAccent('${a.value}')" title="${a.name}" aria-label="${a.name} accent"></button>`).join('')
    + (systemAccent ? `<button class="swatch windows ${p.accentFromWindows ? 'active' : ''}" onclick="prefs().palette = 'custom'; setPref('accentFromWindows', true)" title="Use my Windows accent colour" aria-label="Windows accent colour"></button>` : '')
    // Any other colour: a rainbow dot that opens the colour picker, shown filled once a custom colour is in use
    + `<label class="swatch custom ${!p.accentFromWindows && !usingPreset ? 'active' : ''}" ${!p.accentFromWindows && !usingPreset ? `style="background:${accent}"` : ''} title="Pick any colour"><input type="color" value="${accent}" onchange="setAccent(this.value)" aria-label="Custom accent colour" /></label>`;

  renderThemePicker();
  document.getElementById('pref-app-name').value = p.appName;
  document.getElementById('pref-logo-text').value = p.logoText;
  document.getElementById('logo-remove-btn').style.display = customImages.logo ? '' : 'none';
  const av = document.getElementById('avatar-remove-btn'); if(av) av.style.display = customImages.avatar ? '' : 'none';
  if(typeof renderSettingsMe === 'function') renderSettingsMe();
  document.getElementById('wallpaper-remove-btn').style.display = customImages.wallpaper ? '' : 'none';
  document.getElementById('wallpaper-choose-btn').textContent = customImages.wallpaper ? 'Change image…' : 'Choose image…';
  document.getElementById('pref-focus-minutes').value = p.focusMinutes;
  document.getElementById('pref-break-minutes').value = p.breakMinutes;
  document.getElementById('pref-island-break-minutes').value = p.islandBreakMinutes;

  const start = document.getElementById('pref-start-page');
  start.innerHTML = PAGE_ORDER.map(id => `<option value="${id}" ${id === p.startPage ? 'selected' : ''}>${esc(PAGES[id])}</option>`).join('');

  renderOrderList('today-cards-order', 'todayCards', Object.fromEntries(Object.entries(TODAY_CARDS).map(([id, c]) => [id, c.label])), null);
  renderOrderList('pages-order', 'pages', PAGES, LOCKED_PAGES);
  renderTabsList();
}

// Turns one of the island's extra tabs on or off (Settings > Island > Tabs).
function toggleIslandTab(id){
  const list = Array.isArray(prefs().islandTabs) ? [...prefs().islandTabs] : [];
  const i = list.indexOf(id);
  if(i >= 0) list.splice(i, 1); else list.push(id);
  setPref('islandTabs', list);
}
