/* ---------- PCC for Android: Sounds and actions ---------- */
// The same idea as on the computer (renderer/js/sounds.js): rules like "when the
// charger is plugged in, play Power up" or "when all tasks are done, play Level
// up with confetti". Set up in More › Sounds and actions; kept on this phone.
//
// Store '__sounds': { on, volume, quiet, rules: [{ id, trigger, sound, fileName?, filePath?, confetti?, notify?, on }] }
//   sound: a built-in sound's id (www/sounds/<id>.wav, made by scripts/render-sounds.js),
//          'file:<id>' for an audio file of your own (saved by the Sounds plugin), or '' for none.
//
// The charger and battery rules run natively (PowerService.java), so they work
// with PCC closed; the rest run here when something happens (soundEvent).

const SOUND_TRIGGERS = [
  { id: 'charger-in', name: 'Charger plugged in' },
  { id: 'charger-out', name: 'Charger unplugged' },
  { id: 'battery-low', name: 'Battery below 20%' },
  { id: 'battery-full', name: 'Battery full' },
  { id: 'task-done', name: 'A task is done' },
  { id: 'all-tasks-done', name: 'All tasks are done' },
  { id: 'deadline-done', name: 'A deadline is ticked off' },
  { id: 'message', name: 'A new message (PCC open)' },
  { id: 'class-soon', name: 'A class starts in 5 minutes' },
  { id: 'day-start', name: 'PCC opens for the first time today' },
];
const POWER_TRIGGERS = ['charger-in', 'charger-out', 'battery-low', 'battery-full'];
const SOUND_NAMES = { chime: 'Chime', pop: 'Pop', power: 'Power up', level: 'Level up', tada: 'Tada', whoosh: 'Whoosh', uhoh: 'Uh-oh' };
const SOUND_DEFAULTS = {
  on: true, volume: 70, quiet: true,
  rules: [
    { id: 'r2', trigger: 'all-tasks-done', sound: 'level', confetti: true, on: true },
    { id: 'r3', trigger: 'deadline-done', sound: 'pop', on: true },
    { id: 'r4', trigger: 'charger-in', sound: 'power', on: false },
    { id: 'r5', trigger: 'battery-low', sound: 'uhoh', notify: true, on: false },
  ],
};
const soundSettings = () => Store.get('__sounds', null) || JSON.parse(JSON.stringify(SOUND_DEFAULTS));
const soundsPlugin = () => window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Sounds;

function saveSounds(s){
  Store.set('__sounds', s);
  const p = soundsPlugin();
  if(p) p.configure({ on: !!s.on, volume: s.volume, quiet: !!s.quiet, rules: s.rules }).catch(() => {});
  if(typeof page !== 'undefined' && page === 'more') renderSoundsCard();
}

/* ----- Playing ----- */
function soundUrl(rule){
  if(!rule.sound) return null;
  if(rule.sound.startsWith('file:')) return rule.filePath && window.Capacitor && window.Capacitor.convertFileSrc ? window.Capacitor.convertFileSrc('file://' + rule.filePath) : null;
  return SOUND_NAMES[rule.sound] ? `sounds/${rule.sound}.wav` : null;
}
function playRuleSound(rule, volume){
  const url = soundUrl(rule);
  if(!url) return;
  try { const a = new Audio(url); a.volume = Math.max(0, Math.min(1, volume / 100)); a.play().catch(() => {}); } catch(e){}
}
function inQuietHours(s){ if(!s.quiet) return false; const h = new Date().getHours(); return h >= 23 || h < 7; }

