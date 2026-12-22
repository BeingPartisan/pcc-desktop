/* ---------- Messages ---------- */
// The same channels and the same relay as PCC on the computer (messaging.js
// and renderer/js/messages.js there), so the phone talks with anyone's PCC.
// A channel is a name plus a secret code (PCC-XXXX-XXXX-XXXX-XXXX); whoever
// has the code can read and send on it. Each message on the relay is
//   { v: 1, d: <device id>, f: <sender's name>, t: <text>, k: <kind>, x: <data> }
// with kind '' (a message), 'nudge', 'status' (focus timer) or 'countdowns'.
// Channels and the chat history sync between your own devices (sync.js). Messages sent
// from another of your devices carry your shared profile id (p) and show as yours; how
// far you've read each chat goes to your other devices on the read channel, so nothing
// you've read on the computer buzzes here.

const MSG_TOPIC = /^pcc[a-z2-7]{16}$/;
const MSG_LOG_LIMIT = 400;
const NUDGES = ['Thinking of you', "Call me when you're free", 'Studying, talk later', 'Good night', 'On my way'];

if(!localStorage.getItem('__msgSeen')) localStorage.setItem('__msgSeen', JSON.stringify(Store.get('msgLog', []).map(m => m.id).slice(0, 400)));
const messages = {
  log: Store.get('msgLog', []),           // newest first: { id, channelId, from, text, ts, mine, nudge }
  unread: Store.get('msgUnread', []),     // ids of messages not yet seen
  presence: {},                           // channelId|device -> { from, state, until }
  since: Store.get('__msgSince', 0),      // relay time (s) of the last event seen
  open: null,                             // the channel whose chat is open
  stream: null,
};

function msgDeviceId(){
  let id = localStorage.getItem('__deviceId');
  if(!id){ id = uid() + uid(); localStorage.setItem('__deviceId', id); }
  return id;
}
const topicToCode = (topic) => 'PCC-' + topic.slice(3).toUpperCase().match(/.{4}/g).join('-');
function codeToTopic(code){ const t = String(code).toLowerCase().replace(/[^a-z0-9]/g, ''); return MSG_TOPIC.test(t) ? t : null; }
function newChannelTopic(){
  const letters = 'abcdefghijklmnopqrstuvwxyz234567';
  return 'pcc' + Array.from(crypto.getRandomValues(new Uint8Array(16)), b => letters[b % 32]).join('');
}

/* ----- The relay ----- */
async function msgPublish(topic, payload){
  const res = await relayPost(JSON.stringify({ topic, message: JSON.stringify(payload) }));   // see sync.js: posts go natively
  if(!res.ok) throw new Error('relay ' + res.status);
  try { return await res.json(); } catch(e){ return {}; }   // the relay's record: { id, time }
}

/* ----- Read on one device, read on all ----- */
const READ_KEY = '__chatRead';           // { <hashed channel>: relay time in seconds }
const topicHashes = {};
let readSendTimer = null;

async function msgHashTopics(){
  for(const c of data.msgChannels){
    if(topicHashes[c.topic]) continue;
    const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(c.topic)));
    topicHashes[c.topic] = Array.from(d, b => b.toString(16).padStart(2, '0')).join('').slice(0, 16);
  }
}

// You've read a chat up to its newest message: tell your other devices, and take away its notifications.
function msgMarkRead(channelId){
  const c = data.msgChannels.find(x => x.id === channelId);
  if(!c) return;
  msgClearNotifications(c.topic);
  const h = topicHashes[c.topic];
  const t = Math.ceil(messages.log.filter(m => m.channelId === channelId).reduce((x, m) => Math.max(x, m.ts || 0), 0) / 1000);
  const marks = Store.get(READ_KEY, {});
  if(!h || !t || (marks[h] || 0) >= t) return;
  marks[h] = t; Store.set(READ_KEY, marks);
  clearTimeout(readSendTimer);
  readSendTimer = setTimeout(() => {
    if(sync.readTopic) msgPublish(sync.readTopic, { v: 1, d: msgDeviceId(), r: Store.get(READ_KEY, {}) }).catch(() => {});
  }, 1500);
}

