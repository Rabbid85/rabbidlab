// the View drop-down on Links and Sensors: each way to see the page, with a small picture of it
(() => {
  const R = window.RabbidLab;
  const { svg, esc } = R;

  function viewLine([key, name, , about], isOn, picture) {
    return `
      <div class="vm-opt${isOn ? ' on' : ''}" role="option" tabindex="0" aria-selected="${isOn}" data-vm="${esc(key)}">
        <div class="vm-prev" inert aria-hidden="true">${picture}</div>
        <span class="vm-words">
          <b>${esc(name)}</b>
          <small>${esc(about)}</small>
        </span>
        ${isOn ? svg('check') : '<i></i>'}
      </div>`;
  }

  // views() gives [key, name, icon, about it] for each. mini draws the picture, painted runs once they're all in
  R.viewMenu = ({ button, menu, views, now, mini, pick, painted }) => {
    function draw() {
      const all = views();
      const [, name, icon] = all.find(([key]) => key === now()) || all[0];
      button.querySelector('use').setAttribute('href', `#i-${icon}`);
      button.querySelector('span').textContent = name;
      button.setAttribute('aria-label', `View: ${name}`);
    }

    function drawViews() {
      const lineOf = (view) => viewLine(view, view[0] === now(), mini(view[0]));
      menu.innerHTML = `<div class="vm-list" role="listbox" aria-label="View">${views().map(lineOf).join('')}</div>`;
      painted?.(menu);
    }

    // opened from the dock, with the real button scrolled away: goes under the dock's button
    function place() {
      const docked = document.querySelector(`.dock:not([hidden]) [data-for="${button.id}"]`)?.getBoundingClientRect();
      if (!docked || button.getBoundingClientRect().bottom >= docked.bottom) {
        menu.removeAttribute('style');
        return;
      }

      Object.assign(menu.style, {
        position: 'fixed',
        inset: 'auto',
        margin: '0',
        top: `${docked.bottom + 8}px`,
        left: `${Math.max(8, Math.min(docked.left, innerWidth - menu.offsetWidth - 8))}px`,
      });
    }

    menu.addEventListener('beforetoggle', (event) => {
      const isOpening = event.newState === 'open';
      button.setAttribute('aria-expanded', String(isOpening));
      if (isOpening) {
        drawViews();
      }
    });

    menu.addEventListener('toggle', (event) => {
      if (event.newState !== 'open') {
        menu.replaceChildren(); // the pictures look like real rows, nothing else should find them
        return;
      }
      place();
      menu.querySelector('.vm-opt.on')?.focus();
    });

    menu.addEventListener('click', (event) => {
      const line = event.target.closest('[data-vm]');
      if (line) {
        menu.hidePopover();
        pick(line.dataset.vm);
      }
    });

    menu.addEventListener('keydown', (event) => {
      const step = { ArrowDown: 1, ArrowUp: -1 }[event.key];
      const all = [...menu.querySelectorAll('[data-vm]')];
      const at = all.indexOf(document.activeElement);
      if (step) {
        event.preventDefault();
        all.at((at + step) % all.length).focus();
      } else if (['Enter', ' '].includes(event.key) && at >= 0) {
        event.preventDefault();
        all[at].click();
      }
    });

    return { draw };
  };
})();
