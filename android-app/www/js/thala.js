/* ---------- No. 7 ---------- */
// A cyclist in a yellow No. 7 jersey rides a figure eight around the screen to a song,
// kicking up dust and sevens, with a wheelie now and then. With a photo of a rider (cut out,
// facing you), that rides instead: swaying and balancing no-hands, hopping now and then.
// Without one, a drawn cyclist (with a face picture, or a 7). Click or tap to close; it also ends with the song.
// The same file is in the PC app (renderer/js/thala.js); keep the two the same.
//   rideThala({ photo: 'rider.png', face: 'path/to/face.png', song: 'path/to/song.mp3', volume: 0.8, hint: 'Click anywhere to close' })

const THALA_LINES = ['Thala for a reason', '7', 'Captain Cool', 'Definitely not retiring', 'Helicopter shot incoming', 'Mahi way', 'Finishes off in style'];
const THALA_COLOURS = ['#F9CD05', '#FDB913', '#0A3A8C', '#FFFFFF'];

// The bike and rider, drawn facing right in a 200 x 150 box. Legs are drawn each frame (they pedal).
const THALA_SVG = `<svg viewBox="0 0 200 150" class="thala-bike" aria-hidden="true">
  <g class="thala-wheel" style="transform-origin:45px 112px"><circle cx="45" cy="112" r="30"/><path d="M45 82v60M15 112h60M24 91l42 42M66 91l-42 42"/></g>
  <g class="thala-wheel" style="transform-origin:155px 112px"><circle cx="155" cy="112" r="30"/><path d="M155 82v60M125 112h60M134 91l42 42M176 91l-42 42"/></g>
  <path class="thala-frame" d="M45 112L82 62L100 112ZM82 62L140 60L100 112M140 60L155 112M140 60L136 44h14M76 58h16"/>
  <path class="thala-leg far" d=""/>
  <path class="thala-arm" d="M100 30L118 44L143 46"/>
  <path class="thala-body" d="M84 58C86 40 92 28 104 22L114 26C110 40 104 52 98 60Z"/>
  <text x="95" y="49" class="thala-num">7</text>
  <path class="thala-leg near" d=""/>
  <g class="thala-crank" style="transform-origin:100px 112px"><path d="M86 112h28"/></g>
</svg>`;

