// The lists in the window of a device: every pool, disk, VM and so on, one table each
(() => {
  const R = window.RabbidLab;
  const { esc, when } = R;
  const S = R.sensors;

  const tone = (state) => (state === 'ok' ? '' : state);
  const percent = (number) => `${Math.round(number)}%`;

  // --- the table ---
  // text and tone get the row. A column nobody has something in is left out, a short one never wraps
  S.windowTable = (columns, rows, look = '') => {
    const shown = columns.filter(({ text }) => rows.some((row) => text(row)));
    const cell = (row) => ({ text, tone: toneOf, isNumber, isShort }) => `
      <td class="${isNumber ? 'num' : ''} ${isShort ? 'short' : ''} ${toneOf?.(row) || ''}">${esc(text(row) || '-')}</td>`;
    return `
      <table class="sv-table ${look}">
        <thead>
          <tr>${shown.map(({ name, isNumber }) => `<th class="${isNumber ? 'num' : ''}">${esc(name)}</th>`).join('')}</tr>
        </thead>
        <tbody>
          ${rows.map((row) => `<tr>${shown.map(cell(row)).join('')}</tr>`).join('')}
        </tbody>
      </table>`;
  };

  const VALUES = [
    { name: 'Reading', text: ({ name }) => name },
    { name: 'Value', text: ({ value }) => value, tone: ({ state }) => state },
  ];
  S.valueTable = (rows, look = 'values') => S.windowTable(VALUES, rows, look);

  // --- how many rows are wrong, for the number at the left ---
  function troubleIn(rows, stateOf = ({ state }) => state) {
    const states = rows.map(stateOf).filter((state) => state !== 'ok');
    if (!states.length) {
      return null;
    }
    return { text: String(states.length), tone: states.includes('bad') ? 'bad' : 'warn' };
  }

  // --- storage and disks ---
  const oneOf = (storesName) => storesName.replace(/s$/, '');
  const worst = ({ state, full }) => (state === 'ok' ? full : state);

  const storeState = ({ state, problem }) => problem || (state === 'ok' ? 'OK' : 'Needs attention');

  const storeColumns = (storesName) => [
    { name: oneOf(storesName), text: ({ name }) => name },
    { name: 'State', text: storeState, tone: ({ state }) => tone(state) },
    { name: 'Layout', text: ({ layout }) => layout },
    { name: 'Used', text: ({ used }) => S.size(used), isNumber: true },
    { name: 'Free', text: ({ used, size }) => S.size(Math.max(0, size - used)), isNumber: true },
    { name: 'Size', text: ({ size }) => S.size(size), isNumber: true },
    { name: 'Full', text: ({ used, size }) => `${S.percentOf(used, size)}%`, tone: ({ full }) => tone(full), isNumber: true },
    { name: 'Last scrub', text: ({ scrubbed }) => scrubbed && new Date(scrubbed).toLocaleDateString(), isShort: true },
  ];

  const DISK_STATES = { ok: 'Healthy', warn: 'About to fail', bad: 'Failed' };

  const diskColumns = (storesName) => [
    { name: 'Disk', text: ({ name }) => name },
    { name: 'State', text: ({ state, problem }) => problem || DISK_STATES[state], tone: ({ state }) => tone(state) },
    { name: 'Temperature', text: ({ celsius }) => celsius && `${Math.round(celsius)} °C`, isNumber: true },
    { name: 'Size', text: ({ size }) => size && S.driveSize(size), isNumber: true },
    { name: 'Model', text: ({ model }) => model },
    { name: 'Serial number', text: ({ serial }) => serial },
    { name: storesName ? oneOf(storesName) : 'Pool', text: ({ store }) => store },
  ];

  // --- memory and CPU ---
  function memoryPane({ memory }) {
    const { used, free } = S.memoryParts(memory);
    const look = S.memoryPercent(memory) >= S.TOO_MUCH_MEMORY ? 'warn' : '';
    const meter = S.pieces(used.map(({ size }) => (size / memory.total) * 100), look);
    const share = (size) => percent((size / memory.total) * 100);
    const rows = memory.isPercent
      ? [{ name: 'In use', value: `${S.memoryPercent(memory)}%` }, { name: 'Free', value: share(free) }]
      : null;
    const columns = [
      { name: 'Used by', text: ({ name }) => name },
      { name: 'Size', text: ({ size }) => S.size(size), isNumber: true },
      { name: 'Share', text: ({ size }) => share(size), isNumber: true },
    ];
    const all = [...used, { name: 'Free', size: free }, { name: 'Total', size: memory.total }];
    return `
      <div class="sv-meter">${meter}</div>
      ${rows ? S.valueTable(rows) : S.windowTable(columns, all)}`;
  }

  function memoryTrouble({ memory }) {
    const used = S.memoryPercent(memory);
    return used >= S.TOO_MUCH_MEMORY ? { text: `${used}%`, tone: 'warn' } : null;
  }

  function cpuPane({ cpu, cores }, { source }) {
    const past = source.series.cpu || [];
    const rows = [
      { name: 'Now', value: percent(cpu) },
      past.length > 1 && { name: 'Highest in the last hour', value: percent(Math.max(...past)) },
      past.length > 1 && { name: 'Average in the last hour', value: percent(past.reduce((sum, now) => sum + now, 0) / past.length) },
      cores && { name: 'Cores', value: String(cores) },
    ];
    return `
      ${past.length > 1 ? `<div class="sv-line">${S.plainLine(past)}</div>` : ''}
      ${S.valueTable(rows.filter(Boolean))}`;
  }

  // --- VMs and apps ---
  const RUNNING = [
    { name: 'Name', text: ({ name }) => name },
    { name: 'State', text: ({ on }) => (on ? 'Running' : 'Off'), tone: ({ on }) => (on ? '' : 'off') },
    { name: 'CPU', text: ({ on, cpu }) => on && (cpu ?? null) !== null && percent(cpu), isNumber: true },
    { name: 'Memory', text: ({ memory }) => memory && S.size(memory), isNumber: true },
  ];
  const byMemory = (a, b) => b.on - a.on || (b.memory || 0) - (a.memory || 0) || a.name.localeCompare(b.name);
  const runningTable = (items) => S.windowTable(RUNNING, items.toSorted(byMemory));

  // --- tasks and hosts ---
  const TASKS = [
    { name: 'Task', text: ({ name }) => name },
    { name: 'To', text: ({ to }) => to },
    { name: 'Last run', text: ({ last }) => last && when(last), isShort: true },
    { name: 'Result', text: ({ result, state }) => result || (state === 'ok' ? 'OK' : 'Failed'), tone: ({ state }) => tone(state) },
    { name: 'Kept for', text: ({ kept }) => kept, isShort: true },
  ];

  const HOSTS = [
    { name: 'Host', text: ({ name }) => name },
    { name: 'System', text: ({ reading }) => (reading.os || '').replace(/ build-\d+$/, '') },
    { name: 'Model', text: ({ reading }) => reading.model },
    { name: 'CPU', text: ({ reading: { cpu } }) => (cpu ?? null) !== null && percent(cpu), isNumber: true },
    { name: 'Memory', text: ({ reading: { memory } }) => memory && `${S.memoryPercent(memory)}%`, isNumber: true },
    { name: 'Up', text: ({ reading: { up } }) => up && S.upFor(up), isNumber: true },
  ];

  // --- every list, in the order they are down the left ---
  const LISTS = [
    {
      key: 'stores',
      name: ({ storesName }) => storesName,
      rows: ({ stores }) => stores,
      trouble: ({ stores }) => troubleIn(stores, worst),
      html: ({ storesName, stores }) => S.windowTable(storeColumns(storesName), stores),
    },
    {
      key: 'disks',
      name: () => 'Disks',
      rows: ({ disks }) => disks,
      trouble: ({ disks }) => troubleIn(disks),
      html: ({ storesName, disks }) => S.windowTable(diskColumns(storesName), disks),
    },
    {
      key: 'memory',
      name: () => 'Memory',
      rows: ({ memory }) => (memory ? memory.parts : []),
      trouble: memoryTrouble,
      html: memoryPane,
    },
    {
      key: 'cpu',
      name: () => 'CPU',
      rows: ({ cpu }) => ((cpu ?? null) === null ? [] : [cpu]),
      html: cpuPane,
    },
    {
      key: 'vms',
      name: () => 'Virtual machines',
      rows: ({ vms }) => vms,
      html: ({ vms }) => runningTable(vms),
    },
    {
      key: 'apps',
      name: () => 'Apps',
      rows: ({ apps }) => apps,
      html: ({ apps }) => runningTable(apps),
    },
    {
      key: 'internet',
      name: () => 'Internet',
      rows: ({ internet }) => (internet ? [internet] : []),
      html: ({ internet }) => S.valueTable([
        { name: 'Download', value: S.megabits(internet.down) },
        { name: 'Upload', value: S.megabits(internet.up) },
      ]),
    },
    {
      key: 'facts',
      name: ({ factsName }) => factsName,
      rows: ({ facts }) => facts,
      html: ({ facts }) => S.valueTable(facts),
    },
    {
      key: 'hardware',
      name: () => 'Hardware',
      rows: ({ hardware }) => (hardware ? S.hardwareFacts(hardware) : []),
      trouble: ({ hardware: { fans, supplies } }) => troubleIn([fans, supplies].filter(Boolean)),
      html: ({ hardware }) => S.valueTable(S.hardwareFacts(hardware)),
    },
    {
      key: 'snapshots',
      name: () => 'Snapshots',
      rows: ({ snapshots }) => snapshots,
      trouble: ({ snapshots }) => troubleIn(snapshots),
      html: ({ snapshots }) => S.windowTable(TASKS, snapshots),
    },
    {
      key: 'replication',
      name: () => 'Replication',
      rows: ({ replication }) => replication,
      trouble: ({ replication }) => troubleIn(replication),
      html: ({ replication }) => S.windowTable(TASKS, replication),
    },
    {
      key: 'hosts',
      name: () => 'Hosts',
      rows: ({ hosts }) => hosts,
      html: ({ hosts }) => S.windowTable(HOSTS, hosts),
    },
  ];

  S.windowLists = (device) => {
    const { reading } = device;
    return LISTS.filter(({ rows }) => rows(reading).length).map(({ key, name, trouble, html }) => ({
      key,
      name: name(reading),
      trouble: trouble?.(reading),
      side: esc(S.numbersFrom(device)),
      html: () => html(reading, device),
    }));
  };
})();
