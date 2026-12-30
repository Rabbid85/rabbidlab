// How the side panel lays out what a page draws into it: what stays while the rest scrolls, buttons beside the name, sections that fold.
(() => {
  const R = window.RabbidLab;
  const { panel, svg } = R;
  const FIXED = '.dw-head, .dw-path, .dw-strip, .dw-status, .dw-note, .dw-tabs';
  const CONTROLS = 'button, a, input, select, label';
  // never the main button of a panel
  const RISKY = /^(remove|delete|disable|cancel|uninstall|sign out|stop|turn off|forget)/i;
  const DELETES = /^(remove|delete|uninstall)/i;
  const TAB_ICONS = {
    summary: 'overview',
    overview: 'overview',
    details: 'overview',
    software: 'box',
    updates: 'updates',
    activity: 'activity',
    jobs: 'list',
    'group policy': 'policy',
    printers: 'printer',
    accounts: 'key',
    notes: 'message',
    tools: 'wrench',
    members: 'users',
    'effective members': 'users',
    'member of': 'users',
    history: 'history',
    changes: 'history',
    attributes: 'list',
    links: 'link',
    settings: 'gear',
    delegation: 'shield',
    queue: 'list',
    access: 'lock',
    provisioning: 'refresh',
    permissions: 'shield',
    assignments: 'user-check',
    'name and tier': 'tag',
  };

  function words(button) {
    return button.textContent.trim();
  }

  function tabs() {
    return panel.body.querySelector(':scope > .dw-tabs');
  }

  // the same row and tab drawn again stays where it was scrolled to
  let scrolled = { at: '', top: 0 };

  function shownNow() {
    return `${panel.owner}|${panel.key}|${tabs()?.querySelector('[aria-current]')?.textContent || ''}`;
  }

  panel.body.addEventListener('scroll', (event) => {
    if (event.target.classList.contains('dw-scroll')) {
      scrolled = { at: shownNow(), top: event.target.scrollTop };
    }
  }, true);

  function pinTop() {
    // the flask over the panel stays where busy() looks for it
    const parts = [...panel.body.children].filter((part) => !part.matches('.busy-cover'));
    const first = parts.findIndex((part) => !part.matches(FIXED));
    const isPinned = first > 0;
    panel.body.classList.toggle('pinned', isPinned);
    if (!isPinned) {
      return;
    }

    const rest = parts.slice(first);
    const box = rest.find((part) => part.classList.contains('dw-scroll'));
    if (box && rest.length === 1) {
      return;
    }
    if (box) {
      const position = rest.indexOf(box);
      box.prepend(...rest.slice(0, position));
      box.append(...rest.slice(position + 1));
      return;
    }

    const scroll = document.createElement('div');
    scroll.className = 'dw-scroll';
    scroll.append(...rest);
    panel.body.append(scroll);
    if (scrolled.at === shownNow()) {
      scroll.scrollTop = scrolled.top;
    } else {
      scrolled = { at: shownNow(), top: 0 };
    }
  }

  function actionsMenu(buttons) {
    const menu = document.createElement('div');
    menu.className = 'gear-menu dw-rest';
    menu.id = 'dw-rest';
    menu.setAttribute('popover', 'auto');
    const links = document.createElement('div');
    links.className = 'am-links';
    links.append(...buttons);
    menu.append(links);

    const opener = document.createElement('button');
    opener.type = 'button';
    opener.className = 'small';
    opener.setAttribute('popovertarget', 'dw-rest');
    opener.setAttribute('aria-haspopup', 'menu');
    opener.innerHTML = `Actions${svg('chevron-down', 'chev')}`;

    menu.addEventListener('beforetoggle', (event) => {
      if (event.newState === 'open') {
        const { right, bottom } = opener.getBoundingClientRect();
        menu.style.left = `${Math.max(8, right - 230)}px`;
        menu.style.top = `${bottom + 6}px`;
      }
    });
    menu.addEventListener('click', () => setTimeout(() => {
      if (menu.isConnected && menu.matches(':popover-open')) {
        menu.hidePopover();
      }
    }));
    return [opener, menu];
  }

  // Edit first, then one main button, the rest beside it or under Actions
  function actionsBox(buttons) {
    const edit = buttons.find((button) => button.classList.contains('dw-edit'));
    const rest = buttons.filter((button) => button !== edit);
    const hasOwnMenu = rest.some((button) => button.matches('.dw-acts, [data-dw-more]'));
    const main = hasOwnMenu ? null : rest.find((button) => button.tagName === 'BUTTON' && !RISKY.test(words(button)));
    const others = rest.filter((button) => button !== main);
    for (const button of others) {
      button.classList.toggle('danger', DELETES.test(words(button)));
    }

    const box = document.createElement('div');
    box.className = 'dw-do';
    if (edit) {
      box.append(edit);
    }
    if (main) {
      main.classList.remove('dw-qa', 'small', 'primary');
      // one orange button in a panel
      main.classList.add(edit ? 'small' : 'primary');
      box.append(main);
    }
    box.append(...(hasOwnMenu || others.length < 2 ? others : actionsMenu(others)));
    return box;
  }

  // pages draw their buttons in a .dw-bar, one that puts a .dw-do in the heading itself is left alone
  function moveButtons() {
    const head = panel.body.querySelector('.dw-head');
    if (!head || head.querySelector('.dw-do')) {
      return;
    }

    const bar = [...panel.body.querySelectorAll('.dw-bar')].find((each) => !each.closest('.dw-sec'));
    const buttons = bar ? [...bar.children].filter((each) => each.matches('button, a') && !each.hidden) : [];
    if (!buttons.length) {
      return;
    }

    const box = actionsBox(buttons);
    const close = head.querySelector('.dw-close');
    if (close) {
      close.before(box);
    } else {
      head.append(box);
    }
    bar.remove();
  }

  // tabs go down the left with an icon each, and the open one's name goes over what it shows
  function drawTabs() {
    const bar = tabs();
    panel.body.classList.toggle('flyout', !!bar);
    if (!bar) {
      delete panel.body.dataset.part;
      return;
    }

    for (const tab of bar.children) {
      if (tab.querySelector(':scope > .dw-ic')) {
        continue;
      }
      const name = document.createElement('span');
      name.className = 'dw-tl';
      name.append(...[...tab.childNodes].filter((node) => node.nodeName !== 'SMALL'));
      name.textContent = words(name);
      tab.prepend(name);
      name.insertAdjacentHTML('beforebegin', svg(TAB_ICONS[name.textContent.toLowerCase()] || 'list', 'dw-ic'));
    }
    panel.body.dataset.part = bar.querySelector('[aria-current] .dw-tl')?.textContent || '';
  }

  // a section folded by a click on its heading stays folded until the page is loaded again
  const folded = new Set();

  function foldKey(section) {
    return `${panel.owner}:${(section.querySelector('h3')?.firstChild?.textContent || '').trim()}`;
  }

  function foldAgain() {
    const isFlyout = panel.body.classList.contains('flyout');
    for (const section of panel.body.querySelectorAll('.dw-sec')) {
      section.classList.toggle('shut', !isFlyout && folded.has(foldKey(section)));
    }
  }

  panel.el.addEventListener('click', (event) => {
    const heading = event.target.closest('.dw-sec > .dw-sec-head, .dw-sec > h3');
    if (!heading || panel.body.classList.contains('flyout') || event.target.closest(CONTROLS)) {
      return;
    }

    const section = heading.parentElement;
    const key = foldKey(section);
    const isFolded = !folded.has(key);
    if (isFolded) {
      folded.add(key);
    } else {
      folded.delete(key);
    }
    section.classList.toggle('shut', isFolded);
  });

  new MutationObserver(() => {
    moveButtons();
    pinTop();
    drawTabs();
    if (folded.size) {
      foldAgain();
    }
  }).observe(panel.body, { childList: true, subtree: true });
})();
