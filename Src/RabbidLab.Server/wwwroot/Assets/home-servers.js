// Overview: the servers with their processor, memory and disk
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const D = R.devices;
  const { esc, svg, has, get, many, ell } = R;
  const { isOffline } = O;

  const READINGS = [
    ['cpu', 'Processor'],
    ['memory', 'Memory'],
    ['disk', 'Disk C:'],
  ];
  const SHORT_NAMES = { cpu: 'Processor', memory: 'Memory', disk: 'Disk' };
  const SIDE_ROWS = 8;
  const FULL = 92;
  const ALMOST_FULL = 80;
  const MANY_SERVERS = 20;

  function servers() {
    return D.computers()
      .filter((computer) => computer.approved && computer.winServer)
      .sort((a, b) => a.computer.localeCompare(b.computer));
  }

  const loads = O.makeReader({
    ids: ['servers'],
    // their clients are asked, so there's nothing to ask when none is on
    read: async () => (D.reading() || servers().some((server) => server.online) ? get('/api/dashboard/servers') : {}),
    every: () => (servers().length > MANY_SERVERS ? 15000 : 5000),
    draw,
  });

  const isAnswered = () => !!(loads.found || loads.problem);

  // in percent, null when it isn't known
  function usedOf(server, reading) {
    if (isOffline(server)) {
      return null;
    }
    if (reading === 'disk') {
      const free = server.inventory?.disk ?? null;
      return free === null ? null : Math.round(100 - free);
    }
    return loads.found?.[server.id]?.[reading] ?? null;
  }

  function toneOf(used) {
    if (used >= FULL) {
      return 'bad';
    }
    return used >= ALMOST_FULL ? 'warn' : '';
  }

  // --- the bars ---
  // empty here, fillBars gives them their number so they slide to it
  function bar(server, reading) {
    if (isOffline(server)) {
      return '<span class="muted">-</span>';
    }
    return `<span class="hm-bar" data-hm-bar="${esc(server.id)} ${reading}"><i><u></u></i><em></em></span>`;
  }

  function barText(used) {
    if (used === null) {
      return isAnswered() ? '-' : '';
    }
    return `${used}%`;
  }

  function fillBars(element) {
    const byId = new Map(D.computers().map((computer) => [computer.id, computer]));
    for (const box of element.querySelectorAll('[data-hm-bar]')) {
      const [id, reading] = box.dataset.hmBar.split(' ');
      const used = byId.has(id) ? usedOf(byId.get(id), reading) : null;
      box.className = `hm-bar ${toneOf(used)}`;
      box.querySelector('u').style.width = `${used ?? 0}%`;
      box.querySelector('em').textContent = barText(used);
    }
  }

  // --- the list in the middle ---
  function runningFor(server) {
    if (isOffline(server)) {
      return 'Offline';
    }
    return server.inventory?.started ? R.howLong(server.inventory.started) : '-';
  }

  function startedAgo(server) {
    const started = Date.parse(server.inventory?.started);
    return isOffline(server) || !started ? 0 : Date.now() - started;
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 130,
      fixed: true,
      get: (server) => server.computer,
      cell: (server) => `<b class="ell">${esc(server.computer)}</b>`,
    },
    ...READINGS.map(([key, label]) => ({
      key,
      label,
      w: 150,
      on: true,
      nogroup: true,
      get: (server) => usedOf(server, key) ?? -1,
      cell: (server) => bar(server, key),
    })),
    {
      key: 'up',
      label: 'Running for',
      w: 95,
      on: true,
      nogroup: true,
      get: startedAgo,
      cell: (server) => ell(runningFor(server), 'muted'),
    },
  ];

  const drawList = O.makeList({
    key: 'servers',
    sort: { key: 'name', dir: 1 },
    columns: () => COLUMNS,
    less: ['up'],
    rows: servers,
    empty: 'No servers yet.',
    row: (server) => ` data-hm-pc="${esc(server.id)}" tabindex="0"`,
    drawn: fillBars,
  });

  // --- the lines at a side ---
  function serverLine(server) {
    return `
      <button type="button" data-hm-pc="${esc(server.id)}">
        <b>${esc(server.computer)}</b>
        ${READINGS.map(([reading]) => bar(server, reading)).join('')}
      </button>`;
  }

  function sideHtml() {
    const all = servers();
    if (!all.length) {
      return O.none('No servers yet.');
    }
    const more = all.length - SIDE_ROWS;
    const moreLink = `<a class="golink hm-more" href="#seats">${many(more, 'more server')}${svg('right')}</a>`;
    return `
      <div class="hm-srv">
        <p>
          <span></span>
          ${READINGS.map(([, label]) => `<span>${label}</span>`).join('')}
        </p>
        ${all.slice(0, SIDE_ROWS).map(serverLine).join('')}
      </div>
      ${more > 0 ? moreLink : ''}`;
  }

  function draw() {
    const place = O.readyPlace('servers');
    if (!place) {
      return;
    }
    if (D.reading()) {
      R.skeleton(place.element, 'rows', 3);
      return;
    }
    if (place.isWide) {
      drawList(place.element);
      return;
    }
    O.write(place.element, sideHtml());
    fillBars(place.element);
  }

  // the fullest of its three
  function shelfLine(server) {
    if (isOffline(server)) {
      return ['bad', server.computer, 'Offline'];
    }
    const readings = READINGS.map(([reading]) => ({ reading, used: usedOf(server, reading) }));
    const [{ reading, used }] = readings.sort((a, b) => b.used - a.used);
    return [toneOf(used), server.computer, used === null ? '-' : `${SHORT_NAMES[reading]} ${used}%`];
  }

  O.parts.servers = {
    title: 'Servers',
    icon: 'server',
    about: 'Processor, memory and disk, live',
    group: 'Lab',
    can: () => has('seats.view'),
    open: ['Sensors', '#sensors', 'sensors.view'],
    draw,
    reader: loads,
    peek() {
      return D.reading() || !isAnswered() ? undefined : O.firstThree(servers(), shelfLine, 'No servers yet.');
    },
  };
})();