// Another of your devices read up to these points.
function msgApplyReadMarks(marks){
  const local = Store.get(READ_KEY, {});
  let changed = false;
  for(const c of data.msgChannels){
    const h = topicHashes[c.topic], t = h && Number(marks[h]);
    if(!t || (local[h] || 0) >= t) continue;
    local[h] = t; changed = true;
    const read = new Set(messages.log.filter(m => m.channelId === c.id && (m.ts || 0) <= t * 1000 + 999).map(m => m.id));
    messages.unread = messages.unread.filter(id => !read.has(id));
    if(!messages.log.some(m => m.channelId === c.id && messages.unread.includes(m.id))) msgClearNotifications(c.topic);
  }
  if(!changed) return;
  Store.set(READ_KEY, local); Store.set('msgUnread', messages.unread);
  render();
}
const msgIsRead = (channel, ts) => (Store.get(READ_KEY, {})[topicHashes[channel.topic]] || 0) * 1000 + 999 >= ts;

function msgClearNotifications(topic){
  const p = window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Messages;
  if(p && p.clearChannel) p.clearChannel({ topic }).catch(() => {});
}

// Chat history from another device: newest first, each message once (a message both devices
// logged under different ids before ids were shared counts once, keeping your own copy).
function msgMergeLog(items){
  const all = [...items].sort((a, b) => (b.ts || 0) - (a.ts || 0) || (b.mine ? 1 : 0) - (a.mine ? 1 : 0));
  const kept = [];
  for(const m of all){
    if(kept.some(k => k.id === m.id || (k.channelId === m.channelId && k.text === m.text && Math.abs((k.ts || 0) - (m.ts || 0)) < 90000))) continue;
    kept.push({ id: m.id, channelId: m.channelId, from: m.mine ? 'You' : m.from, text: m.text, ts: m.ts, mine: !!m.mine, nudge: !!m.nudge });
  }
  return kept.slice(0, MSG_LOG_LIMIT);
}

/* ----- Notification settings (More > Notifications) ----- */
const notifyPrefs = () => ({ chats: true, nudges: true, quiet: false, muted: [], ...Store.get('__notify', {}) });
function setNotifyPref(key, value){ Store.set('__notify', { ...notifyPrefs(), [key]: value }); msgTellNative(); render(); }
function toggleChannelMute(id){
  const p = notifyPrefs();
  setNotifyPref('muted', p.muted.includes(id) ? p.muted.filter(x => x !== id) : [...p.muted, id]);
}
const quietNow = () => { if(!notifyPrefs().quiet) return false; const h = new Date().getHours(); return h >= 23 || h < 7; };
function wantsNotification(channel, entry){
  const p = notifyPrefs();
  return p.chats && !p.muted.includes(channel.id) && !(entry.nudge && !p.nudges);
}

async function msgListen(){
  if(messages.stream) messages.stream.abort();
  const topics = data.msgChannels.map(c => c.topic).filter(t => MSG_TOPIC.test(t));
  if(!topics.length) return;
  await msgHashTopics();
  if(typeof sync !== 'undefined' && sync.readTopic) topics.push(sync.readTopic);   // "read up to here" from your other devices
  const mine = messages.stream = new AbortController();
  // Nothing for 100 s (the relay's keep-alive comes every 45 s): the connection died quietly; start over.
  const quiet = () => { clearTimeout(mine.quiet); mine.quiet = setTimeout(() => { mine.silent = true; mine.abort(); }, 100000); };
  const since = messages.since || '12h';
  try {
    quiet();
    const res = await fetch(`${RELAY}/${topics.join(',')}/json?since=${since}`, { signal: mine.signal });
    const reader = res.body.getReader();
    let buffer = '';
    for(;;){
      quiet();
      const { value, done } = await reader.read();
      if(done) break;
      buffer += dec.decode(value, { stream: true });
      const lines = buffer.split('\n'); buffer = lines.pop();
      for(const line of lines) if(line.trim()) { try { msgEvent(JSON.parse(line)); } catch(e){} }
    }
  } catch(e){ if(mine.signal.aborted && !mine.silent) return; }
  finally { clearTimeout(mine.quiet); }
  if(!mine.signal.aborted || mine.silent) setTimeout(msgListen, mine.silent ? 0 : 5000);
}

// Relay messages already handled here, so each one notifies at most once.
const msgSeenIds = new Set(Store.get('__msgSeen', []));
function msgSeen(id){
  if(msgSeenIds.has(id)) return true;
  msgSeenIds.add(id);
  Store.set('__msgSeen', [...msgSeenIds].slice(-400));
  return false;
}

