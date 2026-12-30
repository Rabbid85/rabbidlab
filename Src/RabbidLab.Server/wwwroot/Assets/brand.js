// The lab's accent, name and icon, kept in this browser and set before the first paint, so a reload never flashes the standard ones.
(() => {
  // name, light shade for lines, main shade for buttons
  const ACCENTS = [
    ['Purple', '#7226FF', '#5900FF'],
    ['Blue', '#8DBBFF', '#3D7FE6'],
    ['Green', '#7FE3B5', '#2FB37A'],
    ['Red', '#FF4D4D', '#E02424'],
    ['Ember', '#FF8A3D', '#E8542F'],
  ];
  const KEY = 'rabbidlab.brand';
  const TAG = 'Lab console';
  const ICON_DOT = /#FF6A45/gi; // in favicon.svg
  const root = document.documentElement;
  const STANDARD = {
    name: null,
    clientName: null,
    icon: null,
    accent: null,
    tagline: null,
    background: null,
    card: 'whole',
    size: 'larger',
    quote: 'visit',
    quoteKind: 'motivational',
    quotes: [],
    look: null, // for whoever is on System
  };

  let now = { ...STANDARD, ...kept() };

  function kept() {
    try {
      return JSON.parse(localStorage.getItem(KEY) || '{}');
    } catch {
      return {};
    }
  }

  function keep() {
    try {
      localStorage.setItem(KEY, JSON.stringify(now));
    } catch {
      // too big or no storage, the server says it again next time
    }
  }

  function lighter(hex, share) {
    const parts = [1, 3, 5].map((start) => {
      const part = parseInt(hex.slice(start, start + 2), 16);
      return Math.round(part + (255 - part) * share).toString(16).padStart(2, '0');
    });
    return `#${parts.join('')}`;
  }

  // undefined for a custom color
  function findAccent(hex) {
    if (!hex) {
      return ACCENTS.find(([name]) => name === 'Ember');
    }

    // an older red some labs still have
    if (hex.toLowerCase() === '#e0405a') {
      return ACCENTS.find(([name]) => name === 'Red');
    }

    return ACCENTS.find(([, , main]) => main.toLowerCase() === hex.toLowerCase());
  }

  // light and main, nothing for the standard one
  function shades(hex) {
    if (!/^#[0-9a-f]{6}$/i.test(hex || '')) {
      return [];
    }

    const accent = findAccent(hex);
    return accent ? accent.slice(1) : [lighter(hex, 0.15), hex];
  }

  function setColors() {
    const [light, main] = shades(now.accent);
    const colors = {
      '--accent': main,
      '--accent-line': light,
      '--accent-hover': light,
      '--accent-soft': light,
      '--ember': main && `linear-gradient(90deg, ${light}, ${main})`,
      '--foam': light && lighter(light, 0.5),
    };
    for (const [name, color] of Object.entries(colors)) {
      if (color) {
        root.style.setProperty(name, color);
      } else {
        root.style.removeProperty(name);
      }
    }
  }

  // an icon that isn't square goes in the middle of a square one, the tab would stretch it
  async function squared(source) {
    const image = new Image();
    image.src = source;
    try {
      await image.decode();
      const { naturalHeight: height, naturalWidth: width } = image;
      if (width === height) {
        return source;
      }

      const longest = Math.max(width, height);
      const side = Math.min(longest, 128);
      const scale = side / longest;
      const canvas = document.createElement('canvas');
      canvas.width = side;
      canvas.height = side;
      const left = (side - width * scale) / 2;
      const top = (side - height * scale) / 2;
      canvas.getContext('2d').drawImage(image, left, top, width * scale, height * scale);
      return canvas.toDataURL('image/png');
    } catch {
      return source;
    }
  }

  // Rabbid Lab's own icon with its dot in the accent
  async function inAccent(main) {
    try {
      const drawing = await (await fetch('favicon.svg')).text();
      return `data:image/svg+xml,${encodeURIComponent(drawing.replace(ICON_DOT, main))}`;
    } catch {
      return 'favicon.svg';
    }
  }

  function makeTabIcon(main) {
    if (now.icon) {
      return squared(now.icon);
    }
    return main ? inAccent(main) : 'favicon.svg';
  }

  let iconFor = '';

  async function setTabIcon() {
    const [, main = ''] = shades(now.accent);
    const wanted = now.icon || main;
    if (wanted === iconFor) {
      return;
    }

    iconFor = wanted;
    const address = await makeTabIcon(main);
    // another one was set meanwhile
    if (wanted === iconFor) {
      document.querySelector('link[rel="icon"]').href = address;
    }
  }

  // signin.css reads the card's look here
  function setCard() {
    root.dataset.siCard = now.card;
    root.dataset.siSize = now.size;
  }

  function show() {
    setColors();
    setTabIcon();
    setCard();
  }

  // the server leaves out what the lab never changed
  function apply(brand) {
    const known = Object.entries(brand || {}).filter(([name, value]) => name in STANDARD && value);
    now = { ...STANDARD, ...Object.fromEntries(known) };
    keep();
    show();
    window.dispatchEvent(new Event('rabbidlab:brand'));
    return now;
  }

  // null when a tag has no value here, half a line is worse than the standard one
  function fill(tagline, values = {}) {
    if (!tagline) {
      return null;
    }

    let isMissing = false;
    const text = tagline.replace(/\{([a-z]+)\}/g, (tag, name) => {
      isMissing ||= !values[name];
      return values[name];
    });
    return isMissing ? null : text;
  }

  // brand-paint.js calls it as soon as the marked elements are there, before any other script
  function paint() {
    if (now.name) {
      for (const element of document.querySelectorAll('[data-brand-name]')) {
        element.textContent = now.name;
      }
    }

    const tagline = fill(now.tagline);
    if (tagline) {
      for (const element of document.querySelectorAll('[data-brand-tag]')) {
        element.textContent = tagline;
      }
    }

    if (now.icon) {
      for (const image of document.querySelectorAll('[data-brand-img]')) {
        image.src = now.icon;
        image.hidden = false;
      }
      for (const mark of document.querySelectorAll('[data-brand-mark]')) {
        mark.classList.add('gone');
      }
    }
  }

  show();
  if (now.name) {
    document.title = now.name;
  }

  window.RabbidLabBrand = {
    ACCENTS,
    TAG,
    findAccent,
    shades,
    apply,
    paint,
    fill,
    get now() {
      return now;
    },
  };
})();
