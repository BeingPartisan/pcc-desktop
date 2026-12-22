// Desktop mode board: places the cards on a 24 x 16 grid, runs edit mode (drag, resize, add,
// remove, presets, options) and talks to PCC. The widgets themselves are in widgets.js.
//
// From PCC (window.deskBridge): layout, wallpaper, state, media, cover, update, stats, perf,
// active, board, photos, usage. To PCC (chrome.webview.postMessage):
//   {ch:'board-save', data:{screen, cards}}   after every change while editing
//   {ch:'board-editing', data:{}}             the editor is on screen (PCC cancels edit mode without it)
//   {ch:'board-done'}                         Done pressed
//   {ch:'board-photos', data:{id, folder?}}   list a photo folder (no folder: ask which one)

const sample = !window.deskBridge;
let screen = { key: 'sample', name: 'This screen', w: innerWidth, h: innerHeight, primary: true }, screens = [];
let cards = [], editing = false, selected = null, wallpaper = null;
const undoStack = [];

/* ================= talking to PCC ================= */
function post(ch, data){
  if(sample){ if(ch === 'board-save') try { localStorage.setItem('pcc-desk-sample', JSON.stringify(cards)); } catch(e){} return; }
  try { window.chrome.webview.postMessage(data === undefined ? { ch } : { ch, data }); } catch(e){ console.error('post failed', ch, e); }
}
const save = () => post('board-save', { screen: screen.key, cards: cards.map(({ id, t, x, y, w, h, o }) => o && Object.keys(o).length ? { id, t, x, y, w, h, o } : { id, t, x, y, w, h }) });

/* ================= grid maths ================= */
const hit = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
const fits = (c) => c.x >= 0 && c.y >= 0 && c.x + c.w <= COLS && c.y + c.h <= ROWS;
const newId = (t) => t + '-' + Math.random().toString(36).slice(2, 8);
const copy = (list) => list.map(c => ({ ...c, o: c.o ? { ...c.o } : undefined }));
function minOf(t){ return (W[t] && W[t].min) || [2, 2]; }

// The nearest spot (by grid steps) where a card of this size fits without touching any of `placed`.
function nearestFree(c, placed){
  let best = null, bestD = Infinity;
  for(let y = 0; y + c.h <= ROWS; y++) for(let x = 0; x + c.w <= COLS; x++){
    const d = Math.abs(x - c.x) + Math.abs(y - c.y) * 1.2;
    if(d >= bestD) continue;
    const t = { ...c, x, y };
    if(!placed.some(p => hit(p, t))){ best = t; bestD = d; }
  }
  return best;
}
// Push aside: the moved card takes its spot; any card it lands on slides down, or failing that to
// the nearest free spot. null if something can't fit anywhere (the move is refused).
function resolve(list, moved){
  const placed = [moved];
  const others = list.filter(c => c.id !== moved.id).map(c => ({ ...c })).sort((a, b) => a.y - b.y || a.x - b.x);
  for(const c of others){
    if(!placed.some(p => hit(p, c))){ placed.push(c); continue; }
    let spot = null;
    for(let y = c.y + 1; y + c.h <= ROWS && !spot; y++){ const t = { ...c, y }; if(!placed.some(p => hit(p, t))) spot = t; }
    if(!spot) spot = nearestFree(c, placed);
    if(!spot) return null;
    placed.push(spot);
  }
  // keep the original order (it is the drawing order)
  return list.map(c => placed.find(p => p.id === c.id));
}
// Whatever PCC sent, made safe: known widgets, sizes inside the grid, unique ids, no overlaps.
function tidy(list){
  const out = [], ids = new Set();
  for(const raw of Array.isArray(list) ? list : []){
    if(!raw || !W[raw.t]) continue;
    const [mw, mh] = minOf(raw.t);
    const c = { id: String(raw.id || newId(raw.t)), t: raw.t,
      w: Math.max(mw, Math.min(COLS, Math.round(+raw.w) || mw)), h: Math.max(mh, Math.min(ROWS, Math.round(+raw.h) || mh)) };
    c.x = Math.max(0, Math.min(COLS - c.w, Math.round(+raw.x) || 0)); c.y = Math.max(0, Math.min(ROWS - c.h, Math.round(+raw.y) || 0));
    if(raw.o && typeof raw.o === 'object') c.o = { ...raw.o };
    if(ids.has(c.id)) c.id = newId(c.t);
    ids.add(c.id);
    const spot = out.some(p => hit(p, c)) ? nearestFree(c, out) : c;
    if(spot) out.push(spot);
  }
  return out;
}
const withIds = (list) => list.map(c => ({ ...c, id: newId(c.t), o: c.o ? { ...c.o } : undefined }));

/* ================= the board on screen ================= */
const board = $('board');
let cellW = 0, cellH = 0;
function measure(){
  const r = board.getBoundingClientRect();
  cellW = r.width / COLS; cellH = r.height / ROWS;
  // small screens shrink the type instead of dropping cards
  const ui = Math.max(.72, Math.min(1, innerWidth / 1920, innerHeight / 1080));
  document.documentElement.style.setProperty('--ui', ui.toFixed(3));
}
const GAP = () => parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--gap')) || 12;
function rectOf(c){ const g = GAP(); return { left: c.x * cellW + g / 2, top: c.y * cellH + g / 2, width: c.w * cellW - g, height: c.h * cellH - g }; }
function setRect(el, c){ const r = rectOf(c); el.style.left = r.left + 'px'; el.style.top = r.top + 'px'; el.style.width = r.width + 'px'; el.style.height = r.height + 'px'; }

