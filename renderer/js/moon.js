/* ---------- The new look: "Moon and lamp" ---------- */
// On by default in PCC 3.0; Settings > Appearance > Classic look (prefs().classicLook) turns it off. Built from mock-up 5
// (mockups/ui-revamp-v5.html, guide in mockups/HANDOFF.md). While it's off,
// nothing here changes the app.
//
//   applyMoonLook(root, dark)  the colours: each colour theme becomes a pair of
//                              lights, moonlight (calm, planned) and lamplight
//                              (now, and whatever needs you), in Night and Day.
//   renderMoonToday()          Today as a 24-hour dial with one side panel.
//   the dock                   floating at the bottom, in place of the rail.

// PCC 3.0 (WebView2) only: Electron 2.x keeps the classic look. Settings > Appearance > Classic look turns it off.
const moonOn = () => !!(window.chrome && window.chrome.webview) && !!state.settings.prefs && !prefs().classicLook;

/* ----- Colours ----- */

// Night colours per theme: page, raised page, moon, lamp. Day is worked out from these.
const MOON_THEMES = {
  calypso:  { bg: '#0D1015', bg2: '#151A22', moon: '#E9EDF2', lamp: '#F2D3A2' },   // PCC Calypso's own: near-black and moonlight
  moonlamp: { bg: '#0B1220', bg2: '#111C2E', moon: '#74D3F4', lamp: '#FFB86B' },
  partisan: { bg: '#150D10', bg2: '#22141A', moon: '#F2C66D', lamp: '#FF6464' },
  midnight: { bg: '#0A0F22', bg2: '#121A3A', moon: '#8FB0FF', lamp: '#FFD27A' },
  sakura:   { bg: '#170F14', bg2: '#25161E', moon: '#FF9EC7', lamp: '#FFCB8E' },
  ocean:    { bg: '#061619', bg2: '#0C2429', moon: '#5EE0D6', lamp: '#FFBE7A' },
  forest:   { bg: '#0C1510', bg2: '#14231A', moon: '#8FE08A', lamp: '#FFCF7A' },
  sunset:   { bg: '#1A100E', bg2: '#2A1915', moon: '#FF9F73', lamp: '#FFD86E' },
  classic:  { bg: '#111214', bg2: '#1B1D21', moon: '#E1E6EC', lamp: '#FFC874' },
  custom:   { bg: '#0B1220', bg2: '#111C2E', moon: '#74D3F4', lamp: '#FFB86B' },
  wallpaper:{ bg: '#13120F', bg2: '#201D18', moon: '#E8C49A', lamp: '#FFAA70' },
};

// Each subject keeps one colour everywhere in the new look (no violet).
const MOON_SUBJECTS = ['#6CC7FF', '#A3E27C', '#FF9B82', '#FFD45E', '#F59BC9', '#9FB3C8'];

function mixHex(a, b, t){   // t of a, the rest b
  const p = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16));
  const [x, y] = [p(a), p(b)];
  return '#' + x.map((v, i) => Math.round(v * t + y[i] * (1 - t)).toString(16).padStart(2, '0')).join('');
}
const rgbOf = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16)).join(',');

// Every variable the new look sets on <html>, so turning it off can take them all away.
const MOON_VARS = ['--bg', '--bg-2', '--body-bg', '--panel', '--panel-alt', '--card', '--ink', '--ink-dim', '--muted', '--faint',
  '--line', '--line-strong', '--line-2', '--glass', '--glass-2', '--moon', '--lamp', '--alarm', '--ok', '--dock', '--sheet',
  '--halo', '--shadow-c', '--accent', '--accent-ink', '--accent-text', '--accent2', '--red', '--amber', '--cyan'];