/* ----- When something happens ----- */
function soundEvent(trigger, detail){
  if(POWER_TRIGGERS.includes(trigger)) return;   // PowerService does these
  const s = soundSettings();
  if(!s.on) return;
  for(const rule of s.rules){
    if(!rule.on || rule.trigger !== trigger) continue;
    if(!inQuietHours(s)) playRuleSound(rule, s.volume);
    if(rule.confetti && document.visibilityState === 'visible') PCCConfetti.burst();
    if(rule.notify && soundsPlugin()) soundsPlugin().alert({ text: detail || triggerName(trigger) }).catch(() => {});
  }
}
// Whether a rule would make a sound for this trigger (a surprise uses its own sound only if not).
function soundRuleFor(trigger){ const s = soundSettings(); return s.on && s.rules.some(r => r.on && r.trigger === trigger && r.sound); }
const triggerName = (id) => (SOUND_TRIGGERS.find(t => t.id === id) || {}).name || id;

// A charger/battery rule just ran natively: the confetti, if PCC is on screen.
(function listenPower(){
  const p = soundsPlugin();
  if(!p || !p.addListener) return;
  p.addListener('power', (e) => { if(e && e.confetti && document.visibilityState === 'visible') PCCConfetti.burst(); });
  saveSounds(soundSettings());   // the service matches the rules (and starts again after an update)
})();

// A class in five minutes, and the first open of the day.
const soundClassesSaid = new Set();
setInterval(() => {
  const now = Date.now();
  for(const c of classesOn(todayStr())){
    const key = c.start + c.subject;
    if(c.start - now > 0 && c.start - now <= 5 * 60000 && !soundClassesSaid.has(key)){ soundClassesSaid.add(key); soundEvent('class-soon', `${c.subject} starts in 5 minutes`); }
  }
}, 30000);
setTimeout(() => {
  const today = todayStr();
  if(Store.get('__soundsLastDay', '') !== today){ Store.set('__soundsLastDay', today); soundEvent('day-start', 'Good to see you'); }
}, 3000);

/* ----- More › Sounds and actions ----- */
function setSounds(key, value){ const s = soundSettings(); s[key] = value; saveSounds(s); }
function addSoundRule(){ const s = soundSettings(); s.rules.push({ id: 'r' + uid(), trigger: 'task-done', sound: 'pop', on: true }); saveSounds(s); }
function removeSoundRule(id){
  const s = soundSettings();
  const r = s.rules.find(x => x.id === id);
  if(r && r.filePath && soundsPlugin()) soundsPlugin().removeFile({ path: r.filePath }).catch(() => {});
  s.rules = s.rules.filter(x => x.id !== id); saveSounds(s);
}
function setSoundRule(id, key, value){ const s = soundSettings(); const r = s.rules.find(x => x.id === id); if(r){ r[key] = value; saveSounds(s); } }
function setRuleSound(id, value){
  const s = soundSettings(); const r = s.rules.find(x => x.id === id); if(!r) return;
  if(value === 'pick'){ pickSoundFor = id; document.getElementById('sound-file').click(); renderSoundsCard(); return; }
  if(value === r.sound) return;
  if(r.filePath && soundsPlugin()) soundsPlugin().removeFile({ path: r.filePath }).catch(() => {});
  r.sound = value; delete r.fileName; delete r.filePath;
  saveSounds(s); playRuleSound(r, s.volume);
}
let pickSoundFor = null;
async function soundFilePicked(input){
  const file = input.files && input.files[0];
  input.value = '';
  if(!file || !pickSoundFor) return;
  if(file.size > 3 * 1024 * 1024){ toast(sayAny('That file is over 3 MB. Pick a shorter one.', 'That file is over 3 MB. It’s a sound, not a whole album, bro.')); return; }
  const p = soundsPlugin();
  if(!p){ toast('Your own sounds work in the installed app'); return; }
  const b64 = await new Promise((res, rej) => { const fr = new FileReader(); fr.onload = () => res(String(fr.result).split(',')[1] || ''); fr.onerror = rej; fr.readAsDataURL(file); });
  try {
    const saved = await p.saveFile({ name: file.name, data: b64 });
    const s = soundSettings(); const r = s.rules.find(x => x.id === pickSoundFor); if(!r) return;
    if(r.filePath) p.removeFile({ path: r.filePath }).catch(() => {});
    r.sound = 'file:' + saved.id; r.filePath = saved.path; r.fileName = file.name;
    saveSounds(s); playRuleSound(r, s.volume);
  } catch(e){ toast(sayAny('Could not add that file', 'That file refused to join the party. Try another.')); }
}
function previewSoundRule(id){
  const s = soundSettings(); const r = s.rules.find(x => x.id === id); if(!r) return;
  playRuleSound(r, s.volume);
  if(r.confetti) PCCConfetti.burst();
}