function cardEl(c){ return board.querySelector(`.card[data-id="${CSS.escape(c.id)}"]`); }
function buildCard(c){
  const w = W[c.t], el = document.createElement('div');
  el.className = 'card' + (w.glass === false ? ' bare' : '');
  el.dataset.id = c.id; el.dataset.t = c.t;
  el.innerHTML = `<div class="face${w.glass === false ? '' : ' glass'}"><div class="in"></div></div>
    <button class="h-x" title="Remove" aria-label="Remove ${esc(w.name)}">${ico.x}</button>
    ${w.opts ? `<button class="h-gear" title="Options" aria-label="${esc(w.name)} options">${ico.gear}</button>` : ''}
    <div class="h-size"></div><div class="h-resize" title="Resize"></div>`;
  return el;
}
function drawCard(c){
  const el = cardEl(c); if(!el) return;
  if(W[c.t].glassOpt){   // cards where a background is a choice (Your words)
    const on = !!(c.o && c.o.bg);
    el.classList.toggle('bare', !on); el.querySelector('.face').classList.toggle('glass', on);
  }
  try { el.querySelector('.in').innerHTML = R[c.t](c); }
  catch(e){ console.error('widget failed', c.t, e); el.querySelector('.in').innerHTML = empty(say('This card tripped over something.', 'This card tripped. It’s fine. It’s fine.')); }
  sizeButtons(c, el);
  placeGlass(el);
}
function sizeButtons(c, el){
  const box = el.querySelector('.h-size'), sizes = W[c.t].sizes || [];
  box.innerHTML = sizes.map(k => `<button data-size="${k}" aria-pressed="${SZ[k][0] === c.w && SZ[k][1] === c.h}">${SIZE_NAMES[k]}</button>`).join('');
}
const SIZE_NAMES = { S: 'Small', M: 'Medium', W: 'Wide', T: 'Tall', L: 'Large', Strip: 'Strip', Hero: 'Big' };

// Make the DOM match `cards`: add, remove, move. Redraws contents only for new cards unless asked.
function renderBoard(redrawAll){
  measure();
  const keep = new Set(cards.map(c => c.id));
  board.querySelectorAll('.card').forEach(el => { if(!keep.has(el.dataset.id)) el.remove(); });
  for(const c of cards){
    let el = cardEl(c), fresh = false;
    if(!el){ el = buildCard(c); board.appendChild(el); fresh = true; }
    setRect(el, c);
    el.classList.toggle('sel', editing && selected === c.id);
    if(fresh || redrawAll) drawCard(c); else sizeButtons(c, el);
  }
  drawGridlines();
  settle();
}
function redraw(types){ for(const c of cards) if(!types || types.includes(c.t)) drawCard(c); }

function drawGridlines(){
  const g = $('gridlines');
  if(!editing){ if(g.childElementCount) g.innerHTML = ''; return; }
  const gap = GAP(); let html = '';
  for(let y = 0; y < ROWS; y += 2) for(let x = 0; x < COLS; x += 2)
    html += `<i style="left:${x * cellW + gap / 2}px;top:${y * cellH + gap / 2}px;width:${2 * cellW - gap}px;height:${2 * cellH - gap}px"></i>`;
  g.innerHTML = html;
}

/* ================= frosted glass ================= */
// Where the wallpaper picture sits on the screen, worked out the way Windows fits it, so each
// card can show the blurred part that's really behind it.
function applyWallpaper(wp){
  wallpaper = wp;
  const root = document.documentElement.style;
  if(!wp || !wp.url){ document.body.classList.add('no-wp'); root.setProperty('--wp-img', 'none'); return; }
  const img = new Image();
  img.onload = () => {
    const Wd = innerWidth, Ht = innerHeight;
    // Windows sizes "center" and "tile" in real pixels; this page works in scaled ones.
    // The picture arrives as a small copy; wp.w / wp.h are the real one's size, which is what Windows fits.
    let iw = wp.w || img.naturalWidth, ih = wp.h || img.naturalHeight, w, h;
    if(wp.fit === 'stretch'){ w = Wd; h = Ht; }
    else if(wp.fit === 'center' || wp.fit === 'tile'){ w = iw / devicePixelRatio; h = ih / devicePixelRatio; }
    else { const s = wp.fit === 'fit' ? Math.min(Wd / iw, Ht / ih) : Math.max(Wd / iw, Ht / ih); w = iw * s; h = ih * s; }
    const x = wp.fit === 'tile' ? 0 : (Wd - w) / 2, y = wp.fit === 'tile' ? 0 : (Ht - h) / 2;
    root.setProperty('--wp-img', `url("${wp.url}")`);
    root.setProperty('--wp-size', `${w}px ${h}px`);
    root.setProperty('--wp-x', `${x}px`); root.setProperty('--wp-y', `${y}px`);
    root.setProperty('--wp-repeat', wp.fit === 'tile' ? 'repeat' : 'no-repeat');
    document.body.classList.remove('no-wp');
    placeGlass();
  };
  img.onerror = () => { document.body.classList.add('no-wp'); root.setProperty('--wp-img', 'none'); };
  img.src = wp.url;
}
function placeGlass(scope){
  (scope || document).querySelectorAll('.glass').forEach(el => {
    if(el.closest('.sheet')) return;
    const r = el.getBoundingClientRect();
    el.style.setProperty('--px', r.left + 'px');
    el.style.setProperty('--py', r.top + 'px');
  });
}
// Cards glide for .3s after a change; keep the glass lined up while they move.
let settleUntil = 0, settleLoop = false;
function settle(ms = 380){
  settleUntil = Math.max(settleUntil, performance.now() + ms);
  if(settleLoop) return; settleLoop = true;
  const step = () => { placeGlass(); if(performance.now() < settleUntil) requestAnimationFrame(step); else settleLoop = false; };
  requestAnimationFrame(step);
}
addEventListener('resize', () => { if(wallpaper) applyWallpaper(wallpaper); renderBoard(); if(editing) placePop(); });

