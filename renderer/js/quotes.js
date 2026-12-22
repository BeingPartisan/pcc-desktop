/* ---------- Quotes ---------- */
// The quote shown on the Life page and on the island. Quotes come from a
// pool: a few built in (QUOTES in core.js), topped up from a free online
// source when "Fresh quotes" is on in Settings. The pool is saved, so the
// app still has variety offline. A new quote is shown on Shuffle and each
// time a focus session finishes, as a small reward for the work.
//
// Only short quotes are kept, because the island has one line to show them.

const QUOTE_MAX_CHARS = 110;
const QUOTE_POOL_MAX = 60;
const QUOTE_REFILL_BELOW = 12;                  // top up when fewer unseen quotes than this remain
const QUOTE_REFILL_EVERY_MS = 12 * 60 * 60 * 1000;

let quotePool = Store.get('quotePool', { fetchedAt: 0, items: [] }); // items: [{ text, author }]
let currentWidgetAuthor = '';
let quotesSeen = new Set();                     // texts shown this session, to avoid repeats

// Some free sources Title Case Every Word (and even "It'S"). Turn those back into a normal sentence.
function tidyQuote(text){
  const words = String(text || '').split(/\s+/).filter(w => /[a-z]/i.test(w));
  const caps = words.filter(w => /^[^a-z]*[A-Z]/.test(w)).length;
  if(words.length < 4 || caps / words.length < 0.7) return text;
  let s = text.toLowerCase().replace(/(^|[.!?]\s+)([a-z])/g, (m, a, b) => a + b.toUpperCase());
  return s.replace(/\bi\b/g, 'I').replace(/\bi'(m|ve|ll|d)\b/g, "I'$1");
}

// Kinds of quotes (Settings > General > Kinds of quotes). Online ones need Fresh quotes on.
// Pick as many as you like: they all mix. [id, name, needs the internet]
const QUOTE_KINDS = [
  ['motivation', 'Motivating', true], ['wisdom', 'Wisdom', true], ['funny', 'Funny', false], ['games', 'Games', false],
  ['tech', 'Tech', true], ['gita', 'Bhagavad Gita', true], ['bible', 'Bible', true], ['faith', 'Faith', true], ['anime', 'Anime', true], ['animeOwn', 'A specific anime', true],
  ['life', 'Life', true], ['love', 'Love', true], ['success', 'Success', true], ['friendship', 'Friendship', true],
  ['sports', 'Sports', true], ['science', 'Science', true], ['philosophy', 'Philosophy', true], ['history', 'History', true],
  ['happiness', 'Happiness', true], ['humour', 'Humour', true], ['own', 'Your own', false],
];
// PCC's own gamer lines (quotes from games belong to their studios; paste favourites under Your own).
const GAME_QUOTES = [
  "Respawn, rethink, retry.", "Every boss fight starts as a tutorial you skipped.", "Grind now, flex later.",
  "Save your progress. In games and in life.", "The final level is just the first one with confidence.",
  "Lag is not an excuse. Okay, sometimes it is.", "Side quests are where the good loot is.",
  "You don't lose. You collect data for the next run.", "Main character energy, unlocked.",
  "Low health, high hopes.", "One more round is never one more round.", "Level up your life like it's ranked.",
  "Fear the player who reads the patch notes.", "Ctrl+S your wins. Ctrl+Z your losses.",
  "Skill issue? No. Skill in progress.", "The respawn timer is just a break with extra steps.",
  "Speedrun your chores, take your time with your dreams.", "GG means you showed up. That counts.",
  "Achievement unlocked: woke up and tried anyway.", "Every pro was once stuck on the first level.",
];
// PCC's own funny ones (written for PCC, so they work offline).
const FUNNY_QUOTES = [
  "I'm not procrastinating. I'm doing side quests.", "My brain has too many tabs open and one is playing music.",
  "Deadlines are just suggestions with consequences.", "I put the 'pro' in procrastinate.",
  "Today's plan: be productive. Today's reality: a nap with ambition.", "Coffee: because adulting is hard.",
  "I studied so hard my textbook asked for a restraining order.", "If at first you don't succeed, call it version 1.0.",
  "Me: I'll start at 9. Also me at 9:01: guess I'll start at 10.", "Running late is my cardio.",
  "Sleep is for people without assignments. So, everyone but me.", "My to-do list has a to-do list.",
  "Be the person your attendance thinks you are.", "Future me can deal with it. Future me is a hero.",
  "Every exam is a surprise party nobody wanted.", "I don't need a hairstylist. My pillow gives me a new look every morning.",
  "Some days you're the bug, some days you're the windscreen.", "I'm on a seafood diet. I see food and I eat it.",
  "Common sense is like deodorant. The people who need it most never use it.", "I followed my heart. It led me to the fridge.",
  "Zero to hero takes time. Zero to snacks takes seconds.", "Plot twist: the homework was due yesterday.",
  "Life is short. Smile while you still have teeth.", "My bed and I are in a committed relationship.",
  "Monday called. I let it go to voicemail.", "Professors give deadlines. I give suspense.",
];
const quoteKinds = () => { const k = prefs().quoteKinds; return Array.isArray(k) && k.length ? k : ['motivation']; };
function allQuotes(){
  const kinds = new Set(quoteKinds()), online = prefs().quotesOnline;
  const list = [];
  if(kinds.has('motivation')) list.push(...QUOTES.map(text => ({ text, author: '' })));
  if(kinds.has('funny')) list.push(...FUNNY_QUOTES.map(text => ({ text, author: '' })));
  if(kinds.has('games')) list.push(...GAME_QUOTES.map(text => ({ text, author: '' })));
  if(kinds.has('own')) list.push(...String(prefs().quoteOwn || '').split('\n').map(t => t.trim()).filter(Boolean).slice(0, 200).map(text => ({ text, author: '' })));
  if(online) list.push(...quotePool.items.filter(q => kinds.has(q.kind || 'motivation')).map(q => ({ ...q, text: tidyQuote(q.text) })));
  return list.length ? list : QUOTES.map(text => ({ text, author: '' }));
}
// The kinds changed: start fresh, fetch the new kinds, show one straight away.
function quotesChanged(){
  quotesSeen = new Set();
  renderQuoteKinds();
  showNextQuote();
  refillQuotes();
}
function toggleQuoteKind(id){
  const k = new Set(quoteKinds());
  if(k.has(id)) k.delete(id); else k.add(id);
  if(!k.size){ showToast(say('Pick at least one kind.', 'Pick at least one. Silence isn\'t a quote.')); renderQuoteKinds(); return; }
  setPref('quoteKinds', QUOTE_KINDS.map(x => x[0]).filter(x => k.has(x)));
}
function renderQuoteKinds(){
  const el = document.getElementById('quote-kinds'); if(!el) return;
  const k = new Set(quoteKinds()), online = prefs().quotesOnline;
  el.innerHTML = QUOTE_KINDS.map(([id, name, net]) => `<button class="qk-chip${k.has(id) ? ' on' : ''}" aria-pressed="${k.has(id)}" onclick="toggleQuoteKind('${id}')"${net && !online ? ' title="Needs Fresh quotes on"' : ''}>${name}${net && !online ? ' <small>(needs Fresh quotes)</small>' : ''}</button>`).join('');
  const an = document.getElementById('qk-anime'), own = document.getElementById('qk-own');
  if(an){ an.hidden = !k.has('animeOwn'); const i = document.getElementById('pref-quote-anime'); if(i && document.activeElement !== i) i.value = prefs().quoteAnime || ''; }
  if(own){ own.hidden = !k.has('own'); const t = document.getElementById('pref-quote-own'); if(t && document.activeElement !== t) t.value = prefs().quoteOwn || ''; }
}

// Picks a quote that hasn't been shown this session (starting over once all have).
function showNextQuote(){
  const all = allQuotes();
  let fresh = all.filter(q => !quotesSeen.has(q.text));
  if(!fresh.length){ quotesSeen = new Set(); fresh = all.filter(q => q.text !== currentWidgetQuote); }
  const pick = fresh[Math.floor(Math.random() * fresh.length)] || all[0];
  quotesSeen.add(pick.text);
  currentWidgetQuote = pick.text;
  currentWidgetAuthor = pick.author || '';
  updateAestheticWidget(); // also refreshes the island
  if(fresh.length < QUOTE_REFILL_BELOW) refillQuotes();
}

// Fetches a batch of quotes (in the main process, which isn't bound by the
// browser's cross-site rules) and adds the short ones to the pool.
async function refillQuotes(){
  if(!prefs().quotesOnline || !window.pcc || !window.pcc.fetchQuotes) return;
  try{
    const result = await window.pcc.fetchQuotes({ kinds: quoteKinds(), anime: prefs().quoteAnime || '' });
    if(!result.ok) return;
    const known = new Set(quotePool.items.map(q => q.text));
    // scripture verses run longer than quotes: they may use a little more room
    const added = result.quotes.filter(q => q.text && q.text.length <= (q.kind === 'gita' || q.kind === 'bible' ? 180 : QUOTE_MAX_CHARS) && !known.has(q.text)).map(q => ({ text: q.text, author: q.author || '', kind: q.kind || 'motivation' }));
    quotePool = { fetchedAt: Date.now(), items: [...added, ...quotePool.items].slice(0, QUOTE_POOL_MAX) };
    Store.set('quotePool', quotePool);
  } catch(e){
    console.error('Could not fetch quotes', e); // offline is fine; the saved pool carries on
  }
}

// At startup: show something straight away, then top up in the background if the pool is thin or old.
function initQuotes(){
  renderQuoteKinds();
  showNextQuote();
  if(quotePool.items.length < QUOTE_REFILL_BELOW || Date.now() - quotePool.fetchedAt > QUOTE_REFILL_EVERY_MS) refillQuotes();
}