function moonPair(){
  const p = prefs(), id = p.palette || 'partisan';
  const t = { ...(MOON_THEMES[id] || MOON_THEMES.moonlamp) };
  if(id === 'custom') t.moon = p.accentFromWindows && systemAccent ? systemAccent : p.accent;
  if(id === 'wallpaper' && wallpaperTheme) t.moon = wallpaperTheme.dark[4];
  if(!/^#[0-9a-f]{6}$/i.test(t.moon)) t.moon = MOON_THEMES.moonlamp.moon;
  return t;
}

function applyMoonLook(root, dark){
  const t = moonPair(), s = root.style;
  root.dataset.ui = 'moon';
  const set = (k, v) => s.setProperty(k, v);
  let moon, lamp;
  if(dark){
    moon = t.moon; lamp = t.lamp;
    set('--bg', t.bg); set('--bg-2', t.bg2); set('--body-bg', t.bg);
    set('--panel', mixHex(t.bg2, '#FFFFFF', .93)); set('--sheet', `rgba(${rgbOf(mixHex(t.bg2, '#FFFFFF', .96))},.96)`);
    set('--glass', 'rgba(255,255,255,.035)'); set('--glass-2', 'rgba(255,255,255,.06)');
    set('--card', 'rgba(255,255,255,.035)'); set('--panel-alt', 'rgba(255,255,255,.05)');
    set('--line', 'rgba(255,255,255,.07)'); set('--line-2', 'rgba(255,255,255,.12)'); set('--line-strong', 'rgba(255,255,255,.16)');
    set('--ink', '#E7EDF3'); set('--ink-dim', '#8B98A7'); set('--muted', '#8B98A7'); set('--faint', '#56636F');
    set('--alarm', '#FF8C8C'); set('--ok', '#7FE0AE');
    set('--dock', `rgba(${rgbOf(mixHex(t.bg2, '#FFFFFF', .9))},.94)`); set('--shadow-c', 'rgba(0,0,0,.7)');
  } else {
    moon = mixHex(t.moon, '#0D2635', .6); lamp = mixHex(t.lamp, '#5A2A00', .75);
    set('--bg', '#F7F9FB'); set('--bg-2', '#E9EFF4'); set('--body-bg', '#F7F9FB');
    set('--panel', '#FFFFFF'); set('--sheet', 'rgba(255,255,255,.96)');
    set('--glass', 'rgba(255,255,255,.62)'); set('--glass-2', 'rgba(20,40,60,.05)');
    set('--card', 'rgba(255,255,255,.62)'); set('--panel-alt', 'rgba(20,40,60,.05)');
    set('--line', 'rgba(20,40,60,.08)'); set('--line-2', 'rgba(20,40,60,.15)'); set('--line-strong', 'rgba(20,40,60,.2)');
    set('--ink', '#15202B'); set('--ink-dim', '#5C6976'); set('--muted', '#5C6976'); set('--faint', '#98A3AE');
    set('--alarm', '#D94450'); set('--ok', '#2E9C68');
    set('--dock', 'rgba(255,255,255,.95)'); set('--shadow-c', 'rgba(20,40,60,.25)');
  }
  set('--moon', moon); set('--lamp', lamp); set('--halo', `rgba(${rgbOf(moon)},.12)`);
  // The old names, so every page that isn't redesigned yet takes the new colours too.
  set('--accent', moon); set('--accent-ink', inkForAccent(moon)); set('--accent-text', moon);
  set('--accent2', lamp); set('--amber', lamp); set('--cyan', moon); set('--red', dark ? '#FF8C8C' : '#D94450');
}

function clearMoonLook(root){
  if(root.dataset.ui !== 'moon') return;
  delete root.dataset.ui;
  MOON_VARS.forEach(k => root.style.removeProperty(k));
}

/* ----- The dock ----- */

// The Calypso mark at the start of the dock (calypso.js): fills toward a full moon while a focus session
// runs, sleeps late at night (11 PM to 6 AM), still otherwise; a click pokes it into one spin.
function dockMoon(){
  const m = document.getElementById('dock-moon'); if(!m || !m.isConnected) return;
  const h = new Date().getHours();
  if(typeof pomo !== 'undefined' && pomo.running && pomo.mode === 'focus') m.progress = (pomo.total - pomo.remaining) / pomo.total;
  else { if(m.progress !== null) m.progress = null; m.mood = h >= 23 || h < 6 ? 'sleep' : 'still'; }
}
setInterval(dockMoon, 60000);
setTimeout(dockMoon, 1500);

function renderMoonDock(){
  const dock = document.getElementById('dock');
  if(!dock) return;
  dock.querySelectorAll('.db[data-page]').forEach(b => {
    const on = b.dataset.page === currentSection;
    if(on) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
    b.hidden = !PAGE_ORDER.includes(b.dataset.page);
  });
  // Order follows Settings > Pages and cards.
  const sep = dock.querySelector('.sep:not(.dock-moon-sep)');
  PAGE_ORDER.forEach(id => { const b = dock.querySelector(`.db[data-page="${id}"]`); if(b) dock.insertBefore(b, sep); });
  const dot = document.getElementById('dock-inbox-dot');
  if(dot) dot.hidden = !(moonChatsUnread() + moonMailUnread());
}

/* ----- Today: the data ----- */

const nowHours = () => { const d = new Date(); return d.getHours() + d.getMinutes() / 60; };
const hoursOf = hhmm => { const [h, m] = String(hhmm).split(':').map(Number); return h + (m || 0) / 60; };
function moonClock(h){
  let H = Math.floor(h), M = Math.round((h - H) * 60);
  if(M === 60){ H++; M = 0; }
  if(use24Hour()) return `${String(H % 24).padStart(2, '0')}:${String(M).padStart(2, '0')}`;
  return `${(H % 12) || 12}${M ? ':' + String(M).padStart(2, '0') : ''} ${H % 24 < 12 ? 'AM' : 'PM'}`;
}
function moonUntil(mins){ return mins < 60 ? `${mins} min` : `${Math.floor(mins / 60)} h ${String(mins % 60).padStart(2, '0')} min`; }
function moonBigUntil(mins){ return mins < 60 ? `${mins}<small> min</small>` : `${Math.floor(mins / 60)}<small> h</small> ${mins % 60}<small> min</small>`; }
const daysFromToday = date => Math.round((parseLocalDate(date) - parseLocalDate(todayStr())) / 86400000);

// Today's classes from Digiicampus, or else the manual timetable: { n, room, a, b, cancelled } in hours.
function moonClasses(){
  if(campusActive()){
    return campusSessionsOn(todayStr()).map(s => ({ n: s.subject, room: s.room || '', a: hoursOf(s.start), b: hoursOf(s.end), cancelled: !!s.cancelled }))
      .sort((x, y) => x.a - y.a);
  }
  const slots = (state.timetable.days || {})[todayDayName()] || [];
  return slots.map((slot, i) => {
    const t = slot && parseSlotTimes(state.timetable.slots[i]);
    return t ? { n: slot.subject, room: slot.room || '', a: t.start / 60, b: t.end / 60 } : null;
  }).filter(Boolean).sort((x, y) => x.a - y.a);
}

// A subject's attendance from Digiicampus: { present, total } or null.
function moonAttendance(name){
  const courses = campus.data && campus.data.attendance && campus.data.attendance.courses;
  if(!courses || !name) return null;
  const n = name.toLowerCase().trim();
  const c = courses.find(x => String(x.name).toLowerCase().trim() === n) || courses.find(x => { const m = String(x.name).toLowerCase(); return m.includes(n) || n.includes(m); });
  return c && c.total ? { present: c.present, total: c.total } : null;
}
// Classes you can still miss and stay at the target (negative: classes in a row you need).
function moonSkips(a){
  const T = attendanceTarget() / 100;
  if(a.present / a.total < T) return T >= 1 ? -Infinity : -Math.ceil((T * a.total - a.present) / (1 - T) - 1e-9);
  return Math.floor(a.present / T - a.total + 1e-9);
}
function moonSkipsText(a){
  if(!a) return '';
  const k = moonSkips(a);
  if(k === -Infinity) return '';
  return k < 0 ? `attend ${-k} in a row` : `${k} skip${k === 1 ? '' : 's'} left`;
}

const moonChatsUnread = () => (typeof msg !== 'undefined' && msg.unread && shown('inbox', 'chats')) ? msg.unread.filter(m => !m.broadcast).length : 0;
const moonMailUnread = () => (typeof inbox !== 'undefined' && shown('inbox', 'mail')) ? inbox.messages.filter(m => !m.seen && !m.done).length : 0;

// Tasks and deadlines together: { k: 'task' | 'due', id | key, t, day (0 today, <0 overdue), at (hours or null) }
function moonPlate(){
  const items = [];
  if(shown('planner', 'tasks')){
    state.tasks.filter(t => !t.done).forEach(t => items.push({ k: 'task', id: t.id, t: t.text, day: t.date ? daysFromToday(t.date) : 0, at: t.time ? hoursOf(t.time) : null }));
    openDeadlines().forEach(d => items.push({ k: 'due', key: d.key, t: d.title, day: daysFromToday(d.date), at: d.time ? hoursOf(d.time) : null }));
  }
  return items;
}

/* ----- Today: drawing ----- */

let moonFilter = 'all', moonAddKind = 'task', moonItems = [], moonRolled = false, moonHot = false;
const NS = 'http://www.w3.org/2000/svg', MR = 196;
const mAng = h => (h / 24) * 360;
const mPt = (h, r) => { const a = (mAng(h) - 90) * Math.PI / 180; return [Math.cos(a) * r, Math.sin(a) * r]; };
const mArc = (a, b, r) => { const [x1, y1] = mPt(a, r), [x2, y2] = mPt(b, r); return `M${x1} ${y1} A${r} ${r} 0 ${b - a > 12 ? 1 : 0} 1 ${x2} ${y2}`; };
const mEl = (tag, attrs, parent) => { const e = document.createElementNS(NS, tag); for(const k in attrs) e.setAttribute(k, attrs[k]); parent.appendChild(e); return e; };
const $m = id => document.getElementById(id);

function buildMoonDial(){
  const ticks = $m('m-ticks');
  if(!ticks || ticks.childElementCount) return;
  for(let h = 0; h < 24; h++){
    const major = h % 6 === 0, [x1, y1] = mPt(h, 214), [x2, y2] = mPt(h, major ? 226 : 220);
    mEl('line', { x1, y1, x2, y2, class: 'm-tick' + (major ? ' major' : '') }, ticks);
  }
  [0, 6, 12, 18].forEach(h => mEl('text', { class: 'm-hlabel', 'data-h': h }, $m('m-labels')));
  const tr = $m('m-tring'), TC = 2 * Math.PI * 160;
  tr.setAttribute('stroke-dasharray', TC); tr.setAttribute('transform', 'rotate(-90)');
  tr.dataset.c = TC;
}

// The day turns under a fixed "now" at the top; the hour labels move round but stay upright.
function moonTurn(h){
  $m('m-rot').setAttribute('transform', `rotate(${-mAng(h)})`);
  // Deadline diamonds stay upright while the day turns.
  $m('m-marks').querySelectorAll('.m-mark-due').forEach(d => d.setAttribute('transform', `rotate(${mAng(h)} ${d.dataset.cx} ${d.dataset.cy})`));
  $m('m-labels').querySelectorAll('text').forEach(t => {
    const lh = Number(t.dataset.h), [x, y] = mPt(lh - h, 242);
    t.setAttribute('x', x); t.setAttribute('y', y);
    t.textContent = use24Hour() ? `${String(lh).padStart(2, '0')}:00` : ['Midnight', '6 AM', 'Noon', '6 PM'][lh / 6];
  });
}
function moonRollIn(){
  const now = nowHours();
  if(prefs().reduceMotion || matchMedia('(prefers-reduced-motion: reduce)').matches){ moonTurn(now); return; }
  const from = now - 7, t0 = performance.now() + 250, dur = 1900, ease = x => 1 - Math.pow(1 - x, 4);
  (function f(t){ const k = Math.min(1, Math.max(0, (t - t0) / dur)); moonTurn(from + (now - from) * ease(k)); if(k < 1) requestAnimationFrame(f); })(performance.now());
}

function moonSetCentre(k, big, what, where){
  const s = $m('m-swap');
  if(!s) return;
  const put = () => { $m('m-ck').textContent = k; $m('m-cbig').innerHTML = big; $m('m-cwhat').textContent = what; $m('m-cwhere').textContent = where; s.classList.remove('out'); };
  if(s.dataset.k === k + big + what + where) return;
  s.dataset.k = k + big + what + where;
  s.classList.add('out');
  clearTimeout(moonSetCentre.t); moonSetCentre.t = setTimeout(put, 140);
}

const moonFocusing = () => pomo.running || pomo.remaining < pomo.total;

function moonResetCentre(){
  moonHot = false;
  document.querySelectorAll('#m-arcs .hot, #m-marks .hot, #mt-plate .lit').forEach(x => x.classList.remove('hot', 'lit'));
  if(moonFocusing()) return moonPomo();
  const now = nowHours(), classes = moonClasses().filter(c => !c.cancelled);
  const on = classes.find(c => c.a <= now && now < c.b), next = classes.find(c => c.a > now);
  const extra = c => [c.room, moonSkipsText(moonAttendance(c.n))].filter(Boolean).join(', ');
  if(on) return moonSetCentre(say('On now, ends in', 'On now, ends in'), moonBigUntil(Math.round((on.b - now) * 60)), on.n, extra(on));
  if(next) return moonSetCentre(say('Next class in', 'Next class in'), moonBigUntil(Math.round((next.a - now) * 60)), next.n, extra(next));
  const left = moonPlate().filter(x => x.day <= 0).length;
  moonSetCentre(classes.length ? say('Classes done for today', 'Classes: survived') : say('No classes today', 'No classes today'),
    `${left}`, 'on your plate', left ? say('Today', 'Chip away at it') : say('All clear', 'Go touch some grass'));
}

function moonShowClass(c){
  if(moonFocusing()) return;
  moonHot = true;
  const now = nowHours();
  const extra = [c.room, c.cancelled ? 'Cancelled' : moonSkipsText(moonAttendance(c.n))].filter(Boolean).join(', ');
  moonSetCentre(c.b <= now ? 'Done' : c.a <= now ? 'On now' : moonClock(c.a), `${Math.round((c.b - c.a) * 60)}<small> min</small>`, c.n, extra);
}

function moonLight(i, on){
  const x = moonItems[i];
  if(!x) return;
  document.querySelectorAll(`#mt-plate [data-row="${i}"]`).forEach(r => r.classList.toggle('lit', on));
  const m = document.querySelector(`#m-marks [data-i="${i}"]`); if(m) m.classList.toggle('hot', on);
  if(!on){ moonResetCentre(); return; }
  if(moonFocusing()) return;
  moonHot = true;
  const now = nowHours(), kind = x.k === 'due' ? 'Deadline' : 'Task';
  if(x.day < 0) return moonSetCentre('Overdue', `${-x.day}<small> day${x.day === -1 ? '' : 's'}</small>`, x.t, kind);
  if(x.day === 0 && x.at != null){
    const mins = Math.round((x.at - now) * 60);
    if(mins >= 0) return moonSetCentre(x.k === 'due' ? 'Due in' : 'Planned in', moonBigUntil(mins), x.t, `${kind}, ${moonClock(x.at)}`);
    return moonSetCentre(x.k === 'due' ? 'Was due' : 'Planned for', `<small>${moonClock(x.at)}</small>`, x.t, kind);
  }
  moonSetCentre(x.k === 'due' ? 'Due' : 'To do', `<small>${x.day === 0 ? 'Any time' : moonDayName(x.day)}</small>`, x.t, kind);
}

function moonDayName(day){
  if(day === 1) return 'Tomorrow';
  const d = new Date(); d.setDate(d.getDate() + day);
  return day < 7 ? d.toLocaleDateString(undefined, { weekday: 'long' }) : d.getDate() + ' ' + d.toLocaleDateString(undefined, { month: 'short' });
}

function moonWhen(x){
  const now = nowHours();
  if(x.day < 0) return [x.day === -1 ? 'Yesterday' : `${-x.day} days late`, 'late'];
  if(x.day === 0 && x.at != null){
    const mins = Math.round((x.at - now) * 60);
    if(mins < 0) return [moonClock(x.at), x.k === 'due' ? 'late' : ''];
    if(x.k === 'due') return mins < 8 * 60 ? ['in ' + moonUntil(mins), 'soon'] : [moonClock(x.at), 'hot'];
    return [moonClock(x.at), ''];
  }
  if(x.day === 0) return [x.k === 'due' ? 'Today' : 'Any time', x.k === 'due' ? 'hot' : ''];
  return [moonDayName(x.day) + (x.at != null ? ', ' + moonClock(x.at) : ''), x.k === 'due' && x.day === 1 ? 'hot' : ''];
}

const MOON_CHECK = '<svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg>';
function moonRow(x, i){
  const [w, cls] = moonWhen(x), label = esc(x.t);
  const box = x.k === 'due'
    ? `<button class="mt-dia" data-done="${i}" aria-label="Mark ${label} done"></button>`
    : `<button class="mt-circ" data-done="${i}" aria-label="Mark ${label} done">${MOON_CHECK}</button>`;
  return `<div class="mt-row" data-row="${i}">${box}<span><b>${label}</b><span class="kind">${x.k === 'due' ? 'Deadline' : 'Task'}</span></span><span class="mt-when ${cls}">${w}</span></div>`;
}

function renderMoonPlate(){
  const all = moonPlate();
  moonItems = all;
  const n = k => all.filter(x => k === 'all' || x.k === k).length;
  ['all', 'task', 'due'].forEach(k => { const e = $m('mt-n-' + k); if(e) e.textContent = n(k); });
  const list = all.map((x, i) => [x, i]).filter(([x]) => moonFilter === 'all' || x.k === moonFilter)
    .sort(([a], [b]) => Math.max(a.day, 0) - Math.max(b.day, 0) || (a.day - b.day) || (a.at ?? 99) - (b.at ?? 99));
  const today = list.filter(([x]) => x.day <= 0), later = list.filter(([x]) => x.day > 0);
  const LATER = 6;
  const el = $m('mt-plate');
  if(!list.length){
    el.innerHTML = `<p class="mt-empty">${moonFilter === 'due' ? say('No deadlines.', 'No deadlines. Professors must be on vacation.') : moonFilter === 'task' ? say('No tasks.', 'No tasks. Either a legend or in denial.') : say('Nothing on your plate.', 'Nothing on your plate. Suspicious.')}</p>`;
  } else {
    el.innerHTML = (today.length ? '<p class="mt-grp">Today</p>' + today.map(([x, i]) => moonRow(x, i)).join('') : '')
      + (later.length ? '<p class="mt-grp">Coming up</p>' + later.slice(0, LATER).map(([x, i]) => moonRow(x, i)).join('') : '')
      + (later.length > LATER ? `<button class="mt-more" onclick="navigate('planner', 'tasks')">+ ${later.length - LATER} more in the Planner</button>` : '');
  }
  // Timed things for today sit on the dial: deadlines as lamp diamonds, tasks as moon circles.
  const g = $m('m-marks'); g.innerHTML = '';
  all.forEach((x, i) => {
    if(x.day !== 0 || x.at == null) return;
    let m;
    if(x.k === 'due'){ const [cx, cy] = mPt(x.at, MR); m = mEl('path', { d: `M${cx} ${cy - 8}L${cx + 8} ${cy}L${cx} ${cy + 8}L${cx - 8} ${cy}Z`, class: 'm-mark-due', 'data-cx': cx, 'data-cy': cy }, g); }
    else { const [cx, cy] = mPt(x.at, 170); m = mEl('circle', { cx, cy, r: 6, class: 'm-mark-task' }, g); }
    m.dataset.i = i; m.setAttribute('tabindex', 0); if(x.k === 'due') m.setAttribute('transform', `rotate(${mAng(nowHours())} ${m.dataset.cx} ${m.dataset.cy})`); m.setAttribute('aria-label', `${x.t}, ${moonClock(x.at)}`);
    const on = () => moonLight(i, true), off = () => moonLight(i, false);
    m.addEventListener('mouseenter', on); m.addEventListener('focus', on); m.addEventListener('mouseleave', off); m.addEventListener('blur', off);
  });
}

function renderMoonClasses(){
  const now = nowHours(), classes = moonClasses();
  const arcs = $m('m-arcs'), first = !arcs.childElementCount;
  arcs.innerHTML = '';
  classes.forEach((c, i) => {
    const p = mEl('path', { d: mArc(c.a + .06, Math.max(c.a + .1, c.b - .06), MR), class: 'm-arc' + (first ? ' draw' : '') + (c.b <= now ? ' past' : '') + (c.cancelled ? ' cancelled' : ''),
      style: '--c:' + colorForSubject(c.n), tabindex: 0, 'aria-label': `${c.n}, ${moonClock(c.a)} to ${moonClock(c.b)}${c.cancelled ? ', cancelled' : ''}` }, arcs);
    if(first){ p.style.setProperty('--len', p.getTotalLength()); p.style.setProperty('--dl', (400 + i * 140) + 'ms'); }
    const show = () => { arcs.querySelectorAll('.hot').forEach(x => x.classList.remove('hot')); p.classList.add('hot'); moonShowClass(c); };
    p.addEventListener('mouseenter', show); p.addEventListener('focus', show);
    p.addEventListener('mouseleave', moonResetCentre); p.addEventListener('blur', moonResetCentre);
    p.addEventListener('click', () => navigate('uni', 'timetable'));
  });
  const still = classes.filter(c => c.b > now);
  $m('mt-still-blk').hidden = !shown('uni', 'timetable');
  $m('mt-still').innerHTML = still.length ? still.map(c => {
    const a = moonAttendance(c.n), pc = a ? a.present / a.total : null;
    return `<div class="mt-row ${c.cancelled ? 'past' : ''}"><span class="t tnum">${moonClock(c.a)}</span><span><b>${esc(c.n)}</b><small>${esc([c.room, c.cancelled ? 'Cancelled' : c.a <= now ? 'On now' : ''].filter(Boolean).join(', '))}</small></span>`
      + (pc != null ? `<span class="mt-bar" title="${Math.round(pc * 100)}% attended"><i class="${pc * 100 < attendanceTarget() ? 'low' : ''}" style="width:${Math.min(100, pc * 100)}%;--c:${colorForSubject(c.n)}"></i></span>` : '<span></span>') + '</div>';
  }).join('') : `<p class="mt-empty">${classes.length ? say('No more classes today.', 'No more classes today. Freedom.') : noClassesText()}</p>`;
}

function renderMoonPeeks(){
  const peeks = [];
  if(shown('inbox', 'chats')) peeks.push(['inbox', 'chats', moonChatsUnread(), moonChatsUnread() === 1 ? 'new chat' : 'new chats', '']);
  if(shown('inbox', 'mail')) peeks.push(['inbox', 'mail', moonMailUnread(), 'unread mail', '']);
  const courses = campus.data && campus.data.attendance && campus.data.attendance.courses;
  if(courses && courses.length && shown('uni', 'attendance')){
    const low = courses.filter(c => c.total).sort((a, b) => a.present / a.total - b.present / b.total)[0];
    if(low){ const pc = Math.round(low.present / low.total * 100); peeks.push(['uni', 'attendance', pc + '%', low.name, pc < attendanceTarget() ? 'warn' : '']); }
  }
  if(peeks.length < 3 && shown('life', 'money')){
    const spent = state.finances.reduce((s, f) => s + f.amount, 0), pc = Math.round(spent / (state.settings.budget || 1) * 100);
    peeks.push(['life', 'money', pc + '%', 'of the budget', pc > 100 ? 'warn' : '']);
  }
  if(peeks.length < 3 && shown('life', 'habits')){
    const log = state.habits.log[todayStr()] || {};
    peeks.push(['life', 'habits', `${state.habits.list.filter(h => log[h.id]).length}/${state.habits.list.length}`, 'habits today', '']);
  }
  $m('mt-peeks').innerHTML = peeks.slice(0, 3).map(([p, t, v, label, cls]) =>
    `<button class="mt-peek ${cls}" onclick="navigate('${p}', '${t}')"><b class="tnum">${esc(v)}</b><span>${esc(label)}</span></button>`).join('');
  $m('mt-peeks-blk').hidden = !peeks.length;
}

function renderMoonHead(){
  const now = new Date();
  $m('mt-date').textContent = now.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' });
  $m('mt-hello').innerHTML = esc(greetingLead(now.getHours())) + (state.settings.name ? `, <b>${esc(state.settings.name)}</b>` : '');
  try { $m('mt-quip').textContent = heroQuip(); } catch(e){ $m('mt-quip').textContent = ''; }
  $m('mt-time').textContent = now.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit', hour12: !use24Hour() }).replace(/\s?(am|pm)$/i, '');
  const w = typeof desktopWeather !== 'undefined' && desktopWeather;
  $m('mt-sub').textContent = w && w.temp != null ? `${Math.round(w.temp)}° and ${w.text}` : (use24Hour() ? '' : (now.getHours() < 12 ? 'AM' : 'PM'));
}

// The focus timer on the dial: a lamp ring counts down and the centre shows mm:ss.
function moonPomo(){
  if(!moonOn() || !$m('m-tring')) return;
  const focusing = moonFocusing(), tr = $m('m-tring'), TC = Number(tr.dataset.c);
  tr.setAttribute('opacity', focusing ? 1 : 0);
  tr.style.strokeDashoffset = focusing ? TC * (1 - pomo.remaining / pomo.total) : 0;
  $m('m-focus-l').textContent = pomo.running ? 'Stop' : focusing ? 'Resume' : `Focus for ${prefs().focusMinutes} min`;
  if(!focusing){ if(!moonHot && $m('m-swap').dataset.timer){ delete $m('m-swap').dataset.timer; moonResetCentre(); } return; }
  $m('m-swap').dataset.timer = '1';
  const m = Math.floor(pomo.remaining / 60), s = pomo.remaining % 60;
  const big = `${String(m).padStart(2, '0')}<small>:${String(s).padStart(2, '0')}</small>`;
  const k = pomo.mode === 'break' ? say('Break', 'Break time') : pomo.running ? say('Focusing', 'Locked in') : 'Paused';
  // The seconds change every tick: write them straight in instead of fading.
  $m('m-ck').textContent = k; $m('m-cbig').innerHTML = big;
  $m('m-cwhat').textContent = pomo.mode === 'break' ? say('Stretch a little', 'Go stretch, you look like a question mark') : say('Phone down', 'Phone down, legend');
  $m('m-cwhere').textContent = 'The island keeps the time too';
  $m('m-swap').classList.remove('out'); $m('m-swap').dataset.k = '';
}
function moonFocusClick(){
  if(pomo.running) pomoReset(); else pomoToggle();
  moonPomo();
}

function renderMoonToday(){
  if(!moonOn() || !$m('moon-today')) return;
  try {
    buildMoonDial();
    renderMoonHead(); renderMoonClasses(); renderMoonPlate(); renderMoonPeeks(); renderMoonDock();
    const visible = currentSection === 'today';
    if(visible && !moonRolled){ moonRolled = true; moonRollIn(); } else moonTurn(nowHours());
    if(!moonHot) moonResetCentre();
    moonPomo();
  } catch(e){ console.error('New look: Today failed', e); }
}

/* ----- Today: input ----- */

document.addEventListener('click', e => {
  const b = e.target.closest('#mt-plate [data-done]');
  if(b){
    const x = moonItems[Number(b.dataset.done)];
    if(!x) return;
    b.closest('.mt-row').classList.add('done');
    setTimeout(() => {
      if(x.k === 'due') completeDeadline(x.key);
      else { toggleTask(x.id); showToast(sayAny('Done', 'Done. Look at you go.', 'Done. One less thing haunting you.')); }
    }, 420);
    return;
  }
  const f = e.target.closest('#mt-filt [data-f]');
  if(f){ moonFilter = f.dataset.f; document.querySelectorAll('#mt-filt [data-f]').forEach(x => x.setAttribute('aria-pressed', x === f)); renderMoonPlate(); }
});
document.addEventListener('mouseover', e => {
  const r = e.target.closest('#mt-plate [data-row]');
  if(!r || r.classList.contains('lit')) return;
  document.querySelectorAll('#mt-plate .lit').forEach(x => x.classList.remove('lit'));
  moonLight(Number(r.dataset.row), true);
});
document.addEventListener('mouseout', e => {
  const r = e.target.closest('#mt-plate [data-row]');
  if(r && !r.contains(e.relatedTarget)) moonLight(Number(r.dataset.row), false);
});

function moonToggleKind(){
  moonAddKind = moonAddKind === 'task' ? 'due' : 'task';
  const b = $m('mt-kind'); b.dataset.k = moonAddKind; b.querySelector('span').textContent = moonAddKind === 'due' ? 'Deadline' : 'Task';
  $m('mt-add-in').placeholder = moonAddKind === 'due' ? 'Add a deadline' : 'Add a task';
}

function moonAdd(e){
  e.preventDefault();
  const text = $m('mt-add-in').value.trim(), time = $m('mt-add-time').value;
  if(!text) return;
  // A time that has already passed today means tomorrow.
  const d = new Date();
  if(time && hoursOf(time) < nowHours()) d.setDate(d.getDate() + 1);
  const date = todayStr(d);
  if(moonAddKind === 'due'){
    state.agenda.push({ id: uid(), title: text, date, ...(time ? { time } : {}) });
    Store.set('agenda', state.agenda); renderAgenda();
    showToast(sayAny('Deadline added', 'Deadline added. The clock is ticking.', 'Deadline added. Future you says thanks.'));
  } else {
    state.tasks.unshift({ id: uid(), text, done: false, priority: 'med', ...(time ? { date, time } : {}) });
    Store.set('tasks', state.tasks); renderTasks();
    showToast(sayAny('Task added', 'Added. Now actually do it.', 'Added. Bold of you to think you’ll do it today.'));
  }
  $m('mt-add-in').value = ''; $m('mt-add-time').value = '';
}

/* ----- Keeping it live ----- */

hookRender('renderTasks', renderMoonToday);
hookRender('renderAgenda', renderMoonToday);
hookRender('renderTimetable', renderMoonToday);
hookRender('renderAcademics', renderMoonToday);
hookRender('renderInbox', renderMoonToday);
hookRender('renderGreeting', renderMoonToday);
hookRender('renderPomo', moonPomo);
hookRender('renderPageTabs', () => { if(!moonOn()) return; renderMoonDock(); if(currentSection === 'today' && !moonRolled) renderMoonToday(); });   // runs on every page change and new message

// The day moves on: turn the dial and refresh the times every half minute (not while you're pointing at something).
setInterval(() => { if(moonOn() && currentSection === 'today' && !moonHot && !document.hidden) renderMoonToday(); }, 30 * 1000);

/* ----- Settings and the theme picker ----- */

// Each Settings page has its own tint, for its icon tile (harmless in the old look: nothing reads --h there).
const MOON_HUES = { home: '#74D3F4', general: '#9DB9D8', appearance: '#FF9EC7', access: '#7FE0AE', layout: '#FFD45E', island: '#74D3F4', desktop: '#8FB0FF', sounds: '#FFB86B',
  timetable: '#FFD45E', mail: '#FF9B82', messages: '#5EE0D6', sync: '#74D3F4', performance: '#A3E27C', data: '#B9C6D3', feedback: '#FFB86B', about: '#E1E6EC', dev: '#9FB3C8' };
document.querySelectorAll('.settings-tab[data-tab], .settings-pane[data-tab]').forEach(el => { const h = MOON_HUES[el.dataset.tab]; if(h) el.style.setProperty('--h', h); });

// A tiny dial in a theme's own moon and lamp colours.
function moonThemeDial(t){
  const r = 30, arc = (a, b) => { const p = h => { const x = (h / 24 * 360 - 90) * Math.PI / 180; return [Math.cos(x) * r, Math.sin(x) * r]; }; const [x1, y1] = p(a), [x2, y2] = p(b); return `M${x1} ${y1}A${r} ${r} 0 0 1 ${x2} ${y2}`; };
  return `<svg class="m-theme-dial" viewBox="-35 -35 70 70" aria-hidden="true"><circle r="35" fill="${t.bg2}"/><circle r="${r}" fill="none" stroke="rgba(255,255,255,.08)" stroke-width="5"/>`
    + `<path d="${arc(9, 12.5)}" fill="none" stroke="${t.moon}" stroke-width="5" stroke-linecap="round"/><path d="${arc(14.5, 17)}" fill="none" stroke="${t.moon}" stroke-width="5" stroke-linecap="round" opacity=".55"/>`
    + `<line x1="0" y1="-12" x2="0" y2="-30" stroke="${t.lamp}" stroke-width="2" stroke-linecap="round"/><circle cy="-${r}" r="3.4" fill="${t.lamp}"/></svg>`;
}

const moonOldThemePicker = renderThemePicker;
renderThemePicker = function(){
  moonOldThemePicker();
  const el = document.getElementById('theme-picker');
  if(!el || !moonOn()) return;
  // The new look's own theme comes first.
  if(!el.querySelector('[data-moonlamp]')) el.insertAdjacentHTML('afterbegin', `<button class="theme-card ${prefs().palette === 'moonlamp' ? 'active' : ''}" data-moonlamp onclick="setPalette('moonlamp')"><span class="theme-swatch"></span><b>Moon and lamp</b><small>Moonlight and a warm lamp</small></button>`);
  el.querySelectorAll('.theme-card').forEach(card => {
    const id = card.hasAttribute('data-moonlamp') ? 'moonlamp' : ((card.getAttribute('onclick') || '').match(/setPalette\('(\w+)'\)/) || [])[1];
    if(!id) return;
    const t = { ...(MOON_THEMES[id] || MOON_THEMES.moonlamp) };
    if(id === 'custom') t.moon = prefs().accent;
    const sw = card.querySelector('.theme-swatch');
    if(sw) sw.outerHTML = moonThemeDial(t);
  });
};

/* ----- Settings, the rest of v5 ----- */
// A lamp dot and a Reset button on every setting that isn't on its default, a count of them
// beside each page, an Undo pop-up after every change, a rail on the right (On this page,
// a preview, Reset this page, a tip), an Overview home, and pills whose knob slides.
// All new-look only, and none of it touches a setting's own id or handler.

const moonSame = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const moonClone = (v) => v === undefined ? undefined : JSON.parse(JSON.stringify(v));
const moonSettingsOpen = () => !!document.getElementById('settings-overlay')?.classList.contains('open');
const moonOwn = (row, sel) => [...row.querySelectorAll(sel)].filter(el => el.closest('.setting-row, .setting-block') === row);
let moonSnap = null, moonBatch = null, moonMute = false, moonNext = null, moonTry = null, moonCounts = {};
const moonHistory = [];

// The preferences a row controls, read from its controls' handlers.
function moonRowKeys(row){
  const keys = new Set();
  moonOwn(row, '[data-pref], [data-multi], [onclick], [onchange], [oninput]').forEach(el => {
    if(el.dataset.pref) keys.add(el.dataset.pref);
    if(el.dataset.multi) keys.add(el.dataset.multi);
    const code = ['onclick', 'onchange', 'oninput'].map(a => el.getAttribute(a) || '').join(' ');
    for(const m of code.matchAll(/(?:setPref|setTimerPref|togglePrefItem|movePrefItem)\('(\w+)'/g)) keys.add(m[1]);
    if(code.includes('setPalette(')) keys.add('palette');
    if(code.includes('setAccent(')){ keys.add('accent'); keys.add('accentFromWindows'); }
    if(code.includes('setLogoText(')) keys.add('logoText');
    if(code.includes('setBreakMinutes(')) keys.add('islandBreakMinutes');
    if(code.includes('toggleIslandTab(')) keys.add('islandTabs');
  });
  keys.delete('classicLook');
  return [...keys].filter(k => k in PREF_DEFAULTS);
}
const moonRowShown = (row) => !row.hidden && getComputedStyle(row).display !== 'none';
const moonIsMod = (keys) => keys.some(k => !moonSame(prefs()[k], PREF_DEFAULTS[k]));
const moonRowLabel = (row) => (moonOwn(row, '.setting-name')[0]?.textContent || 'Setting').trim();
function moonRows(){
  return [...document.querySelectorAll('#settings-modal .settings-pane .setting-row, #settings-modal .settings-pane .setting-block')]
    .map(row => ({ row, keys: moonRowKeys(row), pane: row.closest('.settings-pane') }))
    .filter(r => r.keys.length);
}
function moonLabelFor(key){
  const r = moonRows().find(r => r.keys.includes(key));
  return r ? moonRowLabel(r.row) : 'Setting';
}

function moonDressRow(row){
  if(row.dataset.mDressed) return;
  row.dataset.mDressed = '1';
  const name = moonOwn(row, '.setting-name')[0];
  if(name) name.insertAdjacentHTML('beforeend', '<i class="m-moddot" aria-hidden="true"></i>');
  const b = document.createElement('button');
  b.type = 'button'; b.className = 'm-rst'; b.title = 'Back to the default'; b.setAttribute('aria-label', 'Reset to default');
  b.addEventListener('click', (e) => { e.preventDefault(); e.stopPropagation(); moonResetRows([row]); });
  const ctl = moonOwn(row, '.setting-control')[0];
  if(ctl) ctl.prepend(b); else row.appendChild(b);
}

/* Changes and Undo */

const moonOldSetPref = setPref;
setPref = function(key, value){
  if(moonTry && key !== 'palette'){ prefs().palette = moonTry.palette; }   // never save a theme you were only pointing at
  moonTry = null;
  const before = moonSnap || moonClone(prefs());
  moonOldSetPref(key, value);
  const now = prefs();
  if(!moonMute && moonOn() && moonSettingsOpen()){
    for(const k of Object.keys(now)){
      if(k === 'classicLook' || moonSame(before[k], now[k])) continue;
      if(!moonBatch){ moonBatch = { before: {}, lead: key, ...(moonNext || {}) }; setTimeout(moonFlush, 0); }
      if(!(k in moonBatch.before)) moonBatch.before[k] = moonClone(before[k]);
    }
  }
  moonSnap = moonClone(now);
  moonRefreshSettings();
};

function moonFlush(){
  const b = moonBatch; moonBatch = null;
  if(!b || !Object.keys(b.before).some(k => !moonSame(b.before[k], prefs()[k]))) return;
  const label = b.label || moonLabelFor(b.lead);
  moonHistory.unshift({ label, at: Date.now() });
  moonHistory.length = Math.min(moonHistory.length, 6);
  moonToast(b.msg || sayAny(`${label} changed`, `${label}: changed. Regrets?`, `${label}, sorted.`),
    () => moonPut(b.before, sayAny('Put back', 'Put back. As you were.', 'Undone. Like it never happened.')));
  moonRenderHome();
}
function moonPut(values, msg){
  moonMute = true;
  try { for(const [k, v] of Object.entries(values)) setPref(k, moonClone(v)); }
  finally { moonMute = false; }
  moonToast(msg);
}
function moonResetRows(rows, pageName){
  const keys = [...new Set(rows.flatMap(moonRowKeys))];
  if(!keys.length) return;
  const label = pageName ? `${pageName}: reset` : `${moonRowLabel(rows[0])}: reset`;
  moonNext = { label, msg: pageName
    ? sayAny(`${pageName}: back to the defaults`, `${pageName}: factory fresh again`, `${pageName}: wiped clean. Fresh start.`)
    : sayAny(`${moonRowLabel(rows[0])} is back to the default`, `${moonRowLabel(rows[0])}: back to how it shipped`) };
  try { keys.forEach(k => setPref(k, moonClone(PREF_DEFAULTS[k]))); }
  finally { moonNext = null; }
}
function moonToast(msg, undo){
  let t = document.getElementById('m-utoast');
  if(!t){
    document.body.insertAdjacentHTML('beforeend', '<div id="m-utoast" role="status" aria-live="polite"><span></span><button type="button">Undo</button></div>');
    t = document.getElementById('m-utoast');
  }
  t.querySelector('span').textContent = msg;
  const btn = t.querySelector('button');
  btn.hidden = !undo;
  btn.onclick = undo ? () => { t.classList.remove('on'); undo(); } : null;
  t.classList.add('on');
  clearTimeout(moonToast.timer);
  moonToast.timer = setTimeout(() => t.classList.remove('on'), undo ? 6000 : 2500);
}

/* The right rail */

const MOON_TIPS = {
  general: ['Your global shortcut brings PCC up from anywhere.', 'Set a global shortcut and PCC shows up from anywhere. Like a cab, but free.'],
  appearance: ['Point at a theme to try it on. Click to keep it.', 'Point at a theme to try it on. Commitment issues? Undo is right there.'],
  access: ['These apply everywhere in PCC, not just in Settings.', 'These work everywhere in PCC. Your eyes deserve nice things.'],
  layout: ['Hidden pages and tabs disappear from the dock, Ctrl+K and the island too.', 'Hide what you never use. Out of sight, out of mind, out of the dock.'],
  island: ['Point at the island to see its controls.', 'Point at the island and it shows its controls. Shy little guy.'],
  desktop: ['Desktop mode draws PCC on your wallpaper, behind your windows.', 'Desktop mode puts PCC on your wallpaper. Your desktop finally has a personality.'],
  sounds: ['Quiet hours keep sounds off from 11 PM to 7 AM.', 'Quiet hours: no sounds 11 PM to 7 AM. Your roommates say thanks.'],
  timetable: ['Your classes show on the Today dial.', 'Your classes land on the Today dial. Bunking still needs a plan.'],
  mail: ['New important mail shows on the island too.', 'Important mail pops up on the island too, so you can ignore it in style.'],
  messages: ['Unread chats show as a dot on Inbox in the dock.', 'Unread chats light a dot on Inbox in the dock. Leaving people on read is a choice.'],
  sync: ['Link your phone by scanning the code with PCC on your phone.', 'Scan the code with PCC on your phone and they are linked. Like magic, but with QR codes.'],
  performance: ['Lighter on battery switches to Battery saver by itself when you unplug.', 'Unplug and Lighter on battery takes it easy by itself. Your battery says thanks.'],
  data: ['Export a backup before big changes.', 'Export a backup before big changes. Future you says thanks.'],
  about: ['Made in Partisan\'s workshop.', 'From Partisan\'s workshop, with Champ.'],
};

function moonBuildRails(){
  document.querySelectorAll('#settings-modal .settings-pane[data-tab]').forEach(pane => {
    if(pane.dataset.tab === 'home' || pane.querySelector(':scope > .m-rail')) return;
    const head = pane.querySelector(':scope > .pane-head');
    const main = document.createElement('div');
    main.className = 'm-pane-main';
    [...pane.children].forEach(el => { if(el !== head) main.appendChild(el); });
    const rail = document.createElement('aside');
    rail.className = 'm-rail';
    rail.innerHTML = '<nav class="m-otp" aria-label="On this page"></nav><div class="m-pv"></div><div class="m-rcard"><p class="m-rtext"></p><button class="btn m-rpage" type="button">Reset this page</button></div><p class="m-tip"></p>';
    rail.querySelector('.m-rpage').addEventListener('click', () => {
      const rows = moonRows().filter(r => r.pane === pane && moonRowShown(r.row) && moonIsMod(r.keys)).map(r => r.row);
      moonResetRows(rows, (pane.querySelector('.pane-title')?.textContent || 'This page').trim());
    });
    pane.append(main, rail);
    pane.addEventListener('scroll', () => moonSpy(pane), { passive: true });
  });
}

function moonPreview(tab){
  const p = prefs();
  if(tab === 'appearance'){
    const id = p.palette;
    const name = id === 'moonlamp' ? 'Moon and lamp' : id === 'custom' ? 'Your own colour' : id === 'wallpaper' ? 'Match my wallpaper' : (THEMES[id] ? THEMES[id].name : 'Partisan');
    const mode = (document.documentElement.dataset.theme === 'light' ? 'Day' : 'Night') + (p.theme === 'system' ? ', following Windows' : '');
    return `<p>Preview</p><div class="m-pv-box">${moonThemeDial(moonPair())}<div><b>${esc(name)}</b><small>${mode}</small><span>${esc(say('Your day, as a dial.', 'Looking good. Obviously.', 'Certified easy on the eyes.'))}</span></div></div>`;
  }
  if(tab === 'island'){
    const on = p.islandEnabled !== false, edge = p.islandEdge || 'top';
    const x = { left: 14, center: 58, right: 102 }[p.islandPosition] ?? 58;
    const r = edge === 'left' ? 'x="5" y="36" width="8" height="26"' : edge === 'right' ? 'x="147" y="36" width="8" height="26"' : `x="${x}" y="6" width="44" height="10"`;
    const where = edge === 'top' ? `top edge, ${{ left: 'on the left', center: 'in the middle', right: 'on the right' }[p.islandPosition] || 'in the middle'}` : `${edge} edge`;
    return `<p>Preview</p><svg class="m-pv-screen" viewBox="0 0 160 100" aria-hidden="true"><rect x="1" y="1" width="158" height="98" rx="10" fill="none" stroke="var(--line-2)"/><rect x="40" y="88" width="80" height="5" rx="2.5" fill="var(--line-2)"/>`
      + `<rect ${r} rx="5" fill="${on ? 'var(--moon)' : 'none'}" stroke="var(--moon)" ${on ? '' : 'stroke-dasharray="3 3" opacity=".6"'}/></svg>`
      + `<small>${esc(on ? say(`On the ${where}.`, `Chilling on the ${where}.`) : say('The island is off.', 'The island is off. It misses you.'))}</small>`;
  }
  return '';
}

function moonSpy(pane){
  const otp = pane.querySelector(':scope > .m-rail .m-otp');
  if(!otp || otp.hidden) return;
  const cards = [...pane.querySelectorAll('.settings-card')].filter(c => c.querySelector('.settings-card-title') && c.offsetParent);
  const line = pane.getBoundingClientRect().top + 120;
  let on = 0;
  cards.forEach((c, i) => { if(c.getBoundingClientRect().top <= line) on = i; });
  if(pane.scrollTop > 0 && pane.scrollTop + pane.clientHeight >= pane.scrollHeight - 4) on = cards.length - 1;
  otp.querySelectorAll('button').forEach((b, i) => b.classList.toggle('on', i === on));
}

function moonRefreshRail(pane, hasRows){
  const rail = pane && pane.querySelector(':scope > .m-rail');
  if(!rail) return;
  const tab = pane.dataset.tab;
  const cards = [...pane.querySelectorAll('.settings-card')].filter(c => c.querySelector('.settings-card-title') && c.offsetParent);
  const otp = rail.querySelector('.m-otp');
  otp.hidden = cards.length < 2;
  const sig = cards.map(c => c.querySelector('.settings-card-title').textContent).join('|');
  if(otp.dataset.sig !== sig){
    otp.dataset.sig = sig;
    otp.innerHTML = '<p>On this page</p>' + cards.map((c, i) => `<button type="button" data-i="${i}">${esc(c.querySelector('.settings-card-title').textContent)}</button>`).join('');
    otp.querySelectorAll('button').forEach(b => b.addEventListener('click', () => {
      const c = cards[+b.dataset.i];
      c.scrollIntoView({ behavior: prefs().reduceMotion ? 'auto' : 'smooth', block: 'start' });
      c.classList.remove('m-flash'); void c.offsetWidth; c.classList.add('m-flash');
    }));
  }
  const pv = rail.querySelector('.m-pv'), html = moonPreview(tab);
  pv.hidden = !html;
  if(html) pv.innerHTML = html;
  const n = moonCounts[tab] || 0;
  rail.querySelector('.m-rcard').hidden = !hasRows;
  rail.querySelector('.m-rtext').textContent = n
    ? say(`${n} ${n === 1 ? 'setting here is' : 'settings here are'} changed from the default. Look for the lamp dots.`, `${n} ${n === 1 ? 'setting' : 'settings'} tweaked here. The lamp dots tell on you.`)
    : say('Everything here is on its default.', 'Everything here is factory fresh. Untouched. Pristine.');
  rail.querySelector('.m-rpage').disabled = !n;
  const tip = MOON_TIPS[tab], tp = rail.querySelector('.m-tip');
  tp.hidden = !tip;
  if(tip) tp.textContent = say(...tip);
  pane.classList.toggle('m-norail', otp.hidden && pv.hidden && !hasRows && tp.hidden);
  moonSpy(pane);
}

/* Overview */

const MOON_QUICK = [
  { key: 'islandEnabled', tab: 'island', name: 'Island' },
  { key: 'soundsOn', tab: 'sounds', name: 'Sounds' },
  { key: 'theme', tab: 'appearance', name: 'Day look', on: () => document.documentElement.dataset.theme === 'light', flip: () => document.documentElement.dataset.theme === 'light' ? 'dark' : 'light' },
  { key: 'keepSimple', tab: 'appearance', icon: 'feedback', name: 'Keep it simple' },
  { key: 'reduceMotion', tab: 'access', name: 'Reduce motion' },
  { key: 'clock24', tab: 'general', icon: 'about', name: '24-hour clock' },
];

function moonBuildHome(){
  if(document.querySelector('.settings-pane[data-tab="home"]')) return;
  const group = document.querySelector('#settings-modal .settings-nav .settings-group');
  const close = document.querySelector('#settings-modal .settings-close');
  if(!group || !close) return;
  group.insertAdjacentHTML('beforebegin', `<button class="settings-tab m-only" data-tab="home" style="--h:${MOON_HUES.home}" onclick="showSettingsTab('home')"><span class="settings-tab-icon">${settingsIcon('home')}</span><span class="settings-tab-label">Overview</span></button>`);
  close.insertAdjacentHTML('afterend', `<section class="settings-pane m-only m-home" data-tab="home" style="--h:${MOON_HUES.home}">
    <header class="pane-head"><span class="m-home-av" id="m-home-av"></span><div class="pane-head-text"><h2 class="pane-title" id="m-home-hi"></h2><p class="pane-intro" id="m-home-sub"></p></div></header>
    <h3 class="m-sec">Quick switches</h3><div class="m-qtiles" id="m-qtiles"></div>
    <h3 class="m-sec">Changed this time</h3><div class="m-hist" id="m-hist"></div>
    <h3 class="m-sec">Everything</h3><div class="m-browse" id="m-browse"></div>
  </section>`);
  const home = document.querySelector('.settings-pane[data-tab="home"]');
  home.addEventListener('click', (e) => {
    const go = e.target.closest('[data-go]');
    if(go) return showSettingsTab(go.dataset.go);
    const q = e.target.closest('[data-q]');
    if(q){ const d = MOON_QUICK[+q.dataset.q]; setPref(d.key, d.flip ? d.flip() : !prefs()[d.key]); }
  });
}

function moonAgo(at){
  const s = (Date.now() - at) / 1000;
  return s < 60 ? 'just now' : s < 3600 ? `${Math.round(s / 60)} min ago` : new Date(at).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit', hour12: !use24Hour() });
}

function moonRenderHome(){
  const pane = document.querySelector('.settings-pane[data-tab="home"]');
  if(!pane || !pane.classList.contains('active') || !moonOn()) return;
  const p = prefs(), name = ((state.settings && state.settings.name) || '').trim();
  const total = Object.values(moonCounts).reduce((a, b) => a + b, 0);
  const av = document.getElementById('m-home-av');
  if(name) av.textContent = name.charAt(0).toUpperCase(); else av.innerHTML = settingsIcon('home');
  document.getElementById('m-home-hi').textContent = name ? say(`Hi, ${name}`, `Hey ${name}`, `Yo ${name}`) : say('Hi there', 'Hey you');
  document.getElementById('m-home-sub').textContent = total
    ? say(`Everything PCC does, in one place. ${total} ${total === 1 ? 'setting is' : 'settings are'} changed from the defaults.`, `Everything PCC does, in one place. You've tweaked ${total} ${total === 1 ? 'thing' : 'things'} so far.`)
    : say('Everything PCC does, in one place.', 'Everything PCC does, in one place. Go nuts.');
  const shown = (tab) => { const t = document.querySelector(`#settings-modal .settings-tab[data-tab="${tab}"]`); return t && t.style.display !== 'none'; };
  const tiles = MOON_QUICK.map((q, i) => ({ q, i })).filter(({ q }) => shown(q.tab) && (q.key in p));
  const qt = document.getElementById('m-qtiles');
  if(qt.children.length !== tiles.length) qt.innerHTML = tiles.map(({ q, i }) => `<button type="button" class="m-qt" data-q="${i}" style="--h:${MOON_HUES[q.tab]}"><span class="ic">${settingsIcon(q.icon || q.tab)}</span><b>${q.name}</b><small></small></button>`).join('');
  tiles.forEach(({ q, i }) => {
    const b = qt.querySelector(`[data-q="${i}"]`), on = q.on ? q.on() : !!p[q.key];
    b.setAttribute('aria-pressed', String(on));
    b.querySelector('small').textContent = on ? 'On' : 'Off';
  });
  document.getElementById('m-hist').innerHTML = moonHistory.length
    ? moonHistory.map(h => `<div class="m-hrow"><b>${esc(h.label)}</b><small>${moonAgo(h.at)}</small></div>`).join('')
    : `<p class="m-empty">${esc(say('Nothing changed yet this time.', 'Nothing touched yet. Suspiciously well-behaved.'))}</p>`;
  const tabs = [...document.querySelectorAll('#settings-modal .settings-nav .settings-tab[data-tab]')].filter(t => t.dataset.tab !== 'home' && t.style.display !== 'none');
  document.getElementById('m-browse').innerHTML = tabs.map(t => {
    const tab = t.dataset.tab, n = moonCounts[tab] || 0;
    const intro = (document.querySelector(`.settings-pane[data-tab="${tab}"] .pane-intro`)?.textContent || '').trim();
    return `<button type="button" class="m-bc" data-go="${tab}" style="--h:${MOON_HUES[tab] || 'var(--moon)'}"><span class="ic">${settingsIcon(tab)}</span><b>${esc(t.querySelector('.settings-tab-label')?.textContent || tab)}</b><p>${esc(intro)}</p>${n ? `<small>${n} changed</small>` : ''}</button>`;
  }).join('');
}

/* Pills with a sliding knob */

function moonKnobs(){
  document.querySelectorAll('#settings-modal .settings-pane.active .segmented[data-pref]').forEach(g => {
    let k = g.querySelector(':scope > .m-knob');
    if(!k){ k = document.createElement('i'); k.className = 'm-knob'; g.prepend(k); }
    const a = g.querySelector('button.active');
    if(!a || !g.offsetParent){ g.classList.remove('m-knobbed'); return; }
    k.style.cssText = `left:${a.offsetLeft}px; top:${a.offsetTop}px; width:${a.offsetWidth}px; height:${a.offsetHeight}px`;
    if(!g.classList.contains('m-knobbed')){ g.classList.add('m-knobbed'); requestAnimationFrame(() => requestAnimationFrame(() => g.classList.add('m-ready'))); }
  });
}
window.addEventListener('resize', () => { if(moonOn() && moonSettingsOpen()) moonKnobs(); });

/* Keeping it all current */

function moonRefreshSettings(){
  if(!moonOn() || !moonSettingsOpen()) return;
  const rows = moonRows(), withRows = new Set();
  moonCounts = {};
  rows.forEach(({ row, keys, pane }) => {
    moonDressRow(row);
    const mod = moonIsMod(keys);
    row.classList.toggle('m-mod', mod);
    if(!moonRowShown(row)) return;
    withRows.add(pane);
    if(mod) moonCounts[pane.dataset.tab] = (moonCounts[pane.dataset.tab] || 0) + 1;
  });
  document.querySelectorAll('#settings-modal .settings-nav .settings-tab[data-tab]').forEach(tab => {
    let c = tab.querySelector('.m-cnt');
    if(!c){ c = document.createElement('em'); c.className = 'm-cnt'; tab.appendChild(c); }
    const n = moonCounts[tab.dataset.tab] || 0;
    c.textContent = n; c.hidden = !n; c.title = n ? `${n} changed from the default` : '';
  });
  const pane = document.querySelector('#settings-modal .settings-pane.active');
  if(pane) moonRefreshRail(pane, withRows.has(pane));
  moonRenderHome();
  moonKnobs();
}

const moonOldOpenSettings = openSettings;
openSettings = function(){
  moonOldOpenSettings();
  moonSnap = moonClone(prefs());
  if(moonOn()) showSettingsTab('home');
  else if(document.querySelector('#settings-modal .settings-pane.active')?.dataset.tab === 'home') showSettingsTab('general');
};
const moonOldCloseSettings = closeSettings;
closeSettings = function(){
  moonEndTry();
  moonOldCloseSettings();
};
const moonOldShowTab = showSettingsTab;
showSettingsTab = function(tab){
  if(tab === 'home' && !moonOn()) tab = 'general';
  moonOldShowTab(tab);
  const pane = document.querySelector(`#settings-modal .settings-pane[data-tab="${tab}"]`);
  if(pane && moonOn()) pane.scrollTop = 0;
  moonRefreshSettings();
};

/* Pointing at a theme tries it on */

function moonCardTheme(card){
  return card.hasAttribute('data-moonlamp') ? 'moonlamp' : ((card.getAttribute('onclick') || '').match(/setPalette\('(\w+)'\)/) || [])[1];
}
function moonEndTry(){
  clearTimeout(moonEndTry.timer);
  if(!moonTry) return;
  prefs().palette = moonTry.palette;
  moonTry = null;
  applyAppearance();
  moonRefreshSettings();
}
(function moonThemeHover(){
  const picker = document.getElementById('theme-picker');
  if(!picker) return;
  picker.addEventListener('mouseover', (e) => {
    const card = e.target.closest('.theme-card');
    if(!card || !moonOn()) return;
    const id = moonCardTheme(card);
    clearTimeout(moonEndTry.timer);
    moonEndTry.timer = setTimeout(() => {
      if(!id || (moonTry ? id === prefs().palette : id === prefs().palette)) return;
      if(!moonTry) moonTry = { palette: prefs().palette };
      prefs().palette = id;
      applyAppearance();
      moonRefreshSettings();
    }, 180);
  });
  picker.addEventListener('mouseleave', () => { clearTimeout(moonEndTry.timer); moonEndTry.timer = setTimeout(moonEndTry, 60); });
})();

moonBuildHome();
moonBuildRails();

// A search starts every page from its top, so a scrolled page doesn't hide its results.
const moonOldSearch = runSettingsSearch;
runSettingsSearch = function(query){
  if(query.trim()) document.querySelectorAll('#settings-modal .settings-pane').forEach(p => { p.scrollTop = 0; });
  moonOldSearch(query);
};

/* ===== The other pages (mock-up 5, HANDOFF section 9) =====
   Every page but Today gets a head (tinted tile, title, one line, stats that jump to a tab).
   Rebuilt in the new look: Uni > Timetable as week rails with a class card, Uni > Attendance
   with a what-if bar, and a week strip plus a Next deadline card on Planner > Tasks.
   The rest of the pages keep their own parts in the new look's cards (moon.css). */

const MOON_PAGE_HUES = { inbox: '#FF9B82', planner: '#FFD45E', uni: '#6CC7FF', life: '#A3E27C', launch: '#8FB0FF' };
const MOON_PAGE_LINES = {
  inbox: ['Mail and chats in one place. PCC only reads your mail.', 'Mail and chats, one place. PCC only reads your mail, it never sends any.'],
  planner: ['Tasks, deadlines, notes and flashcards.', 'Tasks, deadlines, notes and flashcards. The grind lives here.'],
  uni: ['Classes, attendance and results.', 'Classes, attendance and results. Academic weapon HQ.'],
  life: ['Money, habits, countdowns and weather.', 'Money, habits, countdowns and weather. Adulting, but make it pretty.'],
  launch: ['Your apps, games and this PC.', 'Your apps, games and this PC. Everything, one click away.'],
};
const moonNowH = () => { const d = new Date(); return d.getHours() + d.getMinutes() / 60; };
const moonWeekday = (ds) => parseLocalDate(ds).toLocaleDateString(undefined, { weekday: 'short' });
const moonQueued = new Set();
function moonSoon(fn){
  if(moonQueued.has(fn)) return;
  moonQueued.add(fn);
  setTimeout(() => { moonQueued.delete(fn); try { fn(); } catch(e){ console.error('new look', e); } }, 0);
}

/* ----- The page head ----- */

function moonPageStats(page){
  const out = [], add = (tab, n, l, warn) => out.push({ tab, n, l, warn: !!warn });
  if(page === 'inbox'){ add('mail', moonMailUnread(), 'unread mail'); add('chats', moonChatsUnread(), 'unread chats'); }
  if(page === 'planner'){
    const open = state.tasks.filter(t => !t.done).length, dues = openDeadlines().filter(d => daysFromToday(d.date) <= 7).length;
    add('tasks', open, open === 1 ? 'task open' : 'tasks open');
    add('tasks', dues, 'due this week', dues > 0);
    add('notes', state.notes.length, state.notes.length === 1 ? 'note' : 'notes');
    add('flashcards', state.flashcards.length, state.flashcards.length === 1 ? 'flashcard' : 'flashcards');
  }
  if(page === 'uni'){
    const left = moonClasses().filter(c => !c.cancelled && c.b > moonNowH()).length;
    add('timetable', left, left === 1 ? 'class left today' : 'classes left today');
    const att = campus.data && campus.data.attendance;
    if(att && att.total) add('attendance', Math.round(att.percentage) + '%', 'attendance', att.percentage < attendanceTarget());
    const res = campus.data && campus.data.results;
    if(res && typeof res.cgpa === 'number') add('results', res.cgpa.toFixed(2), 'CGPA');
  }
  if(page === 'life'){
    const spent = state.finances.reduce((s, f) => s + (Number(f.amount) || 0), 0), budget = Number(state.settings.budget) || 0, left = budget - spent;
    add('money', '₹' + Math.abs(left).toLocaleString('en-IN'), left < 0 ? 'over budget' : 'left to spend', left < budget * .15);
    const ds = todayStr(), list = state.habits.list || [];
    if(list.length) add('habits', `${list.filter(h => state.habits.log[ds] && state.habits.log[ds][h.id]).length}/${list.length}`, 'habits today');
    const cds = (typeof moments !== 'undefined' ? moments.countdowns : []).filter(c => !c.del && c.date && daysFromToday(c.date) >= 0).sort((a, b) => a.date < b.date ? -1 : 1);
    if(cds[0]){ const n = daysFromToday(cds[0].date); add('countdowns', n, `${n === 1 ? 'day' : 'days'} to ${cds[0].title.length > 18 ? cds[0].title.slice(0, 17) + '…' : cds[0].title}`); }
  }
  if(page === 'launch'){
    add('apps', state.links.length, state.links.length === 1 ? 'app or link' : 'apps and links');
    if(typeof workspaces !== 'undefined') add('apps', workspaces.list.length, workspaces.list.length === 1 ? 'workspace' : 'workspaces');
  }
  const tabs = visibleTabs(page).map(t => t.id);
  return out.filter(s => tabs.includes(s.tab));
}

function renderMoonPageHead(){
  let el = document.getElementById('m-phead');
  if(!el){
    const scroll = document.querySelector('.scroll-area');
    if(!scroll) return;
    scroll.insertAdjacentHTML('afterbegin', '<header class="m-phead" id="m-phead" hidden></header>');
    el = document.getElementById('m-phead');
    el.addEventListener('click', (e) => { const b = e.target.closest('[data-go]'); if(b) navigate(currentSection, b.dataset.go); });
  }
  const page = currentSection;
  if(!moonOn() || !MOON_PAGE_HUES[page]){ el.hidden = true; return; }
  el.hidden = false;
  el.style.setProperty('--h', MOON_PAGE_HUES[page]);
  const icon = document.querySelector(`.dock .db[data-page="${page}"] svg`)?.outerHTML || '';
  el.innerHTML = `<span class="m-ph-tile">${icon}</span><div class="m-ph-text"><h1>${esc(PAGES[page])}</h1><p>${esc(say(...MOON_PAGE_LINES[page]))}</p></div>
    <div class="m-ph-stats">${moonPageStats(page).map(s => `<button type="button" class="m-pstat${s.warn ? ' warn' : ''}${s.tab === currentTab ? ' on' : ''}" data-go="${s.tab}"><b>${esc(String(s.n))}</b><small>${esc(s.l)}</small></button>`).join('')}</div>`;
}

/* ----- Uni > Timetable: week rails ----- */

let moonWkSel = null, moonWkPin = null, moonWkAll = [];
function moonWeekData(){
  const days = [], campusOn = campusActive(), monday = campusWeekStart(campusOn ? campusWeekOffset : 0);
  for(let i = 0; i < 7; i++){
    const d = new Date(monday); d.setDate(d.getDate() + i);
    const ds = todayStr(d);
    let cls, notes;
    if(campusOn){
      cls = campusSessionsOn(ds).map(s => ({ n: s.subject, room: s.room || '', a: hoursOf(s.start), b: hoursOf(s.end), cancelled: !!s.cancelled, extra: !!(s.extra || s.isExtra) }));
      notes = campusEventsOn(ds).map(e => e.name);
    } else {
      const name = d.toLocaleDateString(undefined, { weekday: 'long' });
      const slots = (state.timetable.days || {})[name] || [];
      cls = slots.map((slot, j) => { const t = slot && parseSlotTimes(state.timetable.slots[j]); return t ? { n: slot.subject, room: slot.room || '', a: t.start / 60, b: t.end / 60 } : null; }).filter(Boolean);
      notes = (state.timetableOverrides || []).filter(o => o.day === name).map(o => o.text);
    }
    days.push({ d, ds, cls: cls.sort((x, y) => x.a - y.a), notes });
  }
  return days.filter((x, i) => i < 5 || x.cls.length || x.notes.length);
}

function moonWkLight(k){
  document.querySelectorAll('#m-week .m-blk').forEach(b => b.classList.toggle('dim', !!k && b.dataset.s !== k));
  document.querySelectorAll('#m-week .m-wk-chip').forEach(b => b.classList.toggle('lit', !!k && b.dataset.s === k));
}

function moonWkSide(c){
  const today = todayStr(), firstUp = moonWkAll.find(x => !x.cancelled && !x.past), isNext = c === firstUp;
  const dayLabel = c.ds === today ? 'Today' : parseLocalDate(c.ds).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'short' });
  const a = moonAttendance(c.n), T = attendanceTarget();
  let att;
  if(a){
    const pct = a.present / a.total * 100;
    att = `<div class="m-wk-att"><div class="m-wk-big ${pct < T ? 'bad' : ''}">${Math.round(pct)}<small>%</small></div><div class="m-wk-bar"><i style="width:${Math.min(100, pct)}%"></i><b style="left:${T}%" title="Target ${T}%"></b></div><p>${esc(moonSkipsText(a))}</p></div>`;
  } else {
    att = `<p class="m-wk-dim">${esc(campus.data && campus.data.attendance ? say('Not counted for attendance.', 'Not counted for attendance. Free real estate.') : say('Connect Digiicampus to see attendance here.', 'Connect Digiicampus and your attendance shows up here.'))}</p>`;
  }
  const slots = moonWkAll.filter(x => x.n === c.n).map(x => `<button type="button" class="m-wk-slot${x === c ? ' on' : ''}${x.cancelled ? ' cancelled' : ''}" data-i="${x.i}">${moonWeekday(x.ds)} ${moonClock(x.a)}</button>`).join('');
  return `<div class="m-wk-strip" style="background:${colorForSubject(c.n)}"></div>
    <p class="m-wk-k">${c.cancelled ? 'Cancelled' : isNext ? 'Next up' : esc(dayLabel)}</p>
    <h3>${esc(c.n)}</h3>
    <p class="m-wk-when">${isNext || c.cancelled ? esc(dayLabel) + ', ' : ''}${moonClock(c.a)} to ${moonClock(c.b)}${c.room ? ' · ' + esc(c.room) : ''}</p>
    ${att}
    <p class="m-wk-k">This week</p><div class="m-wk-slots">${slots}</div>`;
}

