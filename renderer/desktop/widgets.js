// Desktop mode widgets: the catalogue, the presets, one renderer per widget, and the free web
// data some of them need (Open-Meteo, Frankfurter, ping and website checks). desktop.js owns the
// board (grid, edit mode) and the messages from PCC; both share the globals below.

const $ = (id) => document.getElementById(id);
const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const pad = (n) => (n < 10 ? '0' : '') + n;
const DAY_MS = 86400000;

// What PCC last sent.
let state = null, media = null, cover = '', active = true, stats = null, usage = null, battery = null, perfProfile = null;
const photoSets = {};   // card id -> { folder, files }
const photoIndex = {};  // card id -> which picture is showing

// PCC's voice: the plain line when "Keep it simple" is on, otherwise a cheeky one (steady for the day).
function say(plain, ...funny){
  if(!state || state.keepSimple || !funny.length) return plain;
  let h = 2166136261; const key = plain + '|' + funny[0] + '|' + new Date().toDateString();
  for(let i = 0; i < key.length; i++){ h ^= key.charCodeAt(i); h = Math.imul(h, 16777619); }
  return funny[(h >>> 0) % funny.length];
}

/* ================= time helpers ================= */
function timeText(ms, withAmPm = true){
  const d = new Date(ms);
  if(state && state.clock24) return `${pad(d.getHours())}:${pad(d.getMinutes())}`;
  return `${d.getHours() % 12 || 12}:${pad(d.getMinutes())}` + (withAmPm ? (d.getHours() < 12 ? ' AM' : ' PM') : '');
}
const hourText = (h) => { const hh = Math.floor(h), mm = Math.round((h - hh) * 60); const d = new Date(); d.setHours(hh, mm, 0, 0); return timeText(d.getTime()); };
const minsText = (mins) => mins >= 60 ? `${Math.floor(mins / 60)}h ${mins % 60}m` : `${Math.max(1, mins)} min`;
const durText = (ms) => { const m = Math.round((ms || 0) / 60000); return m >= 60 ? `${Math.floor(m / 60)} h ${pad(m % 60)} m` : `${m} m`; };
const startOfDay = (d = new Date()) => { const x = new Date(d); x.setHours(0, 0, 0, 0); return x; };
const dateKey = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const daysAway = (dateStr) => Math.round((new Date(dateStr + 'T00:00') - startOfDay()) / DAY_MS);
const hoursOf = (iso) => { const m = /T(\d\d):(\d\d)/.exec(iso || ''); return m ? +m[1] + m[2] / 60 : null; };

/* ================= the catalogue ================= */
const COLS = 24, ROWS = 16;
// sizes in grid cells [w, h] (the mock-up's 12 x 8 sizes, doubled)
const SZ = { S: [4, 4], M: [6, 4], W: [8, 4], T: [6, 8], L: [8, 8], Strip: [12, 2], Hero: [12, 6] };
const CATS = [['all', 'All'], ['today', 'From Today'], ['clocks', 'Clocks'], ['sky', 'Sky and weather'], ['pc', 'Your PC'], ['fun', 'Fun'], ['money', 'Money']];
const W = {
  hero:      { name: 'Big clock', cat: 'today', glass: false, min: [6, 4], sizes: ['W', 'Hero'], d: 'Time, date, weather and a hello. The main character.' },
  deadlines: { name: 'Coming up', cat: 'today', min: [4, 4], sizes: ['M', 'T'], d: 'Deadlines, sorted by how scared you should be.' },
  tasks:     { name: 'Tasks', cat: 'today', min: [4, 4], sizes: ['M', 'T'], d: 'Your open tasks, most urgent first.' },
  classes:   { name: 'Classes today', cat: 'today', min: [4, 4], sizes: ['M', 'W'], d: 'What is on now and what is next.' },
  week:      { name: 'This week', cat: 'today', min: [8, 2], sizes: ['Strip', 'W'], d: 'Seven days, with dots for deadlines.' },
  inbox:     { name: 'Mail and messages', cat: 'today', min: [6, 4], sizes: ['W', 'Strip'], d: 'Important mail and unread chats.' },
  countdowns:{ name: 'Countdowns', cat: 'today', glass: false, min: [6, 2], sizes: ['Strip', 'M'], d: 'Days until the things you care about.' },
  quote:     { name: 'Quote', cat: 'today', glass: false, min: [6, 2], sizes: ['Strip', 'W'], d: 'A line to think about. Or ignore.' },
  system:    { name: 'System', cat: 'pc', min: [6, 4], sizes: ['M', 'W'], d: 'CPU, memory and battery as rings.' },
  glance:    { name: 'At a glance', cat: 'today', min: [4, 4], sizes: ['M', 'S'], d: 'Attendance, money left, habits, streak.' },
  music:     { name: 'Now playing', cat: 'fun', min: [4, 4], sizes: ['M', 'W'], d: 'What is playing, with a little equaliser.' },
  world:     { name: 'Two cities', cat: 'clocks', min: [4, 2], sizes: ['M', 'S'], d: 'Your time and a second city. For the friend abroad.', isNew: 1, opts: 1 },
  dayclock:  { name: 'Day clock', cat: 'clocks', min: [4, 4], sizes: ['S', 'M'], d: 'The whole day as a 24-hour ring, with the sun on it.', isNew: 1 },
  analog:    { name: 'Analog clock', cat: 'clocks', min: [4, 4], sizes: ['S', 'M'], d: 'Hands. Like the old days.', isNew: 1 },
  progress:  { name: 'Progress', cat: 'clocks', min: [4, 4], sizes: ['M', 'W'], d: 'How much of the day, week, month and year is gone.', isNew: 1 },
  weather:   { name: 'Weather', cat: 'sky', min: [4, 4], sizes: ['M', 'S', 'W'], d: 'Just the weather. No lectures.', isNew: 1 },
  sunmoon:   { name: 'Sun and moon', cat: 'sky', min: [6, 4], sizes: ['M', 'W'], d: 'Sunrise, sunset and tonight\'s moon.', isNew: 1 },
  air:       { name: 'Air quality', cat: 'sky', min: [4, 4], sizes: ['M', 'S'], d: 'Should you open the window or not.', isNew: 1 },
  photos:    { name: 'Photos', cat: 'fun', min: [4, 4], sizes: ['M', 'W', 'L'], d: 'A slideshow from a folder you pick.', isNew: 1, opts: 1 },
  record:    { name: 'Spinning record', cat: 'fun', min: [6, 4], sizes: ['M', 'W'], d: 'Now playing, as a vinyl that actually spins.', isNew: 1 },
  visualiser:{ name: 'Visualiser', cat: 'fun', min: [4, 2], sizes: ['W', 'Strip'], d: 'Bars that dance while your music plays.', ex: 1 },
  words:     { name: 'Your words', cat: 'fun', glass: false, glassOpt: 1, min: [4, 2], sizes: ['Strip', 'W', 'M', 'S'], d: 'Type anything, pick a font with attitude. Your desktop, your rules.', isNew: 1, opts: 1 },
  pets:      { name: 'Desk pet', cat: 'fun', min: [4, 4], sizes: ['S', 'M'], d: 'A cat, dog or bunny that lives on your desktop.', ex: 1, opts: 1 },
  currency:  { name: 'Currency rates', cat: 'money', min: [4, 4], sizes: ['M', 'T'], d: 'Rupee against the usual suspects.', isNew: 1, opts: 1 },
  sitecheck: { name: 'Website check', cat: 'pc', min: [6, 4], sizes: ['M', 'W'], d: 'Is the site down, or is it just you?', isNew: 1, opts: 1 },
  ping:      { name: 'Ping', cat: 'pc', min: [4, 4], sizes: ['S', 'M'], d: 'How laggy the internet is right now.', isNew: 1 },
  screentime:{ name: 'Screen time', cat: 'pc', min: [6, 4], sizes: ['M', 'T'], d: 'Where today went. Brace yourself.', isNew: 1 },
  playtime:  { name: 'Play time', cat: 'pc', min: [6, 4], sizes: ['M', 'T'], d: 'Hours in games this week. No judgement. Some judgement.', isNew: 1 },
};
const x2 = (list) => list.map(c => ({ ...c, x: c.x * 2, y: c.y * 2, w: c.w * 2, h: c.h * 2 }));
// today's desktop, a bit tighter than before so there's room left for new cards
// (free: bottom left, bottom right, and the thin gutters either side of the middle column)
const DEFAULT = [
  { t: 'deadlines', x: 0, y: 0, w: 5, h: 5 }, { t: 'tasks', x: 0, y: 5, w: 5, h: 5 }, { t: 'classes', x: 0, y: 10, w: 5, h: 4 },
  { t: 'hero', x: 6, y: 0, w: 11, h: 5 }, { t: 'week', x: 6, y: 5, w: 11, h: 2 }, { t: 'inbox', x: 6, y: 7, w: 11, h: 4 },
  { t: 'countdowns', x: 6, y: 11, w: 11, h: 2 }, { t: 'quote', x: 6, y: 13, w: 11, h: 2 },
  { t: 'system', x: 18, y: 0, w: 6, h: 4 }, { t: 'glance', x: 18, y: 4, w: 6, h: 4 }, { t: 'music', x: 18, y: 8, w: 6, h: 4 },
];
const PRESETS = {
  study: { name: 'Study mode', note: 'busy', cards: DEFAULT },
  chill: { name: 'Chill', note: 'clock and vibes', cards: x2([{ t: 'hero', x: 3, y: 1, w: 6, h: 3 }, { t: 'record', x: 3, y: 4, w: 4, h: 2 }, { t: 'pets', x: 7, y: 4, w: 2, h: 2 }, { t: 'photos', x: 0, y: 0, w: 3, h: 4 }, { t: 'sunmoon', x: 9, y: 0, w: 3, h: 2 }, { t: 'weather', x: 9, y: 2, w: 3, h: 2 }, { t: 'visualiser', x: 3, y: 6, w: 6, h: 2 }, { t: 'quote', x: 0, y: 6, w: 3, h: 1 }]) },
  game:  { name: 'Game night', note: 'PC stuff', cards: x2([{ t: 'hero', x: 3, y: 0, w: 6, h: 3 }, { t: 'system', x: 0, y: 0, w: 3, h: 2 }, { t: 'ping', x: 0, y: 2, w: 3, h: 2 }, { t: 'playtime', x: 9, y: 0, w: 3, h: 4 }, { t: 'screentime', x: 0, y: 4, w: 3, h: 4 }, { t: 'sitecheck', x: 3, y: 3, w: 4, h: 2 }, { t: 'music', x: 7, y: 3, w: 2, h: 2 }, { t: 'visualiser', x: 3, y: 5, w: 6, h: 2 }, { t: 'world', x: 9, y: 4, w: 3, h: 2 }]) },
};

