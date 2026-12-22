// Calypso, PCC's living logo. Drawn with maths as a vector shape, so it is sharp at every size.
// (Same maths as the brand file "The living moon"; based on assets/logo/calypso-code, changed for PCC:
//  an app-driven loading screen that nobody can skip, the lean toward the pointer, identity colours.)
//
//   <calypso-mark identity>   near-black and moonlight, always (loading screen, island-style pills)
//   <calypso-mark>            takes the text colour around it (marks inside pages)
//
//   <calypso-mark size="28"></calypso-mark>            a still logo (draws once, costs nothing)
//   <calypso-mark size="64" mood="think"></calypso-mark>
//
//   const c = document.querySelector('calypso-mark');
//   c.mood = 'think';      // still | rest | think | listen | sleep
//   c.progress = 0.4;      // 0 to 1: fills to a full moon (focus timer, downloads); null goes back to still
//   c.level = 0.7;         // 0 to 1: how loud, while the mood is 'listen'
//   c.poke();              // one happy spin, then it settles
//
// It takes the text colour (CSS color). still, sleep, progress and poke stop by themselves. rest, think and
// listen keep redrawing until you change the mood, so in the dashboard use them only while something is
// really happening (endless animation makes WebView2 repaint every frame).
(() => {
  if (window.Calypso) return;
  const POSE = { A: 2.124, tw: 0.427, off: 0 }, TURN = Math.PI * 2;
  const STILL = 'M46.70 99.94C46.67 99.91 46.13 99.84 45.50 99.79C44.87 99.74 44.16 99.68 43.93 99.64C43.69 99.61 43.24 99.54 42.93 99.49C35.38 98.40 28.35 95.68 22.00 91.40C15.02 86.71 9.02 79.84 5.28 72.28C3.10 67.87 1.39 62.75 0.78 58.79C0.72 58.39 0.65 57.97 0.63 57.86C0.59 57.67 0.48 56.87 0.34 55.86C0.13 54.25 0.07 52.90 0.07 50.00C0.07 47.10 0.13 45.75 0.34 44.14C0.48 43.13 0.59 42.33 0.63 42.14C0.65 42.02 0.72 41.61 0.78 41.21C1.70 35.26 4.64 27.94 8.37 22.35C11.89 17.07 16.86 12.05 22.00 8.60C24.29 7.05 25.03 6.62 27.57 5.35C29.67 4.30 30.21 4.06 31.93 3.39C35.30 2.07 39.24 1.04 42.93 0.51C43.24 0.46 43.69 0.39 43.93 0.36C46.60 -0.04 53.40 -0.04 56.07 0.36C56.31 0.39 56.76 0.46 57.07 0.51C62.35 1.27 67.34 2.83 72.10 5.18C75.36 6.78 74.98 7.06 69.36 7.22C67.63 7.27 66.05 7.33 65.86 7.36C65.66 7.38 64.86 7.45 64.07 7.50C63.29 7.56 62.61 7.62 62.57 7.64C62.53 7.66 62.14 7.72 61.69 7.77C61.25 7.83 60.74 7.90 60.56 7.93C60.38 7.97 59.97 8.03 59.65 8.08C40.96 10.77 20.63 27.10 11.78 46.52C11.31 47.54 10.56 49.61 10.09 51.15C9.66 52.60 9.52 53.18 9.21 54.89C9.17 55.11 9.10 55.46 9.06 55.68C8.85 56.62 8.86 61.23 9.07 62.50C10.17 69.24 14.13 74.03 19.89 75.61C22.33 76.27 26.39 76.05 29.80 75.06C32.43 74.30 37.28 72.15 40.21 70.45C40.61 70.23 41.19 69.90 41.50 69.72C42.16 69.35 46.99 66.41 47.90 65.83C48.23 65.61 48.72 65.31 49.00 65.14C49.27 64.98 49.77 64.67 50.11 64.46C50.86 63.98 55.67 61.05 56.48 60.59C62.27 57.25 66.30 55.53 70.50 54.63C71.63 54.39 75.07 54.43 76.09 54.70C79.84 55.67 82.17 58.60 82.78 63.07C82.88 63.81 82.90 67.23 82.80 67.86C82.77 68.05 82.70 68.60 82.64 69.07C82.42 70.85 81.47 74.14 80.34 77.00C79.88 78.16 78.17 81.50 77.33 82.87C71.69 92.11 62.91 98.66 54.86 99.65C54.50 99.69 53.86 99.79 53.44 99.87C52.69 99.99 46.82 100.06 46.70 99.94Z';
  const STILL_SMALL = 'M46.70 99.94C46.67 99.91 46.13 99.84 45.50 99.79C44.87 99.74 44.16 99.68 43.93 99.64C43.69 99.61 43.24 99.54 42.93 99.49C35.38 98.40 28.35 95.68 22.00 91.40C15.02 86.71 9.02 79.84 5.28 72.28C3.10 67.87 1.39 62.75 0.78 58.79C0.72 58.39 0.65 57.97 0.63 57.86C0.59 57.67 0.48 56.87 0.34 55.86C0.13 54.25 0.07 52.90 0.07 50.00C0.07 47.10 0.13 45.75 0.34 44.14C0.48 43.13 0.59 42.33 0.63 42.14C0.65 42.02 0.72 41.61 0.78 41.21C1.70 35.26 4.64 27.94 8.37 22.35C11.89 17.07 16.86 12.05 22.00 8.60C24.29 7.05 25.03 6.62 27.57 5.35C29.67 4.30 30.21 4.06 31.93 3.39C35.30 2.07 39.24 1.04 42.93 0.51C43.24 0.46 43.69 0.39 43.93 0.36C46.60 -0.04 53.40 -0.04 56.07 0.36C56.31 0.39 56.76 0.46 57.07 0.51C61.43 1.14 66.19 2.49 70.00 4.18C70.72 4.50 73.89 6.08 74.82 6.58C76.11 7.28 76.69 7.96 76.25 8.24C76.15 8.30 73.27 8.36 69.86 8.36C66.44 8.37 63.51 8.41 63.36 8.46C63.20 8.50 62.63 8.58 62.10 8.64C61.56 8.69 61.02 8.75 60.88 8.78C60.75 8.80 60.35 8.87 60.00 8.91C56.12 9.45 51.02 10.92 47.00 12.68C46.03 13.10 42.49 14.85 41.79 15.26C41.39 15.49 40.84 15.80 40.56 15.96C32.34 20.63 23.14 29.42 17.64 37.86C15.73 40.79 15.68 40.87 14.22 43.73C8.93 54.10 8.69 63.63 13.56 69.75C18.89 76.46 28.09 76.21 40.46 69.03C40.76 68.85 41.24 68.58 41.54 68.41C42.63 67.80 46.57 65.39 47.93 64.50C48.32 64.25 49.12 63.73 49.71 63.36C50.30 62.99 51.01 62.54 51.29 62.36C51.56 62.18 52.19 61.79 52.67 61.48C53.16 61.18 53.94 60.70 54.39 60.41C66.26 52.97 74.18 50.68 79.37 53.21C82.79 54.88 84.50 58.44 84.49 63.86C84.49 66.22 84.35 67.55 83.91 69.43C81.13 81.18 72.84 92.30 63.29 97.08C59.00 99.23 55.43 100.00 49.77 100.00C48.12 100.00 46.74 99.97 46.70 99.94Z';   // a little bolder, for 32 px and below
  const { sin, cos, exp, abs, min, max, sqrt, hypot, round, ceil } = Math;

  const mul = (P, Q) => P.map(r => [0, 1, 2].map(j => r[0] * Q[0][j] + r[1] * Q[1][j] + r[2] * Q[2][j]));
  const X = t => [[1, 0, 0], [0, cos(t), -sin(t)], [0, sin(t), cos(t)]];
  const Y = t => [[cos(t), 0, sin(t)], [0, 1, 0], [-sin(t), 0, cos(t)]];
  const Z = t => [[cos(t), -sin(t), 0], [sin(t), cos(t), 0], [0, 0, 1]];
  const BASE = mul(Z(2.706), mul(Y(-1.264), X(-2.45)));

  // The shape: a ball split into light and dark by one wavy line, seen from the front.
  // Works out where the light part is on an N x N grid and traces its edge.
  const grids = {};
  function shape(N, p, spin, yaw, pitch) {
    const W = N + 1, K = W * W, h = 2 / (N - 4), V = grids[N] || (grids[N] = new Float32Array(K));
    const R = mul(mul(Y(yaw), X(pitch)), mul(mul(Z(-0.5), mul(Y(spin), Z(0.5))), BASE));
    for (let j = 0; j < W; j++) for (let i = 0; i < W; i++) {
      let v = -1;
      if (i && j && i < N && j < N) {
        let x = (i - 2) * h - 1, y = 1 - (j - 2) * h, z = 0;
        const r = hypot(x, y);
        if (r < 1) z = sqrt(1 - r * r); else { x /= r; y /= r; }
        const u = R[0][0] * x + R[1][0] * y + R[2][0] * z, w = R[0][1] * x + R[1][1] * y + R[2][1] * z, o = R[0][2] * x + R[1][2] * y + R[2][2] * z;
        const a = 3 * p.tw * o;
        v = o - p.A * ((u * u * u - 3 * u * w * w) * cos(a) - (3 * u * u * w - w * w * w) * sin(a)) - p.off;
      }
      V[j * W + i] = v;
    }
    const next = new Map(), at = new Map();
    for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) {
      const t = j * W + i, q = [V[t], V[t + 1], V[t + W + 1], V[t + W]];
      const n = (q[0] > 0) + (q[1] > 0) + (q[2] > 0) + (q[3] > 0);
      if (!n || n === 4) continue;
      const id = [t, K + t + 1, t + W, K + t], from = [[i, j, 1, 0], [i + 1, j, 0, 1], [i + 1, j + 1, -1, 0], [i, j + 1, 0, -1]];
      const out = [], back = [];
      for (let e = 0; e < 4; e++) {
        const f = q[e], g = q[(e + 1) % 4];
        if ((f > 0) === (g > 0)) continue;
        const l = f / (f - g), s = from[e];
        at.set(id[e], [s[0] + s[2] * l, s[1] + s[3] * l]);
        (f > 0 ? out : back).push(e);
      }
      for (const e of out) { let m = (e + 1) % 4; while (!back.includes(m)) m = (m + 1) % 4; next.set(id[e], id[m]); }
    }
    let d = '';
    while (next.size) {
      let k = next.keys().next().value, c = 'M';
      while (next.has(k)) {
        const u = at.get(k), m = next.get(k);
        d += c + ((u[0] - 2) * h * 50).toFixed(2) + ' ' + ((u[1] - 2) * h * 50).toFixed(2);
        c = 'L'; next.delete(k); k = m;
      }
      d += 'Z';
    }
    return d;
  }

  // PCC's own "Reduce motion" switch, or the system's.
  function calm() {
    if (document.documentElement.dataset.motion === 'reduced' || matchMedia('(prefers-reduced-motion: reduce)').matches) return true;
    try { return !!JSON.parse(localStorage.getItem('settings')).prefs.reduceMotion; } catch (e) { return false; }
  }

  // The lean toward the pointer (brand: "It leans toward your pointer"), for rest and think.
  const look = { tx: 0, ty: 0 };
  addEventListener('pointermove', e => { look.tx = max(-1, min(1, e.clientX / innerWidth * 2 - 1)); look.ty = max(-1, min(1, e.clientY / innerHeight * 2 - 1)); }, { passive: true });

  let ids = 0;
  class CalypsoMark extends HTMLElement {
    static get observedAttributes() { return ['size', 'mood']; }
    constructor() {
      super();
      this._mood = 'still'; this._fill = null; this.level = 0.5;
      this._p = { ...POSE }; this._spin = 0; this._home = 0; this._rate = 0; this._raf = 0;
      this._tick = this._tick.bind(this); this._mx = 0; this._my = 0;
    }
    connectedCallback() {
      if (!this._path) {
        const id = 'calypso-' + (++ids);
        const fill = this.hasAttribute('identity') ? '#E9EDF2' : 'currentColor';
        this.innerHTML = `<svg viewBox="0 0 100 100" aria-hidden="true" style="display:block;width:100%;height:100%"><clipPath id="${id}"><circle cx="50" cy="50" r="49.9"/></clipPath><path clip-path="url(#${id})" fill="${fill}"/></svg>`;
        this._path = this.querySelector('path[fill]');
        if (!this.style.display) this.style.display = 'inline-block';
      }
      this._resize(); this._rest(); this._wake();
    }
    disconnectedCallback() { cancelAnimationFrame(this._raf); this._raf = 0; }
    attributeChangedCallback(name, old, value) {
      if (name === 'mood') this.mood = value || 'still';
      else if (this._path) { this._resize(); if (!this._raf) this._rest(); }
    }
    _resize() {
      const s = parseFloat(this.getAttribute('size'));
      if (s) { this.style.width = this.style.height = s + 'px'; }
      this._px = s || this.clientWidth || 48;
      this._n = min(112, max(48, round(this._px * (window.devicePixelRatio || 1) * 0.6 / 8) * 8));
      this._bold = this._px <= 32 ? -0.15 : 0;
    }
    get mood() { return this._mood; }
    set mood(m) {
      if (!['still', 'rest', 'think', 'listen', 'sleep'].includes(m)) m = 'still';
      if (m === this._mood && this._fill === null) return;
      this._mood = m; this._fill = null; this._wake();
    }
    get progress() { return this._fill; }
    set progress(v) { this._fill = v === null ? null : min(1, max(0, Number(v) || 0)); this._wake(); }
    poke() { if (!calm()) { this._home = (round(this._spin / TURN) + 1) * TURN; this._poked = true; this._wake(); } }

    _target(s) {
      if (this._fill !== null) return { A: POSE.A, tw: POSE.tw, off: this._bold - 2.4 * this._fill, rate: 0 };
      switch (this._mood) {
        case 'rest': return { A: POSE.A + 0.16 * sin(s * 1.1), tw: POSE.tw, off: this._bold + 0.06 * sin(s * 1.1), rate: 0, on: true };
        case 'think': return { A: 2, tw: 0.6, off: this._bold, rate: 2.6, on: true };
        case 'listen': { const l = min(1, max(0, this.level)) * 2; return { A: 1.9 + l * (sin(s * 7.1) * sin(s * 2.3) + 0.5 * sin(s * 11.7)), tw: POSE.tw + 0.5 * l * sin(s * 4.2), off: this._bold, rate: 0, on: true }; }
        case 'sleep': return { A: POSE.A, tw: POSE.tw, off: 0.95, rate: 0 };
        default: return { A: POSE.A, tw: POSE.tw, off: this._bold, rate: 0 };
      }
    }
    _wake() {
      if (!this._path || !this.isConnected) return;
      if (calm()) { cancelAnimationFrame(this._raf); this._raf = 0; Object.assign(this._p, this._quiet()); this._spin = this._home = 0; this._rest(); return; }
      this._since = performance.now();
      if (!this._raf) { this._last = this._since; this._raf = requestAnimationFrame(this._tick); }
    }
    // Where a mood sits when nothing may move.
    _quiet() { const t = this._target(0); return { A: t.on ? POSE.A : t.A, tw: t.on ? POSE.tw : t.tw, off: t.off }; }
    // Nothing moving: at the resting pose use the hand-finished curve, else the last shape.
    _rest() {
      const p = this._p, home = abs(p.off - this._bold) < 0.004 && abs(p.A - POSE.A) < 0.01;
      this._path.setAttribute('d', home ? (this._bold ? STILL_SMALL : STILL) : shape(this._n, p, 0, 0, 0));
    }
    _tick(now) {
      const dt = min(0.05, max(0, (now - this._last) / 1000)), p = this._p, t = this._target((now - this._since) / 1000);
      this._last = now;
      const k = 1 - exp(-dt * (this._mood === 'listen' && this._fill === null ? 14 : 4.5));
      p.A += (t.A - p.A) * k; p.tw += (t.tw - p.tw) * k; p.off += (t.off - p.off) * k;
      if (t.rate) { this._rate += (t.rate - this._rate) * k; this._spin += this._rate * dt; }
      else {   // glide to the front again, like a spring
        const home = this._poked ? this._home : ceil((this._spin - 0.4) / TURN) * TURN;
        this._rate += (36 * (home - this._spin) - 12 * this._rate) * dt; this._spin += this._rate * dt;
        if (abs(home - this._spin) < 0.01 && abs(this._rate) < 0.1) { this._spin = this._rate = 0; this._poked = false; }
      }
      // lean toward the pointer while resting or thinking (and back to the front otherwise)
      const lean = t.on && this._mood !== 'listen' ? 0.42 : 0, q = now / 1000, kl = 1 - exp(-dt * 5);
      this._mx += ((lean ? look.tx * lean + 0.07 * sin(q * 0.8) : 0) - this._mx) * kl;
      this._my += ((lean ? look.ty * lean + 0.06 * sin(q * 0.63) : 0) - this._my) * kl;
      const leaning = abs(this._mx) > 0.002 || abs(this._my) > 0.002;
      const settled = !t.on && !this._poked && !leaning && this._spin === 0 && this._rate === 0 && abs(t.A - p.A) < 0.005 && abs(t.off - p.off) < 0.003 && abs(t.tw - p.tw) < 0.005;
      if (settled) { p.A = t.A; p.tw = t.tw; p.off = t.off; this._mx = this._my = 0; this._raf = 0; this._rest(); return; }
      this._path.setAttribute('d', shape(this._n, p, this._spin, this._mx, this._my));
      this._raf = requestAnimationFrame(this._tick);
    }
  }
  customElements.define('calypso-mark', CalypsoMark);

  // ---- The loading screen (#calypso-loading, the first thing in <body>) ----
  // The moon tumbles (think) while PCC opens or while a big change applies behind it, then settles into the
  // logo and fades. Nobody can skip it: that's the fun. PCC says when it's ready (Calypso.ready()), so the
  // pages are fully drawn underneath before it lifts; it shows for at least LEAST ms and never more than MOST.
  const OPEN_LEAST = 1400, CHANGE_LEAST = 900, MOST = 8000, SETTLE = 900, FADE = 320;
  let cover = null;   // { box, mark, began, least, lifting, timer }
  function box() {
    let b = document.getElementById('calypso-loading');
    if (!b) {
      b = document.createElement('div'); b.id = 'calypso-loading'; b.setAttribute('aria-hidden', 'true');
      b.innerHTML = '<calypso-mark identity size="112" mood="think"></calypso-mark>';
      document.body.appendChild(b);
    }
    return b;
  }
  function show(least) {
    if (cover && !cover.lifting) return cover;
    const b = box(); b.classList.remove('gone'); b.style.display = '';
    const mark = b.querySelector('calypso-mark'); mark.mood = 'think';
    if (cover) clearTimeout(cover.timer);
    cover = { box: b, mark, began: performance.now(), least, lifting: false };
    cover.timer = setTimeout(() => lift(true), MOST);   // never stands in the way if something goes wrong
    return cover;
  }
  function lift(force) {
    const c = cover; if (!c || c.lifting) return;
    const wait = force ? 0 : max(0, c.least - (performance.now() - c.began));
    setTimeout(() => {
      if (c !== cover || c.lifting) return;
      c.lifting = true; clearTimeout(c.timer);
      c.mark.mood = 'still';                      // settles into the logo...
      setTimeout(() => {                          // ...then fades away
        c.box.classList.add('gone');
        setTimeout(() => { if (cover === c) { c.box.style.display = 'none'; cover = null; } }, FADE);
      }, calm() ? 150 : SETTLE);
    }, wait);
  }
  // PCC is drawn: lift it (after two frames, so the page under it has painted).
  function ready() { requestAnimationFrame(() => requestAnimationFrame(() => lift(false))); }
  // A big change: the cover goes up in the same moment the change applies underneath (so whatever runs
  // right after still happens in order, and the screen never shows the half-redrawn page), then lifts once
  // the pages are drawn. Returns what apply returns (a promise if apply is async).
  function change(apply) {
    show(CHANGE_LEAST);
    let out;
    try { out = apply(); } finally { Promise.resolve(out).finally(ready); }
    return out;
  }
  // Coming back after a long time away (PCC hidden or in the background for 5+ minutes) is an opening too.
  let hiddenAt = 0;
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) { hiddenAt = Date.now(); return; }
    if (hiddenAt && Date.now() - hiddenAt > 5 * 60000 && document.getElementById('calypso-loading')) { show(OPEN_LEAST); setTimeout(ready, 400); }
  });
  // Opening: the box is already in the page and waits for PCC's ready().
  if (document.getElementById('calypso-loading')) show(OPEN_LEAST);

  window.Calypso = { path: STILL, smallPath: STILL_SMALL, ready, change, busy: () => !!cover };
})();
