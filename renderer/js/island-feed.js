/* ---------- Floating island: data feed ---------- */
// The island is a separate window (see island.js in the main process). It
// has no data of its own: this file sends it a snapshot of what the app
// knows whenever that changes, and carries out the buttons pressed on it.
// Times are sent as timestamps so the island can count down by itself.

// Today's classes as { subject, room, start, end } with start / end in
// milliseconds, from the Digiicampus sync if there is one, otherwise from
// the manual timetable.
function islandClasses(){
  const today = todayStr();
  const at = (hhmm) => { const [h, m] = hhmm.split(':').map(Number); const d = parseLocalDate(today); d.setHours(h, m, 0, 0); return d.getTime(); };
  if(campusActive()){
    return campusSessionsOn(today).filter(s => !s.cancelled)
      .map(s => ({ subject: s.subject, room: s.room || '', start: at(s.start), end: at(s.end) }));
  }
  const slots = (state.timetable.days || {})[todayDayName()] || [];
  const midnight = parseLocalDate(today).getTime();
  return slots.map((slot, i) => {
    const times = slot && parseSlotTimes(state.timetable.slots[i]);
    return times ? { subject: slot.subject, room: slot.room || '', start: midnight + times.start * 60000, end: midnight + times.end * 60000 } : null;
  }).filter(Boolean).sort((a, b) => a.start - b.start);
}

function islandSnapshot(){
  const important = inbox.messages.filter(m => !m.done && mailCategory(m).category === 'important');
  const accent = currentAccent();
  const mailOn = shown('inbox', 'mail'), chatsOn = shown('inbox', 'chats');
  return {
    accent, accentInk: inkForAccent(accent), clock24: use24Hour(),
    islandStyle: prefs().islandStyle === 'theme' ? 'theme' : 'classic',
    islandTheme: prefs().islandStyle === 'theme' ? islandThemeColours(accent) : null,
    timer: !shown('planner', 'tasks') ? { running: false } : { running: pomo.running, mode: pomo.mode, endsAt: pomo.endsAt, remaining: pomo.remaining, total: pomo.total },
    classes: shown('uni', 'timetable') ? islandClasses() : [],
    mail: { count: mailOn ? important.length : 0, latest: mailOn && important[0] ? { subject: important[0].subject, from: important[0].fromName || important[0].fromAddress } : null },
    quote: currentWidgetQuote, quoteAuthor: currentWidgetAuthor,
    keepSimple: !!prefs().keepSimple,
    capture: !!prefs().islandCapture,
    musicBars: !!prefs().musicBars,
    musicLook: prefs().islandMusicLookOn ? (prefs().islandMusicLook || 'wave') : 'off',   // the island moving with the music (island/look.js)
    musicColors: prefs().islandMusicColors || 'album',
    channels: chatsOn ? msg.channels.map(c => ({ id: c.id, name: c.name })) : [],
    messages: chatsOn ? msg.unread.slice(0, 8) : [],
    unreadCount: chatsOn ? msg.unread.length : 0,
    threads: chatsOn ? channelThreads() : {},
    workspaces: shown('launch', 'apps') ? islandWorkspaces() : [],
    nudges: nudgePhrases(),
    presence: (chatsOn ? activePresence() : []).map(p => ({ channelId: p.channelId, from: p.from, state: p.state, until: p.until })),
    countdowns: shown('life', 'countdowns') ? islandCountdowns() : [],
    weather: shown('life', 'weather') && desktopWeather && desktopWeather.city === state.settings.weatherCity ? { city: desktopWeather.city, temp: desktopWeather.temp, text: desktopWeather.text, code: desktopWeather.code, day: desktopWeather.day } : null,
    visualizer: prefs().visualizer, visualizerLayer: prefs().visualizerLayer,
  };
}

