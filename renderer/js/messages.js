/* ---------- Messages between devices ---------- */
// Short messages between copies of PCC, sent through a public relay (see
// messaging.js in the main process for how and why). This file keeps the
// list of channels, the recent messages, and the Settings > Messages pane.
//
// A channel is a name plus a secret code. Whoever has the code can read and
// send on it, so two people share a channel by one of them creating it and
// giving the other the code.

const MSG_LOG_LIMIT = 400; // the chats' history, all channels together
const CHANNEL_TOPIC = /^pcc[a-z2-7]{16}$/;

const msg = {
  channels: Store.get('msgChannels', []),   // [{ id, name, topic, share? }]  share: send my focus status here (moments.js)
  log: Store.get('msgLog', []),             // newest first: { id, channelId, channel, from, text, ts, mine, broadcast }
  unread: [].concat(Store.get('msgUnread', []) || []),     // incoming messages not yet dismissed, newest first (shown on the island)
  canBroadcast: false,                      // true only on the developer's computer
};

// Identifies this installation so our own messages aren't shown back to us.
function deviceId(){
  let id = localStorage.getItem('__deviceId');
  if(!id){ id = uid() + uid(); localStorage.setItem('__deviceId', id); }
  return id;
}

function newChannelTopic(){
  const letters = 'abcdefghijklmnopqrstuvwxyz234567';
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  return 'pcc' + Array.from(bytes, b => letters[b % 32]).join('');
}
// pccabcdefgh... <-> PCC-ABCD-EFGH-...  (the form people copy and type)
function topicToCode(topic){ return 'PCC-' + topic.slice(3).toUpperCase().match(/.{4}/g).join('-'); }
function codeToTopic(code){
  const topic = String(code).toLowerCase().replace(/[^a-z0-9]/g, '');
  return CHANNEL_TOPIC.test(topic) ? topic : null;
}

const UNREAD_LIMIT = 20;

// Puts an incoming message on the island's list. at: when it arrived here, so the island can show it big for a moment.
function addUnread(entry){
  msg.unread = [{ ...entry, at: Date.now() }, ...msg.unread.filter(m => m.id !== entry.id)].slice(0, UNREAD_LIMIT);
  Store.set('msgUnread', msg.unread);
}

// Dismisses one message, everything from one channel (after replying there), or everything.
function dismissUnread({ id, channelId } = {}){
  const before = msg.unread.length;
  msg.unread = id ? msg.unread.filter(m => m.id !== id)
    : channelId ? msg.unread.filter(m => m.channelId !== channelId)
    : [];
  if(msg.unread.length !== before){ Store.set('msgUnread', msg.unread); pushIsland(); }
  // Whatever was dismissed has been read: tell your other devices.
  for(const c of msg.channels) if(!channelId || c.id === channelId) markChannelRead(c.id);
}

/* ----- Read on one device, read on all ----- */
// Each of your devices keeps how far you've read each chat, as the relay time of the
// last message read. Changes go to your other devices on the read channel, keyed by a
// hash of the chat's code (the code itself never goes there).
const READ_KEY = '__chatRead';   // { <hashed channel>: relay time in seconds }
const topicHashes = {};          // channel topic -> its hash
let readSendTimer = null;

async function hashChannelTopics(){
  for(const c of msg.channels){
    if(topicHashes[c.topic]) continue;
    const d = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(c.topic)));
    topicHashes[c.topic] = Array.from(d, b => b.toString(16).padStart(2, '0')).join('').slice(0, 16);
  }
}

function markChannelRead(channelId){
  const c = msg.channels.find(x => x.id === channelId);
  const h = c && topicHashes[c.topic];
  if(!h) return;
  const latest = msg.log.filter(m => m.channelId === channelId).reduce((t, m) => Math.max(t, m.ts || 0), 0);
  const t = Math.ceil(latest / 1000);
  const marks = Store.get(READ_KEY, {});
  if(!t || (marks[h] || 0) >= t) return;
  marks[h] = t; Store.set(READ_KEY, marks);
  clearTimeout(readSendTimer);
  readSendTimer = setTimeout(() => { if(window.pcc.messagesRead) window.pcc.messagesRead(Store.get(READ_KEY, {})); }, 1500);
}