function msgEvent(event){
  if(event.event !== 'message') return;
  if(typeof sync !== 'undefined' && sync.readTopic && event.topic === sync.readTopic){
    let r; try { r = JSON.parse(event.message); } catch(e){ return; }
    if(r && r.v === 1 && r.d !== msgDeviceId() && r.r && typeof r.r === 'object') msgApplyReadMarks(r.r);
    return;
  }
  if(event.time){ messages.since = Math.max(messages.since, event.time); Store.set('__msgSince', messages.since); msgTellNative(); }
  const channel = data.msgChannels.find(c => c.topic === event.topic);
  if(!channel || msgSeen(event.id)) return;
  // The history may already have it (synced from your computer, which got it first);
  // it still counts here as new: unread, and a notification if it should have one.
  const inLog = messages.log.some(m => m.id === event.id);
  let p; try { p = JSON.parse(event.message); } catch(e){ return; }
  if(!p || p.v !== 1 || p.d === msgDeviceId()) return;
  const mine = !!(typeof sync !== 'undefined' && sync.profileId && p.p === sync.profileId);   // sent from another of your devices
  const from = String(p.f || 'Someone').slice(0, 40);
  if(p.k === 'status'){
    const key = channel.id + '|' + p.d, until = Number(p.x && p.x.until) || 0;
    if(p.x && (p.x.s === 'focus' || p.x.s === 'break') && until > Date.now()) messages.presence[key] = { channelId: channel.id, from, state: p.x.s, until };
    else delete messages.presence[key];
    render(); return;
  }
  if(p.k === 'countdowns') msgReceiveCountdowns(channel, p.x);
  if(typeof p.t !== 'string' || !p.t) return;
  const entry = { id: event.id, channelId: channel.id, from: mine ? 'You' : from, text: p.t.slice(0, 500), ts: (event.time || 0) * 1000 || Date.now(), nudge: p.k === 'nudge', ...(mine ? { mine: true } : {}) };
  if(!inLog){ messages.log.unshift(entry); messages.log = messages.log.slice(0, MSG_LOG_LIMIT); Store.set('msgLog', messages.log); }
  if(mine){ msgMarkRead(channel.id); render(); return; }   // yours: no badge, no buzz
  const looking = page === 'messages' && messages.open === channel.id && document.visibilityState === 'visible';
  if(looking){ msgMarkRead(channel.id); render(); return; }
  if(msgIsRead(channel, entry.ts)){ render(); return; }     // already read on another device
  messages.unread.push(entry.id); Store.set('msgUnread', messages.unread);
  if(document.visibilityState === 'visible'){
    if(wantsNotification(channel, entry)){ toast(`${from}: ${entry.text}`); soundEvent('message', `${from}: ${entry.text}`); try { window.Capacitor.Plugins.Haptics.impact({ style: 'LIGHT' }); } catch(e){} }
  } else {
    // In the background but still connected: show it ourselves. Android waits a few seconds
    // first and drops it if the chat is read on your computer meanwhile (you're chatting there).
    if(wantsNotification(channel, entry)) msgNotify(entry, channel);
  }
  render();
}

function msgNotify(entry, channel){
  const p = window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Messages;
  if(!p || !p.showMessage) return;
  p.showMessage({ id: entry.id, from: entry.from, channel: channel.name, text: entry.text, topic: channel.topic, nudge: !!entry.nudge, quiet: quietNow(), time: Math.floor(entry.ts / 1000) }).catch(() => {});
}

// Countdowns shared on a channel: keep the newer version of each (as on the computer).
function msgReceiveCountdowns(channel, x){
  const items = x && Array.isArray(x.items) ? x.items.slice(0, 60) : [];
  let changed = false;
  for(const raw of items){
    const id = String(raw.id || '').slice(0, 24), u = Number(raw.u) || 0;
    if(!id || !u || u > Date.now() + 86400000) continue;
    const incoming = raw.del ? { id, channelId: channel.id, del: true, u }
      : /^\d{4}-\d{2}-\d{2}$/.test(raw.date) && raw.title ? { id, channelId: channel.id, title: String(raw.title).slice(0, 40), date: raw.date, u } : null;
    if(!incoming) continue;
    const mine = data.countdowns.find(c => c.id === id);
    if(!mine){ data.countdowns.push(incoming); changed = true; }
    else if(mine.channelId === channel.id && u > mine.u){ Object.assign(mine, { title: undefined, date: undefined, del: undefined }, incoming); changed = true; }
  }
  if(changed) save('countdowns');
}

