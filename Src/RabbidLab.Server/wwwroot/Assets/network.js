// Network (NetworkScan.cs): everything that answers on the network ranges. Every address is pinged, as a network scanner
// does, and whatever answers is identified by its ports, names, MAC vendor, SNMP and the TTL of its reply. A small card
// above the list has Scan now and each range as one thin strip of its addresses, coloured by what answered, which the ping
// sweeps along. Under it the list, or Map: every address of every range, numbered (List or Map on the list's bar). A
// device opens the side panel, and what a scan finds comes in while the page is open. Settings › Lab › Network has the
// ranges, the schedule and the SNMP community.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, stored: read, count, oops, section, qa, facts, strip, closeX } = R;

  const KIND = { router: ['Router', 'router'], switch: ['Switch', 'switch'], ap: ['Access point', 'wifi'], server: ['Server', 'server'], pc: ['PC', 'laptop'],
    printer: ['Printer', 'printer'], camera: ['Camera', 'camera'], phone: ['Phone or tablet', 'phone'], nas: ['NAS', 'disk'], iot: ['Smart device', 'chip'], unknown: ['Unknown', 'unknown'] };
  // A type's colour comes from network.css by data-net-kind: the console's CSP refuses style attributes.
  const tone = (k) => ` data-net-kind="${KIND[k] ? k : 'unknown'}"`;
  const PORT = { 21: 'FTP', 22: 'SSH', 23: 'Telnet', 53: 'DNS', 80: 'HTTP', 88: 'Kerberos', 135: 'RPC endpoint mapper', 139: 'NetBIOS session', 389: 'LDAP', 443: 'HTTPS',
    445: 'SMB', 515: 'LPD printing', 554: 'RTSP video', 631: 'IPP printing', 902: 'VMware ESXi', 3389: 'Remote Desktop', 5000: 'Web (Synology DSM and others)',
    5001: 'Web, secure (Synology DSM and others)', 5985: 'WinRM', 8000: 'Web (alternate)', 8080: 'Web (alternate)', 9100: 'Raw printing (JetDirect)', 62078: 'Apple device sync' };
  const WEB = { 80: 'http', 443: 'https', 5000: 'http', 5001: 'https', 8000: 'http', 8080: 'http' };
  // The ways into a device, by open port: the service's tag, what it opens ({ip} is the device's address) and how. web: a new
  // tab. link: handed to whatever this PC opens such addresses with (an SSH or file transfer app). copy: a share's path,
  // which a browser cannot open. rdp: a Remote Desktop file to open.
  const WAYS = { 21: [['FTP', 'ftp://{ip}', 'link']], 22: [['SSH', 'ssh://{ip}', 'link'], ['SFTP', 'sftp://{ip}', 'link']], 23: [['Telnet', 'telnet://{ip}', 'link']], 80: [['HTTP', 'http://{ip}', 'web']],
    443: [['HTTPS', 'https://{ip}', 'web']], 445: [['SMB', '\\\\{ip}', 'copy']], 554: [['RTSP', 'rtsp://{ip}', 'link']], 631: [['IPP', 'http://{ip}:631', 'web']], 3389: [['RDP', 'Remote Desktop file', 'rdp']],
    5000: [['HTTP', 'http://{ip}:5000', 'web']], 5001: [['HTTPS', 'https://{ip}:5001', 'web']], 8000: [['HTTP', 'http://{ip}:8000', 'web']], 8080: [['HTTP', 'http://{ip}:8080', 'web']] };
  const waysOf = (d) => d.ports.flatMap((p) => (WAYS[p] || []).map(([tag, to, how]) => ({ p, tag, name: tag === 'SFTP' ? 'SFTP' : PORT[p] || tag, to: to.replace('{ip}', d.ip), how })));
  const useWay = (d, w) => {
    if (!w) return;
    if (w.how === 'web') window.open(w.to, '_blank', 'noopener');
    else if (w.how === 'copy') (navigator.clipboard ? navigator.clipboard.writeText(w.to) : Promise.reject(new Error('no clipboard'))).then(() => toast('Path copied.', `${w.to}. Paste it into File Explorer.`), () => toast('Could not copy the path.', w.to, { tone: 'warn' }));
    else if (w.how === 'rdp') {
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([`full address:s:${d.ip}\r\nprompt for credentials:i:1\r\n`], { type: 'application/x-rdp' }));
      a.download = `${String(d.name || d.ip).replace(/[^\w.-]+/g, '_')}.rdp`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(a.href), 5000);
      toast('Remote Desktop file downloaded.', `Open it to connect to ${d.ip}.`);
    } else location.href = w.to;
  };
  // The list's Services column: a tag for each service that can be opened, once each.
  const tagsOf = (d) => (d.online ? [...new Map(waysOf(d).filter((w) => w.tag !== 'SFTP').map((w) => [w.tag, w])).values()] : []);
  const keep = (k, v) => { try { localStorage.setItem(k, v); } catch { /* not kept, then */ } };

  let data = null; // /api/network
  let problem = '';
  let acting = 0;
  let view = read('rabbidlab.network.view') === 'map' ? 'map' : 'list';
  let hl = ''; // a type picked out on the map
  const picked = new Set(); // the ticked devices, by id
  const came = new Map(); // id -> when it came in, for devices found while the page was open

  const may = () => has('network.scan');
  const kindOf = (d) => KIND[d.kind] || KIND.unknown;
  const nameOf = (d) => d.name || d.ip;
  const rangeOf = (d) => data?.ranges.find((r) => r.id === d.range);
  const devOf = (id) => data?.devices.find((d) => d.id === id);
  const ipNum = (ip) => String(ip).split('.').reduce((n, p) => n * 256 + Number(p), 0);
  const ipOf = (n) => [16777216, 65536, 256, 1].map((m) => Math.floor(n / m) % 256).join('.');
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);
  const ago = (iso) => {
    if (!iso) return 'Never';
    const s = Math.round((Date.now() - ms(iso)) / 1000);
    if (s < 60) return 'Just now';
    if (s < 3600) return `${Math.floor(s / 60)} min ago`;
    if (s < 86400) return `${count(Math.floor(s / 3600), 'hour')} ago`;
    if (s < 30 * 86400) return `${count(Math.floor(s / 86400), 'day')} ago`;
    return new Date(iso).toLocaleDateString([], { dateStyle: 'medium' });
  };
  const day = (iso) => (iso ? new Date(iso).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : 'Never');
  const pingText = (d) => (!d.online ? 'No reply' : d.ping == null ? 'Blocks ping' : `${d.ping} ms`);
  const ttlWords = (t) => (t > 128 ? 'network gear or a printer' : t > 64 ? 'Windows' : 'Linux, macOS, iOS or Android');
  // Windows, from what Devices knows of it, or its ports and TTL: a computer the client can go on.
  const windows = (d) => /windows/i.test(d.os || '') || (['pc', 'server'].includes(d.kind) && (d.ports.some((p) => [135, 445, 3389].includes(p)) || (d.ttl > 64 && d.ttl <= 128)));
  const noClient = (d) => windows(d) && !d.managed;
  const statusOf = (d) => (d.isNew ? 'New' : d.online ? 'Online' : 'Offline');

  // --- The list ------------------------------------------------------------------------------------------------------
  const mono = (v) => (v ? `<span class="mono muted ell">${esc(v)}</span>` : '<span class="muted">-</span>');
  const pic = (d) => `<span class="pic net-pic"${tone(d.kind)}>${svg(kindOf(d)[1])}</span>`;
  const COLS = [
    { key: 'name', label: 'Name', w: 190, fixed: true, get: (d) => nameOf(d).toLowerCase(), text: nameOf, cell: (d) => `<div class="who">${pic(d)}<b class="ell">${esc(nameOf(d))}</b></div>` },
    { key: 'ip', label: 'IP address', w: 118, on: true, nofilter: true, get: (d) => ipNum(d.ip), text: (d) => d.ip, cell: (d) => mono(d.ip) },
    { key: 'ping', label: 'Ping', w: 86, on: true, nofilter: true, get: (d) => (!d.online ? 99999 : d.ping ?? 99998), text: pingText,
      cell: (d) => (d.online && d.ping != null ? `<span class="mono">${d.ping} ms</span>` : `<span class="muted">${pingText(d)}</span>`) },
    { key: 'range', label: 'Range', w: 110, on: true, filter: true, get: (d) => rangeOf(d)?.name || '' },
    { key: 'kind', label: 'Type', w: 124, on: true, filter: true, get: (d) => kindOf(d)[0] },
    { key: 'services', label: 'Services', w: 190, on: true, nofilter: true, get: (d) => tagsOf(d).length, text: (d) => tagsOf(d).map((w) => w.tag).join(', '),
      cell: (d) => (tagsOf(d).length ? `<span class="net-tags">${tagsOf(d).map((w) => `<button type="button" class="net-tag" data-net-way="${esc(d.id)}:${w.tag}" data-tip="${esc(w.to)}">${w.tag}</button>`).join('')}</span>` : '<span class="muted">-</span>') },
    { key: 'vendor', label: 'Vendor', w: 140, on: true, filter: true, get: (d) => d.vendor || '' },
    { key: 'mac', label: 'MAC address', w: 140, on: true, nofilter: true, get: (d) => d.mac || '', cell: (d) => mono(d.mac) },
    { key: 'status', label: 'Status', w: 92, on: true, filter: true, get: (d) => ['New', 'Online', 'Offline'].indexOf(statusOf(d)), text: statusOf,
      cell: (d) => (d.isNew ? '<span class="ubadge net-new">New</span>' : d.online ? '<span class="state">Online</span>' : '<span class="state offline">Offline</span>') },
    { key: 'managed', label: 'Management', w: 124, on: true, filter: true, get: (d) => (d.managed ? 0 : noClient(d) ? 1 : 2), text: (d) => (d.managed ? 'Managed' : 'Unmanaged'),
      cell: (d) => (d.managed ? '<span class="state">Managed</span>' : noClient(d) ? '<span class="state waiting" data-tip="Windows, without the Rabbid Lab client">Unmanaged</span>' : '<span class="muted">Unmanaged</span>') },
    { key: 'first', label: 'First seen', w: 120, on: true, get: (d) => ms(d.first), text: (d) => d.first, cell: (d) => `<span class="muted ell">${esc(ago(d.first))}</span>` },
    { key: 'last', label: 'Last seen', w: 120, on: true, get: (d) => -ms(d.last), text: (d) => d.last, cell: (d) => `<span class="muted ell">${esc(ago(d.last))}</span>` },
    { key: 'os', label: 'Operating system', w: 170, get: (d) => d.os || '' },
    { key: 'ports', label: 'Open ports', w: 170, nofilter: true, get: (d) => d.ports.length, text: (d) => d.ports.join(', '), cell: (d) => (d.ports.length ? `<span class="mono muted ell">${esc(d.ports.join(', '))}</span>` : '<span class="muted">None</span>') },
    { key: 'from', label: 'Name from', w: 100, get: (d) => (d.custom && d.name !== d.reported ? 'Edited' : d.nameFrom || '') },
    { key: 'ttl', label: 'TTL', w: 64, nofilter: true, get: (d) => d.ttl ?? '' },
    { key: 'snmp', label: 'SNMP description', w: 240, nofilter: true, get: (d) => d.snmp || '' },
  ];
  const grid = R.grid({
    el: $('net-table'), store: 'rabbidlab.network', key: 'devices', cols: COLS, sort: { key: 'ip', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-net-tick-all aria-label="Select all"></label>',
      cell: (d) => `<label class="tk"><input type="checkbox" data-net-tick="${esc(d.id)}" aria-label="Select ${esc(nameOf(d))}"${picked.has(d.id) ? ' checked' : ''}></label>` },
    tail: { w: 30, cell: (d) => `<button type="button" class="at-more" data-net-more="${esc(d.id)}" data-tip="Actions" aria-label="${esc(`Actions for ${nameOf(d)}`)}">${svg('dots')}</button>` },
    row: (d) => ` data-net-row="${esc(d.id)}"`, rowClass: (d) => `${d.online ? '' : 'off'}${picked.has(d.id) ? ' picked' : ''}`,
    empty: () => (problem ? 'Could not read the network list.' : !data?.ranges.some((r) => r.on) ? 'No range is on. Add or turn on a range in Settings, Network.'
      : !data.lastScan && !data.scan ? 'Nothing found yet. Select Scan now.' : data.devices.length ? 'No devices match this filter.' : 'Nothing answered on the ranges.'),
    loading: () => !data && !problem, redraw: () => draw(), picked: () => picked.size,
  });
  // The filter bar (filter.js): a search, a chip for Range, Type, Vendor, Status and Management, and saved filters.
  const bar = R.filter.bar({ el: $('net-fbar'), store: 'rabbidlab.network', key: 'devices', grid: () => grid, noun: 'devices', rows: () => data?.devices || [], redraw: () => draw() });
  const shown = () => (data?.devices || []).filter(bar.test());

  // --- The banner, the bar and the map --------------------------------------------------------------------------------
  const nums = () => {
    const list = data?.devices || [];
    return { all: list.length, new: list.filter((d) => d.isNew).length, unmanaged: list.filter((d) => !d.managed).length, noclient: list.filter(noClient).length };
  };
  const drawHero = () => {
    const n = nums();
    $('net-state').textContent = !data ? '' : data.scan ? 'Scanning the network.' : n.all ? `${count(n.all, 'device')} discovered.` : 'Nothing discovered yet.';
    for (const [k, id] of [['all', 'net-n-all'], ['new', 'net-n-new'], ['unmanaged', 'net-n-unmanaged'], ['noclient', 'net-n-noclient']]) {
      const el = $(id);
      const now = data ? String(n[k]) : problem ? '—' : null;
      if (now === null) continue;
      const was = el.textContent;
      if (was === now) continue;
      el.textContent = now;
      if (was !== '' && Number(now) > Number(was)) R.bump(el);
    }
    drawRail();
  };
  const drawRail = () => {
    const n = data ? nums() : null;
    $('rail-network').textContent = n?.all ? n.all.toLocaleString() : '';
    $('network-dot').hidden = !n?.new;
  };
  const scanText = () => {
    const sc = data.scan;
    if (sc) {
      const on = data.ranges.filter((r) => sc.ranges.includes(r.id));
      const total = on.reduce((t, r) => t + r.size, 0);
      const done = on.reduce((t, r) => t + reachOf(r, spanOf(r)), 0); // as far as the beams have shown
      return sc.identifying ? `${stillAsking()} · ${sc.asked} of ${count(sc.found, 'device')} identified`
        : `Scanning: ${done.toLocaleString()} of ${total.toLocaleString()} addresses${sc.found ? ` · ${sc.asked} of ${count(sc.found, 'device')} identified` : ''}`;
    }
    const t = data.scheduleText || '';
    return `${data.lastScan ? `Last scan: ${ago(data.lastScan).replace(/^J/, 'j')}.` : 'Not scanned yet.'} Scans ${t.charAt(0).toLowerCase()}${t.slice(1)}.`;
  };
  const drawBar = () => {
    const b = $('net-scan');
    const going = !!data?.scan;
    b.disabled = !data || going || acting > 0;
    b.classList.toggle('turning', going);
    b.querySelector('span').textContent = going ? 'Scanning' : 'Scan now';
    b.dataset.tip = !data?.ranges.some((r) => r.on) ? 'Add or turn on a range in Settings, Network.' : '';
    $('net-when').textContent = data ? scanText() : '';
    document.querySelectorAll('[data-net-view]').forEach((x) => x.setAttribute('aria-pressed', String(x.dataset.netView === view)));
  };

  // The strips: each range that's on as one thin strip of its addresses in order, a tick each, coloured by the type of
  // what answered there, dark where nothing did. A range bigger than 1,022 addresses shares each tick between a few. Point
  // at a tick for what it is, click it to open it; ↻ at the row's end scans that range alone. A filter on the list dims
  // what it leaves out.
  const MOST = 1022;
  const spanOf = (r) => {
    const [ip, b] = r.cidr.split('/');
    const size = 2 ** (32 - Number(b));
    const n = Math.max(1, size - 2);
    return { first: Math.floor(ipNum(ip) / size) * size + 1, n, per: Math.ceil(n / MOST) };
  };
  const tick = (s, i, byIp, inList) => {
    const a = s.first + i * s.per;
    const b = Math.min(s.first + s.n - 1, a + s.per - 1);
    let d = null;
    for (let x = a; x <= b && !d; x += 1) d = byIp.get(x) || null;
    if (!d) return `<i class="net-u free" data-n="${a}" data-tip="${esc(`${a === b ? ipOf(a) : `${ipOf(a)} to .${b % 256}`} · No reply`)}"></i>`;
    const cls = `${d.online ? '' : ' off'}${panel.shows('network', d.id) ? ' on' : ''}${inList.has(d.id) ? '' : ' dim'}`;
    return `<button type="button" class="net-u${cls}" data-n="${a}" data-net-cell="${esc(d.id)}"${tone(d.kind)}`
      + ` data-tip="${esc(`${d.ip} · ${nameOf(d)} · ${kindOf(d)[0]} · ${pingText(d)}`)}" aria-label="${esc(`${d.ip}, ${nameOf(d)}`)}"></button>`;
  };
  let stripsShell = null; // the rows as drawn, without their ticks (null until the first draw)
  // One line until it scans: the card is its bar, and Show ranges opens every strip (kept in this browser). While a scan
  // runs with the strips shut, the range being pinged shows by itself, with a dot for each range of the scan.
  let stripsOpen = read('rabbidlab.network.strips') === 'open';
  let stripRows = []; // the list's rows at the last draw, for a draw the beam asks for
  let stripNow = ''; // the range shown by itself
  const scanned = () => (data?.scan ? data.ranges.filter((r) => r.on && data.scan.ranges.includes(r.id)) : []);
  const nowRange = () => { const rs = scanned(); return rs.find((r) => reachOf(r, spanOf(r)) < spanOf(r).n) || rs[rs.length - 1] || null; };
  let ticksDrawn = new Map(); // range id -> each tick as drawn
  let keyDrawn = '';
  const flagged = new Set(); // new devices that have had New over their tick
  // A tick drawn (again): a device found while the page is open grows in, and a new one says New over it for a moment.
  const arrived = (strip, c) => {
    const t = came.get(c.dataset.netCell);
    if (!t || Date.now() - t >= 1900) return;
    c.style.setProperty('--arrive-at', `${t - Date.now()}ms`);
    c.classList.add('arrive');
    if (!devOf(c.dataset.netCell)?.isNew || flagged.has(c.dataset.netCell)) return;
    flagged.add(c.dataset.netCell);
    strip.insertAdjacentHTML('beforeend', '<span class="net-flag">New</span>');
    const flag = strip.lastElementChild;
    flag.style.setProperty('left', `${c.offsetLeft + c.offsetWidth / 2}px`);
    setTimeout(() => flag.remove(), 2600);
  };
  const drawStrips = (rows) => {
    const box = $('net-strips');
    if (!data) {
      if (!problem && !stripsShell && stripsOpen) R.skeleton(box, 'rows', 3);
      return;
    }
    const kinds = Object.keys(KIND).filter((k) => data.devices.some((d) => d.kind === k));
    const key = kinds.map((k) => `<span${tone(k)}><i></i>${esc(KIND[k][0])}</span>`).join('');
    if (key !== keyDrawn) $('net-key').innerHTML = keyDrawn = key;
    const inList = new Set((bar.any() ? rows : data.devices).map((d) => d.id));
    const byIp = new Map(data.devices.map((d) => [ipNum(d.ip), d]));
    const all = data.ranges.filter((r) => r.on);
    const one = stripsOpen ? null : nowRange();
    const ranges = stripsOpen ? all : one ? [one] : [];
    const order = scanned();
    stripNow = one?.id || '';
    stripRows = rows;
    const fold = $('net-fold');
    fold.hidden = !all.length;
    fold.setAttribute('aria-expanded', String(stripsOpen));
    fold.querySelector('span').textContent = stripsOpen ? 'Hide ranges' : `Show ${count(all.length, 'range')}`;
    const want = new Map();
    const shell = !all.length ? '<p class="net-none">No range is on. Add or turn on a range in Settings, Network.</p>' : ranges.map((r) => {
      const s = spanOf(r);
      const ticks = Math.ceil(s.n / s.per);
      want.set(r.id, Array.from({ length: ticks }, (_, i) => tick(s, i, byIp, inList)));
      return `<div class="net-srow${one ? ' alone' : ''}" data-net-range="${esc(r.id)}"><div class="net-slabel"><b>${esc(r.name)}</b><span class="mono">${esc(r.cidr)}</span></div>`
        + `<div class="net-strip${ticks > 254 ? ' fine' : ''}" data-ticks="${ticks}"></div><div class="net-sside"><small></small><span class="net-sprog"></span></div>`
        + (one ? `<span class="net-pips" aria-hidden="true">${order.map((x, k) => `<i${k < order.indexOf(one) ? ' class="done"' : x === one ? ' class="now"' : ''}></i>`).join('')}</span>`
          : may() ? `<button type="button" class="gcols" data-net-scanone="${esc(r.id)}" data-tip="Scan ${esc(r.name)}" aria-label="Scan ${esc(r.name)}">${svg('refresh')}</button>` : '<span></span>')
        + '</div>';
    }).join('');
    if (shell !== stripsShell) {
      R.skeleton(box, '');
      box.innerHTML = stripsShell = shell;
      ticksDrawn = new Map();
      box.querySelectorAll('[data-ticks]').forEach((el) => el.style.setProperty('--n', el.dataset.ticks));
    }
    // Only the ticks that changed are drawn again, so the beam and what each of the others is doing run on.
    for (const r of ranges) {
      const row = box.querySelector(`[data-net-range="${CSS.escape(r.id)}"]`);
      const strip = row.querySelector('.net-strip');
      const now = want.get(r.id);
      const had = ticksDrawn.get(r.id);
      if (!had) {
        strip.innerHTML = `${now.join('')}<i class="net-beam" hidden></i><i class="net-track" hidden><b></b></i>`;
        strip.querySelectorAll('[data-net-cell]').forEach((c) => arrived(strip, c));
      } else {
        now.forEach((html, i) => {
          if (html === had[i]) return;
          strip.children[i].outerHTML = html;
          if (strip.children[i].dataset.netCell) arrived(strip, strip.children[i]);
        });
      }
      ticksDrawn.set(r.id, now);
      const on = data.devices.filter((d) => d.range === r.id);
      row.querySelector('.net-sside small').textContent = one ? `Range ${order.indexOf(one) + 1} of ${order.length}`
        : `${on.filter((d) => d.online).length.toLocaleString()} answering · ${Math.max(0, r.size - on.length).toLocaleString()} free`;
    }
    sweep(ranges);
    if (ended) { wave(ended); ended = null; }
  };

  // A scan on the strips: a beam. The server pings one address after another at a steady pace and says, about once a
  // second, how many have had their turn (ranges[].at) and which have answered (scan.up). The beam glides to there
  // between those answers, and each tick is shown as the beam reaches it: a device that answered jumps up in its colour,
  // a free address blinks, and a known device that has not answered waits quietly. A line fills under the strip behind
  // the beam; each device sharpens once as it is identified; one wave runs across the devices when the scan ends.
  const beams = new Map(); // range id -> { scan, pos (addresses the beam has passed), shown (ticks shown), popped, named }
  let ended = null; // a scan that has just ended, until its wave is drawn
  let upNow = new Set(); // the addresses that have answered this scan, as numbers
  const beamOf = (r, sc) => {
    let g = beams.get(r.id);
    if (!g || g.scan !== sc.started) beams.set(r.id, g = { scan: sc.started, pos: 0, shown: 0, popped: new Set(), named: new Set() });
    return g;
  };
  const replay = (el, cls) => { el.classList.remove(cls); void el.offsetWidth; el.classList.add(cls); };
  const answered = (a, per) => { for (let x = a; x < a + per; x += 1) if (upNow.has(x)) return true; return false; };
  const pop = (c, g) => {
    g.popped.add(c.dataset.n);
    c.classList.remove('ahead');
    if (c.classList.contains('free')) c.classList.add('found'); // answered, not identified yet: it has no device to show
    replay(c, 'pop');
  };
  // Every look (about once a second) and after any tick is drawn again: what each tick is, from what is known now.
  const beamStage = (row, r, s) => {
    const sc = data.scan;
    const mine = !!sc && sc.ranges.includes(r.id);
    const strip = row.querySelector('.net-strip');
    if (!mine) {
      strip.querySelector('.net-beam').hidden = strip.querySelector('.net-track').hidden = true;
      strip.querySelectorAll('.ahead, .found').forEach((c) => c.classList.remove('ahead', 'found'));
      return;
    }
    const g = beamOf(r, sc);
    const since = ms(sc.started);
    strip.querySelectorAll('[data-n]').forEach((c, i) => {
      const a = Number(c.dataset.n);
      const d = c.dataset.netCell ? devOf(c.dataset.netCell) : null;
      const reached = i < g.shown;
      const up = answered(a, s.per);
      const named = !!d && d.online && ms(d.last) >= since;
      c.classList.toggle('ahead', !reached || (!!d && d.online && !up && !named));
      c.classList.toggle('found', reached && up && !d);
      if (reached && up && !g.popped.has(c.dataset.n)) pop(c, g); // it answered after the beam had passed
      if (named && !g.named.has(d.id)) { g.named.add(d.id); if (reached) replay(c, 'lock'); }
    });
  };
  // Between looks: the beam glides to where the ping has got to, and shows each tick it reaches.
  let gliding = 0;
  let glidAt = 0;
  const glide = (t) => {
    gliding = 0;
    const sc = data?.scan;
    if (!sc || R.where()[0] !== 'network') return; // nothing runs unseen: the next draw starts it again
    const dt = Math.min(0.1, (t - glidAt) / 1000);
    glidAt = t;
    for (const r of data.ranges) {
      if (!r.on || !sc.ranges.includes(r.id)) continue;
      const row = $('net-strips').querySelector(`[data-net-range="${CSS.escape(r.id)}"]`);
      if (!row) continue;
      const s = spanOf(r);
      const g = beamOf(r, sc);
      const at = Math.min(r.at || 0, s.n);
      if (g.pos < at) g.pos = Math.min(at, g.pos + dt * Math.max(9, (at - g.pos) * 1.5));
      const strip = row.querySelector('.net-strip');
      const going = !sc.identifying && g.pos > 0 && g.pos < s.n;
      strip.querySelector('.net-beam').hidden = !going;
      strip.querySelector('.net-track').hidden = !going;
      strip.style.setProperty('--x', `${((g.pos / s.n) * 100).toFixed(3)}%`);
      for (const reach = Math.floor(g.pos / s.per); g.shown < reach; g.shown += 1) {
        const c = strip.children[g.shown];
        const d = c.dataset.netCell ? devOf(c.dataset.netCell) : null;
        if (answered(Number(c.dataset.n), s.per)) pop(c, g);
        else if (!d) { c.classList.remove('ahead'); replay(c, 'blip'); }
      }
      const said = progress(r, s);
      const prog = row.querySelector('.net-sprog');
      if (prog.textContent !== said) prog.textContent = said;
    }
    const when = scanText();
    if ($('net-when').textContent !== when) $('net-when').textContent = when;
    if (!stripsOpen && (nowRange()?.id || '') !== stripNow) drawStrips(stripRows); // the beam has reached the next range
    gliding = requestAnimationFrame(glide);
  };
  // The scan is over: one wave across what answered.
  const wave = (sc) => {
    for (const id of sc.ranges) {
      const row = $('net-strips').querySelector(`[data-net-range="${CSS.escape(id)}"]`);
      if (!row) continue;
      row.querySelectorAll('.net-u[data-net-cell]:not(.off)').forEach((c, k) => {
        c.classList.remove('pop', 'lock');
        c.style.setProperty('--w', `${Math.min(k * 26, 1400)}ms`);
        replay(c, 'wave');
      });
      beams.delete(id);
    }
  };

  // How a scan shows on the map, calmly. While a range is pinged, what the ping hasn't reached yet is dimmed. Devices not
  // identified yet stay dimmed, the ones being asked just now (scan.busy) breathe slowly, out of step, and each brightens
  // once as it's done.
  const busyNow = () => new Set((data?.scan?.busy || []).map(ipNum));
  const waitingMap = new Set();
  // was: the devices still waiting at the last look, so one done since brightens even when its cell was drawn again.
  const stage = (sec, r, s, per, busy, was) => {
    const sc = data.scan;
    const mine = !!sc && sc.ranges.includes(r.id);
    const pinging = mine && !sc.identifying;
    const naming = mine && sc.identifying;
    const done = Math.min(r.at || 0, s.n);
    const since = sc ? ms(sc.started) : 0;
    sec.querySelectorAll('[data-n]').forEach((c, i) => {
      const a = Number(c.dataset.n);
      const ahead = pinging && a - s.first >= Math.ceil(done / per) * per;
      c.classList.toggle('ahead', ahead);
      // Each device is identified as soon as the ping finds it, so behind the line it waits only until it's asked.
      const d = c.dataset.netCell ? devOf(c.dataset.netCell) : null;
      const waits = mine && !ahead && !!d && d.online && ms(d.last) < since;
      if (d && !waits && was.has(d.id)) {
        c.classList.remove('settle');
        void c.offsetWidth;
        c.classList.add('settle');
      }
      if (d) { if (waits) was.add(d.id); else was.delete(d.id); }
      c.classList.toggle('waiting', waits);
      // Being asked just now: a device, or in the last few (found only in the ARP table) an address with none yet. An
      // address being pinged doesn't count, or a hundred would breathe at once.
      let asked = false;
      for (let x = a; x < a + per && (d || naming) && !ahead && !asked; x += 1) asked = busy.has(x);
      c.classList.toggle('asking', asked);
      if (asked) c.style.setProperty('--d', `${-((i * 0.37) % 2.4).toFixed(2)}s`);
    });
  };
  // Once the ping is done, what's still being asked, by name: one or two of them, or how many (s: a range, or all).
  const stillAsking = (s = null) => {
    const ips = (data.scan?.busy || []).filter((ip) => !s || (ipNum(ip) >= s.first && ipNum(ip) < s.first + s.n));
    const named = ips.map((ip) => { const d = data.devices.find((x) => x.ip === ip); return d?.name ? `${d.name} (${ip})` : ip; });
    if (!named.length) return s ? '' : 'Finishing up'; // a range with nothing left says nothing
    return named.length <= 2 ? `Identifying ${named.join(' and ')}` : `Identifying ${named.length} devices`;
  };
  // How many of a range's addresses its beam has passed in this scan.
  const reachOf = (r, s) => Math.min(s.n, beams.get(r.id)?.scan === data.scan?.started ? Math.ceil(beams.get(r.id).pos) : 0);
  // Where a range has got to: the address the beam is at, or what's still being identified.
  const progress = (r, s) => {
    const sc = data.scan;
    if (!sc || !sc.ranges.includes(r.id)) return '';
    const at = reachOf(r, s);
    return sc.identifying ? stillAsking(s) : !r.at ? 'Queued' : at >= s.n ? 'Pinged' : ipOf(s.first + Math.max(1, at) - 1);
  };
  const sweep = (ranges) => {
    upNow = new Set((data.scan?.up || []).map(ipNum));
    for (const r of ranges) {
      const row = $('net-strips').querySelector(`[data-net-range="${CSS.escape(r.id)}"]`);
      if (!row) continue;
      const s = spanOf(r);
      beamStage(row, r, s);
      row.querySelector('.net-sprog').textContent = progress(r, s);
    }
    document.querySelectorAll('[data-net-scanone]').forEach((b) => { b.disabled = !!data.scan || acting > 0; });
    if (data.scan && !gliding) { glidAt = performance.now(); gliding = requestAnimationFrame(glide); }
  };

  // Map, in the list's place: every address of every range that's on, numbered by its last part. A device is filled in
  // its type's colour, no reply is an outline, New has a dot; a free address is only its faint number. A range bigger
  // than a /24 shows the /24 blocks where something answered. The key, with how many of each, picks out a type.
  const blocksOf = (r) => {
    const s = spanOf(r);
    const last = s.first + s.n - 1;
    const out = [];
    for (let b = Math.floor(s.first / 256) * 256; b <= last; b += 256) out.push([Math.max(s.first, b), Math.min(last, b + 255)]);
    return out;
  };
  const mapKey = (rows) => {
    const kinds = Object.keys(KIND).filter((k) => rows.some((d) => d.kind === k));
    return `<div class="net-mkey">${kinds.map((k) => `<button type="button" class="net-k${hl === k ? ' on' : ''}${hl && hl !== k ? ' dim' : ''}" data-net-hl="${k}"${tone(k)} aria-pressed="${hl === k}">`
      + `<i></i>${esc(KIND[k][0])}<small>${rows.filter((d) => d.kind === k).length}</small></button>`).join('')}`
      + '<span class="grow"></span><span class="net-k2"><i class="off"></i>No reply</span><span class="net-k2"><i class="new"></i>New</span></div>';
  };
  const cell = (n, d, inList) => {
    const o = n % 256;
    if (!d) return `<i class="net-n free" data-n="${n}" data-tip="${esc(`${ipOf(n)} · No reply`)}">${o}</i>`;
    const cls = `${d.online ? '' : ' off'}${d.isNew ? ' new' : ''}${panel.shows('network', d.id) ? ' on' : ''}${!inList || (hl && hl !== d.kind) ? ' dim' : ''}`;
    return `<button type="button" class="net-n${cls}" data-n="${n}" data-net-cell="${esc(d.id)}"${tone(d.kind)}`
      + ` data-tip="${esc(`${d.ip} · ${nameOf(d)} · ${kindOf(d)[0]} · ${pingText(d)}`)}" aria-label="${esc(`${d.ip}, ${nameOf(d)}`)}">${o}</button>`;
  };
  let mapDrawn = '';
  const drawMap = (rows) => {
    const box = $('net-maps');
    if (!data) return;
    const inList = new Set(rows.map((d) => d.id));
    const byIp = new Map(data.devices.map((d) => [ipNum(d.ip), d]));
    const ranges = data.ranges.filter((r) => r.on);
    const html = !ranges.length ? '<p class="net-none">No range is on. Add or turn on a range in Settings, Network.</p>'
      : mapKey(rows) + ranges.map((r) => {
        const blocks = blocksOf(r);
        const show = blocks.length === 1 ? blocks : blocks.filter(([a, b]) => [...byIp.keys()].some((n) => n >= a && n <= b));
        const on = data.devices.filter((d) => d.range === r.id);
        return `<div class="net-range" data-net-range="${esc(r.id)}"><div class="net-rhead"><b>${esc(r.name)}</b><span class="mono">${esc(r.cidr)}</span>`
          + `<small>${on.filter((d) => d.online).length.toLocaleString()} answering · ${Math.max(0, r.size - on.length).toLocaleString()} free</small>`
          + `${blocks.length > show.length ? `<small>${count(blocks.length - show.length, 'block')} with nothing that answers not shown</small>` : ''}<span class="net-rprog"></span></div>`
          + show.map(([a, b]) => `${blocks.length > 1 ? `<p class="net-block mono">${esc(ipOf(a).replace(/\.\d+$/, '.x'))}</p>` : ''}`
            + `<div class="net-grid">${Array.from({ length: b - a + 1 }, (_, i) => cell(a + i, byIp.get(a + i), inList.has(byIp.get(a + i)?.id))).join('')}</div>`).join('')
          + '</div>';
      }).join('');
    // Drawn again only when something on it changed, so the sweep and a new device's glow run on.
    if (html !== mapDrawn) {
      box.innerHTML = mapDrawn = html;
      box.querySelectorAll('[data-net-cell]').forEach((c) => {
        const t = came.get(c.dataset.netCell);
        if (t && Date.now() - t < 1900) { c.style.setProperty('--arrive-at', `${t - Date.now()}ms`); c.classList.add('arrive'); }
      });
    }
    const busy = busyNow();
    for (const r of ranges) {
      const sec = box.querySelector(`[data-net-range="${CSS.escape(r.id)}"]`);
      if (!sec) continue;
      const s = spanOf(r);
      sec.querySelector('.net-rprog').textContent = progress(r, s);
      stage(sec, r, s, 1, busy, waitingMap);
    }
  };

  // --- Drawing the page ----------------------------------------------------------------------------------------------
  const done = new WeakSet(); // rows already brought in
  const draw = () => {
    if (R.where()[0] !== 'network') return;
    drawHero();
    bar.draw();
    grid.tools($('net-tools'), $('net-rows'));
    drawBar();
    $('net-card').classList.toggle('map', view === 'map');
    $('net-table').hidden = view === 'map';
    $('net-maps').hidden = view !== 'map';
    $('net-problem').hidden = !problem;
    $('net-problem').textContent = problem;
    const rows = shown();
    [...picked].forEach((id) => { if (!devOf(id)) picked.delete(id); });
    if (data || problem) grid.draw(rows);
    else R.skeleton($('net-table'), 'rows', 6);
    drawStrips(rows);
    if (view === 'map') drawMap(rows);
    // Devices found while the page is open come in as rows do everywhere (R.arrive).
    came.forEach((t, id) => {
      if (Date.now() - t > 2800) { came.delete(id); return; }
      const row = $('net-table').querySelector(`[data-net-row="${CSS.escape(id)}"]`);
      if (row && !done.has(row)) { done.add(row); R.arrive(row, t); }
    });
    drawTicks();
    mark();
  };
  const mark = () => {
    document.querySelectorAll('#net-table [data-net-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('network', el.dataset.netRow)));
    document.querySelectorAll('#net-strips [data-net-cell], #net-maps [data-net-cell]').forEach((el) => el.classList.toggle('on', panel.shows('network', el.dataset.netCell)));
  };
  const drawTicks = () => {
    R.grid.ticks($('net-table'), 'netTick', picked);
    const n = picked.size;
    $('net-act').disabled = !n;
    $('net-act').dataset.tip = n ? '' : 'Select devices first';
    $('net-act').querySelector('.cnt').hidden = !n;
    $('net-act').querySelector('.cnt').textContent = n;
    grid.recount();
  };

  // --- Reading -------------------------------------------------------------------------------------------------------
  // What a new answer brings: devices that weren't there before come in (and say so, unless it's the first scan), and a
  // scan that has just finished says how it went.
  let wasScan = null;
  const took = (next) => {
    const before = data ? new Set(data.devices.map((d) => d.id)) : null;
    const scanBefore = data?.scan || null;
    data = next;
    problem = '';
    if (before) {
      const fresh = data.devices.filter((d) => !before.has(d.id));
      fresh.forEach((d) => came.set(d.id, Date.now()));
      const told = fresh.filter((d) => d.isNew);
      if (told.length === 1) toast('New device on the network:', `${nameOf(told[0])} (${told[0].ip}).`, { stay: true, action: { label: 'Open', run: () => openDevice(devOf(told[0].id)) } });
      else if (told.length > 1) toast(`${told.length} new devices on the network.`, told.slice(0, 4).map((d) => `${nameOf(d)} (${d.ip})`).join(', ') + (told.length > 4 ? ', and more.' : '.'));
    }
    if ((scanBefore || wasScan) && !data.scan) finished(scanBefore || wasScan);
    wasScan = data.scan;
  };
  const finished = (sc) => {
    ended = sc;
    const since = ms(sc.started);
    const on = data.devices.filter((d) => d.online && sc.ranges.includes(d.range)).length;
    const fresh = data.devices.filter((d) => d.isNew && ms(d.first) >= since).length;
    toast('Scan complete.', `${count(on, 'device')} answered. ${fresh ? `${count(fresh, 'new device')} found.` : 'No new devices found.'}`);
  };
  const load = async () => {
    try {
      took(await get('/api/network'));
    } catch (e) {
      if (!data) problem = e.message;
    }
    draw();
    drawSettings();
    if (data?.scan) soon();
    if (wanted && devOf(wanted)) openDevice(devOf(wanted));
    wanted = '';
  };
  // Another page asks for a device (Ctrl+K search): this page, with it open.
  let wanted = '';
  R.openNetwork = (id) => {
    if (R.where()[0] === 'network' && devOf(id)) openDevice(devOf(id));
    else { wanted = id; location.hash = '#network'; }
  };
  R.networkNow = () => data;
  // Every second while a scan runs, so the sweep and each device show as they happen; every 15 seconds otherwise.
  // soon(): a scan has just started (here or found running), so the next look is in a second, not at the slow pace.
  const soon = () => setTimeout(() => live.now(), 900);
  const live = R.live({
    page: () => R.where()[0] === 'network' && has('network.view'),
    hold: () => acting > 0,
    every: () => (data?.scan ? 1000 : 15000),
    read: () => get('/api/network'),
    now: () => data,
    draw: (got) => {
      took(got);
      draw();
      if (panel.is('network')) { const d = devOf(panel.key); if (d) openDevice(d, true); else panel.close(); }
    },
    areas: () => [$('net-table'), $('net-strips'), $('net-maps')],
  });
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] === 'network' && has('network.view')) {
      draw();
      load();
    } else if (e.detail[0] === 'settings' && e.detail[1] === 'network' && has('network.settings')) loadSettings();
  });
  // The rail's count and dot, as soon as the console is up, for whoever can see Network.
  document.addEventListener('rabbidlab:me', () => { if (has('network.view') && R.where()[0] !== 'network') get('/api/network').then((v) => { if (!data) { data = v; wasScan = v.scan; drawRail(); } }).catch(() => {}); });

  // --- Doing things --------------------------------------------------------------------------------------------------
  const act = async (work) => {
    acting += 1;
    drawBar();
    try {
      took(await work());
      return true;
    } catch (e) {
      oops(e);
      return false;
    } finally {
      acting -= 1;
      draw();
      if (panel.is('network')) { const d = devOf(panel.key); if (d) openDevice(d, true); else panel.close(); }
    }
  };
  // Every range that's on, or one range (↻ on its strip).
  const scan = async (range = '') => {
    const on = (data?.ranges || []).filter((r) => r.on && (!range || r.id === range));
    if (await act(() => send('/api/network/scan', range ? { range } : {}))) {
      wasScan = data.scan;
      soon();
      toast('Scan started.', `${count(on.reduce((t, r) => t + r.size, 0), 'address', 'addresses')} in ${on.map((r) => r.name).join(', ')}.`);
    }
  };
  const again = async (list) => {
    const one = list.length === 1;
    toast(one ? `Scanning ${list[0].ip} again.` : `Scanning ${count(list.length, 'device')} again.`, 'Ping, open ports, names and SNMP.', { stay: true, tone: 'work' });
    if (!await act(() => send('/api/network/rescan', { ids: list.map((d) => d.id) }))) return;
    const now = list.map((d) => devOf(d.id)).filter(Boolean);
    const up = now.filter((d) => d.online).length;
    if (one && now[0]) toast(now[0].online ? 'Device online.' : 'Device offline.', now[0].online ? `${nameOf(now[0])} (${now[0].ip}). ${count(now[0].ports.length, 'open port')}.` : `${nameOf(now[0])} (${now[0].ip}) did not answer.`, { tone: now[0].online ? '' : 'warn' });
    else toast('Scan complete.', `${up} online, ${now.length - up} offline.`);
  };
  const known = async (list) => {
    const fresh = list.filter((d) => d.isNew);
    if (!fresh.length) return;
    if (await act(() => send('/api/network/known', { ids: fresh.map((d) => d.id) }))) toast(fresh.length === 1 ? 'Marked as known.' : `${fresh.length} devices marked as known.`, fresh.length === 1 ? `${nameOf(fresh[0])} (${fresh[0].ip}).` : '');
  };
  const forget = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    sure(one ? `Remove ${nameOf(list[0])}?` : `Remove ${list.length} devices?`, `${one ? 'It is' : 'They are'} removed from Network. Nothing on the ${one ? 'device' : 'devices'} changes. ${one ? 'It comes' : 'They come'} back as new if the next scan finds ${one ? 'it' : 'them'}.`, 'Remove', async () => {
      if (await act(() => send('/api/network/forget', { ids: list.map((d) => d.id) }))) {
        list.forEach((d) => picked.delete(d.id));
        if (panel.is('network') && list.some((d) => d.id === panel.key)) panel.close();
        drawTicks();
        toast(one ? 'Device removed.' : `${list.length} devices removed.`, one ? `${nameOf(list[0])} (${list[0].ip}).` : '');
      }
    });
  };
  // Open in Devices: once Devices has read its computers, the computer's own panel.
  const openPc = (id) => {
    location.hash = '#seats';
    const started = Date.now();
    const tryOpen = () => {
      if (R.devices.computers().some((c) => c.id === id)) R.devices.open(id);
      else if (Date.now() - started < 8000) setTimeout(tryOpen, 200);
    };
    setTimeout(tryOpen, 50);
  };

  // --- A device in the side panel ------------------------------------------------------------------------------------
  const openDevice = (d, again2 = false) => {
    if (!d) return;
    const k = kindOf(d);
    const r = rangeOf(d);
    const managed = d.managed ? '<span class="state">Managed</span>' : noClient(d) ? '<span class="state waiting">Unmanaged</span>' : 'Unmanaged';
    const web = d.online ? d.ports.filter((p) => WEB[p]) : [];
    // A grid: a row for each way in (SSH and SFTP are two), what it opens, and the same button at the end of each.
    const ways = waysOf(d);
    const ports = d.ports.length ? `<div class="net-ways"><div class="net-way th"><span>Port</span><span>Service</span><span>Opens</span><span></span></div>${d.ports.map((p) => {
      const mine = ways.filter((w) => w.p === p);
      return (mine.length ? mine : [null]).map((w) => `<div class="net-way"><span class="mono net-pnum">${p}</span><b>${esc(w ? w.name : PORT[p] || 'Unknown service')}</b>`
        + (w ? `<span class="mono net-opens">${esc(w.to)}</span>${d.online ? `<button type="button" class="small" data-net-use="${ways.indexOf(w)}">${w.how === 'copy' ? 'Copy' : 'Open'}</button>` : '<span></span>'}`
          : '<span class="muted">Nothing to open</span><span></span>') + '</div>').join('');
    }).join('')}</div>`
      : `<p class="muted dw-empty">${d.online ? 'None of the common ports checked are open.' : 'Not checked: the device did not answer the last scan.'}</p>`;
    const why = [d.why, d.custom && d.kind !== d.detected ? `The scan detected ${(KIND[d.detected] || KIND.unknown)[0].toLowerCase()}; the type was changed with Edit.` : ''].filter(Boolean).join(' ');
    panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic net-pic"${tone(d.kind)}>${svg(k[1])}</span><div class="dw-name"><h2 id="dw-title">${esc(nameOf(d))}</h2>`
      + `<p>${esc([k[0], d.vendor].filter(Boolean).join(' · '))}</p></div>${closeX}</div>`
      + `<div class="dw-bar">${R.editButton('data-net-edit', may() ? '' : 'Your role does not include changing Network.')}`
      + (d.client && has('seats.view') ? qa('data-net-pc', 'monitor', 'Open in Devices') : '')
      + (noClient(d) && has('seats.add') ? qa('data-net-client', 'download', 'Install the client') : '')
      + (web.length ? qa(`data-net-web="${web[0]}"`, 'browser', 'Open web page') : '')
      + (d.isNew && may() ? qa('data-net-known', 'check', 'Mark as known') : '')
      + (may() ? qa('data-net-again', 'refresh', 'Scan again') : '')
      + (may() ? qa('data-net-forget', 'trash', 'Remove from list') : '') + '</div>'
      + strip([['IP address', `<span class="mono">${esc(d.ip)}</span>`], ['Type', esc(k[0])], ['Ping', esc(pingText(d))],
        ['Status', d.isNew ? '<span class="ubadge net-new">New</span>' : esc(statusOf(d))], ['Management', managed], ['Last seen', esc(ago(d.last))]])
      + (noClient(d) ? section('Management', `<p class="dw-how">${esc(d.os || 'A Windows computer')}, without the <span data-app>Rabbid Lab</span> client. Install the client to see it under Devices with its hardware, software and updates.</p>`) : '')
      + section('Details', facts([['Name', esc(nameOf(d))], d.custom && d.reported && d.reported !== d.name ? ['Reported name', esc(d.reported)] : null, ['Name from', esc(d.custom && d.reported !== d.name ? 'Edit' : d.nameFrom || 'No name found')],
        ['IP address', `<span class="mono">${esc(d.ip)}</span>`], ['MAC address', d.mac ? `<span class="mono">${esc(d.mac)}</span>` : 'Not found'], ['Vendor', esc(d.vendor || 'Unknown')], ['Type', esc(k[0])],
        ['Ping', esc(pingText(d))], d.ttl ? ['TTL', `${d.ttl} <span class="muted">(${esc(ttlWords(d.ttl))})</span>`] : null, d.os ? ['Operating system', esc(d.os)] : null,
        d.snmp ? ['SNMP', esc(d.snmp)] : null, ['Range', r ? `${esc(r.name)} <span class="muted mono">${esc(r.cidr)}</span>` : 'Removed'], ['First seen', esc(day(d.first))], ['Last seen', esc(day(d.last))]])
        + `<p class="dw-how">${esc(why)} The vendor comes from the first half of the MAC address.</p>`)
      + section(`Open ports <small>${d.ports.length}</small>`, ports);
    if (!again2) panel.open('network', d.id);
    mark();
  };
  const rowClick = (id) => {
    const d = devOf(id);
    if (!d) return;
    if (panel.shows('network', id)) { panel.close(); mark(); } else openDevice(d);
  };
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('network')) return;
    const d = devOf(panel.key);
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (!d) return;
    if (on('data-net-edit') && may()) openEdit(d);
    else if (on('data-net-known')) known([d]);
    else if (on('data-net-again')) again([d]);
    else if (on('data-net-forget')) forget([d]);
    else if (on('data-net-pc')) openPc(d.client);
    else if (on('data-net-client')) location.hash = '#seats/deploy';
    else if (on('data-net-web')) { const p = Number(on('data-net-web').dataset.netWeb); window.open(`${WEB[p]}://${d.ip}${[80, 443].includes(p) ? '' : `:${p}`}`, '_blank', 'noopener'); }
    else if (on('data-net-use')) useWay(d, waysOf(d)[Number(on('data-net-use').dataset.netUse)]);
  });
  panel.el.addEventListener('close', () => mark());

  // --- Edit: a name and type of our own ------------------------------------------------------------------------------
  let editing = null;
  const openEdit = (d) => {
    editing = d.id;
    $('net-edit-title').textContent = `Edit ${nameOf(d)}`;
    $('net-edit-name').value = d.name || '';
    $('net-edit-name').placeholder = d.reported || d.ip;
    $('net-edit-kind').innerHTML = Object.entries(KIND).map(([key, [label]]) => `<option value="${key}"${key === d.kind ? ' selected' : ''}>${esc(label)}${key === d.detected ? ' (detected)' : ''}</option>`).join('');
    R.say('net-edit-problem', '');
    $('net-edit').showModal();
    $('net-edit-name').select();
  };
  $('net-edit-cancel').addEventListener('click', () => $('net-edit').close());
  $('net-edit-save').addEventListener('click', async () => {
    const d = devOf(editing);
    if (!d) { $('net-edit').close(); return; }
    $('net-edit-save').disabled = true;
    try {
      took(await send(`/api/network/devices/${encodeURIComponent(d.id)}`, { name: $('net-edit-name').value.trim(), kind: $('net-edit-kind').value }));
      $('net-edit').close();
      const now = devOf(d.id);
      toast('Device saved.', now ? `${nameOf(now)}: ${kindOf(now)[0]}.` : '');
      draw();
      if (now && panel.shows('network', now.id)) openDevice(now, true);
    } catch (e) {
      if (!e.cancelled) R.say('net-edit-problem', e.message);
    }
    $('net-edit-save').disabled = false;
  });
  $('net-edit-name').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('net-edit-save').click(); });

  // --- The list's clicks: ticks, rows, ⋯, Actions, the map, List or Map ----------------------------------------------
  $('net-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('net-table'), 'netTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const m = e.target.closest('[data-net-more]');
    if (m) { rowMenu(m, devOf(m.dataset.netMore)); return; }
    // A tag in Services opens that service without opening the device.
    const way = e.target.closest('[data-net-way]');
    if (way) { const [id, tag] = way.dataset.netWay.split(':'); const d = devOf(id); if (d) useWay(d, tagsOf(d).find((w) => w.tag === tag)); return; }
    if (e.target.closest('input, button, a')) return;
    const row = e.target.closest('[data-net-row]');
    if (row) rowClick(row.dataset.netRow);
  });
  const rowMenu = (button, d) => {
    if (!d) return;
    R.actions.open(button, {
      items: [{ act: 'open', label: 'Open' }, ...(may() ? [{ act: 'edit', label: 'Edit…' }, { act: 'known', label: 'Mark as known', disabled: !d.isNew }, { act: 'again', label: 'Scan again' }, '-',
        { act: 'forget', label: 'Remove from list…', danger: true }] : [])],
      pick: (a) => (a === 'open' ? openDevice(d) : a === 'edit' ? openEdit(d) : a === 'known' ? known([d]) : a === 'again' ? again([d]) : forget([d])),
    });
  };
  const pickedRows = () => (data?.devices || []).filter((d) => picked.has(d.id));
  $('net-act').addEventListener('click', () => {
    const rows = pickedRows();
    const fresh = rows.filter((d) => d.isNew).length;
    R.actions.open($('net-act'), {
      items: [...(may() ? [{ act: 'known', label: 'Mark as known', hint: fresh ? String(fresh) : '', disabled: !fresh }, { act: 'again', label: 'Scan again', hint: String(rows.length) }] : []),
        { act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' },
        ...(may() ? ['-', { act: 'forget', label: 'Remove from list…', hint: String(rows.length), danger: true }] : [])],
      pick: (a) => {
        const now = pickedRows();
        if (a === 'known') known(now);
        else if (a === 'again') again(now);
        else if (a === 'export') grid.csv(grid.sorted(now), 'network-selected');
        else if (a === 'clear') { picked.clear(); drawTicks(); }
        else if (a === 'forget') forget(now);
      },
    });
  });
  $('net-scan').addEventListener('click', () => { if (!$('net-scan').disabled) scan(); });
  $('net-fold').addEventListener('click', () => {
    stripsOpen = !stripsOpen;
    keep('rabbidlab.network.strips', stripsOpen ? 'open' : 'shut');
    if (data) drawStrips(stripRows);
  });
  $('net-strips').addEventListener('click', (e) => {
    const one = e.target.closest('[data-net-scanone]');
    if (one) { if (!one.disabled) scan(one.dataset.netScanone); return; }
    const c = e.target.closest('[data-net-cell]');
    if (c) rowClick(c.dataset.netCell);
  });
  $('net-card').addEventListener('click', (e) => {
    const v = e.target.closest('[data-net-view]');
    if (!v || v.dataset.netView === view) return;
    view = v.dataset.netView;
    keep('rabbidlab.network.view', view);
    mapDrawn = '';
    draw();
  });
  $('net-maps').addEventListener('click', (e) => {
    const k = e.target.closest('[data-net-hl]');
    if (k) {
      hl = hl === k.dataset.netHl ? '' : k.dataset.netHl;
      draw();
      return;
    }
    const c = e.target.closest('[data-net-cell]');
    if (c) rowClick(c.dataset.netCell);
  });

  // --- Settings › Lab › Network ----------------------------------------------------------------------------------
  // The ranges are a grid, a row for each, and a row opens the window that edits it (no side panel: "Don't like the slide
  // out"). Add range and Edit are that one window, which checks the range as it is typed. Every change saves at once.
  const SCHEDULES = { '10m': 'Every 10 minutes', '30m': 'Every 30 minutes', '1h': 'Every hour', '2h': 'Every 2 hours', '6h': 'Every 6 hours', day: 'Every day at 6:00 AM', off: 'Only when someone selects Scan now' };
  const rangeBy = (id) => data?.ranges.find((r) => r.id === id);
  const answering = (r) => data.devices.filter((d) => d.range === r.id && d.online).length;
  const answerText = (r) => (answering(r) ? `${answering(r).toLocaleString()} answering` : 'None yet');
  const lastText = (r) => (r.last ? ago(r.last) : 'Not scanned yet');
  // A range as typed: its network, how many addresses and from where to where, or why it can't be scanned (the server's rule).
  const readRange = (text) => {
    const m = /^\s*(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\s*\/\s*(\d{1,2})\s*$/.exec(text);
    if (!m || m.slice(1, 5).some((p) => Number(p) > 255)) return { error: 'Enter IPv4 in CIDR form, such as 10.10.40.0/24.' };
    const bits = Number(m[5]);
    if (bits < 20 || bits > 30) return { error: 'Enter a range from /20 (4,094 addresses) to /30.' };
    const size = 2 ** (32 - bits);
    const base = Math.floor(ipNum(m.slice(1, 5).join('.')) / size) * size;
    return { cidr: `${ipOf(base)}/${bits}`, size: size - 2, first: ipOf(base + 1), last: ipOf(base + size - 2) };
  };
  const nsGrid = R.grid({
    el: $('ns-ranges'), key: 'netranges', sort: { key: 'name', dir: 1 },
    cols: [
      { key: 'name', label: 'Name', w: 190, fixed: true, get: (r) => r.name, cell: (r) => `<b class="ell">${esc(r.name)}</b>` },
      { key: 'cidr', label: 'Range', w: 150, on: true, get: (r) => ipNum(r.cidr.split('/')[0]), text: (r) => r.cidr, cell: (r) => `<span class="ell mono">${esc(r.cidr)}</span>` },
      { key: 'size', label: 'Addresses', w: 100, on: true, get: (r) => r.size, text: (r) => r.size.toLocaleString() },
      { key: 'devices', label: 'Devices', w: 130, on: true, get: answering, text: answerText, cell: (r) => `<span class="ell${answering(r) ? '' : ' muted'}">${answerText(r)}</span>` },
      { key: 'last', label: 'Last scan', w: 160, on: true, get: (r) => ms(r.last), text: lastText, cell: (r) => `<span class="ell${r.last ? '' : ' muted'}">${esc(lastText(r))}</span>` },
      { key: 'on', label: 'Scanning', w: 100, on: true, get: (r) => (r.on ? 1 : 0), text: (r) => (r.on ? 'On' : 'Off'), cell: (r) => `<span class="state${r.on ? '' : ' offline'}">${r.on ? 'On' : 'Off'}</span>` },
    ],
    row: (r) => ` data-ns-range="${esc(r.id)}"`,
    empty: () => 'No ranges. Select Add range to add a network to scan.',
    loading: () => !data, redraw: () => drawSettings(),
  });
  const drawSettings = () => {
    if (R.where()[0] !== 'settings' || R.where()[1] !== 'network' || !data) return;
    R.skeleton($('ns-ranges'), '');
    nsGrid.draw(data.ranges);
    $('ns-add').disabled = data.ranges.length >= 16;
    $('ns-add').dataset.tip = data.ranges.length >= 16 ? 'Up to 16 ranges' : '';
    $('ns-schedule').innerHTML = Object.entries(SCHEDULES).map(([k, label]) => `<option value="${k}"${k === data.schedule ? ' selected' : ''}>${esc(label)}</option>`).join('');
    $('ns-next').textContent = `How often every range that is on is scanned without anyone selecting Scan now.${data.next ? ` Next scan: ${day(data.next)}.` : ''}`;
    if (document.activeElement !== $('ns-community')) $('ns-community').value = data.community || 'public';
    $('ns-reset').disabled = !!data.scan;
    $('ns-reset').dataset.tip = data.scan ? 'A scan is running' : '';
  };
  const loadSettings = async () => {
    if (!data) R.skeleton($('ns-ranges'), 'rows', 2);
    try {
      took(await get('/api/network'));
      R.say('ns-problem', '');
    } catch (e) {
      R.say('ns-problem', e.message);
    }
    drawSettings();
  };
  // Every change saves at once: the ranges as they stand, the schedule and the community. where: the line that says why not.
  const save = async (change, said, where = 'ns-problem') => {
    const form = { ranges: data.ranges.map((r) => ({ id: r.id, name: r.name, cidr: r.cidr, on: r.on })), schedule: data.schedule, community: data.community, ...change(data) };
    try {
      took(await send('/api/network/settings', form));
      R.say(where, '');
      if (said) toast(said[0], said[1] || '');
      drawSettings();
      return true;
    } catch (e) {
      if (!e.cancelled) R.say(where, e.message);
      drawSettings();
      return false;
    }
  };
  const rangesWith = (fn) => () => ({ ranges: fn(data.ranges.map((r) => ({ id: r.id, name: r.name, cidr: r.cidr, on: r.on }))) });
  const removeRange = (r) => sure(`Remove ${r.name}?`, `${r.cidr} is no longer scanned. Devices already found on it stay on Network until you remove them.`, 'Remove',
    () => save(rangesWith((rs) => rs.filter((x) => x.id !== r.id)), ['Range removed.', `${r.name} (${r.cidr}).`]));
  // The window: one for adding a range and for editing one (rangeNow). This server's own range keeps its address.
  let rangeNow = null;
  const checkRange = () => {
    const text = $('rg-cidr').value;
    const own = rangeNow?.from === 'local';
    const got = readRange(text);
    const taken = !got.error && data.ranges.some((x) => x !== rangeNow && x.cidr === got.cidr);
    $('rg-check').classList.toggle('bad', !own && !!text.trim() && (!!got.error || taken));
    $('rg-check').textContent = own ? 'This server\'s own network. Its range is read from the server.' : !text.trim() ? 'IPv4 in CIDR form, from /20 to /30.'
      : got.error || (taken ? 'That range is already in the list.' : `${got.size.toLocaleString()} address${got.size === 1 ? '' : 'es'}: ${got.first} to ${got.last}.`);
    return own ? { cidr: rangeNow.cidr } : !got.error && !taken ? got : null;
  };
  const openRangeWindow = (r = null) => {
    rangeNow = r;
    $('rg-title').textContent = r ? `Edit ${r.name}` : 'Add a range';
    $('rg-lead').textContent = r ? 'A network for the scan to ping.' : 'A network for the scan to ping. Up to 16 ranges.';
    $('rg-name').value = r ? r.name : '';
    $('rg-cidr').value = r ? r.cidr : '';
    $('rg-cidr').readOnly = r?.from === 'local';
    $('rg-on').checked = !r || r.on;
    $('rg-delete').hidden = !r;
    $('rg-save').textContent = r ? 'Save' : 'Add range';
    R.say('rg-problem', '');
    checkRange();
    $('range-dialog').showModal();
    $('rg-name').focus();
  };
  $('rg-cidr').addEventListener('input', checkRange);
  $('rg-cancel').addEventListener('click', () => $('range-dialog').close());
  $('rg-delete').addEventListener('click', () => { const r = rangeNow; $('range-dialog').close(); if (r) removeRange(r); });
  const saveRange = async () => {
    const got = checkRange();
    if (!got) { $('rg-cidr').focus(); return; }
    const r = rangeNow;
    const name = $('rg-name').value.trim() || got.cidr;
    const on = $('rg-on').checked;
    const done = await save(rangesWith((rs) => (r ? rs.map((x) => (x.id === r.id ? { ...x, name, cidr: got.cidr, on } : x)) : [...rs, { id: '', name, cidr: got.cidr, on }])),
      r ? ['Range saved.', `${name} (${got.cidr}).`] : ['Range added.', `${name}. Select Scan now on Network to scan it.`], 'rg-problem');
    if (done) $('range-dialog').close();
  };
  $('rg-save').addEventListener('click', saveRange);
  $('range-dialog').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('input:not(.switch)')) { e.preventDefault(); saveRange(); } });
  $('ns-add').addEventListener('click', () => openRangeWindow());
  $('ns-ranges').addEventListener('click', (e) => {
    if (e.target.closest('input, select, button, a')) return;
    const r = rangeBy(e.target.closest('[data-ns-range]')?.dataset.nsRange);
    if (r) openRangeWindow(r);
  });
  $('ns-schedule').addEventListener('change', () => {
    const schedule = $('ns-schedule').value;
    save(() => ({ schedule }), ['Schedule saved.', SCHEDULES[schedule]]);
  });
  $('ns-community').addEventListener('change', () => {
    const community = $('ns-community').value.trim() || 'public';
    save(() => ({ community }), ['SNMP community saved.', '']);
  });
  // Reset: Network as it was before its first scan, after asking.
  $('ns-reset').addEventListener('click', () => {
    sure('Reset Network?', 'Every discovered device is removed from Network, with any name or type set here by hand. Nothing changes on the devices, and the computers on Devices and their clients stay. The next scan finds them again and marks none as new.', 'Reset', async () => {
      if (!await act(() => send('/api/network/reset', {}))) return;
      picked.clear();
      if (panel.is('network')) panel.close();
      drawSettings();
      toast('Network reset.', 'Select Scan now on Network to find the devices again.');
    });
  });
})();
