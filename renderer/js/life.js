/* ---------- Life (Habits & Weather) ---------- */
function addHabit(){
  const name = document.getElementById('habit-input').value.trim();
  if(!name) return;
  state.habits.list.push({id:uid(), name:name});
  document.getElementById('habit-input').value=''; Store.set('habits', state.habits); renderHabits();
}
// Streaks are worked out from the habit log, which is keyed by date.
//   current: consecutive days ending today (or yesterday, if today isn't
//            ticked yet, so a streak isn't shown as broken mid-day)
//   best:    the longest run ever recorded
function habitStreaks(habitId){
  const done = Object.keys(state.habits.log).filter(d => state.habits.log[d] && state.habits.log[d][habitId]).sort();
  const doneSet = new Set(done);
  const dayBefore = (ds) => { const d = parseLocalDate(ds); d.setDate(d.getDate() - 1); return todayStr(d); };

  let cursor = todayStr();
  if(!doneSet.has(cursor)) cursor = dayBefore(cursor);
  let current = 0;
  while(doneSet.has(cursor)){ current++; cursor = dayBefore(cursor); }

  let best = 0, run = 0, prev = null;
  for(const d of done){
    run = prev && dayBefore(d) === prev ? run + 1 : 1;
    if(run > best) best = run;
    prev = d;
  }
  return { current, best };
}

// Tick (or untick) a habit for a day. Reaching 7, 10 or 30 days in a row is a moment
// for Sounds and actions (sounds.js) and, at 10, a surprise (eggs.js).
function toggleHabitDay(ds, habitId){
  if(!state.habits.log[ds]) state.habits.log[ds] = {};
  const on = state.habits.log[ds][habitId] = !state.habits.log[ds][habitId];
  Store.set('habits', state.habits); renderHabits();
  if(!on) return;
  const { current } = habitStreaks(habitId);
  const habit = state.habits.list.find(h => h.id === habitId);
  if([7, 10, 30].includes(current)){
    soundEvent('streak-' + current, `${habit ? habit.name : 'A habit'}: ${current} days in a row`);
    if(current === 10 && typeof eggStreak === 'function') eggStreak(habit);
  }
}

function habitStreakCell(habitId){
  const { current, best } = habitStreaks(habitId);
  return `<td class="habit-streak ${current >= 3 ? 'hot' : ''}"><b>${current}</b> ${current === 1 ? 'day' : 'days'}${best > current ? `<span>best ${best}</span>` : ''}</td>`;
}

function renderHabits(){
  const table = document.getElementById('habit-table');
  if(!state.habits.list.length){ table.innerHTML = `<tr><td class="empty">${say('No habits yet.', 'No habits yet. Even “drink water” counts, bro.', 'Zero habits. Your future self is judging you a little.', 'No habits yet. Start small, like waking up before noon.')}</td></tr>`; return; }
  
  const days = Array.from({length:7}, (_,i) => { let d=new Date(); d.setDate(d.getDate()-(6-i)); return d; });
  const head = '<tr><th></th>' + days.map(d => `<th>${d.toLocaleDateString(undefined,{weekday:'narrow'})}</th>`).join('') + '<th class="habit-streak-head">Streak</th></tr>';
  
  const rows = state.habits.list.map(h => {
    const cells = days.map(d => {
      const ds = todayStr(d);
      const on = state.habits.log[ds] && state.habits.log[ds][h.id];
      return `<td><span class="hcell ${on?'on':''}" onclick="toggleHabitDay('${ds}', '${h.id}')"></span></td>`;
    }).join('');
    return `<tr>
      <td class="habit-name">${esc(h.name)} <button class="btn-icon" style="background:transparent; border:none; padding:0 4px;" onclick="state.habits.list=state.habits.list.filter(x=>x.id!=='${h.id}'); Store.set('habits', state.habits); renderHabits();">&times;</button></td>
      ${cells}
      ${habitStreakCell(h.id)}
    </tr>`;
  }).join('');
  table.innerHTML = head + rows;
}

function loadWeather(force){
  const city = state.settings.weatherCity;
  const wb = document.getElementById('weather-body');
  if(!city){ wb.innerHTML = `<div class="empty">${say('Set a city in Settings.', 'Set a city in Settings. I’m good, but not psychic.', 'Set a city in Settings, yaar. Where do you even live?')}</div>`; return; }
  if(force || !wb.textContent.trim()) wb.innerHTML = '<div class="skel skel-big"></div><div class="skel skel-line" style="width:55%; margin-top:10px;"></div>';
  
  fetch(`https://geocoding-api.open-meteo.com/v1/search?name=${encodeURIComponent(city)}&count=1`)
    .then(r => r.json())
    .then(d => {
      if(!d.results) throw new Error('City not found');
      return fetch(`https://api.open-meteo.com/v1/forecast?latitude=${d.results[0].latitude}&longitude=${d.results[0].longitude}&current_weather=true`);
    })
    .then(r => r.json())
    .then(d => {
      const cw = d.current_weather;
      wb.innerHTML = `
        <div class="weather-temp">${Math.round(cw.temperature)}&deg;</div>
        <div class="weather-meta">${esc(city)} · Wind ${Math.round(cw.windspeed)} km/h</div>`;
    }).catch(() => wb.innerHTML = `<div class="empty">${say('Weather is unavailable right now.', 'Weather is unavailable right now. Just look out the window, bro.', 'Weather is unavailable right now. The clouds left me on read.')}</div>`);
}

/* ---------- Aesthetic Widget ---------- */
function shrinkPicture(url){
  return new Promise(done => {
    const img = new Image();
    img.onload = () => {
      const k = Math.min(1, 1600 / Math.max(img.width, img.height));
      if(k === 1 && url.length < 400000) return done(url);
      const c = document.createElement('canvas'); c.width = Math.round(img.width * k); c.height = Math.round(img.height * k);
      c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
      done(c.toDataURL('image/jpeg', 0.82));
    };
    img.onerror = () => done(url);
    img.src = url;
  });
}
function handleImageUpload(files){
  if(!files.length) return;
  const reader = new FileReader();
  reader.onload = async e => {
    // Shrunk to screen size first: the pictures live in the page's storage, which only holds about 10 MB.
    const url = await shrinkPicture(e.target.result);
    state.images.push(url);
    if(!Store.set('images', state.images)){
      state.images.pop();
      showToast(say('No room for more pictures. Remove one first.', 'No room left for more pictures, bro. Delete one first.', 'Storage is full. Something has to go.'));
      return;
    }
    currentImageIdx = state.images.length - 1;
    updateAestheticWidget();
  };
  reader.readAsDataURL(files[0]);
}
function shuffleAesthetics(){
  if(state.images.length > 0) currentImageIdx = (currentImageIdx + 1) % state.images.length;
  showNextQuote(); // picks the quote and redraws (quotes.js)
}
function updateAestheticWidget(){
  document.getElementById('widget-quote-text').textContent = `“${currentWidgetQuote}”`;
  document.getElementById('widget-quote-author').textContent = currentWidgetAuthor;
  if(state.images.length > 0) {
    document.getElementById('widget-img').style.backgroundImage = `url('${state.images[currentImageIdx]}')`;
  }
}
