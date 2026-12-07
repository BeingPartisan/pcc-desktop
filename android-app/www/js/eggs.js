/* ---------- PCC for Android: little surprises ---------- */
// A few hidden moments, found by doing something, like on the computer
// (renderer/js/eggs.js). Nothing in PCC points to them; the full list, with how
// to set each one off, is only on the developer's own phone (More › Developer,
// shown once it has synced with his PC, which says so in its sync messages).

const EGGS = [
  { id: 'credits', name: 'The credits', how: 'More › About: tap the Partisan logo 7 times quickly.', does: 'A credits screen rolls up to the Avengers theme (from 1:05), with confetti. Tap to close.' },
  { id: 'thala', name: 'No. 7', how: 'More › About: tap the yellow 7 seven times quickly.', does: 'A cyclist in a No. 7 jersey (Dhoni) rides around the screen to Bole Jo Koyal. Tap to close.' },
  { id: 'champ', name: 'You’re the Champ now', how: 'More › About: tap the version number 7 times.', does: 'Confetti, a buzz, and “You’re the Champ now”. Your name gets a crown for the day.' },
  { id: 'konami', name: 'Konami code (swipes)', how: 'Anywhere: swipe up, up, down, down, left, right, left, right, then tap twice.', does: 'PCC’s colour cycles through a rainbow for a minute, with confetti.' },
  { id: 'partisan', name: 'Partisan mode', how: 'Tasks: add a task called “partisan”. The same again turns it off.', does: 'PCC turns Partisan red until you turn it off (no task is added).' },
  { id: 'wish', name: '11:11', how: 'Have PCC open at 11:11, morning or night.', does: '“Make a wish” and a little sparkle, once each time.' },
  { id: 'countdown', name: 'The big day', how: 'Open PCC on the day one of your countdowns reaches zero.', does: 'Confetti and a little message for the day, once per countdown.' },
  { id: 'century', name: 'A hundred done', how: 'Tick off your 100th task on this phone.', does: 'Confetti, and a trophy in More › About from then on.' },
];

function eggFound(id){
  const found = Store.get('__eggs', {});
  if(!found[id]){ found[id] = Date.now(); Store.set('__eggs', found); }
  try { renderEggsMore(); } catch(e){}   // the Developer list shows it as found straight away
}
function eggBuzz(){ try { window.Capacitor.Plugins.Haptics.impact({ style: 'HEAVY' }); } catch(e){} }

/* ----- Colour: Partisan red, and the rainbow ----- */
let eggAccent = null;   // wins over the chosen colour while set
const eggOwnAccent = currentAccent;
currentAccent = function(){ return eggAccent || (Store.get('__partisanMode', false) ? '#E63946' : eggOwnAccent()); };

// Tasks › Add "partisan": the switch, instead of a task. True if it was taken.
function eggTaskText(text){
  if(text.trim().toLowerCase() !== 'partisan') return false;
  const on = !Store.get('__partisanMode', false);
  Store.set('__partisanMode', on);
  if(on){ eggFound('partisan'); PCCConfetti.burst(); eggBuzz(); toast('Partisan mode on. Welcome back, boss.'); }
  else toast('Partisan mode off');
  render(true);
  return true;
}

