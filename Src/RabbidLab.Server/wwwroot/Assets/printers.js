// Devices, Printers: what the print servers share and what the computers have, as one list
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, get, when, toMs, many, manyOrNone, nameCell, ell } = R;
  const P = D.printers;

  const FIRST_CLIENT = '1.1.190'; // older ones don't report printers
  const LOW = 10; // percent
  const MOST_TRIES = 20;
  const TABLES = { printers: 'dv-printers', jobs: 'dv-pjobs', servers: 'dv-pservers' };
  const NOUNS = { printers: 'printers', jobs: 'print jobs', servers: 'print servers' };
  const PRINTS_DIRECTLY = 'Some computers print directly to the printer IP address, bypassing the server queue.';
  const NOT_MANAGED = 'Added manually on computers. It is not on a print server, so it is not centrally managed.';

  let computers = null; // what the computers have, from /api/devices/printers
  let directory = null; // what the servers share, stays null without Active Directory
  let supplies = null; // what the printers say about themselves
  let printers = [];
  let tab = 'printers';

  const servers = () => directory?.servers || [];
  const isOpen = () => R.where()[0] === 'seats' && R.where()[2][0] === 'printers';
  const findPrinter = (id) => printers.find((printer) => printer.id === id);
  const findServer = (name) => servers().find((server) => server.server === name);

  // --- one row per real printer ---
  // print01.contoso.com and PRINT01 are the same server
  const queueKey = (server, name) => `${server.split('.')[0]}\\${name}`.toLowerCase();

  function shareKey(path) {
    const parts = /^\\\\([^\\]+)\\(.+)$/.exec(path || '');
    return parts ? queueKey(parts[1], parts[2]) : '';
  }

  const rowId = (name, address) => `${name}\n${address || ''}`;

  function serverRow(queue) {
    const share = queue.share || '';
    return {
      ...queue,
      id: rowId(queue.name, share),
      kind: 'share',
      address: share,
      drivers: queue.driver ? [queue.driver] : [],
      computers: [],
      ip: queue.ip || '',
      status: queue.status || '',
      listed: true,
      problems: [...queue.problems],
    };
  }

  function ownAddress(printer) {
    const hasPort = printer.kind === 'tcpip' || printer.kind === 'lpr';
    return printer.ip || (hasPort && printer.address) || '';
  }

  function computerRow(printer) {
    const ip = ownAddress(printer);
    const server = shareKey(printer.name).split('\\')[0];
    const problems = [];

    if (server && servers().some((item) => item.server.toLowerCase() === server && !item.problem)) {
      problems.push(`Computers connect to it on ${server.toUpperCase()}, but that server no longer shares it.`);
    } else if (ip && servers().some((item) => item.printers > 0)) {
      problems.push(NOT_MANAGED);
    }

    return {
      ...printer,
      id: rowId(printer.name, printer.address),
      computers: printer.computers.map((computer) => ({ ...computer, as: printer.name })),
      ip,
      problems,
    };
  }

  // a connection is named \\server\Printer, or "Printer on server"
  function findShared(printer, byShare) {
    const keys = [shareKey(printer.name), shareKey(printer.address)];
    const named = / on ([^\s\\]+)$/i.exec(printer.name);
    if (named) {
      keys.push(queueKey(named[1], printer.name.slice(0, named.index)));
    }
    return byShare.get(keys.find((key) => byShare.has(key)));
  }

  // every computer keeps its own name for the printer, removing it takes that one
  function addComputers(queue, printer) {
    const known = new Set(queue.computers.map((computer) => computer.id));
    for (const computer of printer.computers) {
      if (!known.has(computer.id)) {
        queue.computers.push({ ...computer, as: printer.name });
      }
    }
    queue.drivers = [...new Set([...queue.drivers, ...printer.drivers])];
  }

  function addSupplies() {
    const devices = new Map((supplies?.devices || []).map((device) => [device.ip, device]));

    for (const printer of printers) {
      printer.device = devices.get(printer.ip);
      for (const supply of leveled(printer)) {
        if (supply.percent <= LOW) {
          printer.problems.push(`${supply.name} is low (${supply.percent}%).`);
        }
      }
    }
  }

  function merge() {
    const queues = (directory?.printers || []).map(serverRow);
    const byShare = new Map();
    const byAddress = new Map();

    for (const queue of queues) {
      for (const key of [shareKey(queue.share), queueKey(queue.server || '', queue.name)]) {
        if (key && !byShare.has(key)) {
          byShare.set(key, queue);
        }
      }
      if (queue.ip && !byAddress.has(queue.ip)) {
        byAddress.set(queue.ip, queue);
      }
    }

    const others = [];
    for (const printer of computers.printers) {
      if (printer.kind === 'virtual') {
        continue;
      }

      const shared = findShared(printer, byShare);
      const queue = shared || byAddress.get(ownAddress(printer));

      if (queue) {
        addComputers(queue, printer);
      } else {
        others.push(computerRow(printer));
      }
      if (queue && !shared && !queue.problems.includes(PRINTS_DIRECTLY)) {
        queue.problems.push(PRINTS_DIRECTLY);
      }
    }

    printers = [...queues, ...others];
    addSupplies();
  }

  // --- toner ---
  const leveled = (printer) => (printer.device?.supplies || []).filter((supply) => supply.percent != null);

  function lowest(printer) {
    return leveled(printer).sort((a, b) => a.percent - b.percent)[0];
  }

  function tonerText(printer) {
    const supply = lowest(printer);
    if (supply) {
      return `${supply.name} ${supply.percent}%`;
    }
    return printer.device?.answered && printer.device.supplies.length ? 'OK' : '';
  }

  // the ones that said nothing go last
  function tonerOrder(printer) {
    return lowest(printer)?.percent ?? (tonerText(printer) ? 100 : 101);
  }

  function inkOf(name) {
    if (/black|\bbk\b|\bk\b/i.test(name)) {
      return 'k';
    }
    if (/cyan/i.test(name)) {
      return 'c';
    }
    if (/magenta/i.test(name)) {
      return 'm';
    }
    return /yellow/i.test(name) ? 'y' : '';
  }

  function supplyHtml(supply) {
    const { name, percent, some } = supply;
    const hasLevel = percent != null;
    const level = hasLevel ? `<progress max="100" value="${percent}"></progress><b>${percent}%</b>` : `<i></i><b>${some ? 'OK' : ''}</b>`;
    return `
      <div class="pr-sup ${inkOf(name)}${hasLevel && percent <= LOW ? ' low' : ''}">
        <span>${esc(name)}</span>
        ${level}
      </div>`;
  }

  // Network draws a watched printer's with this too
  R.supplyBars = (list) => (list.length ? `<div class="pr-sups">${list.map(supplyHtml).join('')}</div>` : '');

  // --- the printers ---
  // a share has its own column, so it's never the address
  const addressText = (printer) => printer.ip || (printer.listed ? '' : printer.address) || '';
  const serialText = (printer) => printer.device?.serial || '';
  const pagesText = (printer) => printer.device?.pages?.toLocaleString() ?? '';
  const statusText = (printer) => printer.status || (printer.found ? 'Ready' : '');

  function problemText(printer) {
    const { problems } = printer;
    return problems.length > 1 ? `${problems.length} problems` : problems[0] || '';
  }

  function driverText(printer) {
    const { drivers } = printer;
    return drivers.length > 1 ? `${drivers.length} drivers` : drivers[0] || '';
  }

  const PRINTER_COLUMNS = [
    { key: 'name', label: 'Printer', w: 240, fixed: true, get: (p) => p.name, cell: (p) => nameCell('printer', p.name) },
    { key: 'server', label: 'Print server', w: 130, on: true, get: (p) => p.server || '', cell: (p) => ell(p.server || '') },
    { key: 'address', label: 'Address', w: 125, on: true, get: addressText, cell: (p) => ell(addressText(p), 'mono muted') },
    {
      key: 'status',
      label: 'Status',
      w: 110,
      on: true,
      get: statusText,
      cell: (p) => ell(statusText(p), p.status ? 'pr-bad' : 'muted'),
    },
    {
      key: 'toner',
      label: 'Toner',
      w: 200,
      on: true,
      get: tonerOrder,
      text: tonerText,
      cell: (p) => ell(tonerText(p), lowest(p)?.percent <= LOW ? 'pr-bad' : ''),
    },
    {
      key: 'problems',
      label: 'Problems',
      w: 250,
      on: true,
      get: (p) => p.problems.length,
      text: (p) => p.problems.join(' '),
      cell: (p) => ell(problemText(p), 'pr-bad'),
    },
    {
      key: 'on',
      label: 'Computers',
      w: 120,
      on: true,
      get: (p) => p.computers.length,
      text: (p) => manyOrNone(p.computers.length),
      cell: (p) => manyOrNone(p.computers.length),
    },
    { key: 'model', label: 'Model', w: 220, on: true, get: (p) => p.device?.model || '', cell: (p) => ell(p.device?.model || '') },
    { key: 'serial', label: 'Serial number', w: 140, get: serialText, cell: (p) => ell(serialText(p), 'mono muted') },
    { key: 'pages', label: 'Pages printed', w: 120, get: (p) => p.device?.pages ?? '', cell: pagesText },
    { key: 'driver', label: 'Driver', w: 210, on: true, get: (p) => p.drivers.join(', '), cell: (p) => ell(driverText(p)) },
    { key: 'location', label: 'Location', w: 140, on: true, get: (p) => p.location || '', cell: (p) => ell(p.location || '') },
    { key: 'kind', label: 'Type', w: 130, on: true, get: (p) => P.kindName(p.kind) },
    { key: 'jobs', label: 'Jobs in queue', w: 110, get: (p) => p.jobs ?? '' },
    { key: 'share', label: 'Share', w: 240, get: (p) => p.share || '', cell: (p) => ell(p.share || '', 'mono muted') },
    { key: 'port', label: 'Port', w: 150, get: (p) => p.port || '', cell: (p) => ell(p.port || '', 'mono muted') },
    { key: 'description', label: 'Comment', w: 180, get: (p) => p.description || '', cell: (p) => ell(p.description || '') },
    { key: 'published', label: 'Listed in AD', w: 80, get: (p) => (p.published ? 'Yes' : 'No') },
  ];

  const PRINTER_FILTERS = [['Printer', [
    { key: 'name', label: 'Name', type: 'text', get: (p) => p.name },
    { key: 'kind', label: 'Type', type: 'choice', get: (p) => P.kindName(p.kind) },
    { key: 'on', label: 'Computers', type: 'number', get: (p) => p.computers.length },
    { key: 'server', label: 'Print server', type: 'choice', get: (p) => p.server || '' },
    { key: 'location', label: 'Location', type: 'text', get: (p) => p.location || '' },
    { key: 'published', label: 'Listed in AD', type: 'choice', get: (p) => (p.published ? 'Yes' : 'No') },
    { key: 'status', label: 'Status', type: 'choice', get: statusText },
    { key: 'problems', label: 'Has problems', type: 'choice', get: (p) => (p.problems.length ? 'Yes' : 'No') },
    { key: 'jobs', label: 'Jobs in queue', type: 'number', get: (p) => p.jobs ?? 0 },
    { key: 'toner', label: 'Lowest supply (%)', type: 'number', get: (p) => lowest(p)?.percent },
    { key: 'model', label: 'Model', type: 'choice', get: (p) => p.device?.model || '' },
    { key: 'pages', label: 'Pages printed', type: 'number', get: (p) => p.device?.pages },
  ]]];

  const SERVER_COLUMNS = [
    { key: 'server', label: 'Server', w: 220, fixed: true, get: (s) => s.server, cell: (s) => nameCell('server', s.server) },
    { key: 'host', label: 'Full name', w: 230, on: true, get: (s) => s.host, cell: (s) => ell(s.host, 'mono muted') },
    { key: 'printers', label: 'Printers', w: 100, on: true, get: (s) => s.printers },
    {
      key: 'status',
      label: 'Status',
      w: 380,
      on: true,
      get: (s) => s.problem || 'OK',
      cell: (s) => ell(s.problem || 'OK', s.problem ? '' : 'muted'),
    },
    {
      key: 'at',
      label: 'Last checked',
      w: 170,
      on: true,
      get: (s) => toMs(s.at),
      text: (s) => s.at,
      cell: (s) => R.muted(when(s.at)),
    },
  ];

  const grids = {};

  function printerGrid() {
    grids.printers ||= R.grid({
      el: $('dv-printers'),
      key: 'printers',
      sort: { key: 'name', dir: 1 },
      cols: PRINTER_COLUMNS,
      row: (printer) => ` data-row="printer:${esc(printer.id)}"`,
      empty: emptyText,
      loading: () => !computers && !D.failed(),
      redraw: () => D.draw(),
    });
    return grids.printers;
  }

  function serverGrid() {
    grids.servers ||= R.grid({
      el: $('dv-pservers'),
      key: 'pservers',
      sort: { key: 'printers', dir: -1 },
      cols: SERVER_COLUMNS,
      row: (server) => ` data-row="printserver:${esc(server.server)}"`,
      empty: emptyText,
      loading: () => !computers && !D.failed(),
      redraw: () => D.draw(),
    });
    return grids.servers;
  }

  function emptyText() {
    if (!computers) {
      return 'Could not load the list.';
    }
    if (tab === 'jobs') {
      return P.jobs.emptyText();
    }
    if (tab === 'servers') {
      return directory.scanning ? 'Querying print servers…' : 'No print servers found in Active Directory.';
    }
    return computers.computers.some((computer) => computer.read)
      ? 'No printers found on print servers or computers.'
      : `No printers found on print servers, and no computer has reported its printers yet. Clients ${FIRST_CLIENT} and later report printers within 30 minutes.`;
  }

  // --- reading them ---
  let askServers = false; // they pressed Refresh
  let scanTimer = 0;
  let supplyTimer = 0;
  let supplyTries = 0;
  let suppliesRead = null;

  async function load() {
    const query = askServers ? '?again=true' : '';
    askServers = false;

    [computers, directory] = await Promise.all([
      get('/api/devices/printers'),
      has('ad.view') ? get(`/api/ad/printers${query}`).catch(() => directory) : null,
      tab === 'jobs' ? P.jobs.load() : null,
    ]);
    merge();

    supplyTries = 0;
    suppliesRead = readSupplies(query);
    readAgainWhileScanning();
  }

  // some printers take ages to answer, so the list doesn't wait for this
  async function readSupplies(query = '') {
    clearTimeout(supplyTimer);
    const answer = await get(`/api/devices/printers/supplies${query}`).catch(() => null);
    if (!answer) {
      return;
    }

    const isNew = JSON.stringify(answer) !== JSON.stringify(supplies);
    if (isNew) {
      supplies = answer;
      merge();
    }
    if (!isOpen()) {
      return;
    }

    if (isNew) {
      D.draw();
    }
    if (answer.asking && supplyTries < MOST_TRIES) {
      supplyTries += 1;
      supplyTimer = setTimeout(readSupplies, 5000);
    }
  }

  // the server gives up on a scan after 90 seconds, so this ends
  function readAgainWhileScanning() {
    clearTimeout(scanTimer);
    if (!directory?.scanning || !isOpen()) {
      return;
    }

    scanTimer = setTimeout(async () => {
      if (isOpen()) {
        await load().catch(() => {});
        D.draw();
      }
    }, 6000);
  }

  // before the page's own Refresh, which reads the list
  $('dv-refresh').addEventListener('click', () => {
    askServers = D.at() === 'printers';
  }, true);

  // --- on the page ---
  const grid = () => ({ printers: printerGrid, jobs: P.jobs.grid, servers: serverGrid })[tab]();
  const rows = () => ({ printers, jobs: P.jobs.rows(), servers: servers() })[tab];

  D.lists.printers = ['Printers', 'printer', 'All printers on your print servers and computers.'];
  D.more.printers = {
    tables: Object.values(TABLES),
    get table() {
      return TABLES[tab];
    },
    get noun() {
      return NOUNS[tab];
    },
    get acts() {
      return tab === 'jobs' ? P.jobs.actions : null;
    },
    grid,
    rows,
    count: () => (computers ? printers.length : ''),
    can: () => has('seats.view'),
    fields: () => ({ printers: PRINTER_FILTERS, jobs: P.jobs.filters, servers: null })[tab],
    every: 60000, // it asks Active Directory and the printers too
    load,
    empty: emptyText,
  };

  function tabHtml(key, icon, label, count) {
    return `
      <a href="#seats/printers" data-pr-tab="${key}"${tab === key ? ' aria-current="true"' : ''}>
        ${svg(icon)}${label} <small>${count}</small>
      </a>`;
  }

  function drawTabs() {
    const sharing = servers().filter((server) => server.printers > 0).length;
    const fromDirectory = tabHtml('jobs', 'list', 'Print jobs', P.jobs.count())
      + tabHtml('servers', 'server', 'Print servers', sharing);

    $('dv-tabs').innerHTML = tabHtml('printers', 'printer', 'Printers', computers ? printers.length : '')
      + (directory ? fromDirectory : '');
  }

  function showTab(key) {
    if (tab === key) {
      return;
    }

    tab = key;
    if (panel.is('devices')) {
      panel.close();
    }
    D.draw();
    if (tab === 'jobs') {
      P.jobs.reload();
    }
  }

  D.onDraw('printers', () => {
    drawTabs();
    P.panel.refresh();
    if (tab === 'jobs') {
      P.jobs.drawAfter();
    }
  });

  $('dv-tabs').addEventListener('click', (event) => {
    const link = event.target.closest('[data-pr-tab]');
    if (link) {
      event.preventDefault();
      showTab(link.dataset.prTab);
    }
  });

  function openRow(event, kind, open) {
    const row = event.target.closest('[data-row]')?.dataset.row;
    if (!row) {
      return;
    }
    if (panel.shows('devices', row)) {
      panel.close();
    } else {
      open(row.slice(kind.length + 1));
    }
  }

  $('dv-printers').addEventListener('click', (event) => openRow(event, 'printer', (id) => P.panel.open(findPrinter(id))));
  $('dv-pservers').addEventListener('click', (event) => openRow(event, 'printserver', (name) => P.panel.openServer(findServer(name))));

  Object.assign(P, {
    find: findPrinter,
    findServer,
    on: (server) => printers.filter((printer) => printer.found && R.sameText(printer.server || '', server.server)),
    addressText,
    showTab,
    isJobsOpen: () => isOpen() && tab === 'jobs',
  });

  // --- on Overview ---
  function overviewRow(printer) {
    const { id, name, status, found, jobs } = printer;
    return {
      id,
      name,
      status: status || problemText(printer),
      bad: !!status,
      ready: !!found,
      toner: tonerText(printer),
      jobs,
    };
  }

  function overviewLine(row) {
    let tone = '';
    if (row.bad) {
      tone = 'bad';
    } else if (row.status) {
      tone = 'warn';
    }

    const ready = row.ready ? 'Ready' : '';
    const nothing = row.ready ? 'Nothing' : '';
    return {
      id: row.id,
      tone,
      name: row.name,
      v: [row.status || ready, row.toner, row.jobs ? many(row.jobs, 'document') : nothing],
    };
  }

  function worstFirst(a, b) {
    return b.bad - a.bad || !!b.status - !!a.status || a.name.localeCompare(b.name);
  }

  R.homePart('printers', {
    group: 'Devices',
    page: 'Devices',
    title: 'Printers',
    icon: 'printer',
    about: 'Status, toner and what is waiting',
    can: () => has('seats.view'),
    open: ['Printers', '#seats/printers'],
    cols: ['Printer', 'Status', 'Toner', 'Waiting'],
    none: 'No printers have been found yet.',
    every: 60000,
    read: async () => {
      await load();
      await suppliesRead;
      return printers.map(overviewRow);
    },
    rows: (read) => read.toSorted(worstFirst).map(overviewLine),
    go: (id) => R.after('#seats/printers', () => D.at() === 'printers' && !!findPrinter(id), () => P.panel.open(findPrinter(id))),
  });
})();
