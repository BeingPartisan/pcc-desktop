/* ---------- Classes, in the new look (mockups/android-v1.html) ----------
   Page head with stat buttons, then Today / Week / Attendance:
   Today = a timeline with a "now" line. Week = a rail per day (school hours), cancelled classes striped;
   tap a subject chip to pin it, tap a block for its details. Attendance = bars from 50 to 100% with the
   75% line, and "What if I skip / attend N of each?". Data: Digiicampus (Store 'campus'). */

const ATT_TARGET = 75;
const cl = { wiN: 0, wiMode: 'skip', pin: null, wired: false };

function clSessionsOn(dateStr){
  const sessions = (Store.get('campus', null) || {}).sessions || [];
  const at = (hhmm) => { const [h, m] = hhmm.split(':').map(Number); const d = parseLocalDate(dateStr); d.setHours(h, m, 0, 0); return d.getTime(); };
  return sessions.filter(s => s.date === dateStr).map(s => ({ subject: s.subject, room: s.room || '', start: at(s.start), end: at(s.end), cancelled: !!s.cancelled }))
    .sort((a, b) => a.start - b.start);
}
function clWeekDays(){
  const d = new Date(); const dow = (d.getDay() + 6) % 7;   // Monday = 0
  return Array.from({ length: 6 }, (_, i) => { const x = new Date(d); x.setDate(d.getDate() - dow + i); return x; });
}

function classesDraw(){
  clWire();
  const now = Date.now(), day = todayStr(), todays = classesOn(day);
  const next = todays.find(c => c.start > now), on = todays.find(c => c.start <= now && now < c.end);
  document.getElementById('cl-line').textContent = !Store.get('campus', null) ? say('Connect Digiicampus to see them.', 'Connect Digiicampus. I can\'t show what I can\'t see.')
    : !todays.length ? say('No classes today.', 'No classes today. Holiday energy.')
    : on ? `${todays.length} today, ${on.subject} on now` : next ? `${todays.length} today, the next one at ${timeText(next.start)}` : say(`${todays.length} today, all done.`, `${todays.length} today, all done. Freedom.`);
  clStats();
  document.querySelectorAll('#cl-seg button').forEach(b => b.setAttribute('aria-selected', b.dataset.t === classesTab));
  ['today', 'week', 'att'].forEach(t => document.getElementById('cl-' + t).hidden = t !== classesTab);
  if(classesTab === 'today') clToday(); else if(classesTab === 'week') clWeek(); else clAtt();
}

function clStats(){
  const att = (Store.get('campus', null) || {}).attendance;
  const low = att && att.courses && att.courses.length ? [...att.courses].sort((a, b) => a.percentage - b.percentage)[0] : null;
  const week = clWeekDays().reduce((n, d) => n + classesOn(todayStr(d)).length, 0);
  document.getElementById('cl-stats').innerHTML = (att ? `<button class="pstat" data-tab="att"><b>${Math.round(att.percentage)}%</b><span>Overall attendance</span></button>` : '')
    + (low ? `<button class="pstat" data-tab="att" style="--c:${low.percentage < ATT_TARGET ? 'var(--alarm)' : 'var(--ink)'}"><b>${Math.round(low.percentage)}%</b><span>${esc(low.name)}, lowest</span></button>` : '')
    + `<button class="pstat" data-tab="week"><b>${week}</b><span>Classes this week</span></button>`;
}

