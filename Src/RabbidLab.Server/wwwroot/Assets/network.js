// Network (NetworkScan.cs): everything that answers on the ranges the scan jobs scan. Scanned by lists those jobs (or a box covers the page while there are none); a card has
// Scan now and each range as a strip of its addresses; below it the list or Map. Settings > Lab > Network has the SNMP community and Reset.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, stored: read, count, oops, section, qa, facts, strip, closeX, badge } = R;

  const KIND = { router: ['Router', 'router'], switch: ['Switch', 'switch'], ap: ['Access point', 'wifi'], server: ['Server', 'server'], pc: ['PC', 'laptop'],
    printer: ['Printer', 'printer'], camera: ['Camera', 'camera'], phone: ['Phone or tablet', 'phone'], nas: ['NAS', 'disk'], iot: ['Smart device', 'chip'], unknown: ['Unknown', 'unknown'] };
  // A type's colour comes from network.css by data-net-kind: the console's CSP refuses style attributes.
  const tone = (k) => ` data-net-kind="${KIND[k] ? k : 'unknown'}"`;
  const PORT = { 21: 'FTP', 22: 'SSH', 23: 'Telnet', 53: 'DNS', 80: 'HTTP', 88: 'Kerberos', 135: 'RPC endpoint mapper', 139: 'NetBIOS session', 389: 'LDAP', 443: 'HTTPS',
    445: 'SMB', 515: 'LPD printing', 554: 'RTSP video', 631: 'IPP printing', 902: 'VMware ESXi', 3389: 'Remote Desktop', 5000: 'Web (Synology DSM and others)',
    5001: 'Web, secure (Synology DSM and others)', 5985: 'WinRM', 8000: 'Web (alternate)', 8080: 'Web (alternate)', 9100: 'Raw printing (JetDirect)', 62078: 'Apple device sync' };
  const WEB = { 80: 'http', 443: 'https', 5000: 'http', 5001: 'https', 8000: 'http', 8080: 'http' };
  // Ways into a device, by open port: the service tag, what it opens ({ip} = the device's address) and how. web: a new tab. link: handed to this PC's handler for that scheme (an SSH or SFTP app). copy: a share path, which a browser can't open. rdp: an .rdp file to open.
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

  // --- The list ---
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
    empty: () => (problem ? 'Could not read the network list.' : !data ? '' : !data.lastScan && !data.scan ? 'Nothing found yet. Select Scan now.'
        : data.devices.length ? 'No devices match this filter.' : 'Nothing answered on the ranges.'),
    loading: () => !data && !problem, redraw: () => draw(), picked: () => picked.size,
  });
  // The filter bar (filter.js): search, chips for Range, Type, Vendor, Status and Management, and saved filters.
  const bar = R.filter.bar({ el: $('net-fbar'), store: 'rabbidlab.network', key: 'devices', grid: () => grid, noun: 'devices', rows: () => data?.devices || [], redraw: () => draw() });
  const shown = () => (data?.devices || []).filter(bar.test());

  // --- The numbers, the bar and the map ---
  const nums = () => {
    const list = data?.devices || [];
    return { all: list.length, new: list.filter((d) => d.isNew).length, unmanaged: list.filter((d) => !d.managed).length, noclient: list.filter(noClient).length };
  };
  const drawTop = () => {
    const n = nums();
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
    document.dispatchEvent(new CustomEvent('rabbidlab:network'));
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
    return data.lastScan ? `Last scan: ${ago(data.lastScan).replace(/^J/, 'j')}.` : 'Not scanned yet.';
  };
  const noRanges = () => `No ranges are chosen.${may() ? ' Select Scan now to choose what to scan.' : ''}`;
  const drawBar = () => {
    const b = $('net-scan');
    const going = !!data?.scan;
    b.disabled = !data || going || acting > 0;
    b.classList.toggle('turning', going);
    b.querySelector('span').textContent = going ? 'Scanning' : 'Scan now';
    $('net-when').textContent = data ? scanText() : '';
    document.querySelectorAll('[data-net-view]').forEach((x) => x.setAttribute('aria-pressed', String(x.dataset.netView === view)));
  };

  // The strips: each enabled range as a strip of its addresses, one tick each, coloured by what answered. A range over 1,022 addresses shares ticks. Hover a tick for what it is, click to open it. A list filter dims what it excludes.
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
  // Collapsed until it scans: the card is just its bar, and Show ranges expands every strip (stored in this browser). During a scan with strips collapsed, the range being pinged shows alone, with a dot per range in the scan.
  let stripsOpen = read('rabbidlab.network.strips') === 'open';
  let stripRows = []; // the list's rows at the last draw, for a draw the beam asks for
  let stripNow = ''; // the range shown by itself
  const scanned = () => (data?.scan ? data.ranges.filter((r) => data.scan.ranges.includes(r.id)) : []);
  const nowRange = () => { const rs = scanned(); return rs.find((r) => reachOf(r, spanOf(r)) < spanOf(r).n) || rs[rs.length - 1] || null; };
  let ticksDrawn = new Map(); // range id -> each tick as drawn
  let keyDrawn = '';
  const flagged = new Set(); // new devices that have had New over their tick
  // A tick drawn or redrawn: a device found while the page is open grows in, and a new one shows New above it briefly.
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
    const all = data.ranges;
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
    const shell = !all.length ? `<p class="net-none">${esc(noRanges())}</p>` : ranges.map((r) => {
      const s = spanOf(r);
      const ticks = Math.ceil(s.n / s.per);
      want.set(r.id, Array.from({ length: ticks }, (_, i) => tick(s, i, byIp, inList)));
      return `<div class="net-srow${one ? ' alone' : ''}" data-net-range="${esc(r.id)}"><div class="net-slabel"><b>${esc(r.name)}</b><span class="mono">${esc(r.cidr)}</span></div>`
        + `<div class="net-strip${ticks > 254 ? ' fine' : ''}" data-ticks="${ticks}"></div><div class="net-sside"><small></small><span class="net-sprog"></span></div>`
        + (one ? `<span class="net-nth">${order.length > 1 ? `Range ${order.indexOf(one) + 1} of ${order.length}` : ''}</span>`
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

  // A scan on the strips: a beam. The server reports about once a second how far the ping has got (ranges[].at) and which addresses answered (scan.up). The beam glides to that point and each tick is revealed as it passes.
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
      if (!sc.ranges.includes(r.id)) continue;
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

  // How a scan shows on the map. While a range is pinged, what the ping hasn't reached is dimmed. Unidentified devices stay dimmed, ones being queried now (scan.busy) pulse slowly out of step, and each brightens once done.
  const busyNow = () => new Set((data?.scan?.busy || []).map(ipNum));
  const waitingMap = new Set();
  // was: the devices still waiting at the last update, so one finished since brightens even if its cell was redrawn.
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
      // Being queried now: a device, or in the last few (found only in the ARP table) an address with no device yet. An address just being pinged doesn't count, or a hundred would pulse at once.
      let asked = false;
      for (let x = a; x < a + per && (d || naming) && !ahead && !asked; x += 1) asked = busy.has(x);
      c.classList.toggle('asking', asked);
      if (asked) c.style.setProperty('--d', `${-((i * 0.37) % 2.4).toFixed(2)}s`);
    });
  };
  // After the ping finishes, what is still being queried, by name: one or two of them, or a count (s: a range, or all).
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

  // Map, in place of the list: every address of every enabled range, numbered by last octet. A device is filled in its type's colour, no reply is an outline, New has a dot. A range bigger than a /24 shows only blocks with answers.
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
    const ranges = data.ranges;
    const html = !ranges.length ? `<p class="net-none">${esc(noRanges())}</p>`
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

  // --- Drawing the page ---
  const done = new WeakSet(); // rows already brought in
  const draw = () => {
    if (R.where()[0] !== 'network') { drawRail(); return; }
    drawTop();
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
    drawJobs();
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
    document.querySelectorAll('#net-jobs [data-net-job]').forEach((el) => el.classList.toggle('dw-on', panel.shows('job', el.dataset.netJob)));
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

  // --- Reading ---
  // On a new response: devices that weren't there before come in (and are announced, except on the first scan), and a scan that just finished reports how it went.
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
  R.networkParts = { name: nameOf, kind: kindOf, may, known: (list) => known(list), open: (d) => openDevice(d) }; // for Overview
  // Poll every second during a scan, so the sweep and each device show live; every 15 seconds otherwise. soon(): a scan just started (here or found running), so look again in a second.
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
  // Overview lists the new devices: it only needs the numbers.
  R.live({ page: () => R.where()[0] === 'overview' && has('network.view'), every: 30000, read: () => get('/api/network'), now: () => data, draw: (got) => { data = got; wasScan = got.scan; drawRail(); } });
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] === 'network' && has('network.view')) {
      draw();
      load();
    } else if (e.detail[0] === 'settings' && e.detail[1] === 'network' && has('network.settings')) loadSettings();
  });
  // The rail's count and dot, as soon as the console is up, for whoever can see Network.
  document.addEventListener('rabbidlab:me', () => { if (has('network.view') && R.where()[0] !== 'network') get('/api/network').then((v) => { if (!data) { data = v; wasScan = v.scan; drawRail(); } }).catch(() => {}); });

  // --- Actions ---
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
  const started = (text) => {
    wasScan = data.scan;
    soon();
    toast('Scan started.', text);
  };
  // Scan now asks what to scan, with what it scanned last chosen, or else what the scan jobs cover. It runs once, without a job.
  const scanNow = () => R.netjob.now({
    scan: data.chosen || { ...R.netjob.blank(), targets: data.ranges.map((r) => ({ cidr: r.cidr, name: r.name })) },
    go: async (scan, words) => {
      took(await send('/api/network/scan', { scan }));
      draw();
      started(words);
    },
    job: data.jobs.canMake ? () => load() : null,
  });
  // ↻ on a range's strip scans that range now.
  const scanOne = async (range) => {
    const r = data.ranges.find((x) => x.id === range);
    if (await act(() => send('/api/network/scan', { range }))) started(`${count(r.size, 'address', 'addresses')} in ${r.name}.`);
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

  // --- A device in the side panel ---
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
        d.snmp ? ['SNMP', esc(d.snmp)] : null,
        ['Range', r ? `${esc(r.name)} <span class="muted mono">${esc(r.cidr)}</span>` : `<span class="mono">${esc(d.range)}</span> <span class="muted">Not scanned now</span>`],
        ['First seen', esc(day(d.first))], ['Last seen', esc(day(d.last))]])
        + `<p class="dw-how">${esc(why)} The vendor comes from the first half of the MAC address.</p>`)
      // What it said when a scan job asked: its product, web page, certificate and SSH banner; and a watched printer's supplies.
      + (d.product || d.page || d.certificate || d.ssh ? section('Device details', facts([d.product ? ['Product', esc(d.product)] : null, d.page ? ['Web page', esc(d.page)] : null,
        d.certificate ? ['Certificate', esc(d.certificate)] : null, d.ssh ? ['SSH', `<span class="mono">${esc(d.ssh)}</span>`] : null])) : '')
      + (d.supplies?.length ? section('Supplies', R.supplyBars(d.supplies)) : '')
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

  // --- Edit: a custom name and type ---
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
    R.doing($('net-edit-save'), 'Saving');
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
    R.doing($('net-edit-save'));
  });
  $('net-edit-name').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('net-edit-save').click(); });

  // --- List clicks: ticks, rows, menu, Actions, the map, List or Map ---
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
  $('net-scan').addEventListener('click', () => { if (!$('net-scan').disabled) scanNow(); });
  $('net-fold').addEventListener('click', () => {
    stripsOpen = !stripsOpen;
    keep('rabbidlab.network.strips', stripsOpen ? 'open' : 'shut');
    if (data) drawStrips(stripRows);
  });
  $('net-strips').addEventListener('click', (e) => {
    const one = e.target.closest('[data-net-scanone]');
    if (one) { if (!one.disabled) scanOne(one.dataset.netScanone); return; }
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

  // --- Scanned by: the jobs that scan the network, and the box over the page until the first scan ---
  // The scan jobs (Jobs.cs) in the app's grid with ticks and Actions, as Jobs lists them; a row opens the job's side panel (jobs.js). New scan job and Edit
  // open the scan window (netjob.js).
  const jpicked = new Set();
  const scanWords = (s) => (s.kind === 'scan' && s.scan ? `${R.netjob.label(s.scan.targets)} · ${count(s.scan.targets.length, 'range')}` : s.title);
  const jobGrid = R.grid({
    el: $('net-jobs'), store: 'rabbidlab.network', key: 'scanjobs', sort: { key: 'name', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-net-jtick-all aria-label="Select all"></label>',
      cell: (j) => `<label class="tk"><input type="checkbox" data-net-jtick="${esc(j.id)}" aria-label="Select ${esc(j.name)}"${jpicked.has(j.id) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'name', label: 'Name', w: 200, fixed: true, get: (j) => j.name, cell: (j) => `<div class="who"><span class="pic">${svg('radar')}</span><b class="ell">${esc(j.name)}</b></div>` },
      { key: 'what', label: 'Ranges', w: 220, on: true, get: (j) => j.steps.map(scanWords).join(' → ') },
      { key: 'when', label: 'When', w: 190, on: true, get: (j) => R.jobs.whenWords(j) },
      { key: 'next', label: 'Next run', w: 140, on: true, get: (j) => R.jobs.nextText(j) },
      { key: 'last', label: 'Last run', w: 200, on: true, get: (j) => (j.last ? new Date(j.last.started).getTime() : 0), text: (j) => (j.last ? R.jobs.pastWords(j.last.started) : 'Never run'),
        cell: (j) => R.jobs.runCell(j) },
      { key: 'status', label: 'Status', w: 100, on: true, get: (j) => R.jobs.statusOf(j)[0], cell: (j) => badge(...R.jobs.statusOf(j)) },
    ],
    row: (j) => ` data-net-job="${esc(j.id)}" tabindex="0"`, rowClass: (j) => `${jpicked.has(j.id) ? 'picked' : ''}${panel.shows('job', j.id) ? ' dw-on' : ''}${j.on ? '' : ' off'}`,
    empty: () => 'No scan jobs yet. Make one to scan on a schedule.', loading: () => !data, redraw: () => drawJobs(), picked: () => jpicked.size,
  });
  // Never scanned, and no job to do it: the page waits under a box, as Active Directory does until it is set up.
  const gated = () => !!data && !data.jobs.any && !data.devices.length && !data.lastScan && !data.scan;
  const drawGate = () => {
    const el = $('net-gate');
    if (!gated()) { el.hidden = true; return; }
    el.innerHTML = `<div class="dgate-card"><span class="big-ic">${svg('radar')}</span><div class="ustatus-text"><b>The network has not been scanned</b><span>${esc(may()
      ? 'Rabbid Lab does not ping or probe any address until you choose what to scan. Scan now runs once. A scan job repeats on a schedule.'
      : 'Rabbid Lab does not ping or probe any address until someone who can scan the network does.')}</span></div>`
      + `<div class="dgate-acts">${may() ? '<button type="button" class="primary" data-net-first>Scan now</button>' : ''}${data.jobs.canMake ? '<button type="button" data-net-setup>New scan job</button>' : ''}</div></div>`;
    el.hidden = false;
  };
  const drawJobs = () => {
    drawGate();
    const list = data?.jobs.list;
    $('net-sby').hidden = !list || gated();
    if ($('net-sby').hidden) return;
    [...jpicked].forEach((id) => { if (!list.some((j) => j.id === id)) jpicked.delete(id); });
    $('net-newjob').hidden = !data.jobs.canMake;
    jobGrid.tools($('net-jtools'), $('net-jrows'));
    jobGrid.draw(list);
    drawJobTicks();
  };
  const drawJobTicks = () => {
    R.grid.ticks($('net-jobs'), 'netJtick', jpicked);
    $('net-jact').disabled = !jpicked.size;
    $('net-jact').dataset.tip = jpicked.size ? '' : 'Select jobs first';
    $('net-jact').querySelector('.cnt').hidden = !jpicked.size;
    $('net-jact').querySelector('.cnt').textContent = jpicked.size;
    jobGrid.recount();
  };
  const newScanJob = () => R.netjob.open({ after: () => load() });
  $('net-gate').addEventListener('click', (e) => {
    if (e.target.closest('[data-net-setup]')) newScanJob();
    else if (e.target.closest('[data-net-first]')) scanNow();
  });
  $('net-newjob').addEventListener('click', newScanJob);
  $('net-alljobs').addEventListener('click', () => { location.hash = '#jobs'; });
  $('net-jobs').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('net-jobs'), 'netJtick', jpicked);
    if (ticked !== null) {
      if (ticked) drawJobTicks();
      return;
    }
    if (e.target.closest('input, button, a')) return;
    const row = e.target.closest('[data-net-job]');
    if (row) R.jobs.show(row.dataset.netJob);
  });
  $('net-jobs').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-net-job]')) e.target.click(); });
  $('net-jact').addEventListener('click', () => {
    const jobs = () => (data?.jobs.list || []).filter((j) => jpicked.has(j.id));
    const mine = jobs().filter((j) => j.canChange);
    R.actions.open($('net-jact'), {
      items: [{ act: 'run', label: 'Run now', hint: String(mine.length), disabled: !mine.length }, { act: 'edit', label: 'Edit', disabled: jobs().length !== 1 || !mine.length },
        { act: 'on', label: 'Turn on', disabled: !mine.some((j) => !j.on) }, { act: 'off', label: 'Turn off', disabled: !jobs().some((j) => j.on) },
        '-', { act: 'delete', label: 'Delete…', hint: String(jobs().length), danger: true }],
      pick: (act) => {
        if (act === 'run') R.jobs.runNow(mine);
        else if (act === 'edit') R.jobs.edit(jobs()[0]);
        else if (act === 'on') R.jobs.turnOn(mine.filter((j) => !j.on), true);
        else if (act === 'off') R.jobs.turnOn(jobs().filter((j) => j.on), false);
        else { R.jobs.remove(jobs()); jpicked.clear(); }
      },
    });
  });
  // A job changed, ran or went (jobs.js read them again): this page reads its own again.
  document.addEventListener('rabbidlab:jobs', () => { if (R.where()[0] === 'network' && has('network.view')) live.now(); });

  // --- Settings > Lab > Network ---
  // What is scanned on a schedule is up to the scan jobs (Automation, Jobs); here are the SNMP community and Reset. A change saves at once.
  const drawSettings = () => {
    if (R.where()[0] !== 'settings' || R.where()[1] !== 'network' || !data) return;
    const n = data.jobs.list?.length;
    $('ns-jobs').textContent = !data.jobs.any ? 'There are no scan jobs, so the network is scanned only when someone selects Scan now on Network.'
      : `${n === undefined ? 'Scan jobs decide' : n === 1 ? '1 scan job decides' : `${n} scan jobs decide`} which ranges are scanned on a schedule, and how. Each is changed in Automation, Jobs.`;
    if (document.activeElement !== $('ns-community')) $('ns-community').value = data.community || 'public';
    $('ns-reset').disabled = !!data.scan;
    $('ns-reset').dataset.tip = data.scan ? 'A scan is running' : '';
  };
  const loadSettings = async () => {
    try {
      took(await get('/api/network'));
      R.say('ns-problem', '');
    } catch (e) {
      R.say('ns-problem', e.message);
    }
    drawSettings();
  };
  $('ns-community').addEventListener('change', async () => {
    try {
      took(await send('/api/network/settings', { community: $('ns-community').value.trim() || 'public' }));
      R.say('ns-problem', '');
      toast('SNMP community saved.', '');
    } catch (e) {
      if (!e.cancelled) R.say('ns-problem', e.message);
    }
    drawSettings();
  });
  // Reset: Network as it was before its first scan, after asking.
  $('ns-reset').addEventListener('click', () => {
    sure('Reset Network?', 'Every discovered device is removed from Network, with any name or type set here by hand. Nothing changes on the devices, and the computers on Devices and their clients stay. The next scan finds them again and marks none as new.', 'Reset', async () => {
      if (!await act(() => send('/api/network/reset', {}))) return;
      picked.clear();
      if (panel.is('network')) panel.close();
      drawSettings();
      toast('Network reset.', 'The next scan finds the devices again.');
    });
  });

  // On Overview (home-pages.js).
  R.homePart('net', {
    group: 'Lab', title: 'Network', icon: 'radar', about: 'The devices on your network, the newest first', can: () => has('network.view'), open: ['Network', '#network'],
    cols: ['Device', 'IP address', 'Type', 'Last seen'], none: 'No devices have been found yet.', every: 30000, read: () => get('/api/network'),
    rows: (got) => got.devices.toSorted((a, b) => b.isNew - a.isNew || Date.parse(b.first) - Date.parse(a.first))
      .map((d) => ({ id: d.id, tone: d.isNew ? 'warn' : '', icon: kindOf(d)[1], name: nameOf(d), v: [d.ip, kindOf(d)[0], d.online ? 'Now' : { at: d.last }] })),
    go: (id) => R.openNetwork(id),
  });
})();
