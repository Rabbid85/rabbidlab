// The lab's branding on the console and sign-in page: the accent colour everywhere (buttons, bars, flask, logo dot, favicon) and the lab's icon in the tab. The last look is cached in this browser and applied before first paint, so a reload never flashes the default; the server's value follows.
(() => {
  // Each accent: name, a light shade for lines and a main one for buttons. Purple is the default for new installs (Settings.cs); its light shade matches what a custom #5900FF got. Amber was removed: a lab that had it keeps it as a custom colour.
  const SWATCHES = [['Ember', '#FF8A3D', '#E8542F'], ['Purple', '#7226FF', '#5900FF'], ['Green', '#7FE3B5', '#2FB37A'], ['Teal', '#6FDCDC', '#1FA3A8'],
    ['Blue', '#8DBBFF', '#3D7FE6'], ['Indigo', '#9EA3FF', '#5B62E8'], ['Violet', '#C79BF0', '#8E52D6'], ['Pink', '#F68CC6', '#D6448E'], ['Red', '#FF4D4D', '#E02424']];
  const KEY = 'rabbidlab.brand';
  const lighter = (hex, by) => `#${[1, 3, 5].map((i) => { const c = parseInt(hex.slice(i, i + 2), 16); return Math.round(c + (255 - c) * by).toString(16).padStart(2, '0'); }).join('')}`;
  // Which swatch an accent is (-1: a colour of the person's own, 0: none set, so Ember).
  const swatch = (accent) => {
    if (!accent) return 0;
    const a = accent.toLowerCase();
    if (a === '#e0405a') return 8; // the red before 1.1.21 was pinker: a lab that picked it gets the red that's there now
    return SWATCHES.findIndex((s) => s[2].toLowerCase() === a);
  };
  // An accent's light and main shades; nothing for Rabbid Lab's own.
  const shades = (accent) => {
    if (!/^#[0-9a-f]{6}$/i.test(accent || '')) return [];
    const i = swatch(accent);
    return i >= 0 ? [SWATCHES[i][1], SWATCHES[i][2]] : [lighter(accent, 0.15), accent];
  };
  // Sign-in card defaults (Settings > Appearance > Sign-in page), and the lab's look for people on System.
  const SIGNIN = { card: 'whole', style: 'black', glass: 52, size: 'larger', quote: 'visit', quoteKind: 'motivational', quotes: [] };
  let now = { name: null, icon: null, accent: null, tagline: null, background: null, ...SIGNIN, look: null };
  try {
    now = { ...now, ...JSON.parse(localStorage.getItem(KEY) || '{}') };
  } catch {
    // Rabbid Lab's own look until the page says otherwise.
  }
  const colours = () => {
    const [light, main] = shades(now.accent);
    const set = { '--accent': main, '--accent-line': light, '--accent-hover': light, '--accent-soft': light,
      '--ember': main && `linear-gradient(90deg, ${light}, ${main})`, '--foam': light && lighter(light, 0.5) };
    for (const [k, v] of Object.entries(set)) {
      if (v) document.documentElement.style.setProperty(k, v);
      else document.documentElement.style.removeProperty(k);
    }
  };
  // A lab icon that isn't square, in the middle of a square one, so the tab can't stretch it.
  const squared = (src) => new Promise((done) => {
    const img = new Image();
    img.onload = () => {
      const w = img.naturalWidth;
      const h = img.naturalHeight;
      if (!w || !h || w === h) return done(src);
      try {
        const side = Math.min(Math.max(w, h), 128);
        const k = side / Math.max(w, h);
        const c = document.createElement('canvas');
        c.width = side;
        c.height = side;
        c.getContext('2d').drawImage(img, (side - w * k) / 2, (side - h * k) / 2, w * k, h * k);
        done(c.toDataURL('image/png'));
      } catch {
        done(src);
      }
    };
    img.onerror = () => done(src);
    img.src = src;
  });
  // The tab's icon: the lab's own, or Rabbid Lab's with its dot in the accent.
  let asked = 0;
  const tabIcon = async () => {
    const link = document.querySelector('link[rel="icon"]');
    if (!link) return;
    const [, main] = shades(now.accent);
    const mine = ++asked;
    let href = now.icon ? await squared(now.icon) : 'favicon.svg';
    if (!now.icon && main) {
      try {
        const svg = await (await fetch('favicon.svg')).text();
        href = `data:image/svg+xml,${encodeURIComponent(svg.replace(/#FF6A45/gi, main))}`;
      } catch {
        // The plain one will do.
      }
    }
    if (mine === asked) link.href = href;
  };
  // Sets the sign-in card's look on <html> before first paint: card and size (signin.css), style and glass opacity through the style engine (style.js, signin part).
  const card = () => {
    const d = document.documentElement;
    d.dataset.siCard = now.card || SIGNIN.card;
    d.dataset.siSize = now.size || SIGNIN.size;
    window.RabbidLabStyle?.set('signin', now.style || SIGNIN.style, now.glass || SIGNIN.glass);
  };
  const apply = (brand) => {
    now = { name: brand?.name || null, clientName: brand?.clientName || null, icon: brand?.icon || null, accent: brand?.accent || null, tagline: brand?.tagline || null,
      background: brand?.background || null, card: brand?.card || SIGNIN.card, style: brand?.style || SIGNIN.style, glass: brand?.glass || SIGNIN.glass,
      size: brand?.size || SIGNIN.size, quote: brand?.quote || SIGNIN.quote, quoteKind: brand?.quoteKind || SIGNIN.quoteKind,
      quotes: Array.isArray(brand?.quotes) ? brand.quotes : [], look: brand?.look || null };
    try {
      localStorage.setItem(KEY, JSON.stringify(now));
    } catch {
      // Too big to keep, or no storage: it's asked for again next time.
    }
    colours();
    tabIcon();
    card();
    window.dispatchEvent(new Event('rabbidlab:brand'));
    return now;
  };
  colours();
  tabIcon();
  card();
  // The tagline with its tags filled in from what the page knows. Null if a tag has no value here (the sign-in page has no username), so the page shows "Lab console" instead of half a line.
  const TAG = 'Lab console';
  const fill = (tagline, known = {}) => {
    if (!tagline) return null;
    let missing = false;
    const text = tagline.replace(/\{([a-z]+)\}/g, (all, k) => {
      const v = known[k];
      if (v == null || v === '') missing = true;
      return v ?? '';
    });
    return missing ? null : text;
  };
  // Runs before the page's own scripts: fills the lab's name and icon wherever marked (data-brand-name, data-brand-img, data-brand-mark) from the browser cache, so a reload never shows Rabbid Lab's first. brand-paint.js calls it right after those elements are parsed.
  const paint = (root = document) => {
    if (now.name) root.querySelectorAll('[data-brand-name]').forEach((e) => { e.textContent = now.name; });
    const tag = fill(now.tagline);
    if (tag) root.querySelectorAll('[data-brand-tag]').forEach((e) => { e.textContent = tag; });
    if (!now.icon) return;
    root.querySelectorAll('[data-brand-img]').forEach((e) => {
      e.src = now.icon;
      e.hidden = false;
    });
    root.querySelectorAll('[data-brand-mark]').forEach((e) => e.classList.add('gone'));
  };
  if (now.name) document.title = now.name;
  window.RabbidLabBrand = { SWATCHES, swatch, shades, apply, paint, fill, TAG, get now() { return now; } };
})();
