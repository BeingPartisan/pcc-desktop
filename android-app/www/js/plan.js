/* ---------- Plan, in the new look (mockups/android-v1.html) ----------
   A week strip (overdue + the next 7 days; tap a day to show only it), one add box
   (Task or Deadline, and a day for deadlines), a card per day with its deadlines, and the tasks
   (which have no date) in an "Anytime" card. Done deadlines can be brought back at the bottom. */

const plan = { day: null, kind: 'task', addDay: 0, showDone: false, tab: 'plan', note: null };

function planDays(){ return Array.from({ length: 7 }, (_, i) => { const d = new Date(); d.setDate(d.getDate() + i); return todayStr(d); }); }
const planDayName = (ds, i) => i === 0 ? 'Today' : i === 1 ? 'Tomorrow' : parseLocalDate(ds).toLocaleDateString(undefined, { weekday: 'long' });

function planDueRow(d, dateWhen){
  const n = daysAway(d.date);
  const when = n < 0 ? `${-n} ${-n === 1 ? 'day' : 'days'} late` : dateWhen ? parseLocalDate(d.date).toLocaleDateString(undefined, { day: 'numeric', month: 'short' }) : '';
  return `<div class="pl-row" data-k="due" data-id="${esc(d.key)}"><button class="circ due" aria-label="Mark done"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg></button>
    <div class="pt"><div class="t">${esc(d.title)}</div><div class="s"><i></i>Deadline${d.fromEvaluation ? ', from your evaluations' : ''}</div></div>${when ? `<span class="when ${n < 0 ? 'hot' : ''}">${when}</span>` : ''}</div>`;
}
function planTaskRow(t){
  return `<div class="pl-row" data-k="task" data-id="${esc(t.id)}"><button class="circ" aria-label="Mark done"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg></button>
    <div class="pt"><div class="t">${esc(t.text)}</div></div><button class="prio ${esc(t.priority || 'med')}" onclick="cyclePriority('${t.id}')">${{ high: 'High', med: 'Medium', low: 'Low' }[t.priority || 'med']}</button></div>`;
}