/* ================= small drawing helpers ================= */
const ico = {
  x: '<svg class="i" viewBox="0 0 24 24"><path d="M6 6l12 12M18 6 6 18"/></svg>',
  gear: '<svg class="i" viewBox="0 0 24 24"><circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M4.9 4.9l2.1 2.1M17 17l2.1 2.1M2 12h3M19 12h3M4.9 19.1 7 17M17 7l2.1-2.1"/></svg>',
};
const WEATHER_ICONS = {
  sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
  moon: '<path d="M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z"/>',
  partly: '<path d="M8 3v1.5M3.5 8H2M4.6 4.6l1 1M12.4 4.6l-1 1"/><path d="M5.3 10.2A3.5 3.5 0 0 1 11.6 7"/><path d="M7 20h10a4 4 0 0 0 0-8 5 5 0 0 0-9.6 1.3A3.4 3.4 0 0 0 7 20z"/>',
  cloud: '<path d="M7 19h10a4.5 4.5 0 0 0 .4-9 6 6 0 0 0-11.5 1.6A3.8 3.8 0 0 0 7 19z"/>',
  rain: '<path d="M7 15h10a4 4 0 0 0 .4-8 5.5 5.5 0 0 0-10.6 1.4A3.4 3.4 0 0 0 7 15z"/><path d="M8 18l-1 3M12 18l-1 3M16 18l-1 3"/>',
  storm: '<path d="M7 14h10a4 4 0 0 0 .4-8 5.5 5.5 0 0 0-10.6 1.4A3.4 3.4 0 0 0 7 14z"/><path d="M12 15l-2 4h3l-2 4"/>',
  snow: '<path d="M7 14h10a4 4 0 0 0 .4-8 5.5 5.5 0 0 0-10.6 1.4A3.4 3.4 0 0 0 7 14z"/><path d="M8 18h.01M12 18h.01M16 18h.01M10 21h.01M14 21h.01"/>',
  fog: '<path d="M4 10h16M6 14h12M8 18h8"/>',
};
function weatherIcon(code, day){
  const c = code;
  const key = c === 0 ? (day ? 'sun' : 'moon') : c <= 2 ? 'partly' : c === 3 ? 'cloud' : c <= 48 ? 'fog' : c <= 67 || (c >= 80 && c <= 82) ? 'rain' : c <= 77 || c === 85 || c === 86 ? 'snow' : 'storm';
  return `<svg viewBox="0 0 24 24">${WEATHER_ICONS[key]}</svg>`;
}
function weatherWords(code){
  if(code === 0) return say('Clear.', 'Clear. Jacket optional, vibes mandatory.', 'Clear skies. No excuses today.');
  if(code <= 2) return say('Partly cloudy.', 'Partly cloudy. The sun is shy.', 'Some clouds, nothing dramatic.');
  if(code === 3) return say('Cloudy.', 'Cloudy. Moody, like you before coffee.', 'Grey. Very indie film.');
  if(code <= 48) return say('Foggy.', 'Foggy. Can\'t see a thing, very mysterious.');
  if(code <= 67 || (code >= 80 && code <= 82)) return say('Rain.', 'Rain. Umbrella, bro.', 'Rain. Perfect excuse to stay in.');
  if(code <= 77 || code === 85 || code === 86) return say('Snow.', 'Snow?! Okay, now I\'m worried.');
  return say('Thunderstorm.', 'Thunderstorm. Unplug stuff, stay dry.');
}
function ring(name, pct, text, c){
  const r = 30, len = 2 * Math.PI * r, p = Math.max(0, Math.min(100, pct || 0));
  return `<div><div class="ring" style="--c:${c || 'var(--moon)'}"><svg viewBox="0 0 72 72"><circle class="bg" cx="36" cy="36" r="${r}"/><circle class="fg" cx="36" cy="36" r="${r}" stroke-dasharray="${len}" stroke-dashoffset="${len * (1 - p / 100)}"/></svg><b>${text}</b></div><div class="ring-n">${name}</div></div>`;
}
function spark(pts, c){
  if(!pts || pts.length < 2) return '';
  const max = Math.max(...pts), min = Math.min(...pts);
  return `<svg class="spark" viewBox="0 0 60 18"><path stroke="${c}" d="${pts.map((v, i) => `${i ? 'L' : 'M'}${(i * 60 / (pts.length - 1)).toFixed(1)} ${(16 - (v - min) / (max - min || 1) * 14).toFixed(1)}`).join(' ')}"/></svg>`;
}
function arcPath(cx, cy, r, a0, a1){ // degrees, clockwise on screen
  const p = a => [cx + r * Math.cos(a * Math.PI / 180), cy + r * Math.sin(a * Math.PI / 180)];
  const [sx, sy] = p(a0), [ex, ey] = p(a1); const large = ((a1 - a0 + 360) % 360) > 180 ? 1 : 0;
  return `M${sx.toFixed(2)} ${sy.toFixed(2)} A${r} ${r} 0 ${large} 1 ${ex.toFixed(2)} ${ey.toFixed(2)}`;
}
function moonPhase(d){ return (((d - Date.UTC(2000, 0, 6, 18, 14)) / 864e5 / 29.530588) % 1 + 1) % 1; }
function moonSVG(f){
  const r = 22, c = Math.cos(2 * Math.PI * f), rx = Math.abs(c) * r, waxing = f < .5;
  const limb = waxing ? 1 : 0, term = waxing ? (c > 0 ? 0 : 1) : (c > 0 ? 1 : 0);
  return `<svg viewBox="-26 -26 52 52"><circle r="${r}" fill="#1C2636"/><path fill="#F3EBDD" d="M0 ${-r} A${r} ${r} 0 0 ${limb} 0 ${r} A${rx.toFixed(2)} ${r} 0 0 ${term} 0 ${-r}Z"/><circle r="${r}" fill="none" stroke="rgba(255,255,255,.12)"/></svg>`;
}
const AVATAR_HUES = [28, 200, 150, 280, 340, 90, 50, 250];
function hueOf(name){ let h = 0; for(const ch of String(name || '?')) h = (h * 31 + ch.charCodeAt(0)) >>> 0; return AVATAR_HUES[h % AVATAR_HUES.length]; }
const av = (name) => `<span class="av" style="background:hsl(${hueOf(name)} 70% 72%)">${esc(String(name || '?').trim().charAt(0).toUpperCase() || '?')}</span>`;
const lbl = (left, side = '', cls = '') => `<div class="lbl"><span>${left}</span>${side ? `<span class="side ${cls}">${side}</span>` : ''}</div>`;
const empty = (text) => `<div class="empty">${text}</div>`;
const SWATCH = ['var(--moon)', 'var(--lamp)', 'var(--ok)', 'var(--alarm)', 'var(--faint)'];