function renderMoonWeek(){
  const card = document.getElementById('card-timetable');
  if(!card) return;
  const on = moonOn() && !ttEditing;
  card.classList.toggle('m-rails-on', on);
  if(!on) return;
  let root = document.getElementById('m-week');
  if(!root){
    card.querySelector('.card-head').insertAdjacentHTML('afterend', '<div id="m-week" class="m-week"></div>');
    root = document.getElementById('m-week');
    root.addEventListener('mouseover', (e) => { const ch = e.target.closest('.m-wk-chip'); if(ch) moonWkLight(ch.dataset.s); });
    root.addEventListener('mouseout', (e) => { if(e.target.closest('.m-wk-chip')) moonWkLight(moonWkPin); });
    root.addEventListener('click', (e) => {
      const ch = e.target.closest('.m-wk-chip');
      if(ch){ moonWkPin = moonWkPin === ch.dataset.s ? null : ch.dataset.s; renderMoonWeek(); return; }
      const b = e.target.closest('[data-i]');
      const c = b && moonWkAll[+b.dataset.i];
      if(c){ moonWkSel = `${c.ds}|${c.a}|${c.n}`; renderMoonWeek(); }
    });
  }
  const days = moonWeekData(), today = todayStr(), nowH = moonNowH(), key = (n) => String(n).toLowerCase().trim();
  moonWkAll = [];
  days.forEach((day, di) => day.cls.forEach(c => Object.assign(c, { di, ds: day.ds, i: moonWkAll.push(c) - 1, past: day.ds < today || (day.ds === today && c.b <= nowH) })));
  if(!moonWkAll.length){
    root.innerHTML = `<div class="empty">${esc(say('No classes this week.', 'No classes this week. Holiday mode: on.'))}</div>`;
    return;
  }
  let from = 8, to = 18;
  moonWkAll.forEach(c => { from = Math.min(from, Math.floor(c.a)); to = Math.max(to, Math.ceil(c.b)); });
  const pos = (h) => ((h - from) / (to - from) * 100).toFixed(3) + '%';
  const span = (a, b) => `left:${pos(a)}; width:calc(${pos(b)} - ${pos(a)})`;
  const hrs = (g) => `${+g.toFixed(1)} h`;
  const hourLabel = (h) => use24Hour() ? `${h}:00` : `${h % 12 || 12} ${h < 12 ? 'AM' : 'PM'}`;
  let sel = moonWkAll.findIndex(c => `${c.ds}|${c.a}|${c.n}` === moonWkSel);
  if(sel < 0){ sel = moonWkAll.findIndex(c => !c.cancelled && !c.past); if(sel < 0) sel = 0; }
  const T = attendanceTarget();

  const chips = [...new Set(moonWkAll.map(c => c.n))].map(n => {
    const a = moonAttendance(n), pct = a ? Math.round(a.present / a.total * 100) : null;
    return `<button type="button" class="m-wk-chip${moonWkPin === key(n) ? ' on' : ''}" data-s="${esc(key(n))}" style="--c:${colorForSubject(n)}"><i></i>${esc(n)}${pct != null ? `<small class="${pct < T ? 'bad' : ''}">${pct}%</small>` : ''}</button>`;
  }).join('');
  let scale = '';
  for(let h = from + (from % 2); h <= to; h += 2) scale += `<span style="left:${pos(h)}">${hourLabel(h)}</span>`;
  const rows = days.map((day, di) => {
    const isToday = day.ds === today, cls = moonWkAll.filter(c => c.di === di), live = cls.filter(c => !c.cancelled);
    let gaps = '';
    for(let k = 1; k < live.length; k++){
      const g = live[k].a - live[k - 1].b;
      if(g >= 1) gaps += `<span class="m-gap" style="${span(live[k - 1].b, live[k].a)}">${esc(say(`Free for ${hrs(g)}`, `Free for ${hrs(g)}`, `${hrs(g)} off`))}</span>`;
    }
    const blocks = cls.map(c => `<button type="button" class="m-blk${c.cancelled ? ' cancelled' : ''}${c.extra ? ' extra' : ''}${c.past ? ' past' : ''}${c.i === sel ? ' sel' : ''}" data-i="${c.i}" data-s="${esc(key(c.n))}" style="${span(c.a, c.b)}; --c:${colorForSubject(c.n)}" title="${esc(`${c.n}, ${moonClock(c.a)} to ${moonClock(c.b)}${c.room ? ', ' + c.room : ''}${c.cancelled ? ' (cancelled)' : ''}`)}"><b>${esc(c.n)}</b><small>${moonClock(c.a)}</small></button>`).join('');
    const now = isToday && nowH >= from && nowH <= to ? `<i class="m-now" style="left:${pos(nowH)}"><em>Now</em></i>` : '';
    const free = cls.length ? '' : `<span class="m-wk-free">${esc(day.notes[0] || say('No classes', 'No classes. Nap time.'))}</span>`;
    const note = cls.length && day.notes.length ? `<small class="m-wk-note" title="${esc(day.notes.join(', '))}">${esc(day.notes[0])}</small>` : '';
    return `<div class="m-wk-row${isToday ? ' today' : ''}"><div class="m-wk-day"><b>${day.d.toLocaleDateString(undefined, { weekday: 'short' })} <span>${day.d.getDate()}</span></b>${isToday ? '<em>Today</em>' : ''}${note}</div><div class="m-wk-track">${gaps}${blocks}${now}${free}</div></div>`;
  }).join('');
  const changes = moonWkAll.filter(c => c.cancelled || c.extra);
  const chg = changes.length ? `<div class="m-wk-changes"><p>${esc(say("This week's changes", "This week's plot twists"))}</p>${changes.map(c => `<button type="button" class="m-wk-chg" data-i="${c.i}">${c.cancelled ? 'Cancelled' : 'Extra'}: ${esc(c.n)}, ${moonWeekday(c.ds)} ${moonClock(c.a)}</button>`).join('')}</div>` : '';
  root.innerHTML = `<div class="m-wk-chips">${chips}</div><div class="m-wk-body"><div class="m-wk-main"><div class="m-wk-scale">${scale}</div>${rows}${chg}</div><aside class="m-wk-side">${moonWkSide(moonWkAll[sel])}</aside></div>`;
  moonWkLight(moonWkPin);
}

