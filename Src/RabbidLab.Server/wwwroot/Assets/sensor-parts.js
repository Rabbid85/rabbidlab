// The parts of a device on the Sensors page: storage, memory, disks and so on, in four columns
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, count } = R;
  const S = R.sensors;

  const tone = (state) => (state === 'ok' ? '' : state);

  const isUps = (sensor) => sensor.kind === 'snmp' && (sensor.parts || []).some(({ key }) => key === 'battery');

  // the icon of the link it watches, or the one of its kind
  S.picture = (sensor) => {
    const icon = S.linkIcons[sensor.id];
    return icon ? `<img src="${esc(icon)}" alt="">` : svg(isUps(sensor) ? 'power' : S.KINDS[sensor.kind].icon);
  };

  // --- pieces ---
  S.pieces = (percents, state = '') => `
    <span class="sn-pieces ${state}">
      ${percents.map((percent, i) => `<i class="p${i}" data-pct="${percent}"></i>`).join('')}
    </span>`;

  const factRow = ({ name, value, state = '' }) => `
    <div>
      <dt>${esc(name)}</dt>
      <dd class="${state}">${esc(value)}</dd>
    </div>`;

  const factList = (facts, look = '') => `<dl class="sn-facts ${look}">${facts.map(factRow).join('')}</dl>`;

  const strong = (text, state = '') => `<b class="${state}">${esc(text)}</b>`;

  // --- storage ---
  S.storeNote = ({ problem, layout, scrubbed }) => [
    problem,
    layout,
    scrubbed && `scrubbed ${new Date(scrubbed).toLocaleDateString([], { month: 'short', day: 'numeric' })}`,
  ].filter(Boolean).join(', ');

  function storeRow(store) {
    const percent = S.percentOf(store.used, store.size);
    const note = S.storeNote(store);
    const isBroken = store.state !== 'ok';
    return `
      <div class="sn-store ${tone(store.full)}">
        <p>
          <b>${esc(store.name)}</b>
          <span>${esc(S.usedOf(store.used, store.size))}</span>
          <strong>${percent}%</strong>
        </p>
        ${S.pieces([percent], tone(store.full))}
        ${note ? `<small class="${isBroken ? store.state : ''}">${esc(note)}</small>` : ''}
      </div>`;
  }

  // --- memory ---
  S.memoryParts = ({ parts, cache, total }) => {
    const used = cache ? [...parts, { name: 'ZFS cache', size: cache }] : parts;
    const free = total - used.reduce((sum, { size }) => sum + size, 0);
    return { used, free: Math.max(0, free) };
  };

  function memoryBody(memory) {
    const { used, free } = S.memoryParts(memory);
    const meter = S.pieces(used.map(({ size }) => (size / memory.total) * 100), memoryTone(memory));
    if (memory.isPercent) {
      return meter;
    }
    const row = (name, size, look) => `<li><i class="${look}"></i><span>${esc(name)}</span><b>${S.size(size)}</b></li>`;
    return `
      ${meter}
      <ul class="sn-split">
        ${used.map(({ name, size }, i) => row(name, size, `p${i}`)).join('')}
        ${row('Free', free, 'free')}
      </ul>`;
  }

  const memoryTone = (memory) => (S.memoryPercent(memory) >= S.TOO_MUCH_MEMORY ? 'warn' : '');

  // --- disks ---
  const HOT_DISK = 50;

  // Drive 1 and nvme0n1 are too wide for a bay
  const bayName = (name) => name.replace(/^(drive|disk) /i, '').replace(/^(nvme\d+)n\d+$/, '$1');

  function diskTone({ state, celsius }) {
    if (state !== 'ok') {
      return state;
    }
    return celsius >= HOT_DISK ? 'warn' : '';
  }

  function bay(disk) {
    const isBad = disk.state === 'bad';
    const heat = disk.celsius ? `${Math.round(disk.celsius)}°` : 'OK';
    const about = [
      disk.size && S.driveSize(disk.size),
      disk.model,
      isBad ? disk.problem || 'failed' : disk.celsius && `${Math.round(disk.celsius)} °C`,
    ].filter(Boolean).join(', ');
    return `
      <span class="sn-bay ${diskTone(disk)}" data-tip="${esc(`Disk ${bayName(disk.name)}${about ? `: ${about}` : ''}`)}">
        <small>${esc(bayName(disk.name))}</small>
        <b>${isBad ? svg('x') : heat}</b>
      </span>`;
  }

  function disksSide(disks) {
    const failed = disks.filter(({ state }) => state === 'bad').length;
    return failed ? strong(`${failed} failed`, 'bad') : `${disks.length} healthy`;
  }

  // --- hardware ---
  S.hardwareFacts = ({ watts, inlet, fans, supplies }) => [
    watts && { name: 'Power', value: `${Math.round(watts)} W` },
    inlet && { name: 'Inlet', value: `${Math.round(inlet)} °C` },
    fans && { name: 'Fans', value: `${fans.ok} of ${fans.all}`, state: tone(fans.state) },
    supplies && { name: 'Power supplies', value: `${supplies.ok} of ${supplies.all}`, state: tone(supplies.state) },
  ].filter(Boolean);

  // --- VMs and apps ---
  function runningBody(items, all) {
    const row = ({ name, on, memory }) => `
      <li class="${on ? '' : 'off'}">
        <span>${esc(name)}</span>
        <b>${on ? memory && S.size(memory) || '' : 'Off'}</b>
      </li>`;
    const more = all.all - items.length;
    return `
      <ul class="sn-runs">
        ${items.map(row).join('')}
        ${more > 0 ? `<li class="off"><span>and ${more} more</span></li>` : ''}
      </ul>`;
  }

  const runningSide = (items) => (items.some(({ on, memory }) => on && memory) ? 'Memory' : '');

  // --- traffic and response ---
  S.megabits = (bits) => {
    const megabits = bits / 1e6;
    return `${megabits < 10 ? Math.round(megabits * 10) / 10 : Math.round(megabits)} Mbps`;
  };

  // its page answers in milliseconds, a sign-in takes seconds and says nothing
  const timed = ({ sensors }) => sensors.find(S.isTimed);

  const responseBody = ({ recent, up7 }) => `
    ${S.plainLine(recent.map((ms) => (ms < 0 ? null : ms)))}
    ${up7 === null ? '' : factList([{ name: 'Uptime (7 days)', value: S.percent(up7) }], 'one')}`;

  // --- what other checks said, one line each ---
  function reportLines({ sensors }) {
    return sensors.filter((sensor) => !sensor.reading && !S.isTimed(sensor)).flatMap((sensor) => {
      if (sensor.parts?.length) {
        return sensor.parts.map(({ name, now, state }) => ({ name, value: now, state: tone(state) }));
      }
      return [{ name: S.checkName(sensor), value: S.reading(sensor) }];
    });
  }

  // --- every part. column is where it is when nobody moved it ---
  const PARTS = [
    {
      key: 'stores',
      column: 0,
      name: ({ reading }) => reading.storesName || 'Storage',
      has: ({ reading }) => reading.stores.length,
      body: ({ reading }) => reading.stores.map(storeRow).join(''),
    },
    {
      key: 'internet',
      column: 0,
      name: () => 'Internet',
      has: ({ reading }) => reading.internet,
      body: ({ reading: { internet } }) => factList([
        { name: 'Download', value: S.megabits(internet.down) },
        { name: 'Upload', value: S.megabits(internet.up) },
      ]),
    },
    {
      key: 'memory',
      column: 1,
      name: () => 'Memory',
      has: ({ reading }) => reading.memory,
      side: ({ reading: { memory } }) => strong(`${S.memoryPercent(memory)}%`, memoryTone(memory)),
      body: ({ reading }) => memoryBody(reading.memory),
    },
    {
      key: 'cpu',
      column: 1,
      name: () => 'CPU',
      has: ({ reading }) => (reading.cpu ?? null) !== null,
      side: ({ reading }) => strong(`${Math.round(reading.cpu)}%`),
      body: ({ source }) => S.plainLine(source.series.cpu || []),
    },
    {
      key: 'disks',
      column: 2,
      name: () => 'Disks',
      has: ({ reading }) => reading.disks.length,
      side: ({ reading }) => disksSide(reading.disks),
      body: ({ reading }) => `<div class="sn-bays">${reading.disks.map(bay).join('')}</div>`,
    },
    {
      key: 'hardware',
      column: 2,
      name: () => 'Hardware',
      has: ({ reading }) => reading.hardware && S.hardwareFacts(reading.hardware).length,
      body: ({ reading }) => factList(S.hardwareFacts(reading.hardware)),
    },
    {
      key: 'facts',
      column: 3,
      name: ({ reading }) => reading.factsName,
      has: ({ reading }) => reading.facts.length,
      body: ({ reading }) => factList(reading.facts, 'one'),
    },
    {
      key: 'vms',
      column: 3,
      // a vCenter has the VMs of every host, they are on the hosts already
      isExtra: ({ reading }) => reading.facts.length > 0,
      name: () => 'Virtual machines',
      has: ({ reading }) => reading.vms.length,
      title: ({ reading }) => `VMs, ${reading.vmCount.on} running`,
      side: ({ reading }) => runningSide(reading.vms),
      body: ({ reading }) => runningBody(reading.vms, reading.vmCount),
    },
    {
      key: 'apps',
      column: 3,
      name: () => 'Apps',
      has: ({ reading }) => reading.apps.length,
      title: ({ reading }) => `Apps, ${reading.appCount.on} running`,
      side: ({ reading }) => runningSide(reading.apps),
      body: ({ reading }) => runningBody(reading.apps, reading.appCount),
    },
    {
      key: 'reports',
      column: 3,
      name: () => 'What it reports',
      has: (device) => reportLines(device).length,
      body: (device) => factList(reportLines(device), 'one'),
    },
    {
      key: 'response',
      column: 0,
      isExtra: ({ hasReading }) => hasReading,
      name: () => 'Response',
      has: timed,
      side: (device) => {
        const { ms } = timed(device);
        return ms === null || device.status === 'paused' ? '' : strong(S.milliseconds(ms));
      },
      body: (device) => responseBody(timed(device)),
    },
  ];
  S.PARTS = PARTS;

  const findPart = (key) => PARTS.find((part) => part.key === key);

  // four columns with the parts it has, and what is off
  S.layoutOf = (device) => {
    const mine = PARTS.filter(({ has: hasPart }) => hasPart(device));
    const columns = [[], [], [], []];
    const off = [];
    const placed = new Set();

    const saved = device.head.shows;
    saved?.forEach((keys, i) => {
      for (const part of keys.map(findPart)) {
        if (mine.includes(part) && !placed.has(part)) {
          (columns[i] || off).push(part);
          placed.add(part);
        }
      }
    });

    // a part it didn't have when they saved goes to its usual place
    for (const part of mine.filter((other) => !placed.has(other))) {
      (part.isExtra?.(device) ? off : columns[part.column]).push(part);
    }
    // no holes in the usual one, theirs stays how they made it
    const inOrder = saved ? columns : columns.toSorted((a, b) => Number(!a.length) - Number(!b.length));
    return { columns: inOrder, off };
  };

  S.partBody = (part, device) => `
    <h3>
      <span>${esc(part.title?.(device) || part.name(device))}</span>
      <em>${part.side?.(device) || ''}</em>
    </h3>
    ${part.body(device)}`;

  // --- the device ---
  const partBox = (part, device) => `
    <section class="sn-part" data-open="${esc(device.id)}" data-tab="${part.key}" role="button" tabindex="0">
      ${S.partBody(part, device)}
    </section>`;

  // nothing on the left means it would look broken there
  function trimmed(columns) {
    const first = columns.findIndex((parts) => parts.length);
    const last = columns.findLastIndex((parts) => parts.length);
    return first < 0 ? [] : columns.slice(first, last + 1);
  }

  const buildOf = (text) => (text || '').replace(/ build-\d+$/, '');

  S.numbersFrom = (device) => (S.isStale(device) ? `Numbers from ${S.clock(device.source.readAt)}` : '');

  const upLine = ({ reading }) => (reading.up ? `Up ${S.upFor(reading.up)}` : '');

  function signInButton(device) {
    const found = has('sensors.edit') && S.signInFor(device);
    return found
      ? `<button type="button" class="link" data-signin="${esc(device.id)}">Sign in for ${found.shows}</button>`
      : '';
  }

  function who(device) {
    const { reading, head } = device;
    const lines = [
      buildOf(reading.os),
      reading.model,
      S.address(head),
      S.numbersFrom(device) || upLine(device),
    ].filter(Boolean);
    const problems = S.problems(device).map(({ tone: look, text }) => `<p class="${look}">${esc(text)}</p>`);
    const quiet = ['paused', 'wait', 'new'].includes(device.status) ? `<p>${esc(S.reading(head))}</p>` : '';
    return `
      <header class="sn-who">
        <span class="sn-logo">${S.picture(device.sensors.find(({ id }) => S.linkIcons[id]) || device.source || head)}</span>
        <h2><button type="button" data-open="${esc(device.id)}">${esc(device.name)}</button></h2>
        ${lines.map((line) => `<p>${esc(line)}</p>`).join('')}
        ${quiet}
        ${problems.join('')}
        ${signInButton(device)}
        ${has('sensors.edit') ? `<button type="button" class="link sn-edit" data-edit="${esc(device.id)}">Edit</button>` : ''}
      </header>`;
  }

  S.deviceView = (device) => {
    const columns = trimmed(S.layoutOf(device).columns);
    const drag = has('sensors.edit') ? ` draggable="true" data-drag="${esc(device.id)}"` : '';
    return `
      <article class="sn-dev s-${device.status}${S.isStale(device) ? ' old' : ''}"${drag}>
        ${who(device)}
        <div class="sn-parts">
          ${columns.map((parts) => `<div>${parts.map((part) => partBox(part, device)).join('')}</div>`).join('')}
        </div>
      </article>`;
  };

  S.upFor = (seconds) => {
    const hours = seconds / 3600;
    if (hours < 1) {
      return count(Math.max(1, Math.round(seconds / 60)), 'minute');
    }
    return hours < 36 ? count(Math.round(hours), 'hour') : count(Math.floor(hours / 24), 'day');
  };
})();