function clToday(){
  const el = document.getElementById('cl-tl'), now = Date.now(), list = clSessionsOn(todayStr());
  const events = eventsOn(todayStr()).map(e => `<div class="day-event">${esc(e.name)}</div>`).join('');
  if(!list.length){
    el.innerHTML = events + (campus.busy && !Store.get('campus', null) ? skeletonRows(3) : `<p class="cl-empty">${Store.get('campus', null) ? say('No classes today.', 'No classes today. Holiday energy.', 'Zero classes. Don\'t waste it all on reels.') : say('Connect Digiicampus above to see your classes.', 'Connect Digiicampus above. Can\'t show what I can\'t see, bro.')}</p>`);
    el.classList.add('empty-tl'); return;
  }
  el.classList.remove('empty-tl');
  const nextIdx = list.findIndex(c => !c.cancelled && c.start > now);
  el.innerHTML = events + list.map((c, i) => {
    const past = c.end <= now, onNow = c.start <= now && now < c.end;
    const tag = c.cancelled ? 'Cancelled' : past ? 'Done' : onNow ? 'On now' : i === nextIdx ? 'In ' + untilText(c.start).replace(/<[^>]+>/g, '') : timeText(c.start);
    return (i === nextIdx && !list.some(x => x.start <= now && now < x.end) ? `<div class="nowline"><span>Now, ${timeText(now)}</span></div>` : '')
      + `<div class="tlr${past || c.cancelled ? ' past' : ''}${onNow || i === nextIdx ? ' now' : ''}${c.cancelled ? ' cancel' : ''}" style="--c:${subjectColour(c.subject)}"><span class="tag">${tag}</span>
        <div class="t">${esc(c.subject)}</div><div class="s">${timeText(c.start)} to ${timeText(c.end)}${c.room ? ', ' + esc(c.room) : ''}</div></div>`;
  }).join('');
}

function clWeek(){
  const days = clWeekDays(), today = todayStr();
  const all = days.map(d => ({ d, list: clSessionsOn(todayStr(d)) }));
  const hours = all.flatMap(x => x.list.flatMap(c => [hourOf(c.start), hourOf(c.end)]));
  const from = Math.min(8, Math.floor(Math.min(...hours, 8))), to = Math.max(18, Math.ceil(Math.max(...hours, 18)));
  const X = h => (h - from) / (to - from) * 100;
  const marks = []; for(let h = from; h <= to; h += 2) marks.push(`<span>${h % 12 || 12}</span>`);
  document.getElementById('cl-hrs').innerHTML = `<span></span><div>${marks.join('')}</div>`;
  const subjects = new Set();
  document.getElementById('cl-wk').innerHTML = all.map(({ d, list }, di) => {
    const isToday = todayStr(d) === today;
    return `<div class="day${isToday ? ' today' : ''}"><span class="dn">${d.toLocaleDateString(undefined, { weekday: 'short' })}</span><div class="rail">${
      list.map((c, ci) => { subjects.add(c.subject); return `<button class="blk${c.cancelled ? ' cancel' : ''}${cl.pin === c.subject ? ' on' : ''}" data-d="${di}" data-c="${ci}" data-subj="${esc(c.subject)}" style="--c:${subjectColour(c.subject)};left:${X(hourOf(c.start))}%;width:${Math.max(2, X(hourOf(c.end)) - X(hourOf(c.start)))}%" aria-label="${esc(c.subject)}"></button>`; }).join('')
    }${isToday && hourOf(Date.now()) >= from && hourOf(Date.now()) <= to ? `<span class="rnow" style="left:${X(hourOf(Date.now()))}%"></span>` : ''}</div></div>`;
  }).join('') || '';
  document.getElementById('cl-wk').classList.toggle('focus', !!cl.pin);
  document.getElementById('cl-sch').innerHTML = [...subjects].map(n => `<button data-n="${esc(n)}" class="${cl.pin === n ? 'on' : ''}" style="--c:${subjectColour(n)}"><i></i><span>${esc(n)}</span></button>`).join('')
    || `<p class="cl-empty">${say('No classes this week.', 'No classes this week. Living the dream.')}</p>`;
  cl.weekData = all;
}

