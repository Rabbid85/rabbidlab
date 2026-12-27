// Animated background behind the sign-in card (Settings > Appearance > Sign-in page): none, squares, or another, in the accent colours. Also draws the preview in Appearance. One static frame under prefers-reduced-motion.
(() => {
  const KINDS = [['none', 'None'], ['squares', 'Squares'], ['bubbles', 'Bubbles'], ['glass', 'Glass'], ['net', 'Network'], ['fireflies', 'Fireflies'],
    ['fizz', 'Fizz'], ['lava', 'Lava lamp'], ['stars', 'Starfield'], ['embers', 'Embers']];
  // Reduce motion (Windows animation effects off) is followed while the page is open, not just read at load.
  const motion = matchMedia('(prefers-reduced-motion: reduce)');
  let still = motion.matches;
  motion.addEventListener('change', () => { still = motion.matches; });
  const BLUE = [61, 127, 230];
  const VIOLET = [142, 82, 214];
  const PALE = [242, 243, 250];
  const rnd = (a, b) => a + Math.random() * (b - a);
  const rgba = (c, a) => `rgba(${c[0]},${c[1]},${c[2]},${a})`;
  // Converts CSS colours (the accent changes them) to numbers for canvas, by painting one pixel: a mixed colour comes back as color(srgb ...) rather than rgb().
  const pixel = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
  const colours = () => {
    const probe = document.createElement('i');
    probe.hidden = true;
    document.body.append(probe);
    const read = (v) => {
      probe.style.color = v;
      pixel.clearRect(0, 0, 1, 1);
      pixel.fillStyle = '#000';
      pixel.fillStyle = getComputedStyle(probe).color;
      pixel.fillRect(0, 0, 1, 1);
      return [...pixel.getImageData(0, 0, 1, 1).data.slice(0, 3)];
    };
    const c = { A: read('var(--accent)'), L: read('var(--accent-line)'), tiles: (window.RabbidLabColours?.tiles || ['var(--accent)']).map((v) => rgba(read(v), 1)) };
    probe.remove();
    return c;
  };

  // Draws one kind on a canvas until stopped. width: draw as if the canvas were that wide, so a small preview is the page scaled down. fit: draw at 4K and scale down, so 1440p shows the same fine detail (never under 0.6 of a real pixel). clear: gives the box on screen the drawing fades out around, or null. Returns stop(), and stop.draw() to draw it now.
  const run = (canvas, kind, { width = 0, fit = false, clear = null } = {}) => {
    const ctx = canvas.getContext('2d');
    const { A, L, tiles: TILES } = colours();
    let w = 0;
    let h = 0;
    let state = {};

    const KIND = {
      // Squares: tiles in the lab's colours drifting slowly, some filled, some outlined, with a few dots. About one per 260 x 260 px, slightly bigger on big screens, fewer if the machine can't keep up.
      squares: {
        setup: () => {
          state.tiles = [];
          state.most = 200;
          state.slow = 0;
          state.born = performance.now();
          squaresFill();
        },
        resize: (ow, oh) => {
          for (const t of state.tiles) {
            t.x *= w / ow;
            t.y *= h / oh;
          }
          squaresFill();
        },
        frame: (t, dt, ms) => {
          state.slow = ms > 60 && ms < 250 ? state.slow + 1 : Math.max(0, state.slow - 1); // 30 a second is ~33 ms apart
          if (state.slow > 90 && state.tiles.length > 20) {
            state.most = Math.max(20, Math.round(state.tiles.length * 0.8));
            state.tiles.length = state.most;
            state.slow = 0;
          }
          const fade = still ? 1 : Math.min(1, (performance.now() - state.born) / 1200);
          const scale = state.scale;
          for (const q of state.tiles) {
            const size = q.base * scale;
            if (!still) {
              q.x += q.vx * scale * dt;
              q.y += q.vy * scale * dt;
              q.rotation += q.turn * dt;
              q.bob += dt * 1.2;
              const m = size * 2;
              if (q.x < -m) q.x = w + m;
              if (q.x > w + m) q.x = -m;
              if (q.y < -m) q.y = h + m;
              if (q.y > h + m) q.y = -m;
            }
            ctx.save();
            ctx.translate(q.x, q.y + Math.sin(q.bob) * 5 * scale);
            ctx.rotate(q.rotation);
            ctx.globalAlpha = q.alpha * fade;
            ctx.beginPath();
            if (q.kind === 'dot') {
              ctx.arc(0, 0, size * 0.22, 0, Math.PI * 2);
              ctx.fillStyle = q.colour;
              ctx.fill();
            } else {
              ctx.roundRect(-size / 2, -size / 2, size, size, size * 0.24);
              if (q.kind === 'outline') {
                ctx.lineWidth = 1.5;
                ctx.strokeStyle = q.colour;
                ctx.stroke();
              } else {
                ctx.fillStyle = q.colour;
                ctx.fill();
              }
            }
            ctx.restore();
          }
        },
      },
      // Bubbles: the flask's bubbles rising from the bottom, wobbling, some outlined.
      bubbles: {
        setup: () => { state.b = Array.from({ length: Math.max(8, Math.round(w / 48)) }, () => ({ x: rnd(0, w), y: rnd(0, h), r: rnd(3, 16), v: rnd(10, 40), p: rnd(0, 6), c: Math.random() < .25 ? L : A, o: Math.random() < .4 })); },
        frame: (t, dt) => {
          for (const b of state.b) {
            if (!still) {
              b.y -= b.v * dt;
              if (b.y < -20) { b.y = h + 20; b.x = rnd(0, w); }
            }
            const x = b.x + Math.sin(t * 1.3 + b.p) * 6;
            const a = .15 + .5 * (b.y / h);
            ctx.beginPath();
            ctx.arc(x, b.y, b.r, 0, Math.PI * 2);
            if (b.o) { ctx.strokeStyle = rgba(b.c, a); ctx.lineWidth = 1.5; ctx.stroke(); } else { ctx.fillStyle = rgba(b.c, a * .6); ctx.fill(); }
          }
        },
      },
      // Glass: big soft lights in the accent, blue and violet, drifting behind frosted dark.
      glass: {
        res: .25, // soft all over: a quarter of the pixels, scaled up
        fps: 12,
        setup: () => { state.blobs = [A, BLUE, VIOLET, L, A].map((c, i) => ({ c, x: rnd(0, w), y: rnd(0, h), r: rnd(.28, .45) * Math.max(w, h), sx: rnd(-1, 1), sy: rnd(-1, 1), p: i })); },
        frame: (t) => {
          ctx.globalCompositeOperation = 'lighter';
          for (const b of state.blobs) {
            const x = b.x + Math.sin(t * .05 + b.p) * w * .18 * b.sx;
            const y = b.y + Math.cos(t * .04 + b.p * 2) * h * .18 * b.sy;
            const g = ctx.createRadialGradient(x, y, 0, x, y, b.r);
            g.addColorStop(0, rgba(b.c, .22));
            g.addColorStop(1, rgba(b.c, 0));
            ctx.fillStyle = g;
            ctx.fillRect(0, 0, w, h);
          }
          ctx.globalCompositeOperation = 'source-over';
        },
      },
      // Network: the lab's machines as points drifting, near ones linked, a pulse running along a link now and then.
      net: {
        setup: () => {
          state.dots = Array.from({ length: Math.max(8, Math.round((w * h) / 26000)) }, () => ({ x: rnd(0, w), y: rnd(0, h), vx: rnd(-.15, .15), vy: rnd(-.15, .15), c: Math.random() < .2 ? BLUE : A }));
          state.pulses = [];
        },
        frame: (t, dt) => {
          const near = 150;
          const d = state.dots;
          if (!still) {
            for (const p of d) {
              p.x = (p.x + p.vx * dt * 60 + w) % w;
              p.y = (p.y + p.vy * dt * 60 + h) % h;
            }
          }
          ctx.lineWidth = 1;
          for (let i = 0; i < d.length; i++) {
            for (let j = i + 1; j < d.length; j++) {
              const dx = d[i].x - d[j].x;
              const dy = d[i].y - d[j].y;
              if (dx > near || dx < -near || dy > near || dy < -near) continue;
              const r = Math.sqrt(dx * dx + dy * dy);
              if (r > near) continue;
              ctx.strokeStyle = rgba(A, (1 - r / near) * .22);
              ctx.beginPath();
              ctx.moveTo(d[i].x, d[i].y);
              ctx.lineTo(d[j].x, d[j].y);
              ctx.stroke();
              if (!still && Math.random() < .0004) state.pulses.push({ a: d[i], b: d[j], k: 0 });
            }
          }
          state.pulses = state.pulses.filter((p) => (p.k += dt * .8) < 1);
          for (const p of state.pulses) {
            ctx.fillStyle = rgba(L, 1 - p.k * .6);
            ctx.beginPath();
            ctx.arc(p.a.x + (p.b.x - p.a.x) * p.k, p.a.y + (p.b.y - p.a.y) * p.k, 2.5, 0, Math.PI * 2);
            ctx.fill();
          }
          for (const p of d) {
            ctx.fillStyle = rgba(p.c, .7);
            ctx.beginPath();
            ctx.roundRect(p.x - 2.5, p.y - 2.5, 5, 5, 1.5);
            ctx.fill();
          }
        },
      },
      // Fireflies: soft glowing dots drifting and blinking slowly.
      fireflies: {
        setup: () => {
          state.f = Array.from({ length: Math.max(8, Math.round((w * h) / 30000)) }, () => ({ x: rnd(0, w), y: rnd(0, h), a: rnd(0, 6), v: rnd(.2, .6), p: rnd(0, 6), c: Math.random() < .25 ? BLUE : Math.random() < .5 ? L : A }));
          // Each colour's glow drawn once, then stamped: no gradient made per firefly per frame.
          state.glow = new Map([BLUE, L, A].map((c) => {
            const g = document.createElement('canvas');
            g.width = g.height = 72;
            const x = g.getContext('2d');
            const r = x.createRadialGradient(36, 36, 0, 36, 36, 36);
            r.addColorStop(0, rgba(c, .55));
            r.addColorStop(1, rgba(c, 0));
            x.fillStyle = r;
            x.fillRect(0, 0, 72, 72);
            return [c, g];
          }));
        },
        frame: (t, dt) => {
          ctx.globalCompositeOperation = 'lighter';
          for (const f of state.f) {
            if (!still) {
              f.a += Math.sin(t * .3 + f.p) * dt * .8;
              f.x = (f.x + Math.cos(f.a) * f.v * dt * 30 + w) % w;
              f.y = (f.y + Math.sin(f.a) * f.v * dt * 30 + h) % h;
            }
            ctx.globalAlpha = .25 + .75 * Math.max(0, Math.sin(t * .8 + f.p));
            ctx.drawImage(state.glow.get(f.c), f.x - 18, f.y - 18, 36, 36);
          }
          ctx.globalAlpha = 1;
          ctx.globalCompositeOperation = 'source-over';
        },
      },
      // Fizz: a few thin streams of small bubbles rising and fanning out, with the odd bigger one. Each stream wanders a little.
      fizz: {
        setup: () => {
          const n = Math.max(3, Math.round(w / 180));
          state.bubble = (s, y) => ({ x: s.x + rnd(-2, 2), y, vx: rnd(-9, 9), r: Math.random() < .05 ? rnd(3.5, 6) : rnd(1.2, 2.6), v: rnd(60, 120), p: rnd(0, 6), c: Math.random() < .5 ? L : A });
          state.streams = Array.from({ length: n }, (_, i) => {
            const x = ((i + rnd(.25, .75)) * w) / n;
            return { x, home: x, rate: rnd(.8, 2), acc: 0, p: rnd(0, 6) };
          });
          // Already under way, so the first frame isn't empty.
          state.b = state.streams.flatMap((s) => Array.from({ length: Math.round(s.rate * 9) }, () => {
            const b = state.bubble(s, rnd(0, h));
            b.x += b.vx * ((h - b.y) / b.v);
            return b;
          }));
        },
        frame: (t, dt) => {
          if (!still) {
            for (const s of state.streams) {
              s.x = s.home + Math.sin(t * .07 + s.p) * 40;
              s.acc += s.rate * dt;
              while (s.acc > 1) {
                s.acc -= 1;
                state.b.push(state.bubble(s, h + 4));
              }
            }
          }
          ctx.lineWidth = 1.2;
          for (const b of state.b) {
            if (!still) {
              b.y -= b.v * dt * (1 + b.r * .05);
              b.x += b.vx * dt;
            }
            ctx.strokeStyle = rgba(b.c, Math.min(1, b.y / h) * .75);
            ctx.beginPath();
            ctx.arc(b.x + Math.sin(t * 2.4 + b.p) * 3, b.y, b.r, 0, Math.PI * 2);
            ctx.stroke();
          }
          state.b = state.b.filter((b) => b.y > -10);
        },
      },
      // Lava lamp: soft blobs of liquid rising, sinking and running into each other.
      lava: {
        res: .25, // blurred anyway: a quarter of the pixels, scaled up, and the blur with it
        fps: 20,
        setup: () => { state.l = Array.from({ length: 9 }, (_, i) => ({ x: rnd(.1, .9), y: rnd(0, 1), r: rnd(.07, .14), v: rnd(.015, .04) * (i % 2 ? 1 : -1), p: rnd(0, 6), c: i % 3 === 0 ? BLUE : i % 3 === 1 ? A : VIOLET })); },
        frame: (t) => {
          ctx.save();
          ctx.filter = `blur(${(26 * (state.zoom || 1) * .25).toFixed(1)}px)`; // in canvas pixels, a quarter as many
          for (const b of state.l) {
            const y = (((b.y + t * b.v) % 1.3) + 1.3) % 1.3 - .15;
            const x = b.x + Math.sin(t * .2 + b.p) * .05;
            const r = b.r * Math.min(w, h) * (1 + Math.sin(t * .5 + b.p) * .15);
            ctx.fillStyle = rgba(b.c, .55);
            ctx.beginPath();
            ctx.arc(x * w, y * h, r, 0, Math.PI * 2);
            ctx.fill();
          }
          ctx.restore();
        },
      },
      // Starfield: a few stars twinkling and drifting, near ones faster, and an occasional shooting star.
      stars: {
        setup: () => {
          state.s = Array.from({ length: Math.max(24, Math.round((w * h) / 20000)) }, () => ({ x: rnd(0, w), y: rnd(0, h), z: Math.random(), p: rnd(0, 6), c: rgba(Math.random() < .15 ? L : Math.random() < .2 ? BLUE : PALE, 1) }));
          state.shot = null;
          state.next = rnd(4, 8);
        },
        frame: (t, dt) => {
          for (const s of state.s) {
            if (!still) {
              s.x -= (2 + s.z * 9) * dt;
              if (s.x < -2) { s.x = w + 2; s.y = rnd(0, h); }
            }
            const r = .8 + s.z * 1.6;
            ctx.globalAlpha = Math.min(1, (.4 + .6 * s.z) * (.55 + .45 * Math.sin(t * (.8 + s.z * 2) + s.p)));
            ctx.fillStyle = s.c;
            ctx.beginPath();
            ctx.arc(s.x, s.y, r, 0, Math.PI * 2);
            ctx.fill();
          }
          ctx.globalAlpha = 1;
          if (still) return;
          state.next -= dt;
          if (!state.shot && state.next <= 0) state.shot = { x: rnd(w * .35, w * .95), y: rnd(0, h * .35), k: 0, a: rnd(2.45, 2.75) };
          const s = state.shot;
          if (!s) return;
          s.k += dt;
          const d = s.k * 900;
          const hx = s.x + Math.cos(s.a) * d;
          const hy = s.y + Math.sin(s.a) * d;
          const tail = ctx.createLinearGradient(hx, hy, hx - Math.cos(s.a) * 180, hy - Math.sin(s.a) * 180);
          const fade = Math.max(0, 1 - s.k / .9);
          tail.addColorStop(0, rgba(PALE, .9 * fade));
          tail.addColorStop(.3, rgba(L, .5 * fade));
          tail.addColorStop(1, rgba(L, 0));
          ctx.strokeStyle = tail;
          ctx.lineWidth = 2;
          ctx.lineCap = 'round';
          ctx.beginPath();
          ctx.moveTo(hx, hy);
          ctx.lineTo(hx - Math.cos(s.a) * 180, hy - Math.sin(s.a) * 180);
          ctx.stroke();
          if (s.k > .9) {
            state.shot = null;
            state.next = rnd(12, 22);
          }
        },
      },
      // Embers: sparks rising off the flask's burner, flickering and drifting, fading out as they climb.
      embers: {
        setup: () => {
          const hot = [rgba(L, 1), rgba(A, 1)];
          state.spark = (y) => ({ x: rnd(0, w), y, v: rnd(25, 75), drift: rnd(-14, 14), p: rnd(0, 6), r: rnd(1, 2.6), c: hot[Math.random() < .5 ? 0 : 1] });
          state.e = Array.from({ length: Math.round(w / 9) }, () => state.spark(rnd(0, h)));
        },
        frame: (t, dt) => {
          ctx.globalCompositeOperation = 'lighter';
          for (const e of state.e) {
            if (!still) {
              e.y -= e.v * dt;
              e.x += (e.drift + Math.sin(t * 1.7 + e.p) * 12) * dt;
              if (e.y < -10) Object.assign(e, state.spark(h + rnd(0, 40)));
            }
            const a = Math.min(1, Math.pow(Math.max(0, e.y / h), .8)) * (.6 + .4 * Math.sin(t * 9 + e.p * 3));
            ctx.globalAlpha = a * .22;
            ctx.fillStyle = e.c;
            ctx.beginPath();
            ctx.arc(e.x, e.y, e.r * 4, 0, Math.PI * 2);
            ctx.fill();
            ctx.globalAlpha = a * .9;
            ctx.fillStyle = '#FFECE2';
            ctx.beginPath();
            ctx.arc(e.x, e.y, e.r, 0, Math.PI * 2);
            ctx.fill();
          }
          ctx.globalAlpha = 1;
          ctx.globalCompositeOperation = 'source-over';
        },
      },
    };
    // Squares: as many as fit the size, spread evenly on a jittered grid, a little bigger on big screens.
    const squaresFill = () => {
      const make = (x, y) => {
        const depth = Math.random(); // 0 far, 1 near: nearer tiles are bigger, brighter and a little faster
        const angle = rnd(0, Math.PI * 2);
        const speed = 12 + depth * 22;
        return {
          x, y, base: 8 + depth * 18, kind: Math.random() < 0.18 ? 'dot' : Math.random() < 0.32 ? 'outline' : 'fill',
          colour: TILES[Math.floor(Math.random() * TILES.length)], vx: Math.cos(angle) * speed, vy: Math.sin(angle) * speed - 4,
          turn: rnd(-0.6, 0.6), rotation: rnd(0, Math.PI * 2), bob: rnd(0, Math.PI * 2), alpha: 0.7 + depth * 0.3,
        };
      };
      state.scale = Math.min(1.8, Math.max(0.85, Math.min(w, h) / 900));
      const count = Math.min(state.most, Math.max(5, Math.round((w * h) / (260 * 260 * state.scale)))); // a few even in a small preview
      if (state.tiles.length > count) {
        state.tiles.length = count;
        return;
      }
      const more = count - state.tiles.length;
      if (more <= 0) return;
      const cols = Math.max(1, Math.round(Math.sqrt((more * w) / h)));
      const rows = Math.max(1, Math.ceil(more / cols));
      const cells = [...Array(cols * rows).keys()].sort(() => Math.random() - 0.5).slice(0, more);
      for (const c of cells) state.tiles.push(make(((c % cols) + Math.random()) * (w / cols), (Math.floor(c / cols) + Math.random()) * (h / rows)));
    };

    const k = KIND[kind];
    let raf = 0;
    let alive = true;
    let ready = false; // set up at a real size: a canvas that's hidden waits until it shows
    let seen = true; // off screen (Settings closed, say), nothing is drawn
    // The canvas's own size, sharp on high-DPI screens; laid out again when it changes size.
    const size = () => {
      const ratio = Math.min(devicePixelRatio || 1, 2) * (k?.res || 1);
      const cw = canvas.clientWidth;
      const ch = canvas.clientHeight;
      const zoom = width && cw ? cw / width : fit && cw ? Math.min(1, Math.max(cw / 3840, 0.6 / ratio)) : 1;
      const was = [w, h];
      w = cw / zoom;
      h = ch / zoom;
      state.zoom = zoom;
      canvas.width = Math.round(cw * ratio);
      canvas.height = Math.round(ch * ratio);
      ctx.setTransform(ratio * zoom, 0, 0, ratio * zoom, 0, 0);
      return was;
    };
    // Rubs the drawing out around that box. Nothing is painted over the page, which would show as faint rings.
    let rubbed = 0;
    const rub = (dt) => {
      const box = clear();
      if (!box) return;
      rubbed = still ? 1 : Math.min(1, rubbed + dt * 2);
      const at = canvas.getBoundingClientRect();
      const g = ctx.createRadialGradient(0, 0, 0, 0, 0, 1);
      g.addColorStop(.55, `rgba(0,0,0,${rubbed})`);
      g.addColorStop(1, 'rgba(0,0,0,0)');
      ctx.save();
      ctx.translate(((box.left + box.right) / 2 - at.left) / state.zoom, ((box.top + box.bottom) / 2 - at.top) / state.zoom);
      ctx.scale((box.right - box.left) / 2 / state.zoom, (box.bottom - box.top) / 2 / state.zoom);
      ctx.globalCompositeOperation = 'destination-out';
      ctx.fillStyle = g;
      ctx.fillRect(-1, -1, 2, 2);
      ctx.restore();
    };
    const draw = (t, dt, ms) => {
      ctx.clearRect(0, 0, w, h);
      if (ready) k.frame(t, dt, ms);
      if (clear) rub(dt);
    };
    // Seeded random, so a resize lays out the same picture at the new size instead of a new one (no jump while dragging the window edge). Math.random is swapped only during setup.
    const seed = Math.floor(Math.random() * 2147483646) + 1;
    const setup = () => {
      let s = seed;
      const real = Math.random;
      Math.random = () => (s = (s * 16807) % 2147483647) / 2147483647;
      try { k.setup(); } finally { Math.random = real; }
    };
    size();
    if (k && w && h) {
      setup();
      ready = true;
    }
    draw(8, 0, 16);
    let last = performance.now();
    // 30 fps max (fewer for the slow ones), not one frame per refresh: 144 Hz screens drew 144. The gap is waited out on a timer so a fast screen doesn't wake the page for every frame.
    const gap = 1000 / (k?.fps || 30) - 4;
    let wait = 0;
    const loop = (now) => {
      raf = 0;
      if (!alive || !seen || still) return;
      const ms = now - last;
      last = now;
      draw(now / 1000, Math.min(.05, ms / 1000), ms);
      wait = setTimeout(() => { wait = 0; if (alive && seen) raf = requestAnimationFrame(loop); }, gap);
    };
    const go = () => {
      if (!k || still || raf || wait) return;
      last = performance.now();
      raf = requestAnimationFrame(loop);
    };
    const resized = new ResizeObserver(() => {
      if (!alive) return;
      const [ow, oh] = size();
      if (!k || !w || !h) return;
      if (k.resize && ready && ow && oh) k.resize(ow, oh);
      else {
        state = { zoom: state.zoom };
        setup();
        ready = true;
      }
      draw(8, 0, 16);
    });
    resized.observe(canvas);
    // One batch can hold several reports for the canvas: the last one is where it is now.
    const watch = new IntersectionObserver((entries) => {
      seen = entries[entries.length - 1].isIntersecting;
      if (seen) go();
    });
    watch.observe(canvas);
    // Reduce motion turned on: hold the picture. Turned off: move again.
    const motionChanged = () => {
      if (still) draw(performance.now() / 1000, 0, 16);
      else if (seen) go();
    };
    motion.addEventListener('change', motionChanged);
    go();
    const stop = () => {
      alive = false;
      motion.removeEventListener('change', motionChanged);
      cancelAnimationFrame(raf);
      clearTimeout(wait);
      resized.disconnect();
      watch.disconnect();
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      ctx.clearRect(0, 0, canvas.width, canvas.height);
    };
    stop.draw = () => draw(performance.now() / 1000, 0, 16);
    return stop;
  };

  // One kind on a canvas at a time: show() again with another kind (or after the accent changed) swaps it.
  const on = (canvas, opts) => {
    let stop = null;
    let shown = '';
    return (kind) => {
      // Again when the accent or the theme changes, so the colours are the ones on screen.
      const key = `${kind}|${getComputedStyle(document.documentElement).getPropertyValue('--accent')}|${document.documentElement.dataset.theme || ''}`;
      if (key === shown) return;
      shown = key;
      stop?.();
      stop = run(canvas, kind, opts);
    };
  };

  window.RabbidLabBackdrop = { KINDS, run, on };
})();