/* ---------- desk pets: soft shading, blinking, breathing, a tail that swishes; asleep at night, bobbing to music ---------- */
let petSeq = 0;
const PET_LOOK = {
  cat:   { fur: ['#EEF2F7', '#BAC5D1', '#8794A4'], belly: ['#FFFFFF', '#DCE3EA'], mark: '#7A8798', inner: '#F2A7A0', eye: ['#F9DE7E', '#D99A2B', '#8A5A14'] },
  dog:   { fur: ['#F7C188', '#DC8B44', '#A9591F'], belly: ['#FFF7EA', '#F1DABB'], mark: '#9A4F1B', inner: '#FFE3C6', eye: ['#5A3A22', '#2A1A10', '#120A05'] },
  bunny: { fur: ['#FFFFFF', '#ECE7F3', '#C7BED6'], belly: ['#FFFFFF', '#F4F0F8'], mark: '#B9AFCB', inner: '#F6B3C3', eye: ['#5B4A6E', '#2B2236', '#120E18'] },
};
function petSVG(kind, mood){
  const L = PET_LOOK[kind], id = 'pt' + (++petSeq), F = `url(#${id}f)`, B = `url(#${id}b)`;
  const asleep = mood === 'asleep';
  const defs = `<defs>
    <radialGradient id="${id}f" cx="38%" cy="28%" r="80%"><stop offset="0" stop-color="${L.fur[0]}"/><stop offset=".55" stop-color="${L.fur[1]}"/><stop offset="1" stop-color="${L.fur[2]}"/></radialGradient>
    <radialGradient id="${id}b" cx="50%" cy="35%" r="65%"><stop offset="0" stop-color="${L.belly[0]}"/><stop offset="1" stop-color="${L.belly[1]}"/></radialGradient>
    <radialGradient id="${id}e" cx="45%" cy="40%" r="60%"><stop offset="0" stop-color="${L.eye[0]}"/><stop offset=".7" stop-color="${L.eye[1]}"/><stop offset="1" stop-color="${L.eye[2]}"/></radialGradient>
    <radialGradient id="${id}c" cx="50%" cy="30%" r="70%"><stop offset="0" style="stop-color:var(--lamp)" stop-opacity=".55"/><stop offset="1" style="stop-color:var(--lamp)" stop-opacity=".12"/></radialGradient>
  </defs>`;
  const ground = `<ellipse cx="80" cy="141" rx="50" ry="6" fill="#000" opacity=".3"/><ellipse class="p-cushion" cx="80" cy="134" rx="56" ry="12" fill="url(#${id}c)"/><ellipse cx="80" cy="131" rx="44" ry="5" fill="#fff" opacity=".06"/>`;
  const tail = {
    cat: `<g class="p-tail"><path d="M106 126 C136 124 144 96 128 82 C121 76 113 82 118 89 C127 100 122 116 103 117Z" fill="${F}"/><path d="M121 86 C126 90 127 96 126 100" fill="none" stroke="${L.mark}" stroke-opacity=".55" stroke-width="2.4" stroke-linecap="round"/><path d="M125 108 C122 112 117 114 112 115" fill="none" stroke="${L.mark}" stroke-opacity=".55" stroke-width="2.4" stroke-linecap="round"/></g>`,
    dog: `<g class="p-tail"><path d="M104 112 C128 112 136 90 122 82 C110 76 102 90 114 95" fill="none" stroke="${F}" stroke-width="13" stroke-linecap="round"/><circle cx="113" cy="94" r="6" fill="${B}"/></g>`,
    bunny: `<g class="p-tail"><circle cx="111" cy="121" r="10" fill="${B}"/><circle cx="108" cy="118" r="4" fill="#fff" opacity=".7"/></g>`,
  }[kind];
  const body = `<path d="M50 133 C40 112 46 88 62 80 C72 75 88 75 98 80 C114 88 120 112 110 133 Z" fill="${F}"/>
    <path d="M66 133 C62 112 68 92 80 89 C92 92 98 112 94 133Z" fill="${B}"/>
    <ellipse cx="67" cy="132" rx="10.5" ry="6" fill="${B}"/><ellipse cx="93" cy="132" rx="10.5" ry="6" fill="${B}"/>
    <path d="M64 130v4M69 130v4M90 130v4M95 130v4" stroke="${L.mark}" stroke-opacity=".5" stroke-width="1.2" stroke-linecap="round"/>`;
  const ears = {
    cat: `<g class="p-ear l"><path d="M51 54 Q48 22 59 17 Q70 25 77 40Z" fill="${F}"/><path d="M56 47 Q55 29 60 25 Q67 31 70 41Z" fill="${L.inner}"/></g>
          <g class="p-ear r"><path d="M109 54 Q112 22 101 17 Q90 25 83 40Z" fill="${F}"/><path d="M104 47 Q105 29 100 25 Q93 31 90 41Z" fill="${L.inner}"/></g>`,
    dog: `<g class="p-ear l"><path d="M50 52 Q46 24 56 16 Q68 24 74 40Z" fill="${F}"/><path d="M55 46 Q53 28 58 23 Q65 30 68 41Z" fill="${L.inner}"/></g>
          <g class="p-ear r"><path d="M110 52 Q114 24 104 16 Q92 24 86 40Z" fill="${F}"/><path d="M105 46 Q107 28 102 23 Q95 30 92 41Z" fill="${L.inner}"/></g>`,
    bunny: `<g class="p-ear l"><path d="M62 42 C50 10 56 -12 64 -10 C73 -8 74 18 72 40Z" fill="${F}"/><path d="M64 38 C57 12 60 -4 64 -3 C69 -2 69 18 68 37Z" fill="${L.inner}"/></g>
            <g class="p-ear r"><path d="M98 42 C110 12 112 -8 104 -10 C95 -11 88 16 88 40Z" fill="${F}"/><path d="M96 38 C104 14 106 -1 102 -3 C97 -4 93 16 92 37Z" fill="${L.inner}"/></g>`,
  }[kind];
  const head = kind === 'bunny'
    ? `<path d="M50 64 C50 44 63 36 80 36 C97 36 110 44 110 64 C110 78 98 88 80 88 C62 88 50 78 50 64Z" fill="${F}"/><ellipse cx="80" cy="74" rx="15" ry="10" fill="${B}"/>`
    : `<path d="M47 63 C47 43 62 34 80 34 C98 34 113 43 113 63 C113 75 106 83 96 86 Q80 91 64 86 C54 83 47 75 47 63Z" fill="${F}"/>`
      + (kind === 'dog' ? `<path d="M56 70 C58 60 70 58 80 66 C90 58 102 60 104 70 C102 82 92 88 80 88 C68 88 58 82 56 70Z" fill="${B}"/><circle cx="68" cy="50" r="2.6" fill="${B}"/><circle cx="92" cy="50" r="2.6" fill="${B}"/>`
        : `<ellipse cx="80" cy="73" rx="14" ry="9" fill="${B}"/><path d="M80 37v9M73 39l2 7M87 39l-2 7" stroke="${L.mark}" stroke-width="2.6" stroke-linecap="round"/>`);
  const eyeY = kind === 'bunny' ? 62 : 60, ex = kind === 'dog' ? 12 : 13;
  const eye = (cx) => kind === 'cat'
    ? `<ellipse cx="${cx}" cy="${eyeY}" rx="7" ry="7.6" fill="url(#${id}e)"/><ellipse cx="${cx}" cy="${eyeY}" rx="2" ry="6.2" fill="#121212"/><circle cx="${cx + 2.4}" cy="${eyeY - 2.8}" r="1.9" fill="#fff"/>`
    : `<circle cx="${cx}" cy="${eyeY}" r="${kind === 'dog' ? 4.6 : 6.4}" fill="url(#${id}e)"/><circle cx="${cx + 1.6}" cy="${eyeY - 1.8}" r="${kind === 'dog' ? 1.5 : 2.1}" fill="#fff"/><circle cx="${cx - 1.8}" cy="${eyeY + 2}" r=".9" fill="#fff" opacity=".7"/>`;
  const eyes = asleep
    ? `<path d="M${80 - ex - 6} ${eyeY + 1} Q${80 - ex} ${eyeY + 5} ${80 - ex + 6} ${eyeY + 1}M${80 + ex - 6} ${eyeY + 1} Q${80 + ex} ${eyeY + 5} ${80 + ex + 6} ${eyeY + 1}" stroke="#3A3440" stroke-width="2.2" fill="none" stroke-linecap="round"/>`
    : `<g class="p-eyes">${eye(80 - ex)}${eye(80 + ex)}</g>`;
  const face = {
    cat: `<path d="M77 69 h6 l-3 3.4z" fill="#E88A8A" stroke="#E88A8A" stroke-width="1" stroke-linejoin="round"/><path d="M80 72.5v2 M80 74.5q-3 3-6 1 M80 74.5q3 3 6 1" stroke="#4A5462" stroke-width="1.4" fill="none" stroke-linecap="round"/>
          <path d="M63 72 L42 68 M63 75.5 L43 78 M97 72 L118 68 M97 75.5 L117 78" stroke="#fff" stroke-opacity=".75" stroke-width="1" stroke-linecap="round"/>`,
    dog: `<ellipse cx="80" cy="70" rx="5.5" ry="4" fill="#1E140E"/><ellipse cx="78.5" cy="68.8" rx="1.8" ry="1" fill="#fff" opacity=".5"/><path d="M80 74v3 M80 77q-4 4-8 1 M80 77q4 4 8 1" stroke="#3A2414" stroke-width="1.5" fill="none" stroke-linecap="round"/>`
      + (asleep ? '' : `<path class="p-tongue" d="M76.5 79 q3.5 9 7 0z" fill="#F28B9A"/>`),
    bunny: `<path class="p-nose" d="M77 71 h6 l-3 3z" fill="#F08FA8" stroke="#F08FA8" stroke-width="1" stroke-linejoin="round"/><path d="M80 74v2.5 M80 76.5q-2.5 2.5-5 .8 M80 76.5q2.5 2.5 5 .8" stroke="#8A7A9C" stroke-width="1.3" fill="none" stroke-linecap="round"/>`,
  }[kind];
  const blush = `<ellipse cx="${80 - ex - 7}" cy="${eyeY + 10}" rx="5" ry="3" fill="#F49A9A" opacity=".4"/><ellipse cx="${80 + ex + 7}" cy="${eyeY + 10}" rx="5" ry="3" fill="#F49A9A" opacity=".4"/>`;
  const zzz = asleep ? `<g class="p-zzz"><text x="112" y="34">z</text><text x="121" y="23">z</text><text x="131" y="12">Z</text></g>` : '';
  return `<svg class="pet-svg ${kind} ${mood || ''}" viewBox="0 -14 160 160" preserveAspectRatio="xMidYMax meet">${defs}${ground}${tail}<g class="p-body">${body}<g class="p-head">${ears}${head}${eyes}${face}${blush}</g></g>${zzz}</svg>`;
}
function petMood(){
  const h = new Date().getHours();
  if(h < 6 || h >= 23) return 'asleep';
  if(media && media.status === 'playing' && active) return 'vibing';
  return '';
}

