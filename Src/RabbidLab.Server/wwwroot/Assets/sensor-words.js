// Sensors in words, and what the page knows about them. The other sensor scripts all use R.sensors
(() => {
  const R = window.RabbidLab;
  const { count } = R;

  const S = {
    all: [],
    groups: [],
    types: [],
    startType: '',
    limits: { cert: 21, space: 10 },
    lastCheck: null,
    linkIcons: {},
    // the last answer as it came, null when it couldn't be read
    answer: null,
  };
  R.sensors = S;

  S.KINDS = {
    ping: { name: 'Ping', icon: 'activity', group: 'answer', about: 'Responds to ping.' },
    port: { name: 'Port', icon: 'plug', group: 'answer', about: 'A TCP port is open.' },
    web: { name: 'Web page', icon: 'globe', group: 'answer', about: 'The page responds with the expected content.' },
    dns: { name: 'DNS lookup', icon: 'search', group: 'answer', about: 'A name resolves to the expected address.' },
    cert: { name: 'Certificate', icon: 'lock', group: 'answer', about: 'Days until a certificate expires.' },
    hw: {
      name: 'Server hardware',
      icon: 'server',
      group: 'health',
      about: 'iDRAC, iLO or Supermicro: disks, fans, power supplies, temperature and power use.',
      signsIn: true,
    },
    nas: {
      name: 'Storage',
      icon: 'disk',
      group: 'health',
      about: 'TrueNAS or Synology: pools or volumes, disks, memory, CPU, VMs and apps.',
      signsIn: true,
    },
    vmware: {
      name: 'VMware',
      icon: 'monitor',
      group: 'health',
      about: 'ESXi or vCenter: VMs, datastores, memory, CPU and triggered alarms. A vCenter also covers its hosts.',
      signsIn: true,
    },
    unifi: {
      name: 'UniFi',
      icon: 'router',
      group: 'health',
      about: 'A UniFi console: clients, internet traffic, access points, switches, memory and CPU.',
      signsIn: true,
    },
    snmp: {
      name: 'SNMP',
      icon: 'org',
      group: 'health',
      about: 'Switches, UPS units and printers: one value you select, such as a UPS battery or a switch port.',
      signsIn: true,
    },
    svc: {
      name: 'Windows service',
      icon: 'gear',
      group: 'seat',
      about: 'A Windows service is running, checked by the client on that computer.',
    },
    disk: {
      name: 'Disk space',
      icon: 'disk',
      group: 'seat',
      about: 'Free space on a drive of a computer in Devices, checked by its client.',
    },
  };

  S.STATUSES = {
    up: { name: 'Up', icon: 'check' },
    warn: { name: 'Warning', icon: 'alert' },
    down: { name: 'Down', icon: 'x' },
    paused: { name: 'Paused', icon: 'pause' },
    wait: { name: 'Unreachable', icon: 'clock' },
    new: { name: 'Pending', icon: 'clock' },
  };

  S.NO_GROUP = 'No group';

  S.find = (id) => S.all.find((sensor) => sensor.id === id);
  S.findType = (id) => S.types.find((type) => type.id === id);
  S.kindName = (sensor) => S.KINDS[sensor.kind].name;
  S.statusName = (sensor) => S.STATUSES[sensor.status].name;
  S.answers = (sensor) => ['up', 'warn'].includes(sensor.status);
  // the rest have no reply time worth showing
  S.isTimed = (sensor) => ['ping', 'port', 'web', 'dns'].includes(sensor.kind);
  S.isOnComputer = (kind) => kind === 'svc' || kind === 'disk';

  // --- times ---
  const UNITS = [
    { below: 90, seconds: 1, name: 'second', short: 's' },
    { below: 5400, seconds: 60, name: 'minute', short: 'min' },
    { below: 129600, seconds: 3600, name: 'hour', short: 'h' },
    { below: Infinity, seconds: 86400, name: 'day', short: 'd' },
  ];

  function elapsed(time, least) {
    const seconds = Math.max(least, (Date.now() - R.toMs(time)) / 1000);
    const unit = UNITS.find(({ below }) => seconds < below);
    return { number: Math.round(seconds / unit.seconds), unit };
  }

  S.shortSince = (time) => {
    const { number, unit } = elapsed(time, 0);
    return `${number} ${unit.short}`;
  };

  S.longSince = (time) => {
    const { number, unit } = elapsed(time, 1);
    return count(number, unit.name);
  };

  S.clock = (at) => {
    const date = new Date(at);
    const time = date.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
    const isToday = R.daysFromToday(date) === 0;
    return isToday ? time : `${date.toLocaleDateString([], { weekday: 'short' })} ${time}`;
  };

  // --- what it checks ---
  S.checkName = (sensor) => (sensor.kind === 'port' ? `Port ${sensor.port}` : S.kindName(sensor));

  S.address = ({ kind, target, port, server }) => {
    if (kind === 'web') {
      return target.replace(/^https?:\/\//i, '').replace(/\/$/, '');
    }
    if (kind === 'cert' && port && port !== 443) {
      return `${target}:${port}`;
    }
    return kind === 'dns' && server ? `${target} on ${server}` : target;
  };

  // --- what it said ---
  S.milliseconds = (number) => (number === 0 ? 'under 1 ms' : `${number} ms`);

  S.percent = (number) => {
    if (number === null) {
      return '';
    }
    return number === 100 ? '100%' : `${number.toFixed(number > 99.9 ? 2 : 1)}%`;
  };

  S.daysLeft = (note) => {
    const days = /(\d+) day/.exec(note || '');
    return days ? `${days[1]} days left` : note || '';
  };

  // several pools or drives in one line, the last one counts
  S.freeSpace = (text) => {
    const free = [...(text || '').matchAll(/(\d+) % free/g)].pop();
    return free ? Number(free[1]) : null;
  };

  function timedReading(sensor) {
    const parts = [
      sensor.ms === null ? '' : S.milliseconds(sensor.ms),
      sensor.up7 === null ? '' : `${S.percent(sensor.up7)} over 7 days`,
    ];
    return parts.filter(Boolean).join(' · ') || 'Up';
  }

  S.reading = (sensor) => {
    switch (sensor.status) {
      case 'down':
        return `${sensor.note || 'No response'}${sensor.since ? ` for ${S.longSince(sensor.since)}` : ''}`;
      case 'wait':
        return `Depends on ${sensor.waits}, which is down`;
      case 'paused':
        return sensor.pausedUntil ? `Paused until ${S.clock(sensor.pausedUntil)}` : 'Paused until resumed';
      case 'new':
        return 'Not checked yet';
      default:
    }

    if (S.isTimed(sensor) && sensor.status === 'up' && !sensor.invert) {
      return timedReading(sensor);
    }
    return sensor.note || S.statusName(sensor);
  };

  // everything that depends on it, also through others
  S.dependents = (id) => {
    const found = [];
    const waiting = [id];
    while (waiting.length) {
      const parent = waiting.shift();
      for (const sensor of S.all) {
        if (sensor.dependsOn === parent && sensor.id !== id && !found.includes(sensor)) {
          found.push(sensor);
          waiting.push(sensor.id);
        }
      }
    }
    return found;
  };
})();