/* ----- Uni > Attendance: a what-if bar and one row per subject ----- */

let moonWhatIf = { mode: 'skip', n: 0 };
function moonAttSquares(c){
  if(!campusActive()) return '';
  const today = todayStr(), nowH = moonNowH(), k = String(c.name).toLowerCase().trim();
  const match = (s) => { const m = String(s.subject).toLowerCase().trim(); return m === k || m.includes(k) || k.includes(m); };
  const held = campus.data.sessions.filter(s => !s.cancelled && match(s) && (s.date < today || (s.date === today && hoursOf(s.end) <= nowH)))
    .sort((a, b) => (a.date + a.start) < (b.date + b.start) ? -1 : 1).slice(-12);
  const missed = new Set(c.missed || []);
  return `<div class="m-att-sq" aria-hidden="true">${held.map(s => `<i class="${missed.has(s.date) ? 'miss' : ''}" title="${esc(shortDate(s.date) + (missed.has(s.date) ? ', missed' : ''))}"></i>`).join('')}</div>`;
}
function renderMoonAttendance(){
  const att = campus.data && campus.data.attendance, el = document.getElementById('attendance-body');
  if(!moonOn() || !att || !el) return;
  if(!el.dataset.mBound){
    el.dataset.mBound = '1';
    el.addEventListener('click', (e) => {
      if(!moonOn()) return;
      const m = e.target.closest('[data-wi]'), n = e.target.closest('[data-wn]');
      if(m) moonWhatIf.mode = m.dataset.wi;
      else if(n) moonWhatIf.n = n.dataset.wn === '0' ? 0 : Math.max(0, Math.min(30, moonWhatIf.n + Number(n.dataset.wn)));
      else return;
      renderMoonAttendance();
    });
  }
  const T = attendanceTarget(), { mode, n } = moonWhatIf;
  const pos = (p) => ((Math.max(50, Math.min(100, p)) - 50) * 2).toFixed(2);
  const rows = att.courses.map(c => {
    if(!c.total) return `<div class="m-att-row" style="--c:${colorForSubject(c.name)}"><div class="m-att-name"><b>${esc(c.name)}</b><small>No classes yet</small></div></div>`;
    const cur = c.present / c.total * 100;
    const a = { present: c.present + (mode === 'attend' ? n : 0), total: c.total + n };
    const nxt = a.present / a.total * 100, lo = Math.min(cur, nxt), hi = Math.max(cur, nxt);
    const left = Math.max(0, (c.scheduled || 0) - (c.present + c.absent));
    return `<div class="m-att-row" style="--c:${colorForSubject(c.name)}">
      <div class="m-att-name"><b>${esc(c.name)}</b><small>${c.present} of ${c.total} attended${left ? ` · ${left} left` : ''}</small></div>
      ${moonAttSquares(c)}
      <div class="m-att-bar" title="50% to 100%"><i class="fill${nxt < T ? ' bad' : ''}" style="width:${pos(lo)}%"></i>${n && hi > lo ? `<i class="delta ${nxt < cur ? 'loss' : 'gain'}" style="left:${pos(lo)}%; width:${(pos(hi) - pos(lo)).toFixed(2)}%"></i>` : ''}<b class="target" style="left:${pos(T)}%" title="Target ${T}%"></b></div>
      <div class="m-att-pct${nxt < T ? ' bad' : ''}"><b>${Math.round(nxt)}%</b><small>${esc(moonSkipsText(a))}</small></div>
    </div>`;
  }).join('');
  el.innerHTML = `
    <div class="m-att-top"><div class="m-att-big${att.percentage < T ? ' bad' : ''}">${att.percentage.toFixed(1)}<small>%</small></div>
      <p>${att.present} of ${att.total} classes this term · ${att.absent} missed · target ${T}%</p></div>
    <div class="m-whatif"><span>What if I</span>
      <div class="segmented"><button type="button" data-wi="skip" class="${mode === 'skip' ? 'active' : ''}">skip</button><button type="button" data-wi="attend" class="${mode === 'attend' ? 'active' : ''}">attend</button></div>
      <span>the next</span>
      <div class="m-wi-n"><button type="button" data-wn="-1" aria-label="Fewer">−</button><b>${n}</b><button type="button" data-wn="1" aria-label="More">+</button></div>
      <span>${n === 1 ? 'class' : 'classes'} of each?</span>
      ${n ? `<button type="button" class="m-wi-reset" data-wn="0">${esc(say('Back to now', 'Back to reality'))}</button>` : ''}
    </div>
    <div class="m-att-rows">${rows}</div>`;
}

/* ----- Planner > Tasks: the week strip and a Next deadline card ----- */

