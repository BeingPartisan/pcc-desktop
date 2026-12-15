/* ---------- The new look: "Moon and lamp" ---------- */
// Settings > Appearance > New look (prefs().newLook). Built from mock-up 5
// (mockups/ui-revamp-v5.html, guide in mockups/HANDOFF.md). While it's off,
// nothing here changes the app.
//
//   applyMoonLook(root, dark)  the colours: each colour theme becomes a pair of
//                              lights, moonlight (calm, planned) and lamplight
//                              (now, and whatever needs you), in Night and Day.
//   renderMoonToday()          Today as a 24-hour dial with one side panel.
//   the dock                   floating at the bottom, in place of the rail.

const moonOn = () => !!(state.settings.prefs && prefs().newLook);

/* ----- Colours ----- */

// Night colours per theme: page, raised page, moon, lamp. Day is worked out from these.
const MOON_THEMES = {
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
    set('--dock', `rgba(${rgbOf(mixHex(t.bg2, '#FFFFFF', .9))},.72)`); set('--shadow-c', 'rgba(0,0,0,.7)');
  } else {
    moon = mixHex(t.moon, '#0D2635', .6); lamp = mixHex(t.lamp, '#5A2A00', .75);
    set('--bg', '#F7F9FB'); set('--bg-2', '#E9EFF4'); set('--body-bg', '#F7F9FB');
    set('--panel', '#FFFFFF'); set('--sheet', 'rgba(255,255,255,.96)');
    set('--glass', 'rgba(255,255,255,.62)'); set('--glass-2', 'rgba(20,40,60,.05)');
    set('--card', 'rgba(255,255,255,.62)'); set('--panel-alt', 'rgba(20,40,60,.05)');
    set('--line', 'rgba(20,40,60,.08)'); set('--line-2', 'rgba(20,40,60,.15)'); set('--line-strong', 'rgba(20,40,60,.2)');
    set('--ink', '#15202B'); set('--ink-dim', '#5C6976'); set('--muted', '#5C6976'); set('--faint', '#98A3AE');
    set('--alarm', '#D94450'); set('--ok', '#2E9C68');
    set('--dock', 'rgba(255,255,255,.78)'); set('--shadow-c', 'rgba(20,40,60,.25)');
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

function renderMoonDock(){
  const dock = document.getElementById('dock');
  if(!dock) return;
  dock.querySelectorAll('.db[data-page]').forEach(b => {
    const on = b.dataset.page === currentSection;
    if(on) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
    b.hidden = !PAGE_ORDER.includes(b.dataset.page);
  });
  // Order follows Settings > Pages and cards.
  const sep = dock.querySelector('.sep');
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
  keys.delete('newLook');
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
      if(k === 'newLook' || moonSame(before[k], now[k])) continue;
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