// Another of your devices read up to these points: what's older isn't unread here either.
function applyReadMarks(marks){
  const local = Store.get(READ_KEY, {});
  let changed = false;
  for(const c of msg.channels){
    const h = topicHashes[c.topic], t = h && Number(marks[h]);
    if(!t || (local[h] || 0) >= t) continue;
    local[h] = t; changed = true;
    const before = msg.unread.length;
    msg.unread = msg.unread.filter(m => !(m.channelId === c.id && (m.ts || 0) <= t * 1000 + 999));
    if(msg.unread.length !== before) Store.set('msgUnread', msg.unread);
  }
  if(!changed) return;
  Store.set(READ_KEY, local);
  pushIsland();
  if(typeof refreshChats === 'function') refreshChats(true);
}

// The last few messages of each channel, both ways, for the island's reply box.
function channelThreads(perChannel = 4){
  const threads = {};
  for(const c of msg.channels){
    threads[c.id] = msg.log.filter(m => m.channelId === c.id).slice(0, perChannel).reverse()
      .map(m => ({ from: m.mine ? 'You' : m.from, text: m.text, ts: m.ts, mine: !!m.mine }));
  }
  return threads;
}

function saveMessages(){
  Store.set('msgChannels', msg.channels);
  Store.set('msgLog', msg.log.slice(0, MSG_LOG_LIMIT));
}

// Tell the main process which channels to listen on.
async function configureMessages(){
  if(!window.pcc || !window.pcc.messagesConfigure) return;
  try {
    // Your linked devices share a profile id (so they show each other's messages as yours) and a
    // channel for "read up to here" (so a chat read on one isn't nagging on another); see sync.js.
    const sync = window.pcc.syncStatus ? await window.pcc.syncStatus() : {};
    await hashChannelTopics();
    const result = await window.pcc.messagesConfigure({ topics: msg.channels.map(c => c.topic), deviceId: deviceId(), profileId: sync.profileId || '', readTopic: sync.readTopic || '' });
    msg.canBroadcast = !!(result && result.canBroadcast);
  } catch(e){ console.error('Messages setup failed', e); }
  renderMessagesSettings();
}

function createChannel(){
  const input = document.getElementById('msg-new-name');
  const name = input.value.trim();
  if(!name){ showToast(sayAny('Give the channel a name first', 'Give the channel a name first. Nameless chats are for spies, bro.')); return; }
  msg.channels.push({ id: uid(), name: name.slice(0, 30), topic: newChannelTopic() });
  input.value = '';
  saveMessages(); configureMessages(); pushIsland();
  showToast(sayAny('Channel created. Share its code with the other person.', 'Channel created. Now share its code, or it’s just you talking to yourself.', 'Channel created. Send them the code and let the bakchodi begin.'));
}

function joinChannel(){
  const nameInput = document.getElementById('msg-join-name');
  const codeInput = document.getElementById('msg-join-code');
  const topic = codeToTopic(codeInput.value);
  if(!topic){ showToast(sayAny('That code doesn\'t look right. It starts with PCC and has 16 more characters.', 'That code’s sus, bro. It starts with PCC and has 16 more characters.')); return; }
  if(msg.channels.some(c => c.topic === topic)){ showToast(sayAny('You already have this channel', 'You already have this channel. Miss them that much?')); return; }
  msg.channels.push({ id: uid(), name: (nameInput.value.trim() || 'Channel').slice(0, 30), topic });
  nameInput.value = ''; codeInput.value = '';
  saveMessages(); configureMessages(); pushIsland();
  showToast(sayAny('Joined', 'Joined. You’re in the gang now.', 'Joined. Say hi, don’t be a lurker.'));
}

function removeChannel(id){
  const channel = msg.channels.find(c => c.id === id);
  if(!channel || !confirm(say(`Leave "${channel.name}"?\n\nYou'll stop receiving its messages. You can join again with the code.`,
    `Leave "${channel.name}"? Rage-quitting, bro?\n\nYou'll stop receiving its messages. You can join again with the code.`))) return;
  msg.channels = msg.channels.filter(c => c.id !== id);
  saveMessages(); configureMessages(); pushIsland();
}

