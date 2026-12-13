// The View drop-down: one button that says the view a page is in, and opens the views there are, each with a small picture of what is on the page now drawn that way. Links and Sensors have it.
(() => {
  const R = window.RabbidLab;
  const { svg, esc } = R;

  // o: { button (with an icon, a span and a chevron), menu (a popover), views() ([key, name, icon, line]), now() (the key in use), mini(key) (what the picture holds), pick(key), painted(menu) }
  R.viewMenu = (o) => {
    const draw = () => {
      const [, name, icon] = o.views().find(([k]) => k === o.now()) || o.views()[0];
      o.button.querySelector('use').setAttribute('href', `#i-${icon}`);
      o.button.querySelector('span').textContent = name;
      o.button.setAttribute('aria-label', `View: ${name}`);
    };
    o.menu.addEventListener('beforetoggle', (e) => {
      o.button.setAttribute('aria-expanded', String(e.newState === 'open'));
      if (e.newState !== 'open') return;
      const on = o.now();
      o.menu.innerHTML = `<div class="vm-list" role="listbox" aria-label="View">${o.views().map(([k, name, , line]) => `<div class="vm-opt${on === k ? ' on' : ''}" role="option" tabindex="0" aria-selected="${on === k}" data-vm="${esc(k)}">`
        + `<div class="vm-prev" inert aria-hidden="true">${o.mini(k)}</div><span class="vm-words"><b>${esc(name)}</b><small>${esc(line)}</small></span>${on === k ? svg('check') : '<i></i>'}</div>`).join('')}</div>`;
      o.painted?.(o.menu);
    });
    o.menu.addEventListener('toggle', (e) => {
      if (e.newState !== 'open') return o.menu.replaceChildren(); // its pictures go, so nothing else finds what is drawn in them
      // Opened from the dock, with the button's own line scrolled away: under the dock's button instead.
      const r = document.querySelector(`.dock:not([hidden]) [data-for="${o.button.id}"]`)?.getBoundingClientRect();
      if (r && o.button.getBoundingClientRect().bottom < r.bottom) {
        Object.assign(o.menu.style, { position: 'fixed', inset: 'auto', margin: '0', top: `${r.bottom + 8}px`, left: `${Math.max(8, Math.min(r.left, innerWidth - o.menu.offsetWidth - 8))}px` });
      } else o.menu.removeAttribute('style');
      o.menu.querySelector('.vm-opt.on')?.focus();
    });
    o.menu.addEventListener('click', (e) => {
      const opt = e.target.closest('[data-vm]');
      if (!opt) return;
      o.menu.hidePopover();
      o.pick(opt.dataset.vm);
    });
    o.menu.addEventListener('keydown', (e) => {
      const opts = [...o.menu.querySelectorAll('[data-vm]')];
      const i = opts.indexOf(document.activeElement);
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault();
        opts[(i + (e.key === 'ArrowDown' ? 1 : opts.length - 1)) % opts.length].focus();
      } else if ((e.key === 'Enter' || e.key === ' ') && i >= 0) {
        e.preventDefault();
        opts[i].click();
      }
    });
    return { draw };
  };
})();
