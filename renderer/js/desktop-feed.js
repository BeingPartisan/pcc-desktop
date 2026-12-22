/* ---------- Desktop mode: data feed ---------- */
// Desktop mode draws a PCC dashboard on the wallpaper (desktop.js in the
// main process, renderer/desktop/ for the page). Like the island it has no
// data of its own: this file sends it a snapshot whenever something it shows
// changes. Stage 1 is read-only, so nothing comes back.

const DESKTOP_WEATHER_EVERY_MS = 30 * 60 * 1000;
let desktopWeather = null;     // { city, temp, text, at }

// Open-Meteo's weather codes, in a few words.
function weatherWords(code){
  if(code === 0) return 'clear';
  if(code <= 2) return 'partly cloudy';
  if(code === 3) return 'cloudy';
  if(code <= 48) return 'fog';
  if(code <= 57) return 'drizzle';
  if(code <= 67) return 'rain';
  if(code <= 77) return 'snow';
  if(code <= 82) return 'showers';
  return 'thunderstorm';
}

// Weather for the city in Settings, at most every half hour (Open-Meteo is free and needs no key).
async function refreshDesktopWeather(){
  const city = state.settings.weatherCity;
  // Desktop mode shows it, and so does the native island's Today tab.
  const islandWants = 'native' in document.documentElement.dataset && prefs().islandEnabled && shown('life', 'weather');
  if(!city || !(prefs().desktopMode || islandWants)) return;
  if(desktopWeather && desktopWeather.city === city && Date.now() - desktopWeather.at < DESKTOP_WEATHER_EVERY_MS) return;
  try {
    const place = await fetch(`https://geocoding-api.open-meteo.com/v1/search?name=${encodeURIComponent(city)}&count=1`).then(r => r.json());
    if(!place.results) return;
    const { latitude, longitude } = place.results[0];
    const d = await fetch(`https://api.open-meteo.com/v1/forecast?latitude=${latitude}&longitude=${longitude}&current_weather=true`).then(r => r.json());
    const cw = d.current_weather;
    desktopWeather = { city, temp: cw.temperature, text: weatherWords(cw.weathercode), code: cw.weathercode, day: cw.is_day !== 0, wind: cw.windspeed, at: Date.now() };
    pushDesktop();
    if(typeof pushIsland === 'function') pushIsland();
  } catch(e){ /* offline; try again next time */ }
}