function rideThala({ photo = '', face = '', song = '', volume = 0.8, hint = 'Click anywhere to close' } = {}){
  if(document.getElementById('thala')) return;
  const el = document.createElement('div');
  el.id = 'thala';
  el.innerHTML = `<div class="thala-seven">7</div><div class="thala-words"></div>
    <div class="thala-rider"><div class="thala-flip">${THALA_SVG}
      <div class="thala-head"><img alt="" /><span>7</span></div></div><img class="thala-photo" alt="" /></div>
    <div class="hint">${hint}</div>`;
  document.body.appendChild(el);

  const rider = el.querySelector('.thala-rider'), flip = el.querySelector('.thala-flip');
  const head = el.querySelector('.thala-head'), img = head.querySelector('img');
  const wheels = el.querySelectorAll('.thala-wheel'), crank = el.querySelector('.thala-crank');
  const legNear = el.querySelector('.thala-leg.near'), legFar = el.querySelector('.thala-leg.far');
  const words = el.querySelector('.thala-words'), num = el.querySelector('.thala-num');
  let shownFacing = 1;
  img.onerror = () => head.classList.add('no-face');
  if(face) img.src = face; else head.classList.add('no-face');
  const pic = el.querySelector('.thala-photo');
  if(photo){ pic.onload = () => rider.classList.add('photo'); pic.src = photo; }

  // The song. If it can't play, the ride still runs for 40 seconds.
  let audio = null;
  if(song){
    audio = new Audio(song);
    audio.volume = volume;
    audio.addEventListener('ended', close);
    audio.play().catch(() => { audio = null; });
  }

  let t = Math.PI / 2, last = performance.now(), spin = 0, wheelieUntil = 0, nextWheelie = last + 5000;
  let nextDust = 0, dustCount = 0, lastX = null, facing = 1, frame = 0, closed = false;
  const started = last;

  // A leg from the hip to the pedal, bending at the knee (thigh and shin 34 long).
  const leg = (path, angle) => {
    const hx = 90, hy = 58, px = 100 + 14 * Math.cos(angle), py = 112 + 14 * Math.sin(angle);
    const dx = px - hx, dy = py - hy, d = Math.min(Math.hypot(dx, dy), 67);
    const a = Math.atan2(dy, dx), bend = Math.acos(Math.min(1, d / 68));
    const kx = hx + 34 * Math.cos(a - bend), ky = hy + 34 * Math.sin(a - bend);
    path.setAttribute('d', `M${hx} ${hy}L${kx.toFixed(1)} ${ky.toFixed(1)}L${px.toFixed(1)} ${py.toFixed(1)}`);
  };

  function step(now){
    if(closed) return;
    const dt = Math.min(0.05, (now - last) / 1000); last = now;
    const W = window.innerWidth, H = window.innerHeight;
    const scale = Math.max(0.6, Math.min(1.5, Math.min(W, H) / 520));
    t += dt * 0.42;
    // A figure eight across the whole screen.
    const x = W / 2 + (W / 2 - 120 * scale) * Math.sin(t);
    const y = H / 2 + (H / 2 - 110 * scale) * 0.82 * Math.sin(2 * t);
    // speed in pixels a second, so small phone screens turn round as well as big ones
    const vx = lastX === null || !dt ? 1 : (x - lastX[0]) / dt, vy = lastX === null || !dt ? 0 : (y - lastX[1]) / dt;
    if(Math.abs(vx) > 12) facing = vx > 0 ? 1 : -1;
    lastX = [x, y];
    // Nose up going uphill, down going downhill (the picture is mirrored when riding left).
    let tilt = Math.max(-0.4, Math.min(0.4, Math.atan2(vy, Math.abs(vx) + 30) * 0.7));
    if(now > nextWheelie){ wheelieUntil = now + 1100; nextWheelie = now + 6000 + Math.random() * 3000; }
    if(now < wheelieUntil){ const p = 1 - (wheelieUntil - now) / 1100; tilt -= Math.sin(p * Math.PI) * 0.42; }
    const bob = Math.sin(now / 120) * 2.5;
    const isPhoto = rider.classList.contains('photo');
    if(isPhoto){
      // Facing you, arms out: sway to keep his balance, lean into the turn, a little hop now and then.
      const lean = Math.max(-0.14, Math.min(0.14, vx / 2400));
      const sway = Math.sin(now / 650) * 0.09 + Math.sin(now / 1700) * 0.05;
      const hop = now < wheelieUntil ? Math.sin((1 - (wheelieUntil - now) / 1100) * Math.PI) * 26 : 0;
      const s2 = scale * 1.2;
      rider.style.transform = `translate(${x - 100 * s2}px, ${y - 90 * s2 + bob - hop}px) scale(${s2})`;
      pic.style.transform = `rotate(${lean + sway}rad)`;
    } else {
      rider.style.transform = `translate(${x - 100 * scale}px, ${y - 75 * scale + bob}px) scale(${scale})`;
    }
    flip.style.transform = `scaleX(${facing}) rotate(${tilt}rad)`;
    if(facing !== shownFacing){   // the face and the 7 read the right way round both ways
      shownFacing = facing;
      head.style.transform = `scaleX(${facing})`;
      num.setAttribute('transform', facing < 0 ? 'translate(202 0) scale(-1 1)' : '');
    }

    spin += dt * 540;
    wheels.forEach(w => { w.style.transform = `rotate(${spin}deg)`; });
    crank.style.transform = `rotate(${spin * 0.6}deg)`;
    const pedal = spin * 0.6 * Math.PI / 180;
    leg(legNear, pedal); leg(legFar, pedal + Math.PI);

    // Dust from the back wheel, and every so often a 7.
    if(now > nextDust){
      nextDust = now + 90;
      const back = isPhoto ? x + (Math.random() - 0.5) * 16 * scale : x - facing * 55 * scale;
      const ground = isPhoto ? y + 104 * scale : y + 40 * scale;
      const puff = document.createElement('span');
      dustCount++;
      puff.className = dustCount % 14 === 0 ? 'thala-trail seven' : 'thala-trail';
      if(dustCount % 14 === 0) puff.textContent = '7';
      puff.style.left = back + 'px'; puff.style.top = ground + 'px';
      puff.style.setProperty('--dx', (-facing * (10 + Math.random() * 20)) + 'px');
      el.appendChild(puff);
      setTimeout(() => puff.remove(), 1000);
    }

    // A new line every few seconds, confetti now and then.
    const n = Math.floor((now - started) / 3600);
    if(n !== frame){
      frame = n;
      words.textContent = THALA_LINES[n % THALA_LINES.length];
      words.classList.remove('pop'); void words.offsetWidth; words.classList.add('pop');
      if(n % 3 === 0 && window.PCCConfetti) PCCConfetti.burst({ colors: THALA_COLOURS, count: 90, x: Math.random() * 0.6 + 0.2 });
    }
    if(!audio && now - started > 40000) return close();
    requestAnimationFrame(step);
  }

  function close(){
    if(closed) return;
    closed = true;
    el.classList.add('leaving');
    if(audio){
      const a = audio, v0 = a.volume, t0 = performance.now();
      const fade = setInterval(() => {
        const p = (performance.now() - t0) / 700;
        if(p >= 1){ clearInterval(fade); a.pause(); return; }
        a.volume = v0 * (1 - p);
      }, 40);
    }
    document.removeEventListener('keydown', onKey);
    setTimeout(() => el.remove(), 600);
  }
  const onKey = (e) => { if(e.key === 'Escape') close(); };
  document.addEventListener('keydown', onKey);
  el.addEventListener('click', close);

  words.textContent = THALA_LINES[0]; words.classList.add('pop');
  if(window.PCCConfetti) setTimeout(() => PCCConfetti.burst({ colors: THALA_COLOURS, count: 160 }), 200);
  requestAnimationFrame(step);
}
