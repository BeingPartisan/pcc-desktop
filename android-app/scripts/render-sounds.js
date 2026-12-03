// Renders PCC's built-in sounds (made with Web Audio in renderer/js/sounds.js on
// the computer) into small WAV files for the phone, so the app and the
// background charger watcher (PowerService.java) play exactly the same sounds.
//   node scripts/render-sounds.js        -> www/sounds/<id>.wav
// Run it again only if the sounds in renderer/js/sounds.js change.
const fs = require('fs');
const path = require('path');

const RATE = 44100;

function makeBuffer(seconds){ return new Float32Array(Math.ceil(seconds * RATE)); }

// One oscillator note, like tone() on the computer: 15 ms rise, then an exponential fade.
// freq can be a number or { from, to, over } for a sweep.
function tone(buf, freq, start, length, type = 'sine', level = 0.2){
  const f0 = typeof freq === 'number' ? freq : freq.from;
  let phase = 0;
  const end = start + length + 0.05;
  for(let i = Math.floor(start * RATE); i < Math.min(buf.length, end * RATE); i++){
    const t = i / RATE - start;
    let f = f0;
    if(typeof freq === 'object') f = t >= freq.over ? freq.to : freq.from * Math.pow(freq.to / freq.from, t / freq.over);
    phase = (phase + f / RATE) % 1;
    let v;
    if(type === 'sine') v = Math.sin(2 * Math.PI * phase);
    else if(type === 'square') v = phase < 0.5 ? 1 : -1;
    else if(type === 'sawtooth') v = 2 * phase - 1;
    else v = 1 - 4 * Math.abs(phase - 0.5);   // triangle
    let g;
    if(t < 0.015) g = level * t / 0.015;
    else if(t <= length) g = level * Math.pow(0.0001 / level, (t - 0.015) / (length - 0.015));
    else g = 0;
    buf[i] += v * g;
  }
}

const SOUNDS = {
  chime(){ const b = makeBuffer(1.1); tone(b, 880, 0, 0.9); tone(b, 1320, 0.12, 0.9, 'sine', 0.12); return b; },
  pop(){ const b = makeBuffer(0.2); tone(b, { from: 600, to: 1200, over: 0.08 }, 0, 0.12, 'sine', 0.3); return b; },
  power(){ const b = makeBuffer(0.9); tone(b, { from: 220, to: 880, over: 0.4 }, 0, 0.5, 'sawtooth', 0.08); tone(b, 1046, 0.42, 0.4, 'triangle', 0.15); return b; },
  level(){ const b = makeBuffer(0.7); [523, 659, 784, 1046].forEach((f, i) => tone(b, f, i * 0.09, 0.35, 'square', 0.07)); return b; },
  tada(){ const b = makeBuffer(1.25); tone(b, 392, 0, 0.15, 'triangle', 0.18); tone(b, 523, 0.12, 0.15, 'triangle', 0.18); [659, 784, 1046].forEach(f => tone(b, f, 0.26, 0.9, 'triangle', 0.12)); return b; },
  // Noise through a band-pass filter sweeping 300 -> 3000 Hz.
  whoosh(){
    const len = 0.6, b = makeBuffer(len);
    let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
    for(let i = 0; i < b.length; i++){
      const t = i / RATE;
      const x = (Math.random() * 2 - 1) * Math.sin(Math.PI * i / b.length);
      const fc = 300 * Math.pow(10, t / len), w = 2 * Math.PI * fc / RATE, alpha = Math.sin(w) / (2 * 1.2);
      const a0 = 1 + alpha;
      const y = (alpha * x - alpha * x2 - (-2 * Math.cos(w)) * y1 - (1 - alpha) * y2) / a0;
      x2 = x1; x1 = x; y2 = y1; y1 = y;
      b[i] = y * 0.35;
    }
    return b;
  },
  uhoh(){ const b = makeBuffer(0.75); tone(b, 523, 0, 0.25, 'triangle', 0.18); tone(b, 392, 0.22, 0.45, 'triangle', 0.18); return b; },
};

function wav(samples){
  const data = Buffer.alloc(samples.length * 2);
  samples.forEach((s, i) => data.writeInt16LE(Math.round(Math.max(-1, Math.min(1, s)) * 32767), i * 2));
  const head = Buffer.alloc(44);
  head.write('RIFF', 0); head.writeUInt32LE(36 + data.length, 4); head.write('WAVE', 8);
  head.write('fmt ', 12); head.writeUInt32LE(16, 16); head.writeUInt16LE(1, 20); head.writeUInt16LE(1, 22);
  head.writeUInt32LE(RATE, 24); head.writeUInt32LE(RATE * 2, 28); head.writeUInt16LE(2, 32); head.writeUInt16LE(16, 34);
  head.write('data', 36); head.writeUInt32LE(data.length, 40);
  return Buffer.concat([head, data]);
}

const out = path.join(__dirname, '..', 'www', 'sounds');
fs.mkdirSync(out, { recursive: true });
for(const [id, make] of Object.entries(SOUNDS)){
  fs.writeFileSync(path.join(out, id + '.wav'), wav(make()));
  console.log('wrote', id + '.wav');
}