/* ---------- sun and moon: a little sky that follows the time of day ---------- */
function skyColours(hrs, rise, set){
  const near = (a) => Math.abs(hrs - a) < 1.1;
  if(near(rise) || near(set)) return ['#29386A', '#C9708A', '#F2A66B'];
  if(hrs > rise && hrs < set) return ['#3F78C8', '#7FB1E8', '#BFDDF7'];
  return ['#0B1226', '#16204A', '#26346A'];
}
function sunMoonScene(hrs, sun, f){
  const up = hrs > sun.rise && hrs < sun.set, t = Math.min(1, Math.max(0, (hrs - sun.rise) / (sun.set - sun.rise)));
  const P0 = [16, 92], P1 = [120, -40], P2 = [224, 92];
  const at = (k) => [0, 1].map(i => (1 - k) * (1 - k) * P0[i] + 2 * (1 - k) * k * P1[i] + k * k * P2[i]);
  const [sx, sy] = at(t), sky = skyColours(hrs, sun.rise, sun.set), night = !up && !(Math.abs(hrs - sun.rise) < 1.1 || Math.abs(hrs - sun.set) < 1.1);
  const id = 'sk' + (++petSeq);
  const stars = night ? [[30, 18], [62, 34], [92, 12], [150, 26], [186, 14], [206, 40], [118, 44], [48, 56]].map(([x, y], i) => `<circle class="twinkle" style="animation-delay:${i * .4}s" cx="${x}" cy="${y}" r="${i % 3 ? .9 : 1.4}" fill="#fff"/>`).join('') : '';
  return `<svg class="sky" viewBox="0 0 240 110" preserveAspectRatio="xMidYMid slice"><defs>
      <linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${sky[0]}"/><stop offset=".65" stop-color="${sky[1]}"/><stop offset="1" stop-color="${sky[2]}"/></linearGradient>
      <radialGradient id="${id}s"><stop offset="0" stop-color="#FFF6D6"/><stop offset=".35" stop-color="#FFD36B"/><stop offset="1" stop-color="#FFB347" stop-opacity="0"/></radialGradient>
      <radialGradient id="${id}m"><stop offset="0" stop-color="#F6F0E2" stop-opacity=".55"/><stop offset="1" stop-color="#F6F0E2" stop-opacity="0"/></radialGradient></defs>
    <rect width="240" height="110" fill="url(#${id})"/>${stars}
    <path d="M16 92 Q120 -40 224 92" fill="none" stroke="#fff" stroke-opacity=".35" stroke-width="1.2" stroke-dasharray="2 5"/>
    ${up ? `<path d="M16 92 Q120 -40 224 92" fill="none" stroke="#FFE2A0" stroke-opacity=".9" stroke-width="1.6" pathLength="100" stroke-dasharray="${(t * 100).toFixed(1)} 100"/>` : ''}
    ${up ? `<circle cx="${sx.toFixed(1)}" cy="${sy.toFixed(1)}" r="22" fill="url(#${id}s)"/><circle cx="${sx.toFixed(1)}" cy="${sy.toFixed(1)}" r="7.5" fill="#FFF3C4"/>` : ''}
    ${night ? `<circle cx="188" cy="30" r="20" fill="url(#${id}m)"/><g transform="translate(188 30) scale(.42)">${moonDisc(f)}</g>` : ''}
    <path d="M0 96 C30 84 52 88 78 94 C104 100 126 84 156 86 C186 88 206 96 240 90 V110 H0Z" fill="#0A1020" opacity=".55"/>
    <path d="M0 102 C40 94 70 100 110 104 C150 108 190 96 240 100 V110 H0Z" fill="#070B16" opacity=".8"/></svg>`;
}
// The moon's face: lit part, a few craters, a soft rim. Drawn at radius 22 around 0,0.
function moonDisc(f){
  const r = 22, c = Math.cos(2 * Math.PI * f), rx = Math.abs(c) * r, waxing = f < .5;
  const limb = waxing ? 1 : 0, term = waxing ? (c > 0 ? 0 : 1) : (c > 0 ? 1 : 0), id = 'mn' + (++petSeq);
  const lit = `M0 ${-r} A${r} ${r} 0 0 ${limb} 0 ${r} A${rx.toFixed(2)} ${r} 0 0 ${term} 0 ${-r}Z`;
  return `<defs><radialGradient id="${id}" cx="40%" cy="35%" r="70%"><stop offset="0" stop-color="#FFFBF0"/><stop offset="1" stop-color="#E4D9C2"/></radialGradient><clipPath id="${id}c"><path d="${lit}"/></clipPath></defs>
    <circle r="${r}" fill="#1A2234"/><path fill="url(#${id})" d="${lit}"/>
    <g clip-path="url(#${id}c)" fill="#B9AC92" opacity=".45"><circle cx="-7" cy="-6" r="4.5"/><circle cx="8" cy="5" r="3.2"/><circle cx="-2" cy="11" r="2.4"/><circle cx="11" cy="-10" r="2"/><circle cx="-12" cy="6" r="1.8"/></g>
    <circle r="${r}" fill="none" stroke="#fff" stroke-opacity=".12"/>`;
}
const dur = (h) => { const m = Math.max(0, Math.round(h * 60)); return m >= 60 ? `${Math.floor(m / 60)}h ${m % 60}m` : `${m}m`; };

/* ---------- ping: a live line, quality at a glance ---------- */
function pingQuality(v){
  if(v == null) return ['…', 'var(--muted)'];
  if(v < 0) return [say('Offline', 'Offline'), 'var(--alarm)'];
  if(v < 40) return [say('Great', 'Cracked'), 'var(--ok)'];
  if(v < 80) return [say('Good', 'Solid'), 'var(--moon)'];
  if(v < 150) return [say('Okay', 'Meh'), 'var(--lamp)'];
  return [say('Laggy', 'Laggy'), 'var(--alarm)'];
}
function pingChart(h, colour){
  const pts = h.slice(-40); if(pts.length < 2) return '<div class="pchart"></div>';
  const ok = pts.filter(v => v >= 0), max = Math.max(60, ...ok) * 1.15, W = 200, H = 60, step = W / (pts.length - 1);
  const xy = pts.map((v, i) => [i * step, v < 0 ? H : H - (v / max) * (H - 6) - 3]);
  const line = xy.map(([x, y], i) => `${i ? 'L' : 'M'}${x.toFixed(1)} ${y.toFixed(1)}`).join(' ');
  const id = 'pg' + (++petSeq), [lx, ly] = xy[xy.length - 1];
  const lost = pts.map((v, i) => v < 0 ? `<rect x="${(i * step - 1.5).toFixed(1)}" y="${H - 8}" width="3" height="8" rx="1" fill="var(--alarm)"/>` : '').join('');
  return `<div class="pchart"><svg viewBox="0 0 ${W} ${H}" preserveAspectRatio="none"><defs><linearGradient id="${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" style="stop-color:${colour}" stop-opacity=".45"/><stop offset="1" style="stop-color:${colour}" stop-opacity="0"/></linearGradient></defs>
    <path d="M0 ${H * .33} H${W} M0 ${H * .66} H${W}" stroke="var(--line)" stroke-width=".6" vector-effect="non-scaling-stroke"/>
    <path d="${line} L${W} ${H} L0 ${H}Z" fill="url(#${id})"/><path d="${line}" fill="none" style="stroke:${colour}" stroke-width="1.8" vector-effect="non-scaling-stroke" stroke-linejoin="round"/>${lost}</svg>
    <i class="pdot" style="left:${(lx / W * 100).toFixed(2)}%;top:${(ly / H * 100).toFixed(2)}%;background:${colour}"></i></div>`;
}

/* ---------- your words: any text, set quietly on the wallpaper (big type, no card) ---------- */
// [key, name, rough width of one letter in em (spacing included), uppercase?]
const WORD_STYLES = [
  ['spaced', 'Spaced', 1.02, true], ['editorial', 'Editorial', .46, false], ['stacked', 'Stacked', .74, true], ['outline', 'Outline', .78, true],
  ['mono', 'Mono', .92, true], ['magazine', 'Magazine', .7, false], ['soft', 'Soft', .5, false],
];
const WORD_COLOURS = [['paper', '#F3F1EC'], ['lamp', 'var(--lamp)'], ['moon', 'var(--moon)'], ['rose', '#F4C2CF'], ['sage', '#BFDCC8'], ['ink', '#141821']];
function wordsColour(o){ const c = WORD_COLOURS.find(([k]) => k === o.colour); return c ? c[1] : '#F3F1EC'; }

function petLine(kind, name){
  const n = esc(name || 'Biscuit'), h = new Date().getHours();
  if(stats && stats.cpu > 85) return say(`${n} is here.`, `${n} says the PC is cooking. Literally.`);
  if(h < 5) return say(`${n} is asleep.`, `${n} went to bed hours ago. Just saying.`);
  return say(`${n} is here.`, ...({
    cat: [`${n} is judging your open tabs.`, `${n} sat on the keyboard. That typo is theirs now.`],
    dog: [`${n} thinks you deserve a walk. And a snack. Mostly the snack.`, `${n} is very proud of you. For no reason.`],
    bunny: [`${n} ate a cable. Just kidding. Probably.`, `${n} is doing zoomies. Mentally.`],
  }[kind] || [`${n} is here.`]));
}

