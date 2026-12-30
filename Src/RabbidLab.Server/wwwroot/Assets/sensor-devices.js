// The devices behind the sensors. A server, its web page and its iDRAC are one, the server says which belong together
(() => {
  const R = window.RabbidLab;
  const S = R.sensors;

  // --- how many bytes ---
  const UNITS = [
    [2 ** 40, 'TB'],
    [2 ** 30, 'GB'],
    [2 ** 20, 'MB'],
    [1, 'B'],
  ];

  const unitFor = (bytes) => UNITS.find(([size]) => bytes >= size) || UNITS.at(-1);
  // 1.8 but 192, nobody needs 192.0
  const short = (number) => (number < 100 ? Math.round(number * 10) / 10 : Math.round(number)).toLocaleString();

  S.size = (bytes) => {
    const [size, unit] = unitFor(bytes);
    return `${short(bytes / size)} ${unit}`;
  };

  // a 16 TB drive is sold as 16 TB, not 14.6
  S.driveSize = (bytes) => (bytes < 1e12 ? `${short(bytes / 1e9)} GB` : `${short(bytes / 1e12)} TB`);

  S.usedOf = (used, total) => {
    const [size, unit] = unitFor(total);
    return `${short(used / size)} of ${short(total / size)} ${unit}`;
  };

  S.percentOf = (used, total) => (total ? Math.round((used / total) * 100) : 0);

  // --- one device ---
  const EMPTY = {
    stores: [],
    disks: [],
    vms: [],
    apps: [],
    facts: [],
    snapshots: [],
    replication: [],
    hosts: [],
  };

  // the server knows its own disks better than its iDRAC does
  function mergeReadings(sensors, readingOf) {
    const inOrder = [
      ...sensors.filter(({ kind }) => kind !== 'hw'),
      ...sensors.filter(({ kind }) => kind === 'hw'),
    ];
    const merged = { ...EMPTY };
    for (const reading of inOrder.map(readingOf).filter(Boolean)) {
      for (const [key, value] of Object.entries(reading)) {
        const isMissing = (merged[key] ?? null) === null || merged[key].length === 0;
        if (isMissing && value !== null) {
          merged[key] = value;
        }
      }
    }
    return merged;
  }

  const WORST_FIRST = ['down', 'warn', 'wait', 'new', 'up', 'paused'];

  // any sensors together, Edit shows what it would be before it is saved
  S.makeDevice = (head, sensors, readingOf = ({ reading }) => reading) => {
    const statuses = sensors.map(({ status }) => status);
    const withReading = sensors.filter(readingOf);
    return {
      id: head.id,
      head,
      sensors,
      name: head.name,
      group: head.group || '',
      status: WORST_FIRST.find((status) => statuses.includes(status)),
      reading: mergeReadings(sensors, readingOf),
      hasReading: withReading.length > 0,
      // the server's own numbers, not the iDRAC's
      source: withReading.find(({ kind }) => kind !== 'hw') || withReading[0],
    };
  };

  // what the server calls its kind, for Same for every
  S.deviceKind = ({ head, sensors, hasReading }) => {
    const kinds = sensors.map(({ kind }) => kind);
    const reader = ['nas', 'vmware', 'unifi'].find((kind) => kinds.includes(kind));
    if (reader) {
      return reader;
    }
    if (hasReading && !kinds.includes('hw') && head.kind !== 'disk') {
      // a vCenter told us about this one
      return 'vmware';
    }
    return kinds.includes('hw') ? 'hw' : head.kind;
  };

  // readingOf is for the window, which has all of it and not just the biggest
  S.deviceOf = (sensor, readingOf = ({ reading }) => reading) => {
    const head = S.find(sensor.device);
    const others = S.all.filter(({ id, device }) => device === head.id && id !== head.id);
    return S.makeDevice(head, [head, ...others], readingOf);
  };

  S.devices = () => S.all.filter(({ id, device }) => id === device).map((head) => S.deviceOf(head));

  // it did answer, so down means that something in it is broken
  S.didAnswer = (sensor) => Boolean(sensor.reading) && sensor.readAt === sensor.checked;

  const LONG_AGO = 15 * 60000;
  const READERS = ['nas', 'vmware', 'unifi', 'hw', 'disk'];

  // the numbers on the page are from before
  S.isStale = ({ source }) => {
    if (!source) {
      return false;
    }
    if (READERS.includes(source.kind)) {
      return ['paused', 'wait'].includes(source.status) || (source.status === 'down' && !S.didAnswer(source));
    }
    // these came from its vCenter, that has times of its own
    return Date.now() - R.toMs(source.readAt) > LONG_AGO;
  };

  // --- what's wrong with it, in words ---
  const ONE_STORE = { Pools: 'Pool', Volumes: 'Volume', Datastores: 'Datastore', Drives: 'Drive' };
  S.TOO_MUCH_MEMORY = 90;

  S.memoryPercent = ({ parts, total }) => S.percentOf(parts.reduce((sum, { size }) => sum + size, 0), total);

  const storeWord = ({ storesName }) => ONE_STORE[storesName] || 'Storage';
  const countWords = (name, { ok, all }) => [`${name}: ${ok} of ${all} OK.`];

  // by the part of the check that found it
  const WORDS = {
    pools: (reading) => reading.stores.filter(({ state }) => state !== 'ok')
      .map(({ name, problem }) => `${storeWord(reading)} ${name}: ${(problem || 'needs attention').toLowerCase()}.`),
    space: (reading) => reading.stores.filter(({ full }) => full !== 'ok')
      .map(({ name, used, size }) => `${storeWord(reading)} ${name} is ${S.percentOf(used, size)}% full.`),
    disks: ({ disks }) => disks.filter(({ state }) => state !== 'ok')
      .map(({ name, state }) => `Disk ${name.replace(/^(disk|drive) /i, '')} ${state === 'bad' ? 'failed' : 'is about to fail'}.`),
    memory: ({ memory }) => (memory ? [`Memory is ${S.memoryPercent(memory)}% used.`] : []),
    fans: ({ hardware }) => (hardware?.fans ? countWords('Fans', hardware.fans) : []),
    power: ({ hardware }) => (hardware?.supplies ? countWords('Power supplies', hardware.supplies) : []),
  };

  function partProblems(sensor, { key, name, now, state }) {
    const words = sensor.reading ? WORDS[key]?.({ ...EMPTY, ...sensor.reading }) : [];
    const texts = words?.length ? words : [`${name}: ${now}.`];
    return texts.map((text) => ({ tone: state, text }));
  }

  function sensorProblems(sensor, isAlone) {
    const tone = sensor.status === 'down' ? 'bad' : 'warn';
    // a drive on a computer has no parts, only how full it is
    const parts = sensor.kind === 'disk' ? [{ key: 'space', state: tone }] : sensor.parts || [];
    const broken = parts.filter(({ state }) => state !== 'ok');
    // the overall health says the same thing as the part that is broken
    const telling = broken.length > 1 ? broken.filter(({ key }) => key !== 'health') : broken;
    const isSilent = sensor.reading && !S.didAnswer(sensor);
    if (telling.length && !isSilent && sensor.reading) {
      return telling.flatMap((part) => partProblems(sensor, part));
    }
    const who = isAlone ? '' : `${S.checkName(sensor)}: `;
    return [{ tone, text: `${who}${S.reading(sensor)}.` }];
  }

  S.problems = ({ sensors }) => {
    const troubled = sensors.filter(({ status }) => status === 'down' || status === 'warn');
    return troubled.flatMap((sensor) => sensorProblems(sensor, sensors.length === 1));
  };

  // --- signing in to a device we only see the page of ---
  const SIGN_INS = [
    [/truenas|freenas/i, { kind: 'nas', product: 'truenas' }, 'pools, disks and memory'],
    [/synology|diskstation|\bdsm\b/i, { kind: 'nas', product: 'synology' }, 'volumes, disks and memory'],
    [/esxi?|vcenter|vsphere|vmware/i, { kind: 'vmware' }, 'VMs, datastores and memory'],
    [/idrac|\bilo\b|ipmi|\bbmc\b/i, { kind: 'hw' }, 'disks, power and fans'],
    [/unifi|\budm\b|\bucg\b|ubiquiti/i, { kind: 'unifi' }, 'clients, traffic and memory'],
  ];

  S.signInFor = ({ sensors, head, hasReading }) => {
    if (hasReading || sensors.some(({ kind }) => S.KINDS[kind].signsIn)) {
      return null;
    }
    const found = SIGN_INS.find(([pattern]) => pattern.test(`${head.name} ${head.target}`));
    return found ? { ...found[1], shows: found[2] } : null;
  };

  // with the port when it is not the usual one
  S.hostOf = ({ kind, target }) => (kind === 'web' ? new URL(target).host : target);
})();
