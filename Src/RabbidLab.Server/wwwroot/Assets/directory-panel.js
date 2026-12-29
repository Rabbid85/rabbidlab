// the side panel on the Active Directory pages: the head and tabs of a user, group or computer. The other pages draw their own
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, badge, chip, day, daysAgo } = R;
  const { directory } = R;
  const { pages, open } = directory;
  const { displayName, isServer, groupType, picture, userStatus, computerStatus, passwordWords } = R.directoryParts;
  const { fact, facts, membersWords } = R.directoryDetails;
  const body = $('dw-body');

  const KINDS = { users: 'user', groups: 'group', computers: 'computer' }; // the ones with tabs
  const recent = R.recent('ad');

  let page = ''; // the page its row is on
  let key = '';
  let tab = 'overview';

  const isOn = (name) => R.panel.is('ad') && page === name;
  const openRow = () => (page ? directory.find(page, key) : undefined);
  const current = () => ({ page, row: openRow() });

  function path(row) {
    return `<p class="dw-path">${esc([directory.info.state.domain, row.where].filter(Boolean).join(' / '))}</p>`;
  }

  // --- the head ---
  function faceOf(row) {
    if (page === 'computers') {
      return `<span class="pic dw-pic">${svg(isServer(row) ? 'server' : 'laptop')}</span>`;
    }
    return picture(KINDS[page], displayName(row), 'dw-pic');
  }

  function subtitle(row) {
    if (page === 'users') {
      return [row.username, row.upn].filter(Boolean).join(' · ');
    }
    return (page === 'computers' ? row.host : row.description) || '';
  }

  function marks(row) {
    if (page === 'computers') {
      return (row.controller ? chip('Domain controller', 'muted') : '') + (isServer(row) ? chip('Server', 'muted') : '');
    }
    return (row.protected ? badge('Privileged', 'amber') : '') + (row.service ? chip(R.app(), 'ember') : '');
  }

  function mainFacts(row) {
    const lastSignIn = ['Last sign-in', esc(daysAgo(row.lastSignIn))];
    const created = ['Created', row.created ? esc(day(row.created)) : ''];
    const byPage = {
      users: () => [
        ['Status', userStatus(row)],
        ['Logon name', `<span class="mono">${esc(row.username)}</span>`],
        ['Password', esc(passwordWords(row))],
        lastSignIn,
        created,
      ],
      groups: () => [
        ['Group type', groupType(row)],
        ['Group scope', esc(row.scope)],
        ['Members', membersWords(row)],
      ],
      computers: () => [
        ['Status', computerStatus(row)],
        ['Operating system', esc(row.os || '')],
        lastSignIn,
        created,
      ],
    };
    return R.strip(byPage[page]().filter(([, value]) => value));
  }

  function commandButton(row, command, icon, label) {
    if (!R.directoryCommands.canRun(command, page, row)) {
      return '';
    }
    return `<button type="button" class="small" data-dw-cmd="${command}">${svg(icon)}<span>${esc(label)}</span></button>`;
  }

  // what you most likely came for
  function mainButton(row) {
    if (page === 'groups') {
      return commandButton(row, 'members-add', 'user-plus', 'Add members');
    }
    if (page === 'users') {
      return row.locked ? commandButton(row, 'unlock', 'unlock', 'Unlock') : commandButton(row, 'password', 'key', 'Reset password');
    }
    return '';
  }

  // why some of it isn't there
  function missingWords(row) {
    if (page === 'users' && row.service) {
      const { account } = directory.info.state;
      return `${account} is the ${R.app()} service account. Its password and sign-in settings cannot be changed here.`;
    }
    return page === 'computers' && row.controller ? 'Domain controllers cannot be disabled, moved or deleted here.' : '';
  }

  function headHtml(row) {
    const { may, canChangeAny } = R.directoryCommands;
    const sub = subtitle(row);
    const why = canChangeAny() ? missingWords(row) : '';
    return `
      <div class="dw-head">
        ${faceOf(row)}
        <div class="dw-name"><h2 id="dw-title">${esc(displayName(row))}</h2>${sub ? `<p>${esc(sub)}</p>` : ''}</div>
        <div class="dw-do">
          ${R.editButton('data-dw-cmd="edit"', may('edit') ? '' : `Your role can't edit this ${KINDS[page]}`)}
          ${mainButton(row)}
          <button type="button" class="small" data-dw-more aria-haspopup="menu">Actions${svg('chevron-down', 'chev')}</button>
        </div>
        ${R.closeX}
      </div>
      ${path(row)}
      ${mainFacts(row)}
      <div class="dw-status">${marks(row)}</div>
      ${why ? `<p class="hint dw-note">${esc(why)}</p>` : ''}`;
  }

  // --- the tabs ---
  // notes go by SID, moving or renaming doesn't change that
  function noteKey(row) {
    const sid = row.sid || row.more?.sid;
    return sid ? `ad:${sid}` : '';
  }

  const isUser = () => page === 'users';
  const TABS = [
    { key: 'overview', label: () => 'Overview', pane: (row) => R.directoryDetails.pane(page, row) },
    {
      key: 'offboarding',
      label: () => 'Offboarding',
      isShown: (row) => isUser() && R.offboard.has(row.username),
      pane: (row) => R.offboard.pane(row),
    },
    {
      key: 'members',
      label: () => 'Members',
      isShown: () => page === 'groups',
      number: (row) => (row.moreMembers ? '1,500+' : row.members),
      pane: (row) => R.directoryMembership.membersPane(page, row),
    },
    {
      key: 'memberof',
      label: () => 'Member of',
      number: (row) => (row.groups || []).length,
      pane: (row) => R.directoryMembership.groupsPane(page, row),
    },
    {
      key: 'given',
      label: () => `Given by ${R.app()}`,
      isShown: isUser,
      number: (row) => R.given.count(row, draw),
      pane: (row) => R.given.pane(row),
    },
    {
      key: 'history',
      label: () => 'History',
      number: (row) => R.directoryHistory.count(row),
      pane: (row) => R.directoryHistory.pane(row),
    },
    {
      key: 'attrs',
      label: () => 'Attributes',
      number: (row) => R.directoryAttributes.count(row),
      pane: (row) => R.directoryAttributes.pane(row),
    },
    {
      key: 'notes',
      label: () => 'Notes',
      isShown: (row) => Boolean(noteKey(row)),
      number: (row) => R.notesTab.count(noteKey(row), draw) || null,
      pane: (row) => R.notesTab.pane(noteKey(row), row.name),
    },
    {
      key: 'alerts',
      label: () => 'Alerts',
      isShown: () => isUser() && R.alerts.canSee(),
      number: (row) => R.alerts.rulesAbout(row).length || null,
      pane: (row) => R.alerts.userTab(row),
    },
  ];

  function tabHtml(item, row) {
    const number = item.number?.(row) ?? null;
    return `
      <a role="tab" data-dw-tab="${item.key}"${item.key === tab ? ' aria-current="true"' : ''}>
        ${esc(item.label())}${number === null ? '' : `<small>${esc(number.toLocaleString())}</small>`}
      </a>`;
  }

  function tabsHtml(row) {
    const shown = TABS.filter((item) => !item.isShown || item.isShown(row));
    const openTab = shown.find((item) => item.key === tab) || shown[0];
    tab = openTab.key;
    return `
      <div class="tabs2 dw-tabs" role="tablist">${shown.map((item) => tabHtml(item, row)).join('')}</div>
      <div class="dw-panel">${openTab.pane(row)}</div>`;
  }

  // --- drawing ---
  // drawn again while you type in a search box or halfway down, both stay where they were
  function keepPlace(drawAgain) {
    const { scrollTop } = body;
    const box = document.activeElement;
    const isTyping = body.contains(box) && box.type === 'search' && box.id;
    const { selectionStart, selectionEnd } = box;

    drawAgain();

    const newBox = isTyping && $(box.id);
    if (newBox) {
      newBox.focus();
      newBox.setSelectionRange(selectionStart, selectionEnd);
    }
    body.scrollTop = scrollTop;
  }

  function drawRow(row) {
    keepPlace(() => {
      if (!(page in KINDS)) {
        body.innerHTML = pages[page].drawPanel(row);
        return;
      }
      body.innerHTML = headHtml(row) + tabsHtml(row);
      for (const box of body.querySelectorAll('[data-mixed]')) {
        box.indeterminate = true;
      }
      R.skeleton.scan(body);
      R.directoryAttributes.drawTable();
    });
  }

  function draw() {
    if (!R.panel.is('ad')) {
      return;
    }
    const row = openRow();
    if (row) {
      drawRow(row);
    } else {
      R.panel.close();
    }
  }

  function markOpenRow() {
    const openKey = isOn(open.page) ? key : null;
    for (const line of $('dir-table').querySelectorAll('.tr[data-key]')) {
      line.classList.toggle('dw-on', line.dataset.key === openKey);
    }
  }

  function openOn(name, row) {
    const rowKey = directory.keyOf(name, row);
    if (name in KINDS) {
      recent.add({ id: `${name}|${rowKey}`, kind: KINDS[name], name: row.name || rowKey, where: row.where });
    }

    if (page !== name || key !== rowKey) {
      // whoever is being offboarded opens on how far that is
      tab = name === 'users' && R.offboard.active(row.username) ? 'offboarding' : 'overview';
      R.directoryMembership.clearTicks();
      R.directoryMembership.forget();
    }
    page = name;
    key = rowKey;

    drawRow(row);
    R.panel.open('ad', `${name}:${rowKey}`);
    markOpenRow();
  }

  // the open row again closes it
  function toggle(name, row) {
    if (R.panel.shows('ad', `${name}:${directory.keyOf(name, row)}`)) {
      R.panel.close();
    } else {
      openOn(name, row);
    }
  }

  function openTab(name) {
    tab = name;
    R.directoryMembership.clearTicks();
    draw();
  }

  // --- clicks. Notes, alerts, given and offboarding listen for their own ---
  function clickRow(event, row) {
    const tabLink = event.target.closest('[data-dw-tab]');
    const command = event.target.closest('[data-dw-cmd]');
    const actions = event.target.closest('[data-dw-more]');

    if (tabLink) {
      openTab(tabLink.dataset.dwTab);
    } else if (command) {
      R.directoryCommands.run(command.dataset.dwCmd, page, [row]);
    } else if (actions) {
      R.directoryMenu.openUnder(actions, page, [row], { alignRight: true, isInPanel: true });
    } else if (tab === 'history') {
      R.directoryHistory.click(event);
    } else if (tab === 'attrs') {
      R.directoryAttributes.click(event, page, row);
    } else {
      R.directoryMembership.click(event, { tab, page, row });
    }
  }

  R.panel.el.addEventListener('click', (event) => {
    const row = R.panel.is('ad') && !event.target.closest('[data-dw-close]') && openRow();
    if (!row) {
      return;
    }
    if (page in KINDS) {
      clickRow(event, row);
    } else {
      pages[page].clickPanel(event, row);
    }
  });

  R.panel.el.addEventListener('change', ({ target }) => {
    const row = R.panel.is('ad') && openRow();
    if (!row) {
      return;
    }
    if (target.dataset.dwOn) {
      R.directoryCommands.run(target.checked ? target.dataset.dwOn : target.dataset.dwOff, page, [row]);
    } else if (R.directoryMembership.tick(target, { tab, row })) {
      draw();
    }
  });

  R.panel.el.addEventListener('input', (event) => {
    const row = R.panel.is('ad') && openRow();
    if (row) {
      pages[page].typedInPanel?.(event, row);
    }
  });

  R.panel.el.addEventListener('close', markOpenRow);
  document.addEventListener('rabbidlab:alerts', draw);

  R.directoryPanel = { fact, facts, path, isOn, current, draw, open: openOn, toggle, markOpenRow };
})();
