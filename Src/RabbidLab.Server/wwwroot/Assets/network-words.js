// Network: what a device is called, and how to get into it
(() => {
  const R = window.RabbidLab;
  const { esc, toast, count, toMs } = R;
  const N = R.network;

  const MINUTE = 60;
  const HOUR = 3600;
  const DAY = 86400;

  // [name, icon], each has its color in network.css
  const KINDS = {
    router: ['Router', 'router'],
    switch: ['Switch', 'switch'],
    ap: ['Access point', 'wifi'],
    server: ['Server', 'server'],
    pc: ['PC', 'laptop'],
    printer: ['Printer', 'printer'],
    camera: ['Camera', 'camera'],
    phone: ['Phone or tablet', 'phone'],
    nas: ['NAS', 'disk'],
    iot: ['Smart device', 'chip'],
    unknown: ['Unknown', 'unknown'],
  };

  const SERVICES = {
    21: 'FTP',
    22: 'SSH',
    23: 'Telnet',
    53: 'DNS',
    80: 'HTTP',
    88: 'Kerberos',
    135: 'RPC endpoint mapper',
    139: 'NetBIOS session',
    389: 'LDAP',
    443: 'HTTPS',
    445: 'SMB',
    515: 'LPD printing',
    554: 'RTSP video',
    631: 'IPP printing',
    902: 'VMware ESXi',
    3389: 'Remote Desktop',
    5000: 'Web (Synology DSM and others)',
    5001: 'Web, secure (Synology DSM and others)',
    5985: 'WinRM',
    8000: 'Web (alternate)',
    8080: 'Web (alternate)',
    9100: 'Raw printing (JetDirect)',
    62078: 'Apple device sync',
  };

  // [tag, address, how]. app is whatever this PC opens it with, a browser can't open a share so that one is copied
  const WAYS = {
    21: [['FTP', 'ftp://{ip}', 'app']],
    22: [['SSH', 'ssh://{ip}', 'app'], ['SFTP', 'sftp://{ip}', 'app']],
    23: [['Telnet', 'telnet://{ip}', 'app']],
    80: [['HTTP', 'http://{ip}', 'web']],
    443: [['HTTPS', 'https://{ip}', 'web']],
    445: [['SMB', '\\\\{ip}', 'copy']],
    554: [['RTSP', 'rtsp://{ip}', 'app']],
    631: [['IPP', 'http://{ip}:631', 'web']],
    3389: [['RDP', 'Remote Desktop file', 'rdp']],
    5000: [['HTTP', 'http://{ip}:5000', 'web']],
    5001: [['HTTPS', 'https://{ip}:5001', 'web']],
    8000: [['HTTP', 'http://{ip}:8000', 'web']],
    8080: [['HTTP', 'http://{ip}:8080', 'web']],
  };
  const PRINT_PORT = 631; // opens in a browser, but it's no web page

  // --- what it is ---
  const kindName = (kind) => (KINDS[kind] || KINDS.unknown)[0];
  const kindOf = (device) => KINDS[device.kind] || KINDS.unknown;
  const nameOf = (device) => device.name || device.ip;
  const colorOf = (kind) => `data-net-kind="${KINDS[kind] ? kind : 'unknown'}"`;
  const kindsIn = (devices) => Object.keys(KINDS).filter((kind) => devices.some((device) => device.kind === kind));

  function isWindows(device) {
    if (/windows/i.test(device.os || '')) {
      return true;
    }
    const hasWindowsPort = device.ports.some((port) => [135, 445, 3389].includes(port));
    const hasWindowsTtl = device.ttl > 64 && device.ttl <= 128;
    return ['pc', 'server'].includes(device.kind) && (hasWindowsPort || hasWindowsTtl);
  }

  const lacksClient = (device) => isWindows(device) && !device.managed;

  function statusOf(device) {
    if (device.isNew) {
      return 'New';
    }
    return device.online ? 'Online' : 'Offline';
  }

  function pingText(device) {
    if (!device.online) {
      return 'No reply';
    }
    return device.ping == null ? 'Blocks ping' : `${device.ping} ms`;
  }

  function ttlText(ttl) {
    if (ttl > 128) {
      return 'network gear or a printer';
    }
    return ttl > 64 ? 'Windows' : 'Linux, macOS, iOS or Android';
  }

  // --- when ---
  function ago(iso) {
    if (!iso) {
      return 'Never';
    }
    const seconds = Math.round((Date.now() - toMs(iso)) / 1000);
    if (seconds < MINUTE) {
      return 'Just now';
    }
    if (seconds < HOUR) {
      return `${Math.floor(seconds / MINUTE)} min ago`;
    }
    if (seconds < DAY) {
      return `${count(Math.floor(seconds / HOUR), 'hour')} ago`;
    }
    return seconds < 30 * DAY ? `${count(Math.floor(seconds / DAY), 'day')} ago` : R.day(iso);
  }

  // --- a device on a strip or the map ---
  function cellAttributes(device) {
    const tip = [device.ip, nameOf(device), kindOf(device)[0], pingText(device)].join(' · ');
    const label = `${device.ip}, ${nameOf(device)}`;
    return `data-net-cell="${esc(device.id)}" ${colorOf(device.kind)} data-tip="${esc(tip)}" aria-label="${esc(label)}"`;
  }

  function answering(range, devices) {
    const inRange = devices.filter((device) => device.range === range.id);
    const online = inRange.filter((device) => device.online).length;
    const free = Math.max(0, range.size - inRange.length);
    return `${online.toLocaleString()} answering · ${free.toLocaleString()} free`;
  }

  // --- ways into it ---
  function waysInto(device) {
    return device.ports.flatMap((port) => (WAYS[port] || []).map(([tag, address, how]) => ({
      port,
      tag,
      name: tag === 'SFTP' ? tag : SERVICES[port],
      address: address.replace('{ip}', device.ip),
      how,
    })));
  }

  const webPage = (device) => waysInto(device).find((way) => way.how === 'web' && way.port !== PRINT_PORT);

  // one tag for each service in the list, SSH stands for SFTP too
  function tagsOf(device) {
    if (!device.online) {
      return [];
    }
    const byTag = new Map(waysInto(device).map((way) => [way.tag, way]));
    byTag.delete('SFTP');
    return [...byTag.values()];
  }

  function saveRemoteDesktopFile(device) {
    const name = nameOf(device).replace(/[^\w.-]+/g, '_');
    const lines = [`full address:s:${device.ip}`, 'prompt for credentials:i:1', ''];
    R.saveFile(`${name}.rdp`, [lines.join('\r\n')], 'application/x-rdp');
    toast('Remote Desktop file downloaded.', `Open it to connect to ${device.ip}.`);
  }

  function openWay(device, way) {
    if (way.how === 'web') {
      window.open(way.address, '_blank', 'noopener');
    } else if (way.how === 'copy') {
      R.copyText(way.address, `${way.address}. Paste it into File Explorer`);
    } else if (way.how === 'rdp') {
      saveRemoteDesktopFile(device);
    } else {
      location.href = way.address;
    }
  }

  N.words = {
    KINDS,
    SERVICES,
    kindName,
    kindOf,
    nameOf,
    colorOf,
    kindsIn,
    lacksClient,
    statusOf,
    pingText,
    ttlText,
    ago,
    cellAttributes,
    answering,
    waysInto,
    webPage,
    tagsOf,
    openWay,
  };
})();