async function msgSend(channelId, text, kind){
  const channel = data.msgChannels.find(c => c.id === channelId);
  const body = String(text || '').trim().slice(0, 500);
  if(!channel || !body) return false;
  let sent;
  try { sent = await msgPublish(channel.topic, { v: 1, d: msgDeviceId(), f: data.settings.name || 'Someone', t: body, ...(kind ? { k: kind } : {}), ...(sync.profileId ? { p: sync.profileId } : {}) }); }
  catch(e){ toast(sayAny("Couldn't send. Check your connection.", 'Couldn’t send. Your wifi is ghosting you.', 'Couldn’t send. Check your connection, bro.')); return false; }
  // The relay's id and time: the same on every device that gets it, so chat history lines up.
  messages.log.unshift({ id: (sent && sent.id) || uid(), channelId, from: 'You', text: body, ts: sent && sent.time ? sent.time * 1000 : Date.now(), mine: true, nudge: kind === 'nudge' });
  Store.set('msgLog', messages.log);
  msgMarkRead(channelId);
  render();
  return true;
}

/* ----- Channels ----- */
function msgJoin(){
  const code = document.getElementById('join-code').value, name = document.getElementById('join-name').value.trim();
  const topic = codeToTopic(code);
  if(!topic){ toast("That code doesn't look right. It starts with PCC and has 16 more characters."); return; }
  if(data.msgChannels.some(c => c.topic === topic)){ toast(sayAny('You already have this channel', 'You’re already in this one, bro')); return; }
  data.msgChannels.push({ id: uid(), name: (name || 'Friends').slice(0, 30), topic });
  save('msgChannels'); msgRestart(); toast(sayAny('Joined', 'Joined. Let the bakchodi begin.', 'You’re in. Say hi.')); render();
}
function msgCreate(){
  const name = document.getElementById('join-name').value.trim();
  if(!name){ toast(sayAny('Give the channel a name first', 'Name it first. “Untitled” is not a vibe.')); return; }
  const channel = { id: uid(), name: name.slice(0, 30), topic: newChannelTopic() };
  data.msgChannels.push(channel);
  save('msgChannels'); msgRestart();
  messages.open = channel.id; render();
  msgCopyCode(channel.id);
}
async function msgCopyCode(id){
  const c = data.msgChannels.find(x => x.id === id); if(!c) return;
  try { await navigator.clipboard.writeText(topicToCode(c.topic)); toast('Code copied. Send it to the person you want in this channel.'); }
  catch(e){ toast(topicToCode(c.topic)); }
}
function msgLeave(id){
  const c = data.msgChannels.find(x => x.id === id);
  if(!c || !confirm(`Leave "${c.name}"? You can join again with its code.`)) return;
  data.msgChannels = data.msgChannels.filter(x => x.id !== id);
  save('msgChannels'); messages.open = null; msgRestart(); render();
}

function msgRestart(){ msgListen(); msgTellNative(); }

// Hands the channels to Android, which checks for new messages while the app is closed.
function msgTellNative(){
  const p = window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.Messages;
  if(!p) return;
  const n = notifyPrefs();
  p.setChannels({ channels: data.msgChannels.map(c => ({ topic: c.topic, name: c.name, muted: n.muted.includes(c.id) })), deviceId: msgDeviceId(),
    profileId: (typeof sync !== 'undefined' && sync.profileId) || '', readTopic: (typeof sync !== 'undefined' && sync.readTopic) || '',
    settings: { chats: n.chats, nudges: n.nudges, quiet: n.quiet }, since: String(messages.since || 0) }).catch(() => {});
  // What the background check learned about chats read elsewhere while the app was closed.
  if(p.readMarks) p.readMarks().then(r => { if(r && r.marks) msgHashTopics().then(() => msgApplyReadMarks(r.marks)); }).catch(() => {});
}

