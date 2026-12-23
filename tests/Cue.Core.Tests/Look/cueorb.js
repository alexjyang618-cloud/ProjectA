/* Cue orb: one set of dots that rearranges itself from state to state.
   The looks (walk, lens, beam, ring, comet, arrow, blink, spiral arms) are adapted from Thinking Orbs 0.1.2, @yogesharc/thinking-orbs.
MIT License

Copyright (c) 2026 Yogesh

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/
(function () {
  const TAU = Math.PI * 2, GOLDEN = Math.PI * (3 - Math.sqrt(5)), RAD = Math.PI / 180;
  const clamp = (x) => (x < 0 ? 0 : x > 1 ? 1 : x);
  const ease = (x) => (1 - Math.cos(Math.PI * clamp(x))) / 2;
  const hash = (n) => { const s = Math.sin(n * 127.1) * 43758.5453; return s - Math.floor(s); };
  const far = (a, b) => (a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2;

  // ---- where dots can be ----
  /** Dots that leave the sphere together to draw a shape. Always the same number, so one shape turns into the other. */
  const CREW = 24;
  const ball = (n) => Array.from({ length: n }, (_, i) => { const y = 1 - (2 * (i + 0.5)) / n, r = Math.sqrt(1 - y * y), th = i * GOLDEN; return [r * Math.cos(th), y, r * Math.sin(th)]; });
  function wind(count) {
    const g = Math.sqrt((4 * Math.PI) / count), n = 8, along = 0.6 * g, out = [];
    for (let m = 0; m < n; m++) {
      const room = m ? m & -m : n, lim = Math.min(85 * RAD, Math.acos(Math.min(1, (g * n) / (TAU * room))));
      for (let lat = -lim + ((m * 0.618) % 1) * along; lat <= lim; lat += along / Math.sqrt(1 + Math.cos(lat) ** 2)) {
        const lon = (m / n) * TAU - lat; out.push([Math.cos(lat) * Math.cos(lon), Math.sin(lat), Math.cos(lat) * Math.sin(lon)]);
      }
    }
    return out;
  }
  /** Eight spiral arms of exactly as many dots as the ball has, each given to the dot of the ball that is nearest. */
  function arms(pts) {
    const n = pts.length; let best = null;
    for (let c = n * 0.7; c < n * 1.5; c += 0.25) { const a = wind(c); if (a.length >= n && (!best || a.length < best.length)) best = a; if (a.length === n) break; }
    while (best.length > n) best.splice(Math.floor(hash(best.length) * best.length), 1);
    return pair(n, n, (i, j) => far(pts[i], best[j])).map((j) => best[j]);
  }
  /** Gives each of `a` things one of `b` places, nearest pairs first. */
  function pair(a, b, cost) {
    const all = [], got = new Array(a).fill(-1), taken = new Uint8Array(b);
    for (let i = 0; i < a; i++) for (let j = 0; j < b; j++) { const c = cost(i, j); if (c < Infinity) all.push([c, i, j]); }
    all.sort((p, q) => p[0] - q[0]);
    for (const [, i, j] of all) if (got[i] < 0 && !taken[j]) { got[i] = j; taken[j] = 1; }
    return got;
  }
  /** The arrow of a mouse pointer: rows of dots, x right and y down from its tip. */
  const CURSOR = [[0], [0, 1], [0, 1, 2], [0, 1, 2, 3], [0, 1, 2, 3, 4], [0, 1, 2, 3], [0, 2.3, 3.3], [2.8, 3.8]].flatMap((row, y) => row.map((x) => [x * 0.148, y * 0.148]));
  /** Three lines of words, one dot a letter, in the order they are typed. */
  const TEXT = ['xxxx xxxx', 'xxx xxxxxx', 'xxxx xxx'].flatMap((line, row) => [...line].flatMap((c, col) => (c === 'x' ? [[-0.57 + col * 0.127, 0.34 - row * 0.34]] : [])));

  // ---- how the ball turns: one turn that goes on from state to state, only its pace changes ----
  const TURN = { idle: 6500, listen: 6500, blink: 13000, working: 3000, gyro: 3000, thinking: 6500, reading: 13000, searching: 13000, spiral: 13000, slow: 0, waiting: 13000, clicking: 60000, typing: 60000, ring: 13000 };
  const spring = (x) => 1 - Math.exp(-4.5 * x) * Math.cos(3 * Math.PI * x) - x * Math.exp(-4.5);
  function rewind(t) {
    const w = TAU / 9000, P = 3200, k = Math.floor(t / P), u = t - k * P, back = 1260 * w, on = 2200 * w; let a;
    if (u < 2000) a = u * w; else if (u < 2200) { const x = (u - 2000) / 200; a = (2000 + 200 * (x - (x * x) / 2)) * w; } else if (u < 3000) a = 2100 * w - back * spring((u - 2200) / 800); else { const x = (u - 3000) / 200; a = 2100 * w - back + 100 * x * x * w; }
    return k * (on - back) + a;
  }

  // ---- what moves over it ----
  const spot = (k) => { const phi = k * 2.45 + hash(k) * 1.5, th = (15 + 30 * hash(k + 0.5)) * RAD; return [Math.sin(th) * Math.cos(phi), Math.sin(th) * Math.sin(phi), Math.cos(th)]; };
  const slide = (a, b, e) => { const v = a.map((x, j) => x + (b[j] - x) * e), n = Math.hypot(...v); return v.map((x) => x / n); };
  const lensAt = (t) => { const k = Math.floor(t / 1800), u = t / 1800 - k; return slide(spot(k), spot(k + 1), u < 0.4 ? ease(u / 0.4) : 1); };
  const TAP = 1500, tipOf = (p) => [-0.28 + 0.26 * p[0], 0.5 + 0.2 * p[1]];
  function tapAt(t) {
    const k = Math.floor(t / TAP), u = t / TAP - k, a = tipOf(spot(k + 57)), b = tipOf(spot(k + 58)), e = u < 0.35 ? ease(u / 0.35) : 1;
    return { at: [a[0] + (b[0] - a[0]) * e, a[1] + (b[1] - a[1]) * e], click: u < 0.5 ? a : b, since: (u < 0.5 ? u + 0.5 : u - 0.5) * TAP };
  }
  const pressOf = (s) => (s < 60 ? s / 60 : Math.max(0, 1 - (s - 60) / 240) ** 2);
  const blinkAt = (t) => { const u = t % 2600; return u < 120 ? 1.2 * (1 - ease(u / 120)) : u < 180 ? 0 : u < 430 ? 1.2 * ease((u - 180) / 250) : 1.2; };
  // Typing: the lines stand, let go of their dots, and are typed again a letter at a time.
  const HOLD = 1500, LET = 380, KEY = 74, LINES = HOLD + LET + CREW * KEY + 260;
  function typed(k, t) { const u = t % LINES; return u < HOLD ? 1 : u < HOLD + LET ? 1 - ease((u - HOLD) / LET) : ease((u - HOLD - LET - k * KEY) / 240); }
  const said = (t) => { t /= 1000; return Math.max(0, 0.5 + 0.5 * Math.sin(t * 9) * Math.sin(t * 3.1)) * (0.55 + 0.45 * Math.sin(t * 1.3)); };

  const KIN = { idle: 'idle', 'idle-blink': 'blink', listen: 'listen', working: 'working', 'working-gyro': 'gyro', reasoning: 'thinking', 'searching-lighthouse': 'reading', searching: 'searching', using: 'clicking', 'using-tap': 'clicking', 'using-type': 'typing', 'background-spiral': 'spiral', retrying: 'slow', 'retrying-surge': 'slow', waiting: 'waiting' };
  const kind = (look) => KIN[look] ?? 'idle';

  /** An orb on a canvas. `set` changes its state; the same dots find their new places. */
  function mount(canvas, { size = 60, zoom = 1, look = 'idle', color = '#ffffff' } = {}) {
    const n = Math.round(size * 4), pts = ball(n), c = size / 2, R = c * 0.8, unit = (size / 64) ** 0.6 * 0.806;
    const ratio = Math.max(2, Math.ceil(window.devicePixelRatio || 1)) * zoom;
    canvas.width = canvas.height = Math.round(size * ratio);
    const g = canvas.getContext('2d'), still = matchMedia('(prefers-reduced-motion: reduce)');
    let coil = null, near = null;
    let now = kind(look), at = 0, clock = 0, yaw = 0.6, pace = TAU / TURN.idle, walk = [], hops = 0;
    const home = Array.from({ length: n }, (_, i) => i), crew = new Array(n).fill(-1);
    const drawn = Array.from({ length: n }, () => ({ x: 0, y: 0, r: 0, a: 0, lit: 0 })), off = drawn.map(() => ({ x: 0, y: 0, r: 0, a: 0, wait: 0, take: 1 }));

    const facing = (k) => { const p = pts[k], sy = Math.sin(yaw), cy = Math.cos(yaw); return p[1] * Math.sin(20 * RAD) + (-p[0] * sy + p[2] * cy) * Math.cos(20 * RAD); };
    /** Thinking: a spark that hops to a neighbour every 220 ms; the last dots it touched still glow. */
    function spark(s) {
      if (!near) near = pts.map((p, i) => pts.map((q, j) => [far(p, q), j]).filter(([, j]) => j !== i).sort((a, b) => a[0] - b[0]).slice(0, 24).map((e) => e[1]));
      const want = Math.floor(s / 220) + 6, f = s / 220 - Math.floor(s / 220), lit = new Map();
      if (!walk.length) { walk = [pts.reduce((b, _, k) => (facing(k) > facing(b) ? k : b), 0)]; hops = 0; }
      for (; hops < want; hops++) {
        const from = walk[walk.length - 1], recent = walk.slice(-8); let best = near[from][0], score = -Infinity;
        near[from].forEach((k, j) => { const v = facing(k) + 0.35 * hash(hops * 31 + j); if (!recent.includes(k) && v > score) { score = v; best = k; } });
        walk.push(best); if (walk.length > 16) walk.shift();
      }
      for (let j = 4; j >= 0; j--) lit.set(walk[walk.length - 1 - j], j ? 1 - (j - 1 + f) / 5 : ease(Math.min(1, f * 2)));
      return lit;
    }
    /** What this state does this frame, worked out once for all dots. */
    function scene(s) {
      const o = { s, sy: 0, cy: 0 };
      if (now === 'thinking') o.lit = spark(s);
      if (now === 'searching') o.lens = lensAt(s);
      if (now === 'clicking') o.tap = tapAt(s + TAP * 0.62);
      if (now === 'blink') o.lids = blinkAt(s + 700);
      if (now === 'listen') { o.loud = said(clock); }
      if (now === 'gyro') { const q = (s / 5000) * TAU; o.tw = 0.5 * Math.sin((s / 2600) * TAU); o.tip = 10 * Math.sin(q); o.roll = 12 * Math.sin(q) * RAD; }
      if (now === 'spiral' && !coil) coil = arms(pts);
      const pitch = (20 + (o.tip ?? 0)) * RAD; o.st = Math.sin(pitch); o.ct = Math.cos(pitch);
      return o;
    }
    /** A place on the ball in this state: where it is seen (in radii, y up), how large and how bright. */
    function place(j, o, out) {
      const [x, y, z] = now === 'spiral' ? coil[j] : pts[j], turn = yaw + (o.tw ? 1.4 * o.tw * y : 0), sy = Math.sin(turn), cy = Math.cos(turn), z1 = -x * sy + z * cy;
      let vx = x * cy + z * sy, vy = y * o.ct - z1 * o.st; const vz = y * o.st + z1 * o.ct, d = (vz + 1) / 2, s = o.s;
      let r = (0.5 + 1.4 * d) * unit, a = Math.max(0, (d - 0.3) / 0.7), lit = 0;
      if (now === 'thinking') { lit = o.lit.get(j) ?? 0; a *= 0.5; r *= 1 + 0.8 * lit; a += (1 - a) * lit; }
      else if (now === 'searching') {
        const ang = Math.acos(Math.min(1, vx * o.lens[0] + vy * o.lens[1] + vz * o.lens[2])), w = ang < 0.6 ? (1 - (ang / 0.6) ** 2) ** 2 : 0;
        a *= 1 - 0.55 * (1 - w); vx *= 1 + 0.12 * w; vy *= 1 + 0.12 * w; vx += (vx - o.lens[0]) * 0.35 * w; vy += (vy - o.lens[1]) * 0.35 * w; r *= 1 + 0.9 * w; a += (1 - a) * w; lit = w;
      } else if (now === 'reading') {
        a *= 0.5; const lr = 0.5, lc = 0.866, across = vx * lc - vy * lr, toward = -o.st * (vx * lr + vy * lc) + o.ct * vz;
        const q = Math.atan2(across, toward) - ((((s + 1050) / 2500) % 1) * TAU - Math.PI), dphi = ((((q + Math.PI) % TAU) + TAU) % TAU) - Math.PI;
        const beam = dphi < 0 ? Math.max(0, 1 + dphi / (Math.PI / 2)) : Math.exp(-((dphi / 0.45) ** 2)), w = beam * (0.25 + 0.75 * clamp((d - 0.4) / 0.3));
        r *= 1 + 0.6 * w; a += (1 - a) * w; lit = d > 0.55 ? w : 0;
      } else if (now === 'working') {
        const u = s % 1700, ring = 1.3 - 2.6 * ease(u / 1200), q = vx * -0.15 + vy * 0.853 + vz * 0.5, w = u < 1200 ? Math.exp(-(((q - ring) / 0.2) ** 2)) : 0;
        const p = clamp((q - ring) / 0.2) * (u < 1200 ? 1 : 1 - Math.min(1, 1.6 * ((u - 1200) / 800)));
        r *= (1 + 0.6 * w) * (1 - 0.15 * p); a += (1 - a) * w; vx *= 1 - 0.08 * p; vy *= 1 - 0.08 * p; lit = d > 0.5 ? w : 0;
      } else if (now === 'waiting') {
        const w0 = TAU / 2000, ahead = w0 + TAU / 13000, lat = Math.asin(y), lon = Math.atan2(z, x), t = s + 900, head = t * w0 + yaw, o1 = Math.atan2(Math.sin(lon - head), Math.cos(lon - head));
        const hl = 70 * RAD * (1 - 2 * ((((t + o1 / ahead) % 6000) + 6000) % 6000) / 6000), al = o1 * Math.cos(lat), glow = Math.min(1, 3 * Math.sin(Math.PI * ((t % 6000) / 6000)));
        const w = glow * (Math.exp(-(((lat - hl) / 0.28) ** 2)) * Math.exp(-((al / (o1 > 0 ? 0.12 : 1)) ** 2))) ** 0.6;
        a = a * 0.5 + (1 - a * 0.5) * w * clamp((d - 0.15) / 0.3); r *= 1 + 1.1 * w; lit = d > 0.5 ? w : 0;
      } else if (now === 'clicking') {
        const s1 = o.tap.since, run = Math.min(1, s1 / 620), dist = Math.hypot(vx - o.tap.click[0] - 0.1, vy - o.tap.click[1] + 0.1), w = Math.exp(-(((dist - 1.7 * (1 - (1 - run) ** 2)) / 0.2) ** 2)) * (1 - run) ** 1.5;
        a *= 0.34; a += (1 - a) * 0.5 * w * clamp(d * 2 - 0.6); r *= 0.92 + 0.35 * w;
      } else if (now === 'typing') { a *= 0.32; r *= 0.92; }
      else if (now === 'blink') {
        const edge = Math.exp(-(((Math.abs(vy) - o.lids) / 0.06) ** 2)) * (o.lids < 1.2 ? 1 : 0);
        a *= clamp((o.lids - Math.abs(vy)) / 0.08); r *= 1 + 0.4 * edge; a += (1 - a) * edge * clamp((d - 0.4) / 0.3);
      } else if (now === 'listen') {
        const w = Math.sin(Math.hypot(vx, vy) * 5.6 - clock / 95) * 0.5 + 0.5, k = 1 + o.loud * 0.17 * w;
        vx *= k; vy *= k; r *= 1 - o.loud * 0.2 + o.loud * 0.75 * w; a = Math.min(1, a * (1 - o.loud * 0.25) + o.loud * 0.4 * w * (a > 0 ? 1 : 0));
      } else if (now === 'gyro') { const cr = Math.cos(o.roll), sr = Math.sin(o.roll); [vx, vy] = [vx * cr - vy * sr, vx * sr + vy * cr]; }
      out.x = vx; out.y = vy; out.r = r; out.a = a; out.lit = lit;
      return out;
    }
    /** Where a dot belongs now: its place on the ball, or its place in the arrow or the lines. */
    const spare = { x: 0, y: 0, r: 0, a: 0, lit: 0 };
    function target(i, o, out) {
      place(home[i], o, out);
      const k = crew[i]; if (k < 0) return out;
      let e = 1, x, y;
      if (now === 'clicking') { const small = 1 - 0.14 * pressOf(o.tap.since); x = o.tap.at[0] + CURSOR[k][0] * small; y = o.tap.at[1] - CURSOR[k][1] * small; }
      else { e = typed(k, o.s); [x, y] = TEXT[k]; }
      out.x += (x - out.x) * e; out.y += (y - out.y) * e; out.r += (unit * 1.62 - out.r) * e; out.a += (1 - out.a) * e; out.lit = Math.max(out.lit, e);
      return out;
    }

    /** A new state. White dots are sent to where white is needed next; every dot then glides from where it is. */
    function set(next) {
      next = kind(next); if (next === now) return;
      const had = now === 'clicking' || now === 'typing', shape = next === 'clicking' || next === 'typing';
      const whites = []; for (let i = 0; i < n; i++) if (crew[i] >= 0 || drawn[i].lit > 0.4) whites.push(i);
      now = next; at = clock; walk = [];
      const o = scene(0);
      if (shape) {
        const goal = next === 'typing' ? TEXT : CURSOR.map(([x, y]) => [o.tap.at[0] + x, o.tap.at[1] - y]);
        const who = pair(CREW, n, (k, i) => (had && crew[i] < 0 ? Infinity : (drawn[i].x - goal[k][0]) ** 2 + (drawn[i].y - goal[k][1]) ** 2 + (had ? 0 : (1 - drawn[i].a) * 0.6 - drawn[i].lit * 0.5)));
        crew.fill(-1); who.forEach((i, k) => { crew[i] = k; });
      } else {
        crew.fill(-1);
        const seen = pts.map((_, j) => ({ ...place(j, o, spare) })), wants = new Set(); seen.forEach((p, j) => { if (p.lit > 0.4) wants.add(j); });
        const free = whites.filter((i) => !wants.delete(home[i])), goals = [...wants], who = pair(free.length, goals.length, (a, b) => (drawn[free[a]].x - seen[goals[b]].x) ** 2 + (drawn[free[a]].y - seen[goals[b]].y) ** 2);
        who.forEach((b, a) => { if (b < 0) return; const i = free[a], j = goals[b], d = home.indexOf(j), was = home[i]; home[i] = j; home[d] = was; });
      }
      for (let i = 0; i < n; i++) {
        const t = target(i, o, spare), p = drawn[i], f = off[i], way = Math.hypot(p.x - t.x, p.y - t.y);
        f.x = p.x - t.x; f.y = p.y - t.y; f.r = p.r - t.r; f.a = p.a - t.a;
        f.wait = crew[i] < 0 ? 0 : next === 'typing' ? crew[i] * 17 : crew[i] * 6; f.take = 460 + 130 * Math.min(1, way);
      }
      if (still.matches) { off.forEach((f) => { f.take = 0; f.wait = 0; }); draw(); }
    }

    function draw() {
      const o = scene(clock - at);
      g.setTransform(ratio, 0, 0, ratio, 0, 0); g.clearRect(0, 0, size, size); g.fillStyle = color;
      for (let i = 0; i < n; i++) {
        const p = target(i, o, drawn[i]), f = off[i], left = f.take ? 1 - ease((clock - at - f.wait) / f.take) : 0;
        if (left > 0) { p.x += f.x * left; p.y += f.y * left; p.r += f.r * left; p.a += f.a * left; }
        if (p.a < 0.02) continue;
        g.globalAlpha = Math.min(1, p.a); g.beginPath(); g.arc(c + p.x * R, c - p.y * R, Math.max(0.45, p.r), 0, TAU); g.fill();
      }
    }
    /** Time goes on by dt ms. */
    function step(dt) {
      const s = clock - at; clock += dt;
      if (now === 'slow') yaw += rewind(2 * (s + dt)) - rewind(2 * s);
      else { pace += (TAU / TURN[now] - pace) * (1 - Math.exp(-dt / 320)); yaw += pace * dt; }
      draw();
    }
    if (now === 'clicking' || now === 'typing') { const first = now; now = 'idle'; draw(); set(first === 'clicking' ? 'using' : 'using-type'); off.forEach((f) => { f.take = 0; }); }
    draw();
    let last = 0, raf = 0, seen = false;
    const eye = new IntersectionObserver((e) => { seen = e[e.length - 1].isIntersecting; }); eye.observe(canvas);
    const frame = (t) => { if (seen && last && !still.matches) step(Math.min(60, t - last)); last = t; raf = requestAnimationFrame(frame); };
    raf = requestAnimationFrame(frame);
    return { set, step, count: () => n, dots: () => drawn.map((p) => ({ ...p })), destroy() { cancelAnimationFrame(raf); eye.disconnect(); } };
  }

  /** A drop that goes a little too far and comes back, as a CSS timing function. `soft` is the damping: 1 does not overshoot. */
  function drop(soft, ms, peak) {
    const wd = Math.PI / peak, w = wd / Math.sqrt(1 - soft * soft), out = [];
    for (let i = 0; i <= 36; i++) { const t = (i / 36) * ms, e = Math.exp(-soft * w * t); out.push(i === 36 ? 1 : +(1 - e * (Math.cos(wd * t) + ((soft * w) / wd) * Math.sin(wd * t))).toFixed(4)); }
    return `linear(${out.join(',')})`;
  }
  const MOVE = {
    // The orb first, the words a moment later; both go about 6 px too far. Leaving: a small dip, then up, the words first.
    orbIn: `transform 620ms ${drop(0.66, 620, 255)}`, textIn: `transform 640ms ${drop(0.7, 640, 270)} 75ms`,
    textOut: 'transform 330ms cubic-bezier(.5,-.2,.78,.5)', orbOut: 'transform 340ms cubic-bezier(.5,-.24,.78,.5) 60ms', orbUp: -112, textUp: -160,
  };
  window.CueOrb = { mount, MOVE, drop };
})();
