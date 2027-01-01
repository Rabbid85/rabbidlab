// the Actions menu, with sub-menus: under its button, or at the pointer where a row was right-clicked
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;

  const EDGE = 8; // from the edge of the window
  const FIRST_ITEM = '.xact-item:not(:disabled)';

  const menu = document.createElement('div');
  menu.className = 'gear-menu xact';
  menu.id = 'act-menu';
  menu.setAttribute('popover', '');
  menu.setAttribute('role', 'menu');
  menu.tabIndex = -1;
  document.body.append(menu);

  let opened = null; // { place, items, pick }
  let lastClosed = { place: null, at: 0 };

  const isOpen = () => menu.matches(':popover-open');
  const subMenu = () => menu.querySelector('.xact-sub');

  // --- the items ---
  // the path of an item is its place: 2, or 2.0 for the first one in the sub-menu of the third
  function itemHtml(item, path) {
    if (item === '-') {
      return '<hr>';
    }
    const isTicked = 'on' in item;
    const attributes = [
      `role="${isTicked ? 'menuitemcheckbox' : 'menuitem'}"`,
      `data-path="${path}"`,
      isTicked && `aria-checked="${!!item.on}"`,
      item.sub && 'aria-haspopup="menu"',
      item.disabled && 'disabled',
    ].filter(Boolean);
    return `
      <button type="button" class="xact-item${item.danger ? ' out' : ''}" ${attributes.join(' ')}>
        ${item.icon ? svg(item.icon, 'xact-ic') : ''}
        <span>${esc(item.label)}</span>
        ${item.hint ? `<small>${esc(item.hint)}</small>` : ''}
        ${item.sub ? svg('right', 'xact-more') : ''}
        ${item.on ? svg('check', 'xact-on') : ''}
      </button>`;
  }

  function itemAt(path) {
    const [index, subIndex] = path.split('.').map(Number);
    const item = opened.items[index];
    return subIndex === undefined ? item : item.sub[subIndex];
  }

  // a line only stays between two items
  function withoutLooseLines(items) {
    const kept = [];
    for (const item of items) {
      if (item !== '-') {
        kept.push(item.sub ? { ...item, sub: withoutLooseLines(item.sub) } : item);
      } else if (kept.length && kept.at(-1) !== '-') {
        kept.push(item);
      }
    }
    if (kept.at(-1) === '-') {
      kept.pop();
    }
    return kept;
  }

  // --- the sub-menu ---
  function closeSub() {
    menu.querySelector('.xact-item.on')?.classList.remove('on');
    subMenu()?.remove();
  }

  // beside its item, on the left when there's no room on the right
  function placeSub(sub, button) {
    const around = menu.getBoundingClientRect();
    const item = button.getBoundingClientRect();
    const lowest = innerHeight - around.top - sub.offsetHeight - EDGE;
    const hasRoom = around.right + 4 + sub.offsetWidth <= innerWidth - EDGE;
    sub.style.top = `${Math.min(item.top - around.top - 7, lowest)}px`;
    sub.style[hasRoom ? 'left' : 'right'] = 'calc(100% + 4px)';
  }

  function openSub(button) {
    closeSub();
    const { path } = button.dataset;
    const item = itemAt(path);
    if (!item.sub) {
      return;
    }

    const sub = document.createElement('div');
    sub.className = 'xact-sub';
    sub.setAttribute('role', 'menu');
    sub.innerHTML = item.sub.map((one, index) => itemHtml(one, `${path}.${index}`)).join('');
    button.classList.add('on');
    menu.append(sub);
    placeSub(sub, button);
  }

  function goIntoSub(button) {
    openSub(button);
    subMenu().querySelector(FIRST_ITEM)?.focus();
  }

  // --- the mouse and the keyboard ---
  menu.addEventListener('pointerover', (event) => {
    const button = event.target.closest('.xact-item');
    if (button && !button.closest('.xact-sub')) {
      openSub(button);
    }
  });

  menu.addEventListener('click', (event) => {
    const button = event.target.closest('.xact-item');
    if (!button || button.disabled) {
      return;
    }
    const item = itemAt(button.dataset.path);
    if (item.sub) {
      goIntoSub(button);
      return;
    }
    const { pick } = opened;
    menu.hidePopover();
    pick(item.act, item);
  });

  // the focus is still on the button when the menu has just opened
  document.addEventListener('keydown', (event) => {
    if (!isOpen() || !(menu.contains(event.target) || event.target === opened.place)) {
      return;
    }
    const button = event.target.closest('.xact-item');
    const list = button?.closest('.xact-sub') || menu;
    const buttons = [...list.querySelectorAll(`:scope > ${FIRST_ITEM}`)];
    const index = buttons.indexOf(button);

    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        buttons[(index + 1) % buttons.length]?.focus();
        break;
      case 'ArrowUp':
        event.preventDefault();
        buttons.at(index <= 0 ? -1 : index - 1)?.focus();
        break;
      case 'ArrowRight':
        if (button?.matches('[aria-haspopup]')) {
          event.preventDefault();
          goIntoSub(button);
        }
        break;
      case 'ArrowLeft':
        if (list !== menu) {
          event.preventDefault();
          menu.querySelector('.xact-item.on').focus();
          subMenu().remove();
        }
        break;
      default:
        break;
    }
  });

  // the button stays pressed and the row stays lit while their menu is open
  function mark(place, on) {
    if (place.row) {
      place.row.classList.toggle('menu-for', on);
    } else {
      place.setAttribute('aria-expanded', String(on));
    }
  }

  menu.addEventListener('toggle', (event) => {
    if (event.newState === 'closed' && opened) {
      mark(opened.place, false);
      lastClosed = { place: opened.place, at: Date.now() };
      opened = null;
    }
  });

  // --- opening it ---
  function moveTo(left, top) {
    menu.style.left = `${Math.max(EDGE, Math.min(left, innerWidth - menu.offsetWidth - EDGE))}px`;
    menu.style.top = `${Math.max(EDGE, top)}px`;
  }

  // under the button, or above it when there's more room there
  function moveUnder(button) {
    const { left, top, bottom } = button.getBoundingClientRect();
    const height = menu.offsetHeight;
    const isAbove = bottom + 6 + height > innerHeight - EDGE && top > innerHeight - bottom;
    moveTo(left, isAbove ? top - 6 - height : bottom + 6);
  }

  // place is a button, or { x, y, row, title } for the pointer. title says who the menu is for
  // items are { act, label, icon, hint, danger, disabled, on, sub }, '-' for a line. on makes it a tick, sub is a list like this one
  function open(place, { items, pick, note = '' }) {
    // the press on its own button has just closed it
    if (lastClosed.place === place && Date.now() - lastClosed.at < 400) {
      return;
    }
    if (opened) {
      mark(opened.place, false);
    }
    if (isOpen()) {
      menu.hidePopover();
      if (opened.place === place) {
        return;
      }
    }

    // nothing outside an open window can be clicked
    const host = (place.row || place).closest('dialog:modal') || document.body;
    if (menu.parentElement !== host) {
      host.append(menu);
    }

    opened = { place, items: withoutLooseLines(items), pick };
    const noteHtml = `
      <p class="xact-note">
        ${svg('alert')}
        <span>${esc(note)}</span>
      </p>`;
    const list = opened.items.map((item, index) => itemHtml(item, String(index))).join('');
    menu.innerHTML = `
      ${place.title ? `<p class="xact-of">${esc(place.title)}</p>` : ''}
      ${note ? noteHtml : ''}
      ${list || '<p class="xact-none">No actions available.</p>'}`;

    menu.style.cssText = 'position:fixed;inset:auto;margin:0;left:0;top:0';
    menu.showPopover();
    mark(place, true);
    if (place.row) {
      moveTo(place.x, Math.min(place.y, innerHeight - menu.offsetHeight - EDGE));
      menu.focus({ preventScroll: true }); // for the arrow keys
    } else {
      moveUnder(place);
    }
  }

  R.actions = { open };
})();