/* ----- The page ----- */
const presenceIn = (channelId) => Object.values(messages.presence).filter(p => p.channelId === channelId && p.until > Date.now());
const unreadIn = (channelId) => messages.log.filter(m => m.channelId === channelId && messages.unread.includes(m.id)).length;
// Unread that you can actually open: in a channel you're still in, and still in the kept history.
// Ids of messages that were trimmed away, or of channels you left, used to keep the badge at 9+ for ever.
function unreadCount(){
  const live = new Set(data.msgChannels.map(c => c.id));
  const ids = new Set(messages.log.filter(m => live.has(m.channelId)).map(m => m.id));
  const kept = messages.unread.filter(id => ids.has(id));
  if(kept.length !== messages.unread.length){ messages.unread = kept; Store.set('msgUnread', kept); }
  return kept.length;
}
const msgTime = (ts) => { const d = new Date(ts); return d.toDateString() === new Date().toDateString() ? timeText(ts) : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short' }); };

function openChannel(id){
  messages.open = id;
  const ids = new Set(messages.log.filter(m => m.channelId === id).map(m => m.id));
  messages.unread = messages.unread.filter(x => !ids.has(x)); Store.set('msgUnread', messages.unread);
  msgMarkRead(id);
  render(true);
  setTimeout(() => { const t = document.getElementById('thread'); if(t) t.scrollTop = t.scrollHeight; }, 30);
}

// The new look (mockups/android-v1.html): page head, search, threads with coloured tiles and an
// unread count; join or create folds away under a button.
let msgQuery = '', msgJoinOpen = false;
function renderMessages(){
  const el = document.getElementById('messages-body');
  const channel = data.msgChannels.find(c => c.id === messages.open);
  document.body.classList.toggle('in-thread', !!channel);   // a chat fills the screen; only its messages scroll
  if(channel) return renderThread(el, channel);
  messages.open = null;
  const total = unreadCount();
  const q = msgQuery.trim().toLowerCase();
  const rows = data.msgChannels.map(c => ({ c, last: messages.log.find(m => m.channelId === c.id) }))
    .filter(({ c, last }) => !q || c.name.toLowerCase().includes(q) || (last && String(last.text).toLowerCase().includes(q)))
    .sort((a, b) => ((b.last && b.last.ts) || 0) - ((a.last && a.last.ts) || 0))
    .map(({ c, last }) => {
      const unread = unreadIn(c.id);
      const here = presenceIn(c.id).map(p => `${esc(p.from)} is ${p.state === 'break' ? 'on a break' : 'focusing'}`).join(', ');
      return `<button class="th${unread ? ' un' : ''}" onclick="openChannel('${c.id}')">
        <div class="av${presenceIn(c.id).length ? ' on' : ''}" style="--c:${subjectColour(c.name)}">${esc(c.name.charAt(0).toUpperCase())}</div>
        <div class="tt"><b>${esc(c.name)}</b><p>${here || (last ? esc((last.mine ? 'You: ' : last.from + ': ') + last.text) : 'No messages yet')}</p></div>
        <div class="m">${last ? msgTime(last.ts) : ''}${unread ? `<br><em>${unread > 9 ? '9+' : unread}</em>` : ''}</div></button>`;
    }).join('');
  el.innerHTML = `
    <div class="phead" style="--h:#FF9EC7"><div class="dk-ic"><svg viewBox="0 0 24 24"><path d="M4 5h16v11H9l-5 4z"/></svg></div>
      <div><h2>Chats</h2><p>${total ? `${total} unread` : say('All caught up', 'All caught up. Nobody misses you.')}</p></div></div>
    ${data.msgChannels.length > 3 ? `<div class="search"><svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="6"/><path d="M20 20l-4-4"/></svg><input id="msg-q" placeholder="Search chats" value="${esc(msgQuery)}" oninput="msgQuery=this.value; renderMessages(); const i=document.getElementById('msg-q'); i.focus(); i.setSelectionRange(i.value.length, i.value.length);"></div>` : ''}
    ${data.msgChannels.length ? `<div class="card chats-card">${rows || `<p class="plate-empty">${say('No chats match.', 'Nothing. Typo?')}</p>`}</div>` : '<div class="card plate"><b>Message your friends</b><p class="plate-empty">Join a channel with a code someone gave you, or create one and send them its code. Channels you have on your computer appear here when you sync.</p></div>'}
    <button class="link join-toggle" onclick="msgJoinOpen = !msgJoinOpen; renderMessages()">${msgJoinOpen ? 'Hide' : '+ Join or create a channel'}</button>
    ${msgJoinOpen || !data.msgChannels.length ? `<div class="card form-card">
      <label>Name<input id="join-name" type="text" maxlength="30" placeholder="Godfather" /></label>
      <label>Code (to join)<input id="join-code" type="text" placeholder="PCC-XXXX-XXXX-XXXX-XXXX" autocapitalize="characters" autocomplete="off" /></label>
      <div style="display:flex; gap:8px;"><button class="btn primary" onclick="msgJoin()">Join</button><button class="btn" onclick="msgCreate()">Create new</button></div>
      <div class="note">Messages pass through a public relay (ntfy.sh). Treat a channel like a postcard: fine for "call me", not for anything private.</div>
    </div>` : ''}`;
}

function renderThread(el, c){
  const items = messages.log.filter(m => m.channelId === c.id).slice(0, 80).reverse();
  const here = presenceIn(c.id).map(p => `${esc(p.from)} is ${p.state === 'break' ? 'on a break' : 'focusing'} until ${timeText(p.until)}`).join(' · ');
  let lastDay = '';
  const bubbles = items.map(m => {
    const day = new Date(m.ts).toDateString();
    const sep = day !== lastDay ? `<div class="day2">${day === new Date().toDateString() ? 'Today' : new Date(m.ts).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'short' })}</div>` : '';
    lastDay = day;
    return sep + `<div class="bub ${m.mine ? 'mine' : 't'}${m.nudge ? ' nudge' : ''}">${m.mine ? '' : `<span class="who">${esc(m.from)}</span>`}${esc(m.text)}<small>${timeText(m.ts)}</small></div>`;
  }).join('');
  el.innerHTML = `
    <div class="chathead"><button class="back" onclick="messages.open=null; render()" aria-label="Back to chats"><svg viewBox="0 0 24 24"><path d="M15 6l-6 6 6 6"/></svg></button>
      <div class="av" style="--c:${subjectColour(c.name)}">${esc(c.name.charAt(0).toUpperCase())}</div>
      <div class="tt"><b>${esc(c.name)}</b><span>${here || say('Channel', 'Channel. Keep it classy.')}</span></div>
      <button class="kbtn code-btn" onclick="msgCopyCode('${c.id}')">Code</button>
      <button class="back leave-btn" onclick="msgLeave('${c.id}')" aria-label="Leave this channel"><svg viewBox="0 0 24 24"><path d="M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 17l-5-5 5-5M5 12h11"/></svg></button></div>
    <div class="msgs thread" id="thread">${bubbles || `<div class="plate-empty" style="text-align:center; margin:auto;">${say('Say hello.', 'No messages yet. Make the first move.', 'Awkward silence. Say hello.')}</div>`}</div>
    <div class="quick">${NUDGES.map(n => `<button onclick="msgSend('${c.id}', this.textContent, 'nudge')">${esc(n)}</button>`).join('')}</div>
    <form class="addr compose" onsubmit="event.preventDefault(); const i=document.getElementById('compose'); msgSend('${c.id}', i.value).then(ok => { if(ok){ openChannel('${c.id}'); const n=document.getElementById('compose'); if(n) n.focus(); } });">
      <input id="compose" type="text" placeholder="${esc(say(`Message ${c.name}`, `Say something nice to ${c.name}`, `Message ${c.name}, keep it classy`))}" autocomplete="off" enterkeyhint="send" />
      <button class="plus" type="submit" aria-label="Send"><svg viewBox="0 0 24 24"><path d="M5 12h13M13 6l6 6-6 6"/></svg></button></form>`;
}

function renderMessagesBadge(){
  const n = unreadCount();
  const tab = document.querySelector('.tabs button[data-page="messages"]');
  if(!tab) return;
  let badge = tab.querySelector('.badge-dot');
  if(!badge){ badge = document.createElement('span'); badge.className = 'badge-dot'; tab.appendChild(badge); }
  badge.textContent = n > 9 ? '9+' : n; badge.hidden = !n;
}

/* ----- More > Notifications ----- */
function renderNotifyCard(){
  const el = document.getElementById('notify-card');
  if(!el) return;
  const p = notifyPrefs();
  const row = (title, note, on, action) => `<div class="switch-row"><div><b>${title}</b><div class="note">${note}</div></div>
    <button class="toggle ${on ? 'on' : ''}" aria-label="${title}" onclick="${action}"><i></i></button></div>`;
  el.innerHTML = (typeof listenRowsHtml === 'function' ? listenRowsHtml() : '') + row('Chats', 'New messages from your channels.', p.chats, `setNotifyPref('chats', ${!p.chats})`)
    + (p.chats ? row('Nudges', 'One-tap ones like "Thinking of you".', p.nudges, `setNotifyPref('nudges', ${!p.nudges})`)
      + data.msgChannels.map(c => row(esc(c.name), p.muted.includes(c.id) ? 'Muted: no notifications from this chat.' : 'Notifies you.', !p.muted.includes(c.id), `toggleChannelMute('${c.id}')`)).join('') : '')
    + row('Quiet hours', '11 PM to 7 AM, notifications arrive without a sound.', p.quiet, `setNotifyPref('quiet', ${!p.quiet})`)
    + '<div class="note">Anything you\'ve already read on your computer doesn\'t notify here, and its notification goes away once you read it there.</div>';
}
