/* ---------- Today, in the new look (mockups/android-v1.html) ----------
   The day dial: 24 hours round a circle, today's classes as arcs, deadlines due today as lamp dots,
   a lamp hand at the time now; tap an arc to see that class in the middle; Focus 25 runs a timer ring.
   Then three peeks (chats, mail, lowest attendance), "On your plate" (tasks + deadlines due soon)
   and the countdowns in a sideways row. */

var classesTab = 'today';   // which tab Classes opens on (a peek can ask for Attendance)
const DIAL_R = 118, DIAL_TRIM = (8.5 / 118) * 24 / (2 * Math.PI),   // half the hot stroke + 2 px, in hours
  SVGNS = 'http://www.w3.org/2000/svg';
const SUBJECT_COLOURS = ['#6CC7FF', '#A3E27C', '#FFB86B', '#FF9EC7', '#B49CFF', '#5EE0D6', '#FF9B82', '#FFD45E'];
function subjectColour(name){
  let h = 0; for(const ch of String(name || '')) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  return SUBJECT_COLOURS[h % SUBJECT_COLOURS.length];
}
const hourOf = ms => { const d = new Date(ms); return d.getHours() + d.getMinutes() / 60; };
const dialPt = (h, r) => { const a = (h / 24 * 360 - 90) * Math.PI / 180; return [Math.cos(a) * r, Math.sin(a) * r]; };
const dialArc = (a, b, r) => { const [x1, y1] = dialPt(a, r), [x2, y2] = dialPt(b, r); return `M${x1.toFixed(2)} ${y1.toFixed(2)} A${r} ${r} 0 ${b - a > 12 ? 1 : 0} 1 ${x2.toFixed(2)} ${y2.toFixed(2)}`; };
function svgEl(tag, at, parent){ const e = document.createElementNS(SVGNS, tag); for(const k in at) e.setAttribute(k, at[k]); parent.appendChild(e); return e; }

const today = { drawnFor: '', arcs: [], picked: null, focus: { on: false, left: 1500, timer: null }, filter: 'all', kind: 'task', drawnAt: 0 };

function untilText(ms){
  const m = Math.max(1, Math.round((ms - Date.now()) / 60000));
  return m < 60 ? `${m}<small> min</small>` : `${Math.floor(m / 60)}<small> h</small> ${m % 60}<small> min</small>`;
}

function dialDraw(){
  const svg = document.getElementById('dial'); if(!svg) return;
  const day = todayStr(), classes = classesOn(day);
  const key = day + '|' + classes.map(c => c.subject + c.start).join(',') + '|' + openDeadlines().filter(d => d.date === day).length;
  if(today.drawnFor !== key){
    today.drawnFor = key;
    const ticks = document.getElementById('d-ticks'), hls = document.getElementById('d-hls'), arcs = document.getElementById('d-arcs'), dues = document.getElementById('d-dues');
    [ticks, hls, arcs, dues].forEach(g => g.innerHTML = '');
    for(let h = 0; h < 24; h++){ const [x1, y1] = dialPt(h, 134), [x2, y2] = dialPt(h, h % 6 ? 138 : 143); svgEl('line', { x1, y1, x2, y2, class: 'tk' }, ticks); }
    [0, 6, 12, 18].forEach((h, i) => { const [x, y] = dialPt(h, 152); svgEl('text', { x, y, class: 'hl' }, hls).textContent = ['12 AM', '6 AM', 'Noon', '6 PM'][i]; });
    today.arcs = classes.map((c, i) => {
      // the round ends stick out past the class's start and end by half the stroke: pull them in so
      // back-to-back classes leave a visible gap instead of overlapping
      const a = hourOf(c.start), b = Math.max(hourOf(c.end), a + .1), trim = Math.min(DIAL_TRIM, (b - a) * .3);
      const p = svgEl('path', { d: dialArc(a + trim, b - trim, DIAL_R), class: 'arc cls draw', tabindex: 0, 'aria-label': c.subject }, arcs);
      p.style.setProperty('--c', subjectColour(c.subject));
      p.style.setProperty('--len', p.getTotalLength());
      p.style.setProperty('--dl', 150 + i * 110 + 'ms');
      p.onclick = () => dialPick(c, p);
      return { c, p };
    });
    // deadlines due today: a lamp dot each, spread over the evening (they have no time of day)
    openDeadlines().filter(d => d.date === day).slice(0, 6).forEach((d, i) => { const [cx, cy] = dialPt(21 + i * .6, 100); svgEl('circle', { cx, cy, r: 3.5, class: 'dd' }, dues); });
  }
  const now = Date.now();
  today.arcs.forEach(({ c, p }) => p.classList.toggle('past', c.end < now));
  document.getElementById('d-hand').setAttribute('transform', `rotate(${hourOf(now) / 24 * 360})`);
  if(!today.picked && !today.focus.on) dialCentreDefault();
}

function dialCentre(k, big, w){
  const s = document.getElementById('d-csw');
  if(document.getElementById('d-k').textContent === k && document.getElementById('d-big').innerHTML === big) { document.getElementById('d-w').textContent = w; return; }
  s.style.opacity = 0;
  setTimeout(() => { document.getElementById('d-k').textContent = k; document.getElementById('d-big').innerHTML = big; document.getElementById('d-w').textContent = w; s.style.opacity = 1; }, 150);
}