/* ================= PCC's messages ================= */
function applyLayout(l){
  // The whole screen is the board (only the taskbar is kept clear). The desktop icons sit on top of the
  // cards, so nothing is set aside for them: people place cards around their icons themselves.
  const root = document.documentElement.style, ins = l.inset || {}, EDGE = 12;
  root.setProperty('--top', ((ins.top || 0) + EDGE) + 'px');
  root.setProperty('--bottom', ((ins.bottom || 0) + EDGE) + 'px');
  root.setProperty('--left', ((ins.left || 0) + EDGE) + 'px');
  root.setProperty('--right', ((ins.right || 0) + EDGE) + 'px');
  renderBoard();
}
function applyColours(){
  const m = state && state.moon, s = document.documentElement.style, light = !!(state && state.light);
  document.body.classList.toggle('light', light || (sample && location.hash.includes('light')));
  const isLight = document.body.classList.contains('light');
  const mix = (a, b, t) => { const p = h => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16)); const [x, y] = [p(a), p(b)]; return '#' + x.map((v, i) => Math.round(v * t + y[i] * (1 - t)).toString(16).padStart(2, '0')).join(''); };
  const ok = (h) => /^#[0-9a-f]{6}$/i.test(h || '');
  const moon = m && ok(m.moon) ? m.moon : '#74D3F4', lamp = m && ok(m.lamp) ? m.lamp : '#FFB86B';
  if(isLight){
    s.setProperty('--moon', mix(moon, '#0D2635', .6)); s.setProperty('--lamp', mix(lamp, '#5A2A00', .75));
    s.setProperty('--bg', '#F7F9FB'); s.setProperty('--bg-2', '#E9EFF4');
    s.setProperty('--ink', '#15202B'); s.setProperty('--muted', '#5C6976'); s.setProperty('--faint', '#98A3AE');
    s.setProperty('--line', 'rgba(20,40,60,.08)'); s.setProperty('--line-2', 'rgba(20,40,60,.15)');
  } else {
    s.setProperty('--moon', moon); s.setProperty('--lamp', lamp);
    s.setProperty('--bg', m && ok(m.bg) ? m.bg : '#0B1220'); s.setProperty('--bg-2', m && ok(m.bg2) ? m.bg2 : '#111C2E');
    ['--ink', '--muted', '--faint', '--line', '--line-2'].forEach(k => s.removeProperty(k));
  }
}
function applyPerf(p){
  perfProfile = p;
  document.body.classList.toggle('glass-plain', p.glass === 'plain');
  document.body.classList.toggle('glass-rich', p.glass === 'rich');
  document.body.classList.toggle('calm', !p.idleAnims);
  redraw(['system', 'analog']);
}
function renderUpdate(u){
  $('p-update').hidden = !u;
  if(u) $('update-text').textContent = u.state === 'downloaded' ? say(`PCC ${u.version || ''} is ready · restart from the island or tray`, `PCC ${u.version || ''} is cooked · restart from the island or tray`)
    : u.state === 'downloading' ? say(`Downloading PCC ${u.version || ''}…`, `Downloading PCC ${u.version || ''}… hold up`) : say(`PCC ${u.version || ''} is available`, `PCC ${u.version || ''} just dropped`);
  placeGlass();
}
function applyBoard(b){
  if(!b) return;
  if(b.screen) screen = b.screen;
  screens = Array.isArray(b.screens) ? b.screens : [];
  // While editing the page owns the layout; PCC only sends it on load and when editing starts or stops.
  const list = b.cards ? tidy(b.cards) : withIds(DEFAULT);
  cards = list;
  $('scr-name').textContent = screen.name || 'This screen';
  setEdit(!!b.editing);
  renderBoard(true);
  refreshWeb(cards);
  askPhotos();
}
function applyPhotos(p){
  if(!p || !p.id) return;
  photoSets[p.id] = { folder: p.folder || '', files: Array.isArray(p.files) ? p.files : [] };
  photoIndex[p.id] = 0;
  const c = cards.find(c => c.id === p.id);
  if(c){ c.o = { ...(c.o || {}), folder: p.folder || '' }; if(editing) save(); drawCard(c); }
  if(popFor === p.id) openPop(p.id);
}
// Photo cards with a folder ask PCC for its pictures (once per folder).
function askPhotos(){
  for(const c of cards) if(c.t === 'photos' && c.o && c.o.folder && (!photoSets[c.id] || photoSets[c.id].folder !== c.o.folder)){
    photoSets[c.id] = { folder: c.o.folder, files: [] };
    post('board-photos', { id: c.id, folder: c.o.folder });
  }
}

