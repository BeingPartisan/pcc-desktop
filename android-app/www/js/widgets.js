/* ---------- Home-screen widgets: what they show (the native side is WidgetData.java and friends) ----------
   Sent whenever the app draws and something changed: today's and tomorrow's classes, the next deadline,
   the lowest attendance, the nearest countdown, and the Deck link (your PC, the sync channel) so the Deck
   widget's buttons reach the PC without opening the app. A widget tapped asks PCC to open on a page. */

const Widgets = () => window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Widgets;
let widgetsSent = '';

function widgetData(){
  const day = (off) => { const d = new Date(); d.setDate(d.getDate() + off); return todayStr(d); };
  const classes = [...classesOn(day(0)), ...classesOn(day(1))].map(c => ({ s: c.subject, r: c.room || '', a: c.start, b: c.end }));
  const open = openDeadlines();
  const d = open.find(x => daysAway(x.date) >= 0) || open[open.length - 1];
  const att = (Store.get('campus', null) || {}).attendance;
  const low = att && att.courses && att.courses.length ? [...att.courses].sort((a, b) => a.percentage - b.percentage)[0] : null;
  const cd = visibleCountdowns()[0];
  const pc = Store.get('__deckPc', null);
  return {
    deck: sync.code ? { pc: (pc && pc.pc) || '', id: (pc && pc.id) || '', topic: sync.topic || '', from: sync.deviceId, name: sync.deviceName } : null,
    classes,
    due: d ? { t: d.title, n: daysAway(d.date) } : null,
    att: low ? { name: low.name, pct: low.percentage, overall: att.percentage } : null,
    // Notes & deadlines widget: late and upcoming deadlines (soonest first), then the latest notes
    dues: open.filter(x => daysAway(x.date) >= -14).slice(0, 12).map(x => ({ t: x.title, n: daysAway(x.date) })),
    notes: [...(data.notes || [])].filter(n => n && !n.del).sort((a, b) => (b.updatedAt || 0) - (a.updatedAt || 0)).slice(0, 12)
      .map(n => ({ id: n.id, t: n.title || '', b: (n.body || '').slice(0, 120) })),
    cd: cd ? { t: cd.title, date: cd.date, when: parseLocalDate(cd.date).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' }) } : null,
  };
}

// Called after every draw (app.js render): only talks to the native side when something changed.
function widgetsUpdate(){
  const w = Widgets(); if(!w) return;
  let data; try { data = widgetData(); } catch(e){ return; }
  const json = JSON.stringify(data);
  if(json === widgetsSent) return;
  widgetsSent = json;
  w.update({ data }).catch(() => {});
}

// A widget opened PCC on a page (Deck, Today, Classes).
async function widgetsOpenPage(){
  const w = Widgets(); if(!w) return;
  let page = '';
  try { const r = await w.takeOpen(); page = (r && r.page) || ''; } catch(e){ return; }
  if(!page) return;
  // Notes & deadlines widget: a note, a new note, a new deadline, or the notes list
  if(page.startsWith('shelf:')){ shelfOpenUrl(page.slice(6)); return; }   // "Open in PCC" from the island's phone page
  if(page.startsWith('note:')){ go('tasks'); planTab('notes'); noteOpen(page.slice(5)); return; }
  if(page === 'new-note'){ go('tasks'); planTab('notes'); noteOpen(null); return; }
  if(page === 'notes'){ go('tasks'); planTab('notes'); return; }
  if(page === 'new-due'){ go('tasks'); planTab('plan'); if(plan.kind !== 'due') planKind(); setTimeout(() => document.getElementById('pl-in').focus(), 80); return; }
  if(page === 'tasks'){ go('tasks'); planTab('plan'); return; }
  go(page);
}
document.addEventListener('visibilitychange', () => { if(!document.hidden) widgetsOpenPage(); });
