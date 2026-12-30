// the box that opens under a button: a list to tick, or a plain menu. picker-choose.js and picker-range.js have the rest
(() => {
  const R = window.RabbidLab;
  const { esc, svg, saved, save } = R;
  const EVENTS = ['click', 'change', 'input', 'keydown'];
  const GAP = 6; // under the button
  const EDGE = 8; // from the side of the window

  const box = document.createElement('div');
  box.className = 'gear-menu xpick';
  box.setAttribute('popover', 'auto');
  document.body.append(box);

  let opened = null; // { key, shut, click, change, input, keydown }
  let closed = { key: '', at: 0 };

  box.addEventListener('beforetoggle', (event) => {
    if (event.newState === 'closed') {
      closed = { key: opened?.key || '', at: performance.now() };
      opened?.shut?.();
      opened = null;
    }
  });
  EVENTS.forEach((type) => box.addEventListener(type, (event) => opened?.[type]?.(event)));
  addEventListener('hashchange', close); // its button may be on the page that was left

  function close() {
    if (box.matches(':popover-open')) {
      box.hidePopover();
    }
  }

  // false when this click is the one that just closed it
  function canOpen(key) {
    if (box.matches(':popover-open')) {
      const isSame = opened?.key === key;
      box.hidePopover();
      return !isSame;
    }
    return closed.key !== key || performance.now() - closed.at >= 350;
  }

  function place(anchor, { right = false, wide = false }) {
    const button = anchor.getBoundingClientRect();
    box.style.setProperty('min-width', wide ? `${button.width}px` : '');
    box.style.setProperty('left', '0px');
    box.style.setProperty('top', '0px');
    box.showPopover();

    const { offsetWidth: width, offsetHeight: height } = box;
    const under = button.bottom + GAP;
    const over = button.top - GAP - height;
    const isOver = under + height > innerHeight - EDGE && over > EDGE;
    const left = right ? button.right - width : button.left;
    box.style.setProperty('left', `${Math.max(EDGE, Math.min(left, innerWidth - width - EDGE))}px`);
    box.style.setProperty('top', `${isOver ? over : under}px`);
  }

  // handlers get the events in the box. right lines it up with the button's right side, wide makes it as wide
  function show(anchor, { kind, html, handlers, right, wide }) {
    // an open dialog only takes clicks inside itself
    const home = anchor.closest('dialog') || document.body;
    if (box.parentNode !== home) {
      home.append(box);
    }

    opened = handlers;
    box.className = `gear-menu xpick ${kind}`;
    box.innerHTML = html;
    handlers.draw?.();
    place(anchor, { right, wide });
  }

  function findBox(name, hint, label = hint) {
    return `
      <label class="${name}">
        ${svg('search')}
        <input type="search" placeholder="${esc(hint)}" aria-label="${esc(label)}" autocomplete="off" spellcheck="false">
      </label>`;
  }

  function footButton({ label, icon }, index) {
    return `
      <button type="button" class="am-link" data-pick-foot="${index}">
        ${icon ? svg(icon) : ''}
        <span>${esc(label)}</span>
      </button>`;
  }

  // how many have it, or a star to keep it on top
  function countOrStar(item, stars) {
    if (item.n != null) {
      return `<small class="xpick-n${item.n ? '' : ' zero'}">${item.n.toLocaleString()}</small>`;
    }
    if (!stars) {
      return '';
    }

    const isOn = stars.has(item.key) ? ' on' : '';
    return `<button type="button" class="xpick-star${isOn}" data-pick-star="${esc(item.key)}" aria-label="Pin to top">★</button>`;
  }

  function tickRow(item, picked, stars) {
    return `
      <label class="xpick-row">
        <input type="checkbox" data-pick="${esc(item.key)}"${picked.has(item.key) ? ' checked' : ''}>
        <span class="ell">${esc(item.label)}</span>
        ${countOrStar(item, stars)}
      </label>`;
  }

  // items: { key, label, n }. picked is a Set and changes in place
  function open(anchor, { key, starKey = key, items, picked, change, stars = true, clear = true, foot = [], right }) {
    if (!canOpen(key)) {
      return;
    }

    const starsKey = `rabbidlab.pick.star.${starKey}`;
    const starred = new Set(saved(starsKey) || []);

    function draw() {
      const text = box.querySelector('input[type="search"]').value.trim().toLowerCase();
      const rows = items
        .filter((item) => item.label.toLowerCase().includes(text))
        .sort((a, b) => starred.has(b.key) - starred.has(a.key))
        .map((item) => tickRow(item, picked, stars && starred));
      box.querySelector('.xpick-rows').innerHTML = rows.join('') || '<p class="xpick-none">No matches.</p>';
    }

    function toggleStar(star) {
      if (!starred.delete(star)) {
        starred.add(star);
      }
      save(starsKey, [...starred]);
      draw();
    }

    const footButtons = `<div class="am-links">${foot.map(footButton).join('')}</div>`;
    show(anchor, {
      kind: 'xpick-list',
      right,
      html: `
        ${findBox('xpick-find', 'Search')}
        ${clear ? '<button type="button" class="xpick-clear">Clear all</button>' : ''}
        <div class="xpick-rows"></div>
        ${foot.length ? footButtons : ''}`,
      handlers: {
        key,
        draw,
        input: (event) => {
          if (event.target.type === 'search') {
            draw();
          }
        },
        change: ({ target }) => {
          if (target.dataset.pick === undefined) {
            return;
          }
          if (target.checked) {
            picked.add(target.dataset.pick);
          } else {
            picked.delete(target.dataset.pick);
          }
          change(picked);
        },
        click: (event) => {
          const button = event.target.closest('button');
          if (!button) {
            return;
          }

          const { pickStar, pickFoot } = button.dataset;
          if (pickStar !== undefined) {
            event.preventDefault(); // or the row gets ticked
            toggleStar(pickStar);
          } else if (pickFoot !== undefined) {
            close();
            foot[pickFoot].run();
          } else {
            picked.clear();
            change(picked);
            draw();
          }
        },
      },
    });
    box.querySelector('input').focus();
  }

  function menuButton(name, icon, tip, label) {
    return `
      <button type="button" class="at-more xpick-x" ${name} data-tip="${tip}" aria-label="${tip} ${esc(label)}">
        ${svg(icon)}
      </button>`;
  }

  function menuItem(item, index) {
    if (item.head) {
      return `<p class="cmd-head">${esc(item.head)}</p>`;
    }

    const names = `am-link${item.on ? ' on' : ''}${item.danger ? ' out' : ''}`;
    const tip = item.tip ? ` data-tip="${esc(item.tip)}"` : '';
    return `
      <div class="xpick-item">
        <button type="button" class="${names}" data-pick-item="${index}"${item.off ? ' disabled' : ''}${tip}>
          ${item.icon ? svg(item.icon) : ''}
          <span class="ell">${esc(item.label)}</span>
        </button>
        ${item.edit ? menuButton(`data-pick-edit="${index}"`, 'edit', 'Rename', item.label) : ''}
        ${item.remove ? menuButton(`data-pick-remove="${index}"`, 'x', 'Remove', item.label) : ''}
      </div>`;
  }

  // items: { label, icon, tip, on, off, danger, run, edit, remove }, { head } or '-' for a line
  function menu(anchor, items, { key, right } = {}) {
    if (!canOpen(key)) {
      return;
    }

    const all = items.filter(Boolean);
    const groups = [''];
    all.forEach((item, index) => {
      if (item === '-') {
        groups.push('');
      } else {
        groups[groups.length - 1] += menuItem(item, index);
      }
    });

    show(anchor, {
      kind: 'xpick-menu',
      right,
      html: groups.filter(Boolean).map((group) => `<div class="am-links">${group}</div>`).join(''),
      handlers: {
        key,
        click: (event) => {
          const button = event.target.closest('button');
          if (!button) {
            return;
          }

          const { pickItem, pickEdit, pickRemove } = button.dataset;
          const item = all[pickItem ?? pickEdit ?? pickRemove];
          close();
          if (pickRemove) {
            item.remove();
          } else if (pickEdit) {
            item.edit();
          } else {
            item.run?.();
          }
        },
      },
    });
  }

  R.picker = {
    box,
    canOpen,
    show,
    close,
    findBox,
    open,
    menu,
  };
})();
