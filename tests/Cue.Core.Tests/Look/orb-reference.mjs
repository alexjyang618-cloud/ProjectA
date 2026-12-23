// Writes orb-reference.json: what the approved drawing (cueorb.js) does in many situations, for OrbReferenceTests.
// Run it here with:  node orb-reference.mjs
import { readFileSync, writeFileSync } from 'node:fs';
import vm from 'node:vm';

const here = (name) => new URL(name, import.meta.url);
const LOOKS = { Rest: 'idle-blink', Listening: 'listen', Thinking: 'reasoning', Reading: 'searching-lighthouse', Searching: 'searching', Clicking: 'using', Typing: 'using-type', Working: 'working', Command: 'working-gyro', Scene: 'background-spiral', Slow: 'retrying', Waiting: 'waiting' };
const ALL = Object.keys(LOOKS);

// ---- the drawing, in a browser that is not there ----
const source = readFileSync(here('cueorb.js'), 'utf8');
// The drawing pretends that somebody talks. Here the level comes from outside, as in the app.
const wired = source.replace(/const said = .*;/, 'const said = () => window.loud;');
if (wired === source) throw new Error('said() was not found');
const pen = new Proxy({}, { get: () => () => {}, set: () => true });
const window = { loud: 0, devicePixelRatio: 1 };
vm.runInNewContext(wired, {
  window, matchMedia: () => ({ matches: false }), requestAnimationFrame: () => 0, cancelAnimationFrame: () => {},
  IntersectionObserver: class { observe() {} disconnect() {} },
});

/** An orb that writes down what is done to it, and what it shows when asked. */
function record(name, start) {
  window.loud = 0;
  const orb = window.CueOrb.mount({ getContext: () => pen }, { size: 60, look: LOOKS[start] }), did = [];
  let level = 0, loud = 0, shots = 0;
  return {
    name, start, did,
    set(look) { orb.set(LOOKS[look]); did.push({ set: look }); },
    level(x) { level = +x.toFixed(3); did.push({ level }); },
    step(ms, times = 1) {
      for (let i = 0; i < times; i++) { loud += (level - loud) * (1 - Math.exp(-ms / (level > loud ? 45 : 160))); window.loud = loud; orb.step(ms); }
      did.push({ step: ms, times });
    },
    /** Every tenth dot in full, and of all dots the sums with a weight each, so that no two can be mistaken for each other. */
    shot() {
      const dots = orb.dots().map((d) => ({ ...d, a: Math.min(1, Math.max(0, d.a)) })), from = shots++ % 10, sums = [0, 0, 0, 0];
      dots.forEach((d, i) => [d.x, d.y, d.r, d.a].forEach((v, k) => { sums[k] += v * (i + 1); }));
      did.push({ from, dots: dots.filter((_, i) => i % 10 === from).flatMap((d) => [d.x, d.y, d.r, d.a]).map((v) => +v.toFixed(9)), sums: sums.map((v) => +v.toFixed(6)) });
    },
  };
}
const runs = [], run = (name, start, what) => { const r = record(name, start); what(r); runs.push({ name: r.name, start: r.start, did: r.did }); };
/** A voice, 30 values a second. */
const talk = (r, ms) => { for (let t = 0; t < ms; t += 32) { r.level(Math.abs(Math.sin(t / 130) * Math.sin(t / 47 + 1))); r.step(16, 2); } };

// ---- the situations ----
for (const look of ALL) run(`starts with ${look}`, look, (r) => { r.shot(); r.step(16, 20); r.shot(); });

// Every other look from each of these, and back.
for (const from of ['Listening', 'Thinking', 'Clicking', 'Typing', 'Searching']) run(`from ${from}`, from, (r) => {
  if (from === 'Listening') talk(r, 500); else r.step(16, 40);
  for (const to of ALL) {
    if (to === from) continue;
    r.set(to); r.step(16, 13); r.shot(); r.step(16, 30);
    r.set(from); if (from === 'Listening') talk(r, 224); else r.step(16, 14);
    r.shot(); r.step(16, 27);
  }
});

// Long enough for every look to come round, at an uneven pace.
for (const look of ALL) run(`${look} for 9 s`, look === 'Rest' ? 'Slow' : 'Rest', (r) => {
  r.set(look); r.level(0.7);
  for (let i = 0; i < 6; i++) { r.step(7, 20); r.step(33, 20); r.step(16, 37); r.step(50.5, 2); r.shot(); }
});

// A new look before the last one is there.
let seed = 7;
const next = (n) => { seed = (seed * 1103515245 + 12345) % 2147483648; return Math.floor(seed / 65536) % n; };
run('interrupted', 'Listening', (r) => {
  for (let i = 0; i < 60; i++) { r.set(ALL[next(ALL.length)]); r.level(next(100) / 100); r.step(16, 1 + next(16)); if (i % 2) r.shot(); }
});

writeFileSync(here('orb-reference.json'), '[\n' + runs.map((r) => JSON.stringify(r)).join(',\n') + '\n]\n');
console.log(`${runs.length} runs, ${runs.reduce((n, r) => n + r.did.filter((d) => d.dots).length, 0)} moments`);
