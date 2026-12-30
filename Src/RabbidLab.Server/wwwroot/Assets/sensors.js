// The Sensors page: every device in its group, or every sensor as rows, a map or charts
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, has, count } = R;
  const S = R.sensors;

  const VIEW_KEY = 'rabbidlab.sensors.view';
  const VIEWS = [
    ['devices', 'Devices', 'server', 'Storage, memory, disks and what runs on each one.'],
    ['grid', 'Rows', 'view-rows', 'Every sensor in a list, with columns to sort.'],
    ['map', 'Map', 'view-icons', 'A hexagon each, coloured by what you pick.'],
    ['charts', 'Charts', 'activity', 'Each one over the last hour.'],
  ];
  const isView = (key) => VIEWS.some(([view]) => view === key);
  let view = isView(R.stored(VIEW_KEY)) ? R.stored(VIEW_KEY) : 'devices';

  const listArea = $('sn-list');

  const alertName = (sensor) => S.findType(sensor.type)?.name;
  const isOpen = () => R.where()[0] === 'sensors';
  // a drag, a column being sized or a name being typed
  const isBusy = () => groupTools.busy() || S.grid.busy();

  S.paint = (root) => {
    R.paint(root);
    for (const bar of root.querySelectorAll('[data-pct]')) {
      bar.style.width = `${bar.dataset.pct}%`;
    }
    for (const hexagon of root.querySelectorAll('[data-heat]')) {
      hexagon.style.setProperty('--heat', hexagon.dataset.heat);
    }
  };

  // --- the top ---
  function namesAfterFirst(sensors) {
    if (sensors.length < 2) {
      return '';
    }
    const names = sensors.slice(1, 4).map(({ name }) => name).join(', ');
    return ` Also: ${names}${sensors.length > 4 ? ` and ${sensors.length - 4} more` : ''}.`;
  }

  function downHint(down, waiting) {
    const [first] = down;
    const time = first.since ? `${S.longSince(first.since)} ago` : 'just now';
    const check = `${S.checkName(first)} to ${S.address(first)}: ${(first.note || 'no response').toLowerCase()}`;
    let unreachable = '';
    if (waiting) {
      unreachable = ` ${count(waiting, 'dependent sensor')} ${waiting === 1 ? 'is' : 'are'} unreachable and not alerting.`;
    }
    return `${first.name} went down ${time}. ${check}.${namesAfterFirst(down)}${unreachable}`;
  }

  function drawState(running) {
    const withStatus = (status) => running.filter((sensor) => sensor.status === status);
    const state = $('sn-state');
    const down = withStatus('down');
    const warnings = withStatus('warn');

    if (down.length) {
      R.topState(state, `${down.length} down`, 'bad', downHint(down, withStatus('wait').length));
    } else if (warnings.length) {
      const [first] = warnings;
      const hint = `${first.name}: ${first.note || 'needs attention'}.${namesAfterFirst(warnings)}`;
      R.topState(state, count(warnings.length, 'warning'), 'warn', hint);
    } else if (!running.length) {
      R.topState(state, S.all.length ? 'All paused' : '');
    } else if (withStatus('new').length === running.length) {
      R.topState(state, 'Checking');
    } else {
      R.topState(state, 'All up', 'ok');
    }
  }

  function drawTop() {
    const running = S.all.filter((sensor) => sensor.status !== 'paused');
    drawState(running);
    $('sn-last').textContent = S.lastCheck ? `${S.shortSince(S.lastCheck)} ago` : '…';
  }

  // --- the Rows view ---
  const STATE_ORDER = ['down', 'warn', 'wait', 'new', 'paused', 'up'];

  function stateCell(sensor) {
    let text = S.statusName(sensor);
    if (sensor.status === 'down' && sensor.since) {
      text = `Down ${S.shortSince(sensor.since)}`;
    }
    if (sensor.status === 'paused' && sensor.pausedUntil) {
      text = `Until ${S.clock(sensor.pausedUntil)}`;
    }
    return `<span class="state ${sensor.status}">${esc(text)}</span>`;
  }

  function responseText(sensor) {
    if (!S.answers(sensor)) {
      return '';
    }
    if (sensor.kind === 'cert') {
      return S.daysLeft(sensor.note);
    }
    if (!S.isTimed(sensor)) {
      return sensor.note || 'All OK';
    }
    return sensor.ms === null ? '' : S.milliseconds(sensor.ms);
  }

  const nameCell = (sensor) => `
    <div class="nm">
      <span class="lic">${S.picture(sensor)}</span>
      <b>${esc(sensor.name)}</b>
    </div>`;
  const quietCell = (text) => `<span class="dim">${esc(text)}</span>`;
  const numberCell = (text) => `<span class="num">${esc(text)}</span>`;

  S.grid = R.grid({
    el: listArea,
    key: 'sensors',
    cols: [
      {
        key: 'state',
        label: 'State',
        w: 110,
        on: true,
        filter: true,
        get: (sensor) => STATE_ORDER.indexOf(sensor.status),
        word: S.statusName,
        cell: stateCell,
      },
      {
        // every group is its own table, so this one is only for the filter
        key: 'group',
        label: 'Group',
        w: 130,
        filter: true,
        get: (sensor) => (sensor.group ? S.groups.indexOf(sensor.group) : S.groups.length),
        word: (sensor) => sensor.group || S.NO_GROUP,
      },
      {
        key: 'kind',
        label: 'Sensor type',
        w: 130,
        filter: true,
        get: S.kindName,
        cell: (sensor) => `<span>${esc(S.kindName(sensor))}</span>`,
      },
      { key: 'name', label: 'Sensor', w: 200, fixed: true, get: (sensor) => sensor.name, cell: nameCell },
      {
        key: 'check',
        label: 'Check',
        w: 110,
        on: true,
        filter: true,
        get: S.checkName,
        word: S.checkName,
        cell: (sensor) => `<span>${esc(S.checkName(sensor))}${sensor.waits ? ` · depends on ${esc(sensor.waits)}` : ''}</span>`,
      },
      {
        key: 'where',
        label: 'Address',
        w: 170,
        on: true,
        get: S.address,
        cell: (sensor) => `<span class="dim" data-tip="${esc(S.address(sensor))}">${esc(S.address(sensor))}</span>`,
      },
      {
        key: 'reply',
        label: 'Response',
        w: 100,
        on: true,
        nofilter: true,
        get: (sensor) => sensor.ms ?? '',
        cell: (sensor) => numberCell(responseText(sensor)),
      },
      {
        key: 'line',
        label: 'Last hour',
        w: 200,
        on: true,
        nosort: true,
        nofilter: true,
        get: () => '',
        cell: S.responseLine,
      },
      {
        key: 'up',
        label: 'Uptime (7 days)',
        w: 90,
        on: true,
        nofilter: true,
        get: (sensor) => sensor.up7 ?? '',
        cell: (sensor) => numberCell(S.percent(sensor.up7)),
      },
      {
        key: 'alerts',
        label: 'Alert type',
        w: 110,
        on: true,
        filter: true,
        get: (sensor) => alertName(sensor) || '',
        cell: (sensor) => quietCell(alertName(sensor) || 'No alert'),
      },
    ],
    row: (sensor) => ` data-open="${esc(sensor.id)}"`,
    rowClass: (sensor) => `sn s-${sensor.status}`,
    redraw: () => S.draw(),
  });

  // --- the filter bar ---
  const FILTER_FIELDS = [['Sensor', [
    { key: 'name', label: 'Name', type: 'text', get: (sensor) => sensor.name },
    { key: 'state', label: 'State', type: 'choice', get: S.statusName },
    { key: 'group', label: 'Group', type: 'choice', get: (sensor) => sensor.group || S.NO_GROUP },
    { key: 'kind', label: 'Sensor type', type: 'choice', get: S.kindName },
    { key: 'where', label: 'Address', type: 'text', get: S.address },
    { key: 'alerts', label: 'Alert type', type: 'choice', get: (sensor) => alertName(sensor) || 'No alert' },
    { key: 'tags', label: 'Tags', type: 'member', get: (sensor) => sensor.tags },
    { key: 'reply', label: 'Response time (ms)', type: 'number', get: (sensor) => sensor.ms },
    { key: 'up', label: 'Uptime, 7 days (%)', type: 'number', get: (sensor) => sensor.up7 },
  ]]];

  const searchedText = (sensor) => [
    sensor.name,
    sensor.target,
    sensor.group,
    S.kindName(sensor),
    S.checkName(sensor),
    S.statusName(sensor),
    sensor.note,
    alertName(sensor),
    ...sensor.tags,
  ];

  const filterBar = R.filter.bar({
    el: $('sn-fbar'),
    key: 'sensors',
    grid: () => S.grid,
    rows: () => S.all,
    noun: 'sensors',
    fields: () => FILTER_FIELDS,
    find: searchedText,
    redraw: () => S.draw(),
  });

  // a new sensor starts in the group they filtered on
  S.filteredGroup = () => {
    const picked = filterBar.picked('group');
    return picked.length === 1 && picked[0] !== S.NO_GROUP ? picked[0] : '';
  };

  // --- down the left ---
  const SIDE_STATES = [
    { name: 'Up', tone: '' },
    { name: 'Warning', tone: 'amber' },
    { name: 'Down', tone: 'red' },
    { name: 'Paused', tone: '' },
  ];

  const countOf = (nameOf, name) => S.all.filter((sensor) => nameOf(sensor) === name).length;

  const sideLine = ({ key, name, number, tone = '', isCurrent }) => `
    <a href="#sensors" data-sn-side="${esc(key)}"${isCurrent ? ' aria-current="page"' : ''}>
      <span class="nm">${esc(name)}</span>
      <small class="${number && tone ? `tone ${tone}` : ''}">${number}</small>
    </a>`;

  const toolLink = (page, icon, name) => `<a href="#settings/${page}">${svg(icon)}<span>${name}</span></a>`;

  function toolLinks() {
    const links = [
      has('sensors.alerts') && toolLink('alerts', 'alert', 'Alert rules'),
      has('sensors.alerts') && toolLink('notifications', 'bell', 'Notifications'),
      has('sensors.edit') && toolLink('sensors', 'key', 'Saved credentials'),
    ].filter(Boolean);
    return links.length ? `<p class="rail-label">Tools</p>${links.join('')}` : '';
  }

  function drawSide() {
    const side = $('sn-nav');
    side.hidden = !S.all.length;
    if (!S.all.length) {
      return;
    }

    const states = filterBar.picked('state');
    const kinds = filterBar.picked('kind');
    const isOnly = (picked, others, name) => !others.length && picked.length === 1 && picked[0] === name;
    const all = {
      key: 'all',
      name: 'All sensors',
      number: S.all.length,
      isCurrent: !states.length && !kinds.length,
    };
    const stateLines = SIDE_STATES.map(({ name, tone }) => sideLine({
      key: `state:${name}`,
      name,
      number: countOf(S.statusName, name),
      tone,
      isCurrent: isOnly(states, kinds, name),
    }));
    const usedKinds = Object.values(S.KINDS).filter(({ name }) => countOf(S.kindName, name));
    const kindLines = usedKinds.map(({ name }) => sideLine({
      key: `kind:${name}`,
      name,
      number: countOf(S.kindName, name),
      isCurrent: isOnly(kinds, states, name),
    }));
    side.innerHTML = `
      <p class="rail-label">Browse</p>
      <a href="#sensors" data-sn-side="all" aria-current="page">
        ${svg('activity')}<span>Sensors</span><small>${S.all.length}</small>
      </a>
      <div class="dkids">
        ${sideLine(all)}
        ${stateLines.join('')}
        ${kindLines.length > 1 ? `<i></i>${kindLines.join('')}` : ''}
      </div>
      ${toolLinks()}`;
  }

  $('sn-nav').addEventListener('click', (e) => {
    const line = e.target.closest('[data-sn-side]');
    if (!line) {
      return;
    }
    e.preventDefault();
    const [chip, name] = line.dataset.snSide.split(':');
    filterBar.pick('state', chip === 'state' ? [name] : []);
    filterBar.pick('kind', chip === 'kind' ? [name] : []);
  });

  // --- the list ---
  function groupHtml(group, items) {
    const add = has('sensors.edit')
      ? ` <button type="button" class="link" data-addto="${esc(group)}">Add a sensor</button>`
      : '';
    const empty = `<p class="hint lnone">No sensors in this group yet.${add}</p>`;
    return `
      <section class="lgroup" data-name="${esc(group)}">
        ${S.groups.length ? groupTools.heading(group, items.length) : ''}
        ${items.length ? S.inView(view, items) : empty}
      </section>`;
  }

  // a device shows when one of its sensors matches
  function shownItems() {
    const matches = filterBar.test();
    return view === 'devices'
      ? S.devices().filter(({ sensors }) => sensors.some(matches))
      : S.all.filter(matches);
  }

  function drawList() {
    const isFiltered = filterBar.any();
    const shown = shownItems();
    const groups = [...S.groups, '']
      .map((name) => ({ name, items: shown.filter(({ group }) => (group || '') === name) }))
      .filter(({ name, items }) => items.length || (name && !isFiltered));

    const nothing = S.all.length ? '<p class="hint">No sensors match the filter.</p>' : '';
    listArea.innerHTML = groups.map(({ name, items }) => groupHtml(name, items)).join('') || nothing;
    if (!isFiltered) {
      listArea.insertAdjacentHTML('beforeend', groupTools.out(groups.some(({ name }) => !name)));
    }
    groupTools.settle();
    S.paint(listArea);
  }

  S.draw = () => {
    const isEmpty = !S.all.length && !S.groups.length;
    drawTop();
    drawSide();
    // the empty card has its own Add button
    $('sn-tools').classList.toggle('bare', isEmpty);
    $('sn-empty').hidden = !isEmpty;
    $('sn-fbar').hidden = !S.all.length;
    viewMenu.draw();
    S.drawMapBar(view === 'map' && S.all.length > 0);
    filterBar.draw();
    drawList();
  };

  // --- reading them ---
  const FIVE_MINUTES = 300000;
  let iconsFor = '';
  let iconsAt = 0;

  // a sensor that watches a link wears its icon
  async function readLinkIcons() {
    const ids = S.all.map(({ id }) => id).sort().join();
    if (!has('links.view') || (ids === iconsFor && Date.now() - iconsAt < FIVE_MINUTES)) {
      return;
    }
    iconsFor = ids;
    iconsAt = Date.now();

    try {
      const { links } = await R.get('/api/links');
      const withIcon = links.filter((link) => link.sensor && link.icon?.startsWith('data:image/'));
      S.linkIcons = Object.fromEntries(withIcon.map((link) => [link.sensor, link.icon]));
    } catch {
      // they keep the icon of their kind
      return;
    }
    if (!isBusy()) {
      S.draw();
    }
  }

  S.take = (answer) => {
    S.answer = answer;
    S.all = answer.sensors;
    S.groups = answer.groups;
    S.types = answer.types;
    S.startType = answer.startType;
    S.limits = answer.limits;
    S.lastCheck = answer.last;
    readLinkIcons();
  };
  R.sensorsNow = () => S.answer;

  S.read = async () => S.take(await R.get('/api/sensors'));

  S.reload = async () => {
    try {
      await S.read();
      say('sn-problem', '');
    } catch (err) {
      S.answer = null;
      say('sn-problem', err.message);
    }
    if (!isBusy()) {
      S.draw();
    }
  };

  // --- groups ---
  async function moveToGroup(id, group) {
    const sensor = S.find(id);
    if (!sensor) {
      S.draw();
      return;
    }

    // shown there right away, the answer puts it right
    sensor.group = group || null;
    S.draw();
    try {
      S.take(await R.send(`/api/sensors/${encodeURIComponent(id)}/move`, { group }));
      say('sn-problem', '');
    } catch (err) {
      say('sn-problem', err.message);
    }
    S.draw();
  }

  const groupTools = R.groupTools(listArea, {
    api: '/api/sensors/groups',
    thing: 'sensor',
    problem: 'sn-problem',
    can: () => has('sensors.edit'),
    names: () => S.groups,
    order: (names) => {
      S.groups = names;
    },
    count: (name) => S.all.filter((sensor) => sensor.group === name).length,
    move: moveToGroup,
    take: S.take,
    draw: () => S.draw(),
    renamed: (name, to) => {
      filterBar.rename('group', name, to);
      S.draw();
    },
  });

  const viewMenu = R.viewMenu({
    button: $('sn-view'),
    menu: $('sn-view-menu'),
    views: () => VIEWS,
    now: () => view,
    mini: S.smallView,
    painted: S.paint,
    pick: (key) => {
      view = key;
      R.store(VIEW_KEY, view);
      S.draw();
    },
  });

  // --- clicks ---
  listArea.addEventListener('click', (e) => {
    const clicked = e.target.closest('[data-addto], [data-edit], [data-signin], [data-open]');
    if (!clicked) {
      return;
    }
    const { addto, edit, signin, open, tab } = clicked.dataset;
    if (addto !== undefined) {
      S.edit(null, addto);
    } else if (edit) {
      S.editDevice(edit);
    } else if (signin) {
      S.signIn(signin);
    } else {
      S.open(open, tab);
    }
  });
  // the parts of a device are not real buttons
  listArea.addEventListener('keydown', (e) => {
    if (e.target.matches('.sn-part') && (e.key === 'Enter' || e.key === ' ')) {
      e.preventDefault();
      e.target.click();
    }
  });
  $('sn-add').addEventListener('click', () => S.edit(null));
  $('sn-add-first').addEventListener('click', () => S.edit(null));
  $('sn-newgroup').addEventListener('click', groupTools.create);
  $('sn-gear-menu').addEventListener('click', (e) => {
    if (e.target.closest('.am-link')) {
      $('sn-gear-menu').hidePopover();
    }
  });

  // --- keeping up ---
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] === 'sensors' && has('sensors.view')) {
      S.reload();
    }
  });
  // read once at the start, so the page opens at once
  document.addEventListener('rabbidlab:me', () => {
    if (has('sensors.view') && !isOpen()) {
      S.reload();
    }
  });

  R.live({
    page: () => isOpen() && has('sensors.view'),
    hold: () => isBusy() || S.isMenuOpen(),
    every: 10000,
    read: () => R.get('/api/sensors'),
    now: () => S.answer,
    draw: (answer) => {
      S.take(answer);
      say('sn-problem', '');
      S.draw();
      S.refreshWindow();
    },
    areas: () => [listArea],
  });

  // --- on Overview ---
  function overviewRow(sensor) {
    const tones = { down: 'bad', warn: 'warn', wait: 'warn' };
    return {
      id: sensor.id,
      tone: tones[sensor.status] || '',
      name: sensor.name,
      v: [S.statusName(sensor), S.reading(sensor), { at: sensor.checked }],
    };
  }

  const byStateThenName = (a, b) => STATE_ORDER.indexOf(a.status) - STATE_ORDER.indexOf(b.status)
    || a.name.localeCompare(b.name);

  R.homePart('sensors', {
    group: 'Lab',
    title: 'Sensors',
    icon: 'activity',
    about: 'Every sensor, the ones that are down first',
    can: () => has('sensors.view'),
    open: ['Sensors', '#sensors'],
    cols: ['Sensor', 'Status', 'Reading', 'Checked'],
    none: 'No sensors yet.',
    every: 15000,
    read: () => R.get('/api/sensors'),
    rows: ({ sensors }) => sensors.toSorted(byStateThenName).map(overviewRow),
    go: (id) => R.after('#sensors', () => S.answer, () => S.open(id)),
  });
})();