/* ================= renderers: card -> html ================= */
const R = {
  hero(){
    const now = new Date(), c24 = state && state.clock24, hr = now.getHours();
    const h = c24 ? pad(hr) : String(hr % 12 || 12);
    const g = hr < 5 ? say('Still up', 'Still up? Go sleep, owl', 'Bro, it’s literally night') : hr < 12 ? say('Good morning', 'Rise and grind', 'Morning, sunshine') : hr < 17 ? say('Good afternoon', 'Afternoon, legend', 'Post-lunch nap o’clock') : hr < 21 ? say('Good evening', 'Evening, hero', 'Evening, yaar') : say('Good night', 'Night mode on', 'Sleep soon, okay?');
    const w = state && state.weather;
    return `<div class="hero shadowtext"><div class="big">${h}<i>:</i>${pad(now.getMinutes())}${c24 ? '' : `<small>${hr < 12 ? 'AM' : 'PM'}</small>`}</div>
      <div class="date"><span>${now.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' })}</span>${w ? `<span class="w">${weatherIcon(w.code, w.day)}${Math.round(w.temp)}° ${esc(w.text)}</span>` : ''}</div>
      <div class="hi">${hello(g)}</div>${nextPill()}</div>`;
  },
  deadlines(){
    const items = (state && state.deadlines) || [];
    if(!items.length) return lbl(say('Coming up', 'Deadlines incoming')) + empty(say('Nothing due. Nice.', 'Nothing due. Suspicious, but enjoy it.', 'No deadlines. Is this… peace?'));
    const late = items.filter(a => daysAway(a.date) < 0).length, today = items.filter(a => daysAway(a.date) === 0).length;
    const side = late ? say(`${late} overdue`, `${late} overdue, yikes`) : today ? `${today} today` : '';
    return lbl(say('Coming up', 'Deadlines incoming', 'Doom approaching'), side, late ? 'bad' : 'hot') + items.slice(0, 8).map(a => {
      const n = daysAway(a.date), date = new Date(a.date + 'T00:00');
      const when = n < 0 ? say(`Was due ${n === -1 ? 'yesterday' : `${-n} days ago`}`, `Was due ${n === -1 ? 'yesterday' : `${-n} days ago`}, oops`) : n === 0 ? 'Today' : n === 1 ? 'Tomorrow' : date.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'short' });
      const badge = n < 0 ? `<b>${-n}</b><small>LATE</small>` : `<b>${pad(date.getDate())}</b><small>${date.toLocaleDateString('en-GB', { month: 'short' }).toUpperCase()}</small>`;
      return `<div class="row"><div class="badge ${n < 0 ? 'late' : n === 0 ? 'today' : n <= 2 ? 'soon' : ''}">${badge}</div><div class="tx"><div class="tt ell">${esc(a.title)}</div><div class="sub ${n < 0 ? 'alarm' : n === 0 ? 'lamp' : ''}">${when}</div></div></div>`;
    }).join('');
  },
  tasks(){
    const tasks = (state && state.tasks) || [], n = (state && state.taskCount) || 0;
    if(!tasks.length) return lbl(say('Tasks', 'Stuff to do (eventually)')) + empty(say('No open tasks.', 'No tasks. Go touch some grass.', 'Task list: empty. Legend behaviour.'));
    return lbl(say('Tasks', 'Stuff to do (eventually)', 'The to-do pile'), say(`${n} open`, `${n} open, no pressure`, `${n} open, chalo`))
      + tasks.map(t => `<div class="row"><span class="circ ${esc(t.priority || '')}"></span><div class="tx tt ell">${esc(t.text)}</div></div>`).join('')
      + (n > tasks.length ? `<div class="more">and ${n - tasks.length} more</div>` : '');
  },
  classes(){
    const list = (state && state.classes) || [], now = Date.now();
    const title = say('Classes today', 'Classes today, unfortunately', 'Today’s lectures, sigh');
    if(!list.length) return lbl(title) + empty(say('No classes today.', 'No classes today. Holiday energy.', 'Zero classes. Don’t waste it.'));
    const ahead = list.filter(c => now < c.end);
    if(!ahead.length) return lbl(title) + empty(say('All done for today', 'All done for today. Go touch some grass', 'Classes over. You survived, damn bro'));
    return lbl(title, `${ahead.length} left`) + ahead.slice(0, 6).map((c, i) => {
      const on = now >= c.start;
      const when = on ? '<span class="lamp">now</span>' : i === 0 ? `in ${minsText(Math.round((c.start - now) / 60000))}` : esc(c.room || '');
      return `<div class="row cls ${on ? 'now' : i === 0 ? 'next' : ''}"><span class="t">${timeText(c.start, false)}</span><div class="tx tt ell">${esc(c.subject)}</div><span class="time">${when}</span></div>`;
    }).join('');
  },
  week(){
    const today = startOfDay(), monday = new Date(today); monday.setDate(today.getDate() - ((today.getDay() + 6) % 7));
    const due = {}; for(const d of (state && state.deadlines) || []) due[d.date] = (due[d.date] || 0) + 1;
    const classDay = ((state && state.classes) || []).length ? dateKey(today) : '';
    return `<div class="week">` + Array.from({ length: 7 }, (_, i) => {
      const d = new Date(monday); d.setDate(monday.getDate() + i); const key = dateKey(d);
      const cls = key === dateKey(today) ? 'today' : d < today ? 'past' : '';
      const dots = (key === classDay ? '<i class="c"></i>' : '') + Array.from({ length: Math.min(3, due[key] || 0) }, () => '<i></i>').join('');
      return `<div class="day ${cls}"><div class="wd">${d.toLocaleDateString(undefined, { weekday: 'short' })}</div><div class="dn">${d.getDate()}</div><div class="dots">${dots}</div></div>`;
    }).join('') + `</div>`;
  },
  inbox(){
    const rows = [];
    for(const m of (state && state.mail) || []) rows.push(`<div class="row">${av(m.from)}<div class="tx"><div class="tt ell">${m.toYou ? '<span class="tag">To you</span>' : ''}${esc(m.subject)}</div><div class="sub ell">${esc(m.from)}</div></div><span class="time">Mail</span></div>`);
    for(const m of (state && state.messages) || []) rows.push(`<div class="row">${av(m.from)}<div class="tx"><div class="tt ell">${esc(m.from)}</div><div class="sub ell">${esc(m.text)}</div></div><span class="time">${m.at ? timeText(m.at) : ''}</span></div>`);
    for(const p of (state && state.presence) || []) rows.push(`<div class="row">${av(p.from)}<div class="tx"><div class="tt ell">${esc(p.from)} is ${p.state === 'break' ? say('on a break', 'chilling') : say('focusing', 'locked in')}</div><div class="sub">${p.until ? 'until ' + timeText(p.until) : ''}</div></div></div>`);
    const n = ((state && state.mailCount) || 0) + ((state && state.unread) || 0);
    const title = say('Mail and messages', 'People want you', 'Mail and messages, Mr. Popular');
    if(!rows.length) return lbl(title) + empty(say('Nothing new.', 'Inbox zero. Who even are you?', 'Nobody wants anything. Enjoy it.'));
    return lbl(title, n ? `${n} unread` : '', 'hot') + rows.slice(0, 5).join('');
  },
  countdowns(){
    const list = ((state && state.countdowns) || []).slice(0, 4);
    if(!list.length) return empty(say('No countdowns yet.', 'No countdowns. Nothing to look forward to? Add one in PCC.'));
    return `<div class="tiles">` + list.map(c => `<div class="tile glass ${c.soon ? 'soon' : ''}"><div class="n">${c.days === 0 ? 'Today' : `${c.days}<small>${c.days === 1 ? 'day' : 'days'}</small>`}</div><div class="w ell">${esc(c.title)}</div></div>`).join('') + `</div>`;
  },
  quote(){
    if(!state || !state.quote) return `<div class="quote shadowtext"><div class="q">${say('Small steps still count.', 'Small steps still count. Even the tiny ones.')}</div><div class="by">PCC</div></div>`;
    return `<div class="quote shadowtext"><div class="q">“${esc(state.quote)}”</div>${state.quoteAuthor ? `<div class="by">${esc(state.quoteAuthor)}</div>` : ''}</div>`;
  },
  system(){
    const title = say('System', 'How’s the PC holding up', 'PC vitals');
    if(state && state.systemStats === false) return lbl(title) + empty('This PC is hidden in Settings.');
    if(!stats) return lbl(title) + `<div class="rings grow">${ring('CPU', 0, '–')}${ring('Memory', 0, '–')}${ring('Battery', 0, '–')}</div>`;
    const b = stats.battery || battery, net = navigator.onLine ? `↓ ${speed(stats.down)}  ↑ ${speed(stats.up)}` : say('offline', 'offline, rip wifi');
    const third = b && !b.none ? ring(b.charging ? 'Charging' : perfProfile && perfProfile.savingForBattery ? 'Battery saver' : 'Battery', b.percent, `${b.percent}%`, !b.charging && b.percent <= 20 ? 'var(--alarm)' : 'var(--ok)') : ring('Power', 100, '<small>plugged in</small>', 'var(--ok)');
    return lbl(title, net) + `<div class="rings grow">${ring('CPU', stats.cpu, `${stats.cpu}%`, stats.cpu > 85 ? 'var(--alarm)' : '')}${ring('Memory', stats.memory, `${stats.memory}%`, stats.memory > 90 ? 'var(--alarm)' : '')}${third}</div>`;
  },
  glance(){
    const cells = [], s = state || {};
    if(s.attendance) cells.push({ n: `${Math.round(s.attendance.pct)}%`, w: 'Attendance', cls: s.attendance.pct < s.attendance.target ? 'bad' : '' });
    if(s.budget) cells.push({ n: `${s.budget.left < 0 ? '-' : ''}₹${Math.abs(s.budget.left).toLocaleString('en-IN')}`, w: s.budget.left < 0 ? say('Over budget', 'Over budget, bro chill') : say('Left to spend', 'Left to spend (wisely?)'), cls: s.budget.left < 0 ? 'bad' : '' });
    if(s.habits && s.habits.total) cells.push({ n: `${s.habits.done}/${s.habits.total}`, w: say('Habits today', 'Habits today, keep going'), cls: '' });
    if(s.habits && s.habits.streak) cells.push({ n: s.habits.streak, w: say('Day streak', 'Day streak, on fire'), cls: 'hot' });
    if(s.mailCount) cells.push({ n: s.mailCount, w: say('Important mail', 'Important mail, ugh'), cls: '' });
    if(s.unread) cells.push({ n: s.unread, w: say('Unread messages', 'Unread, reply na'), cls: '' });
    if(!cells.length) return empty(say('Nothing to show yet.', 'Nothing to glance at. Very zen.'));
    const shown = cells.slice(0, 4);
    return `<div class="stats n${shown.length}">${shown.map(c => `<div class="stat"><div class="n ${c.cls}">${esc(c.n)}</div><div class="w ell">${esc(c.w)}</div></div>`).join('')}</div>`;
  },
  music(){
    const m = media, on = m && m.status && m.status !== 'none' && m.title, playing = on && m.status === 'playing' && active;
    if(!on) return lbl(say('Now playing', 'Vibing to')) + empty(say('Nothing playing.', 'Silence. Put something on, bro.', 'No music. The cat is bored.'));
    return `<div class="${playing ? 'playing' : ''}" style="display:contents">` + lbl(m.status === 'playing' ? say('Now playing', 'Vibing to', 'Now bumping') : say('Paused', 'Paused (vibe on hold)'), esc(m.app || ''))
      + `<div class="track"><div class="cover" ${cover ? `style="background-image:url('${esc(cover)}')"` : ''}></div><div class="tx" style="min-width:0"><div class="tt ell" style="font-size:15px;font-weight:500">${esc(m.title)}</div><div class="sub ell">${esc(m.artist || '')}</div></div></div>`
      + `<div class="eq">${EQ}</div></div>`;
  },
  world(c){
    const o = c.o || {}, tz = o.tz || 'Europe/London', label = o.label || cityOfZone(tz), now = new Date();
    let other = '–', diff = '';
    try {
      other = now.toLocaleTimeString(state && state.clock24 ? 'en-GB' : 'en-US', { timeZone: tz, hour: 'numeric', minute: '2-digit', hour12: !(state && state.clock24) });
      const there = new Date(now.toLocaleString('en-US', { timeZone: tz })), off = Math.round((there - new Date(now.toLocaleString('en-US'))) / 36e5 * 2) / 2;
      diff = off === 0 ? 'same time' : `${off > 0 ? '+' : ''}${off} h`;
    } catch(e){ other = '??'; diff = say('unknown zone', 'that zone doesn’t exist, bro'); }
    return `<div class="wc"><div class="c"><b>${timeText(now.getTime(), false)}</b><span>Here</span></div><div class="c"><b>${other.replace(/\s?[AP]M$/i, '')}</b><span class="ell">${esc(label)} · ${diff}</span></div></div>`;
  },
  dayclock(){
    const d = new Date(), hrs = d.getHours() + d.getMinutes() / 60, ang = h => h / 24 * 360 + 90, cx = 60, cy = 60;
    const sun = sunTimes(), hand = ang(hrs) * Math.PI / 180;
    let marks = ''; for(let i = 0; i < 24; i++){ const a = ang(i) * Math.PI / 180, r1 = i % 6 ? 47 : 44; marks += `<line class="mk ${i % 6 ? '' : 'big'}" x1="${cx + r1 * Math.cos(a)}" y1="${cy + r1 * Math.sin(a)}" x2="${cx + 50 * Math.cos(a)}" y2="${cy + 50 * Math.sin(a)}"/>`; }
    const lab = [[0, '0'], [6, '6'], [12, '12'], [18, '18']].map(([h, t]) => { const a = ang(h) * Math.PI / 180; return `<text class="tlab" x="${cx + 37 * Math.cos(a)}" y="${cy + 37 * Math.sin(a)}">${t}</text>`; }).join('');
    const day = hrs > sun.rise && hrs < sun.set;
    return `<div class="svgfill"><svg viewBox="0 0 120 120"><circle cx="60" cy="60" r="55" fill="none" stroke="color-mix(in srgb, var(--moon) 25%, transparent)" stroke-width="6"/>
      <path d="${arcPath(cx, cy, 55, ang(sun.rise), ang(sun.set))}" fill="none" stroke="var(--lamp)" stroke-width="6" stroke-linecap="round" opacity=".9"/>${marks}${lab}
      <line x1="${cx}" y1="${cy}" x2="${cx + 50 * Math.cos(hand)}" y2="${cy + 50 * Math.sin(hand)}" stroke="var(--lamp)" stroke-width="2"/>
      <circle cx="${cx + 55 * Math.cos(hand)}" cy="${cy + 55 * Math.sin(hand)}" r="4.5" fill="var(--lamp)" stroke="#0B1220" stroke-width="1.5"/>
      <text class="ctext" x="60" y="66">${timeText(d.getTime(), false)}</text><text class="ctext2" x="60" y="78">${day ? 'daylight' : 'night'}</text></svg></div>`;
  },
  analog(){
    const d = new Date(), s = d.getSeconds(), m = d.getMinutes() + s / 60, h = d.getHours() % 12 + m / 60;
    const hand = (deg, len, cls) => { const a = (deg - 90) * Math.PI / 180; return `<line class="${cls}" x1="60" y1="60" x2="${60 + len * Math.cos(a)}" y2="${60 + len * Math.sin(a)}"/>`; };
    let marks = ''; for(let i = 0; i < 60; i++){ const a = i * 6 * Math.PI / 180, big = i % 5 === 0; marks += `<line class="mk ${big ? 'big' : ''}" x1="${60 + (big ? 44 : 48) * Math.cos(a)}" y1="${60 + (big ? 44 : 48) * Math.sin(a)}" x2="${60 + 51 * Math.cos(a)}" y2="${60 + 51 * Math.sin(a)}"/>`; }
    return `<div class="svgfill"><svg viewBox="0 0 120 120"><circle class="face-c" cx="60" cy="60" r="55"/>${marks}${hand(h * 30, 28, 'hh')}${hand(m * 6, 40, 'mh')}${(perfProfile && !perfProfile.idleAnims) ? '' : hand(s * 6, 46, 'sh')}<circle cx="60" cy="60" r="3.5" fill="var(--lamp)" stroke="none"/></svg></div>`;
  },
  progress(){
    const n = new Date(), day = (n - startOfDay(n)) / 864e5;
    const wk = (((n.getDay() + 6) % 7) + day) / 7, mo = (n.getDate() - 1 + day) / new Date(n.getFullYear(), n.getMonth() + 1, 0).getDate();
    const yr = (n - new Date(n.getFullYear(), 0, 1)) / (new Date(n.getFullYear() + 1, 0, 1) - new Date(n.getFullYear(), 0, 1));
    const row = (k, v, c) => `<div class="pr"><span>${k}</span><div class="bar"><i style="width:${(v * 100).toFixed(1)}%;--c:${c}"></i></div><span>${Math.floor(v * 100)}%</span></div>`;
    return lbl('Progress', say('', 'time flies')) + `<div class="prog grow">${row('Day', day, 'var(--moon)')}${row('Week', wk, 'var(--moon)')}${row('Month', mo, 'var(--moon)')}${row(n.getFullYear(), yr, 'var(--lamp)')}</div>`
      + `<div class="quip">${say(`The year is ${Math.floor(yr * 100)}% done.`, `The year is ${Math.floor(yr * 100)}% done. Where did it go? Nobody knows.`)}</div>`;
  },
  weather(){
    const why = Web.why(); if(why) return lbl('Weather') + empty(why);
    const wx = Web.wx; if(!wx || !wx.current) return lbl('Weather', esc(Web.city())) + empty(say('Checking the sky…', 'Asking the clouds…'));
    const cur = wx.current, hours = nextHours(wx, 5);
    return lbl('Weather', esc(Web.city())) + `<div class="wx">${weatherIcon(cur.weather_code, cur.is_day)}<div style="min-width:0"><div class="temp">${Math.round(cur.temperature_2m)}°</div><div class="sub" style="font-size:12.5px;color:var(--muted)">${weatherWords(cur.weather_code)}</div></div></div>`
      + (hours.length ? `<div class="hours">${hours.map(h => `<div><span>${h.t}</span>${h.v}°</div>`).join('')}</div>` : '');
  },
  sunmoon(){
    const n = new Date(), hrs = n.getHours() + n.getMinutes() / 60, sun = sunTimes(), f = moonPhase(n);
    const lit = Math.round((1 - Math.cos(2 * Math.PI * f)) / 2 * 100), name = f < .03 || f > .97 ? 'New moon' : f < .22 ? 'Waxing crescent' : f < .28 ? 'First quarter' : f < .47 ? 'Waxing gibbous' : f < .53 ? 'Full moon' : f < .72 ? 'Waning gibbous' : f < .78 ? 'Last quarter' : 'Waning crescent';
    const up = hrs > sun.rise && hrs < sun.set;
    const note = up ? say(`${dur(sun.set - hrs)} of daylight left`, `${dur(sun.set - hrs)} of sun left. Go outside. Or don't.`)
      : hrs < sun.rise ? say(`Sunrise in ${dur(sun.rise - hrs)}`, `Sunrise in ${dur(sun.rise - hrs)}. Sleep, maybe?`)
      : say(`Sunrise in ${dur(24 - hrs + sun.rise)}`, `Sun clocked out. Back in ${dur(24 - hrs + sun.rise)}.`);
    return `<div class="sm2"><div class="skybox">${sunMoonScene(hrs, sun, f)}<div class="sky-l">${up ? 'Sun is up' : say('Sun is down', 'Sun is off duty')}</div></div>
      <div class="moon2"><svg viewBox="-28 -28 56 56">${moonDisc(f)}</svg><b>${name}</b><span>${lit}% lit</span></div>
      <div class="sunrow"><span><svg viewBox="0 0 24 24"><path d="M12 3v6M8.5 6.5 12 3l3.5 3.5M4 17h16M6 21h12M7 13a5 5 0 0 1 10 0"/></svg>${hourText(sun.rise)}</span><span class="mid">${note}</span><span><svg viewBox="0 0 24 24"><path d="M12 9V3M8.5 5.5 12 9l3.5-3.5M4 17h16M6 21h12M7 13a5 5 0 0 1 10 0"/></svg>${hourText(sun.set)}</span></div></div>`;
  },
  air(){
    const why = Web.why(); if(why) return lbl('Air quality') + empty(why);
    const a = Web.aq; if(!a) return lbl('Air quality', esc(Web.city())) + empty(say('Sniffing the air…', 'Sniffing the air… (metaphorically)'));
    const v = Math.round(a.us_aqi || 0), col = v <= 50 ? 'var(--ok)' : v <= 100 ? '#D9E97A' : v <= 150 ? 'var(--lamp)' : 'var(--alarm)';
    const words = v <= 50 ? say('Good. Open a window.', 'Good. Open the window, breathe it in.') : v <= 100 ? say('Okay for most people.', 'Okay-ish. Your lungs will cope.') : v <= 150 ? say('Not great. Go easy outside.', 'Meh. Maybe skip the run. (You were going to anyway.)') : v <= 200 ? say('Unhealthy. Stay in if you can.', 'Bad. Windows shut, Netflix on.') : say('Very unhealthy. Stay inside.', 'Yikes. Stay in. Seriously.');
    return lbl('Air quality', esc(Web.city())) + `<div class="aq"><div class="n" style="color:${col}">${v}</div><div class="sub" style="font-size:12.5px;color:var(--muted)">${words}</div></div>`
      + `<div class="scale"><i style="left:${Math.min(98, v / 300 * 100).toFixed(0)}%"></i></div><div class="kv"><span>PM2.5 <b>${Math.round(a.pm2_5 || 0)}</b></span><span>PM10 <b>${Math.round(a.pm10 || 0)}</b></span><span>Ozone <b>${Math.round(a.ozone || 0)}</b></span></div>`;
  },
  photos(c){
    const set = photoSets[c.id];
    if(!set || !set.files || !set.files.length) return `<div class="photos" style="display:flex">${empty(set && set.folder ? say('No pictures in that folder.', 'That folder has zero pictures. Bold.') : say('Pick a folder: Edit layout, then the gear on this card.', 'No photos yet. Edit layout, hit the gear, pick a folder.'))}</div>`;
    const n = set.files.length, i = (photoIndex[c.id] || 0) % n;
    // only the current picture and the next one load; the rest wait their turn
    return `<div class="photos">${set.files.map((f, k) => `<div class="ph ${k === i ? 'on' : ''}" ${k === i || k === (i + 1) % n ? `style="background-image:url('${esc(f)}')"` : `data-bg="${esc(f)}"`}></div>`).join('')}<div class="ph-cap ell">${esc(folderName(set.folder))}</div></div>`;
  },
  record(){
    const m = media, on = m && m.status && m.status !== 'none' && m.title, playing = on && m.status === 'playing' && active;
    return `<div class="rec ${playing ? 'playing' : ''}"><div class="vinyl ${cover ? 'art' : ''}" ${cover ? `style="--art:url('${esc(cover)}')"` : ''}></div><div class="tx" style="min-width:0">`
      + (on ? `<div class="lbl" style="margin-bottom:4px"><span>${playing ? 'Now spinning' : say('Paused', 'On pause')}</span></div><div class="tt ell">${esc(m.title)}</div><div class="sub ell">${esc(m.artist || '')}</div>`
            : `<div class="lbl" style="margin-bottom:4px"><span>Record</span></div><div class="sub">${say('Nothing playing.', 'Nothing on the turntable. Play something.')}</div>`) + `</div></div>`;
  },
  visualiser(){
    const playing = media && media.status === 'playing' && active;
    return `<span class="vis-l">${playing ? 'Visualiser' : say('Visualiser (waiting for music)', 'Visualiser (silence is not a vibe)')}</span><div class="${playing ? 'playing' : ''}" style="display:contents"><div class="vis">${VIS}</div></div>`;
  },
  pets(c){
    const o = c.o || {}, kind = ['cat', 'dog', 'bunny'].includes(o.kind) ? o.kind : 'cat';
    const mood = petMood();
    return `<div class="pet"><div class="say">${petLine(kind, o.name)}</div><div class="stage">${petSVG(kind, mood)}</div>${o.name ? `<div class="pname">${esc(o.name)}</div>` : ''}</div>`;
  },
  words(c){
    const o = c.o || {}, text = (o.text || '').trim(), cap = (o.caption || '').trim();
    if(!text) return `<div class="words empty-w">${say('Your words go here. Edit layout, hit the gear.', 'Say something. Edit layout, hit the gear.')}</div>`;
    const st = WORD_STYLES.find(([k]) => k === o.style) || WORD_STYLES[0], [key, , em] = st;
    let lines = text.split('\n');
    if(key === 'stacked') lines = lines.flatMap(l => l.split(/\s+/)).filter(Boolean).slice(0, 6);
    const longest = Math.max(...lines.map(l => l.length), 2);
    // as big as the card allows: by the longest line (width) and the number of lines (height)
    const size = `min(${(88 / (longest * em)).toFixed(2)}cqw, ${((cap ? 62 : 74) / (lines.length * (key === 'stacked' ? .9 : 1.05))).toFixed(2)}cqh)`;
    const body = key === 'magazine'
      ? lines.map(l => { const [first, ...rest] = l.split(/\s+/); return `<span class="ln"><em>${esc(first)}</em>${rest.length ? ' <span class="rest">' + esc(rest.join(' ')) + '</span>' : ''}</span>`; }).join('')
      : lines.map(l => `<span class="ln">${esc(l)}</span>`).join('');
    const align = o.align === 'left' ? 'left' : o.align === 'right' ? 'right' : 'center';
    return `<div class="words w-${key} a-${align}" style="--wc:${wordsColour(o)};--ws:${size}"><div class="wt">${body}</div>${cap ? `<div class="wcap">${esc(cap)}</div>` : ''}</div>`;
  },
  currency(c){
    const codes = fxCodes(c), fx = Web.fx[codes.join(',')];
    if(!codes.length) return lbl('₹ rates') + empty(say('Add currency codes: Edit layout, then the gear.', 'No currencies picked. Edit layout, hit the gear.'));
    if(!fx) return lbl('₹ rates') + empty(say('Fetching rates…', 'Counting money…'));
    if(fx.error) return lbl('₹ rates') + empty(say('Couldn’t get rates. Offline?', 'Rates refused to load. Money is shy today.'));
    return lbl('₹ rates', fx.date ? new Date(fx.date + 'T00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short' }) : '') + `<div class="fx">` + codes.filter(k => fx.rate[k]).map(k => {
      const ch = fx.chg[k], up = ch >= 0, val = fx.rate[k];
      return `<div class="row"><span class="code">${k}</span><span class="v">₹${val >= 10 ? val.toFixed(2) : val.toFixed(3)}</span>${spark(fx.hist[k], up ? 'var(--ok)' : 'var(--alarm)')}<span class="chg ${ch == null ? 'faint' : up ? 'ok' : 'alarm'}">${ch == null ? '' : (up ? '+' : '') + ch.toFixed(2)}</span></div>`;
    }).join('') + `</div>`;
  },
  sitecheck(c){
    const sites = siteList(c);
    if(!sites.length) return lbl('Website check') + empty(say('Add sites: Edit layout, then the gear on this card.', 'No sites to stalk yet. Edit layout, hit the gear.'));
    const down = sites.filter(s => Web.sites[s] && Web.sites[s].up === false).length;
    return lbl('Website check', down ? `${down} down` : '', 'bad') + sites.map(s => {
      const r = Web.sites[s], st = !r ? 'wait' : r.up ? '' : 'down', mins = r && r.since ? minsText(Math.round((Date.now() - r.since) / 60000)) : '';
      const sub = !r ? 'checking…' : r.up ? 'Up' : say(`Down${mins ? ' for ' + mins : ''}`, `Down${mins ? ' for ' + mins : ''}. It’s not you.`);
      return `<div class="row site"><span class="st ${st}"></span><div class="tx"><div class="tt ell">${esc(s.replace(/^https?:\/\//, '').replace(/\/$/, ''))}</div><div class="sub ${st === 'down' ? 'alarm' : ''}">${sub}</div></div><span class="time">${r && r.up ? r.ms + ' ms' : ''}</span></div>`;
    }).join('');
  },
  ping(){
    const h = Web.ping, last = h.length ? h[h.length - 1] : null, [q, colour] = pingQuality(last);
    const ok = h.filter(v => v >= 0), avg = ok.length ? Math.round(ok.reduce((a, b) => a + b, 0) / ok.length) : null;
    const jitter = ok.length > 1 ? Math.round(ok.slice(1).reduce((a, v, i) => a + Math.abs(v - ok[i]), 0) / (ok.length - 1)) : null;
    const lost = h.length ? Math.round(h.filter(v => v < 0).length / h.length * 100) : null;
    const words = last == null ? say('Measuring…', 'Measuring the lag…') : last < 0 ? say('No connection.', 'No internet. Touch grass, I guess.') : last < 60 ? say('Smooth.', 'Smooth. Blame your aim, not the Wi-Fi.') : last < 150 ? say('A bit slow.', 'A bit laggy. Acceptable. Barely.') : say('Laggy.', 'Laggy. Someone is downloading something.');
    return `<div class="ping2">${lbl('Ping', '<i class="live"></i>1.1.1.1')}
      <div class="top"><div class="n">${last == null ? '–' : last < 0 ? '×' : last}<small>${last != null && last >= 0 ? 'ms' : ''}</small></div><span class="q" style="--qc:${colour}">${q}</span></div>
      <div class="sub">${words}</div>${pingChart(h, colour)}
      <div class="pstats"><span>avg <b>${avg == null ? '–' : avg + ' ms'}</b></span><span>jitter <b>${jitter == null ? '–' : jitter + ' ms'}</b></span><span>lost <b>${lost == null ? '–' : lost + '%'}</b></span></div></div>`;
  },
  screentime(){
    const t = usage && usage.today;
    if(!t) return lbl('Screen time', 'today') + empty(say('Counting…', 'Counting your screen time. Brace yourself.'));
    if(!t.total) return lbl('Screen time', 'today') + empty(say('Nothing yet today.', 'Zero screen time so far. Fresh start.'));
    const top = (t.apps || []).slice(0, 3), rest = Math.max(0, t.total - top.reduce((s, a) => s + a.ms, 0));
    const parts = top.map((a, i) => ({ name: a.name, ms: a.ms, c: SWATCH[i] })).concat(rest > 60000 ? [{ name: 'Other', ms: rest, c: SWATCH[4] }] : []);
    const diff = t.yesterday ? Math.round((t.total - t.yesterday) / 60000) : null;
    const line = diff == null || diff === 0 ? say('Today so far.', 'Today so far. No judgement. Yet.') : diff > 0 ? say(`${minsText(diff)} more than yesterday.`, `${minsText(diff)} more than yesterday. Bold.`) : say(`${minsText(-diff)} less than yesterday.`, `${minsText(-diff)} less than yesterday. Look at you, growing.`);
    return lbl('Screen time', 'today') + `<div class="big2">${durText(t.total)}</div><div class="sub" style="font-size:12px;color:var(--muted)">${line}</div>`
      + `<div class="stack">${parts.map(p => `<i style="width:${(p.ms / t.total * 100).toFixed(1)}%;background:${p.c}"></i>`).join('')}</div><div class="legend">${parts.map(p => `<div class="row"><span class="sw" style="background:${p.c}"></span><span class="tx ell">${esc(p.name)}</span><span class="h">${durText(p.ms)}</span></div>`).join('')}</div>`;
  },
  playtime(){
    const w = usage && usage.week;
    if(!w) return lbl('Play time', 'this week') + empty(say('Counting…', 'Counting your gaming hours…'));
    const games = (w.games || []).slice(0, 4);
    if(!games.length) return lbl('Play time', 'this week') + empty(say('No games this week.', 'No games this week. Who even are you?', 'Zero hours in games. Productive king.'));
    const total = w.total || games.reduce((s, g) => s + g.ms, 0), max = games[0].ms || 1;
    return lbl('Play time', 'this week') + `<div class="big2">${durText(total)}</div><div class="sub" style="font-size:12px;color:var(--muted);margin-bottom:8px">${say('In games this week.', 'In games this week. No judgement. Some judgement.', 'Gaming this week. Your aim had better be improving.')}</div>`
      + `<div class="legend">${games.map(g => `<div class="row"><span class="gico" style="background:hsl(${hueOf(g.name)} 60% 66%)">${esc(g.name.charAt(0).toUpperCase())}</span><div class="tx"><div style="display:flex;justify-content:space-between;gap:8px;font-size:12.5px"><span class="ell">${esc(g.name)}</span><span class="h">${durText(g.ms)}</span></div><div class="gamebar"><i style="width:${(g.ms / max * 100).toFixed(0)}%"></i></div></div></div>`).join('')}</div>`;
  },
};
// widgets that change by themselves: redrawn every second (clocks) or every minute
const LIVE_SECOND = ['hero', 'analog'];
const LIVE_MINUTE = ['world', 'dayclock', 'progress', 'sunmoon', 'classes', 'deadlines', 'week', 'pets', 'sitecheck'];