let moonPlDay = null;
function moonPlRow(x){
  const icon = x.k === 'due' ? '<i class="m-pl-dia" aria-hidden="true"></i>' : '<i class="m-pl-cir" aria-hidden="true"></i>';
  return `<div class="m-pl-row">${icon}<b>${esc(x.t)}</b><small>${x.day < 0 ? 'Overdue' : x.at != null ? moonClock(x.at) : 'Any time'}</small><button type="button" class="m-pl-tick" data-tick="${x.k}|${esc(x.k === 'due' ? x.key : x.id)}" title="Mark done" aria-label="Mark ${esc(x.t)} done"></button></div>`;
}
function renderMoonPlanner(){
  const wk = document.getElementById('m-plweek'), rail = document.getElementById('m-plrail');
  if(!wk || !rail || !moonOn()) return;
  const items = moonPlate(), today = todayStr(), monday = campusWeekStart(0);
  const overdue = items.filter(x => x.day < 0);
  const strip = Array.from({ length: 7 }, (_, i) => {
    const d = new Date(monday); d.setDate(d.getDate() + i);
    const ds = todayStr(d), off = daysFromToday(ds), its = items.filter(x => x.day === off);
    const marks = its.slice(0, 6).map(x => x.k === 'due' ? '<i class="m-pl-dia"></i>' : '<i class="m-pl-cir"></i>').join('');
    return `<button type="button" class="m-pl-day${ds === today ? ' today' : ''}${ds === moonPlDay ? ' on' : ''}${ds < today ? ' past' : ''}" data-day="${ds}"><small>${d.toLocaleDateString(undefined, { weekday: 'short' })}</small><b>${d.getDate()}</b><span class="m-pl-marks">${marks || '<i class="m-pl-none"></i>'}</span></button>`;
  }).join('');
  let list = '';
  if(moonPlDay){
    const off = moonPlDay === 'overdue' ? null : daysFromToday(moonPlDay);
    const its = (off === null ? overdue : items.filter(x => x.day === off)).sort((a, b) => (a.at ?? 99) - (b.at ?? 99));
    const title = off === null ? 'Overdue' : off === 0 ? 'Today' : parseLocalDate(moonPlDay).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'short' });
    list = `<div class="m-pl-list"><p class="m-k">${esc(title)}</p>${its.length ? its.map(moonPlRow).join('') : `<p class="m-dim">${esc(say('Nothing on this day.', 'Nothing on this day. Suspiciously free.'))}</p>`}</div>`;
  }
  wk.innerHTML = `<div class="m-pl-head"><div><h3>This week</h3><p>${esc(say('Circles are tasks, diamonds are deadlines. Pick a day to see it.', 'Circles are tasks, diamonds are deadlines. Pick a day, face your fate.'))}</p></div>${overdue.length ? `<button type="button" class="m-pl-over${moonPlDay === 'overdue' ? ' on' : ''}" data-day="overdue">${overdue.length} overdue</button>` : ''}</div><div class="m-pl-strip">${strip}</div>${list}`;

  const dues = items.filter(x => x.k === 'due').sort((a, b) => (a.day - b.day) || ((a.at ?? 23.99) - (b.at ?? 23.99)));
  const next = dues[0];
  let cd = '', hot = false;
  if(next){
    const at = parseLocalDate(today); at.setDate(at.getDate() + next.day);
    const h = next.at ?? 23.99; at.setHours(Math.floor(h), Math.round((h % 1) * 60), 0, 0);
    const mins = Math.round((at - Date.now()) / 60000);
    hot = mins < 8 * 60;
    cd = mins < 0 ? say('Overdue', 'Overdue. Uh oh.') : mins < 60 ? `in ${mins} min` : mins < 48 * 60 ? `in ${Math.floor(mins / 60)} h ${mins % 60} min` : `in ${Math.floor(mins / 1440)} days`;
  }
  const mine = state.tasks.filter(t => !t.date || t.date === today), done = mine.filter(t => t.done).length, total = mine.length;
  const segs = total ? Array.from({ length: Math.min(total, 14) }, (_, i) => `<i class="${i < Math.round(done / total * Math.min(total, 14)) ? 'on' : ''}"></i>`).join('') : '';
  rail.innerHTML = `<p class="m-k">Next deadline</p>
    ${next ? `<h3>${esc(next.t)}</h3><p class="m-cd${hot ? ' hot' : ''}">${esc(cd)}</p><button type="button" class="btn" data-focus>${esc(say('Focus on it', 'Lock in on it'))}</button>` : `<p class="m-dim">${esc(say('No deadlines coming up.', 'No deadlines coming up. Enjoy the peace.'))}</p>`}
    <p class="m-k">Today's tasks</p>
    ${total ? `<div class="m-segs">${segs}</div><p class="m-dim">${done} of ${total} done</p>` : `<p class="m-dim">${esc(say('No tasks for today.', 'No tasks for today. Living the dream.'))}</p>`}`;
  rail.dataset.next = next ? next.t : '';
}
(function moonPlannerBuild(){
  const page = document.querySelector('.page[data-page="focus"]');
  if(!page) return;
  page.insertAdjacentHTML('afterbegin', '<section class="card m-only" id="m-plweek"></section>');
  page.querySelector('.stack')?.insertAdjacentHTML('afterbegin', '<section class="card m-only" id="m-plrail"></section>');
  page.addEventListener('click', (e) => {
    if(!moonOn()) return;
    const day = e.target.closest('[data-day]');
    if(day){ moonPlDay = moonPlDay === day.dataset.day ? null : day.dataset.day; renderMoonPlanner(); return; }
    const tick = e.target.closest('[data-tick]');
    if(tick){
      const [k, id] = tick.dataset.tick.split(/\|(.*)/s);
      if(k === 'due') completeDeadline(id); else toggleTask(id);
      showToast(sayAny('Done', 'Done. Look at you go.', 'Ticked off. Legend behaviour.'));
      return;
    }
    if(e.target.closest('[data-focus]')){
      if(!pomo.running) pomoToggle();
      const what = document.getElementById('m-plrail').dataset.next;
      showToast(sayAny(`Focusing on ${what}`, `Locked in on ${what}. Phone down.`));
    }
  });
})();

/* ----- Keeping the pages current ----- */

function renderMoonPages(){
  renderMoonPageHead();
  if(moonOn() && currentSection === 'planner') renderMoonPlanner();
}
['navigate', 'renderTasks', 'renderAgenda', 'renderAcademics', 'renderInbox', 'renderFinances', 'renderHabits', 'renderPageTabs']
  .forEach(name => { if(typeof window[name] === 'function') hookRender(name, () => moonSoon(renderMoonPages)); });
hookRender('renderTimetable', renderMoonWeek);
hookRender('renderAttendance', renderMoonAttendance);
setInterval(() => {
  if(!moonOn() || document.hidden) return;
  if(currentSection === 'uni' && currentTab === 'timetable' && !document.querySelector('#m-week:hover')) renderMoonWeek();
  if(currentSection === 'planner' && !document.querySelector('.page[data-page="focus"]:hover')) renderMoonPlanner();
  renderMoonPageHead();
}, 60000);
/* ===== The tray menu's colours =====
   The native tray menu (right-click on the tray icon) is drawn by PCC, not Windows: send it
   the current look's colours, solid (blended over the background), after every look change. */
let moonTraySent = '', moonTrayTimer = 0;
function moonSolid(color, over){
  const c = moonSolid.c || (moonSolid.c = Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext('2d', { willReadFrequently: true }));
  c.clearRect(0, 0, 1, 1);
  c.fillStyle = over || '#000'; c.fillRect(0, 0, 1, 1);
  c.fillStyle = '#000'; c.fillStyle = color || '#000'; c.fillRect(0, 0, 1, 1);
  const [r, g, b] = c.getImageData(0, 0, 1, 1).data;
  return '#' + [r, g, b].map(v => v.toString(16).padStart(2, '0')).join('');
}
function moonSendTrayLook(){
  if(!window.pcc || typeof window.pcc.setTrayLook !== 'function') return;
  const cs = getComputedStyle(document.documentElement), v = (n) => cs.getPropertyValue(n).trim();
  const dark = document.documentElement.dataset.theme !== 'light';
  const moon = moonOn();
  const bg = moonSolid(moon ? (v('--bg-2') || v('--bg')) : (v('--panel') || v('--bg')), dark ? '#000' : '#fff');
  const look = [bg, moonSolid(v('--ink'), bg), moonSolid(moon ? v('--muted') : v('--ink-dim'), bg), moonSolid(moon ? v('--moon') : v('--accent'), bg), moonSolid(moon ? v('--line-2') : v('--line-strong'), bg), dark ? 'dark' : 'light'];
  const key = look.join();
  if(key === moonTraySent) return;
  moonTraySent = key;
  try { window.pcc.setTrayLook(...look); } catch(e){}
}
if(typeof applyAppearance === 'function'){
  const moonApplyBefore = applyAppearance;
  applyAppearance = function(...args){
    const r = moonApplyBefore.apply(this, args);
    clearTimeout(moonTrayTimer);
    moonTrayTimer = setTimeout(moonSendTrayLook, 400);
    return r;
  };
}
setTimeout(moonSendTrayLook, 1500);
/* ===== The rest of v5's pages =====
   In the new look each of these cards gets a v5 view (.m-x) over the original. The original
   controls stay in the card, hidden, and every action goes through PCC's own functions, so
   saving, syncing and the island keep working. Switching the new look off shows the old cards. */

function moonX(cardId, onClick){
  const card = document.getElementById(cardId);
  if(!card) return null;
  let x = card.querySelector(':scope > .m-x');
  if(!x){
    x = document.createElement('div');
    x.className = 'm-x';
    const head = card.querySelector(':scope > .card-head');
    if(head) head.after(x); else card.prepend(x);
    if(onClick) x.addEventListener('click', onClick);
  }
  card.classList.add('m-rb');
  return x;
}
function moonUnX(cardId){ const c = document.getElementById(cardId); if(c) c.classList.remove('m-rb'); }
const moonRs = (v) => '₹' + Math.round(v).toLocaleString('en-IN');
const moonInitial = (s) => esc(String(s || '?').trim().charAt(0).toUpperCase() || '?');
function moonTwoClick(btn, label, run){
  if(btn.dataset.armed){ run(); return; }
  btn.dataset.armed = '1'; const was = btn.textContent; btn.textContent = label; btn.classList.add('armed');
  setTimeout(() => { if(btn.isConnected){ delete btn.dataset.armed; btn.textContent = was; btn.classList.remove('armed'); } }, 2600);
}

