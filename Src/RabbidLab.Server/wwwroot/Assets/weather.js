// Weather on the banners (sky.js, Weather.cs): what the US National Weather Service last read at the lab, drawn over every banner's scene. Each moving thing is its own drawing moved as a whole (see scene.js). Clouds never sit on or cross the moon.
(() => {
  const S = window.RabbidLabScene;
  const Sky = window.RabbidLabSky;
  if (!S || !Sky) return;
  const { rnd, f1, blur, layer } = S;

  // Cloud cover: number of clouds on the drawing's right half (the left gets three fifths as many), and how dim the overcast is.
  const COVER = { none: [0, 0], few: [3, 0], half: [5, 0.25], most: [8, 0.5], over: [7, 0.85] };
  // Only as much cloud as the station reported, whatever is falling. Light rain doesn't mean overcast.
  const coverOf = (wx) => (COVER[wx.cover] ? wx.cover : 'none');
  // Cloud and overcast colours at each time of day, and how faint the stars are under each kind of weather.
  const CLOUDY = { night: ['#3e3e66', '#10101f'], dawn: ['#c8a0b0', '#4a3a52'], day: ['#f2f5f9', '#8e9cb0'], dusk: ['#b07a80', '#3a2440'] };
  const STARS = { rain: '.2', storm: '0', snow: '.3', fog: '.15', ice: '.8' };
  // Ice: everything in the colours of ice, at every time of day ("Just make it ice colroed").
  const ICE = {
    night: { sky0: '#02060f', sky1: '#081a33', sky2: '#1a3c66', l1: '#3c5f8c', l2: '#2c4a72', l3: '#21395c', l4: '#8aa6cc', l5: '#c2d4ec', pines3: '#17294a', pines5: '#10203a',
      fog: '#a8c8f0', mist: '#cfe4ff', rim: '#eef8ff', glint: '#f4fbff', water0: '#6d93c4', water1: '#16284a' },
    dusk: { sky0: '#0e1a33', sky1: '#2f4d7a', sky2: '#8fb4de', l1: '#5a77a3', l2: '#46618c', l3: '#364f76', l4: '#9db5d4', l5: '#c8d8ec', pines3: '#22385c', pines5: '#18294a',
      fog: '#b8d2f0', mist: '#d6e8fa', rim: '#f2f8ff', glint: '#f4faff', water0: '#86a6cc', water1: '#1c2e52' },
    day: { sky0: '#5d8fc4', sky1: '#a9cbea', sky2: '#e2f0fb', l1: '#9bb9d8', l2: '#7f9fc4', l3: '#6687b0', l4: '#c8dbef', l5: '#e6f0fa', pines3: '#3e5c82', pines5: '#2c4466',
      fog: '#eaf4ff', mist: '#f0f8ff', rim: '#ffffff', glint: '#ffffff', water0: '#bcd6ee', water1: '#6f8fb4' },
  };
  // What the weather adds to the scene's colours (scene.js paint): cloud and overcast colours, dimmer stars, no halo or rays around the moon under heavy overcast, and in ice the whole scene's tint.
  const tint = (wx, time) => {
    const pal = wx.kind === 'ice' ? { ...(ICE[time === 'dawn' ? 'dusk' : time] || ICE.night) } : {};
    const oc = COVER[coverOf(wx)][1];
    const [cloudy, occ] = CLOUDY[time] || CLOUDY.night;
    Object.assign(pal, { cloudy, occ, oc: String(oc) });
    if (STARS[wx.kind]) pal.star = STARS[wx.kind];
    if (oc > 0.5) Object.assign(pal, { halo: '.08', raysOp: '0' });
    return pal;
  };

  // Shared gradient defs for the layers, once for every banner, in an SVG that is always laid out (like the scene's own).
  const moonlit = (size) => { const F = S.fit(size); return `<radialGradient id="wx-cmoon-${size}" gradientUnits="userSpaceOnUse" cx="2680" cy="${f1(F.m(130))}" r="${f1(460 * (F.moonR / 28))}">`
    + '<stop offset="0" class="wx-cmA"/><stop offset=".35" class="wx-cmB"/><stop offset="1" class="wx-cmC"/></radialGradient>'; };
  document.body.insertAdjacentHTML('beforeend', `<svg class="ovs-defs" aria-hidden="true" focusable="false"><defs>${moonlit('tall')}${moonlit('low')}`
    // The overcast only greys the sky and fades out before the far hills, so rain or cloud never greys the land and lake. Its rect starts five banner heights above the top so it also covers the extra sky of a zoomed-out picture.
    + '<linearGradient id="wx-ocg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" class="wx-oc0"/><stop offset=".8333" class="wx-oc0"/><stop offset=".8833" class="wx-oc0" stop-opacity=".6"/><stop offset=".9133" class="wx-oc0" stop-opacity="0"/></linearGradient>'
    + `${blur('wx-fg', 34)}${blur('wx-ltb', 4)}</defs></svg>`);

  // A cloud: a flat base with round ends and round bumps on top. heap: a few big bumps. dome: one big dome with a smaller one each side. wide, thick, rise, mix and tall set its length, base height, bump height, bump variety and maximum height.
  const BANKS = [{ wide: 0.85, thick: 0.075, rise: 2.3, mix: 0.7, tall: 3.3 }, { wide: 0.55, thick: 0.115, rise: 2.5, dome: true, tall: 3.5 }];
  const bank = (r, x, y, w, hb, B) => {
    const [left, right] = [x - w / 2, x + w / 2];
    let bumps = '';
    const base = (to) => `<rect x="${f1(left)}" y="${f1(y - hb)}" width="${f1(to - left)}" height="${f1(hb)}" rx="${f1(hb / 2)}"/>`;
    const bump = (cx, rho) => { bumps += `<circle cx="${f1(cx)}" cy="${f1(y - rho * hb)}" r="${f1(rho * hb)}"/>`; };
    const chord = (rho) => hb * Math.sqrt(2 * rho - 1); // half a bump's width where it leaves the base
    if (B.dome) {
      const big = (1 + B.rise) / 2; const cx = x + (r() - 0.5) * w * 0.08;
      [-1, 1].forEach((side) => { const rho = big * (0.5 + r() * 0.16); bump(cx + side * (chord(big) + chord(rho)) * 0.72, rho); });
      bump(cx, big);
      return base(right) + bumps;
    }
    // Each bump overlaps the one before it where they meet the base's top, so the top has no flat stretch.
    let [cx, last, end, tall] = [left + hb * 0.5, 0, left + hb, 0];
    for (let i = 0; i < 60; i++) {
      const t = Math.max(0, Math.min(1, (cx + hb - left) / w));
      const rho = 0.6 + ((1 + B.rise) / 2 - 0.6) * Math.sin(Math.PI * t) ** 0.9 * (1 - B.mix * r());
      const c = chord(rho);
      cx += (last + c) * 0.8;
      if (cx + c * 0.6 > right - hb * 0.5) break;
      bump(cx, rho);
      [last, end, tall] = [c, cx + c, rho];
    }
    // A big last bump is followed by a small one, and the base ends just past the last bump so it tapers to a round end.
    if (tall > 0.95) { const c = chord(0.66); bump(end + c * 0.6, 0.66); end += c * 1.6; }
    return base(end + hb * 0.45) + bumps;
  };
  // Keeps clouds off the moon (or sun). A cloud whose sway or wind path would cross it is moved just above it, just below it if that is still sky (floor), or to one side. y: the cloud's flat bottom. my, pad: the moon's height and clearance. Returns [x, y].
  const clearOfMoon = (x, y, w, tall, windy, my, pad, floor) => {
    if (y <= my - pad || y - tall >= my + pad) return [x, y];
    const [lo, hi] = windy ? [x - 500, x + 1900] : [x - 125, x + 125];
    if (hi + w / 2 < 2680 - pad || lo - w / 2 > 2680 + pad) return [x, y];
    const above = my - pad - tall >= -0.4 * tall; // at most two fifths of it over the banner's top
    if (above && y - tall / 2 < my) return [x, my - pad];
    if (my + pad + tall <= floor) return [x, my + pad + tall];
    if (above) return [x, my - pad];
    return windy ? [x, my + pad + tall] : [2680 + (x < 2680 ? -1 : 1) * (pad + w / 2 + 130), y];
  };
  // n clouds across the drawing's right half and three fifths as many across its left for a wide window. Each is its own drawing that sways slowly, or in wind drifts across (overview.css wx-cloud).
  const clouds = (n, windy, size) => {
    const F = S.fit(size);
    const s = F.moonR / 28; // on the lower banners everything in the sky is this much smaller
    const [my, pad] = [F.m(130 + S.disc), F.moonR + 14 * s]; // where the moon or the sun stands now (scene.js)
    document.getElementById(`wx-cmoon-${size}`)?.setAttribute('cy', f1(my));
    const set = (r, count, x0, span) => Array.from({ length: count }, (_, i) => {
      const depth = i % 3;
      const B = BANKS[Math.floor(r() * BANKS.length)];
      const w = [190, 260, 340][depth] * B.wide * (0.55 + r() * 0.75) * s; const hb = w * B.thick * (0.9 + r() * 0.2);
      const tall = hb * B.tall;
      const [x, y] = clearOfMoon(x0 + ((i + 0.5) / count) * span + (r() - 0.5) * 160, F.m([95, 150, 200][depth] + (r() - 0.5) * 50) + tall * 0.35, w, tall, windy, my, pad, F.m(265));
      const body = `<g class="wx-cg" fill="url(#wx-cmoon-${size})">${bank(r, x, y, w, hb, B)}</g>`;
      // Each starts partway into its motion. Swaying: 110 units each side, far ones slower, stepped on the beat. In wind a CSS animation carries it across (overview.css wx-drift).
      const into = ((i / count) * 70 + r() * 8).toFixed(1);
      return layer(size, `ovs-live wx-cloud wx-d${depth}${windy ? ' wx-windy' : ''}`, body, windy ? { own: `d:-${into}s` } : { wave: `x -110 110 ${[70, 58, 46][depth]} ${into}` });
    }).join('');
    return set(rnd(13), n, 1380, 1720) + set(rnd(29), Math.round(n * 0.6), 20, 1000);
  };
  const overcast = (size) => { const { H } = S.fit(size); return layer(size, 'wx-oc', `<rect y="${-5 * H}" width="3200" height="${6 * H}" fill="url(#wx-ocg)"/>`); };

  // Rain: three sheets of slanted streaks, near ones longer. Each sheet's streaks are drawn twice one banner height apart, so the GPU slides it down one height and loops. n: streak count relative to mid. len: streak length.
  const RAIN = { light: { n: 0.4, len: 0.6 }, mid: { n: 1, len: 1 }, heavy: { n: 1.8, len: 1.2 } };
  const FAINT = [0.31, 0.44, 0.56, 0.69]; // how strong a streak is: one of these four
  const rain = (amount, size) => {
    const { H } = S.fit(size);
    const A = RAIN[amount] ? amount : 'mid';
    const k = H / 600;
    const r = rnd(9);
    return [[160, 16], [110, 24], [50, 34]].map(([n, len], i) => {
      const L = len * RAIN[A].len * (0.5 + 0.5 * k);
      // A sheet's streaks are four shapes, one for each of four strengths (FAINT), not a shape to every streak.
      const d = FAINT.map(() => '');
      for (let j = 0; j < n * RAIN[A].n; j++) {
        const x = r() * 3400; const y = r() * H; const b = Math.min(FAINT.length - 1, Math.floor(r() * FAINT.length));
        const line = (yy, xx) => `M${f1(xx)} ${f1(yy)}l${f1(-L * 0.28)} ${f1(L)}`;
        // Copies further up too, for the sky above a zoomed-out picture; off a normal banner they are never seen.
        d[b] += [0, 1, 2, 3].map((k) => line(y - k * H, x + k * 0.28 * H)).join('');
      }
      // ovs-fast: moved on every screen refresh, not stepped (scene.js).
      return layer(size, `ovs-live ovs-fast wx-rain wx-${A} wx-r${i + 1}`, d.map((p, b) => (p ? `<path d="${p}" opacity="${FAINT[b]}"/>` : '')).join(''));
    }).join('');
  };
  // Snow: the engine's own (scene.js snow, also used at Christmas), with flake counts scaled by how hard it is snowing.
  const SNOW = { light: 0.3, mid: 0.5, heavy: 0.85 };
  const snow = (amount, size) => S.snow(size, [120, 70, 34].map((n) => n * (SNOW[amount] || SNOW.mid)));
  // Fog: soft banks lying in the valleys and over the water, across the whole drawing, drifting slowly as one.
  const FOG = [[2200, 330, 900, 70], [2700, 420, 800, 80], [1700, 470, 900, 70], [2400, 230, 700, 50], [600, 340, 800, 65], [900, 450, 750, 75], [300, 240, 600, 50]];
  const fog = (size) => {
    const { m } = S.fit(size);
    return layer(size, 'ovs-live wx-fog', `<g class="wx-fogbank" filter="url(#wx-fg)">${FOG.map(([cx, cy, rx, ry]) => `<ellipse cx="${cx}" cy="${f1(m(cy))}" rx="${rx}" ry="${f1(m(cy + ry) - m(cy))}"/>`).join('')}</g>`, { wave: 'x 0 -160 30' });
  };

  // Lightning in a thunderstorm: a forked bolt from the clouds to the hills that runs down in steps and flashes back up, somewhere new every 3 to 8 seconds. Each piece is its own small drawing that the GPU reveals and fades (overview.css).
  const lightning = (size) => S.stage(size, 'wx-lt', '<div class="wx-lt-wash"></div>');
  const rand = (a, b) => a + Math.random() * (b - a);
  const channel = (x, y0, y1, step, wob, drift) => {
    const pts = [[x, y0]];
    let [cx, cy] = [x, y0];
    while (cy < y1) {
      cy = Math.min(y1, cy + step * rand(0.6, 1.4));
      cx += (Math.random() - 0.5) * wob + drift;
      pts.push([cx, cy]);
    }
    return pts;
  };
  // Where some points lie, with room round them: [x, y, width, height].
  const around = (pts, pad) => {
    const [xs, ys] = [pts.map(([a]) => a), pts.map(([, b]) => b)];
    const [x, y] = [Math.min(...xs) - pad, Math.min(...ys) - pad];
    return [x, y, Math.max(...xs) + pad - x, Math.max(...ys) + pad - y];
  };
  const strike = (stage, size, later) => {
    const { m } = S.fit(size);
    const fit = (pts) => pts.map(([a, b]) => [a, m(b)]);
    const d = (pts) => `M${pts.map(([a, b]) => `${f1(a)} ${f1(b)}`).join('L')}`;
    const raw = channel(Math.random() < 0.72 ? rand(1550, 3120) : rand(250, 1500), rand(35, 80), rand(300, 370), 18, 26, (Math.random() - 0.5) * 6);
    const main = fit(raw);
    const twigs = Array.from({ length: 2 + Math.floor(Math.random() * 3) }, () => {
      const at = raw[1 + Math.floor(Math.random() * raw.length * 0.6)];
      return fit(channel(at[0], at[1], at[1] + rand(40, 130), 12, 18, (Math.random() < 0.5 ? -1 : 1) * rand(6, 14)));
    });
    // A piece uncovered from its top in n steps over ms, after a wait.
    const wipe = (cls, pts, ms, n, wait) => {
      const at = around(pts, 3).map(f1);
      return `<div class="wx-lt-wipe" data-vars="x:${at[0]};y:${at[1]};w:${at[2]};h:${at[3]};t:${ms}ms;n:${n};d:${wait}ms"><svg class="${cls}" viewBox="${at.join(' ')}" aria-hidden="true"><path d="${d(pts)}"/></svg></div>`;
    };
    const [sy, ry] = [m(raw[0][1] + 60), m(440) - m(60)];
    stage.insertAdjacentHTML('beforeend', `<div class="wx-lt-strike"><div class="wx-lt-sky" data-vars="x:${f1(main[0][0] - 820)};y:${f1(sy - ry)};w:1640;h:${f1(2 * ry)}"></div>`
      + S.sprite('wx-lt-glow', around([main, ...twigs].flat(), 16), `<path filter="url(#wx-ltb)" d="${d(main)}${twigs.map(d).join('')}"/>`)
      + `<div class="wx-lt-bolt">${wipe('wx-lt-core', main, 190, 8, 0)}${twigs.map((t, i) => wipe('wx-lt-twig', t, 150, 6, 50 + i * 25)).join('')}</div></div>`);
    const box = stage.lastElementChild;
    S.vars(box);
    // It runs down its length with the branches slightly behind (the wipes), then the strike: bright, nearly gone, bright again, out.
    const flash = (el, ms, at) => el.animate([0, 0.18, 0.2, 0.3, 0.38, 1].map((offset, i) => ({ opacity: at[i] ?? 0, offset })), { duration: ms, fill: 'forwards' });
    flash(box.querySelector('.wx-lt-bolt'), 1050, [0.6, 0.6, 1, 0.25, 1]);
    flash(box.querySelector('.wx-lt-glow'), 1050, [0, 0, 0.9, 0.2, 0.8]);
    flash(box.querySelector('.wx-lt-sky'), 1250, [0, 0, 0.65, 0.1, 0.5]);
    flash(stage.querySelector('.wx-lt-wash'), 1050, [0, 0, 0.12, 0, 0.08]);
    later(() => box.remove(), 1400);
  };
  // It ends with its stage, and no bolt is created for a banner that can't be seen. It strikes again once the banner is back.
  const storm = (stage, size) => {
    if (S.still()) return;
    const { later, showing, rest } = S.life(stage);
    const next = (ms) => later(() => { if (!showing()) { rest(() => next(rand(800, 3000))); return; } strike(stage, size, later); next(rand(3000, 8000)); }, ms);
    next(1100);
  };

  // Wind: the far shore's pines and the big front pines, each in its own drawing that the GPU leans in gusts (overview.css wx-gust, wx-gale). The still ones in the scene are hidden while it blows (data-gale on the box).
  const gust = (size) => {
    const [right, left] = S.shore[size] || ['', ''];
    return layer(size, 'ovs-live wx-gust', `<g transform="translate(1600 0)"><path class="ovs-l4 ovs-pines" d="${right}"/></g><g transform="translate(1 0)"><path class="ovs-l4 ovs-pines" d="${left}"/></g>`);
  };
  // Each big pine is its own small drawing that leans from its own base, so one on a hillside never slides off it.
  const gale = (size) => S.stage(size, 'wx-gales', (S.near[size] || []).map(([x, y, h]) => S.sprite('wx-gale', [x - h * 0.36, y - h - 2, h * 0.72, h + 2],
    `<path class="ovs-l5 ovs-pines" d="${S.pine(x, y, h)}"/>`)).join(''));

  // The weather's layers on one banner, above the scene's moving layers and below the monsters: overcast, clouds, precipitation. Above the monsters (wx-front): fog, or in wind the big pines. Each is re-laid only when it changes.
  const lay = (box, size) => {
    const lives = box.querySelector(':scope > .ovs-lives');
    if (!lives) return;
    const wx = Sky.now().weather;
    const cover = wx ? coverOf(wx) : 'none';
    const [n, oc] = wx ? COVER[cover] : [0, 0];
    const windy = wx?.kind === 'wind';
    // At Christmas the big pines carry lights and stay still. With reduced motion all of them stay still.
    const bend = windy && S.holiday !== 'christmas' && !S.still();
    const key = wx ? `${wx.kind} ${wx.amount} ${oc ? 1 : 0} ${size}${bend ? ` ${box.dataset.fit}` : ''}` : '';
    const ckey = n ? `${n} ${windy} ${size} ${S.disc}` : '';
    const have = (cls) => box.querySelector(`:scope > .${cls}:not(.wx-out)`);
    if ((box.dataset.wx || '') !== key) {
      box.querySelectorAll(':scope > .wx-overs:not(.wx-clouds)').forEach((e) => e.remove());
      box.dataset.wx = key;
      box.toggleAttribute('data-gale', bend);
      if (wx) {
        if (oc) lives.insertAdjacentHTML('afterend', `<div class="wx-overs wx-under">${overcast(size)}</div>`);
        const falls = (wx.kind === 'rain' ? rain(wx.amount, size) : wx.kind === 'storm' ? rain('heavy', size) + lightning(size) : wx.kind === 'snow' ? snow(wx.amount, size) : '') + (bend ? gust(size) : '');
        const front = wx.kind === 'fog' ? fog(size) : bend ? gale(size) : '';
        const after = [...box.querySelectorAll(':scope > .wx-clouds')].pop() || have('wx-under') || lives;
        after.insertAdjacentHTML('afterend', (falls ? `<div class="wx-overs wx-falls">${falls}</div>` : '') + (front ? `<div class="wx-overs wx-front">${front}</div>` : ''));
        S.vars(box); // the big pines' own drawings, where each stands
        box.querySelectorAll(':scope > .wx-overs > .wx-lt').forEach((stage) => storm(stage, size));
      }
      // For what stands behind the big pines (monsters.js): in wind they are in front of it.
      box.dispatchEvent(new CustomEvent('rabbidlab:weather'));
    }
    if ((box.dataset.wxc || '') !== ckey) {
      const old = [...box.querySelectorAll(':scope > .wx-clouds')];
      old.forEach((e) => { e.classList.add('wx-out'); setTimeout(() => e.remove(), 1300); });
      box.dataset.wxc = ckey;
      if (!ckey) return;
      (have('wx-under') || lives).insertAdjacentHTML('afterend', `<div class="wx-overs wx-clouds${old.length ? ' wx-in' : ''}">${clouds(n, windy, size)}</div>`);
      S.vars(box);
    }
  };
  const fill = () => {
    document.querySelectorAll('[data-scene][data-fit]').forEach((box) => lay(box, 'tall'));
    document.querySelectorAll('.hero-art[data-fit]').forEach((box) => lay(box, 'low'));
  };
  window.RabbidLabWeather = { tint };
  // scene.js announces when a banner was drawn and when the sky changed. It loaded first, so repaint the colours now that the weather's can be added.
  document.addEventListener('rabbidlab:scene', fill);
  window.dispatchEvent(new Event('rabbidlab:sky'));
})();
