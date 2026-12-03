/* ---------- Navigation (icon rail, pages and their tabs) ---------- */
// Six pages on the rail; most have tabs at the top. A tab shows one of the
// app's views (the .page elements in index.html, named by data-page) and,
// where a view holds several cards, only the cards that belong to that tab.
// So the views and every card in them work exactly as they always did.
//
// Older links all over PCC still say navigate('study'), navigate('money')...:
// OLD_VIEWS sends those to the page and tab where that thing lives now.

const PAGES = {
  today: 'Today',
  inbox: 'Inbox',
  planner: 'Planner',
  uni: 'Uni',
  life: 'Life',
  launch: 'Launch',
};
const LOCKED_PAGES = ['today', 'inbox', 'uni'];   // always on the rail

// Each page's tabs: the view it shows, and which of its cards (all, if none are listed).
const PAGE_TABS = {
  today:   [{ id: 'today', name: 'Today', view: 'today' }],
  inbox:   [{ id: 'mail', name: 'Mail', view: 'inbox' },
            { id: 'chats', name: 'Chats', view: 'messages' }],
  planner: [{ id: 'tasks', name: 'Tasks', view: 'focus' },
            { id: 'notes', name: 'Notes', view: 'study', cards: ['card-notes'] },
            { id: 'flashcards', name: 'Flashcards', view: 'study', cards: ['card-flashcards'] }],
  uni:     [{ id: 'timetable', name: 'Timetable', view: 'study', cards: ['card-timetable'] },
            { id: 'attendance', name: 'Attendance', view: 'academics', cards: ['card-attendance'] },
            { id: 'results', name: 'Results', view: 'academics', cards: ['card-results'] },
            { id: 'evaluation', name: 'Evaluation', view: 'academics', cards: ['card-evaluation'] }],
  life:    [{ id: 'money', name: 'Money', view: 'money' },
            { id: 'habits', name: 'Habits', view: 'life', cards: ['card-habits'] },
            { id: 'countdowns', name: 'Countdowns', view: 'life', cards: ['card-countdowns'] },
            { id: 'weather', name: 'Weather', view: 'life', cards: ['card-weather', 'aesthetic-widget'] }],
  launch:  [{ id: 'apps', name: 'Apps', view: 'launch', cards: ['card-links', 'card-workspaces'] },
            { id: 'games', name: 'Games', view: 'launch', cards: ['card-games'] },
            { id: 'pc', name: 'This PC', view: 'system' }],
};
// The old page names -> [page, tab] now.
const OLD_VIEWS = { messages: ['inbox', 'chats'], focus: ['planner', 'tasks'], study: ['uni', 'timetable'], academics: ['uni', 'attendance'],
                    money: ['life', 'money'], system: ['launch', 'pc'] };

// The pages currently on the rail, in rail order. Settings > Pages and cards can
// hide and reorder them (see applyRailLayout in appearance.js).
let PAGE_ORDER = Object.keys(PAGES);

let currentSection = 'today';    // the page on the rail
let currentTab = 'today';
let currentPage = 'today';       // the view showing (old page name; chats.js and vitals.js check it)
const pagesVisited = { today: true };

const hiddenTabs = () => (typeof prefs === 'function' && prefs().hiddenTabs) || [];
// Is this page (and tab) switched on? Hidden ones vanish everywhere: Today, the island, Desktop mode, Ctrl+K.
function shown(page, tab){
  const p = (typeof prefs === 'function' && prefs().pages || []).find(x => x.id === page);
  return (!p || p.visible !== false) && (!tab || !hiddenTabs().includes(page + '/' + tab));
}
function visibleTabs(page){
  const tabs = PAGE_TABS[page] || [];
  const shown = tabs.filter(t => !hiddenTabs().includes(page + '/' + t.id));
  return shown.length ? shown : tabs.slice(0, 1);
}

function navigate(page, tab){
  if(OLD_VIEWS[page] && !tab) [page, tab] = OLD_VIEWS[page];
  if(!PAGES[page]) return;
  if(!PAGE_ORDER.includes(page)){ page = 'today'; tab = null; }   // hidden pages fall back to Today
  const tabs = visibleTabs(page);
  if(!tab || !tabs.some(t => t.id === tab)){
    const last = Store.get('__lastTabs', {})[page];
    tab = prefs().rememberTab && tabs.some(t => t.id === last) ? last : tabs[0].id;
  }
  const t = tabs.find(x => x.id === tab);
  currentSection = page; currentTab = tab; currentPage = t.view;
  const lastTabs = Store.get('__lastTabs', {}); lastTabs[page] = tab; Store.set('__lastTabs', lastTabs);
  const firstVisit = !pagesVisited[t.view];
  pagesVisited[t.view] = true;

  document.querySelectorAll('.page').forEach(el => {
    const on = el.dataset.page === t.view;
    el.classList.toggle('active', on);
    if(!on) return;
    // Only this tab's cards, if the view is shared between tabs.
    el.classList.toggle('tab-subset', !!t.cards);
    el.querySelectorAll(':scope > main > [id]').forEach(card => card.classList.toggle('tab-hidden', !!t.cards && !t.cards.includes(card.id)));
  });
  document.querySelectorAll('.rail-btn[data-page]').forEach(btn => {
    const on = btn.dataset.page === page;
    btn.classList.toggle('active', on);
    if(on) btn.setAttribute('aria-current', 'page'); else btn.removeAttribute('aria-current');
  });
  document.getElementById('page-title').textContent = PAGES[page];
  renderPageTabs();
  document.querySelector('.scroll-area').scrollTop = 0;

  // Expensive work is deferred until its view is actually opened.
  if(t.view === 'launch' && firstVisit) loadGames(false);
  if(t.view === 'system') loadSystemVitals();
  if(t.view === 'messages') refreshChats(true);
}

// The tabs in the top bar, with an unread count on Chats.
function renderPageTabs(){
  const el = document.getElementById('page-tabs');
  if(!el) return;
  const tabs = visibleTabs(currentSection);
  if(tabs.length < 2){ el.innerHTML = ''; return; }
  const unread = (typeof msg !== 'undefined' && msg.unread) ? msg.unread.filter(m => !m.broadcast).length : 0;
  el.innerHTML = tabs.map(t => `<button class="${t.id === currentTab ? 'active' : ''}" onclick="navigate('${currentSection}', '${t.id}')">${esc(t.name)}${t.id === 'chats' && unread ? `<span class="tab-badge">${unread > 9 ? '9+' : unread}</span>` : ''}</button>`).join('');
}

// Ctrl+1 … Ctrl+6 jump straight to a page.
document.addEventListener('keydown', e => {
  if(!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey) return;
  const n = Number(e.key);
  if(n >= 1 && n <= PAGE_ORDER.length){
    e.preventDefault();
    navigate(PAGE_ORDER[n - 1]);
  }
});