/* ================= edit mode ================= */
function setEdit(on){
  const was = editing;
  editing = on;
  document.body.classList.toggle('edit', on);
  if(!on){ selected = null; openSheet(false); closePop(); $('menu').classList.remove('open'); }
  drawGridlines();
  board.querySelectorAll('.card').forEach(el => el.classList.toggle('sel', on && selected === el.dataset.id));
  // Tell PCC the editor really is on screen, once it has been drawn.
  if(on) requestAnimationFrame(() => requestAnimationFrame(() => { if(editing) post('board-editing', {}); }));
  if(on && !was) { $('eb-hint').textContent = say('Drag to move, pull a corner to resize.', 'Drag to move, pull a corner to resize. Go wild.', 'Drag stuff around. Pull corners. Be the architect.'); }
}
function finishEdit(){
  openSheet(false); closePop();
  if(sample){ setEdit(false); renderBoard(); return; }
  post('board-done');
}
function remember(){ undoStack.push(copy(cards)); if(undoStack.length > 30) undoStack.shift(); }
function undo(){
  const prev = undoStack.pop(); if(!prev) return toast(say('Nothing to undo.', 'Nothing to undo. You’re perfect.'));
  cards = prev; renderBoard(true); save(); renderGallery(); placePop(); toast('Undone.');
}
function commit(next, msg){
  remember(); cards = next; renderBoard(); save(); renderGallery();
  placePop();   // its card may be gone (preset, reset, undo): then it closes
  if(msg) toast(msg);
}

let toastTimer = null;
function toast(text){
  const t = $('toast'); t.textContent = text; t.classList.add('show');
  clearTimeout(toastTimer); toastTimer = setTimeout(() => t.classList.remove('show'), 2600);
}
function shake(el){ if(!el) return; el.classList.remove('shake'); void el.offsetWidth; el.classList.add('shake'); }
const noRoom = () => say('No room for that. Move something first.', 'No room. Your desktop is full, bro. Kick something out.', 'Doesn’t fit. Physics wins again.');

function select(id){
  selected = id;
  board.querySelectorAll('.card').forEach(el => el.classList.toggle('sel', el.dataset.id === id));
  if(popFor && popFor !== id) closePop();
}

// ---------- dragging and resizing ----------
let drag = null;
const ghost = document.createElement('div'); ghost.className = 'ghost'; ghost.hidden = true; ghost.innerHTML = '<span></span>';
board.appendChild(ghost);

board.addEventListener('pointerdown', (e) => {
  if(!editing || e.button !== 0) return;
  const el = e.target.closest('.card'); if(!el){ select(null); return; }
  const c = cards.find(c => c.id === el.dataset.id); if(!c) return;
  if(e.target.closest('.h-x')){ e.preventDefault(); removeCard(c.id); return; }
  if(e.target.closest('.h-gear')){ e.preventDefault(); select(c.id); openPop(c.id); return; }
  const sizeBtn = e.target.closest('.h-size button');
  if(sizeBtn){ e.preventDefault(); setSize(c.id, sizeBtn.dataset.size); return; }
  if(e.target.closest('.h-size')) return;
  select(c.id);
  const r = el.getBoundingClientRect();
  drag = { id: c.id, el, mode: e.target.closest('.h-resize') ? 'size' : 'move', sx: e.clientX, sy: e.clientY,
           start: { ...c }, ox: r.left, oy: r.top, ow: r.width, oh: r.height, preview: null, moved: false };
  el.setPointerCapture(e.pointerId);
  e.preventDefault();
});
board.addEventListener('pointermove', (e) => {
  if(!drag) return;
  const dx = e.clientX - drag.sx, dy = e.clientY - drag.sy;
  if(!drag.moved && Math.abs(dx) + Math.abs(dy) < 4) return;
  if(!drag.moved){ drag.moved = true; drag.el.classList.add('dragging'); document.body.classList.add('dragging'); closePop(); }
  const s = drag.start, b = board.getBoundingClientRect();
  let target;
  if(drag.mode === 'move'){
    drag.el.style.left = (drag.ox - b.left + dx) + 'px'; drag.el.style.top = (drag.oy - b.top + dy) + 'px';
    target = { ...s, x: Math.max(0, Math.min(COLS - s.w, s.x + Math.round(dx / cellW))), y: Math.max(0, Math.min(ROWS - s.h, s.y + Math.round(dy / cellH))) };
  } else {
    const [mw, mh] = minOf(s.t);
    drag.el.style.width = Math.max(40, drag.ow + dx) + 'px'; drag.el.style.height = Math.max(40, drag.oh + dy) + 'px';
    target = { ...s, w: Math.max(mw, Math.min(COLS - s.x, s.w + Math.round(dx / cellW))), h: Math.max(mh, Math.min(ROWS - s.y, s.h + Math.round(dy / cellH))) };
  }
  const key = `${target.x},${target.y},${target.w},${target.h}`;
  if(key !== drag.key){
    drag.key = key;
    drag.preview = resolve(cards, target);
    // show where everything else would go
    for(const c of drag.preview || cards) if(c.id !== drag.id){ const el = cardEl(c); if(el) setRect(el, c); }
    ghost.hidden = false; setRect(ghost, target);
    ghost.classList.toggle('bad', !drag.preview);
    ghost.querySelector('span').textContent = drag.preview ? `${target.w / 2} × ${target.h / 2}` : say('no room', 'nope');
  }
  placeGlass();
});
function endDrag(){
  if(!drag) return;
  const d = drag; drag = null;
  ghost.hidden = true; d.el.classList.remove('dragging'); document.body.classList.remove('dragging');
  if(!d.moved) return;
  if(d.preview){ commit(d.preview); if(d.mode === 'size') drawCard(d.preview.find(c => c.id === d.id)); }
  else { renderBoard(); shake(d.el); toast(noRoom()); }
}
board.addEventListener('pointerup', endDrag);
board.addEventListener('pointercancel', endDrag);
$('dim').addEventListener('pointerdown', () => { select(null); closePop(); $('menu').classList.remove('open'); });