function desktopSnapshot(){
  const rank = { high: 0, med: 1, low: 2 };
  const open = state.tasks.filter(t => !t.done).sort((a, b) => (rank[a.priority] ?? 1) - (rank[b.priority] ?? 1));
  const today = todayStr();
  // Still to do: upcoming, plus overdue ones from the last month that haven't been ticked off.
  const monthAgo = todayStr(new Date(Date.now() - 30 * 86400000));
  const deadlines = openDeadlines().filter(a => a.date >= monthAgo);
  const important = inbox.messages.filter(m => !m.done && mailCategory(m).category === 'important');
  const att = campus.data && campus.data.attendance;
  const spent = state.finances.reduce((sum, f) => sum + f.amount, 0);
  const habits = state.habits.list;
  const log = state.habits.log[today] || {};
  const streak = habits.reduce((best, h) => Math.max(best, habitStreaks(h.id).current), 0);
  const on = { tasks: shown('planner', 'tasks'), classes: shown('uni', 'timetable'), mail: shown('inbox', 'mail'), chats: shown('inbox', 'chats'),
               countdowns: shown('life', 'countdowns'), attendance: shown('uni', 'attendance'), money: shown('life', 'money'),
               habits: shown('life', 'habits'), weather: shown('life', 'weather'), pc: shown('launch', 'pc') };
  return {
    systemStats: on.pc,
    accent: currentAccent(), accentInk: inkForAccent(currentAccent()), clock24: use24Hour(), name: state.settings.name || '',
    keepSimple: !!prefs().keepSimple,
    light: document.documentElement.dataset.theme === 'light',   // Desktop mode follows light mode (the island stays dark)
    timer: on.tasks ? { running: pomo.running, mode: pomo.mode, endsAt: pomo.endsAt } : { running: false },
    classes: on.classes ? islandClasses() : [],
    tasks: on.tasks ? open.slice(0, 6).map(t => ({ text: t.text, priority: t.priority })) : [], taskCount: on.tasks ? open.length : 0,
    deadlines: (on.tasks ? deadlines : []).slice(0, 14).map(a => ({ title: a.title, date: a.date })),
    mail: (on.mail ? important : []).slice(0, 2).map(m => ({ subject: m.subject, from: m.fromName || m.fromAddress, toYou: m.audience === 'direct' })),
    mailCount: on.mail ? important.length : 0,
    messages: (on.chats ? msg.unread : []).slice(0, 3).map(m => ({ from: m.from, text: m.text, channel: m.channel, at: m.at })),
    unread: on.chats ? msg.unread.length : 0,
    presence: (on.chats ? activePresence() : []).map(p => ({ from: p.from, state: p.state, until: p.until })),
    countdowns: on.countdowns ? islandCountdowns() : [],
    quote: on.weather ? currentWidgetQuote : '', quoteAuthor: currentWidgetAuthor,
    attendance: on.attendance && att && att.total ? { pct: att.percentage, target: attendanceTarget() } : null,
    budget: on.money && state.settings.budget ? { left: Math.round(state.settings.budget - spent) } : null,
    habits: !on.habits ? null : { done: habits.filter(h => log[h.id]).length, total: habits.length, streak },
    weather: on.weather && desktopWeather && desktopWeather.city === state.settings.weatherCity ? desktopWeather : null,
    // the board's own weather, air and sun widgets ask Open-Meteo themselves, for this city
    weatherCity: on.weather ? (state.settings.weatherCity || '') : '', weatherHidden: !on.weather,
    moon: typeof moonPair === 'function' ? (({ bg, bg2, moon, lamp }) => ({ bg, bg2, moon, lamp }))(moonPair()) : null,
  };
}

// Many things can change at once (and the timer redraws every second), so send at most a couple of times a second.
let desktopPushTimer = null;
let lastDesktopSnapshot = '';
function pushDesktop(){
  if(!window.pcc || !window.pcc.desktopState || !prefs().desktopMode || desktopPushTimer) return;
  desktopPushTimer = setTimeout(() => {
    desktopPushTimer = null;
    try {
      // Only when something changed: the timer redraws every second, but the dashboard counts down by itself.
      const snapshot = desktopSnapshot();
      const key = JSON.stringify(snapshot);
      if(key === lastDesktopSnapshot) return;
      lastDesktopSnapshot = key;
      window.pcc.desktopState(snapshot);
    } catch(e){ console.error('Desktop mode update failed', e); }
  }, 400);
}

// Tell the main process whether Desktop mode is on, and where the icons are.
function configureDesktop(){
  if(!window.pcc || !window.pcc.desktopConfigure) return;
  const p = prefs();
  lastDesktopSnapshot = '';   // a new dashboard window needs everything again
  const editRow = document.getElementById('desk-edit-row');
  if(editRow) editRow.hidden = !p.desktopMode || !window.pcc.desktopEdit;
  window.pcc.desktopConfigure({ enabled: !!p.desktopMode, icons: p.desktopIcons }).then(() => { pushDesktop(); refreshDesktopWeather(); });
  configureIsland();   // the media helper also runs for Desktop mode
}

// Everything the dashboard shows comes from these pages; push after any of them redraws.
['renderTasks', 'renderAgenda', 'renderTimetable', 'renderPomo', 'renderInbox', 'renderFinances', 'renderHabits',
 'renderAcademics', 'renderCountdowns', 'updateAestheticWidget', 'applyMoonLook'].forEach(name => { if(typeof window[name] === 'function') hookRender(name, pushDesktop); });
// pushIsland runs whenever messages, presence and countdowns change, so follow it too.
hookRender('pushIsland', pushDesktop);
setInterval(() => { pushDesktop(); refreshDesktopWeather(); }, 60 * 1000);
