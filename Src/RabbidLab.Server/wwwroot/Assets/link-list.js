// The List view of Links: a row for each one, with ticks and the Actions menu. The filter bar uses its columns too
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, count } = R;
  const L = R.links;

  const table = $('ln-table');
  const STATES = {
    down: [0, 'Down'],
    late: [1, 'Not responding'],
    up: [2, 'Up'],
    wait: [3, 'Checking'],
    none: [4, 'Not checked'],
  };

  const stateOrder = (link) => STATES[L.status(link)][0];
  L.stateWord = (link) => STATES[L.status(link)][1];
  const protocol = (link) => (/^([a-z][a-z0-9+.-]*):/i.exec(link.url)?.[1] || '').toUpperCase();
  const response = (link) => (L.status(link) === 'up' ? L.states[link.id].ms : '');
  const groupName = (link) => link.group || L.NO_GROUP;
  const openedText = (link) => (L.opened[link.id] ? L.openedAgo(L.opened[link.id].last) : 'Never');

  const codeCell = (text) => (text ? `<span class="mono ell">${esc(text)}</span>` : R.muted('-'));

  function nameCell(link) {
    return `
      <div class="who">
        ${L.face(link, 'lx-ic')}
        <a class="lv-go ell" href="${esc(link.url)}" target="_blank" rel="noopener noreferrer"
            tabindex="-1" draggable="false">${esc(link.name)}</a>
      </div>`;
  }

  function stateCell(link) {
    const { tone, tip } = L.figure('answer', link);
    const hint = tip ? ` data-tip="${esc(tip)}"` : '';
    return `<span class="ln-st ${tone}"${hint}>${L.isDown(link) ? L.downFor(link) : L.stateWord(link)}</span>`;
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Link',
      w: 185,
      fixed: true,
      get: (link) => link.name,
      word: (link) => link.name,
      cell: nameCell,
    },
    {
      key: 'state',
      label: 'State',
      w: 110,
      on: true,
      filter: true,
      get: stateOrder,
      word: L.stateWord,
      cell: stateCell,
    },
    {
      key: 'about',
      label: 'Description',
      w: 185,
      on: true,
      nofilter: true,
      get: (link) => link.description || '',
    },
    {
      key: 'host',
      label: 'Address',
      w: 160,
      on: true,
      get: (link) => L.hostOf(link.url),
      cell: (link) => codeCell(L.hostOf(link.url)),
    },
    {
      key: 'group',
      label: 'Group',
      w: 110,
      on: true,
      filter: true,
      // the page's order, not A to Z
      get: (link) => (link.group ? L.groups.indexOf(link.group) : L.groups.length),
      word: groupName,
      cell: (link) => R.ell(groupName(link)),
    },
    {
      key: 'watched',
      label: 'Alerts',
      w: 100,
      on: true,
      get: L.alertWords,
    },
    {
      key: 'answer',
      label: 'Response',
      w: 85,
      on: true,
      nofilter: true,
      nogroup: true,
      get: response,
      word: (link) => (response(link) === '' ? '' : `${response(link)} ms`),
      cell: (link) => (response(link) === '' ? R.muted('-') : `${response(link)} ms`),
    },
    {
      key: 'opened',
      label: 'Last opened',
      w: 120,
      nofilter: true,
      nogroup: true,
      get: (link) => (L.opened[link.id] ? Date.parse(L.opened[link.id].last) : ''),
      word: openedText,
      cell: (link) => (L.opened[link.id] ? openedText(link) : R.muted('Never')),
    },
    {
      key: 'ip',
      label: 'IP',
      w: 130,
      get: (link) => link.address || '',
      cell: (link) => codeCell(link.address),
    },
    { key: 'protocol', label: 'Protocol', w: 90, get: protocol },
    {
      key: 'who',
      label: 'Visible to',
      w: 150,
      filter: true,
      get: L.whoWords,
    },
  ];

  const FIELDS = [['Link', [
    R.fld('name', 'Name', 'text', (link) => link.name),
    R.fld('state', 'State', 'choice', L.stateWord),
    R.fld('group', 'Group', 'choice', groupName),
    R.fld('about', 'Detail', 'text', (link) => link.description || ''),
    R.fld('url', 'Address', 'text', (link) => link.url),
    R.fld('ip', 'IP', 'text', (link) => link.address || ''),
    R.fld('watched', 'Alerts on', 'yes', L.hasAlerts),
    R.fld('protocol', 'Protocol', 'choice', protocol),
    R.fld('icon', 'Has an icon', 'yes', L.hasPicture),
    R.fld('who', 'Visible to', 'choice', L.whoWords),
  ]]];

  const filterColumns = R.grid.columns(COLUMNS);
  L.filterBar = R.filter.bar({
    el: $('ln-fbar'),
    key: 'links',
    noun: 'links',
    grid: () => filterColumns,
    rows: () => L.all,
    fields: () => FIELDS,
    find: (link) => [link.name, link.description, link.url, link.address, link.group, L.stateWord(link)],
    redraw: () => L.draw(),
  });

  const grid = R.grid({
    el: table,
    key: 'links',
    cols: COLUMNS,
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('lnTick'),
    tail: { w: 58, cell: (link) => L.toolButtons(link) },
    row: (link) => ` data-id="${esc(link.id)}" tabindex="0"`,
    rowClass: (link) => (L.hidden.has(link.id) ? 'lhidden' : ''),
    empty: 'No links match the filter.',
    redraw: () => L.draw(),
    picked: () => L.picked.size,
    clear() {
      L.picked.clear();
      drawTicks();
    },
  });

  function drawTicks() {
    R.grid.ticks(table, 'lnTick', L.picked);
    R.grid.actions($('ln-act'), L.picked.size, 'Select links first');
    grid.recount();
  }

  L.drawTable = (links) => {
    const ids = new Set(links.map(({ id }) => id));
    for (const id of L.picked) {
      if (!ids.has(id)) {
        L.picked.delete(id);
      }
    }
    grid.draw(links);
    grid.tools($('ln-gtools'), $('ln-grows'));
    R.paint(table);
    drawTicks();
  };

  // --- clicks ---
  R.grid.opens(table, 'a.lv-go');
  table.addEventListener('click', (e) => {
    if (R.grid.tick(e, table, 'lnTick', L.picked)) {
      drawTicks();
    }
  });

  function openActions(place, ids) {
    const links = L.all.filter(({ id }) => ids.has(id));
    const isOne = links.length === 1;
    const canChangeAll = links.every(L.canChange);
    const canManage = has('links.edit');

    const does = {
      open: () => L.openAll(links.map(({ url }) => url)),
      copy: () => R.copyText(links.map(({ url }) => url).join('\n'), isOne ? 'the link' : count(links.length, 'link')),
      edit: () => L.edit(links[0]),
      all: () => L.showTo(links, 'all'),
      roles: () => L.pickRoles(links, place.row || place, false),
      me: () => L.showOnlyToYou(links),
      move: ({ to }) => L.moveTo(links, to),
      watch: () => L.setAlerts(links, true),
      unwatch: () => L.setAlerts(links, false),
      hide: () => L.hide(links),
      export: () => grid.csv(grid.sorted(links), 'links'),
      delete: () => L.delete(links),
    };

    const visibleTo = {
      label: 'Visible to',
      disabled: !canChangeAll,
      sub: [
        { act: 'all', label: 'Everyone' },
        { act: 'roles', label: 'People with a role…', disabled: !L.roles.length },
        { act: 'me', label: 'Only you', disabled: !has('links.own') },
      ],
    };
    const moveTo = {
      label: 'Move to',
      disabled: !canChangeAll,
      sub: [...L.groups, ''].map((group) => ({ act: 'move', to: group, label: group || L.NO_GROUP })),
    };
    const alerts = {
      label: 'Alerts',
      sub: [
        { act: 'watch', label: 'Turn on' },
        { act: 'unwatch', label: 'Turn off' },
      ],
    };

    R.actions.open(place, {
      items: [
        { act: 'open', label: isOne ? 'Open in a new tab' : `Open ${links.length} in new tabs` },
        { act: 'copy', label: isOne ? 'Copy link' : `Copy ${links.length} links` },
        '-',
        L.canAdd() && { act: 'edit', label: 'Edit…', disabled: !isOne || !canChangeAll },
        canManage && visibleTo,
        L.canAdd() && moveTo,
        canManage && has('sensors.edit') && alerts,
        { act: 'hide', label: 'Hide from your links', disabled: links.every(({ id }) => L.hidden.has(id)) },
        { act: 'export', label: 'Export to CSV' },
        '-',
        L.canAdd() && { act: 'delete', label: 'Delete…', danger: true, disabled: !canChangeAll },
      ].filter(Boolean),
      pick: (act, item) => does[act](item),
    });
  }
  $('ln-act').addEventListener('click', () => openActions($('ln-act'), L.picked));
  R.grid.rightClick(table, 'lnTick', () => L.picked, openActions);
})();