function dialCentreDefault(){
  const now = Date.now(), classes = classesOn(todayStr());
  const on = classes.find(c => c.start <= now && now < c.end), next = classes.find(c => c.start > now);
  if(on) return dialCentre(say('On now', 'On now, focus', 'Happening now'), untilText(on.end), `${on.subject}${on.room ? ', ' + on.room : ''}, ends then`);
  if(next) return dialCentre('Next', untilText(next.start), `${next.subject}${next.room ? ', ' + next.room : ''}`);
  const d = openDeadlines().find(x => daysAway(x.date) >= 0);
  if(d){ const n = daysAway(d.date); return dialCentre(say('Next deadline', 'Next deadline, tick tock'), n === 0 ? 'Today' : `${n}<small> ${n === 1 ? 'day' : 'days'}</small>`, d.title); }
  dialCentre(classes.length ? say('Classes done', 'Classes done. Freedom.') : say('No classes', 'No classes', 'Free day'), timeText(now).replace(' ', '<small> ') + '</small>', say('Nothing else today.', 'Nothing due. Suspicious, but okay.'));
}

function dialPick(c, p){
  if(today.focus.on) return;
  const was = today.picked === c.start;
  today.arcs.forEach(a => a.p.classList.remove('hot'));
  if(was){ today.picked = null; return dialCentreDefault(); }
  today.picked = c.start; p.classList.add('hot');
  const now = Date.now();
  const st = c.end < now ? 'Done' : c.start > now ? 'In ' + untilText(c.start).replace(/<[^>]+>/g, '') : 'On now';
  dialCentre(st, timeText(c.start).replace(' ', '<small> ') + '</small>', `${c.subject}${c.room ? ', ' + c.room : ''}, to ${timeText(c.end)}`);
}

/* Focus 25: a timer ring round the middle. Local to the phone; the end buzzes and says so. */
const TRING = 2 * Math.PI * 96;
function todayFocus(){
  const f = today.focus, ring = document.getElementById('d-tring');
  ring.style.strokeDasharray = TRING;
  f.on = !f.on;
  if(f.on){
    today.picked = null; today.arcs.forEach(a => a.p.classList.remove('hot'));
    f.left = 1500; ring.style.opacity = 1; focusTick();
    f.timer = setInterval(() => { f.left = Math.max(0, f.left - 1); focusTick(); if(!f.left){ todayFocus(); if(navigator.vibrate) navigator.vibrate([200, 100, 200]); toast(say('Focus done. Take a break.', 'Focus done. Stretch, hydrate, touch grass.')); } }, 1000);
    document.querySelector('#d-focus span').textContent = 'Stop';
    toast(say('Focus started, 25 minutes.', 'Focus on. Phone face down, champ.'));
  } else {
    clearInterval(f.timer); ring.style.opacity = 0; document.querySelector('#d-focus span').textContent = 'Focus 25';
    dialCentreDefault();
  }
}
function focusTick(){
  const f = today.focus;
  document.getElementById('d-tring').style.strokeDashoffset = TRING * (1 - f.left / 1500);
  document.getElementById('d-k').textContent = 'Focusing';
  document.getElementById('d-big').innerHTML = `${String(Math.floor(f.left / 60)).padStart(2, '0')}<small>:${String(f.left % 60).padStart(2, '0')}</small>`;
  document.getElementById('d-w').textContent = say('Stay with it.', 'Stay with it. The reels can wait.');
}

/* ----- peeks ----- */
function peeksDraw(){
  const el = document.getElementById('today-peeks'); if(!el) return;
  const unread = unreadCount();
  const lastIn = messages.log.find(m => !m.mine);
  const chat = lastIn ? `${lastIn.from}: ${lastIn.text}` : say('No messages yet.', 'Quiet. Too quiet.');
  let mailV = say('Not set up', 'Not set up yet'), mailN = 0;
  if(mail.status && mail.status.configured){
    const recent = mailList('you').filter(m => Date.now() - m.date < 3 * 86400000);
    mailN = recent.length; mailV = recent[0] ? recent[0].subject : say('Nothing to you lately.', 'Nobody needs you. Enjoy it.');
  }
  const att = (Store.get('campus', null) || {}).attendance;
  const low = att && att.courses && att.courses.length ? [...att.courses].sort((a, b) => a.percentage - b.percentage)[0] : null;
  el.innerHTML = `<button class="peek" onclick="go('messages')"><div class="k">Chats ${unread ? `<b>${unread > 9 ? '9+' : unread}</b>` : ''}</div><div class="v">${esc(chat)}</div></button>
    <button class="peek" onclick="go('mail')"><div class="k">Mail ${mailN ? `<b>${mailN}</b>` : ''}</div><div class="v">${esc(mailV)}</div></button>
    <button class="peek" onclick="classesTab='att'; go('classes')"><div class="k">Attendance</div>${low ? `<div class="v pct ${low.percentage < 75 ? 'bad' : ''}">${Math.round(low.percentage)}%</div><div class="v one">${esc(low.name)}</div>` : `<div class="v">${say('Connect Digiicampus', 'Connect Digiicampus first')}</div>`}</button>`;
}