function setSize(id, k){
  const c = cards.find(c => c.id === id); if(!c || !SZ[k]) return;
  const [w, h] = SZ[k];
  const t = { ...c, w, h, x: Math.min(c.x, COLS - w), y: Math.min(c.y, ROWS - h) };
  const next = resolve(cards, t);
  if(!next){ shake(cardEl(c)); return toast(noRoom()); }
  commit(next); drawCard(next.find(x => x.id === id));
}
function nudge(id, dx, dy){
  const c = cards.find(c => c.id === id); if(!c) return;
  const t = { ...c, x: c.x + dx, y: c.y + dy };
  if(!fits(t)) return shake(cardEl(c));
  const next = resolve(cards, t);
  if(!next){ shake(cardEl(c)); return toast(noRoom()); }
  commit(next);
}
function removeCard(id){
  const c = cards.find(c => c.id === id); if(!c) return;
  if(popFor === id) closePop();
  if(selected === id) selected = null;
  commit(cards.filter(x => x.id !== id), say(`Removed ${W[c.t].name}. Ctrl+Z brings it back.`, `${W[c.t].name} has left the chat. Ctrl+Z to undo.`));
}
function addCard(t, k){
  const [w, h] = SZ[k] || SZ[W[t].sizes[0]];
  const c = { id: newId(t), t, x: 0, y: 0, w, h };
  if(t === 'pets') c.o = { kind: 'cat', name: 'Biscuit' };
  const spot = nearestFree(c, cards);
  if(!spot) return toast(noRoom());
  commit([...cards, spot], say(`Added ${W[t].name}.`, `${W[t].name} joined the party.`));
  select(spot.id);
  const el = cardEl(spot); if(el) el.scrollIntoView({ block: 'nearest' });
  if(W[t].opts && (t === 'photos' || t === 'sitecheck')) openPop(spot.id);
}
function applyPreset(key){
  const p = PRESETS[key]; if(!p) return;
  $('menu').classList.remove('open');
  commit(tidy(withIds(p.cards)), say(`${p.name} is on. Ctrl+Z if you hate it.`, `${p.name} activated. Ctrl+Z if it’s a crime.`));
  renderBoard(true); askPhotos(); refreshWeb(cards);
}
function resetLayout(){
  commit(withIds(DEFAULT), say('Back to the default layout. Ctrl+Z undoes it.', 'Factory settings. Ctrl+Z if that was a misclick.'));
  renderBoard(true); refreshWeb(cards);
}

// ---------- the screen menu: presets and screens ----------
function toggleMenu(e){
  e.stopPropagation();
  const m = $('menu');
  if(m.classList.contains('open')){ m.classList.remove('open'); return; }
  const list = screens.length ? screens : [screen];
  m.innerHTML = `<div class="note">Start from a preset</div>`
    + Object.entries(PRESETS).map(([k, p]) => `<button onclick="applyPreset('${k}')"><span>${esc(p.name)}</span><small>${esc(p.note)}</small></button>`).join('')
    + `<hr><div class="note">${list.length > 1 ? say('Each screen keeps its own layout.', 'Each screen gets its own layout. Fancy.') : say('One screen found.', 'Just the one screen. Humble.')}</div>`
    + list.map(s => `<button disabled style="cursor:default"><span>${esc(s.name || 'Screen')}${s.key === screen.key ? ' (this one)' : ''}</span><small>${s.w && s.h ? `${s.w} × ${s.h}` : ''}${s.primary ? ' · main' : ''}</small></button>`).join('');
  m.classList.add('open');
}
document.addEventListener('pointerdown', (e) => { if(!e.target.closest('.screenpick')) $('menu').classList.remove('open'); });

// ---------- Add widget gallery ----------
let cat = 'all';
function openSheet(on){
  $('sheet').classList.toggle('open', on);
  document.body.classList.toggle('sheet-open', on);
  if(on){ closePop(); renderGallery(); setTimeout(() => $('q').focus(), 50); }
}
function renderGallery(){
  if(!$('sheet').classList.contains('open')) return;
  $('cats').innerHTML = CATS.map(([k, n]) => `<button aria-pressed="${k === cat}" onclick="cat='${k}';renderGallery()">${n}</button>`).join('');
  const q = $('q').value.trim().toLowerCase();
  const match = Object.entries(W).filter(([t, w]) => (cat === 'all' || w.cat === cat) && (!q || (w.name + ' ' + w.d + ' ' + t).toLowerCase().includes(q)));
  if(!match.length){ $('list').innerHTML = empty(say('Nothing matches that.', 'Nothing matches. Try “clock” or “moon”.')); return; }
  const item = ([t, w]) => {
    const n = cards.filter(c => c.t === t).length, k = w.sizes[0], [cw, ch] = SZ[k];
    return `<div class="wi"><div class="pv" data-pv="${t}" data-w="${cw}" data-h="${ch}"></div>
      <div class="meta"><div><b>${esc(w.name)}${w.isNew ? '<em>New</em>' : ''}${w.ex ? '<em class="ex">Only in PCC</em>' : ''}</b><p>${esc(w.d)}</p>
      <div class="sizes">${w.sizes.map(s => `<button onclick="addCard('${t}','${s}')">Add ${SIZE_NAMES[s].toLowerCase()}</button>`).join('')}</div></div>
      ${n ? `<span class="on">${n > 1 ? `${n} on screen` : 'on screen'}</span>` : ''}</div></div>`;
  };
  const fresh = match.filter(([, w]) => w.isNew), rest = match.filter(([, w]) => !w.isNew);
  $('list').innerHTML = (fresh.length && rest.length ? `<h3>New</h3>${fresh.map(item).join('')}<h3>The classics</h3>${rest.map(item).join('')}` : match.map(item).join(''));
  // little live previews, at the widget's first size, shrunk to fit
  $('list').querySelectorAll('.pv').forEach(pv => {
    const t = pv.dataset.pv, cw = +pv.dataset.w, ch = +pv.dataset.h, cell = 46;
    const w = cw * cell, h = ch * cell, s = Math.min(1, 370 / w, 136 / h);
    const fake = { id: 'pv-' + t, t, x: 0, y: 0, w: cw, h: ch, o: t === 'pets' ? { kind: 'cat' } : t === 'sitecheck' ? { sites: 'google.com' } : {} };
    let inner; try { inner = R[t](fake); } catch(e){ inner = ''; }
    pv.innerHTML = `<div class="card${W[t].glass === false ? ' bare' : ''}" style="width:${w}px;height:${h}px;transform:scale(${s});margin:${-(h - h * s) / 2}px ${-(w - w * s) / 2}px"><div class="face${W[t].glass === false ? '' : ' glass'}"><div class="in">${inner}</div></div></div>`;
  });
}

