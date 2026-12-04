// Baking the banners ("could this be rebuilt to be better performance GPU handling?", then "baked, lake."). Each banner's
// drawing (scene.js) is drawn by the browser once into pictures at the screen's own pixels, and its SVG put away: the sky
// with its still stars, and the land and the lake, each a canvas in its drawing's place. The stars that twinkle, the
// moon's light on the water and the Christmas bulbs become small pictures drawn on one canvas on the banner's beat, faded
// and stretched as their own layers are; those layers stay, unseen, for the beat and the setting sun to step as before.
// The moon or the sun, the shooting star, the snow, the weather, the wind's pines and the monsters stay as they are.
// It bakes again for a new size or pixel density, for a new drawing (scene.js lay), when the wind hides the still pines,
// and once a new sky's colours have finished turning. If baking fails the drawing stays as it was.
(() => {
  const S = window.RabbidLabScene;
  // ?bake=off shows the drawings unbaked, to compare (as scene.js's ?time=).
  if (!S || typeof createImageBitmap !== 'function' || new URLSearchParams(location.search).get('bake') === 'off') return;
  const root = document.documentElement;

  // A copy of a drawing that stands on its own: each part's look as the page's styles worked it out, written on it as
  // attributes (style attributes are refused by the page's policy), with the shared gradients and blurs in it.
  const LOOK = ['fill', 'fill-opacity', 'fill-rule', 'stroke', 'stroke-width', 'stroke-opacity', 'stroke-linecap', 'stroke-linejoin',
    'opacity', 'stop-color', 'stop-opacity', 'filter', 'clip-path', 'mask', 'display', 'visibility'];
  const local = (v) => v.replace(/url\("?[^"#)]*(#[^")]+)"?\)/g, 'url($1)');
  const alone = (svg, defs = null) => {
    const copy = svg.cloneNode(true);
    const to = copy.querySelectorAll('*');
    svg.querySelectorAll('*').forEach((el, i) => {
      const cs = getComputedStyle(el);
      LOOK.forEach((p) => to[i].setAttribute(p, local(cs.getPropertyValue(p))));
      to[i].removeAttribute('class');
    });
    if (defs) copy.prepend(defs.cloneNode(true));
    ['class', 'style', 'data-vars', 'data-wave'].forEach((a) => copy.removeAttribute(a));
    return copy;
  };
  // The copy as a picture w × h pixels, showing view (x, y, w, h in the drawing's units).
  const picture = async (copy, w, h, view) => {
    copy.setAttribute('viewBox', view.map((v) => v.toFixed(3)).join(' '));
    copy.setAttribute('preserveAspectRatio', 'none');
    copy.setAttribute('width', w);
    copy.setAttribute('height', h);
    const img = new Image(w, h);
    img.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(new XMLSerializer().serializeToString(copy))}`;
    await img.decode();
    return createImageBitmap(img);
  };
  // Where a layer's shapes are on the banner (x, y, w, h in its pixels), a little wider for their blur.
  const spread = (svg, at, pad) => {
    let [x0, y0, x1, y1] = [Infinity, Infinity, -Infinity, -Infinity];
    svg.querySelectorAll('path, rect, circle, ellipse').forEach((el) => {
      const r = el.getBoundingClientRect();
      if (!r.width && !r.height) return;
      [x0, y0, x1, y1] = [Math.min(x0, r.left), Math.min(y0, r.top), Math.max(x1, r.right), Math.max(y1, r.bottom)];
    });
    if (x0 === Infinity) return null;
    const [x, y] = [Math.max(0, x0 - pad - at.left), Math.max(0, y0 - pad - at.top)];
    const [w, h] = [Math.min(at.width, x1 + pad - at.left) - x, Math.min(at.height, y1 + pad - at.top) - y];
    return w > 0 && h > 0 ? [x, y, w, h] : null;
  };
  // The layers baked onto the canvas: what twinkles, what shimmers, the Christmas bulbs.
  const MOVING = '.ovs-tw, .ovs-shim, .ovs-twinkle';

  // Whether the page is hiding the banner (console.css body.booting): every part takes that on, and would be copied hidden.
  const hidden = (box) => getComputedStyle(box).visibility !== 'visible';

  const boxes = new Map(); // each banner's box and what is baked of it
  const sheet = (cls, [x, y, w, h], dpr) => {
    const c = document.createElement('canvas');
    c.className = `ovs-bake ${cls}`;
    Object.assign(c, { width: w, height: h });
    [['left', x], ['top', y], ['width', w], ['height', h]].forEach(([k, v]) => c.style.setProperty(k, `${v / dpr}px`));
    return c;
  };
  // The moving layers' pictures, each as its own layer is now: its fade (the beat's, or the setting sun's), its stretch.
  const draw = (b) => {
    const p = b.p;
    if (!p) return;
    const g = p.fx.getContext('2d');
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.clearRect(0, 0, p.fx.width, p.fx.height);
    p.parts.forEach((s) => {
      const a = parseFloat(getComputedStyle(s.el).opacity);
      if (!(a > 0)) return;
      const k = Number(/scaleX\(([-\d.]+)\)/.exec(s.el.style.transform)?.[1] ?? 1);
      g.globalAlpha = Math.min(1, a);
      g.setTransform(k, 0, 0, 1, s.ox * (1 - k), 0);
      g.drawImage(s.bm, s.x, s.y);
    });
  };
  // Back to the drawing as it is, while it waits to bake again.
  const unbake = (b) => {
    b.round += 1;
    b.p?.bms.forEach((bm) => bm.close());
    b.p = null;
    b.box.querySelectorAll('.ovs-bake').forEach((c) => c.remove());
    b.box.querySelectorAll('.ovs-baked, .ovs-unseen').forEach((el) => el.classList.remove('ovs-baked', 'ovs-unseen'));
  };
  const make = async (b) => {
    unbake(b);
    const round = b.round;
    const { box } = b;
    const stills = [...box.querySelectorAll(':scope > svg.ovs:not(.ovs-live)')];
    const lives = box.querySelector(':scope > .ovs-lives');
    const defsSvg = document.querySelector('svg.ovs-defs');
    const at = box.getBoundingClientRect();
    // A hidden banner stays a drawing, and bakes when it shows (below).
    b.unseen = hidden(box);
    if (b.unseen || !stills.length || !defsSvg || !at.width || !at.height || root.classList.contains('ovs-flat')) return;
    const dpr = Math.min(2, window.devicePixelRatio || 1);
    const m = stills[0].getScreenCTM();
    if (!m) return;
    // Every colour as it ends, not part way through turning.
    box.classList.add('ovs-baking');
    let defs;
    let jobs;
    const moving = lives ? [...lives.querySelectorAll(`:scope > svg.ovs-live:is(${MOVING})`)] : [];
    try {
      defs = alone(defsSvg).querySelector('defs');
      const piece = async (copy, [x, y, w, h]) => {
        const [dx, dy] = [Math.floor(x * dpr), Math.floor(y * dpr)];
        const [dw, dh] = [Math.max(1, Math.ceil((x + w) * dpr) - dx), Math.max(1, Math.ceil((y + h) * dpr) - dy)];
        const view = [(at.left + dx / dpr - m.e) / m.a, (at.top + dy / dpr - m.f) / m.d, dw / dpr / m.a, dh / dpr / m.d];
        return { x: dx, y: dy, w: dw, h: dh, bm: await picture(copy, dw, dh, view) };
      };
      // A zoomed-out picture (scene.js bandOf) has sky above its box too: that is baked with it.
      const band = box.classList.contains('ovs-low') ? parseFloat(getComputedStyle(box).getPropertyValue('--ovs-band')) || 0 : 0;
      jobs = [
        ...stills.map((svg) => piece(alone(svg, defs), [0, -band, at.width, at.height + band]).then((s) => ({ ...s, svg }))),
        ...moving.map((el) => {
          const box2 = spread(el, at, el.matches('.ovs-shim') ? 6 : 3);
          if (!box2) return null;
          const ox = parseFloat(getComputedStyle(el).transformOrigin) * dpr;
          return piece(alone(el, defs), box2).then((s) => ({ ...s, el, ox }));
        }).filter(Boolean),
      ];
    } finally {
      box.classList.remove('ovs-baking');
    }
    try {
      const done = await Promise.all(jobs);
      if (round !== b.round || !box.isConnected) { done.forEach((s) => s.bm.close()); return; }
      const full = [0, 0, Math.ceil(at.width * dpr), Math.ceil(at.height * dpr)];
      const p = { parts: [], bms: done.map((s) => s.bm), fx: null };
      done.forEach((s) => {
        if (s.svg) {
          const c = sheet('ovs-bake-still', [s.x, s.y, s.w, s.h], dpr);
          c.getContext('2d').drawImage(s.bm, 0, 0);
          s.svg.after(c);
          s.svg.classList.add('ovs-baked');
        } else {
          p.parts.push(s);
          s.el.classList.add('ovs-unseen');
        }
      });
      if (lives && p.parts.length) {
        p.fx = sheet('ovs-bake-fx', full, dpr);
        lives.prepend(p.fx);
      }
      b.p = p.fx ? p : { ...p, parts: [] };
      if (p.fx) draw(b);
      b.size = `${Math.round(at.width)}x${Math.round(at.height)}`;
      b.dppx?.removeEventListener('change', b.again);
      b.dppx = matchMedia(`(resolution: ${window.devicePixelRatio}dppx)`);
      b.dppx.addEventListener('change', b.again);
      delete box.dataset.bake;
    } catch {
      unbake(b);
      box.dataset.bake = 'failed';
    }
  };

  // A banner baked, and kept baked: again for a new size (once the window stops changing), a new drawing in it, or the
  // wind hiding its still pines.
  const sized = new ResizeObserver((list) => list.forEach((e) => {
    const b = boxes.get(e.target);
    if (!b) return;
    const now = `${Math.round(e.contentRect.width)}x${Math.round(e.contentRect.height)}`;
    if (now !== b.size) b.again();
  }));
  // Only a drawing laid again counts (scene.js lay), not the weather, the monsters or these canvases coming and going.
  const drawing = (n) => n.nodeType === 1 && n.matches('svg.ovs:not(.ovs-live), .ovs-lives');
  const changed = new MutationObserver((list) => {
    const hit = new Set();
    list.forEach((r) => {
      const b = boxes.get(r.target);
      if (b && (r.type === 'attributes' || [...r.addedNodes, ...r.removedNodes].some(drawing))) hit.add(b);
    });
    hit.forEach((b) => b.again(60));
  });
  const watch = (box) => {
    if (boxes.has(box)) return;
    const b = { box, round: 0, p: null, size: '', wait: 0, dppx: null, unseen: false };
    b.again = (ms) => {
      unbake(b);
      clearTimeout(b.wait);
      b.wait = setTimeout(() => { if (box.isConnected) make(b); else forget(box); }, typeof ms === 'number' ? ms : 150);
    };
    boxes.set(box, b);
    sized.observe(box);
    changed.observe(box, { childList: true, attributes: true, attributeFilter: ['data-gale'] });
    if (!S.still()) S.beat(box, () => draw(b), 2);
    make(b);
  };
  const forget = (box) => {
    const b = boxes.get(box);
    if (!b) return;
    unbake(b);
    sized.unobserve(box);
    b.dppx?.removeEventListener('change', b.again);
    boxes.delete(box);
  };
  document.querySelectorAll('[data-live]').forEach(watch);
  document.addEventListener('rabbidlab:scene', (e) => { if (e.target instanceof Element && 'live' in e.target.dataset) watch(e.target); });
  // The console has started (console.js takes body.booting off): the banners that waited for it bake.
  new MutationObserver(() => boxes.forEach((b) => { if (b.unseen && !hidden(b.box)) b.again(0); }))
    .observe(document.body, { attributes: true, attributeFilter: ['class'] });

  // A new sky (the time of day, a holiday's colours, light or dark, the accent, the sun setting or rising): the drawings
  // show as they are while their colours turn, and bake again once they have (2.4 s, overview.css).
  const sky = () => {
    const cs = getComputedStyle(root);
    return [root.dataset.theme, root.dataset.sky, [...root.classList].filter((c) => c.startsWith('ovs-')).join(' '), cs.getPropertyValue('--accent'),
      ...[...root.style].filter((p) => p.startsWith('--sk-')).map((p) => `${p}:${root.style.getPropertyValue(p)}`)].join('|');
  };
  let was = sky();
  let turning = 0;
  new MutationObserver(() => {
    const now = sky();
    if (now === was) return;
    was = now;
    boxes.forEach((b) => { unbake(b); clearTimeout(b.wait); });
    clearTimeout(turning);
    turning = setTimeout(() => boxes.forEach((b) => b.again(0)), 2700);
  }).observe(root, { attributes: true, attributeFilter: ['class', 'style', 'data-theme', 'data-sky'] });
})();
