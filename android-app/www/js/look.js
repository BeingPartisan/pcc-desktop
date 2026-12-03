/* ---------- PCC for Android: colour themes ---------- */
// The same themes as PCC on the computer (renderer/js/themes.js), dark versions:
// the page, cards and text, a main colour (the accent) and a second one, and the
// theme's own red / amber / blue for overdue, soon and info, picked so a warning
// never looks like the theme's own colour.
//
// The theme is this phone's own (like on the computer, it isn't synced).
// Store '__palette': a theme id, or 'custom' (the single colour from the dots,
// which does sync). New installs start on Partisan; phones that had PCC before
// keep the colour they picked until they choose a theme.
//   [page, card, text, dim text, accent, second colour, red, amber, blue]

const THEMES = {
  partisan: { name: 'Partisan', desc: 'Red and gold',              c: ['#140D0E', '#1F1415', '#F4E9E9', '#A69293', '#E5484D', '#E9B949', '#FF7A85', '#F4B860', '#86C6FF'] },
  midnight: { name: 'Midnight', desc: 'Indigo and violet',         c: ['#0F1020', '#171932', '#E8E8F5', '#9796B0', '#8B8CF6', '#C4A7FF', '#FF6B7A', '#F5B95F', '#5FD0E8'] },
  sakura:   { name: 'Sakura',   desc: 'Soft pink and plum',        c: ['#17111A', '#22182A', '#F3E8F0', '#A897A6', '#F4A6C6', '#B98BD9', '#FF6A3D', '#F2C14E', '#7CC4F5'] },
  ocean:    { name: 'Ocean',    desc: 'Teal and blue',             c: ['#0B1418', '#122128', '#E3F1F3', '#8CA3A8', '#5CC8C2', '#6FA8FF', '#FF6B6B', '#FFB547', '#B49CFF'] },
  forest:   { name: 'Forest',   desc: 'Sage and birch',            c: ['#0F1511', '#18211A', '#E7EFE4', '#94A390', '#9CCB8A', '#C9B79C', '#FF7A70', '#FF9F43', '#7FB7E8'] },
  sunset:   { name: 'Sunset',   desc: 'Peach and dusk lavender',   c: ['#18110F', '#241915', '#F6EBE6', '#A9958D', '#FFAE87', '#B7A3F5', '#FF4D5E', '#F5D04C', '#7CC4F5'] },
  classic:  { name: 'Classic',  desc: 'The original lime, softened', c: ['#101112', '#18191B', '#EDEEEA', '#8F9199', '#B9E36A', '#86C6FF', '#FF7A85', '#F4B860', '#86C6FF'] },
};
const THEME_ORDER = ['partisan', 'midnight', 'sakura', 'ocean', 'forest', 'sunset', 'classic', 'custom'];

if(Store.get('__palette', null) == null) Store.set('__palette', FIRST_RUN ? 'partisan' : 'custom');
const currentPalette = () => { const id = Store.get('__palette', 'partisan'); return id === 'custom' || THEMES[id] ? id : 'partisan'; };

function hexToHsl(hex){
  const n = parseInt(hex.slice(1), 16);
  const r = (n >> 16 & 255) / 255, g = (n >> 8 & 255) / 255, b = (n & 255) / 255;
  const max = Math.max(r, g, b), min = Math.min(r, g, b), l = (max + min) / 2, d = max - min;
  if(!d) return [0, 0, l];
  const s = d / (1 - Math.abs(2 * l - 1));
  const h = max === r ? ((g - b) / d + 6) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [h * 60, s, l];
}
const hueGap = (a, b) => { const d = Math.abs(a - b) % 360; return Math.min(d, 360 - d); };

// Red / amber / blue that stay clear of one chosen colour.
function warningColoursFor(accent){
  const [h, s] = hexToHsl(accent);
  const vivid = s > 0.25;
  let red = '#FF7A85', amber = '#F4B860', blue = '#86C6FF';
  if(vivid && hueGap(h, 355) < 30) red = '#FF6A3D';
  if(vivid && hueGap(h, 35) < 25) amber = '#F5D04C';
  if(vivid && hueGap(h, 210) < 25) blue = '#B49CFF';
  return [red, amber, blue];
}

// The accent everything uses right now.
function currentAccent(){
  const id = currentPalette();
  return id === 'custom' ? (data.settings.prefs.accent || '#C9F26C') : THEMES[id].c[4];
}

function applyLook(){
  const root = document.documentElement.style;
  const id = currentPalette();
  const accent = currentAccent();
  let c;
  if(id === 'custom'){
    // The standard dark look with your colour, warnings kept clear of it.
    c = ['#0D0D0F', '#16161A', '#F3F2EE', '#7E7D86', accent, accent, ...warningColoursFor(accent)];
  } else c = THEMES[id].c;
  const [bg, card, ink, dim, , second, red, amber, blue] = c;
  root.setProperty('--bg', bg);
  root.setProperty('--card', card);
  root.setProperty('--card-2', `color-mix(in srgb, ${card} 86%, ${ink})`);
  root.setProperty('--line', `color-mix(in srgb, ${ink} 9%, transparent)`);
  root.setProperty('--ink', ink);
  root.setProperty('--ink-2', `color-mix(in srgb, ${ink} 55%, ${dim})`);
  root.setProperty('--ink-3', dim);
  root.setProperty('--accent', accent);
  root.setProperty('--accent-ink', inkFor(accent));
  root.setProperty('--accent-2', second);
  root.setProperty('--hot', red);
  root.setProperty('--warn', amber);
  root.setProperty('--info', blue);
  document.body.style.background = bg;
}

function setPalette(id){
  Store.set('__palette', id);
  render(true);
}

function renderThemePicker(){
  const el = document.getElementById('theme-picker');
  if(!el) return;
  const current = currentPalette();
  el.innerHTML = THEME_ORDER.map(id => {
    let sw, name, desc;
    if(id === 'custom'){ const a = data.settings.prefs.accent || '#C9F26C'; name = 'Custom'; desc = 'One colour of your own'; sw = ['#0D0D0F', '#16161A', a, a]; }
    else { const t = THEMES[id]; name = t.name; desc = t.desc; sw = [t.c[0], t.c[1], t.c[4], t.c[5]]; }
    return `<button class="theme-card ${current === id ? 'on' : ''}" onclick="setPalette('${id}')"><span class="theme-swatch">${sw.map(col => `<i style="background:${col}"></i>`).join('')}</span><b>${name}</b><small>${desc}</small></button>`;
  }).join('');
  // The colour dots belong to Custom.
  document.getElementById('custom-colour').hidden = current !== 'custom';
}