const EQ = Array.from({ length: 14 }, (_, i) => `<i style="--h:${(0.4 + 0.6 * Math.abs(Math.sin(i * 1.7))).toFixed(2)}; animation-delay:-${(i * 0.13 % 1.1).toFixed(2)}s; animation-duration:${(0.75 + (i * 7 % 5) / 10).toFixed(2)}s"></i>`).join('');
const VIS = Array.from({ length: 28 }, (_, i) => `<i style="--h:${(.25 + Math.abs(Math.sin(i * 1.7)) * .75).toFixed(2)}; animation-delay:-${(i * .13 % 1.1).toFixed(2)}s"></i>`).join('');

function speed(bytes){ const bits = (bytes || 0) * 8; return bits >= 1e6 ? `${(bits / 1e6).toFixed(bits >= 1e7 ? 0 : 1)} Mbps` : `${Math.round(bits / 1e3)} kbps`; }
function folderName(f){ return String(f || '').split(/[\\/]/).filter(Boolean).pop() || ''; }
function cityOfZone(tz){ return (tz.split('/').pop() || tz).replace(/_/g, ' '); }

// "Sleep soon, okay?" + name -> "Sleep soon, okay, Andy?"
function hello(g){
  if(!state || !state.name) return esc(g);
  const end = /[?!]$/.test(g) ? g.slice(-1) : '';
  return `${esc(end ? g.slice(0, -1) : g)}, <b>${esc(state.name)}</b>${end}`;
}

