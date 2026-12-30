// The small things every script uses. Everything shared sits on window.RabbidLab, and that starts here.
(() => {
  const ESCAPED = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };

  function $(id) {
    return document.getElementById(id);
  }

  function esc(text) {
    return String(text ?? '').replace(/[&<>"']/g, (character) => ESCAPED[character]);
  }

  function svg(icon, className = '') {
    return `<svg${className ? ` class="${className}"` : ''}><use href="#i-${icon}"/></svg>`;
  }

  // no text hides the line
  function say(id, text) {
    $(id).hidden = !text;
    $(id).textContent = text || '';
  }

  // "(service) ADFS" is SA, not "(A"
  function initials(name) {
    const words = String(name || '?').split(/[^\p{L}\p{N}]+/u).filter(Boolean);
    const first = words[0]?.[0] || '?';
    const last = words.length > 1 ? words[words.length - 1][0] : '';
    return (first + last).toUpperCase();
  }

  // the page allows no style attributes, so colors come in data-color
  function paint(root) {
    for (const element of root.querySelectorAll('[data-color]')) {
      element.style.setProperty('--c', element.dataset.color);
    }
  }

  function wait(milliseconds) {
    return new Promise((done) => {
      setTimeout(done, milliseconds);
    });
  }

  // a field for the filter window
  function fld(key, label, type, get, more = {}) {
    return { key, label, type, get, ...more };
  }

  // storage can be full or switched off, the page works without it
  function stored(key) {
    try {
      return localStorage.getItem(key);
    } catch {
      return null;
    }
  }

  function store(key, value) {
    try {
      localStorage.setItem(key, value);
    } catch {
      // gone when the page closes
    }
  }

  function saved(key) {
    try {
      return JSON.parse(localStorage.getItem(key) || 'null');
    } catch {
      return null;
    }
  }

  // nothing takes it away
  function save(key, value) {
    try {
      if (value == null) {
        localStorage.removeItem(key);
      } else {
        localStorage.setItem(key, JSON.stringify(value));
      }
    } catch {
      // gone when the page closes
    }
  }

  window.RabbidLab = {
    $,
    esc,
    svg,
    say,
    initials,
    paint,
    wait,
    fld,
    stored,
    store,
    saved,
    save,
    palette: window.RabbidLabColours.roles,
  };
})();
