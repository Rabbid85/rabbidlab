// Network: the list of devices, its filter bar and menus
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, panel, toMs, muted, ell } = R;
  const N = R.network;
  const { kindOf, nameOf, colorOf, lacksClient, statusOf, pingText, ago, tagsOf } = N.words;

  const STATUSES = ['New', 'Online', 'Offline'];
  const NO_REPLY = 99999; // sorts after any ping
  const BLOCKS_PING = 99998;

  const table = $('net-table');
  const picked = new Set(); // ids

  // --- cells ---
  const mono = (text) => (text ? `<span class="mono muted ell">${esc(text)}</span>` : muted('-'));

  function nameCell(device) {
    return `
      <div class="who">
        <span class="pic net-pic" ${colorOf(device.kind)}>${svg(kindOf(device)[1])}</span>
        <b class="ell">${esc(nameOf(device))}</b>
      </div>`;
  }

  function pingCell(device) {
    const hasPing = device.online && device.ping != null;
    return hasPing ? `<span class="mono">${device.ping} ms</span>` : muted(pingText(device));
  }

  function pingOrder(device) {
    if (!device.online) {
      return NO_REPLY;
    }
    return device.ping ?? BLOCKS_PING;
  }

  function serviceTag(device, { tag, address }) {
    return `
      <button type="button" class="net-tag" data-net-way="${esc(device.id)}:${tag}" data-tip="${esc(address)}">${tag}</button>`;
  }

  function servicesCell(device) {
    const tags = tagsOf(device);
    if (!tags.length) {
      return muted('-');
    }
    return `<span class="net-tags">${tags.map((way) => serviceTag(device, way)).join('')}</span>`;
  }

  function statusCell(device) {
    if (device.isNew) {
      return '<span class="ubadge net-new">New</span>';
    }
    return device.online ? '<span class="state">Online</span>' : '<span class="state offline">Offline</span>';
  }

  function managedCell(device) {
    if (device.managed) {
      return '<span class="state">Managed</span>';
    }
    if (lacksClient(device)) {
      return '<span class="state waiting" data-tip="Windows, without the Rabbid Lab client">Unmanaged</span>';
    }
    return muted('Unmanaged');
  }

  function managedOrder(device) {
    if (device.managed) {
      return 0;
    }
    return lacksClient(device) ? 1 : 2;
  }

  function nameSource(device) {
    const isRenamed = device.custom && device.name !== device.reported;
    return isRenamed ? 'Edited' : device.nameFrom || '';
  }

  function moreButton(device) {
    return `
      <button type="button" class="at-more" data-net-more="${esc(device.id)}" data-tip="Actions"
        aria-label="${esc(`Actions for ${nameOf(device)}`)}">
        ${svg('dots')}
      </button>`;
  }

  // --- the grid. w is in pixels, on is shown until someone hides it ---
  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 190,
      fixed: true,
      get: (device) => nameOf(device).toLowerCase(),
      text: nameOf,
      cell: nameCell,
    },
    {
      key: 'ip',
      label: 'IP address',
      w: 118,
      on: true,
      nofilter: true,
      get: (device) => N.address.toNumber(device.ip),
      text: (device) => device.ip,
      cell: (device) => mono(device.ip),
    },
    {
      key: 'ping',
      label: 'Ping',
      w: 86,
      on: true,
      nofilter: true,
      get: pingOrder,
      text: pingText,
      cell: pingCell,
    },
    {
      key: 'range',
      label: 'Range',
      w: 110,
      on: true,
      filter: true,
      get: (device) => N.rangeOf(device)?.name || '',
    },
    {
      key: 'kind',
      label: 'Type',
      w: 124,
      on: true,
      filter: true,
      get: (device) => kindOf(device)[0],
    },
    {
      key: 'services',
      label: 'Services',
      w: 190,
      on: true,
      nofilter: true,
      get: (device) => tagsOf(device).length,
      text: (device) => tagsOf(device).map((way) => way.tag).join(', '),
      cell: servicesCell,
    },
    {
      key: 'vendor',
      label: 'Vendor',
      w: 140,
      on: true,
      filter: true,
      get: (device) => device.vendor || '',
    },
    {
      key: 'mac',
      label: 'MAC address',
      w: 140,
      on: true,
      nofilter: true,
      get: (device) => device.mac || '',
      cell: (device) => mono(device.mac),
    },
    {
      key: 'status',
      label: 'Status',
      w: 92,
      on: true,
      filter: true,
      get: (device) => STATUSES.indexOf(statusOf(device)),
      text: statusOf,
      cell: statusCell,
    },
    {
      key: 'managed',
      label: 'Management',
      w: 124,
      on: true,
      filter: true,
      get: managedOrder,
      text: (device) => (device.managed ? 'Managed' : 'Unmanaged'),
      cell: managedCell,
    },
    {
      key: 'first',
      label: 'First seen',
      w: 120,
      on: true,
      get: (device) => toMs(device.first),
      text: (device) => device.first,
      cell: (device) => ell(ago(device.first), 'muted'),
    },
    {
      key: 'last',
      label: 'Last seen',
      w: 120,
      on: true,
      get: (device) => -toMs(device.last),
      text: (device) => device.last,
      cell: (device) => ell(ago(device.last), 'muted'),
    },
    { key: 'os', label: 'Operating system', w: 170, get: (device) => device.os || '' },
    {
      key: 'ports',
      label: 'Open ports',
      w: 170,
      nofilter: true,
      get: (device) => device.ports.length,
      text: (device) => device.ports.join(', '),
      cell: (device) => (device.ports.length ? mono(device.ports.join(', ')) : muted('None')),
    },
    { key: 'from', label: 'Name from', w: 100, get: nameSource },
    {
      key: 'ttl',
      label: 'TTL',
      w: 64,
      nofilter: true,
      get: (device) => device.ttl ?? '',
    },
    {
      key: 'snmp',
      label: 'SNMP description',
      w: 240,
      nofilter: true,
      get: (device) => device.snmp || '',
    },
  ];

  function emptyText() {
    const data = N.data();
    if (N.problem()) {
      return 'Could not read the network list.';
    }
    if (!data) {
      return '';
    }
    if (!data.lastScan && !data.scan) {
      return 'Nothing found yet. Select Scan now.';
    }
    return data.devices.length ? 'No devices match this filter.' : 'Nothing answered on the ranges.';
  }

  const grid = R.grid({
    el: table,
    store: 'rabbidlab.network',
    key: 'devices',
    cols: COLUMNS,
    sort: { key: 'ip', dir: 1 },
    lead: R.grid.tickColumn('netTick', nameOf),
    tail: { w: 30, cell: moreButton },
    row: (device) => ` data-net-row="${esc(device.id)}"`,
    rowClass: (device) => `${device.online ? '' : 'off'}${picked.has(device.id) ? ' picked' : ''}`,
    empty: emptyText,
    loading: () => !N.data() && !N.problem(),
    redraw: () => N.draw(),
    picked: () => picked.size,
    clear: clearTicks,
  });

  const filterBar = R.filter.bar({
    el: $('net-fbar'),
    store: 'rabbidlab.network',
    key: 'devices',
    grid: () => grid,
    noun: 'devices',
    rows: () => N.devices(),
    redraw: () => N.draw(),
  });

  // --- drawing ---
  function drawTicks() {
    R.grid.ticks(table, 'netTick', picked);
    R.grid.actions($('net-act'), picked.size, 'Select devices first');
    grid.recount();
  }

  function unpick(ids) {
    for (const id of ids) {
      picked.delete(id);
    }
  }

  // gives back the devices the filter lets through
  function draw() {
    filterBar.draw();
    grid.tools($('net-tools'), $('net-rows'));
    unpick([...picked].filter((id) => !N.find(id)));
    const devices = N.devices().filter(filterBar.test());
    if (N.data() || N.problem()) {
      grid.draw(devices);
    } else {
      R.skeleton(table, 'rows', 6);
    }
    drawTicks();
    return devices;
  }

  // --- menus ---
  function openRowMenu(button, device) {
    const changes = [
      { act: 'edit', label: 'Edit…' },
      { act: 'known', label: 'Mark as known', disabled: !device.isNew },
      { act: 'again', label: 'Scan again' },
      '-',
      { act: 'forget', label: 'Remove from list…', danger: true },
    ];
    const run = {
      open: () => N.panel.open(device),
      edit: () => N.panel.edit(device),
      known: () => N.markKnown([device]),
      again: () => N.scanAgain([device]),
      forget: () => N.forget([device]),
    };
    R.actions.open(button, {
      items: [{ act: 'open', label: 'Open' }, ...(N.canScan() ? changes : [])],
      pick: (act) => run[act](),
    });
  }

  function clearTicks() {
    picked.clear();
    drawTicks();
  }

  function openPickedMenu(place, ids) {
    const devices = N.devices().filter((device) => ids.has(device.id));
    const total = String(devices.length);
    const news = devices.filter((device) => device.isNew).length;
    const canScan = N.canScan();

    const items = [{ act: 'export', label: 'Export to CSV' }];
    if (canScan) {
      items.unshift(
        { act: 'edit', label: 'Edit…', disabled: devices.length !== 1 },
        { act: 'known', label: 'Mark as known', hint: news ? String(news) : '', disabled: !news },
        { act: 'again', label: 'Scan again', hint: total },
      );
      items.push('-', { act: 'forget', label: 'Remove from list…', hint: total, danger: true });
    }
    const run = {
      edit: () => N.panel.edit(devices[0]),
      known: () => N.markKnown(devices),
      again: () => N.scanAgain(devices),
      export: () => grid.csv(grid.sorted(devices), 'network-selected'),
      forget: () => N.forget(devices),
    };
    R.actions.open(place, { items, pick: (act) => run[act]() });
  }

  function openTag(value) {
    const [id, tag] = value.split(':');
    const device = N.find(id);
    const way = device && tagsOf(device).find((item) => item.tag === tag);
    if (way) {
      N.words.openWay(device, way);
    }
  }

  table.addEventListener('click', (event) => {
    const isTicked = R.grid.tick(event, table, 'netTick', picked);
    if (isTicked !== null) {
      if (isTicked) {
        drawTicks();
      }
      return;
    }

    const more = event.target.closest('[data-net-more]');
    const tag = event.target.closest('[data-net-way]');
    const row = event.target.closest('[data-net-row]');
    if (more) {
      openRowMenu(more, N.find(more.dataset.netMore));
    } else if (tag) {
      openTag(tag.dataset.netWay);
    } else if (row && !event.target.closest('input, button, a')) {
      N.panel.toggle(row.dataset.netRow);
    }
  });
  $('net-act').addEventListener('click', () => openPickedMenu($('net-act'), picked));
  R.grid.rightClick(table, 'netTick', () => picked, openPickedMenu);

  N.list = {
    draw,
    isFiltered: () => filterBar.any(),
    unpick(ids) {
      unpick(ids);
      drawTicks();
    },
    row: (id) => table.querySelector(`[data-net-row="${CSS.escape(id)}"]`),
    mark() {
      for (const row of table.querySelectorAll('[data-net-row]')) {
        row.classList.toggle('dw-on', panel.shows('network', row.dataset.netRow));
      }
    },
  };
})();