// The one thing to know next: a running timer, the class on now or next, or the nearest deadline.
function nextPill(){
  if(!state) return '';
  const now = Date.now(), t = state.timer, cls = (state.classes || []).find(c => now < c.end);
  let html = '';
  if(t && t.running && t.endsAt){
    const left = Math.max(0, Math.round((t.endsAt - now) / 1000));
    html = `<span class="k">${t.mode === 'focus' ? say('Focusing', 'Locked in') : say('On a break', 'Chilling')}</span><b>${pad(Math.floor(left / 60))}:${pad(left % 60)}</b><span class="k">left</span>`;
  } else if(cls && now >= cls.start){
    html = `<span class="k">Now</span><b class="t">${esc(cls.subject)}</b><span class="k">until ${timeText(cls.end)}</span>`;
  } else if(cls){
    html = `<span class="k">Next</span><b class="t">${esc(cls.subject)}</b><span class="k">in ${minsText(Math.round((cls.start - now) / 60000))}${cls.room ? ' · ' + esc(cls.room) : ''}</span>`;
  } else {
    const d = (state.deadlines || []).find(x => daysAway(x.date) >= 0);
    if(d){ const n = daysAway(d.date); html = `<span class="k">Due ${n === 0 ? 'today' : n === 1 ? 'tomorrow' : `in ${n} days`}</span><b class="t">${esc(d.title)}</b>`; }
  }
  return html ? `<div class="nextpill glass"><span class="dot"></span>${html}</div>` : '';
}

