// the Actions menu for users, groups, computers and audit rows: what's in it, the parts that open sideways, and the keys
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, count } = R;
  const { pages, KIND_ICONS, KIND_PAGES } = R.directory;
  const { FLAGS, COPIES, may, isSent, run } = R.directoryCommands;
  const menu = $('cmd-menu');

  const WIDTH = 250;
  const EDGE = 8; // from the window's sides
  const ITEM = '.am-link:not(:disabled)';

  let openFor = { page: '', rows: [] };

  // --- what's in it. An item is { command, icon, label }, a category { icon, label, groups }, and a group gets a line above it ---
  function itemsFor(page, rows) {
    const [one, many] = pages[page].nouns;
    const total = rows.length;
    const isOne = total === 1;
    const chosen = count(total, one, many);

    // left out when your role can't, or when it's never sent for any of them
    function item(command, icon, label, options = {}) {
      const isOffered = may(command) && rows.some((row) => isSent(command, page, row));
      return isOffered ? { command, icon, label, ...options } : null;
    }

    // only for the ones it changes something for
    function some(isFor, command, icon, label) {
      const number = rows.filter(isFor).length;
      if (!number) {
        return null;
      }
      return item(command, icon, label, { hint: number < total ? `${number} of ${total}` : '' });
    }

    function toggle(flag, icon, onLabel, offLabel) {
      const isOn = (user) => Boolean(user[FLAGS[flag].field]);
      return [
        some((user) => !isOn(user), `flag-on:${flag}`, icon, onLabel),
        some(isOn, `flag-off:${flag}`, icon, offLabel),
      ];
    }

    function onOff() {
      const accounts = isOne ? 'account' : 'accounts';
      return [
        some((row) => !row.enabled, 'enable', 'user-check', `Enable ${accounts}`),
        some((row) => row.enabled, 'disable', 'user-off', `Disable ${accounts}`),
        some((row) => row.locked, 'unlock', 'unlock', `Unlock ${accounts}`),
      ];
    }

    function membership() {
      const isInGroup = (row) => row.groups?.length > 0;
      return [
        [
          item('groups-add', 'user-plus', 'Add to groups…'),
          some(isInGroup, 'groups-remove', 'user-minus', 'Remove from groups…'),
          some(isInGroup, 'groups-remove-all', 'user-minus', 'Remove from all groups…'),
        ],
        [
          item('groups-copy', 'copy', `Copy membership from another ${one}…`),
          isOne && item('groups-copy-to', 'copy', `Copy membership to other ${many}…`),
        ],
      ];
    }

    function organization() {
      return {
        icon: 'folder',
        label: 'Organization',
        groups: [[
          item('edit', 'edit', isOne ? 'Edit properties…' : `Edit properties of ${chosen}…`),
          page === 'users' && isOne && item('rename', 'edit', 'Rename…'),
          item('move', 'move', 'Move…'),
        ]],
      };
    }

    function userGroups() {
      const canOffboard = R.has('ad.enable');
      return [
        [
          canOffboard && item('offboard', 'user-minus', isOne ? 'Offboard…' : `Offboard ${total} users…`),
          canOffboard && isOne && item('runflow', 'play', 'Run a job or workflow…'),
        ],
        [
          {
            icon: 'user',
            label: 'Account',
            groups: [onOff(), [
              item('expiry', 'calendar', isOne && rows[0].accountExpires ? 'Change account expiration…' : 'Set account expiration…'),
              some((user) => user.accountExpires, 'expiry-clear', 'calendar', 'Remove account expiration'),
            ]],
          },
          {
            icon: 'key',
            label: 'Password',
            groups: [
              [item('password', 'key', isOne ? 'Reset password…' : `Reset password for ${total} users…`)],
              [
                some(
                  (user) => !user.mustChange && !user.neverExpires,
                  'flag-on:mustchange',
                  'refresh',
                  'Require password change at next sign-in',
                ),
                some((user) => user.mustChange, 'flag-off:mustchange', 'refresh', 'Clear password change requirement'),
              ],
              toggle('noexpiry', 'clock', 'Set password to never expire', 'Set password to expire per policy'),
              [
                item('flag-on:cannotchange', 'lock', 'Prevent user from changing password'),
                item('flag-off:cannotchange', 'unlock', 'Allow user to change password'),
              ],
            ],
          },
          { icon: 'users', label: 'Groups', groups: membership() },
          {
            icon: 'shield',
            label: 'Security',
            groups: [
              [
                ...toggle('sensitive', 'shield', 'Mark as sensitive (cannot be delegated)', 'Allow delegation'),
                ...toggle('smartcard', 'key', 'Require smart card for interactive sign-in', 'Do not require smart card'),
              ],
              [
                ...toggle(
                  'reversible',
                  'lock',
                  'Store password using reversible encryption',
                  'Do not store password using reversible encryption',
                ),
                ...toggle('des', 'lock', 'Use only Kerberos DES encryption types', 'Clear Kerberos DES-only setting'),
                ...toggle('preauth', 'alert', 'Do not require Kerberos preauthentication', 'Require Kerberos preauthentication'),
              ],
            ],
          },
          organization(),
        ],
        [isOne && R.alerts.canSee() && item('alertme', 'bell', 'Alert me about this user…')],
      ];
    }

    function groupGroups() {
      const members = [
        [
          item('members-add', 'user-plus', isOne ? 'Add members…' : `Add members to ${total} groups…`),
          isOne && item('members-remove', 'user-minus', 'Remove members…'),
        ],
        [
          item('members-copy', 'copy', 'Copy members from another group…'),
          isOne && item('members-copy-to', 'copy', 'Copy members to other groups…'),
        ],
      ];
      return [[
        { icon: 'users', label: 'Members', groups: members },
        { icon: 'org', label: 'Member of', groups: membership() },
        organization(),
      ]];
    }

    function computerGroups() {
      return [[
        { icon: 'laptop', label: 'Account', groups: [onOff()] },
        { icon: 'users', label: 'Groups', groups: membership() },
        organization(),
      ]];
    }

    const exportItem = item('export', 'csv', isOne ? 'Export to CSV' : `Export ${chosen} to CSV`);
    const open = isOne && item('open', pages[page].icon, 'Properties');

    if (page === 'audit') {
      const change = rows[0];
      const canOpen = isOne && R.directoryAudit.canOpen(change);
      return [
        [open],
        [canOpen && item('openobj', KIND_ICONS[change.kind], `Open ${change.name}`)],
        [exportItem],
      ];
    }

    const changes = { users: userGroups, groups: groupGroups, computers: computerGroups };
    const more = {
      icon: 'dots',
      label: 'More',
      groups: [
        [isOne && item('attrs', 'list', 'View in attribute browser')],
        COPIES[page].map((copy) => item(`copy:${copy.key}`, 'copy', `Copy ${isOne ? copy.one : copy.many}`)),
        [exportItem],
      ],
    };
    const gone = rows.filter((row) => isSent('delete', page, row)).length;
    const deleteLabel = gone === 1 ? 'Delete…' : `Delete ${count(gone, one, many)}…`;
    return [[open], ...changes[page](), [more], [item('delete', 'trash', deleteLabel, { isDanger: true })]];
  }

  // --- the html ---
  function itemHtml({ command, icon, label, hint, isDanger }) {
    return `
      <button type="button" role="menuitem" class="am-link${isDanger ? ' out' : ''}" data-cmd="${command}">
        ${svg(icon)}<span>${esc(label)}</span>${hint ? `<small>${esc(hint)}</small>` : ''}
      </button>`;
  }

  // one thing in it is just that thing
  function categoryHtml({ icon, label, groups }) {
    const items = groups.flat().filter(Boolean);
    if (items.length < 2) {
      return items.map(itemHtml).join('');
    }
    return `
      <div class="cmd-sub">
        <button type="button" role="menuitem" class="am-link" aria-haspopup="menu" aria-expanded="false">
          ${svg(icon)}<span>${esc(label)}</span>${svg('right', 'chev')}
        </button>
        <div class="gear-menu cmd-fly" role="menu">${groups.map(groupHtml).join('')}</div>
      </div>`;
  }

  function groupHtml(items) {
    const html = items.filter(Boolean).map((item) => (item.groups ? categoryHtml(item) : itemHtml(item))).join('');
    return html && `<div class="am-links">${html}</div>`;
  }

  function headHtml(page, rows) {
    if (rows.length === 1) {
      return '';
    }
    return `
      <p class="cmd-head">
        ${esc(count(rows.length, ...pages[page].nouns))} selected
        <button type="button" class="linkish cmd-clear" data-cmd="clear-sel">Clear</button>
      </p>`;
  }

  // --- opening ---
  function moveTo(x, y) {
    const lowest = innerHeight - menu.offsetHeight - EDGE;
    menu.style.setProperty('left', `${Math.max(EDGE, Math.min(x, innerWidth - menu.offsetWidth - EDGE))}px`);
    menu.style.setProperty('top', `${Math.max(EDGE, Math.min(y, lowest))}px`);
  }

  function openAt({ x, y, page, rows, isInPanel = false }) {
    if (!rows.length) {
      return;
    }
    if (menu.matches(':popover-open')) {
      menu.hidePopover();
    }
    // the side panel makes everything outside it unclickable
    const host = R.panel.el.open ? R.panel.el : document.body;
    if (menu.parentElement !== host) {
      host.append(menu);
    }

    openFor = { page, rows };
    let groups = itemsFor(page, rows);
    if (isInPanel) {
      // it's open already
      groups = groups.slice(1);
    }
    menu.innerHTML = headHtml(page, rows) + groups.map(groupHtml).join('');
    menu.showPopover();
    moveTo(x, y);
    menu.querySelector(ITEM)?.focus({ preventScroll: true });
  }

  function openUnder(button, page, rows, { alignRight = false, isInPanel = false } = {}) {
    const box = button.getBoundingClientRect();
    openAt({ x: alignRight ? box.right - WIDTH : box.left, y: box.bottom + 6, page, rows, isInPanel });
  }

  // --- categories open to the right, or left at the edge, and move up when there's no room below ---
  function closeCategories(except = null) {
    for (const category of menu.querySelectorAll('.cmd-sub.open')) {
      if (category !== except) {
        category.classList.remove('open', 'left');
        category.firstElementChild.setAttribute('aria-expanded', 'false');
      }
    }
  }

  function openCategory(category) {
    closeCategories(category);
    if (category.classList.contains('open')) {
      return;
    }
    category.classList.add('open');
    category.firstElementChild.setAttribute('aria-expanded', 'true');

    const items = category.querySelector('.cmd-fly');
    items.style.removeProperty('top');
    category.classList.toggle('left', category.getBoundingClientRect().right + items.offsetWidth + 12 > innerWidth);
    const below = items.getBoundingClientRect().bottom - (innerHeight - EDGE);
    if (below > 0) {
      items.style.setProperty('top', `${-7 - below}px`);
    }
  }

  function enterCategory(category) {
    openCategory(category);
    category.querySelector(`.cmd-fly ${ITEM}`).focus();
  }

  menu.addEventListener('mouseover', ({ target }) => {
    const category = target.closest('.cmd-sub');
    if (category && !target.closest('.cmd-fly')) {
      openCategory(category);
    } else if (!category && target.closest('.am-link')) {
      closeCategories();
    }
  });

  menu.addEventListener('click', ({ target }) => {
    const heading = target.closest('.cmd-sub > .am-link');
    const item = target.closest('[data-cmd]');
    if (heading) {
      enterCategory(heading.parentElement);
    } else if (item) {
      menu.hidePopover();
      run(item.dataset.cmd, openFor.page, openFor.rows);
    }
  });

  // --- keys ---
  function moveFocus(list, step) {
    const items = [...list.querySelectorAll(ITEM)].filter((item) => (item.parentElement.closest('.cmd-fly') || menu) === list);
    const now = items.indexOf(document.activeElement);
    items.at((now + step) % items.length).focus();
  }

  menu.addEventListener('keydown', (event) => {
    const { key, target } = event;
    const list = target.closest('.cmd-fly') || menu;
    if (key === 'ArrowDown' || key === 'ArrowUp') {
      event.preventDefault();
      moveFocus(list, key === 'ArrowDown' ? 1 : -1);
    } else if (key === 'ArrowRight' && target.matches('.cmd-sub > .am-link')) {
      event.preventDefault();
      enterCategory(target.parentElement);
    } else if (key === 'ArrowLeft' && list !== menu) {
      event.preventDefault();
      closeCategories();
      list.parentElement.firstElementChild.focus();
    }
  });

  R.directoryMenu = { openAt, openUnder };
})();
