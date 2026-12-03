/* ---------- PCC for Android: PCC's voice ---------- */
// The same voice as PCC on the computer (renderer/js/voice.js): a friend who's
// cheeky, a bit sarcastic, quick to roast you when you slack and to hype you up
// when you deliver. "Keep it simple" (More › Look) swaps all of it for plain words.
//
//   say(plain, ...funny)    the plain line, or one of the funny ones; the pick stays
//                           the same for the day so a page doesn't change its joke
//                           every time it redraws.
//   sayAny(plain, ...funny) a fresh pick each time (for toasts).
//
// House rules: the information comes first, the joke second. No real swearing
// ("bish", "bro", "yaar" are fine). Roast the situation, never the person.
// Failing grades, privacy, sync and deleting things stay plain.

const keepSimple = () => !!Store.get('__keepSimple', false);
function setKeepSimple(on){ Store.set('__keepSimple', !!on); render(true); }

function voiceHash(text){
  let h = 2166136261;
  for(let i = 0; i < text.length; i++){ h ^= text.charCodeAt(i); h = Math.imul(h, 16777619); }
  return h >>> 0;
}
function say(plain, ...funny){
  if(keepSimple() || !funny.length) return plain;
  return funny[voiceHash(plain + '|' + funny[0] + '|' + todayStr()) % funny.length];
}
function sayAny(plain, ...funny){
  if(keepSimple() || !funny.length) return plain;
  return funny[Math.floor(Math.random() * funny.length)];
}

// Fixed text in index.html: <b data-fun="Cheeky">Plain</b>, placeholder / data-fun-placeholder.
function applyVoice(root = document){
  const simple = keepSimple();
  root.querySelectorAll('[data-fun]').forEach(el => {
    if(el.dataset.plain === undefined) el.dataset.plain = el.innerHTML;
    el.innerHTML = simple ? el.dataset.plain : el.dataset.fun;
  });
  root.querySelectorAll('[data-fun-placeholder]').forEach(el => {
    if(el.dataset.plainPlaceholder === undefined) el.dataset.plainPlaceholder = el.getAttribute('placeholder') || '';
    el.setAttribute('placeholder', simple ? el.dataset.plainPlaceholder : el.dataset.funPlaceholder);
  });
}

/* ----- The greeting and the line under the date ----- */
function greetingLead(hour){
  if(hour < 5) return say('Still up', 'Go to sleep', 'Bro, it\'s late', 'Still awake', 'Night owl mode');
  if(hour < 12) return say('Good morning', 'Rise and grind', 'Wakey wakey', 'Morning', 'Top of the morning');
  if(hour < 17) return say('Good afternoon', 'Post-lunch slump', 'Yo', 'Afternoon', 'Sup');
  if(hour < 21) return say('Good evening', 'Evening', 'Wassup', 'Look who\'s back', 'Good evening');
  return say('Good night', 'Almost bedtime', 'Night night', 'Late again', 'Wrapping up');
}

function heroQuip(){
  const deadlines = openDeadlines();
  const overdue = deadlines.filter(d => daysAway(d.date) < 0).length;
  const dueToday = deadlines.filter(d => daysAway(d.date) === 0).length;
  const dueSoon = deadlines.filter(d => { const n = daysAway(d.date); return n > 0 && n <= 7; }).length;
  const open = data.tasks.filter(t => !t.done).length;
  const att = (Store.get('campus', null) || {}).attendance;
  const lowAttendance = att && att.total && att.percentage < 75 ? Math.round(att.percentage) : null;
  const hour = new Date().getHours();
  if(keepSimple()){
    const bits = [];
    if(overdue) bits.push(`${overdue} overdue`);
    if(dueToday) bits.push(`${dueToday} due today`);
    if(open) bits.push(`${open} task${open === 1 ? '' : 's'} open`);
    return bits.join(' · ');
  }
  if(overdue) return say('', `${overdue} overdue. They're not going to submit themselves, bish.`, `${overdue} deadline${overdue === 1 ? '' : 's'} already gone. Pretend you didn't see this and go fix it.`, `Overdue: ${overdue}. Your professor has entered the chat.`);
  if(dueToday) return say('', 'Something\'s due today. Future you is already sweating.', `${dueToday} due today. Lock in, yaar.`, `Due today: ${dueToday}. No pressure. Okay, some pressure.`);
  if(hour < 5) return say('', 'The assignment can wait, your sleep can\'t.', 'Whatever you\'re doing, it can wait till morning. Probably.', 'Sleep is free, bro. Take some.');
  if(lowAttendance !== null) return say('', `Attendance at ${lowAttendance}%. Your professor is starting to forget your face.`, `${lowAttendance}% attendance. Proxy friends can only do so much.`);
  if(data.tasks.length && !open) return say('', 'Zero tasks left. Damn bro, who even are you?', 'Everything\'s done. Go touch some grass, you earned it.', 'Task list: empty. Productivity: illegal levels.');
  if(open > 6) return say('', `${open} tasks open. Bro is collecting them like Pokémon.`, `${open} things to do. Pick one. Any one. Please.`);
  if(dueSoon) return say('', `${dueSoon} due this week. No pressure. Okay, a little pressure.`, `${dueSoon} deadline${dueSoon === 1 ? '' : 's'} this week. Start now and thank yourself later.`);
  return say('', 'Nothing on fire. Enjoy it while it lasts.', 'All calm. Suspiciously calm.', 'Clean slate. Don\'t ruin it.');
}