function planDraw(){
  document.querySelectorAll('#pl-seg button').forEach(b => b.setAttribute('aria-selected', b.dataset.t === plan.tab));
  document.getElementById('pl-plan').hidden = plan.tab !== 'plan';
  document.getElementById('pl-notes').hidden = plan.tab !== 'notes';
  if(plan.tab === 'notes') notesDraw();
  const days = planDays(), open = openDeadlines();
  const late = open.filter(d => daysAway(d.date) < 0);
  const rank = { high: 0, med: 1, low: 2 };
  const tasks = data.tasks.filter(t => !t.done).sort((a, b) => (rank[a.priority] ?? 1) - (rank[b.priority] ?? 1));
  const week = open.filter(d => d.date >= days[0] && d.date <= days[6]);
  document.getElementById('pl-line').textContent = `${week.length} ${week.length === 1 ? 'deadline' : 'deadlines'} this week, ${tasks.length} ${tasks.length === 1 ? 'task' : 'tasks'}${late.length ? `, ${late.length} late` : ''}`;
  // the strip
  document.getElementById('pl-strip').innerHTML = (late.length ? `<button class="pstat wday late${plan.day === 'late' ? ' on' : ''}" data-day="late"><span>Late</span><b>${late.length}</b><span>overdue</span></button>` : '')
    + days.map((ds, i) => {
      const n = open.filter(d => d.date === ds).length, dt = parseLocalDate(ds);
      return `<button class="pstat wday${plan.day === ds ? ' on' : ''}${i === 0 ? ' today' : ''}" data-day="${ds}"><span>${dt.toLocaleDateString(undefined, { weekday: 'short' })}</span><b>${dt.getDate()}</b><span>${n ? n + ' due' : 'Free'}</span></button>`;
    }).join('');
  // the cards
  const show = plan.day === null ? ['late', ...days] : [plan.day];
  let html = show.map(ds => {
    if(ds === 'late') return late.length ? `<div class="card plate"><div class="ch"><h3 class="hot">${say('Late', 'Late (we don\'t talk about it)')}</h3><span>${late.length}</span></div>${late.map(planDueRow).join('')}</div>` : '';
    const i = days.indexOf(ds), list = open.filter(d => d.date === ds);
    if(!list.length) return plan.day === null ? '' : `<div class="card plate"><div class="ch"><h3>${planDayName(ds, i)}</h3></div><p class="plate-empty">${say('Nothing due.', 'Nothing. Enjoy it while it lasts.')}</p></div>`;
    return `<div class="card plate"><div class="ch"><h3>${planDayName(ds, i)}</h3><span>${parseLocalDate(ds).toLocaleDateString(undefined, { day: 'numeric', month: 'short' })}</span></div>${list.map(planDueRow).join('')}</div>`;
  }).join('');
  if(plan.day === null){
    const later = open.filter(d => d.date > days[6]);
    if(later.length) html += `<div class="card plate"><div class="ch"><h3>Later</h3><span>${later.length}</span></div>${later.slice(0, 12).map(d => planDueRow(d, true)).join('')}</div>`;
    html += `<div class="card plate"><div class="ch"><h3>${say('Tasks', 'Tasks (anytime)')}</h3><span>${tasks.length ? tasks.length + ' open' : ''}</span></div>${tasks.map(planTaskRow).join('') || `<p class="plate-empty">${say('No tasks. Add one above.', 'No tasks. Suspiciously free, bro.')}</p>`}</div>`;
    const done = doneDeadlines().slice(0, 30);
    if(done.length) html += `<button class="link pl-done-toggle" onclick="plan.showDone = !plan.showDone; planDraw()">${plan.showDone ? 'Hide done' : `Show done deadlines (${done.length})`}</button>`
      + (plan.showDone ? `<div class="card plate">${done.map(a => `<div class="pl-row done-row"><span></span><div class="pt"><div class="t">${esc(a.title)}</div><div class="s">Due ${parseLocalDate(a.date).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' })}</div></div><button class="kbtn" data-key="${esc(a.key)}" onclick="restoreDeadline(this.dataset.key)">Restore</button></div>`).join('')}</div>` : '');
  }
  document.getElementById('pl-days').innerHTML = html || `<div class="card plate"><p class="plate-empty">${say('Nothing planned.', 'Nothing planned. Living on the edge.')}</p></div>`;
}

document.addEventListener('click', e => {
  const d = e.target.closest('#pl-strip .wday'); if(!d) return;
  plan.day = plan.day === d.dataset.day ? null : d.dataset.day; planDraw();
});
function planKind(){
  plan.kind = plan.kind === 'task' ? 'due' : 'task';
  const b = document.getElementById('pl-k'); b.textContent = plan.kind === 'task' ? 'Task' : 'Deadline'; b.classList.toggle('due', plan.kind === 'due');
  document.getElementById('pl-d').hidden = plan.kind === 'task';
}
function planDay(){
  plan.addDay = (plan.addDay + 1) % 7;
  const ds = planDays()[plan.addDay];
  document.getElementById('pl-d').textContent = plan.addDay < 2 ? planDayName(ds, plan.addDay) : parseLocalDate(ds).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric' });
}
function planAdd(e){
  e.preventDefault();
  const input = document.getElementById('pl-in'), text = input.value.trim(); if(!text) return;
  if(plan.kind === 'task'){
    if(typeof eggTaskText === 'function' && eggTaskText(text)){ input.value = ''; return; }
    data.tasks.unshift({ id: uid(), text, done: false, priority: 'med' }); save('tasks');
    toast(say('Task added.', 'Added. Future you says thanks.'));
  } else {
    const ds = planDays()[plan.addDay];
    data.agenda.push({ id: uid(), title: text, date: ds }); save('agenda');
    toast(say(`Deadline added for ${planDayName(ds, plan.addDay).toLowerCase()}.`, `Deadline added for ${planDayName(ds, plan.addDay).toLowerCase()}. Gulp.`));
  }
  input.value = ''; render(true);
}

/* ----- Notes (synced with the PC's notes): a list and a simple editor ----- */
function planTab(t){ plan.tab = t; planDraw(); window.scrollTo({ top: 0 }); }
function noteAgo(ms){ if(!ms) return ''; const d = new Date(ms); return d.toDateString() === new Date().toDateString() ? timeText(ms) : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short' }); }
function notesDraw(){
  const list = [...(data.notes || [])].filter(n => n && !n.del).sort((a, b) => (b.updatedAt || 0) - (a.updatedAt || 0));
  document.getElementById('pl-notes').innerHTML = `<button class="btn primary note-new" onclick="noteOpen(null)">+ New note</button>`
    + (list.length ? list.map(n => `<button class="card note-row" onclick="noteOpen('${esc(n.id)}')"><b>${esc(n.title || say('Untitled', 'Untitled masterpiece'))}</b><p>${esc((n.body || '').slice(0, 160))}</p><span>${noteAgo(n.updatedAt)}</span></button>`).join('')
      : `<div class="card plate"><p class="plate-empty">${say('No notes yet.', 'No notes yet. Your thoughts are safe in your head, apparently.')}</p></div>`);
}
function noteOpen(id){
  const n = id ? (data.notes || []).find(x => x.id === id) : null;
  if(id && !n){ toast(say('That note is gone.', 'That note has left the building.')); return; }
  plan.note = n ? n.id : null;
  document.getElementById('note-head').textContent = n ? say('Note', 'Note') : say('New note', 'New note');
  document.getElementById('note-when').textContent = n && n.updatedAt ? 'Edited ' + noteAgo(n.updatedAt) : '';
  document.getElementById('note-title').value = n ? (n.title || '') : '';
  document.getElementById('note-body').value = n ? (n.body || '') : '';
  document.getElementById('note-del').hidden = !n;
  document.getElementById('note-sheet').hidden = false;
  setTimeout(() => document.getElementById(n ? 'note-body' : 'note-title').focus(), 60);
}
function noteClose(){ document.getElementById('note-sheet').hidden = true; plan.note = null; }
function noteSave(){
  const title = document.getElementById('note-title').value.trim(), body = document.getElementById('note-body').value;
  if(!title && !body.trim()){ noteClose(); return; }
  data.notes = data.notes || [];
  const n = plan.note && data.notes.find(x => x.id === plan.note);
  if(n){ n.title = title; n.body = body; n.updatedAt = Date.now(); }
  else data.notes.unshift({ id: uid(), title, body, updatedAt: Date.now() });
  save('notes'); noteClose(); toast(say('Saved.', 'Saved. Your PC will know.')); render(true);
}
function noteDelete(){
  if(!plan.note || !confirm(say('Delete this note?', 'Delete this note? It goes from your PC too.'))) return;
  data.notes = (data.notes || []).filter(x => x.id !== plan.note);
  save('notes'); noteClose(); toast(say('Note deleted.', 'Poof. Gone.')); render(true);
}