function renderSoundsCard(){
  const el = document.getElementById('sounds-card');
  if(!el) return;
  const s = soundSettings();
  const toggle = (on, action, label) => `<button class="toggle ${on ? 'on' : ''}" aria-label="${label}" onclick="${action}"><i></i></button>`;
  const options = (rule) => [
    ...Object.entries(SOUND_NAMES).map(([id, name]) => `<option value="${id}" ${rule.sound === id ? 'selected' : ''}>${name}</option>`),
    rule.sound.startsWith('file:') ? `<option value="${esc(rule.sound)}" selected>${esc(rule.fileName || 'Your file')}</option>` : '',
    '<option value="pick">Your own file…</option>',
    `<option value="" ${!rule.sound ? 'selected' : ''}>No sound</option>`,
  ].join('');
  const chip = (rule, key, label) => `<button class="chip ${rule[key] ? 'on' : ''}" onclick="setSoundRule('${rule.id}', '${key}', ${!rule[key]})">${label}</button>`;
  const rules = s.rules.map(rule => `<div class="sound-rule ${rule.on ? '' : 'off'}">
      <div class="sound-line"><span class="muted">When</span><select onchange="setSoundRule('${rule.id}', 'trigger', this.value)">${SOUND_TRIGGERS.map(t => `<option value="${t.id}" ${rule.trigger === t.id ? 'selected' : ''}>${t.name}</option>`).join('')}</select></div>
      <div class="sound-line"><span class="muted">play</span><select onchange="setRuleSound('${rule.id}', this.value)">${options(rule)}</select></div>
      <div class="sound-line">${chip(rule, 'confetti', 'Confetti')}${chip(rule, 'notify', 'Notify me')}<span style="flex:1"></span>
        <button class="btn icon" onclick="previewSoundRule('${rule.id}')" aria-label="Try it">▶</button>${toggle(rule.on, `setSoundRule('${rule.id}', 'on', ${!rule.on})`, 'Rule on')}<button class="btn icon danger" onclick="removeSoundRule('${rule.id}')" aria-label="Remove rule">×</button></div>
    </div>`).join('') || `<div class="empty">${say('No rules yet. Add one below.', 'No rules yet. Dead silence. Add one below and make some noise.')}</div>`;
  const watching = s.on && s.rules.some(r => r.on && POWER_TRIGGERS.includes(r.trigger));
  el.innerHTML = `<div class="switch-row"><div><b>Sounds and actions</b><div class="note">${say('PCC reacts when things happen.', 'PCC reacts when things happen. Make some noise.')}</div></div>${toggle(s.on, `setSounds('on', ${!s.on})`, 'Sounds and actions')}</div>
    ${s.on ? `<label>Volume <span class="muted">${s.volume}%</span><input type="range" min="0" max="100" step="5" value="${s.volume}" onchange="setSounds('volume', Number(this.value))" /></label>
    <div class="switch-row"><div><b>Quiet hours</b><div class="note">No sounds from 11 PM to 7 AM.</div></div>${toggle(s.quiet, `setSounds('quiet', ${!s.quiet})`, 'Quiet hours')}</div>
    ${rules}
    <button class="btn" onclick="addSoundRule()">Add a rule</button>
    ${watching ? '<div class="note">Charger and battery rules work with PCC closed. Android needs a small silent notification for that (“Listening for your charger”); it goes away when no rule uses the charger or battery.</div>' : ''}` : ''}`;
}