/* ================= free web data ================= */
// Only fetched for widgets that are on the board, and never while a window covers the desktop.
const Web = {
  geo: null, wx: null, aq: null, fx: {}, ping: [], sites: {}, at: {},
  city(){ return (state && (state.weatherCity || (state.weather && state.weather.city))) || ''; },
  why(){
    if(state && state.weatherHidden) return say('Weather is hidden in Settings.', 'Weather is hidden in Settings. Mystery mode.');
    if(!this.city()) return say('Set your city in Settings > General.', 'Where even are you? Set your city in Settings > General.');
    return '';
  },
  due(key, every){ const t = this.at[key] || 0; if(Date.now() - t < every) return false; this.at[key] = Date.now(); return true; },
  async place(){
    const city = this.city(); if(!city) return null;
    if(this.geo && this.geo.city === city) return this.geo;
    const r = await fetch(`https://geocoding-api.open-meteo.com/v1/search?name=${encodeURIComponent(city)}&count=1`).then(r => r.json());
    if(!r.results || !r.results.length) return null;
    this.geo = { city, lat: r.results[0].latitude, lon: r.results[0].longitude }; this.wx = null; this.aq = null;
    return this.geo;
  },
  async weather(){
    if(!this.due('wx', 15 * 60000)) return;
    try {
      const g = await this.place(); if(!g) return;
      this.wx = await fetch(`https://api.open-meteo.com/v1/forecast?latitude=${g.lat}&longitude=${g.lon}&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code&daily=sunrise,sunset&timezone=auto&forecast_days=2`).then(r => r.json());
      redraw(['weather', 'dayclock', 'sunmoon']);
    } catch(e){ this.at.wx = Date.now() - 13 * 60000; }   // offline: try again in a couple of minutes
  },
  async air(){
    if(!this.due('aq', 30 * 60000)) return;
    try {
      const g = await this.place(); if(!g) return;
      const r = await fetch(`https://air-quality-api.open-meteo.com/v1/air-quality?latitude=${g.lat}&longitude=${g.lon}&current=us_aqi,pm2_5,pm10,ozone&timezone=auto`).then(r => r.json());
      this.aq = r.current || null; redraw(['air']);
    } catch(e){ this.at.aq = Date.now() - 28 * 60000; }
  },
  async rates(codes){
    const key = codes.join(','); if(!codes.length || !this.due('fx:' + key, 60 * 60000)) return;
    try {
      const end = new Date(), start = new Date(Date.now() - 10 * DAY_MS);
      const r = await fetch(`https://api.frankfurter.dev/v1/${dateKey(start)}..${dateKey(end)}?from=INR&to=${codes.join(',')}`).then(r => r.json());
      const days = Object.keys(r.rates || {}).sort(), out = { rate: {}, chg: {}, hist: {}, date: days[days.length - 1] };
      for(const k of codes){
        const series = days.map(d => r.rates[d][k]).filter(Boolean).map(v => 1 / v);   // rupees for one unit
        if(!series.length) continue;
        out.rate[k] = series[series.length - 1];
        out.chg[k] = series.length > 1 ? series[series.length - 1] - series[series.length - 2] : null;
        out.hist[k] = series.slice(-7);
      }
      this.fx[key] = out;
    } catch(e){ this.fx[key] = { error: true }; this.at['fx:' + key] = Date.now() - 55 * 60000; }
    redraw(['currency']);
  },
  async pingOnce(){
    if(!this.due('ping', 30000)) return;
    const once = async () => { const t = performance.now(); await fetch(`https://1.1.1.1/cdn-cgi/trace?${Math.random()}`, { mode: 'no-cors', cache: 'no-store', signal: AbortSignal.timeout(4000) }); return performance.now() - t; };
    try { await once().catch(() => {}); const a = await once(), b = await once(); this.ping.push(Math.round(Math.min(a, b))); }
    catch(e){ this.ping.push(-1); }
    if(this.ping.length > 40) this.ping.splice(0, this.ping.length - 40);
    redraw(['ping']);
  },
  async checkSites(list){
    if(!list.length || !this.due('sites', 2 * 60000)) return;
    await Promise.all(list.map(async s => {
      const t = performance.now(), prev = this.sites[s];
      try { await fetch(s, { mode: 'no-cors', cache: 'no-store', signal: AbortSignal.timeout(8000) }); this.sites[s] = { up: true, ms: Math.round(performance.now() - t) }; }
      catch(e){ this.sites[s] = { up: false, since: prev && prev.up === false ? prev.since : Date.now() }; }
    }));
    redraw(['sitecheck']);
  },
};
function sunTimes(){
  const d = Web.wx && Web.wx.daily, rise = d && hoursOf(d.sunrise && d.sunrise[0]), set = d && hoursOf(d.sunset && d.sunset[0]);
  return rise != null && set != null ? { rise, set } : { rise: 6, set: 18 };
}
function nextHours(wx, n){
  const h = wx.hourly; if(!h || !h.time) return [];
  const nowKey = wx.current && wx.current.time ? wx.current.time.slice(0, 13) : '';
  const i = h.time.findIndex(t => t.slice(0, 13) >= nowKey); if(i < 0) return [];
  const out = [];
  for(let k = i + 2; out.length < n && k < h.time.length; k += 2) out.push({ t: hourText(hoursOf(h.time[k])).replace(':00', ''), v: Math.round(h.temperature_2m[k]) });
  return out;
}
function fxCodes(c){ const raw = c.o && c.o.codes != null ? c.o.codes : 'USD,EUR,GBP,JPY,SGD'; return [...new Set(String(raw).toUpperCase().split(/[^A-Z]+/).filter(k => /^[A-Z]{3}$/.test(k) && k !== 'INR'))].slice(0, 6); }
function siteList(c){ return String((c.o && c.o.sites) || '').split(/[\s,]+/).filter(Boolean).map(s => /^https?:\/\//i.test(s) ? s : 'https://' + s).slice(0, 6); }

// What the cards on the board need from the web; called every 30 s and after changes.
function refreshWeb(cards){
  if(!active) return;
  const has = (t) => cards.some(c => c.t === t);
  if((has('weather') || has('dayclock') || has('sunmoon')) && !Web.why()) Web.weather();
  if(has('air') && !Web.why()) Web.air();
  for(const c of cards.filter(c => c.t === 'currency')) Web.rates(fxCodes(c));
  if(has('ping')) Web.pingOnce();
  const sites = [...new Set(cards.filter(c => c.t === 'sitecheck').flatMap(siteList))];
  if(sites.length) Web.checkSites(sites);
}