// Island colours = My theme: the island wears the dark version of the colour theme (body, text, accent),
// so it stays readable on any wallpaper. A colour of your own tints the classic black with it.
function islandThemeColours(accent){
  const c = typeof themeColours === 'function' ? themeColours(true) : null;
  if(c) return { fill: c[1], ink: c[2], dim: c[3], accent: c[4] };
  const hex = (h) => { const m = /^#?([0-9a-f]{6})$/i.exec(String(h || '')); return m ? [0, 2, 4].map(i => parseInt(m[1].slice(i, i + 2), 16)) : null; };
  const a = hex(accent) || [255, 255, 255], base = [11, 11, 12];
  const fill = '#' + base.map((b, i) => Math.round(b + (a[i] - b) * 0.14).toString(16).padStart(2, '0')).join('');
  return { fill, ink: '#EFEDE8', dim: '#9A9893', accent: accent || '#FFFFFF' };
}

function pushIsland(){
  if(!window.pcc || !window.pcc.islandState || !prefs().islandEnabled) return;
  try { window.pcc.islandState(islandSnapshot()); } catch(e){ console.error('Island update failed', e); }
}

// Tell the main process whether the island should exist and how it behaves.
function configureIsland(){
  if(!window.pcc || !window.pcc.islandConfigure) return;
  const p = prefs();
  window.pcc.islandConfigure({ enabled: !!p.islandEnabled, media: !!p.islandMedia, position: p.islandPosition, hide: p.islandHide, shrinkBusy: p.islandShrinkBusy !== false, breaks: !!p.islandBreaks, breakMinutes: p.islandBreakMinutes, visualizer: p.visualizer, visualizerPlace: p.visualizerPlace, visualizerLayer: p.visualizerLayer, desktop: !!p.desktopMode,
    edge: p.islandEdge, allScreens: !!p.islandAllScreens, blur: !!p.islandBlur, popups: p.islandPopups !== false, rest: p.islandRest === 'line' ? 'line' : 'strip', shots: p.islandShots !== false, phoneRemote: !!p.islandPhoneRemote, deck: p.deckAllowed !== false, tabs: Array.isArray(p.islandTabs) ? p.islandTabs : undefined, pet: ['cat', 'dog', 'bunny'].includes(p.islandPet) ? p.islandPet : 'off',
    taskbar: { on: !!p.taskbarOn, style: p.taskbarStyle === 'island' ? 'island' : 'notch', dock: p.taskbarDock !== false, autoHide: p.taskbarAutoHide !== false, hideWindows: true, start: p.taskbarStart !== false, everyScreen: p.taskbarEveryScreen !== false, ownScreen: !!p.taskbarOwnScreen, altTab: !!p.altTabOn, altTabStyle: p.altTabStyle || 'ring' },
    liveWall: { on: !!p.liveWallOn, brightness: Number(p.liveWallBrightness) || 1, battery: !!p.liveWallBattery },
    lyrics: !!p.islandLyrics, ignoreApps: String(p.islandIgnoreApps || '').split(',').map(s => s.trim()).filter(Boolean) })
    .then(pushIsland);
}

// Text typed into the island goes into one running note, newest line first,
// so quick thoughts collect in a single place instead of a pile of notes.
function addQuickNote(text){
  let note = state.notes.find(n => n.quick);
  if(!note){ note = { id: uid(), title: 'Quick notes', body: '', quick: true, updatedAt: Date.now() }; state.notes.unshift(note); }
  const stamp = new Date().toLocaleString(undefined, { day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', hour12: !use24Hour() });
  note.body = `${stamp}: ${text}` + (note.body ? '\n' + note.body : '');
  note.updatedAt = Date.now();
  Store.set('notes', state.notes); renderNotes();
}

function addQuickTask(text){
  state.tasks.unshift({ id: uid(), text, done: false, priority: 'med' });
  Store.set('tasks', state.tasks); renderTasks();
}

// Buttons pressed on the island
if(window.pcc && window.pcc.onIslandAction){
  window.pcc.onIslandAction((action) => {
    if(action.type === 'pomo-toggle') pomoToggle();
    else if(action.type === 'pomo-reset') pomoReset();
    else if(action.type === 'open' && action.page) navigate(action.page);
    else if(action.type === 'open-settings') openSettingsAt(String(action.tab || 'general'));
    else if(action.type === 'quick-note' && action.text) addQuickNote(String(action.text).slice(0, 500));
    else if(action.type === 'quick-task' && action.text) addQuickTask(String(action.text).slice(0, 200));
    else if(action.type === 'send-message') sendMessage(action.channelId, action.text, action.kind);
    else if(action.type === 'message-read') markMessageRead(action.id);
    else if(action.type === 'open-workspace') openWorkspace(action.id);
    // the layers button on the island, and the tray menu: visualiser over windows, or back on the wallpaper
    // the tray's Performance menu
    else if(action.type === 'taskbar-off') setPref('taskbarOn', false);
    else if(action.type === 'perf-mode' && ['saver', 'balanced', 'best'].includes(action.mode)) setPref('perfMode', action.mode);
    // the wave button on the island: its music look on or off
    else if(action.type === 'egg' && typeof eggFound === 'function') eggFound(action.id);
    else if(action.type === 'music-look') setPref('islandMusicLookOn', !prefs().islandMusicLookOn);
    else if(action.type === 'visualizer-layer') setPref('visualizerLayer', prefs().visualizerLayer === 'top' ? 'wallpaper' : 'top');
    pushIsland();
  });
}

// Refresh the island whenever something it shows is redrawn in the app...
hookRender('renderPomo', pushIsland);
hookRender('renderTimetable', pushIsland);
hookRender('renderInbox', pushIsland);
hookRender('updateAestheticWidget', pushIsland);
// ...and every half minute, so it rolls over at midnight and recovers if a push was missed.
setInterval(pushIsland, 30 * 1000);