async function copyChannelCode(id){
  const channel = msg.channels.find(c => c.id === id);
  if(!channel) return;
  await navigator.clipboard.writeText(topicToCode(channel.topic));
  showToast(sayAny('Code copied. Anyone with it can read and send on this channel.', 'Code copied. Anyone with it can read and send here, so don’t post it in the class group.'));
}

function logMessage(entry){
  msg.log.unshift(entry);
  msg.log = msg.log.slice(0, MSG_LOG_LIMIT);
  saveMessages();
  renderMessagesSettings();
}

// kind is '' for an ordinary message or 'nudge' for a one-tap phrase.
async function sendMessage(channelId, text, kind){
  const channel = msg.channels.find(c => c.id === channelId);
  const body = String(text || '').trim();
  if(!channel || !body) return false;
  const result = await window.pcc.messagesSend({ topic: channel.topic, text: body, from: state.settings.name || 'Someone', kind: kind === 'nudge' ? 'nudge' : '' });
  if(!result.ok){ showToast(result.error || sayAny('Could not send', 'Could not send. The message got lost on the way, try again.')); return false; }
  logMessage({ id: result.id || uid(), channelId: channel.id, channel: channel.name, from: 'You', text: body, ts: result.ts || Date.now(), mine: true, nudge: kind === 'nudge' });
  dismissUnread({ channelId: channel.id }); // replying answers what was waiting from that channel
  pushIsland();
  return true;
}

async function sendFromSettings(){
  const input = document.getElementById('msg-compose-text');
  if(await sendMessage(document.getElementById('msg-compose-channel').value, input.value)) input.value = '';
}

async function sendBroadcast(){
  const input = document.getElementById('msg-broadcast-text');
  const text = input.value.trim();
  if(!text || !confirm(say(`Send this to everyone using PCC?\n\n"${text}"`, `Send this to everyone using PCC? No take-backs, Godfather.\n\n"${text}"`))) return;
  const result = await window.pcc.messagesBroadcast(text);
  if(result.ok){ input.value = ''; showToast(sayAny('Broadcast sent', 'Broadcast sent. The people have been informed.', 'Broadcast sent. Main character moment.')); }
  else showToast(result.error || sayAny('Could not send the broadcast', 'Could not send the broadcast. The megaphone’s broken, try again.'));
}

// Relay messages already handled here, so each one is shown at most once.
if(!localStorage.getItem('__msgSeen')) localStorage.setItem('__msgSeen', JSON.stringify(msg.log.map(m => m.id).slice(0, 400)));
const msgSeenIds = new Set(Store.get('__msgSeen', []));
function msgSeen(id){
  if(msgSeenIds.has(id)) return true;
  msgSeenIds.add(id);
  Store.set('__msgSeen', [...msgSeenIds].slice(-400));
  return false;
}

// A message arrived from the relay (already checked by the main process).
function receiveMessage(message){
  if(message.readMarks) return applyReadMarks(message.readMarks);
  const channel = msg.channels.find(c => c.topic === message.topic);
  if(!message.broadcast && !channel) return;
  if(msgSeen(message.id)) return;   // handled already (before a restart, say)
  const inLog = msg.log.some(m => m.id === message.id);   // the history may have it already, synced from another device
  // Status and countdown lists update things quietly (moments.js); a countdown
  // list that comes with text ("New countdown: ...") is also shown as a message.
  if(message.kind === 'status') return receiveStatus(channel, message);
  if(message.kind === 'countdowns'){ receiveCountdowns(channel, message); if(!message.text) return; }
  const entry = {
    id: message.id, channelId: channel ? channel.id : '', channel: message.broadcast ? 'Announcement' : channel.name,
    from: message.from, text: message.text, ts: message.ts || Date.now(), broadcast: !!message.broadcast,
    nudge: message.kind === 'nudge',
  };
  // Sent from another of your devices: it's yours, so no badge, toast or sound.
  if(message.mine){
    if(!inLog) logMessage({ ...entry, from: 'You', mine: true });
    markChannelRead(entry.channelId);
    if(typeof refreshChats === 'function') refreshChats(true);
    pushIsland();
    return;
  }
  if(!inLog) logMessage(entry);
  // Arriving in the chat you have open in front of you: that's read already.
  if(channel && typeof openChat !== 'undefined' && openChat === channel.id && document.hasFocus() && document.querySelector('.page.active[data-page="messages"]')){
    markChannelRead(channel.id);
    if(typeof refreshChats === 'function') refreshChats(true);
    return;
  }
  addUnread(entry);
  if(shown('inbox', 'chats')) showToast(`${entry.from}: ${entry.text}`);   // quiet when Chats is hidden
  soundEvent('message', `${entry.from}: ${entry.text}`);
  // With the island off there's nothing on screen while PCC is hidden, so use a Windows notification.
  if(prefs().msgNotify && !prefs().islandEnabled && shown('inbox', 'chats')){
    try { new Notification(`${entry.from} · ${entry.channel}`, { body: entry.text }); } catch(e){ /* notifications unavailable */ }
  }
  pushIsland();
}