// ---------- a card's options ----------
let popFor = null;
const ZONES = [['Europe/London', 'London'], ['America/New_York', 'New York'], ['America/Los_Angeles', 'Los Angeles'], ['America/Toronto', 'Toronto'], ['Europe/Berlin', 'Berlin'], ['Europe/Paris', 'Paris'], ['Asia/Dubai', 'Dubai'], ['Asia/Singapore', 'Singapore'], ['Asia/Tokyo', 'Tokyo'], ['Australia/Sydney', 'Sydney'], ['Asia/Kolkata', 'India'], ['Asia/Kathmandu', 'Kathmandu'], ['Asia/Dhaka', 'Dhaka'], ['Asia/Shanghai', 'Shanghai'], ['UTC', 'UTC']];
function openPop(id){
  const c = cards.find(c => c.id === id); if(!c || !W[c.t].opts) return;
  popFor = id;
  const o = c.o || {}, p = $('pop');
  let body = '';
  if(c.t === 'world') body = `<label>City</label><select id="o-tz">${ZONES.map(([z, n]) => `<option value="${z}" ${z === (o.tz || 'Europe/London') ? 'selected' : ''}>${n}</option>`).join('')}</select>
      <label>Call it</label><input id="o-label" maxlength="24" placeholder="${esc(cityOfZone(o.tz || 'Europe/London'))}" value="${esc(o.label || '')}"><div class="hint">${say('Optional. “Champ’s place” works.', 'Optional. “Where Champ lives” works.')}</div>`;
  else if(c.t === 'pets') body = `<label>Pet</label><div class="seg" id="o-kind">${['cat', 'dog', 'bunny'].map(k => `<button aria-pressed="${(o.kind || 'cat') === k}" data-k="${k}">${k[0].toUpperCase() + k.slice(1)}</button>`).join('')}</div>
      <label>Name</label><input id="o-name" maxlength="20" placeholder="Biscuit" value="${esc(o.name || '')}">`;
  else if(c.t === 'photos'){ const set = photoSets[id]; body = `<label>Folder</label><div class="hint" style="margin:0 0 8px">${o.folder ? esc(o.folder) : say('None picked yet.', 'None yet. The card is lonely.')}${set && set.files ? ` · ${set.files.length} pictures` : ''}</div><button class="pill m" id="o-folder">${o.folder ? 'Change folder' : 'Pick a folder'}</button><div class="hint">A new picture every 8 seconds. Pictures stay on this PC.</div>`; }
  else if(c.t === 'words') body = `<label>Your words</label><textarea id="o-text" rows="2" maxlength="120" placeholder="${esc(say('stay curious', 'main character energy'))}">${esc(o.text || '')}</textarea>
      <label>Small line under it <span class="faint">(optional)</span></label><input id="o-cap" maxlength="40" placeholder="${esc(say('— Partisan', '— Partisan, probably'))}" value="${esc(o.caption || '')}">
      <label>Style</label><div class="wstyles" id="o-style">${WORD_STYLES.map(([k, n]) => `<button aria-pressed="${(WORD_STYLES.some(([x]) => x === o.style) ? o.style : 'spaced') === k}" data-k="${k}"><span class="words w-${k} sample" style="--wc:#F3F1EC;--ws:17px"><span class="wt"><span class="ln">${k === 'magazine' ? '<em>Aa</em> <span class="rest">bc</span>' : 'Aa'}</span></span></span><small>${n}</small></button>`).join('')}</div>
      <label>Colour</label><div class="wcols" id="o-colour">${WORD_COLOURS.map(([k, v]) => `<button aria-pressed="${(o.colour || 'paper') === k}" data-k="${k}" style="--sw:${v}" aria-label="${k}"></button>`).join('')}</div>
      <label>Line up</label><div class="seg" id="o-align">${['left', 'center', 'right'].map(k => `<button aria-pressed="${(o.align || 'center') === k}" data-k="${k}">${k[0].toUpperCase() + k.slice(1)}</button>`).join('')}</div>
      <label class="chk"><input type="checkbox" id="o-bg" ${o.bg ? 'checked' : ''}> Card behind it</label>`;
  else if(c.t === 'currency') body = `<label>Currencies</label><input id="o-codes" placeholder="USD, EUR, GBP" value="${esc(o.codes != null ? o.codes : 'USD, EUR, GBP, JPY, SGD')}"><div class="hint">Three-letter codes, up to six. Rates are in rupees, from the European Central Bank (updated on working days).</div>`;
  else if(c.t === 'sitecheck') body = `<label>Websites</label><textarea id="o-sites" rows="4" placeholder="google.com&#10;github.com">${esc((o.sites || '').split(/[\s,]+/).filter(Boolean).join('\n'))}</textarea><div class="hint">One per line, up to six. Checked every 2 minutes.</div>`;
  p.innerHTML = `<h4>${esc(W[c.t].name)}<button class="sh-close" style="width:26px;height:26px" onclick="closePop()" aria-label="Close">${ico.x}</button></h4>${body}
    <div class="row-b"><button class="pill" onclick="closePop()">Cancel</button><button class="pill p" onclick="savePop()">Save</button></div>`;
  p.hidden = false;
  ['#o-kind', '#o-style', '#o-colour', '#o-align'].forEach(g => p.querySelectorAll(g + ' button').forEach(b => b.onclick = () => p.querySelectorAll(g + ' button').forEach(x => x.setAttribute('aria-pressed', x === b))));
  const f = p.querySelector('#o-folder'); if(f) f.onclick = () => { if(sample) return toast('The folder picker needs PCC.'); post('board-photos', { id }); };
  placePop();
}
function placePop(){
  const p = $('pop'); if(p.hidden || !popFor) return;
  const el = cardEl({ id: popFor }); if(!el){ closePop(); return; }
  const r = el.getBoundingClientRect(), pw = p.offsetWidth, ph = p.offsetHeight;
  let x = r.right + 12, y = r.top;
  if(x + pw > innerWidth - 10) x = r.left - pw - 12;
  if(x < 10) x = Math.max(10, Math.min(innerWidth - pw - 10, r.left + (r.width - pw) / 2));
  y = Math.max(60, Math.min(innerHeight - ph - 10, y));
  p.style.left = x + 'px'; p.style.top = y + 'px';
}
function closePop(){ popFor = null; $('pop').hidden = true; }
function savePop(){
  const c = cards.find(c => c.id === popFor); if(!c) return closePop();
  const p = $('pop'), o = { ...(c.o || {}) }, v = (id) => { const el = p.querySelector('#' + id); return el ? el.value.trim() : ''; };
  if(c.t === 'world'){ o.tz = v('o-tz'); o.label = v('o-label'); if(!o.label) delete o.label; }
  if(c.t === 'pets'){ const b = p.querySelector('#o-kind [aria-pressed="true"]'); o.kind = b ? b.dataset.k : 'cat'; o.name = v('o-name'); if(!o.name) delete o.name; }
  if(c.t === 'words'){
    const pick = (g, d) => { const b = p.querySelector(g + ' [aria-pressed="true"]'); return b ? b.dataset.k : d; };
    o.text = (p.querySelector('#o-text').value || '').replace(/\r/g, '').split('\n').slice(0, 4).join('\n').slice(0, 120);
    o.caption = v('o-cap').slice(0, 40); if(!o.caption) delete o.caption;
    o.style = pick('#o-style', 'spaced'); o.colour = pick('#o-colour', 'paper'); o.align = pick('#o-align', 'center');
    o.bg = !!p.querySelector('#o-bg').checked; if(!o.bg) delete o.bg;
  }
  if(c.t === 'currency') o.codes = v('o-codes');
  if(c.t === 'sitecheck'){ o.sites = v('o-sites').split(/[\s,]+/).filter(Boolean).slice(0, 6).join(','); Web.at.sites = 0; }
  const next = cards.map(x => x.id === c.id ? { ...x, o } : x);
  closePop(); commit(next); drawCard(next.find(x => x.id === c.id));
  if(c.t === 'currency' || c.t === 'sitecheck') refreshWeb(cards);
}