/* ----- The Konami code, in swipes ----- */
const KONAMI = ['up', 'up', 'down', 'down', 'left', 'right', 'left', 'right', 'tap', 'tap'];
let konamiAt = 0, touchStart = null, rainbowTimer = null;
document.addEventListener('touchstart', (e) => { const t = e.touches[0]; touchStart = { x: t.clientX, y: t.clientY, at: Date.now() }; }, { passive: true });
document.addEventListener('touchend', (e) => {
  if(!touchStart) return;
  const t = e.changedTouches[0], dx = t.clientX - touchStart.x, dy = t.clientY - touchStart.y;
  const quick = Date.now() - touchStart.at < 700;
  touchStart = null;
  let move = null;
  if(Math.abs(dx) < 12 && Math.abs(dy) < 12) move = 'tap';
  else if(quick && Math.max(Math.abs(dx), Math.abs(dy)) > 50) move = Math.abs(dx) > Math.abs(dy) ? (dx > 0 ? 'right' : 'left') : (dy > 0 ? 'down' : 'up');
  if(!move) return;
  konamiAt = move === KONAMI[konamiAt] ? konamiAt + 1 : move === KONAMI[0] ? 1 : 0;
  if(konamiAt < KONAMI.length) return;
  konamiAt = 0;
  eggFound('konami');
  PCCConfetti.burst(); eggBuzz();
  clearInterval(rainbowTimer);
  const started = Date.now();
  rainbowTimer = setInterval(() => {
    const ms = Date.now() - started;
    if(ms > 60000){ clearInterval(rainbowTimer); eggAccent = null; applyLook(); return; }
    const h = (ms / 30) % 360, s = 0.85, l = 0.65;
    const f = (n) => { const k = (n + h / 30) % 12; return l - s * Math.min(l, 1 - l) * Math.max(-1, Math.min(k - 3, 9 - k, 1)); };
    eggAccent = '#' + [f(0), f(8), f(4)].map(x => Math.round(x * 255).toString(16).padStart(2, '0')).join('');
    applyLook();
  }, 120);
}, { passive: true });

/* ----- More › About: the logo (credits) and the version (Champ) ----- */
let logoTaps = [], versionTaps = [], sevenTaps = [];
document.addEventListener('click', (e) => {
  const now = Date.now();
  if(e.target.closest('.jersey-7')){
    sevenTaps = sevenTaps.filter(t => now - t < 4000).concat(now);
    if(sevenTaps.length >= 7){
      sevenTaps = [];
      eggFound('thala'); eggBuzz();
      rideThala({ photo: 'img/dhoni-ride.png', song: 'sounds/bole_jo_koyal.mp3', volume: eggVolume(), hint: 'Tap anywhere to close' });
    }
  } else if(e.target.closest('.about img')){
    logoTaps = logoTaps.filter(t => now - t < 2500).concat(now);
    if(logoTaps.length >= 7){ logoTaps = []; showCredits(); }
  } else if(e.target.closest('#app-version')){
    versionTaps = versionTaps.filter(t => now - t < 3000).concat(now);
    if(versionTaps.length >= 7){
      versionTaps = [];
      eggFound('champ'); Store.set('__champDay', todayStr());
      PCCConfetti.burst({ count: 180 }); eggBuzz();
      toast('You’re the Champ now');
      render(true);
    }
  }
});
const champToday = () => Store.get('__champDay', '') === todayStr();

// Eggs play at the Sounds and actions volume (loud enough to be heard if that's very low).
function eggVolume(){ const s = Store.get('__sounds', null) || {}; return Math.max(0.35, Math.min(1, (s.volume ?? 70) / 100)); }

// A song for an egg, from a point in it, faded out when the egg ends.
function eggSong(src, from = 0){
  const a = new Audio(src);
  a.volume = eggVolume();
  a.addEventListener('loadedmetadata', () => { try { a.currentTime = from; } catch(e){} a.play().catch(() => {}); }, { once: true });
  a.load();
  return { stop(){ const v0 = a.volume, t0 = Date.now();
    const fade = setInterval(() => { const p = (Date.now() - t0) / 900; if(p >= 1){ clearInterval(fade); a.pause(); } else a.volume = v0 * (1 - p); }, 40); } };
}