function markMessageRead(id){ dismissUnread(id ? { id } : {}); }

function clearMessageLog(){ msg.log = []; saveMessages(); dismissUnread(); renderMessagesSettings(); pushIsland(); }

function renderMessagesSettings(){
  const list = document.getElementById('msg-channels');
  if(!list) return;
  list.innerHTML = msg.channels.length ? msg.channels.map(c => `
    <div class="msg-channel">
      <div style="min-width:0; flex:1;">
        <div class="setting-name">${esc(c.name)}</div>
        <div class="msg-code">${esc(topicToCode(c.topic))}</div>
        ${(() => { const p = activePresence().filter(x => x.channelId === c.id); return p.length ? `<div class="msg-presence">${esc(p.map(x => `${x.from} is ${x.state === 'break' ? 'on a break' : 'focusing'}`).join(', '))}</div>` : ''; })()}
      </div>
      <label class="msg-share" title="People in this channel see when your focus timer is running and when it ends"><input type="checkbox" ${c.share ? 'checked' : ''} onchange="toggleChannelShare('${c.id}', this.checked)" /> Share focus status</label>
      <button class="btn" onclick="copyChannelCode('${c.id}')">Copy code</button>
      <button class="btn" onclick="removeChannel('${c.id}')">Leave</button>
    </div>`).join('')
    : `<div class="empty">${say('No channels yet. Create one and share its code, or join with a code someone gave you.', 'No channels yet, so no friends here (yet). Create one and share its code, or join with a code someone gave you.')}</div>`;

  document.getElementById('msg-compose').style.display = msg.channels.length ? '' : 'none';
  const select = document.getElementById('msg-compose-channel');
  const chosen = select.value;
  select.innerHTML = msg.channels.map(c => `<option value="${c.id}" ${c.id === chosen ? 'selected' : ''}>${esc(c.name)}</option>`).join('');

  document.getElementById('msg-broadcast').style.display = msg.canBroadcast ? '' : 'none';
  const nudges = document.getElementById('msg-nudges');
  if(document.activeElement !== nudges) nudges.value = nudgePhrases().join('\n');
  renderCountdowns(); // its "share with" list follows the channels

  const time = (ts) => new Date(ts).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', hour12: !use24Hour() });
  document.getElementById('msg-log').innerHTML = msg.log.length ? msg.log.map(m => `
    <div class="msg-item ${m.mine ? 'mine' : ''}">
      <div class="msg-meta">${esc(m.from)} · ${esc(m.channel)} · ${esc(time(m.ts))}</div>
      <div class="msg-body">${esc(m.text)}</div>
    </div>`).join('')
    : `<div class="empty">${say('Nothing yet.', 'Nothing yet. Crickets.', 'Nothing yet. Somebody start the bakchodi.')}</div>`;
  document.getElementById('msg-clear-btn').style.display = msg.log.length ? '' : 'none';
}

if(window.pcc && window.pcc.onMessage) window.pcc.onMessage(receiveMessage);
