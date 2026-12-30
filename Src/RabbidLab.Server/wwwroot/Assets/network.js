// Network: everything that answers on the ranges we scan
(() => {
  const R = window.RabbidLab;
  const { $, has, panel, get } = R;
  const N = R.network;
  const { nameOf, kindOf, lacksClient } = N.words;

  const VIEW_KEY = 'rabbidlab.network.view';
  const SCAN_EVERY = 1000;
  const SOON = 900;
  const EVERY = 15000;
  const OVERVIEW_EVERY = 30000;
  const ROW_ARRIVE_MS = 2800;

  let view = R.stored(VIEW_KEY) === 'map' ? 'map' : 'list';
  let wantedId = ''; // another page asked for this device
  const arrivedRows = new WeakSet(); // rows that already came in

  const canView = () => has('network.view');
  const isOn = (page) => R.where()[0] === page;
  const isOpen = () => isOn('network');

  // --- drawing ---
  function drawRail() {
    $('rail-network').textContent = N.devices().length ? N.devices().length.toLocaleString() : '';
    document.dispatchEvent(new CustomEvent('rabbidlab:network'));
  }

  function drawNumber(id, number) {
    const box = $(id);
    const before = box.textContent;
    const text = String(number);
    if (before === text) {
      return;
    }
    box.textContent = text;
    if (before !== '' && number > Number(before)) {
      R.bump(box);
    }
  }

  function drawNumbers() {
    if (!N.data() && !N.problem()) {
      return;
    }
    const devices = N.devices();
    const numberOf = (isCounted) => (N.data() ? devices.filter(isCounted).length : '—');
    drawNumber('net-n-all', numberOf(() => true));
    drawNumber('net-n-new', numberOf((device) => device.isNew));
    drawNumber('net-n-unmanaged', numberOf((device) => !device.managed));
    drawNumber('net-n-noclient', numberOf(lacksClient));
  }

  function drawBar() {
    const data = N.data();
    const button = $('net-scan');
    const isScanning = !!data?.scan;
    button.disabled = !data || isScanning || N.isActing();
    button.classList.toggle('turning', isScanning);
    button.querySelector('span').textContent = isScanning ? 'Scanning' : 'Scan now';
    $('net-when').textContent = data ? N.beam.scanText() : '';
  }

  function drawView() {
    const isMap = view === 'map';
    $('net-card').classList.toggle('map', isMap);
    $('net-table').hidden = isMap;
    $('net-maps').hidden = !isMap;
    for (const button of document.querySelectorAll('[data-net-view]')) {
      button.setAttribute('aria-pressed', String(button.dataset.netView === view));
    }
  }

  // what a scan just found comes in like rows do everywhere
  function showArrivals() {
    for (const [id, arrived] of N.arrivals) {
      const row = N.list.row(id);
      if (Date.now() - arrived > ROW_ARRIVE_MS) {
        N.arrivals.delete(id);
      } else if (row && !arrivedRows.has(row)) {
        arrivedRows.add(row);
        R.arrive(row, arrived);
      }
    }
  }

  // what is open in the side panel
  function mark() {
    N.list.mark();
    N.jobs.mark();
    for (const cell of document.querySelectorAll('#net-strips [data-net-cell], #net-maps [data-net-cell]')) {
      cell.classList.toggle('on', panel.shows('network', cell.dataset.netCell));
    }
  }

  function draw() {
    drawRail();
    if (!isOpen()) {
      return;
    }
    drawNumbers();
    drawBar();
    drawView();
    R.say('net-problem', N.problem());

    const devices = N.list.draw();
    N.strips.draw(devices);
    N.jobs.draw();
    if (view === 'map') {
      N.map.draw(devices);
    }
    showArrivals();
    mark();
  }

  // --- reading ---
  const read = () => get('/api/network');

  async function load() {
    await N.read();
    draw();
    if (N.data()?.scan) {
      lookSoon();
    }
    N.panel.open(N.find(wantedId));
    wantedId = '';
  }

  const live = R.live({
    page: () => isOpen() && canView(),
    hold: N.isActing,
    every: () => (N.data()?.scan ? SCAN_EVERY : EVERY),
    read,
    now: N.data,
    draw(answer) {
      N.take(answer);
      draw();
      N.panel.refresh();
    },
    areas: () => [$('net-table'), $('net-strips'), $('net-maps')],
  });

  // a scan just started, don't wait for the next turn
  function lookSoon() {
    setTimeout(() => live.now(), SOON);
  }

  function replace(answer) {
    N.replace(answer);
    drawRail();
  }

  R.live({
    page: () => isOn('overview') && canView(),
    every: OVERVIEW_EVERY,
    read,
    now: N.data,
    draw: replace,
  });

  document.addEventListener('rabbidlab:show', () => {
    if (isOpen() && canView()) {
      draw();
      load();
    }
  });

  // the number in the menu, wherever you start
  document.addEventListener('rabbidlab:me', async () => {
    if (!canView() || isOpen()) {
      return;
    }
    const answer = await read().catch(() => null);
    if (answer && !N.data()) {
      replace(answer);
    }
  });

  document.addEventListener('rabbidlab:jobs', () => {
    if (isOpen() && canView()) {
      live.now();
    }
  });

  // --- clicks ---
  $('net-scan').addEventListener('click', () => N.openScanNow());
  $('net-card').addEventListener('click', (event) => {
    const picked = event.target.closest('[data-net-view]')?.dataset.netView;
    if (picked && picked !== view) {
      view = picked;
      R.store(VIEW_KEY, view);
      draw();
    }
  });

  Object.assign(N, { draw, drawBar, mark, load, lookSoon });

  // --- for the other pages ---
  function openDevice(id) {
    if (isOpen() && N.find(id)) {
      N.panel.open(N.find(id));
    } else {
      wantedId = id;
      location.hash = '#network';
    }
  }

  R.openNetwork = openDevice;
  R.networkNow = N.data;
  R.networkParts = {
    name: nameOf,
    kind: kindOf,
    may: N.canScan,
    known: N.markKnown,
    open: N.panel.open,
  };

  const newestFirst = (a, b) => b.isNew - a.isNew || Date.parse(b.first) - Date.parse(a.first);

  function overviewLine(device) {
    const [kind, icon] = kindOf(device);
    return {
      id: device.id,
      tone: device.isNew ? 'warn' : '',
      icon,
      name: nameOf(device),
      v: [device.ip, kind, device.online ? 'Now' : { at: device.last }],
    };
  }

  R.homePart('net', {
    group: 'Lab',
    title: 'Network',
    icon: 'radar',
    about: 'The devices on your network, the newest first',
    can: canView,
    open: ['Network', '#network'],
    cols: ['Device', 'IP address', 'Type', 'Last seen'],
    none: 'No devices have been found yet.',
    every: OVERVIEW_EVERY,
    read,
    rows: (answer) => answer.devices.toSorted(newestFirst).map(overviewLine),
    go: openDevice,
  });
})();