/* ----- Inbox > Mail: a list and a reading pane ----- */
const MOON_MAILC = { important: '#FFB86B', opportunity: '#A3E27C', info: '#74D3F4', new: '#C9B8FF', ignore: '#8A93A3', senders: '#8FB0FF' };
let moonMailSel = null;
function moonMailRead(m){
  const sort = mailCategory(m), cat = MAIL_CATEGORIES[sort.category] || { label: '' };
  const name = m.fromName || m.fromAddress, upcoming = m.due && m.due.date >= todayStr();
  const when = new Date(m.date).toLocaleString(undefined, { weekday: 'short', day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', hour12: !use24Hour() });
  const chips = [`<span class="m-chip static" style="--c:${MOON_MAILC[sort.category]}"><i></i>${esc(cat.label)}</span>`,
    m.course ? `<span class="m-chip static" style="--c:${colorForSubject(m.course)}"><i></i>${esc(m.course)}</span>` : '',
    m.audience === 'direct' ? '<span class="m-chip static" style="--c:var(--lamp)"><i></i>To you</span>' : m.audience === 'cc' ? '<span class="m-chip static" style="--c:var(--lamp)"><i></i>Cc you</span>' : ''].join('');
  const due = upcoming && !m.deadlineAdded
    ? `<div class="m-sugg"><span class="m-dia"></span><span class="m-sugg-t"><b>${esc(say('This has a deadline', 'Psst. This one has a deadline.'))}</b><small>${esc(dueLabel(m.due))}</small></span><input type="date" data-due-for="${esc(m.key)}" value="${esc(m.due.date)}" aria-label="Deadline date"><button type="button" class="btn btn-primary" data-adddue="${esc(m.key)}">Add to my plate</button></div>`
    : m.deadlineAdded && m.due ? `<div class="m-sugg done"><span class="m-dia"></span><span class="m-sugg-t"><b>On your plate</b><small>${esc(dueLabel(m.due))}</small></span></div>` : '';
  const sorter = !inbox.rules[m.fromAddress] ? `<div class="m-sorter"><span>${esc(say('Sort mail from this sender as', 'Where does this sender belong?'))}</span>${SENDER_LABELS.map(l => `<button type="button" class="m-chip" data-label="${l}" data-addr="${esc(m.fromAddress)}" style="--c:${MOON_MAILC[l]}"><i></i>${MAIL_CATEGORIES[l].short}</button>`).join('')}</div>` : '';
  return `<div class="m-mh">${chips}<span class="m-mwhen">${esc(when)}</span></div>
    <h2>${esc(m.subject || '(no subject)')}</h2>
    <p class="m-mfrom">From <b>${esc(name)}</b> <small>${esc(m.fromAddress)}</small></p>
    ${sort.promoted && sort.label !== 'new' ? `<p class="m-dim">${esc(sort.promoted)}, so it moved up from ${esc(MAIL_CATEGORIES[sort.label].label)}.</p>` : ''}
    <div class="m-mbody"><p>${esc(m.snippet || '')}${(m.snippet || '').length >= 200 ? '…' : ''}</p></div>
    ${due}${sorter}
    <div class="m-mact">${inboxAccount.gmail && m.messageId ? `<button type="button" class="btn" data-open="${esc(m.key)}">Open in Gmail</button>` : ''}<button type="button" class="btn ${m.done ? '' : 'btn-primary'}" data-done="${esc(m.key)}" data-v="${!m.done}">${m.done ? 'Not done' : 'Done'}</button></div>
    <p class="m-mnote">${esc(say('PCC only reads your mail and keeps a short preview. Open it in Gmail for the rest.', 'PCC only reads your mail, never sends or moves it. This is the preview; Gmail has the rest.'))}</p>`;
}
function renderMoonMail(){
  if(!moonOn()) return moonUnX('card-inbox');
  const x = moonX('card-inbox', (e) => {
    const t = e.target.closest('[data-mtab],[data-mail],[data-adddue],[data-label],[data-open],[data-done],[data-mgo]');
    if(!t) return;
    if(t.dataset.mtab) return showInboxTab(t.dataset.mtab);
    if(t.dataset.mail){
      moonMailSel = t.dataset.mail;
      const m = inbox.messages.find(z => z.key === moonMailSel);
      if(m && !m.seen){ m.seen = true; saveInbox(); }
      return renderInbox();
    }
    if(t.dataset.adddue) return addMailDeadline(t.dataset.adddue);
    if(t.dataset.label) return setSenderLabel(t.dataset.addr, t.dataset.label);
    if(t.dataset.open) return openMail(t.dataset.open);
    if(t.dataset.done) return setMailDone(t.dataset.done, t.dataset.v === 'true');
    if(t.dataset.mgo) return openSettingsAt('mail');
  });
  if(!x) return;
  const counts = inboxCounts();
  const notice = inboxError === 'not-configured'
    ? `<div class="m-notice">${esc(say("Mail isn't set up yet.", "Mail isn't set up yet, so this inbox is just vibes."))} <button type="button" class="btn" data-mgo="1">Open mail settings</button></div>`
    : inboxError ? `<div class="m-notice bad">${esc(inboxError)}</div>` : '';
  const chips = [...Object.keys(MAIL_CATEGORIES), 'senders'].map(t => `<button type="button" class="m-chip" data-mtab="${t}" aria-pressed="${t === inboxTab}" style="--c:${MOON_MAILC[t]}"><i></i>${t === 'senders' ? 'Senders' : MAIL_CATEGORIES[t].label}${counts[t] ? `<small>${counts[t]}</small>` : ''}</button>`).join('');
  let body;
  if(inboxTab === 'senders') body = `<div class="m-senders">${renderInboxSenders()}</div>`;
  else {
    const list = inboxTabList();
    if(!list.some(m => m.key === moonMailSel)) moonMailSel = list[0] ? list[0].key : null;
    const waiting = !list.length && !inboxError && !inboxChecked && !inbox.messages.length;
    const items = list.map(m => {
      const c = m.course ? colorForSubject(m.course) : MOON_MAILC[mailCategory(m).category];
      return `<button type="button" class="m-mi${m.seen ? '' : ' new'}${m.done ? ' done' : ''}" data-mail="${esc(m.key)}" aria-selected="${m.key === moonMailSel}" style="--h:${c}"><span class="m-mtop"><b>${esc(m.fromName || m.fromAddress)}</b><small>${esc(mailWhen(m.date))}</small></span><span class="m-ms">${esc(m.subject || '(no subject)')}</span><span class="m-mp">${esc(m.snippet || '')}</span>${m.due && m.due.date >= todayStr() && !m.deadlineAdded ? `<span class="m-mdue"><i class="m-dia"></i>${esc(dueLabel(m.due))}</span>` : ''}</button>`;
    }).join('');
    const sel = list.find(m => m.key === moonMailSel);
    body = `<div class="m-mail"><div class="m-mlist">${items || (waiting ? skeletonRows(4, true) : `<p class="m-empty">${esc(say('Nothing here.', 'Nothing here. Inbox peace achieved.'))}</p>`)}</div>
      <div class="m-mread">${sel ? moonMailRead(sel) : `<div class="m-mread-empty"><p>${esc(say('Pick a mail to read it.', 'Pick a mail. Any mail.'))}</p></div>`}</div></div>`;
  }
  x.innerHTML = notice + `<div class="m-chips">${chips}</div>` + body;
}

/* ----- Inbox > Chats: a third pane for the open chat ----- */
function renderMoonChatSide(){
  const page = document.getElementById('chats-page');
  if(!page) return;
  let side = document.getElementById('m-chat-side');
  if(!side){
    page.insertAdjacentHTML('beforeend', '<aside class="m-chat-side m-only" id="m-chat-side"></aside>');
    side = document.getElementById('m-chat-side');
    side.addEventListener('click', (e) => {
      const t = e.target.closest('[data-share],[data-copy],[data-leave]');
      if(!t) return;
      if(t.dataset.share){ const ch = msg.channels.find(c => c.id === t.dataset.share); toggleChannelShare(t.dataset.share, !(ch && ch.share)); renderChats(); return; }
      if(t.dataset.copy) return copyChannelCode(t.dataset.copy);
      if(t.dataset.leave) moonTwoClick(t, 'Sure? Click again', () => { removeChannel(t.dataset.leave); renderChats(); });
    });
  }
  const chat = moonOn() && chatList().find(c => c.id === openChat);
  page.classList.toggle('m-3', !!chat);
  if(!chat){ side.innerHTML = ''; return; }
  const ch = chat.channel, busy = activePresence().filter(p => p.channelId === chat.id), n = chatMessages(chat.id).length;
  side.innerHTML = `<div class="m-ps"><span class="m-av big" style="--h:${ch ? colorForSubject(chat.name) : 'var(--moon)'}">${moonInitial(chat.name)}</span><b>${esc(chat.name)}</b>
      <small>${busy.length ? esc(busy.map(p => `${p.from} is ${p.state === 'break' ? 'on a break' : 'focusing'}`).join(', ')) : ch ? `${n} message${n === 1 ? '' : 's'}` : esc(say('From the person who makes PCC', 'Straight from the guy who makes PCC'))}</small></div>
    ${ch ? `<p class="m-k">For this chat</p>
      <div class="m-srow"><span>Share my focus timer<small>They see when you're focusing</small></span><button type="button" class="m-sw" role="switch" aria-checked="${!!ch.share}" aria-label="Share my focus timer" data-share="${ch.id}"></button></div>
      <button type="button" class="btn m-wide" data-copy="${ch.id}">Copy invite code</button>
      <button type="button" class="btn m-wide m-danger" data-leave="${ch.id}">Leave this chat</button>
      <p class="m-dim m-small">${esc(say('Messages go through a public relay (ntfy.sh). Fine for "call me", not for anything private.', 'Messages go through a public relay (ntfy.sh). Fine for "call me", not for your secrets.'))}</p>` : ''}`;
}

/* ----- Planner > Notes: a list and an editor ----- */
let moonNoteSel = null, moonNoteQ = '', moonNoteSave = 0;
function moonNoteWords(n){ const b = (n.body || '').replace(/^(\[[ xX]\] ?|[-*] )/gm, '').replace(/\*\*/g, '').trim(); return b ? b.split(/\s+/).length : 0; }
function moonNotesList(){
  const el = document.getElementById('m-nitems');
  if(!el) return;
  const q = moonNoteQ.toLowerCase();
  const list = state.notes.filter(n => !q || ((n.title || '') + ' ' + (n.body || '')).toLowerCase().includes(q)).sort((a, b) => (b.updatedAt || 0) - (a.updatedAt || 0));
  el.innerHTML = list.map(n => `<button type="button" class="m-ni" data-note="${n.id}" aria-selected="${n.id === moonNoteSel}"><span class="m-nt"><b>${esc(n.title || 'Untitled')}</b></span><span class="m-np">${esc((n.body || '').split('\n').find(l => l.trim()) || say('Empty', 'Empty. For now.'))}</span><small>${n.updatedAt ? esc(describeAgo(n.updatedAt)) : ''}</small></button>`).join('')
    || `<p class="m-empty">${esc(state.notes.length ? say('No notes match.', 'No notes match. Did you write it on your hand?') : say('No notes yet.', 'No notes yet. Big brain, keeping it all in your head?'))}</p>`;
}
function moonNoteMeta(){
  const n = state.notes.find(z => z.id === moonNoteSel), el = document.getElementById('m-nmeta');
  if(!n || !el) return;
  const w = moonNoteWords(n);
  el.querySelector('.m-nwords').textContent = `${w} word${w === 1 ? '' : 's'}`;
}
function renderMoonNotes(){
  if(!moonOn()) return moonUnX('card-notes');
  const card = document.getElementById('card-notes');
  const old = card && card.querySelector(':scope > .m-x');
  if(old && old.contains(document.activeElement) && document.activeElement.matches('.m-ntitle,.m-nbody,.m-nsearch')){ moonNotesList(); return; }
  const x = moonX('card-notes', (e) => {
    const t = e.target.closest('[data-note],[data-nnew],[data-nfmt],[data-ndel]');
    if(!t) return;
    if(t.dataset.note){ moonNoteSel = t.dataset.note; renderMoonNotes(); return; }
    if(t.dataset.nnew){
      moonNoteQ = ''; addNote();
      if(state.notes[0]){ moonNoteSel = state.notes[0].id; updateNote(moonNoteSel, 'title', ''); }
      renderMoonNotes();
      setTimeout(() => { const ti = document.querySelector('#card-notes .m-ntitle'); if(ti) ti.focus(); }, 30);
      return;
    }
    if(t.dataset.nfmt){ moonNformat(t.dataset.nfmt); return; }
    if(t.dataset.ndel) moonTwoClick(t, 'Delete for good?', () => { state.notes = state.notes.filter(n => n.id !== moonNoteSel); Store.set('notes', state.notes); moonNoteSel = null; renderNotes(); });
  });
  if(!x) return;
  if(!x.dataset.inp){
    x.dataset.inp = '1';
    x.addEventListener('input', (e) => {
      const el = e.target;
      if(el.matches('.m-nsearch')){ moonNoteQ = el.value; moonNotesList(); return; }
      if(!el.matches('.m-ntitle,.m-nbody')) return;
      const n = state.notes.find(z => z.id === moonNoteSel); if(!n) return;
      const field = el.matches('.m-ntitle') ? 'title' : 'body';
      if(field === 'body'){ moonNfix(el); moonNsnap(el); }
      n[field] = field === 'body' ? moonNoteMd(el) : el.value;
      const sv = document.getElementById('m-nsaved'); if(sv){ sv.textContent = 'Saving…'; sv.classList.add('busy'); }
      moonNoteMeta();
      clearTimeout(moonNoteSave);
      moonNoteSave = setTimeout(() => { updateNote(n.id, field, n[field]); const s2 = document.getElementById('m-nsaved'); if(s2){ s2.textContent = 'Saved'; s2.classList.remove('busy'); } moonNotesList(); }, 600);
    });
  }
  if(!state.notes.some(n => n.id === moonNoteSel)) moonNoteSel = state.notes.length ? [...state.notes].sort((a, b) => (b.updatedAt || 0) - (a.updatedAt || 0))[0].id : null;
  const n = state.notes.find(z => z.id === moonNoteSel);
  x.innerHTML = `<div class="m-notes">
    <div class="m-nlist"><div class="m-nlist-top"><input class="m-nsearch" type="search" placeholder="Search notes" aria-label="Search notes" value="${esc(moonNoteQ)}"><button type="button" class="btn btn-primary" data-nnew="1">New</button></div><div id="m-nitems"></div></div>
    <div class="m-ned">${n ? `<div class="m-ntools"><button type="button" data-nfmt="b" title="Bold"><b>B</b></button><button type="button" data-nfmt="list" title="List">• List</button><button type="button" data-nfmt="check" title="To-do">☐ To-do</button><span class="m-nsaved" id="m-nsaved">Saved</span></div>
      <input class="m-ntitle" value="${esc(n.title)}" placeholder="Untitled" aria-label="Title">
      <div class="m-nbody" contenteditable="true" role="textbox" aria-multiline="true" spellcheck="true" data-ph="${esc(say('Write something.', 'Start typing. Genius happens here. Sometimes.'))}" aria-label="Note">${moonNoteHtml(n.body || '')}</div>
      <div class="m-nmeta" id="m-nmeta"><span class="m-nwords"></span><span>${n.updatedAt ? 'Changed ' + esc(describeAgo(n.updatedAt)) : ''}</span><button type="button" class="btn m-danger" data-ndel="1">Delete</button></div>`
      : `<div class="m-mread-empty"><p>${esc(say('No note open. Make one with New.', 'No note open. Hit New and let the genius flow.'))}</p></div>`}</div></div>`;
  moonNotesList(); moonNoteMeta();
  const ed = x.querySelector('.m-nbody');
  if(ed){ moonNfix(ed); moonNundo = { stack: [], redo: [], cur: { md: moonNoteMd(ed), caret: 0 }, t: 0 }; }
}

/* The note editor: what you see is formatted (bold, bullets, tick boxes), what's saved stays plain text
   (**bold**, "- " and "[ ] " / "[x] " lines), so the old look and the phone read it as before.
   It keeps its own undo history: the buttons change the page in ways the browser's own undo can't follow. */
let moonNundo = null;
function moonNinline(t){ return esc(t).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>'); }
function moonNoteHtml(md){
  return String(md).split('\n').map(line => {
    let m;
    if((m = line.match(/^\[( |x|X)\] ?(.*)$/))) return `<div class="m-nck${m[1] === ' ' ? '' : ' done'}"><span class="m-nbox" contenteditable="false"></span>${moonNinline(m[2]) || '<br>'}</div>`;
    if((m = line.match(/^[-*] (.*)$/))) return `<div class="m-nli">${moonNinline(m[1]) || '<br>'}</div>`;
    return `<div>${moonNinline(line) || '<br>'}</div>`;
  }).join('');
}
function moonNinlineMd(node){
  let out = '';
  node.childNodes.forEach(c => {
    if(c.nodeType === 3){ out += c.nodeValue.replace(/\u00a0/g, ' '); return; }
    if(c.nodeType !== 1 || c.classList.contains('m-nbox')) return;
    if(c.tagName === 'BR'){ out += '\n'; return; }
    const inner = moonNinlineMd(c);
    const bold = /^(B|STRONG)$/.test(c.tagName) || (c.tagName === 'SPAN' && parseInt(c.style.fontWeight, 10) >= 600);
    out += bold && inner.trim() ? `**${inner}**` : inner;
  });
  return out;
}
function moonNoteMd(ed){
  return [...ed.childNodes].map(b => {
    const text = b.nodeType === 3 ? b.nodeValue : moonNinlineMd(b).replace(/\n$/, '');
    const cls = b.nodeType === 1 ? b.classList : null;
    const pre = cls && cls.contains('m-nck') ? (cls.contains('done') ? '[x] ' : '[ ] ') : cls && cls.contains('m-nli') ? '- ' : '';
    return text.split('\n').map((l, i) => (i ? '' : pre) + l).join('\n');
  }).join('\n').replace(/\*\*\*\*/g, '');
}
// Keeps the editor as one block per line, each to-do with its box.
function moonNfix(ed){
  [...ed.childNodes].forEach(c => {
    if(c.nodeType === 3 ? !c.nodeValue.length : c.nodeType !== 1){ if(c.nodeType !== 1) c.remove(); return; }
    if(c.nodeType === 3 || c.tagName !== 'DIV'){ const d = document.createElement('div'); c.replaceWith(d); d.appendChild(c); }
  });
  if(!ed.firstChild) ed.innerHTML = '<div><br></div>';
  [...ed.children].forEach(b => {
    const box = b.querySelector(':scope > .m-nbox');
    if(b.classList.contains('m-nck') && !box) b.insertAdjacentHTML('afterbegin', '<span class="m-nbox" contenteditable="false"></span>');
    if(!b.classList.contains('m-nck') && box) box.remove();
    b.querySelectorAll('.m-nbox').forEach(x => { if(x !== b.firstChild) x.remove(); });
  });
  ed.classList.toggle('m-nempty', ed.children.length === 1 && !ed.textContent.length && !ed.firstChild.classList.length);
}
// Puts the caret at a text offset inside one line (after its tick box).
function moonNcaretIn(b, pos){
  const w = document.createTreeWalker(b, NodeFilter.SHOW_TEXT); let t, left = pos, node = null, off = 0;
  while((t = w.nextNode())){ if(t.parentNode.closest('.m-nbox')) continue; if(left <= t.length){ node = t; off = left; break; } left -= t.length; }
  const r = document.createRange();
  if(node) r.setStart(node, off);
  else { const box = b.querySelector(':scope > .m-nbox'); if(box) r.setStartAfter(box); else r.setStart(b, 0); }
  r.collapse(true); const s = getSelection(); s.removeAllRanges(); s.addRange(r);
}
function moonNcaret(ed){
  const s = getSelection(); if(!s.rangeCount || !ed.contains(s.anchorNode)) return null;
  const r = document.createRange(); r.selectNodeContents(ed); r.setEnd(s.getRangeAt(0).endContainer, s.getRangeAt(0).endOffset);
  return moonNlen(r.cloneContents());
}
function moonNlen(frag){ let n = 0, blocks = 0; frag.childNodes.forEach(c => { if(c.nodeType === 1 && c.tagName === 'DIV'){ blocks++; n += c.textContent.length; } else n += c.textContent.length; }); return n + Math.max(0, blocks - 1); }
function moonNsetCaret(ed, pos){
  if(pos == null) return;
  const blocks = [...ed.children]; let n = 0;
  for(let i = 0; i < blocks.length; i++){
    const b = blocks[i], len = b.textContent.length;
    if(pos <= n + len || i === blocks.length - 1){
      let left = Math.min(pos - n, len);
      const w = document.createTreeWalker(b, NodeFilter.SHOW_TEXT); let t, node = null, off = 0;
      while((t = w.nextNode())){ if(left <= t.length){ node = t; off = left; break; } left -= t.length; }
      const r = document.createRange();
      if(node) r.setStart(node, off); else { r.selectNodeContents(b); r.collapse(false); }
      r.collapse(true); const s = getSelection(); s.removeAllRanges(); s.addRange(r);
      return;
    }
    n += len + 1;
  }
}
// Undo history: a step is saved after a short pause in typing, or before each button.
function moonNsnap(ed, now){
  const u = moonNundo; if(!u) return;
  clearTimeout(u.t);
  const take = () => { const md = moonNoteMd(ed); if(md === u.cur.md) { u.cur.caret = moonNcaret(ed) ?? u.cur.caret; return; } u.stack.push(u.cur); if(u.stack.length > 200) u.stack.shift(); u.redo = []; u.cur = { md, caret: moonNcaret(ed) ?? 0 }; };
  if(now) take(); else u.t = setTimeout(take, 400);
}
function moonNhistory(ed, back){
  const u = moonNundo; if(!u) return;
  moonNsnap(ed, true);
  const from = back ? u.stack : u.redo, to = back ? u.redo : u.stack;
  if(!from.length) return;
  to.push(u.cur); u.cur = from.pop();
  ed.innerHTML = moonNoteHtml(u.cur.md); moonNfix(ed); moonNsetCaret(ed, u.cur.caret);
  moonNsave(ed);
}
function moonNsave(ed){
  const n = state.notes.find(z => z.id === moonNoteSel); if(!n) return;
  n.body = moonNoteMd(ed);
  const sv = document.getElementById('m-nsaved'); if(sv){ sv.textContent = 'Saving…'; sv.classList.add('busy'); }
  moonNoteMeta(); clearTimeout(moonNoteSave);
  moonNoteSave = setTimeout(() => { updateNote(n.id, 'body', n.body); const s2 = document.getElementById('m-nsaved'); if(s2){ s2.textContent = 'Saved'; s2.classList.remove('busy'); } moonNotesList(); }, 600);
}
// The buttons: Bold toggles like any editor; List and To-do switch the lines you're on, and back off if they're already that.
function moonNformat(kind){
  const ed = document.querySelector('#card-notes .m-nbody'); if(!ed) return;
  if(!ed.contains(getSelection().anchorNode)){ ed.focus(); moonNsetCaret(ed, moonNoteMd(ed).length); }
  moonNfix(ed); moonNsnap(ed, true);
  if(kind === 'b'){ document.execCommand('styleWithCSS', false, false); document.execCommand('bold'); return; }
  const caret = moonNcaret(ed), r = getSelection().getRangeAt(0);
  const blocks = [...ed.children].filter(b => r.intersectsNode(b));
  const cls = kind === 'list' ? 'm-nli' : 'm-nck';
  const off = blocks.length && blocks.every(b => b.classList.contains(cls));
  blocks.forEach(b => { b.classList.remove('m-nli', 'm-nck', 'done'); if(!off) b.classList.add(cls); });
  moonNfix(ed); moonNsetCaret(ed, caret);
  moonNsnap(ed, true); moonNsave(ed);
}
document.addEventListener('keydown', (e) => {
  const ed = e.target.closest && e.target.closest('#card-notes .m-nbody'); if(!ed) return;
  const k = e.key.toLowerCase(), mod = e.ctrlKey || e.metaKey;
  if(mod && k === 'z'){ e.preventDefault(); moonNhistory(ed, !e.shiftKey); return; }
  if(mod && k === 'y'){ e.preventDefault(); moonNhistory(ed, false); return; }
  if(mod && k === 'b'){ e.preventDefault(); moonNformat('b'); return; }
  // To-dos and bullets: Enter and Backspace are handled here, like Docs or Notion. The browser's own versions
  // trip over the tick box (it can't be edited), so an empty to-do wouldn't delete and new ones came out odd.
  const s = getSelection(), b = s.anchorNode && [...ed.children].find(x => x.contains(s.anchorNode));
  const listy = b && (b.classList.contains('m-nli') || b.classList.contains('m-nck'));
  if(listy && s.isCollapsed && (e.key === 'Enter' && !e.shiftKey || e.key === 'Backspace')){
    const before = document.createRange(); before.selectNodeContents(b); before.setEnd(s.anchorNode, s.anchorOffset);
    const at = before.toString().length;   // where the caret is in this line's text (the box has none)
    if(e.key === 'Backspace'){
      if(at > 0) return;                     // inside the text: an ordinary backspace
      e.preventDefault(); moonNsnap(ed, true);
      b.classList.remove('m-nli', 'm-nck', 'done');   // first backspace: back to a plain line (text kept)
      moonNfix(ed); moonNcaretIn(b, 0); moonNsave(ed); return;
    }
    e.preventDefault(); moonNsnap(ed, true);
    if(!b.textContent.length){ b.classList.remove('m-nli', 'm-nck', 'done'); moonNfix(ed); moonNcaretIn(b, 0); moonNsave(ed); return; }   // Enter on an empty one ends the list
    // split at the caret: what's after it moves to a new, unticked line of the same kind
    const after = document.createRange(); after.setStart(s.anchorNode, s.anchorOffset); after.setEnd(b, b.childNodes.length);
    const rest = after.extractContents();
    const nb = document.createElement('div'); nb.className = b.classList.contains('m-nck') ? 'm-nck' : 'm-nli';
    nb.appendChild(rest); nb.querySelectorAll('.m-nbox').forEach(x => x.remove());
    if(!nb.textContent.length) nb.innerHTML = '<br>';
    if(!b.textContent.length) b.querySelectorAll('br').length || b.appendChild(document.createElement('br'));
    b.after(nb); moonNfix(ed); moonNcaretIn(nb, 0); moonNsave(ed); return;
  }
});
document.addEventListener('beforeinput', (e) => {
  const ed = e.target.closest && e.target.closest('#card-notes .m-nbody'); if(!ed) return;
  if(e.inputType === 'historyUndo' || e.inputType === 'historyRedo'){ e.preventDefault(); moonNhistory(ed, e.inputType === 'historyUndo'); }
});
document.addEventListener('paste', (e) => {
  const ed = e.target.closest && e.target.closest('#card-notes .m-nbody'); if(!ed) return;
  e.preventDefault(); moonNsnap(ed, true);
  document.execCommand('insertText', false, (e.clipboardData || window.clipboardData).getData('text/plain'));
});
document.addEventListener('mousedown', (e) => {
  if(e.target.closest && e.target.closest('#card-notes .m-ntools button')) e.preventDefault();   // keep the selection in the note
  const box = e.target.closest && e.target.closest('#card-notes .m-nbody .m-nbox');
  if(box){ e.preventDefault(); const ed = box.closest('.m-nbody'); moonNsnap(ed, true); box.parentElement.classList.toggle('done'); moonNsnap(ed, true); moonNsave(ed); }
});

/* ----- Planner > Flashcards: decks as cards, a progress line, keys 1 and 3 ----- */
function renderMoonDecks(){
  const card = document.getElementById('card-flashcards');
  if(!card) return;
  let d = document.getElementById('m-decks');
  if(!d){
    card.querySelector(':scope > .card-head').insertAdjacentHTML('afterend', '<div class="m-decks m-only" id="m-decks"></div>');
    d = document.getElementById('m-decks');
    d.addEventListener('click', (e) => { const b = e.target.closest('[data-deck]'); if(b) changeFcDeck(b.dataset.deck); });
    document.getElementById('fc-render-zone').insertAdjacentHTML('afterend', '<div class="m-fcprog m-only" id="m-fcprog"></div>');
  }
  if(!moonOn()) return;
  const all = state.flashcards, decks = {};
  all.forEach(c => { const k = (c.deck || 'GEN').toUpperCase(); decks[k] = (decks[k] || 0) + 1; });
  const list = [['All', all.length], ...Object.entries(decks).sort((a, b) => b[1] - a[1])];
  d.innerHTML = all.length ? list.map(([k, n]) => `<button type="button" class="m-deck" data-deck="${esc(k)}" aria-pressed="${k === currentDeck}" style="--h:${k === 'All' ? 'var(--moon)' : colorForSubject(k)}"><span class="m-dkstack"><i></i><i></i><i></i></span><b>${k === 'All' ? 'All decks' : esc(k.charAt(0) + k.slice(1).toLowerCase())}</b><small>${n} card${n === 1 ? '' : 's'}</small></button>`).join('') : '';
  const total = currentDeck === 'All' ? all.length : (decks[currentDeck] || 0), left = fcSession.length, known = Math.max(0, total - left);
  document.getElementById('m-fcprog').innerHTML = total ? `<div class="m-fcbar"><i style="width:${known / total * 100}%"></i></div><p>${known} of ${total} known this round · ${esc(say('Space flips, 1 = again, 3 = got it', 'Space flips. 1 = again, 3 = got it. No peeking.'))}</p>` : '';
}
document.addEventListener('keydown', (e) => {
  if(!moonOn() || currentSection !== 'planner' || currentTab !== 'flashcards' || fcIsLibrary || isPaletteOpen) return;
  if(['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement.tagName) || document.querySelector('#settings-overlay.open')) return;
  if(e.key === '1'){ e.preventDefault(); fcReview(false); }
  if(e.key === '3'){ e.preventDefault(); fcReview(true); }
  if(e.code === 'Space' && !fcHovered){ e.preventDefault(); const c = document.getElementById('fc-active'); if(fcSession.length) c.classList.toggle('flipped'); else c.click(); }
});

/* ----- Uni > Results: the term's grades, CGPA and an SGPA line ----- */
const MOON_GRADEC = { o: '#7FE0AE', ap: '#A3E27C', a: '#74D3F4', bp: '#8FB0FF', b: '#C9B8FF', cp: '#FFD45E', c: '#FFB86B', f: '#FF8C8C', ab: '#8A93A3', none: '#8A93A3' };
function renderMoonResults(){
  const res = campus.data && campus.data.results;
  if(!moonOn() || !res || !res.terms || !res.terms.length) return moonUnX('card-results');
  const x = moonX('card-results', (e) => { const b = e.target.closest('[data-term]'); if(b) showResultsTerm(b.dataset.term); });
  const terms = res.terms, term = terms.find(t => t.examId === academicsTermExamId) || terms[terms.length - 1];
  const pts = terms.map((t, i) => [i, t]).filter(([, t]) => typeof t.sgpa === 'number');
  const W = 280, H = 90, lo = Math.max(0, Math.min(...pts.map(([, t]) => t.sgpa), 7) - .5), hi = MAX_GRADE_POINTS;
  const px = (i) => 14 + (terms.length > 1 ? i * (W - 28) / (terms.length - 1) : (W - 28) / 2), py = (v) => 12 + (hi - v) / Math.max(.5, hi - lo) * (H - 24);
  const path = pts.map(([i, t], k) => (k ? 'L' : 'M') + px(i).toFixed(1) + ' ' + py(t.sgpa).toFixed(1)).join('');
  const rows = term.courses.map(c => {
    const g = gradeClass(c.grade), note = gradeNote(c);
    return `<div class="m-rr" style="--c:${colorForSubject(c.name)}"><span class="m-rnm"><b>${esc(c.name)}</b>${c.code || note ? `<small>${esc([c.code, note].filter(Boolean).join(' · '))}</small>` : ''}</span><span class="tnum">${c.credits || '–'}</span><span class="tnum">${c.marks === null ? '–' : c.marks}</span><span class="tnum">${c.gradePoint === null ? '–' : c.gradePoint}</span><span class="m-gp" style="--g:${MOON_GRADEC[g]}">${esc(c.grade || '–')}</span></div>`;
  }).join('');
  const credits = term.courses.reduce((s, c) => s + (c.credits || 0), 0);
  x.innerHTML = `<div class="m-pgrid"><div class="m-pmain"><div class="m-ch"><h3>${esc(term.name)}</h3><small class="tnum">${typeof term.sgpa === 'number' ? 'SGPA ' + term.sgpa.toFixed(2) : 'No SGPA yet'}${credits ? ` · ${credits} credits` : ''}</small></div>
      <div class="m-rr head"><span class="m-rnm">Course</span><span>Credits</span><span>Marks</span><span>Points</span><span></span></div>${rows}</div>
    <aside class="m-prail"><p class="m-k">CGPA</p><b class="m-cgbig tnum">${typeof res.cgpa === 'number' ? res.cgpa.toFixed(2) : '–'}</b>
      <p class="m-dim">${esc(say(`Out of ${MAX_GRADE_POINTS}, across ${terms.length} term${terms.length === 1 ? '' : 's'}.`, `Out of ${MAX_GRADE_POINTS}, across ${terms.length} term${terms.length === 1 ? '' : 's'}. Respectable.`))}${res.totalCredits ? ` ${res.totalCredits} credits.` : ''}</p>
      ${pts.length > 1 ? `<svg class="m-spark" viewBox="0 0 ${W} ${H + 4}"><path class="ln" d="${path}"/>${pts.map(([i, t]) => `<circle class="pt${t.examId === term.examId ? ' on' : ''}" cx="${px(i).toFixed(1)}" cy="${py(t.sgpa).toFixed(1)}" r="${t.examId === term.examId ? 5.5 : 4}" data-term="${t.examId}"><title>${esc(t.name)}: ${t.sgpa.toFixed(2)}</title></circle>`).join('')}</svg>` : ''}
      <div class="m-trchips">${terms.map(t => `<button type="button" data-term="${t.examId}" aria-pressed="${t.examId === term.examId}">${esc(shortTermName(t.name))}${typeof t.sgpa === 'number' ? ` <span class="tnum">${t.sgpa.toFixed(2)}</span>` : ''}</button>`).join('')}</div></aside></div>`;
}

/* ----- Uni > Evaluation: one bar per course and what you still need ----- */
let moonEvT = 'A', moonEvEdit = false;
function renderMoonEvaluation(){
  const card = document.getElementById('card-evaluation');
  if(!card) return;
  let edit = document.getElementById('m-evedit');
  if(!edit){
    const acts = card.querySelector('.card-actions');
    if(acts){ acts.insertAdjacentHTML('afterbegin', '<button type="button" class="btn m-only" id="m-evedit">Edit marks</button>'); edit = document.getElementById('m-evedit'); edit.onclick = () => { moonEvEdit = !moonEvEdit; renderMoonEvaluation(); }; }
  }
  const courses = typeof evalCourses === 'function' ? evalCourses() : [];
  if(edit){ edit.textContent = moonEvEdit ? 'Done editing' : 'Edit marks'; edit.hidden = !courses.length; }
  if(!moonOn() || moonEvEdit || !courses.length) return moonUnX('card-evaluation');
  const x = moonX('card-evaluation', (e) => { const b = e.target.closest('[data-evt]'); if(b){ moonEvT = b.dataset.evt; renderMoonEvaluation(); } });
  const goal = (GRADE_SCALE.find(g => g.grade === moonEvT) || GRADE_SCALE[2]).min;
  let reach = 0;
  const rows = courses.map(course => {
    const comps = evalFor(course).components, s = evalSummary(course), need = +(goal - s.got).toFixed(2);
    const msg = !comps.length ? ['m-dim', say('No parts added yet', 'No parts added yet. Edit marks to add them.')]
      : need <= 0 ? ['ok', say(`${moonEvT} is safe`, `${moonEvT} already. Show-off.`)]
      : need > s.remaining ? ['bad', `${moonEvT} is out of reach now`]
      : ['need', `Need ${need} of the ${s.remaining} marks still to come (${Math.round(need / s.remaining * 100)}%)`];
    if(comps.length && need <= s.remaining) reach++;
    // What's still needed, spread evenly: every part not marked yet needs the same share of its marks.
    const share = s.remaining > 0 ? Math.min(1, Math.max(0, need) / s.remaining) : 0;
    const parts = comps.map(c => {
      const m = c.max || 0, flex = Math.max(m, 6);
      if(c.max == null) return `<span class="m-evs unknown" style="flex:6" title="${esc(c.name)}: marks not set"><small>${esc(c.name)}, marks not set</small></span>`;
      if(c.got !== null) return `<span class="m-evs" style="flex:${flex}" title="${esc(c.name)}: ${+c.got} of ${m}"><i style="width:${Math.min(100, c.got / m * 100)}%"></i><small class="tnum">${esc(c.name)} ${+c.got}/${m}</small></span>`;
      const here = +(m * share).toFixed(1), when = c.date ? ' · ' + shortDate(c.date) : '';
      return `<span class="m-evs wait" style="flex:${flex}" title="${esc(`${c.name}: out of ${m}${here ? `, you need ${here}` : ''}${when}`)}"><i class="nd" style="width:${share * 100}%"></i><small>${esc(c.name)}, ${m}${here ? `, need ${here}` : ''}${esc(when)}</small></span>`;
    }).join('');
    return `<div class="m-evr" style="--c:${colorForSubject(course)}"><div class="m-evtop"><b>${esc(course)}</b><span class="${msg[0]}">${esc(msg[1])}</span></div><div class="m-evbar">${parts || '<span class="m-evs unknown" style="flex:1"><small>Nothing yet</small></span>'}</div><p class="m-dim m-small tnum">${s.assessed ? `${+s.got.toFixed(2)} of ${s.assessed} so far` : 'Nothing marked yet'}${s.total ? `, out of ${s.total}` : ''}</p></div>`;
  }).join('');
  x.innerHTML = `<div class="m-pgrid"><div class="m-pmain"><div class="m-ch"><h3>Marks so far</h3><small>Out of 100 in each course</small></div>${rows}</div>
    <aside class="m-prail"><p class="m-k">Aim for</p><h3>${esc(say('Pick a grade to see what you need.', 'Pick a grade. Dream big. Or medium.'))}</h3>
      <div class="m-tgrades">${GRADE_SCALE.map(g => `<button type="button" data-evt="${g.grade}" aria-pressed="${g.grade === moonEvT}"><b>${g.grade}</b><small class="tnum">${g.min} or more</small></button>`).join('')}</div>
      <p class="m-dim" style="margin-top:12px">${reach} of ${courses.length} course${courses.length === 1 ? '' : 's'} can still get ${esc(moonEvT)}. The striped part is what you still need, spread over the parts not marked yet.</p></aside></div>`;
}

/* ----- Life > Money ----- */
const MOON_CATC = { LIVING: '#A3E27C', ACADEMIC: '#74D3F4', SOFTWARE: '#8FB0FF', TRAVEL: '#FFB86B', GAMING: '#FF9EC7', OTHER: '#8A93A3' };
let moonSpCat = 'LIVING', moonSpType = 'exp';
const moonCatName = (t) => t.charAt(0) + t.slice(1).toLowerCase();
function renderMoonMoney(){
  if(!moonOn() || finViewMode === 'history') return moonUnX('card-finances');
  const x = moonX('card-finances', (e) => {
    const t = e.target.closest('[data-spc],[data-spt],[data-fdel],[data-fadd]');
    if(!t) return;
    const box = t.closest('.m-x');
    if(t.dataset.spc){ moonSpCat = t.dataset.spc; box.querySelectorAll('[data-spc]').forEach(b => b.setAttribute('aria-pressed', b === t)); return; }
    if(t.dataset.spt){ moonSpType = t.dataset.spt; box.querySelectorAll('[data-spt]').forEach(b => b.classList.toggle('active', b === t)); return; }
    if(t.dataset.fdel) return moonTwoClick(t, 'Remove?', () => deleteFinance(t.dataset.fdel));
    if(t.dataset.fadd) moonAddSpend();
  });
  if(!x.dataset.keys){
    x.dataset.keys = '1';
    x.addEventListener('keydown', (e) => { if(e.key === 'Enter' && e.target.matches('.m-spname,.m-spamt')) moonAddSpend(); if(e.key === 'Enter' && e.target.matches('.m-budget')) e.target.blur(); });
    x.addEventListener('change', (e) => { if(e.target.matches('.m-budget')) updateBudget(e.target.value); });
  }
  const budget = state.settings.budget || 1, spent = state.finances.reduce((s, f) => s + f.amount, 0), left = budget - spent;
  const now = new Date(), dim = new Date(now.getFullYear(), now.getMonth() + 1, 0).getDate(), daysLeft = dim - now.getDate() + 1;
  const byCat = {};
  state.finances.forEach(f => { const t = f.tag || 'OTHER'; byCat[t] = (byCat[t] || 0) + f.amount; });
  const cats = Object.entries(byCat).sort((a, b) => b[1] - a[1]), scale = Math.max(budget, spent);
  const subs = state.finances.filter(f => f.type === 'sub').reduce((s, f) => s + f.amount, 0);
  const pct = Math.round(spent / budget * 100);
  const recent = [...state.finances].reverse().map(f => { const t = f.tag || 'OTHER';
    return `<div class="m-rec" style="--c:${MOON_CATC[t] || MOON_CATC.OTHER}"><span class="m-ic">${moonInitial(moonCatName(t))}</span><span class="m-rn">${esc(f.name)}<small>${esc(moonCatName(t))}${f.type === 'sub' ? ' · every month' : ''}</small></span><span class="m-amt tnum">${moonRs(f.amount)}</span><button type="button" class="m-x-btn" data-fdel="${f.id}" aria-label="Remove ${esc(f.name)}">✕</button></div>`; }).join('');
  const months = [...state.financeHistory.slice(0, 5).reverse().map(h => ({ l: new Date(h.date).toLocaleDateString(undefined, { month: 'short' }), v: h.total })), { l: 'Now', v: spent, now: true }];
  const mmax = Math.max(budget, ...months.map(m => m.v)) * 1.1;
  x.innerHTML = `<div class="m-pgrid"><div class="m-pmain">
      <div class="m-mtop2"><div><p class="m-k">Spent this month</p><b class="m-huge tnum">${moonRs(spent)}</b>
        <p class="m-dim">of <label class="m-budget-l">₹<input class="m-budget tnum" type="number" min="1" value="${budget}" aria-label="Monthly budget"></label>. ${esc(left < 0 ? say(`${moonRs(-left)} over budget.`, `${moonRs(-left)} over budget. Your wallet is crying.`) : left === 0 ? say(`All of it is spent, with ${daysLeft} day${daysLeft === 1 ? '' : 's'} to go.`, `Budget: gone. ${daysLeft} day${daysLeft === 1 ? '' : 's'} to go. Instant noodles era.`) : pct >= 90 ? say(`${pct}% used, ${daysLeft} day${daysLeft === 1 ? '' : 's'} to go. Go easy.`, `${pct}% gone, ${daysLeft} day${daysLeft === 1 ? '' : 's'} to go. Easy, big spender.`) : say(`${pct}% used, ${daysLeft} day${daysLeft === 1 ? '' : 's'} to go.`, `${pct}% gone, ${daysLeft} day${daysLeft === 1 ? '' : 's'} to go. You're fine. For now.`))}</p></div>
        <div class="m-perday ${left <= 0 || pct >= 90 ? 'bad' : ''}"><b class="tnum">${left >= 0 ? moonRs(Math.floor(left / daysLeft)) : moonRs(0)}</b><small>a day, to stay in budget</small></div></div>
      <div class="m-mstack" role="img" aria-label="Spending by category">${cats.map(([c, v]) => `<i style="width:${v / scale * 100}%;background:${MOON_CATC[c] || MOON_CATC.OTHER}" title="${esc(moonCatName(c))}: ${moonRs(v)}"></i>`).join('')}</div>
      <div class="m-legend">${cats.map(([c, v]) => `<span><i style="background:${MOON_CATC[c] || MOON_CATC.OTHER}"></i>${esc(moonCatName(c))} <b class="tnum">${moonRs(v)}</b></span>`).join('')}<span><i style="background:var(--glass-2)"></i>${left >= 0 ? 'Left' : 'Over'} <b class="tnum">${moonRs(Math.abs(left))}</b></span></div>
      <div class="m-spform"><div class="m-spinputs"><input class="m-spname" placeholder="${esc(say('What was it?', 'What did you blow money on?'))}" aria-label="What was it"><input class="m-spamt tnum" type="number" min="1" placeholder="₹" aria-label="Amount in rupees"><div class="segmented m-sptype"><button type="button" data-spt="exp" class="${moonSpType === 'exp' ? 'active' : ''}">One-off</button><button type="button" data-spt="sub" class="${moonSpType === 'sub' ? 'active' : ''}">Monthly</button></div><button type="button" class="btn btn-primary" data-fadd="1">Add</button></div>
        <div class="m-chips">${Object.keys(MOON_CATC).filter(c => c !== 'OTHER').map(c => `<button type="button" class="m-chip" data-spc="${c}" aria-pressed="${moonSpCat === c}" style="--c:${MOON_CATC[c]}"><i></i>${moonCatName(c)}</button>`).join('')}</div></div>
      <div class="m-ch" style="margin-top:18px"><h3>This month</h3><small>${state.finances.length} spend${state.finances.length === 1 ? '' : 's'}</small></div>
      ${recent || `<p class="m-empty">${esc(say('No spending recorded this month.', 'No spending recorded this month. Monk mode or just forgot?'))}</p>`}
    </div>
    <aside class="m-prail"><p class="m-k">Month by month</p>
      <div class="m-months">${months.map(m => `<div class="m-mcol${m.now ? ' now' : ''}${m.v > budget ? ' over' : ''}"><small class="tnum">${m.v >= 1000 ? '₹' + (m.v / 1000).toFixed(1) + 'k' : moonRs(m.v)}</small><span><i style="height:${Math.max(3, m.v / mmax * 100)}%"></i></span><em>${esc(m.l)}</em></div>`).join('')}</div>
      <p class="m-dim m-small">${esc(state.financeHistory.length ? say('Red months went over your budget.', 'Red months went over budget. The walls of shame.') : say('Past months show up after you start a new month.', 'Past months show up after you start a new month.'))}</p>
      <p class="m-k" style="margin-top:16px">Every month</p><b class="m-mid tnum">${moonRs(subs)}</b><p class="m-dim m-small">${esc(say('Subscriptions, carried into each new month.', 'Subscriptions. They never leave, yaar.'))}</p></aside></div>`;
}
function moonAddSpend(){
  const x = document.querySelector('#card-finances .m-x');
  if(!x) return;
  document.getElementById('fin-name').value = x.querySelector('.m-spname').value.trim();
  document.getElementById('fin-amt').value = x.querySelector('.m-spamt').value;
  document.getElementById('fin-type').value = moonSpType;
  document.getElementById('fin-tag').value = moonSpCat;
  const before = state.finances.length;
  addFinance();
  if(state.finances.length > before) showToast(sayAny('Spend added', 'Added. Every rupee counts.', 'Added. Big spender energy.'));
}

/* ----- Life > Habits: this week, twelve weeks, streaks ----- */
function renderMoonHabits(){
  if(!moonOn()) return moonUnX('card-habits');
  const x = moonX('card-habits', (e) => {
    const t = e.target.closest('[data-hd],[data-hdel],[data-hadd]');
    if(!t) return;
    if(t.dataset.hd) return toggleHabitDay(t.dataset.hd, t.dataset.h);
    if(t.dataset.hdel) return moonTwoClick(t, 'Remove?', () => { state.habits.list = state.habits.list.filter(h => h.id !== t.dataset.hdel); Store.set('habits', state.habits); renderHabits(); });
    if(t.dataset.hadd) moonAddHabit();
  });
  if(!x.dataset.keys){ x.dataset.keys = '1'; x.addEventListener('keydown', (e) => { if(e.key === 'Enter' && e.target.matches('.m-hin')) moonAddHabit(); }); }
  const today = todayStr(), mon = campusWeekStart(0);
  const week = Array.from({ length: 7 }, (_, i) => { const d = new Date(mon); d.setDate(d.getDate() + i); return todayStr(d); });
  const heatStart = new Date(mon); heatStart.setDate(heatStart.getDate() - 77);
  const heat = Array.from({ length: 84 }, (_, i) => { const d = new Date(heatStart); d.setDate(d.getDate() + i); return todayStr(d); });
  const on = (ds, id) => !!(state.habits.log[ds] && state.habits.log[ds][id]);
  const rows = state.habits.list.map(h => {
    const c = colorForSubject(h.name), s = habitStreaks(h.id);
    return `<div class="m-hrow" style="--c:${c}"><span class="m-hn">${esc(h.name)}<button type="button" class="m-x-btn" data-hdel="${h.id}" aria-label="Remove ${esc(h.name)}">✕</button></span>
      <span class="m-hweek">${week.map(ds => `<button type="button" class="m-hsq${on(ds, h.id) ? ' on' : ''}${ds === today ? ' is-today' : ''}${ds > today ? ' future' : ''}" ${ds > today ? 'disabled' : `data-hd="${ds}" data-h="${h.id}"`} aria-pressed="${on(ds, h.id)}" aria-label="${esc(h.name)}, ${parseLocalDate(ds).toLocaleDateString(undefined, { weekday: 'long' })}"></button>`).join('')}</span>
      <span class="m-heat" aria-hidden="true">${heat.map(ds => `<i class="${on(ds, h.id) ? 'on' : ''}${ds > today ? ' fut' : ''}"></i>`).join('')}</span>
      <span class="m-hst"><b class="tnum">${s.current}</b><small>best ${Math.max(s.best, s.current)}</small></span></div>`;
  }).join('');
  x.innerHTML = `<div class="m-hadd"><input class="m-hin" placeholder="${esc(say('Add a habit', "A habit you'll totally keep this time"))}" aria-label="New habit"><button type="button" class="btn btn-primary" data-hadd="1">Add</button></div>
    ${state.habits.list.length ? `<div class="m-hrow head"><span></span><span class="m-hweek">${week.map(ds => `<span class="${ds === today ? 'today' : ''}">${parseLocalDate(ds).toLocaleDateString(undefined, { weekday: 'narrow' })}</span>`).join('')}</span><span>Last 12 weeks</span><span style="text-align:right">Streak</span></div>${rows}`
      : `<p class="m-empty">${esc(say('No habits yet.', 'No habits yet. Even “drink water” counts, bro.'))}</p>`}`;
}
function moonAddHabit(){
  const v = document.querySelector('#card-habits .m-hin');
  if(!v || !v.value.trim()) return;
  document.getElementById('habit-input').value = v.value.trim();
  addHabit();
  showToast(sayAny('Habit added', 'New habit. Day one starts now.'));
}

/* ----- Life > Countdowns: big numbers with a progress line ----- */
function renderMoonCountdowns(){
  if(!moonOn()) return moonUnX('card-countdowns');
  const x = moonX('card-countdowns', (e) => {
    const t = e.target.closest('[data-cdx],[data-cdadd]');
    if(!t) return;
    if(t.dataset.cdx) return moonTwoClick(t, '?', () => removeCountdown(t.dataset.cdx));
    moonAddCountdown();
  });
  if(!x.dataset.keys){ x.dataset.keys = '1'; x.addEventListener('keydown', (e) => { if(e.key === 'Enter' && e.target.matches('.m-cdn')) moonAddCountdown(); }); }
  const list = visibleCountdowns();
  const sel = document.getElementById('countdown-channel');
  const cards = list.map((c, i) => {
    const color = colorForSubject(c.title), start = c.u ? new Date(c.u) : null;
    const span = start ? Math.max(1, Math.round((parseLocalDate(c.date) - parseLocalDate(todayStr(start))) / 86400000)) : 0;
    const p = c.days < 0 ? 1 : span ? Math.min(1, Math.max(.03, 1 - c.days / span)) : .05;
    const ch = c.channelId && msg.channels.find(z => z.id === c.channelId);
    return `<div class="m-cdc${c.days < 0 ? ' past' : ''}" style="--c:${color};animation-delay:${i * 40}ms"><button type="button" class="m-x-btn" data-cdx="${c.id}" aria-label="Remove ${esc(c.title)}">✕</button>
      <span class="m-cdnum tnum">${c.days === 0 ? 'Today' : c.days === 1 ? '1<small>day</small>' : c.days > 0 ? `${c.days}<small>days</small>` : `${-c.days}<small>${c.days === -1 ? 'day' : 'days'} ago</small>`}</span>
      <b>${esc(c.title)}</b><span class="m-cddt">${esc(parseLocalDate(c.date).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' }))}${ch ? ` · with ${esc(ch.name)}` : ''}</span><div class="m-track"><i style="width:${p * 100}%"></i></div></div>`;
  }).join('');
  x.innerHTML = `<div class="m-cds">${cards}<div class="m-cdc m-cdadd"><p class="m-k">New countdown</p><input class="m-cdn" maxlength="40" placeholder="${esc(say("What's coming", "What's coming? Trip, results, doom?"))}" aria-label="What's coming"><input class="m-cdd" type="date" aria-label="Date"><select class="m-cdch" aria-label="Who sees it">${sel ? sel.innerHTML : ''}</select><button type="button" class="btn btn-primary" data-cdadd="1">Add</button></div></div>`;
}
function moonAddCountdown(){
  const x = document.querySelector('#card-countdowns .m-x');
  if(!x) return;
  document.getElementById('countdown-title').value = x.querySelector('.m-cdn').value;
  document.getElementById('countdown-date').value = x.querySelector('.m-cdd').value;
  document.getElementById('countdown-channel').value = x.querySelector('.m-cdch').value;
  addCountdown();
}

/* ----- Life > Weather: now, the day as a line, five days, details (Open-Meteo, free) ----- */
let moonWx = null, moonWxBusy = false;
async function moonFetchWeather(force){
  const city = state.settings.weatherCity;
  if(!city || moonWxBusy) return;
  if(!force && moonWx && moonWx.city === city && Date.now() - moonWx.at < 30 * 60 * 1000) return;
  moonWxBusy = true;
  try {
    const g = await (await fetch(`https://geocoding-api.open-meteo.com/v1/search?name=${encodeURIComponent(city)}&count=1`)).json();
    if(!g.results) throw new Error('City not found');
    const { latitude: la, longitude: lo } = g.results[0];
    const f = await (await fetch(`https://api.open-meteo.com/v1/forecast?latitude=${la}&longitude=${lo}&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m&hourly=temperature_2m&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset&timezone=auto&forecast_days=6`)).json();
    if(!f.current || !f.daily) throw new Error('No forecast');
    let aqi = null;
    try { const a = await (await fetch(`https://air-quality-api.open-meteo.com/v1/air-quality?latitude=${la}&longitude=${lo}&current=us_aqi&timezone=auto`)).json(); aqi = a.current ? a.current.us_aqi : null; } catch(e){}
    moonWx = { city, at: Date.now(), f, aqi };
  } catch(e){ moonWx = { city, at: Date.now(), error: true }; }
  moonWxBusy = false;
  renderMoonWeather();
}
function renderMoonWeather(){
  if(!moonOn()) return moonUnX('card-weather');
  const city = state.settings.weatherCity;
  if(!city) return moonUnX('card-weather');
  if(!moonWx || moonWx.city !== city || Date.now() - moonWx.at > 30 * 60 * 1000) moonFetchWeather();
  if(!moonWx || moonWx.city !== city){ const x0 = moonX('card-weather'); if(!x0.innerHTML) x0.innerHTML = '<div class="skel skel-big"></div>'; return; }
  if(moonWx.error) return moonUnX('card-weather');
  const x = moonX('card-weather');
  const { f, aqi } = moonWx, cur = f.current, d = f.daily;
  const cap = (s) => s.charAt(0).toUpperCase() + s.slice(1);
  const nowIso = cur.time.slice(0, 13);
  let start = f.hourly.time.findIndex(t => t.slice(0, 13) >= nowIso); if(start < 0) start = 0;
  const hrs = Array.from({ length: 7 }, (_, i) => start + i * 3).filter(i => i < f.hourly.time.length).map(i => [f.hourly.time[i], f.hourly.temperature_2m[i]]);
  const tmin = Math.min(...hrs.map(h => h[1])), tmax = Math.max(...hrs.map(h => h[1])), W = 600, H = 120;
  const px = (i) => 24 + i * (W - 48) / Math.max(1, hrs.length - 1), py = (t) => 22 + (tmax - t) / Math.max(1, tmax - tmin) * (H - 44);
  const pts = hrs.map((h, i) => [px(i), py(h[1])]), line = pts.map((p, i) => (i ? 'L' : 'M') + p[0].toFixed(1) + ' ' + p[1].toFixed(1)).join('');
  const hourText = (iso) => { const h = Number(iso.slice(11, 13)); return use24Hour() ? `${h}:00` : `${h % 12 || 12} ${h < 12 ? 'AM' : 'PM'}`; };
  const lo = Math.min(...d.temperature_2m_min.slice(1, 6)), hi = Math.max(...d.temperature_2m_max.slice(1, 6));
  const days = d.time.slice(1, 6).map((t, i) => { const a = d.temperature_2m_min[i + 1], b = d.temperature_2m_max[i + 1];
    return `<div class="m-wday"><b>${parseLocalDate(t).toLocaleDateString(undefined, { weekday: 'short' })}</b><span class="m-c2">${esc(cap(weatherWords(d.weather_code[i + 1])))}</span><span class="tnum m-lo">${Math.round(a)}°</span><span class="m-wrange"><i style="left:${(a - lo) / Math.max(1, hi - lo) * 100}%;right:${(hi - b) / Math.max(1, hi - lo) * 100}%"></i></span><span class="tnum">${Math.round(b)}°</span></div>`; }).join('');
  const clock = (iso) => formatClock(iso.slice(11, 16));
  const aqiWord = aqi == null ? '' : aqi <= 50 ? 'good' : aqi <= 100 ? 'moderate' : aqi <= 150 ? 'unhealthy for some' : aqi <= 200 ? 'unhealthy' : 'very unhealthy';
  x.innerHTML = `<div class="m-pgrid"><div class="m-pmain">
      <div class="m-wxnow"><span class="m-wt tnum">${Math.round(cur.temperature_2m)}°</span><p><b>${esc(cap(weatherWords(cur.weather_code)))}</b>High ${Math.round(d.temperature_2m_max[0])}°, low ${Math.round(d.temperature_2m_min[0])}°. Feels like ${Math.round(cur.apparent_temperature)}°.</p></div>
      <svg class="m-wxline" viewBox="0 0 ${W} ${H + 14}"><defs><linearGradient id="m-wxfill" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="var(--lamp)" stop-opacity=".28"/><stop offset="1" stop-color="var(--lamp)" stop-opacity="0"/></linearGradient></defs>
        <path d="${line} L${pts[pts.length - 1][0]} ${H} L${pts[0][0]} ${H}Z" fill="url(#m-wxfill)"/><path class="ln" d="${line}"/>
        ${pts.map(([x0, y0], i) => `<circle cx="${x0}" cy="${y0}" r="4"/><text x="${x0}" y="${y0 - 10}" text-anchor="middle">${Math.round(hrs[i][1])}°</text><text class="tm" x="${x0}" y="${H + 12}" text-anchor="middle">${i ? hourText(hrs[i][0]) : 'Now'}</text>`).join('')}</svg>
      <div class="m-ch" style="margin-top:10px"><h3>Next five days</h3></div>${days}</div>
    <aside class="m-prail"><p class="m-k">${esc(city)} today</p>
      ${[['Sunrise', clock(d.sunrise[0])], ['Sunset', clock(d.sunset[0])], ['Humidity', `${cur.relative_humidity_2m}%`], ['Wind', `${Math.round(cur.wind_speed_10m)} km/h`]].map(([k, v]) => `<div class="m-kv"><span>${k}</span><b class="tnum">${esc(v)}</b></div>`).join('')}
      ${aqi != null ? `<p class="m-k" style="margin-top:16px">Air quality</p><div class="m-aq"><em style="left:${Math.min(100, aqi / 300 * 100)}%"></em></div><p class="m-dim"><b class="tnum">${Math.round(aqi)}</b>, ${aqiWord}.</p>` : ''}
      <p class="m-dim m-small" style="margin-top:14px">Updated ${esc(describeAgo(moonWx.at))} · Open-Meteo</p></aside></div>`;
}

/* ----- Launch > Apps, workspaces and games ----- */
let moonAppQ = '', moonLinkType = 'url';
function moonLinksGrid(){
  const el = document.getElementById('m-apps');
  if(!el) return;
  const q = moonAppQ.toLowerCase().trim();
  const list = state.links.filter(l => !q || (l.name || '').toLowerCase().includes(q));
  el.innerHTML = list.map((l, i) => `<div class="m-app2" role="button" tabindex="0" data-launch="${l.id}" style="--c:${colorForSubject(l.name)};animation-delay:${i * 20}ms"><i>${moonInitial(l.name)}</i><span><b>${esc(l.name)}</b><small>${(l.type || 'url') === 'app' ? 'App' : 'Website'}</small></span><button type="button" class="m-x-btn" data-ldel="${l.id}" aria-label="Remove ${esc(l.name)}">✕</button></div>`).join('')
    || `<p class="m-empty">${esc(q ? say('No app by that name.', 'No app by that name. Did you install it in a dream?') : say('Nothing here yet. Add a site or an app below.', 'Empty, bro. Add a site or an app below.'))}</p>`;
}
async function moonLaunchLink(id){
  const l = state.links.find(z => z.id === id);
  if(!l) return;
  const r = await window.pcc.launchItem(l.type || 'url', l.target || l.url || '');
  if(r && !r.ok) showToast(sayAny('Could not open: ', 'Could not open that, bro: ') + (r.error || 'unknown error'));
}
function renderMoonLinks(){
  if(!moonOn()) return moonUnX('card-links');
  const card = document.getElementById('card-links');
  const old = card && card.querySelector(':scope > .m-x');
  if(old && old.contains(document.activeElement) && document.activeElement.matches('.m-appq')){ moonLinksGrid(); return; }
  const x = moonX('card-links', async (e) => {
    const t = e.target.closest('[data-ldel],[data-launch],[data-ltype],[data-lbrowse],[data-ladd]');
    if(!t) return;
    if(t.dataset.ldel){ e.stopPropagation(); return moonTwoClick(t, '?', () => { state.links = state.links.filter(z => z.id !== t.dataset.ldel); Store.set('links', state.links); renderLinks(); }); }
    if(t.dataset.launch) return moonLaunchLink(t.dataset.launch);
    if(t.dataset.ltype){ moonLinkType = t.dataset.ltype; renderMoonLinks(); return; }
    if(t.dataset.lbrowse){ document.getElementById('link-type').value = 'app'; onLinkTypeChange(); await browseForApp(); const box = document.querySelector('#card-links .m-lt'); if(box) box.value = document.getElementById('link-target').value; return; }
    if(t.dataset.ladd) moonAddLink();
  });
  if(!x.dataset.keys){
    x.dataset.keys = '1';
    x.addEventListener('input', (e) => { if(e.target.matches('.m-appq')){ moonAppQ = e.target.value; moonLinksGrid(); } });
    x.addEventListener('keydown', (e) => {
      if(e.key === 'Enter' && e.target.matches('.m-appq')){ const b = x.querySelector('[data-launch]'); if(b) moonLaunchLink(b.dataset.launch); }
      if(e.key === 'Enter' && e.target.matches('.m-ln,.m-lt')) moonAddLink();
      if((e.key === 'Enter' || e.key === ' ') && e.target.matches('[data-launch]')){ e.preventDefault(); moonLaunchLink(e.target.dataset.launch); }
    });
  }
  x.innerHTML = `<input class="m-appq" type="search" placeholder="${esc(say('Search your apps and sites', 'Search. Enter opens the first one.'))}" aria-label="Search apps" value="${esc(moonAppQ)}"><div class="m-agrid" id="m-apps"></div>
    <div class="m-ladd"><input class="m-ln" placeholder="Name" aria-label="Name"><div class="segmented"><button type="button" data-ltype="url" class="${moonLinkType === 'url' ? 'active' : ''}">Website</button><button type="button" data-ltype="app" class="${moonLinkType === 'app' ? 'active' : ''}">App</button></div>
      <input class="m-lt" placeholder="${moonLinkType === 'app' ? esc(say('App path, use Browse', 'App path. Hit Browse, typing it is pain')) : 'Address, like scconline.com'}" aria-label="Address or app path" ${moonLinkType === 'app' ? 'readonly' : ''}>${moonLinkType === 'app' ? '<button type="button" class="btn" data-lbrowse="1">Browse…</button>' : ''}<button type="button" class="btn btn-primary" data-ladd="1">Add</button></div>`;
  moonLinksGrid();
}
function moonAddLink(){
  const x = document.querySelector('#card-links .m-x');
  if(!x) return;
  document.getElementById('link-type').value = moonLinkType;
  document.getElementById('link-name').value = x.querySelector('.m-ln').value.trim();
  document.getElementById('link-target').value = x.querySelector('.m-lt').value.trim();
  const before = state.links.length;
  addLink();
  if(state.links.length > before){ moonAppQ = ''; showToast(sayAny('Added', 'Added. One click away now.')); }
}
function renderMoonWorkspaces(){
  if(!moonOn() || !prefs().workspacesEnabled || workspaces.editing || !workspaces.list.length) return moonUnX('card-workspaces');
  const x = moonX('card-workspaces', (e) => {
    const t = e.target.closest('[data-wsopen],[data-wsedit],[data-wsdel]');
    if(!t) return;
    if(t.dataset.wsopen){ const w = workspaces.list.find(z => z.id === t.dataset.wsopen); openWorkspace(t.dataset.wsopen); if(w) showToast(sayAny(`Opening ${w.name}`, `Opening ${w.name}. Engaged.`)); return; }
    if(t.dataset.wsedit) return editWorkspace(t.dataset.wsedit);
    if(t.dataset.wsdel) moonTwoClick(t, 'Sure?', () => deleteWorkspace(t.dataset.wsdel));
  });
  x.innerHTML = `<div class="m-wsgrid">${workspaces.list.map(w => { const ls = workspaceLinks(w), c = colorForSubject(w.name);
    return `<div class="m-wsc" style="--c:${c}"><div class="m-wsapps">${ls.slice(0, 6).map((l, i) => `<i style="--a:${colorForSubject(l.name)};--n:${i}">${moonInitial(l.name)}</i>`).join('')}</div><b>${esc(w.name)}</b><p class="m-dim">${esc(ls.map(l => l.name).join(', ') || say('Nothing left to open', 'Nothing left to open. Empty shell, bro.'))}</p>
      <div class="m-row3"><button type="button" class="btn btn-primary" data-wsopen="${w.id}">Open all</button><button type="button" class="btn" data-wsedit="${w.id}">Edit</button><button type="button" class="btn m-danger" data-wsdel="${w.id}">Delete</button></div></div>`; }).join('')}</div>`;
}
function renderMoonGames(){
  if(!moonOn() || !gamesCache.length) return moonUnX('card-games');
  const x = moonX('card-games', async (e) => {
    const b = e.target.closest('[data-play]');
    if(!b) return;
    const r = await window.pcc.launchGame(b.dataset.play);
    if(r && !r.ok) showToast(sayAny('Could not launch game: ', 'Game refused to launch, maybe it’s a sign to study: ') + (r.error || 'unknown error'));
  });
  const folder = (document.getElementById('games-folder-label') || {}).textContent || '';
  const list = [...gamesCache].sort((a, b) => (b.playtimeSeconds || 0) - (a.playtimeSeconds || 0));
  x.innerHTML = `${folder ? `<p class="m-dim m-small" style="margin:-4px 0 12px">${esc(folder)}</p>` : ''}<div class="m-ggrid">${list.map(g => `<div class="m-game" style="--c:${colorForSubject(g.name)}"><span class="m-gic">${g.icon ? `<img src="${g.icon}" alt="">` : moonInitial(g.name)}</span><span class="m-gt"><b title="${esc(g.name)}">${esc(g.name)}</b><small>${esc(formatPlaytime(g.playtimeSeconds))} · ${esc(formatBytes(g.sizeBytes))}</small></span><button type="button" class="btn btn-primary" data-play="${esc(g.exePath)}">Play</button></div>`).join('')}</div>`;
}

/* ----- Launch > This PC: drives and right now (the CPU and memory lines stay) ----- */
async function renderMoonPC(){
  const card = document.getElementById('card-vitals');
  if(!card) return;
  let el = document.getElementById('m-pc');
  if(!el){ card.insertAdjacentHTML('afterend', '<div class="m-pc m-only" id="m-pc"></div>'); el = document.getElementById('m-pc'); }
  if(!moonOn() || currentPage !== 'system' || document.hidden || !window.pcc || typeof window.pcc.getSystemInfo !== 'function') return;
  let info;
  try { info = await window.pcc.getSystemInfo(); } catch(e){ return; }
  if(!info) return;
  const disks = (info.disks || []).map(dk => { const used = Number(dk.usedGB) || 0, size = Number(dk.sizeGB) || 1, p = used / size, free = Math.max(0, size - used);
    return `<div class="card m-drv"><div class="m-drvtop"><b>${esc(dk.mount)}</b><span class="tnum">${Math.round(used)} GB of ${Math.round(size)} GB</span></div><div class="m-dbar"><i class="${p > .9 ? 'full' : ''}" style="width:${Math.min(100, p * 100)}%"></i></div><p class="m-dim">${esc(p > .9 ? say(`${Math.round(free)} GB free. Time to clean up.`, `${Math.round(free)} GB free. It's getting crowded in there.`) : `${Math.round(free)} GB free`)}</p></div>`; }).join('');
  const b = info.battery || {}, mem = info.memory || {};
  const kv = [b.hasBattery ? ['Battery', `${b.isCharging ? 'Charging, ' : ''}${Math.round(b.percent)}%`] : null,
    info.load ? ['Processor', `${Math.round(info.load.currentLoadPercent)}%`] : null,
    mem.totalGB ? ['Memory', `${mem.usedGB} of ${mem.totalGB} GB`] : null,
    ].filter(Boolean);
  el.innerHTML = `<div class="m-pcgrid"><div class="m-pcdrives">${disks}</div><div class="card m-pcnow"><p class="m-k">Right now</p>${kv.map(([k, v]) => `<div class="m-kv"><span>${k}</span><b class="tnum">${esc(v)}</b></div>`).join('')}${info.cpu && info.cpu.brand ? `<p class="m-chipname">${esc(info.cpu.brand)}${info.cpu.cores ? `, ${info.cpu.cores} cores` : ''}</p>` : ''}</div></div>`;
}
setInterval(() => { if(moonOn() && currentPage === 'system' && !document.hidden) renderMoonPC(); }, 10000);

/* ----- Hooks, and redrawing when the look changes ----- */
function moonPageHooks(){ [['renderInbox', renderMoonMail], ['renderChats', renderMoonChatSide], ['renderNotes', renderMoonNotes], ['renderFlashcards', renderMoonDecks],
 ['renderResults', renderMoonResults], ['renderEvaluation', renderMoonEvaluation], ['renderFinances', renderMoonMoney], ['toggleFinanceHistory', renderMoonMoney],
 ['renderHabits', renderMoonHabits], ['renderCountdowns', renderMoonCountdowns], ['loadWeather', renderMoonWeather], ['renderLinks', renderMoonLinks],
 ['renderWorkspaces', renderMoonWorkspaces], ['renderGames', renderMoonGames], ['navigate', () => { if(currentPage === 'system') renderMoonPC(); if(currentPage === 'life') renderMoonWeather(); }]]
  .forEach(([name, fn]) => { if(typeof window[name] === 'function') hookRender(name, fn); else console.warn('new look: no ' + name); }); }
// Some of these (chats, workspaces, countdowns) load after this file.
if(document.readyState === 'loading') document.addEventListener('DOMContentLoaded', moonPageHooks); else moonPageHooks();
let moonPagesWere = null;
function moonRedrawPages(){
  const now = moonOn();
  if(now === moonPagesWere) return;
  moonPagesWere = now;
  [renderMoonMail, renderMoonChatSide, renderMoonNotes, renderMoonDecks, renderMoonResults, renderMoonEvaluation, renderMoonMoney, renderMoonHabits,
   renderMoonCountdowns, renderMoonWeather, renderMoonLinks, renderMoonWorkspaces, renderMoonGames, renderMoonPC].forEach(fn => { try { fn(); } catch(e){ console.error('new look', e); } });
}
if(typeof applyAppearance === 'function'){
  const moonApplyPages = applyAppearance;
  applyAppearance = function(...args){ const r = moonApplyPages.apply(this, args); setTimeout(moonRedrawPages, 0); return r; };
}
setTimeout(moonRedrawPages, 800);