function clAtt(){
  const att = (Store.get('campus', null) || {}).attendance, el = document.getElementById('cl-att-list');
  document.getElementById('cl-wi-n').textContent = cl.wiN;
  document.querySelectorAll('#cl-wi-mode button').forEach(b => b.setAttribute('aria-selected', b.dataset.t === cl.wiMode));
  if(!att || !att.courses || !att.courses.length){
    el.innerHTML = `<p class="cl-empty">${campus.busy ? 'Loading from Digiicampus…' : say('Connect Digiicampus to see your attendance.', 'Connect Digiicampus first. No data, no judgement.')}</p>`;
    document.getElementById('cl-wi-say').textContent = ''; return;
  }
  const A0 = 50, AX = p => Math.max(0, Math.min(100, (p - A0) / (100 - A0) * 100));
  const skips = (a, t) => a / t < ATT_TARGET / 100 ? -Math.ceil((ATT_TARGET / 100 * t - a) / (1 - ATT_TARGET / 100) - 1e-9) : Math.floor(a / (ATT_TARGET / 100) - t + 1e-9);
  const risky = [];
  el.innerHTML = att.courses.map(c => {
    const a = c.present, t = c.total, p = t ? a / t * 100 : 0;
    const a2 = cl.wiMode === 'go' ? a + cl.wiN : a, t2 = t + cl.wiN, p2 = t2 ? a2 / t2 * 100 : 0, k = skips(a2, t2);
    if(p2 < ATT_TARGET) risky.push(c.name);
    const lo = Math.min(p, p2), hi = Math.max(p, p2);
    return `<div class="ar" style="--c:${subjectColour(c.name)}"><div class="top2"><span>${esc(c.name)}</span><b class="${p2 < ATT_TARGET ? 'bad' : ''}">${Math.round(p2)}%</b></div>
      <div class="abar"><i style="width:${AX(lo)}%"></i>${cl.wiN ? `<u style="left:${AX(lo)}%;width:${AX(hi) - AX(lo)}%"></u>` : ''}<s style="left:${AX(ATT_TARGET)}%"></s></div>
      <div class="s${k < 0 ? ' bad' : ''}">${k < 0 ? say(`Attend the next ${-k} to get back to ${ATT_TARGET}%`, `Attend the next ${-k} to get back to ${ATT_TARGET}%. Bed can wait, bro`) : k === 0 ? say('No skips left', 'Zero skips left. Not one.') : say(`Can skip ${k} more`, `Can skip ${k} more. Spend them wisely`)}, ${a2} of ${t2}</div></div>`;
  }).join('');
  document.getElementById('cl-wi-say').textContent = !cl.wiN ? `The line on each bar is ${ATT_TARGET}%. Overall ${att.percentage.toFixed(1)}%, ${att.absent} missed.`
    : risky.length ? `${risky.slice(0, 3).join(', ')}${risky.length > 3 ? ` and ${risky.length - 3} more` : ''} would be under ${ATT_TARGET}%.` : say(`Everything stays above ${ATT_TARGET}%.`, `Everything stays above ${ATT_TARGET}%. Go on then.`);
}

function clWire(){
  if(cl.wired) return; cl.wired = true;
  document.getElementById('cl-seg').onclick = e => { const b = e.target.closest('button'); if(!b) return; classesTab = b.dataset.t; classesDraw(); };
  document.getElementById('cl-stats').onclick = e => { const b = e.target.closest('.pstat'); if(!b) return; classesTab = b.dataset.tab; classesDraw(); };
  document.getElementById('cl-wi-mode').onclick = e => { const b = e.target.closest('button'); if(!b) return; cl.wiMode = b.dataset.t; clAtt(); };
  document.getElementById('cl-wi-m').onclick = () => { cl.wiN = Math.max(0, cl.wiN - 1); clAtt(); };
  document.getElementById('cl-wi-p').onclick = () => { cl.wiN = Math.min(15, cl.wiN + 1); clAtt(); };
  document.getElementById('cl-sch').onclick = e => { const b = e.target.closest('button'); if(!b) return; cl.pin = cl.pin === b.dataset.n ? null : b.dataset.n; clWeek(); };
  document.getElementById('cl-wk').onclick = e => {
    const b = e.target.closest('.blk'); if(!b || !cl.weekData) return;
    document.querySelectorAll('#cl-wk .blk').forEach(x => x.classList.toggle('sel', x === b));
    const { d, list } = cl.weekData[+b.dataset.d], c = list[+b.dataset.c];
    document.getElementById('cl-bdet').innerHTML = `<div class="bdet" style="--c:${subjectColour(c.subject)}"><b>${esc(c.subject)}</b><span>${d.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'short' })}, ${timeText(c.start)} to ${timeText(c.end)}${c.room ? ', ' + esc(c.room) : ''}${c.cancelled ? '. ' + say('Cancelled', 'Cancelled. Free hour, use it wisely (you won\'t).') : ''}</span></div>`;
  };
}
// leaving Classes goes back to its first tab next time