// ---------- keys ----------
document.addEventListener('keydown', (e) => {
  if(!editing) return;
  const typing = e.target.closest('input, textarea, select');
  if(e.key === 'Escape'){
    if(!$('pop').hidden) closePop();
    else if($('menu').classList.contains('open')) $('menu').classList.remove('open');
    else if($('sheet').classList.contains('open')) openSheet(false);
    else finishEdit();
    return;
  }
  if(typing) return;
  if((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z'){ e.preventDefault(); undo(); return; }
  if(!selected) return;
  if(e.key === 'Delete' || e.key === 'Backspace'){ e.preventDefault(); removeCard(selected); }
  const arrows = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
  if(arrows[e.key]){ e.preventDefault(); nudge(selected, ...arrows[e.key]); }
});

/* ================= ticking ================= */
let lastMinute = new Date().getMinutes();
setInterval(() => {
  if(!active) return;
  const now = new Date(), min = now.getMinutes();
  const timer = state && state.timer && state.timer.running;
  if(min !== lastMinute){ lastMinute = min; redraw(['hero', 'analog', ...LIVE_MINUTE]); }
  else {
    if(timer) redraw(['hero']);
    if(!perfProfile || perfProfile.idleAnims) redraw(['analog']);
  }
  if(now.getSeconds() % 30 === 0) refreshWeb(cards);
  if(now.getSeconds() % 8 === 0) nextPhotos();
}, 1000);
// Photos: fade to the next one, and start loading the one after.
function nextPhotos(){
  for(const c of cards){
    if(c.t !== 'photos') continue;
    const set = photoSets[c.id], el = cardEl(c); if(!set || set.files.length < 2 || !el) continue;
    const n = set.files.length, i = ((photoIndex[c.id] || 0) + 1) % n; photoIndex[c.id] = i;
    const phs = el.querySelectorAll('.ph');
    phs.forEach((ph, k) => ph.classList.toggle('on', k === i));
    const after = phs[(i + 1) % n];
    if(after && after.dataset.bg){ after.style.backgroundImage = `url('${after.dataset.bg}')`; delete after.dataset.bg; }
  }
}

/* ================= start ================= */
if(navigator.getBattery){
  navigator.getBattery().then(b => {
    const read = () => { battery = { percent: Math.round(b.level * 100), charging: b.charging, none: b.charging && b.level === 1 && b.chargingTime === 0 }; redraw(['system']); };
    read(); ['levelchange', 'chargingchange'].forEach(e => b.addEventListener(e, read));
  }).catch(() => {});
}

if(!sample){
  const br = window.deskBridge;
  br.onLayout(applyLayout);
  br.onWallpaper(applyWallpaper);
  br.onState((s) => { state = s; applyColours(); redraw(); refreshWeb(cards); });
  br.onMedia((m) => { media = m; redraw(['music', 'record', 'visualiser', 'pets']); });
  br.onCover((c) => { cover = c || ''; redraw(['music', 'record']); });
  br.onUpdate(renderUpdate);
  br.onStats((s) => { stats = s; redraw(['system', 'pets']); });
  br.onPerf(applyPerf);
  br.onActive((on) => { active = on; document.body.classList.toggle('still', !on); if(on){ redraw(); refreshWeb(cards); } });
  if(br.onBoard) br.onBoard(applyBoard);
  if(br.onPhotos) br.onPhotos(applyPhotos);
  if(br.onUsage) br.onUsage((u) => { usage = u; redraw(['screentime', 'playtime']); });
  // until PCC says which layout this screen has, show the default one
  if(!cards.length){ cards = withIds(DEFAULT); renderBoard(true); }
} else {
  // Opened on its own (for design work): sample data. #edit starts editing, #light is light mode,
  // ?wp=<image URL> sets a wallpaper. Changes are kept in this browser's storage.
  const at = (h, m) => { const d = new Date(); d.setHours(h, m, 0, 0); return d.getTime(); };
  const inDays = (n) => { const d = new Date(); d.setDate(d.getDate() + n); return dateKey(d); };
  const wp = new URLSearchParams(location.search).get('wp');
  if(wp){ document.body.style.background = `url("${wp}") center/cover`; applyWallpaper({ url: wp, fit: 'fill' }); }
  else { document.body.style.background = 'linear-gradient(160deg,#1A2B4D,#2E3C5E 60%,#121A2C)'; applyWallpaper(null); }
  const hNow = new Date().getHours();
  state = {
    name: 'Andy', clock24: false, keepSimple: location.hash.includes('simple'), weatherCity: 'Bengaluru',
    moon: { bg: '#0B1220', bg2: '#111C2E', moon: '#74D3F4', lamp: '#FFB86B' },
    classes: [{ subject: 'Law of torts', room: 'Hall 2', start: at(hNow - 2, 0), end: at(hNow - 1, 0) }, { subject: 'Contracts II', room: 'Hall 3', start: at(hNow, 0), end: at(hNow + 1, 0) }, { subject: 'Constitutional law', room: 'Hall 1', start: at(hNow + 1, 30), end: at(hNow + 2, 30) }, { subject: 'Legal methods', room: 'Hall 4', start: at(hNow + 3, 0), end: at(hNow + 4, 0) }],
    tasks: [{ text: 'Read Carlill notes', priority: 'high' }, { text: 'Draft moot memo', priority: 'med' }, { text: 'Return library books', priority: 'low' }, { text: 'Email the mess committee', priority: 'med' }], taskCount: 7,
    deadlines: [{ title: 'Torts project', date: inDays(0) }, { title: 'Contracts quiz', date: inDays(2) }, { title: 'Moot submission', date: inDays(5) }, { title: 'Family law essay', date: inDays(12) }],
    mail: [{ subject: 'Moot court allotment', from: 'Moot Court Society', toYou: true }],
    messages: [{ from: 'Champ', text: 'are you coming to the library?', at: Date.now() - 600000 }],
    presence: [{ from: 'Godfather', state: 'focus', until: Date.now() + 3600000 }],
    countdowns: [{ title: 'End-sem exams', days: 23, soon: false }, { title: 'TheLegendaryOne\'s birthday', days: 4, soon: true }],
    quote: 'The life of the law has not been logic; it has been experience.', quoteAuthor: 'Oliver Wendell Holmes',
    attendance: { pct: 86, target: 75 }, budget: { left: 2340 }, habits: { done: 1, total: 2, streak: 12 }, unread: 1, mailCount: 1,
    weather: { city: 'Bengaluru', temp: 24, text: 'partly cloudy', code: 2, day: true },
  };
  media = { status: 'playing', title: 'Midnight City', artist: 'M83', app: 'Spotify' };
  stats = { cpu: 21, memory: 58, battery: { percent: 76, charging: true }, down: 5200000, up: 400000 };
  usage = { today: { total: 5.2 * 36e5, yesterday: 4.6 * 36e5, apps: [{ name: 'Chrome', ms: 2.1 * 36e5 }, { name: 'PCC', ms: 1.2 * 36e5 }, { name: 'Code', ms: 0.9 * 36e5 }] },
            week: { total: 9.5 * 36e5, games: [{ name: 'Valorant', ms: 5.1 * 36e5 }, { name: 'Minecraft', ms: 3.2 * 36e5 }, { name: 'Rocket League', ms: 1.2 * 36e5 }] } };
  applyColours();
  applyLayout({ inset: { top: 0, left: 0, right: 0, bottom: 48 }, icons: 'left' });
  let saved = null; try { saved = JSON.parse(localStorage.getItem('pcc-desk-sample') || 'null'); } catch(e){}
  applyBoard({ screen: { key: 'sample', name: 'This screen', w: screen.w, h: screen.h, primary: true },
               screens: [{ key: 'sample', name: 'This screen', w: 1920, h: 1080, primary: true }, { key: 'side', name: 'Side screen', w: 1366, h: 768 }],
               cards: saved, editing: location.hash.includes('edit') });
}