/* ----- on your plate ----- */
function plateItems(){
  const rank = { high: 0, med: 1, low: 2 };
  const due = openDeadlines().filter(d => daysAway(d.date) <= 2).map(d => ({ k: 'due', id: d.key, t: d.title, n: daysAway(d.date) }));
  const tasks = data.tasks.filter(t => !t.done).sort((a, b) => (rank[a.priority] ?? 1) - (rank[b.priority] ?? 1)).map(t => ({ k: 'task', id: t.id, t: t.text, p: t.priority || 'med' }));
  return [...due, ...tasks];
}
function plateWhen(x){
  if(x.k === 'task') return x.p === 'high' ? '<span class="when hot">High</span>' : '';
  const txt = x.n < 0 ? `${-x.n} ${-x.n === 1 ? 'day' : 'days'} late` : x.n === 0 ? 'Today' : x.n === 1 ? 'Tomorrow' : 'In 2 days';
  return `<span class="when ${x.n <= 0 ? 'hot' : ''}">${txt}</span>`;
}
function plateDraw(){
  const el = document.getElementById('plate'); if(!el) return;
  const all = plateItems(), list = all.filter(x => today.filter === 'all' || x.k === today.filter);
  document.getElementById('plate-n').textContent = all.length ? `${all.length} left` : '';
  document.querySelectorAll('#plate-chips .pchip').forEach(c => c.classList.toggle('on', c.dataset.f === today.filter));
  el.innerHTML = list.slice(0, 8).map(x => `<div class="pl-row" data-k="${x.k}" data-id="${esc(x.id)}"><button class="circ ${x.k === 'due' ? 'due' : ''}" aria-label="Mark done"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg></button>
      <div class="pt"><div class="t">${esc(x.t)}</div>${x.k === 'due' ? '<div class="s"><i></i>Deadline</div>' : ''}</div>${plateWhen(x)}</div>`).join('')
    + (list.length > 8 ? `<button class="link plate-more" onclick="go('tasks')">${list.length - 8} more in Plan</button>` : '')
    || `<p class="plate-empty">${data.tasks.length || openDeadlines().length ? say('Nothing here.', 'Empty. Suspiciously empty.', 'All clear. Go touch some grass.') : say('Nothing yet. Add one below.', 'Task list empty. Either a genius or in denial.')}</p>`;
}
document.addEventListener('click', e => {
  const chip = e.target.closest('#plate-chips .pchip');
  if(chip){ today.filter = chip.dataset.f; plateDraw(); return; }
  const c = e.target.closest('.pl-row .circ'); if(!c) return;
  const row = c.closest('.pl-row'); row.classList.add('done');
  setTimeout(() => { row.classList.add('gone'); }, 380);
  setTimeout(() => { if(row.dataset.k === 'task') toggleTask(row.dataset.id); else completeDeadline(row.dataset.id); }, 650);
});
function plateKind(){
  today.kind = today.kind === 'task' ? 'due' : 'task';
  const b = document.getElementById('plate-k'); b.textContent = today.kind === 'task' ? 'Task' : 'Deadline'; b.classList.toggle('due', today.kind === 'due');
}
function plateAdd(e){
  e.preventDefault();
  const input = document.getElementById('plate-in'), text = input.value.trim(); if(!text) return;
  if(today.kind === 'task'){
    if(typeof eggTaskText === 'function' && eggTaskText(text)){ input.value = ''; return; }
    data.tasks.unshift({ id: uid(), text, done: false, priority: 'med' }); save('tasks');
  } else { data.agenda.push({ id: uid(), title: text, date: todayStr() }); save('agenda'); }
  input.value = '';
  toast(today.kind === 'task' ? say('Task added.', 'Added. Future you says thanks.') : say('Deadline added for today.', 'Deadline added for today. Gulp.'));
  render(true);
}

/* ----- countdowns ----- */
function countdownsDraw(){
  const cds = visibleCountdowns().slice(0, 8);
  document.getElementById('countdowns-head').hidden = !cds.length;
  document.getElementById('today-countdowns').innerHTML = cds.map((c, i) => {
    const col = ['#FFB86B', '#FF9B82', '#A3E27C', '#6CC7FF', '#B49CFF'][i % 5];
    const when = parseLocalDate(c.date).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' });
    return `<div class="cd" style="--c:${col}"><b>${c.days === 0 ? 'Today' : `${c.days}<small>${c.days === 1 ? 'day' : 'days'}</small>`}</b><p>${esc(c.title)}</p><span>${when}</span><div class="bar"><i style="width:${Math.max(6, 100 - Math.min(c.days, 60) / 60 * 100)}%"></i></div></div>`;
  }).join('');
}

function todayDraw(){ dialDraw(); peeksDraw(); plateDraw(); countdownsDraw(); }
// the hand and the middle keep up with the clock
setInterval(() => { if(page === 'today' && !document.hidden) dialDraw(); }, 30000);