function showCredits(){
  if(document.getElementById('credits-overlay')) return;
  eggFound('credits');
  const el = document.createElement('div');
  el.id = 'credits-overlay';
  el.innerHTML = `<div class="roll">
      <img src="img/partisan.png" alt="" />
      <h1>Personal Command Center</h1>
      <div class="dim">${appVersion ? 'PCC for Android ' + esc(appVersion) : ''}</div>
      <div class="role">Made by</div><div class="name">Partisan</div>
      <div class="role">Built with</div><div class="name">Champ</div>
      <div class="role">Ideas and bug reports</div><div class="name">Every friend who said “it would be cool if…”</div>
      <div class="role">From</div><div class="name">Partisan's workshop, with Champ</div>
    </div><div class="hint">Tap anywhere to close</div>`;
  const music = eggSong('sounds/avengers.mp3', 65);   // the big part of the theme
  let done = false;
  const close = () => { if(done) return; done = true; music.stop(); el.remove(); };
  el.addEventListener('click', close);
  document.body.appendChild(el);
  setTimeout(() => PCCConfetti.burst({ count: 200 }), 300);
  setTimeout(close, 17000);
}

/* ----- 11:11, countdowns, a hundred tasks ----- */
function eggTick(){
  if(document.visibilityState !== 'visible') return;
  const d = new Date();
  if(d.getHours() % 12 === 11 && d.getMinutes() === 11){
    const key = todayStr() + '@' + d.getHours();
    if(Store.get('__eggWish', '') !== key){
      Store.set('__eggWish', key);
      eggFound('wish');
      PCCConfetti.burst({ count: 60, colors: ['#FFF4C2', '#F4B860', '#FFFFFF'] });
      toast('11:11. Make a wish.');
    }
  }
  const seen = Store.get('__eggDays', {});
  for(const c of visibleCountdowns()){
    const key = c.id + '@' + todayStr();
    if(c.days !== 0 || seen[key]) continue;
    seen[key] = 1; Store.set('__eggDays', seen);
    eggFound('countdown');
    PCCConfetti.burst(); eggBuzz();
    toast(`Today's the day: ${c.title}`);
    break;   // one at a time
  }
}
setTimeout(eggTick, 4000);
setInterval(eggTick, 20000);
document.addEventListener('visibilitychange', () => setTimeout(eggTick, 1500));

function eggTaskDone(){
  let count = Store.get('__eggTasksDone', null);
  if(count === null) count = data.tasks.filter(t => t.done).length - 1;   // start from what's already done
  count++;
  Store.set('__eggTasksDone', count);
  if(count !== 100) return;
  eggFound('century');
  PCCConfetti.burst({ count: 200 }); eggBuzz();
  toast('That\'s 100 tasks done. There\'s a trophy for you in More › About.');
}

/* ----- More: the trophy, and the Developer list (only on the developer's phone) ----- */
function renderEggsMore(){
  const about = document.querySelector('.about');
  const trophy = document.getElementById('egg-trophy');
  if(about && !trophy && Store.get('__eggs', {}).century) about.insertAdjacentHTML('afterend', '<div class="egg-trophy" id="egg-trophy"><svg viewBox="0 0 24 24"><path d="M8 21h8M12 17v4M7 4h10v5a5 5 0 0 1-10 0z"/><path d="M17 5h3v2a3 3 0 0 1-3 3M7 5H4v2a3 3 0 0 0 3 3"/></svg>100 tasks done</div>');
  const dev = document.getElementById('dev-eggs');
  if(!dev) return;
  const isDev = !!Store.get('__devDevice', false);
  dev.hidden = !isDev;
  document.getElementById('dev-head').hidden = !isDev;
  if(!isDev) return;
  const found = Store.get('__eggs', {});
  dev.innerHTML = EGGS.map(e => `<div class="dev-egg"><div><b>${esc(e.name)}</b><div class="how">${esc(e.how)}</div><div class="how">${esc(e.does)}</div></div>
    <span class="state ${found[e.id] ? 'found' : ''}">${found[e.id] ? 'Found ' + new Date(found[e.id]).toLocaleDateString() : 'Not yet'}</span></div>`).join('')
    + '<div class="note">Only on your phone (it syncs with your PC). Nobody else sees this list.</div>';
}
