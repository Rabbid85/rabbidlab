// Sensors (#sensors): things Rabbid Lab checks on a timer. The top says how they are doing; below, the sensors in their groups as cards or as a table with resizable, reorderable columns. console.js shares helpers as window.RabbidLab.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, has: can, stored, listed: and, mins } = R;
  const KIND = { ping: 'Ping', port: 'Port', web: 'Web page', dns: 'DNS lookup', cert: 'Certificate', hw: 'Server hardware', nas: 'Storage', vmware: 'VMware', snmp: 'SNMP', svc: 'Windows service', disk: 'Disk space' };
  const WORD = { up: 'Up', down: 'Down', warn: 'Warning', paused: 'Paused', new: 'Pending', wait: 'Unreachable' };
  // A sensor's icon when it doesn't watch a link with one, and the badge on its corner for how it is.
  const GLYPH = { ping: 'activity', port: 'plug', web: 'globe', dns: 'search', cert: 'lock', hw: 'server', nas: 'disk', vmware: 'monitor', snmp: 'org', svc: 'gear', disk: 'disk' };
  const BADGE = { up: 'check', warn: 'alert', down: 'x', paused: 'pause', wait: 'clock', new: 'clock' };
  const TAG = { warn: 'Warning', down: 'Down', paused: 'Paused', wait: 'Unreachable', new: 'Pending' };
  const TIMED = ['ping', 'port', 'web', 'dns']; // kinds whose reply time is worth a line
  const NO_GROUP = 'No group'; // what the Group chip calls sensors in none
  const NEW_GROUP = ' new';
  let sensors = [];
  let groups = [];
  let limits = { cert: 21, space: 10 }; // what new sensors warn at
  let gather = { on: false, secs: 60 }; // one alert for several
  let lastCheck = null;
  let timer = null;

  const store = (key, value) => { try { localStorage.setItem(key, value); } catch { /* private browsing: it lasts until the page closes */ } };
  // The views in the View drop-down (viewmenu.js): key, name, icon, and a line about it.
  const VIEWS = [['cards', 'Tiles', 'view-tiles', 'A card each, with its readings.'], ['grid', 'Rows', 'view-rows', 'A list with columns to sort.'],
    ['map', 'Map', 'view-icons', 'A hexagon each, coloured by what you pick.'], ['charts', 'Charts', 'activity', 'Each one over the last hour.']];
  let view = VIEWS.some(([k]) => k === stored('rabbidlab.sensors.view')) ? stored('rabbidlab.sensors.view') : 'cards';
  let colour = stored('rabbidlab.sensors.colour') || 'state'; // what the map is coloured by

  // --- Wording ---

  const short = (iso) => {
    const s = Math.max(0, (Date.now() - new Date(iso).getTime()) / 1000);
    return s < 90 ? `${Math.round(s)} s` : s < 5400 ? `${Math.round(s / 60)} min` : s < 129600 ? `${Math.round(s / 3600)} h` : `${Math.round(s / 86400)} d`;
  };
  const long = (iso) => {
    const s = Math.max(1, (Date.now() - new Date(iso).getTime()) / 1000);
    const say1 = (n, unit) => `${n} ${unit}${n === 1 ? '' : 's'}`;
    return s < 90 ? say1(Math.round(s), 'second') : s < 5400 ? say1(Math.round(s / 60), 'minute') : s < 129600 ? say1(Math.round(s / 3600), 'hour') : say1(Math.round(s / 86400), 'day');
  };
  const check = (s) => (s.kind === 'port' ? `Port ${s.port}` : KIND[s.kind] || s.kind);
  const where = (s) => (s.kind === 'web' ? s.target.replace(/^https?:\/\//i, '').replace(/\/$/, '')
    : s.kind === 'cert' && s.port && s.port !== 443 ? `${s.target}:${s.port}` : s.kind === 'dns' && s.server ? `${s.target} on ${s.server}` : s.target);
  const ms = (n) => (n === 0 ? 'under 1 ms' : `${n} ms`);
  const days = (note) => (/(\d+) day/.exec(note || '') ? `${/(\d+) day/.exec(note)[1]} days left` : note || '');
  // A time of day, with the day when it isn't today: 3:40 PM, Fri 8:00 AM.
  const clock = (at) => {
    const d = new Date(at);
    const time = d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
    return d.toDateString() === new Date().toDateString() ? time : `${d.toLocaleDateString([], { weekday: 'short' })} ${time}`;
  };
  // When it alerts, in a few words: After 5 min, Right away, Never.
  const alertShort = (a) => (!a ? '' : a.after < 0 ? 'Never' : a.after === 0 ? 'Immediately' : `After ${a.after === 60 ? '1 hour' : `${a.after} min`}`);
  const percent = (p) => (p == null ? '' : `${p === 100 ? 100 : p.toFixed(p > 99.9 ? 2 : 1)}%`);
  const paint = (root) => {
    R.paint(root);
    root.querySelectorAll('[data-pct]').forEach((el) => { el.style.width = `${el.dataset.pct}%`; });
    root.querySelectorAll('[data-heat]').forEach((el) => el.style.setProperty('--heat', el.dataset.heat));
  };

  // The icon of the link a sensor watches, by sensor id. Read from Links when the sensors change and every few minutes.
  let faces = {};
  let facesFor = '';
  let facesAt = 0;
  const loadFaces = async () => {
    const ids = sensors.map((s) => s.id).sort().join();
    if (!can('links.view') || (ids === facesFor && Date.now() - facesAt < 300000)) return;
    facesFor = ids;
    facesAt = Date.now();
    try {
      const got = await R.get('/api/links');
      faces = Object.fromEntries((got.links || []).filter((l) => l.sensor && /^data:image\//.test(l.icon || '')).map((l) => [l.sensor, l.icon]));
      if (!tools.busy() && !snGrid.busy()) draw();
    } catch {
      // The cards keep their kind's icon.
    }
  };
  const glyph = (s) => (s.kind === 'snmp' && (s.parts || []).some((p) => p.key === 'battery') ? 'power' : GLYPH[s.kind] || 'activity');

  // The last hour of response times as a line. Checks with no reply leave a gap; the line keeps the reply colour while down.
  const line = (recent, status) => {
    const box = (inner) => `<svg class="sn-line" viewBox="0 0 300 40" preserveAspectRatio="none" aria-hidden="true">${inner}</svg>`;
    if (!recent.length || status === 'paused') return `<div class="sn-chart">${box('<path class="idle" d="M0 30H300"/>')}</div>`;
    const top = Math.max(...recent, 1) * 1.25;
    const y = (n) => 36 - (n / top) * 30;
    const step = 300 / Math.max(recent.length - 1, 1);
    let d = '';
    let open = false;
    recent.forEach((n, i) => {
      if (n < 0) {
        open = false;
        return;
      }
      d += `${open ? 'L' : 'M'}${(i * step).toFixed(1)} ${y(n).toFixed(1)}`;
      open = true;
    });
    const hue = status === 'down' || status === 'wait' ? 'up' : status;
    return `<div class="sn-chart s-${hue}">${box(`<path d="${d}"/>`)}</div>`;
  };

  // --- The top: how they are doing ---

  const drawTop = () => {
    const live = sensors.filter((s) => s.status !== 'paused');
    const down = live.filter((s) => s.status === 'down');
    const warn = live.filter((s) => s.status === 'warn');
    const fresh = live.length > 0 && live.every((s) => s.status === 'new');
    const waiting = live.filter((s) => s.status === 'wait').length;
    // In a word or two; its hint names the first that is wrong, what its check got, and what waits on it.
    const first = down[0] || warn[0];
    const others = (list) => (list.length > 1 ? ` Also: ${list.slice(1, 4).map((s) => s.name).join(', ')}${list.length > 4 ? ` and ${list.length - 4} more` : ''}.` : '');
    const [text, tone, tip] = down.length ? [`${down.length} down`, 'bad', `${first.name} went down ${first.since ? `${long(first.since)} ago` : 'just now'}. ${check(first)} to ${where(first)}: ${(first.note || 'no response').toLowerCase()}.${others(down)}`
        + (waiting ? ` ${waiting} dependent sensor${waiting === 1 ? '' : 's'} ${waiting === 1 ? 'is' : 'are'} unreachable and not alerting.` : '')]
      : warn.length ? [`${warn.length} warning${warn.length === 1 ? '' : 's'}`, 'warn', `${first.name}: ${first.note || 'needs attention'}.${others(warn)}`]
        : fresh ? ['Checking'] : live.length ? ['All up', 'ok'] : [sensors.length ? 'All paused' : ''];
    R.topState($('sn-state'), text, tone, tip);
    $('sn-answering').textContent = sensors.length ? `${live.filter((s) => s.status === 'up' || s.status === 'warn').length} of ${live.length}` : '0';
    const week = sensors.map((s) => s.up7).filter((p) => p != null);
    $('sn-week').textContent = week.length ? percent(Math.round(week.reduce((a, b) => a + b, 0) / week.length * 100) / 100) : '…';
    $('sn-last').textContent = lastCheck ? `${short(lastCheck)} ago` : '…';
  };

  // --- The Rows view's cells, one per column (columns are grid.js's) ---
  const CELL = {
    state: (s) => `<span class="state ${s.status}">${s.status === 'down' && s.since ? `Down ${short(s.since)}` : s.status === 'paused' && s.pausedUntil ? `Until ${clock(s.pausedUntil)}` : WORD[s.status] || s.status}</span>`,
    name: (s) => `<div class="nm"><span class="lic">${faces[s.id] ? `<img src="${esc(faces[s.id])}" alt="">` : svg(glyph(s))}</span><b>${esc(s.name)}</b></div>`,
    check: (s) => `<span>${esc(check(s))}${s.waits ? ` · depends on ${esc(s.waits)}` : ''}</span>`,
    where: (s) => `<span class="dim" title="${esc(where(s))}">${esc(where(s))}</span>`,
    reply: (s) => `<span class="num">${esc(s.status === 'up' || s.status === 'warn' ? (s.kind === 'cert' ? days(s.note) : ['hw', 'nas', 'vmware', 'snmp', 'svc', 'disk'].includes(s.kind) ? s.note || 'All OK' : s.ms == null ? '' : ms(s.ms)) : '')}</span>`,
    line: (s) => line(s.recent, s.status),
    up: (s) => `<span class="num">${percent(s.up7)}</span>`,
    alerts: (s) => `<span class="dim">${esc(typeOf(s.type)?.name || 'No alert')}</span>`,
  };
  // The Rows view is a data grid (grid.js): a table for each group, all sharing the same columns.
  const STATE_ORDER = { down: 0, warn: 1, wait: 2, new: 3, paused: 4, up: 5 };
  const snGrid = R.grid({
    el: $('sn-list'),
    key: 'sensors',
    // filter: the filter bar always offers a chip for it. word: what the chip lists when the cell shows more (Down 5 min).
    cols: [
      { key: 'state', label: 'State', w: 110, on: true, filter: true, get: (s) => STATE_ORDER[s.status] ?? 9, word: (s) => WORD[s.status] || s.status, cell: CELL.state },
      // Each group is its own table, so this column exists for the filter bar's Group chip (page order, No group last) and is off unless picked.
      { key: 'group', label: 'Group', w: 130, filter: true, get: (s) => (s.group ? groups.indexOf(s.group) : groups.length), word: (s) => s.group || NO_GROUP },
      // The kinds down the left are this column's chip.
      { key: 'kind', label: 'Sensor type', w: 130, filter: true, get: (s) => KIND[s.kind] || s.kind, cell: (s) => `<span>${esc(KIND[s.kind] || s.kind)}</span>` },
      { key: 'name', label: 'Sensor', w: 200, fixed: true, get: (s) => s.name, cell: CELL.name },
      { key: 'check', label: 'Check', w: 110, on: true, filter: true, get: (s) => check(s), word: (s) => check(s), cell: CELL.check },
      { key: 'where', label: 'Address', w: 170, on: true, get: (s) => where(s), cell: CELL.where },
      { key: 'reply', label: 'Response', w: 100, on: true, nofilter: true, get: (s) => s.ms ?? '', cell: CELL.reply },
      { key: 'line', label: 'Last hour', w: 200, on: true, nosort: true, nofilter: true, get: () => '', cell: CELL.line },
      { key: 'up', label: 'Uptime (7 days)', w: 90, on: true, nofilter: true, get: (s) => s.up7 ?? '', cell: CELL.up },
      { key: 'alerts', label: 'Alert type', w: 110, on: true, filter: true, get: (s) => typeOf(s.type)?.name || '', cell: CELL.alerts },
    ],
    row: (s) => ` data-open="${esc(s.id)}"`,
    rowClass: (s) => `sn s-${s.status}`,
    redraw: () => draw(),
  });
  // The filter bar above the sensors (filter.js): search, a chip per filterable column (groups too), saved filters, and the conditions dialog. It filters both views.
  const FILTER_FIELDS = [['Sensor', [
    { key: 'name', label: 'Name', type: 'text', get: (s) => s.name },
    { key: 'state', label: 'State', type: 'choice', get: (s) => WORD[s.status] || s.status },
    { key: 'group', label: 'Group', type: 'choice', get: (s) => s.group || NO_GROUP },
    { key: 'kind', label: 'Sensor type', type: 'choice', get: (s) => KIND[s.kind] || s.kind },
    { key: 'where', label: 'Address', type: 'text', get: (s) => where(s) },
    { key: 'alerts', label: 'Alert type', type: 'choice', get: (s) => typeOf(s.type)?.name || 'No alert' },
    { key: 'tags', label: 'Tags', type: 'member', get: (s) => s.tags || [] },
    { key: 'reply', label: 'Response time (ms)', type: 'number', get: (s) => s.ms },
    { key: 'up', label: 'Uptime, 7 days (%)', type: 'number', get: (s) => s.up7 },
  ]]];
  let barOn = null;
  const bar = () => (barOn ||= R.filter.bar({ el: $('sn-fbar'), key: 'sensors', grid: () => snGrid, rows: () => sensors, noun: 'sensors', fields: () => FILTER_FIELDS,
    find: (s) => [s.name, s.target, s.group, KIND[s.kind], check(s), WORD[s.status], s.note, typeOf(s.type)?.name, ...(s.tags || [])], redraw: () => draw() }));
  // The one group the Group chip shows, when it shows exactly one: where a new sensor starts.
  const oneGroup = () => {
    const picked = bar().picked('group');
    return picked.length === 1 && picked[0] !== NO_GROUP ? picked[0] : '';
  };

  // --- The sensors, in their groups ---

  // The card's one line: reply time and the week for a timed check that's up, else what the last check said.
  const said = (s) => (s.status === 'down' ? `${s.note || 'No response'}${s.since ? ` for ${long(s.since)}` : ''}`
    : s.status === 'wait' ? `Depends on ${s.waits}, which is down`
    : s.status === 'paused' ? (s.pausedUntil ? `Paused until ${clock(s.pausedUntil)}` : 'Paused until resumed')
    : s.status === 'new' ? 'Not checked yet'
    : TIMED.includes(s.kind) && s.status === 'up' && !s.invert ? [s.ms == null ? '' : ms(s.ms), s.up7 == null ? '' : `${percent(s.up7)} over 7 days`].filter(Boolean).join(' · ') || 'Up'
    : s.note || WORD[s.status]);
  const quiet = (text) => `<span class="sn-quiet">${esc(text)}</span>`;
  // The last hour of replies, smoothed. Checks with no reply leave a gap.
  const smooth = (p) => p.map((q, i) => {
    if (!i) return `M${q[0].toFixed(1)} ${q[1].toFixed(1)}`;
    const a = p[i - 2] || p[i - 1];
    const b = p[i - 1];
    const d = p[i + 1] || q;
    return `C${(b[0] + (q[0] - a[0]) / 6).toFixed(1)} ${(b[1] + (q[1] - a[1]) / 6).toFixed(1)} ${(q[0] - (d[0] - b[0]) / 6).toFixed(1)} ${(q[1] - (d[1] - b[1]) / 6).toFixed(1)} ${q[0].toFixed(1)} ${q[1].toFixed(1)}`;
  }).join('');
  const trace = (recent) => {
    if (recent.length < 2) return quiet('First checks in progress');
    const [w, h] = [300, 34];
    const got = recent.filter((n) => n >= 0);
    const top = Math.max(...got, 1) * 1.15;
    const bottom = got.length ? Math.min(...got) * 0.55 : 0;
    const step = w / (recent.length - 1);
    const at = recent.map((n, i) => [i * step, n < 0 ? null : h - 3 - ((n - bottom) / (top - bottom || 1)) * (h - 9)]);
    const runs = [[]];
    at.forEach((p) => (p[1] == null ? runs.push([]) : runs[runs.length - 1].push(p)));
    const d = runs.filter((r) => r.length > 1).map(smooth).join('');
    return `<svg class="sn-trace" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true">${d ? `<path d="${d}"/>` : ''}</svg>`;
  };
  // A server, pool, vCenter or UPS: up to four of its parts in a word or two, the full answer on hover.
  const LABEL = { health: 'Health', power: 'PSU', fans: 'Fans', temps: 'Temp', disks: 'Disks', pools: 'Pool', space: 'Free', hosts: 'Hosts', alarms: 'Alarms', uptime: 'Uptime', battery: 'Battery', iface: 'Port' };
  const POWER = { 'On line power': 'Line', 'On battery': 'Battery', 'On bypass': 'Bypass', 'No output': 'Off' };
  const word = (w) => w.charAt(0).toUpperCase() + w.slice(1).toLowerCase();
  const brief = (s, p) => {
    const t = p.now || '';
    const of = /^(\d+) of (\d+)/.exec(t);
    const free = [...t.matchAll(/(\d+) % free/g)].pop();
    const pools = t.split(' · ');
    return of ? `${of[1]}/${of[2]}`
      : p.key === 'temps' ? (/\d+ °C/.exec(t) || [t])[0]
      : p.key === 'space' && free ? `${free[1]}%`
      : p.key === 'pools' ? (pools.length === 1 ? word(pools[0].split(' ').pop()) : `${pools.length} pools`)
      : p.key === 'power' && s.kind === 'snmp' ? POWER[t] || t
      : p.key === 'battery' ? t.replace(' %', '%')
      : p.key === 'uptime' ? t.replace(/^Up /, '') : t;
  };
  // What its card shows: the parts picked in its window, in that order, or else the first four (health only when it's all there is).
  const CARD_HOLDS = 4;
  const onCard = (s) => {
    const parts = s.parts || [];
    const picked = Array.isArray(s.card) ? s.card.map((k) => parts.find((p) => p.key === k)).filter(Boolean) : [];
    return picked.length || (Array.isArray(s.card) && !s.card.length) ? picked : (parts.length > 1 ? parts.filter((p) => p.key !== 'health') : parts).slice(0, CARD_HOLDS);
  };
  const cells = (s) => {
    const parts = onCard(s);
    if (!parts.length) return quiet('Nothing picked for its card');
    return `<span class="sn-cells">${parts.map((p) => `<span class="${esc(p.state)}" title="${esc(`${p.name}: ${p.now}`)}"><small>${esc(p.key === 'power' && s.kind === 'snmp' ? 'Power' : LABEL[p.key] || p.name)}</small><b>${esc(brief(s, p))}</b></span>`).join('')}</span>`;
  };
  // What's left, as a bar: days on a certificate (of 90) or free space on a drive.
  const left = (s) => {
    const days = /(\d+) day/.exec(s.note || '');
    const free = /(\d+) % free/.exec(s.note || '');
    const pct = s.kind === 'cert' ? (days ? Math.min(100, (days[1] / 90) * 100) : /today/.test(s.note || '') ? 0 : null) : free ? Number(free[1]) : null;
    return pct == null ? null : `<span class="sn-meter"><i data-pct="${Math.max(2, Math.round(pct))}"></i></span>`;
  };
  const foot = (s) => (s.status === 'paused' ? quiet('No checks or alerts while paused')
    : s.status === 'wait' ? quiet(`Checks resume when ${s.waits} is up`)
    : s.status === 'new' ? quiet('First check in progress')
    : TIMED.includes(s.kind) ? trace(s.recent)
    : s.parts?.length ? cells(s)
    : (s.status !== 'down' && left(s)) || quiet(s.kind === 'svc' || s.kind === 'disk' ? `Checked by the client on ${s.target}` : where(s)));
  const card = (s) => `<div class="ltile sn-card s-${s.status}" data-open="${esc(s.id)}"${can('sensors.edit') ? ` draggable="true" data-drag="${esc(s.id)}"` : ''}>`
    + `<button type="button" class="lgo" aria-label="${esc(s.name)}" title="${esc(`${s.name} · ${check(s)} · ${where(s)}`)}">`
    + `<span class="sn-face${faces[s.id] ? '' : ' glyph'}">${faces[s.id] ? `<img src="${esc(faces[s.id])}" alt="">` : svg(glyph(s))}<i class="sn-badge">${svg(BADGE[s.status] || 'check')}</i></span>`
    + `<span class="sn-main"><span class="sn-title"><b>${esc(s.name)}</b>${TAG[s.status] ? `<em>${TAG[s.status]}</em>` : ''}</span>`
    + `<small>${esc(said(s))}</small><span class="sn-foot">${foot(s)}</span></span></button></div>`;

  // --- Map: a hexagon each, in its group, coloured by its state or by one of the numbers sensors report ---

  const latest = (s, key) => s.series?.[key]?.at(-1) ?? null;
  // What the map can be coloured by besides state: key, name, a sensor's number for it (null when it does not report one), how hot that is from 0 to 100, how it reads, and the two ends of its scale.
  const COLOURS = [
    ['ms', 'Response time', (s) => (TIMED.includes(s.kind) && s.ms != null ? s.ms : null), (n) => Math.min(100, (Math.log10(n + 1) / 3) * 100), (n) => ms(n), 'Fast', 'Slow'],
    ['temps', 'Temperature', (s) => latest(s, 'temps'), (n) => Math.max(0, Math.min(100, ((n - 20) / 60) * 100)), (n) => `${Math.round(n)} °C`, 'Cool', 'Hot'],
    ['space', 'Free space', (s) => latest(s, 'space'), (n) => 100 - n, (n) => `${Math.round(n)}% free`, 'Most free', 'Least free'],
    ['battery', 'Battery', (s) => latest(s, 'battery'), (n) => 100 - n, (n) => `${Math.round(n)}%`, 'Full', 'Empty'],
  ];
  const heat = (n) => `hsl(${Math.round(140 - n * 1.35)} 62% ${Math.round(34 + n * 0.08)}%)`;
  const hex = (s, by) => {
    const c = COLOURS.find(([k]) => k === by);
    const n = c && ['up', 'warn'].includes(s.status) ? c[2](s) : null;
    const says = !c ? WORD[s.status] : n != null ? c[4](n) : ['up', 'warn'].includes(s.status) ? 'Not reported' : 'No reading';
    return `<button type="button" class="sn-hex ${!c ? `s-${s.status}` : n == null ? 'none' : 'heat'}" data-open="${esc(s.id)}"${n == null ? '' : ` data-heat="${heat(c[3](n))}"`} data-tip="${esc(s.name)}">`
      + `<span><b>${esc(s.name)}</b><small>${esc(says)}</small></span></button>`;
  };
  // Colour by, over the map: State, then each number at least one sensor reports. Drawn again only when it changes, so the open list is not shut by a refresh.
  let mapBar = '';
  const drawMapBar = () => {
    const el = $('sn-mapbar');
    el.hidden = view !== 'map' || !sensors.length;
    if (el.hidden) return;
    const has = COLOURS.filter(([, , of]) => sensors.some((s) => of(s) != null));
    const c = has.find(([k]) => k === colour);
    if (!c) colour = 'state';
    const html = `<label for="sn-colour">Colour by</label><select id="sn-colour"><option value="state">State</option>${has.map(([k, name]) => `<option value="${k}"${k === colour ? ' selected' : ''}>${name}</option>`).join('')}</select>`
      + `<span class="sn-legend">${c ? `${c[5]}<i class="ramp"></i>${c[6]}<i class="none"></i>Not reported` : '<i class="s-up"></i>Up<i class="s-warn"></i>Warning<i class="s-down"></i>Down<i class="none"></i>Paused or pending'}</span>`;
    if (html !== mapBar) el.innerHTML = mapBar = html;
  };

  // --- Charts: each sensor a row of small charts over the last hour: its reply time, and each number its parts report ---

  const CHARTED = [['temps', 'Temperature', (n) => `${Math.round(n)} °C`], ['space', 'Free space', (n) => `${Math.round(n)}%`], ['battery', 'Battery', (n) => `${Math.round(n)}%`]];
  // One chart: what it is, what it is now, and its line over a filled area. A check with no reading leaves a gap.
  const area = (label, now, points, level) => {
    // Drawn between a little under its lowest and a little over its highest, so a reading that barely moves still shows which way.
    const got = points.filter((n) => n != null);
    const [low, high] = [Math.min(...got), Math.max(...got)];
    const pad = (high - low) * 0.6 || high * 0.1 || 1;
    const [bottom, top] = [Math.max(0, low - pad), high + pad];
    const step = 160 / Math.max(points.length - 1, 1);
    const runs = [[]];
    points.forEach((n, i) => (n == null ? runs.push([]) : runs.at(-1).push(`${(i * step).toFixed(1)},${(38 - ((n - bottom) / (top - bottom)) * 34).toFixed(1)}`)));

    return `<div class="sn-area${level ? ` ${level}` : ''}"><span>${esc(label)} <b>${esc(now)}</b></span><svg viewBox="0 0 160 40" preserveAspectRatio="none" aria-hidden="true">`
      + `${runs.filter((r) => r.length > 1).map((r) => `<path class="a" d="M${r[0].split(',')[0]},40 L${r.join(' L')} L${r.at(-1).split(',')[0]},40 Z"/><path class="l" d="M${r.join(' L')}"/>`).join('')}</svg></div>`;
  };
  const areas = (s) => {
    const out = [];
    if (TIMED.includes(s.kind) && s.recent.filter((n) => n >= 0).length > 1) {
      out.push(area('Response', s.status === 'down' || s.ms == null ? 'No reply' : ms(s.ms), s.recent.map((n) => (n < 0 ? null : n)), s.status === 'down' ? 'bad' : s.status === 'warn' ? 'warn' : ''));
    }
    CHARTED.forEach(([k, name, reads]) => {
      const v = s.series?.[k] || [];
      const state = (s.parts || []).find((p) => p.key === k)?.state;
      if (v.length > 1) out.push(area(name, reads(v.at(-1)), v, state === 'bad' ? 'bad' : state === 'warn' ? 'warn' : ''));
    });
    return out.join('') || quiet(s.parts?.length ? `Reports words only: ${onCard(s).map((p) => `${LABEL[p.key] || p.name} ${brief(s, p)}`).join(', ')}` : said(s));
  };
  const crow = (s) => `<div class="sn-crow s-${s.status}" data-open="${esc(s.id)}"><button type="button" class="sn-cname" aria-label="${esc(s.name)}">`
    + `<span class="sn-face${faces[s.id] ? '' : ' glyph'}">${faces[s.id] ? `<img src="${esc(faces[s.id])}" alt="">` : svg(glyph(s))}<i class="sn-badge">${svg(BADGE[s.status] || 'check')}</i></span>`
    + `<span class="sn-main"><span class="sn-title"><b>${esc(s.name)}</b>${TAG[s.status] ? `<em>${TAG[s.status]}</em>` : ''}</span><small>${esc(`${check(s)} · ${where(s)}`)}</small></span></button>`
    + `<span class="sn-areas">${areas(s)}</span></div>`;

  // A group's sensors in a view: tiles, the grid's rows, hexagons or charts.
  const inView = (k, list) => (k === 'grid' ? snGrid.table(list) : k === 'map' ? `<div class="sn-hexes">${list.map((s) => hex(s, colour)).join('')}</div>`
    : k === 'charts' ? `<div class="sn-crows">${list.map(crow).join('')}</div>` : `<div class="ltiles sn-tiles">${list.map(card).join('')}</div>`);
  // For a view's picture in the View drop-down: the group with the most sensors drawn that way, then made small. Rows are sketched, so the real grid is left alone.
  const mini = (k) => {
    const list = [...groups, ''].map((g) => sensors.filter((s) => (s.group || '') === g)).reduce((a, b) => (b.length > a.length ? b : a), []).slice(0, k === 'charts' ? 4 : 8);
    return `<div class="sn-scale">${k !== 'grid' ? inView(k, list) : `<div class="sn-minirows">${list.map((s) => `<div class="s-${s.status}"><b>${esc(s.name)}</b><span>${esc(check(s))}</span><span>${esc(WORD[s.status])}</span></div>`).join('')}</div>`}</div>`;
  };

  // Down the left as Devices has it: Sensors with its views set in under it (every one, each state, each kind it has), then the gear's tools. A view is the filter bar's State or Sensor type chip.
  const SIDE_STATES = [['Up', ''], ['Warning', 'amber'], ['Down', 'red'], ['Paused', '']];
  const drawNav = () => {
    const nav = $('sn-nav');
    nav.hidden = !sensors.length;
    if (!sensors.length) return;
    const st = bar().picked('state');
    const kd = bar().picked('kind');
    const n = (test) => sensors.filter(test).length;
    const line = (key, label, count, tone, on) => `<a href="#sensors" data-sn-side="${esc(key)}"${on ? ' aria-current="page"' : ''}><span class="nm">${esc(label)}</span><small class="${count && tone ? `tone ${tone}` : ''}">${count}</small></a>`;
    const kinds = Object.keys(KIND).filter((k) => sensors.some((s) => s.kind === k));
    const tool = (href, ic, label) => `<a href="${href}">${svg(ic)}<span>${label}</span></a>`;
    const tools2 = [can('sensors.alerts') ? tool('#settings/alerts', 'alert', 'Alert rules') + tool('#settings/notifications', 'bell', 'Notifications') : '', can('sensors.edit') ? tool('#settings/sensors', 'key', 'Saved credentials') : ''].join('');
    nav.innerHTML = `<p class="rail-label">Browse</p><a href="#sensors" data-sn-side="all" aria-current="page">${svg('activity')}<span>Sensors</span><small>${sensors.length}</small></a>`
      + `<div class="dkids">${line('all', 'All sensors', sensors.length, '', !st.length && !kd.length)}`
      + SIDE_STATES.map(([w, tone]) => line(`state:${w}`, w, n((s) => WORD[s.status] === w), tone, !kd.length && st.length === 1 && st[0] === w)).join('')
      + (kinds.length > 1 ? `<i></i>${kinds.map((k) => line(`kind:${KIND[k]}`, KIND[k], n((s) => s.kind === k), '', !st.length && kd.length === 1 && kd[0] === KIND[k])).join('')}` : '')
      + `</div>${tools2 ? `<p class="rail-label">Tools</p>${tools2}` : ''}`;
  };
  $('sn-nav').addEventListener('click', (e) => {
    const a = e.target.closest('[data-sn-side]');
    if (!a) return;
    e.preventDefault();
    const [chip, value] = a.dataset.snSide.split(':');
    bar().pick('state', chip === 'state' ? [value] : []);
    bar().pick('kind', chip === 'kind' ? [value] : []);
  });

  const draw = () => {
    drawTop();
    drawNav();
    $('sn-tools').classList.toggle('bare', !sensors.length && !groups.length); // only the gear: the empty card has Add
    $('sn-fbar').hidden = !sensors.length;
    viewPick.draw();
    drawMapBar();
    const find = bar().any(); // the filter bar narrows the page
    const shown = sensors.filter(bar().test());
    bar().draw();
    // Every group in order, empty ones too unless a search is active. Ungrouped sensors go last.
    const by = [...groups, ''].map((g) => [g, shown.filter((s) => (s.group || '') === g)])
      .filter(([g, list]) => list.length || (g && !find));
    $('sn-list').innerHTML = by.map(([g, list]) => `<section class="lgroup" data-name="${esc(g)}">${groups.length ? tools.heading(g, list.length) : ''}`
      + (!list.length ? `<p class="hint lnone">No sensors in this group yet.${can('sensors.edit') ? ` <button type="button" class="link" data-addto="${esc(g)}">Add a sensor</button>` : ''}</p>`
        : inView(view, list))
      + '</section>').join('')
      || (sensors.length ? '<p class="hint">No sensors match the filter.</p>' : '');
    if (!find) $('sn-list').insertAdjacentHTML('beforeend', tools.out(by.some(([g]) => !g)));
    tools.settle();
    $('sn-empty').hidden = sensors.length > 0 || groups.length > 0;
    paint($('sn-list'));
  };

  // The server's response to a read or a change: sensors and groups in order, when new sensors alert, and gathering.
  let answered = null; // that answer as it came, for the Overview and for telling what changed
  const take = (answer) => {
    answered = answer;
    sensors = answer.sensors;
    groups = answer.groups || [];
    types = answer.types || types;
    startType = answer.startType || startType;
    limits = answer.limits || limits;
    gather = answer.gather || gather;
    lastCheck = answer.last;
    loadFaces();
  };
  R.sensorsNow = () => answered;
  const refresh = async () => {
    try {
      take(await R.get('/api/sensors'));
      say('sn-problem', '');
    } catch (err) {
      answered = null; // the next read that works draws, and takes the box away
      say('sn-problem', err.message);
    }
    // Not under a drag, a column being sized or a name being typed: it catches up on the next read.
    if (!tools.busy() && !snGrid.busy()) draw();
  };
  // Off the page only the rail's dot needs them: no box saying why when it fails, and only the top drawn.
  const quietly = async () => {
    try {
      take(await R.get('/api/sensors'));
      drawTop();
    } catch {
      // The dot stays as it was.
    }
  };
  const tools = R.groupTools($('sn-list'), {
    api: '/api/sensors/groups',
    thing: 'sensor',
    problem: 'sn-problem',
    can: () => can('sensors.edit'),
    names: () => groups,
    order: (names) => { groups = names; },
    count: (name) => sensors.filter((s) => s.group === name).length,
    // A sensor dragged into another group, or out of them all: shown there straight away, then saved.
    move: async (id, to) => {
      const s = sensors.find((x) => x.id === id);
      if (!s) return draw();
      s.group = to || null;
      draw();
      try {
        take(await R.send(`/api/sensors/${encodeURIComponent(id)}/move`, { group: to }));
        say('sn-problem', '');
      } catch (err) {
        say('sn-problem', err.message);
      }
      draw();
    },
    take,
    draw,
    // A group picked in the Group chip stays picked under its new name.
    renamed: (name, to) => {
      bar().rename('group', name, to);
      draw();
    },
  });
  $('sn-newgroup').addEventListener('click', tools.create);
  // The View drop-down (viewmenu.js), and Colour by over the map. Both are kept in this browser.
  const viewPick = R.viewMenu({ button: $('sn-view'), menu: $('sn-view-menu'), views: () => VIEWS, now: () => view, mini, painted: paint,
    pick: (k) => { view = k; store('rabbidlab.sensors.view', k); draw(); } });
  $('sn-mapbar').addEventListener('change', (e) => {
    if (e.target.id !== 'sn-colour') return;
    colour = e.target.value;
    store('rabbidlab.sensors.colour', colour);
    draw();
  });


  // --- One sensor, in a window: its name and state along the top with one Actions and the ×, its parts down the left (what it reports, how it is doing, about it, its card), the one open at the right ---

  let showing = null; // the sensor in the window
  let shown = null; // its answer: uptime and events
  let svTab = ''; // the part open; '' for the first
  const EVENT = { down: ['Down', 's-down'], up: ['Up', 's-up'], warn: ['Warning', 's-warn'], email: ['Alert sent', 's-new'], problem: ['Alert failed', 's-down'],
    pause: ['Paused', 's-paused'], resume: ['Resumed', 's-new'] };
  const EVERY = { 30: 'Every 30 seconds', 60: 'Every minute', 300: 'Every 5 minutes', 3600: 'Every hour' };
  const PART_TONE = { warn: 'amber', bad: 'red' };
  // What depends on a sensor, directly or through others.
  const behindOf = (id) => {
    const found = [];
    const next = [id];
    while (next.length) {
      const at = next.shift();
      sensors.filter((x) => x.dependsOn === at && x.id !== id && !found.includes(x)).forEach((x) => {
        found.push(x);
        next.push(x.id);
      });
    }
    return found;
  };
  // How full or how many, for a bar: a percentage it says, the free share of a drive, or so many of so many.
  const pctOf = (p) => {
    const t = p.now || '';
    const free = [...t.matchAll(/(\d+) % free/g)].pop();
    const lead = /^(\d+(?:\.\d+)?) ?%/.exec(t);
    const of = /^(\d+) of (\d+)/.exec(t);
    return free ? Number(free[1]) : lead ? Math.min(100, Number(lead[1])) : of && Number(of[2]) ? Math.round((100 * of[1]) / of[2]) : null;
  };
  const worst = (parts) => (parts.some((p) => p.state === 'bad') ? 'bad' : parts.some((p) => p.state === 'warn') ? 'warn' : '');
  // Its parts down the left: what it reports and its card only for a sensor that reports parts.
  const svParts = (s) => [
    ...(s.parts?.length ? [['reads', 'activity', 'What it reports', s.parts.length, PART_TONE[worst(s.parts)] || '']] : []),
    ['now', 'history', 'Status', '', ''],
    ['about', 'info', 'About it', '', ''],
    ...(s.parts?.length ? [['card', 'view-tiles', 'On its card', `${onCard(s).length} of ${CARD_HOLDS}`, '']] : []),
  ];
  const svRow = (p, end = '') => {
    const pct = pctOf(p);
    return `<div class="sv-row ${esc(p.state)}"><em>${esc(p.name)}</em>${pct == null ? '<span></span>' : `<span class="sn-meter"><i data-pct="${Math.max(2, Math.round(pct))}"></i></span>`}`
      + `<b title="${esc(p.now)}">${esc(p.now)}</b>${end}</div>`;
  };
  // How it is doing: what it waits on and what waits on it, its state, its numbers, the last hour and what happened.
  const svStatus = (s, d) => {
    const a = s.alert;
    const mine = sensors.filter((x) => x.dependsOn === s.id).map((x) => x.name);
    const above = sensors.find((x) => x.id === s.dependsOn);
    const deps = (above ? `<p>${svg('link')}<span>Depends on <b>${esc(above.name)}</b>. While that sensor is down, this one shows as Unreachable and does not alert.</span></p>` : '')
      + (mine.length ? `<p>${svg('link')}<span><b>${esc(and(mine))}</b> depend${mine.length === 1 ? 's' : ''} on this sensor. While this sensor is down, ${mine.length === 1 ? 'that sensor does' : 'those sensors do'} not alert.</span></p>` : '');
    const state = s.status === 'down' ? `Down for ${s.since ? long(s.since) : 'a moment'}` : s.status === 'wait' ? `Unreachable (${s.waits} is down)`
      : s.status === 'up' ? `Up${s.since ? ` for ${long(s.since)}` : ''}` : s.status === 'warn' ? 'Needs attention'
        : s.status === 'paused' ? (s.pausedUntil ? `Paused until ${clock(s.pausedUntil)}` : 'Paused') : 'Not checked yet';
    const alerted = s.status !== 'down' ? '' : d.alerted ? `Alert sent ${R.when(d.alerted)}` : a.after < 0 ? 'Alerts are disabled' : a.after ? `Alerts after ${a.after === 60 ? '1 hour' : `${a.after} minutes`} down` : 'Alerts immediately';
    const note = s.status === 'paused' ? `Checks and alerts are paused.${s.pausedUntil ? ' Resumes automatically.' : ''}`
      : s.status === 'wait' ? `${s.note || 'No response'}. No alert is sent while ${s.waits} is down. If this sensor is still down when ${s.waits} is back up, an alert is sent then.`
        : `${[s.note, s.checked ? `Last checked ${short(s.checked)} ago` : '', alerted].filter(Boolean).join('. ')}.`;
    const took = s.status === 'up' || s.status === 'warn' ? (s.kind === 'cert' ? days(s.note) : s.ms == null ? '-' : ms(s.ms)) : '-';
    return (deps ? `<div class="sv-deps">${deps}</div>` : '')
      + `<div class="sv-now s-${esc(s.status)}"><span class="big-ic">${svg('activity')}</span><div><b>${esc(state)}</b><span>${esc(note)}</span></div></div>`
      + `<div class="sv-stats"><div><b>${esc(took)}</b><span>Response time</span></div><div><b>${esc(percent(d.up24) || '-')}</b><span>Uptime (24 hours)</span></div><div><b>${esc(percent(d.up7) || '-')}</b><span>Uptime (7 days)</span></div></div>`
      + `<div class="sv-chart"><h3>Response time (last hour)</h3>${line(s.recent, s.status)}</div>`
      + (d.events.length ? `<div class="rows sv-events">${d.events.slice(0, 40).map((e) => `<div class="row still ${(EVENT[e.what] || ['', ''])[1]}"><time>${esc(R.when(e.at))}</time>`
        + `<span class="t"><b>${esc((EVENT[e.what] || [e.what])[0])}</b><span>${esc(e.text)}</span></span></div>`).join('')}</div>` : '');
  };
  const svAbout = (s) => {
    const a = s.alert;
    const above = sensors.find((x) => x.id === s.dependsOn);
    const rows = [['Check', check(s)], ['Address', where(s)], ['Checked', EVERY[s.every] || `Every ${s.every} seconds`],
      ['Alerts', a.after < 0 ? 'No alerts' : `${typeOf(s.type)?.name || 'Alert'}, ${alertShort(a).toLowerCase()}`], above && ['Depends on', above.name],
      ['Group', s.group || NO_GROUP], s.tags?.length && ['Tags', s.tags.join(', ')], s.checked && ['Last checked', `${long(s.checked)} ago`]].filter(Boolean);
    return `<ul class="does sv-does">${rows.map(([k, v]) => `<li><b>${esc(k)}</b><span>${esc(v)}</span></li>`).join('')}</ul>`;
  };
  // Its card: the four places in order, each with its arrows and its cross; under them the rest, each with Put on its card. Its card as the page shows it beside them.
  const svCard = (s) => {
    const on = onCard(s);
    const may = can('sensors.edit');
    const rest = (s.parts || []).filter((p) => !on.includes(p));
    const place = (p, i) => (!p ? `<div class="sv-place free"><i>${i + 1}</i><em>Empty</em></div>`
      : `<div class="sv-place ${esc(p.state)}"><i>${i + 1}</i><em>${esc(p.name)}</em><b title="${esc(p.now)}">${esc(brief(s, p))}</b>${!may ? '' : '<span class="sv-place-do">'
        + `<button type="button" class="icon" data-sv-move="${esc(p.key)}" data-by="-1" aria-label="Move up" data-tip="Move up"${i ? '' : ' disabled'}>${svg('chevron-up')}</button>`
        + `<button type="button" class="icon" data-sv-move="${esc(p.key)}" data-by="1" aria-label="Move down" data-tip="Move down"${i < on.length - 1 ? '' : ' disabled'}>${svg('chevron-down')}</button>`
        + `<button type="button" class="icon" data-sv-off="${esc(p.key)}" aria-label="Take off its card" data-tip="Take off its card">${svg('x')}</button></span>`}</div>`);
    const full = on.length >= CARD_HOLDS;
    const kin = sensors.filter((x) => x.kind === s.kind).length;
    return `<div class="sv-cardpane"><div><p class="sv-rule"><span>On its card, in this order</span></p>${Array.from({ length: CARD_HOLDS }, (x, i) => place(on[i], i)).join('')}`
      + `<p class="sv-rule"><span>Everything else it reports</span></p>${rest.map((p) => svRow(p, !may ? '' : `<button type="button" class="small" data-sv-on="${esc(p.key)}"${full ? ' disabled' : ''}>Put on its card</button>`)).join('')
        || '<p class="hint">All of it is on its card.</p>'}${may && full && rest.length ? `<p class="hint">A card shows ${CARD_HOLDS}. Take one off to put another on.</p>` : ''}</div>`
      + `<div class="sv-cardside"><p class="sv-cap">Its card on the page</p><div class="ltiles sn-tiles sv-prev" inert>${card(s)}</div>`
      + (may && kin > 1 ? `<button type="button" class="small" data-sv-same>Same for every ${esc(KIND[s.kind] || s.kind)} sensor</button>` : '') + '</div></div>';
  };
  const svDraw = () => {
    const s = showing;
    const parts = svParts(s);
    const was = $('sv-pane').dataset.tab;
    if (!parts.some(([k]) => k === svTab)) [[svTab]] = parts;
    $('sv-title').textContent = s.name;
    $('sv-what').innerHTML = `<b class="s-${esc(s.status)}">${esc(WORD[s.status] || s.status)}</b><span>${esc([check(s), where(s), s.checked ? `Checked ${short(s.checked)} ago` : ''].filter(Boolean).join(' · '))}</span>`;
    $('sv-nav').innerHTML = parts.map(([k, ic, label, n, tone]) => `<button type="button" data-sv-tab="${k}" aria-current="${k === svTab}">${svg(ic)}<span>${esc(label)}</span>`
      + `${n === '' ? '' : `<small${tone ? ` class="tone ${tone}"` : ''}>${esc(String(n))}</small>`}</button>`).join('');
    const top = was === svTab ? $('sv-pane').scrollTop : 0;
    $('sv-pane').dataset.tab = svTab;
    $('sv-pane').innerHTML = `<h3 class="sv-h">${esc(parts.find(([k]) => k === svTab)[2])}</h3>`
      + (svTab === 'reads' ? `<div class="sv-rows">${s.parts.map((p) => svRow(p)).join('')}</div>` : svTab === 'about' ? svAbout(s) : svTab === 'card' ? svCard(s) : svStatus(s, shown));
    $('sv-pane').scrollTop = top;
    paint($('sv-pane'));
  };
  const shutMenu = () => {
    $('sv-menu').hidden = true;
    $('sv-acts').setAttribute('aria-expanded', 'false');
  };
  const open = async (id) => {
    say('sv-problem', '');
    try {
      const d = await R.get(`/api/sensors/${encodeURIComponent(id)}`);
      if (showing?.id !== d.sensor.id) svTab = '';
      showing = d.sensor;
      shown = d;
      shutMenu();
      svDraw();
      if (!$('sview-dialog').open) $('sview-dialog').showModal();
    } catch (err) {
      say('sn-problem', err.message);
    }
  };
  // Pause and Check now answer with every sensor; the window then reads its own again.
  const act = async (path, body) => {
    if (!showing) return;
    const id = showing.id;
    try {
      take(await R.send(`/api/sensors/${encodeURIComponent(id)}/${path}`, body));
      draw();
      await open(id);
    } catch (err) {
      say('sv-problem', err.message);
    }
  };
  // What its card shows: changed here and on the page at once, then saved. With same, every sensor of its kind shows the same, where it reports them.
  const cardTo = async (keys, same = false) => {
    const id = showing.id;
    const kind = showing.kind;
    for (const x of [showing, ...sensors.filter((y) => y.id === id || (same && y.kind === kind))]) x.card = [...keys];
    svDraw();
    draw();
    try {
      take(await R.send(`/api/sensors/${encodeURIComponent(id)}/card`, { keys, same }));
      say('sv-problem', '');
      if (same) R.toast('Cards changed.', `Every ${KIND[kind] || kind} sensor shows the same, where it reports them.`);
    } catch (err) {
      say('sv-problem', err.message);
      await refresh();
      showing = sensors.find((x) => x.id === id) || showing;
    }
    draw();
    if ($('sview-dialog').open && showing.id === id) svDraw();
  };
  // Send a test alert: this sensor's real alert, marked as a test, to its channels. The toast says where it went.
  const testAlert = async () => {
    const id = showing.id;
    R.doing($('sv-acts'), 'Sending');
    try {
      const r = await R.send(`/api/sensors/${encodeURIComponent(id)}/test`, {});
      if (r.went.length) R.toast('Test alert sent.', `Sent to ${and(r.went)}.${r.failed.length ? ` ${r.failed.join(' ')}` : ''}`, { tone: r.failed.length ? 'warn' : '' });
      else R.toast('Could not send the test alert.', r.failed.join(' '), { tone: 'warn' });
      if ($('sview-dialog').open && showing?.id === id) await open(id);
    } catch (err) {
      R.toast('Could not send the test alert.', err.message, { tone: 'warn' });
    }
    R.doing($('sv-acts'));
  };
  // Actions: Check now, Pause or Resume, Send a test alert and Edit, as this person may.
  const menuItem = (k, ic, label, end = '') => `<button type="button" role="menuitem" data-sv-do="${k}">${svg(ic)}<span>${label}</span>${end}</button>`;
  const openMenu = () => {
    const s = showing;
    $('sv-menu').innerHTML = [can('sensors.edit') ? menuItem('check', 'refresh', 'Check now') : '',
      can('sensors.edit') ? (s.paused ? menuItem('resume', 'play', 'Resume') : menuItem('pause', 'pause', 'Pause', svg('right', 'go'))) : '',
      can('sensors.alerts') ? menuItem('test', 'bell', 'Send a test alert') : '',
      can('sensors.edit') ? `<hr>${menuItem('edit', 'edit', 'Edit')}` : ''].join('');
    $('sv-menu').hidden = false;
    $('sv-acts').setAttribute('aria-expanded', 'true');
    $('sv-menu').querySelector('button')?.focus();
  };
  // Pause asks for how long, showing when each option would end; dependents can be paused with it.
  const pauseMenu = () => {
    const t = Date.now();
    const eight = new Date();
    eight.setDate(eight.getDate() + 1);
    eight.setHours(8, 0, 0, 0);
    const deps = behindOf(showing.id).filter((x) => x.status !== 'paused');
    $('sv-menu').innerHTML = `<span class="sv-menu-h">Pause ${esc(showing.name)}</span>`
      + [[15, 'For 15 minutes'], [60, 'For 1 hour'], [240, 'For 4 hours'], [Math.ceil((eight - t) / 60000), 'Until 8:00 AM tomorrow', eight], [0, 'Until resumed']]
        .map(([m, text, end]) => `<button type="button" role="menuitem" data-mins="${m}"><span>${text}</span>${m ? `<small>${esc(clock(end || t + m * 60000))}</small>` : ''}</button>`).join('')
      + (deps.length ? `<label class="sv-menu-all"><input type="checkbox" id="sv-menu-deps" checked> Also pause ${deps.length === 1 ? 'the dependent sensor' : `${deps.length} dependent sensors`}</label>` : '');
    $('sv-menu').querySelector('button')?.focus();
  };
  $('sv-menu').addEventListener('click', async (e) => {
    const m = e.target.closest('[data-mins]');
    if (m) {
      const minutes = Number(m.dataset.mins) || null;
      const dependents = !!$('sv-menu-deps')?.checked;
      shutMenu();
      act('pause', { paused: true, minutes, dependents });
      return;
    }
    const b = e.target.closest('[data-sv-do]');
    if (!b) return;
    const what = b.dataset.svDo;
    if (what === 'pause') return pauseMenu();
    shutMenu();
    if (what === 'resume') act('pause', { paused: false });
    if (what === 'test') testAlert();
    if (what === 'edit') {
      $('sview-dialog').close();
      edit(showing);
    }
    if (what === 'check') {
      R.doing($('sv-acts'), 'Checking');
      await act('check', {});
      R.doing($('sv-acts'));
    }
  });
  document.addEventListener('click', (e) => {
    const b = e.target.closest('#page-sensors [data-open]');
    if (!b) return;
    e.preventDefault();
    open(b.dataset.open);
  });
  $('sview-dialog').addEventListener('click', (e) => {
    const t = e.target;
    if (t.closest('#sv-close')) return $('sview-dialog').close();
    if (t.closest('#sv-acts')) return $('sv-menu').hidden ? openMenu() : shutMenu();
    if (!$('sv-menu').hidden && t.isConnected && !t.closest('#sv-menu')) shutMenu(); // a line of the menu redrawn under the click (Pause's times) keeps it open
    const tab = t.closest('[data-sv-tab]');
    if (tab) {
      svTab = tab.dataset.svTab;
      return svDraw();
    }
    const keys = onCard(showing).map((p) => p.key);
    const mv = t.closest('[data-sv-move]');
    if (mv) {
      const i = keys.indexOf(mv.dataset.svMove);
      const j = i + Number(mv.dataset.by);
      if (i < 0 || j < 0 || j >= keys.length) return;
      [keys[i], keys[j]] = [keys[j], keys[i]];
      return cardTo(keys);
    }
    const off = t.closest('[data-sv-off]');
    if (off) return cardTo(keys.filter((k) => k !== off.dataset.svOff));
    const on = t.closest('[data-sv-on]');
    if (on && keys.length < CARD_HOLDS) return cardTo([...keys, on.dataset.svOn]);
    if (t.closest('[data-sv-same]')) cardTo(keys, true);
  });
  $('sview-dialog').addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || $('sv-menu').hidden) return;
    e.preventDefault(); // closes the menu, not the window
    shutMenu();
    $('sv-acts').focus();
  });
  $('sview-dialog').addEventListener('close', () => {
    shutMenu();
    svTab = '';
  });

  // --- Add or edit one: the kinds of check down the left, the selected one's fields beside them ---

  let editing = null; // the sensor being changed, or null for a new one
  let kind = 'ping';
  const vals = {}; // what has been typed, kept while the kind changes
  const GROUPS = [['answer', 'Availability'], ['health', 'Health'], ['seat', 'On a computer']];
  const TYPES = [
    { id: 'ping', g: 'answer', icon: 'activity', about: 'Responds to ping.' },
    { id: 'port', g: 'answer', icon: 'plug', about: 'A TCP port is open.' },
    { id: 'web', g: 'answer', icon: 'globe', about: 'The page responds with the expected content.' },
    { id: 'dns', g: 'answer', icon: 'search', about: 'A name resolves to the expected address.' },
    { id: 'cert', g: 'answer', icon: 'lock', about: 'Days until a certificate expires.' },
    { id: 'hw', g: 'health', icon: 'server', about: 'iDRAC, iLO or Supermicro over Redfish: power supplies, fans, temperature and disks.', signs: true },
    { id: 'nas', g: 'health', icon: 'disk', about: 'TrueNAS or Synology: pool health, disks and free space.', signs: true },
    { id: 'vmware', g: 'health', icon: 'monitor', about: 'ESXi or vCenter: hosts connected, datastore free space and triggered alarms.', signs: true },
    { id: 'snmp', g: 'health', icon: 'org', about: 'Switches, UPS units and printers: one value you select, such as a UPS battery or a switch port.', signs: true },
    { id: 'svc', g: 'seat', icon: 'gear', about: 'A Windows service is running, checked by the client on that computer.' },
    { id: 'disk', g: 'seat', icon: 'disk', about: 'Free space on a drive of a computer in Devices, checked by its client.' },
  ];
  // The fields, in the console's form markup; each keeps its value in vals under its key.
  const wide = (on) => (on ? ' class="wide"' : '');
  const field = (key, label, o = {}) => `<div${wide(o.wide)}><label for="sd-f-${key}">${label}</label><input id="sd-f-${key}" data-f="${key}"`
    + `${o.type ? ` type="${o.type}"` : ''}${o.num ? ' inputmode="numeric"' : ''} maxlength="${o.max || 300}" placeholder="${esc(o.ph || '')}" value="${esc(vals[key] ?? '')}" autocomplete="off" spellcheck="false"></div>`;
  const choice = (key, label, items, o = {}) => `<div${wide(o.wide)}><label for="sd-f-${key}">${label}</label><select id="sd-f-${key}" data-f="${key}">`
    + items.map(([v, text]) => `<option value="${esc(v)}"${String(vals[key] ?? o.value) === String(v) ? ' selected' : ''}>${esc(text)}</option>`).join('') + '</select></div>';
  const picks = (key, label, items) => `<div class="wide"><label>${label}</label><div class="seg sn-seg">`
    + items.map(([v, text]) => `<button type="button" data-f="${key}" data-v="${esc(v)}" aria-pressed="${(vals[key] || '') === v}">${esc(text)}</button>`).join('') + '</div></div>';
  // Credentials: a saved set picked, or a new one typed and saved with the sensor.
  const NEW_LOGIN = ' new';
  let logins = [];
  // Credential kind this sensor takes: API key for TrueNAS, community or v3 user for SNMP, else username and password.
  const loginKind = () => (kind === 'nas' && vals.product !== 'synology' ? 'key' : kind === 'snmp' ? (vals.snmpVersion === 'v3' ? 'snmpv3' : 'community') : 'user');
  const NEW_NAME = { user: 'New credentials…', key: 'New API key…', community: 'New community…', snmpv3: 'New SNMPv3 user…' };
  const signIn = (role) => {
    const k = loginKind();
    const opts = [...logins.filter((l) => l.kind === k).map((l) => [l.id, `${l.name}${l.username && l.username !== l.name ? ` (${l.username})` : ''} · ${l.used} sensor${l.used === 1 ? '' : 's'}`]), [NEW_LOGIN, NEW_NAME[k]]];
    if (!opts.some(([v]) => v === vals.login)) vals.login = opts[0][0];
    const save = (ph) => field('loginName', k === 'user' || k === 'snmpv3' ? 'Save them as' : 'Save it as', { wide: true, max: 60, ph });
    const typed = {
      user: () => field('username', 'Username', { max: 120, ph: 'rabbidlab-ro' }) + field('password', 'Password', { type: 'password', max: 500 })
        + save({ nas: 'DSM monitor', vmware: 'vSphere read-only' }[kind] || 'iDRAC read-only'),
      key: () => field('password', 'API key', { type: 'password', wide: true, max: 500 }) + save('TrueNAS API key'),
      community: () => field('password', 'Community', { type: 'password', wide: true, max: 500 }) + save('SNMP community'),
      snmpv3: () => field('username', 'Username', { max: 120, ph: 'rabbidlab' }) + choice('auth', 'Authentication', [['SHA-256', 'SHA-256'], ['SHA-1', 'SHA-1']], { value: 'SHA-256' })
        + field('password', 'Auth password', { type: 'password', max: 500 }) + choice('privacy', 'Privacy', [['AES-128', 'AES-128'], ['None', 'None']], { value: 'AES-128' })
        + (vals.privacy === 'None' ? '' : field('privacyPassword', 'Privacy password', { type: 'password', wide: true, max: 500 })) + save('SNMPv3 monitor'),
    };
    return '<div class="sd-div wide"><b>Authentication</b><i></i></div>' + choice('login', 'Credentials', opts, { wide: true })
      + (vals.login === NEW_LOGIN ? typed[k]() : '')
      + `<p class="hint">${k === 'community' ? 'SNMP v2c sends the community in clear text. Use v3 where the device has it. ' : ''}Stored encrypted on this server and only sent to this address.${role ? ` ${role}` : ''}</p>`;
  };
  // The computers in Devices, for the checks their client makes.
  let seats = [];
  const SEAT_HINT = () => `<p class="hint">Checked by the ${R.esc(R.app())} client on that computer, which runs as SYSTEM. No credentials needed.</p>`;
  const seatPick = () => {
    if (!seats.length) return '<p class="hint">No computers in Devices yet. Add one under Devices, then select it here.</p>';
    if (!seats.some((c) => c.id === vals.seat)) vals.seat = seats[0].id;
    return choice('seat', 'Computer', seats.map((c) => [c.id, `${c.computer}${c.connected ? '' : ' (client not connected)'}`]), { wide: true });
  };
  const FIELDS = {
    ping: () => field('target', 'Address', { wide: true, ph: '192.168.2.23 or nas.example.com' }),
    port: () => field('target', 'Host', { ph: '192.168.2.23 or nas.example.com' }) + field('port', 'Port', { num: true, max: 5, ph: '445, 636, 3389…' }),
    web: () => field('target', 'Address', { wide: true, ph: 'https://192.168.2.23' })
      + picks('expect', 'Up when', [['', 'Any response'], ['ok', 'Status 200 to 399'], ['text', 'Page contains text']])
      + (vals.expect === 'text' ? field('text', 'Expected text', { wide: true, max: 200, ph: 'Text the page shows when working' }) : ''),
    dns: () => field('target', 'Name to look up', { ph: 'nas.example.com' }) + field('address', 'Expected address', { ph: 'Any address' })
      + field('server', 'DNS server', { wide: true, max: 250, ph: 'Default' }),
    cert: () => field('target', 'Host', { ph: 'nas.example.com' }) + field('port', 'Port', { num: true, max: 5, ph: '443' })
      + choice('warn', 'Warn when expiring within', [[14, '14 days'], [21, '21 days'], [30, '30 days'], [60, '60 days']], { value: limits.cert }),
    hw: () => field('target', 'iDRAC, iLO or BMC address', { wide: true, ph: '192.168.2.7' }) + signIn('An iDRAC or iLO user with the Read Only role is enough.'),
    svc: () => seatPick() + field('service', 'Service', { wide: true, max: 256, ph: 'Spooler or Print Spooler' }) + SEAT_HINT(),
    disk: () => seatPick() + field('drive', 'Drive', { max: 3, ph: 'C' })
      + choice('warnFree', 'Warn when free space is below', [[5, '5 %'], [10, '10 %'], [20, '20 %']], { value: limits.space }) + SEAT_HINT(),
    snmp: () => field('target', 'Address', { wide: true, ph: '192.168.2.30 or ups.example.com' })
      + choice('value', 'Value to monitor', [['uptime', 'Uptime (responds)'], ['ups', 'UPS battery and power'], ['iface', 'Interface up'], ['oid', 'Custom OID']], { value: 'uptime', wide: true })
      + (vals.value === 'iface' ? field('iface', 'Interface', { wide: true, max: 100, ph: 'Port 5 or eth0' }) + '<p class="hint">Use the name the device reports. If the name is not found, Check now lists the available interface names.</p>' : '')
      + (vals.value === 'oid' ? field('oid', 'OID', { wide: true, max: 300, ph: '1.3.6.1.2.1.1.3.0' }) : '')
      + picks('snmpVersion', 'Version', [['', 'v2c'], ['v3', 'v3']]) + signIn(''),
    vmware: () => field('target', 'ESXi or vCenter address', { wide: true, ph: 'vcenter.example.com' }) + signIn('A vSphere user with the Read-only role is enough.')
      + choice('warnFree', 'Warn when datastore free space is below', [[5, '5 %'], [10, '10 %'], [20, '20 %']], { value: limits.space }),
    nas: () => picks('product', 'Product', [['', 'TrueNAS'], ['synology', 'Synology']])
      + field('target', 'Address', { wide: true, ph: vals.product === 'synology' ? 'backup.example.com (port 5001 by default)' : 'truenas.example.com' })
      + (vals.product === 'synology' ? signIn('DSM returns storage details only to members of the administrators group. Disable 2-step verification for this account.')
        : signIn('Create one in TrueNAS under Credentials > API Keys.'))
      + choice('warnFree', 'Warn when free space is below', [[5, '5 %'], [10, '10 %'], [20, '20 %']], { value: limits.space }),
  };
  const signs = () => TYPES.find((t) => t.id === kind)?.signs;
  const drawFields = () => {
    $('sd-fields').innerHTML = FIELDS[kind]();
    $('sd-out').innerHTML = signs() ? '<p class="hint">Check now signs in and lists what can be monitored.</p>' : '';
    drawMore();
  };
  // The kinds down the left, narrowed to what Find a check has.
  const drawTypes = () => {
    const q = $('sd-find').value.trim().toLowerCase();
    const hit = (x) => !q || `${KIND[x.id]} ${x.about}`.toLowerCase().includes(q);
    $('sd-type-list').innerHTML = GROUPS.map(([g, name]) => [name, TYPES.filter((x) => x.g === g && hit(x))]).filter(([, list]) => list.length)
      .map(([name, list]) => `<p class="rail-label">${name}</p>` + list.map((x) => `<a href="#" data-kind="${x.id}"${x.id === kind ? ' aria-current="true"' : ''}>${svg(x.icon)}<span>${KIND[x.id]}</span>${x.signs ? svg('key', 'sd-key') : ''}</a>`).join('')).join('')
      || '<p class="hint sd-none">No matching sensor types.</p>';
  };
  $('sd-find').addEventListener('input', drawTypes);
  const setKind = (k) => {
    kind = TYPES.some((t) => t.id === k) ? k : 'ping';
    const t = TYPES.find((x) => x.id === kind);
    drawTypes();
    $('sd-kind-name').textContent = KIND[kind];
    $('sd-kind-about').textContent = t.about;
    // A certificate doesn't change by the minute, nor hardware. Checked hourly, one miss is enough to count as down.
    if (!editing) {
      $('sd-every').value = kind === 'cert' ? '3600' : (signs() && kind !== 'snmp') || kind === 'disk' ? '300' : '60';
      $('sd-down').value = $('sd-every').value === '3600' ? '1' : '2';
    }
    drawFields();
    drawAlerts();
  };
  // More, folded: alert when it answers, how long a check waits, and for a web page over https its certificate.
  const MORE = { web: 'Web page options', ping: 'Ping options', port: 'Port options', dns: 'DNS lookup options' };
  const WAIT = { web: 10, ping: 5, port: 5, dns: 5 };
  const moreRow = (name, about, right) => `<div class="ds-row"><div class="ds-l"><b>${name}</b><span>${about}</span></div><div class="ds-r">${right}</div></div>`;
  const drawMore = () => {
    $('sd-more').hidden = !(kind in MORE);
    if (!(kind in MORE)) return;
    $('sd-more-title').textContent = MORE[kind];
    const wait = vals.timeout || WAIT[kind];
    $('sd-more-rows').innerHTML = (kind === 'web' ? moreRow('Warn before the certificate expires', 'For an HTTPS address, warn this many days before the certificate expires.',
      `<select id="sd-cert" aria-label="Warn before the certificate expires">${[[7, '7 days'], [14, '14 days'], [30, '30 days'], [0, 'Never']]
        .map(([v, text]) => `<option value="${v}"${Number(vals.certDays || 0) === v ? ' selected' : ''}>${text}</option>`).join('')}</select>`) : '')
      + (kind === 'dns' ? '' : moreRow('Invert: alert when it responds', 'For hosts that should be offline, such as a test server or guest network.',
        `<input type="checkbox" class="switch" id="sd-invert" role="switch" aria-label="Invert: alert when it responds"${vals.invert ? ' checked' : ''}>`))
      + moreRow('Timeout', 'How long each check waits for a response.',
        `<div class="seg">${[5, 10, 30].map((v) => `<button type="button" data-wait="${v}" aria-pressed="${wait === v}">${v} s</button>`).join('')}</div>`);
  };
  $('sd-more-rows').addEventListener('change', (e) => {
    if (e.target.id === 'sd-cert') vals.certDays = Number(e.target.value);
    if (e.target.id === 'sd-invert') vals.invert = e.target.checked;
  });
  $('sd-more-rows').addEventListener('click', (e) => {
    const b = e.target.closest('[data-wait]');
    if (!b) return;
    vals.timeout = Number(b.dataset.wait);
    drawMore();
  });
  // Tags as chips: Enter or a comma adds one, Backspace in the empty box takes the last off.
  const drawTags = () => {
    $('sd-tags').querySelectorAll('.sd-tag').forEach((t) => t.remove());
    $('sd-tag-in').insertAdjacentHTML('beforebegin', (vals.tags || []).map((t) => `<span class="sd-tag">${esc(t)}<button type="button" data-untag="${esc(t)}" aria-label="Remove tag ${esc(t)}">×</button></span>`).join(''));
  };
  const addTag = () => {
    const t = $('sd-tag-in').value.replace(/,/g, '').trim().toLowerCase();
    $('sd-tag-in').value = '';
    vals.tags ||= [];
    if (t && !vals.tags.includes(t) && vals.tags.length < 8) vals.tags.push(t);
    drawTags();
  };
  $('sd-tag-in').addEventListener('keydown', (e) => {
    if (e.key === 'Enter' || e.key === ',') {
      e.preventDefault();
      addTag();
    } else if (e.key === 'Backspace' && !e.target.value && vals.tags?.length) {
      vals.tags.pop();
      drawTags();
    }
  });
  $('sd-tag-in').addEventListener('blur', addTag);
  $('sd-tags').addEventListener('click', (e) => {
    const b = e.target.closest('[data-untag]');
    if (!b) return $('sd-tag-in').focus();
    vals.tags = vals.tags.filter((t) => t !== b.dataset.untag);
    drawTags();
  });
  // --- Alerts: when it alerts, reminders, the all-clear, and destinations. Same rows on a sensor, a watched link and in Settings ---

  // Alert types: named ways to alert, set up in Settings > Alert rules (alerts.js). A sensor or a watched link picks one, or none.
  let types = [];
  let startType = '';
  const typeOf = (id) => types.find((t) => t.id === id);
  // An alert type in words: when it alerts, where that goes, and what follows.
  const typeWords = (id) => {
    const t = typeOf(id);
    return t ? alertWords(t) : 'No alerts. Status is shown on this page only.';
  };
  const alertWords = (t) => {
    if (!t.to.length) return 'No notification channels are set, so nobody is told when it goes down.';
    const to = can('sensors.alerts') && R.notes.list() ? R.notes.words(t.to) : '';
    return `${t.after ? `After ${mins(t.after)} down` : 'As soon as it is down'}, an alert ${to ? `goes to ${to}` : 'is sent'}${t.again ? `, and again every ${{ 60: 'hour', 360: '6 hours', 1440: 'day' }[t.again]} until it is back up` : ''}.`
      + `${t.back ? ' Another is sent when it is back up.' : ''}`;
  };
  const alRow = (name, about, right) => `<div class="ds-row"><div class="ds-l"><b>${name}</b><span>${about}</span></div><div class="ds-r">${right}</div></div>`;
  const NEW_TYPE = ' new';
  // Alert type: the types by name, Don't alert, and New alert type… for people who may set alerts up.
  const typeRow = (id) => alRow('Alert type', esc(typeWords(id)), `<select data-al="type" aria-label="Alert type">`
    + types.map((t) => `<option value="${esc(t.id)}"${t.id === id ? ' selected' : ''}>${esc(t.name)}</option>`).join('')
    + `<option value="none"${id === 'none' ? ' selected' : ''}>No alert</option>${can('sensors.alerts') ? `<option value="${NEW_TYPE}">New alert type…</option>` : ''}</select>`);
  // New alert type… opens its dialog; once it's added it's the one picked, and until then the old pick stays.
  const newType = (set) => R.alertTypes.open(null, async (id) => {
    take(await R.get('/api/sensors'));
    set(id);
  });
  const pickType = (e, current, set) => {
    if (e.target.value !== NEW_TYPE) return set(e.target.value);
    e.target.value = current;
    return newType(set);
  };
  const pickGroup = () => {
    const fresh = $('sd-group').value === NEW_GROUP;
    $('sd-group-new').hidden = !fresh;
    if (fresh) $('sd-group-new').focus();
  };
  const num = (v) => (String(v ?? '').trim() ? Number(v) : null);
  const onSeat = () => kind === 'svc' || kind === 'disk';
  const form = () => ({ kind, target: onSeat() ? seats.find((c) => c.id === vals.seat)?.computer || '' : vals.target || '',
    seat: onSeat() ? vals.seat || '' : null, service: kind === 'svc' ? vals.service || '' : null, drive: kind === 'disk' ? vals.drive || '' : null, port: kind === 'port' || kind === 'cert' ? num(vals.port) : null, server: kind === 'dns' ? vals.server || '' : '',
    expect: kind === 'web' ? vals.expect || '' : '', text: kind === 'web' && vals.expect === 'text' ? vals.text || '' : '', address: kind === 'dns' ? vals.address || '' : '',
    warnDays: kind === 'cert' ? num(vals.warn ?? limits.cert) : null, login: signs() && vals.login !== NEW_LOGIN ? vals.login : null,
    newLogin: signs() && vals.login === NEW_LOGIN ? { name: vals.loginName || '', username: vals.username || '', password: vals.password || '', kind: loginKind(),
      auth: vals.auth || 'SHA-256', privacy: vals.privacy || 'AES-128', privacyPassword: vals.privacyPassword || '' } : null,
    value: kind === 'snmp' ? vals.value || 'uptime' : null, oid: kind === 'snmp' ? vals.oid || '' : null, interface: kind === 'snmp' ? vals.iface || '' : null,
    watch: signs() ? vals.watch || null : null, pin: signs() ? vals.pin || null : null,
    product: kind === 'nas' ? vals.product || '' : null, warnFree: ['nas', 'vmware', 'disk'].includes(kind) ? num(vals.warnFree ?? limits.space) : null, name: $('sd-name').value,
    group: $('sd-group').value === NEW_GROUP ? $('sd-group-new').value : $('sd-group').value, every: Number($('sd-every').value),
    rule: vals.rule, dependsOn: vals.dependsOn || '',
    tags: vals.tags || [], downAfter: Number($('sd-down').value), certDays: kind === 'web' ? vals.certDays || null : null,
    invert: ['ping', 'port', 'web'].includes(kind) && !!vals.invert, timeout: kind in WAIT ? vals.timeout || null : null });
  // A sensor to change, or null for a new one, which starts in the group asked for or the one being looked at.
  const edit = async (s, into) => {
    editing = s || null;
    Object.keys(vals).forEach((k) => delete vals[k]);
    if (s) Object.assign(vals, { target: s.target, port: s.port ?? '', server: s.server || '', expect: s.expect || '', text: s.text || '', address: s.address || '', warn: s.warnDays ?? 21,
      login: s.login || undefined, watch: s.watch || null, pin: s.pin || null, product: s.product === 'synology' ? 'synology' : '', warnFree: s.warnFree ?? 10, value: s.value || 'uptime', oid: s.oid || '', iface: s.interface || '', seat: s.seat || undefined, service: s.service || '', drive: s.drive || '' });
    // What More, Tags and Send to start with: a new web page warns 14 days before its certificate expires.
    Object.assign(vals, { tags: [...(s?.tags || [])], certDays: s ? s.certDays || 0 : 14, invert: !!s?.invert, timeout: s?.timeout || null });
    // Its alert type: a new one starts with the usual one.
    Object.assign(vals, { rule: s ? s.type : startType, dependsOn: s?.dependsOn || '' });
    logins = await R.get('/api/sensors/logins').catch(() => []);
    seats = await R.get('/api/sensors/seats').catch(() => []);
    if (can('sensors.alerts')) await R.notes.load();
    $('sd-find').value = '';
    $('sd-tag-in').value = '';
    drawTags();
    if (s?.kind === 'snmp' && logins.find((l) => l.id === s.login)?.kind === 'snmpv3') vals.snmpVersion = 'v3';
    $('sd-title').textContent = s ? `Edit ${s.name}` : 'Add a sensor';
    $('sd-name').value = s?.name || '';
    $('sd-group').innerHTML = '<option value="">No group</option>' + groups.map((g) => `<option value="${esc(g)}">${esc(g)}</option>`).join('') + `<option value="${NEW_GROUP}">New group…</option>`;
    $('sd-group').value = s ? s.group || '' : into ?? oneGroup();
    $('sd-group-new').value = '';
    pickGroup();
    $('sd-every').value = String(s?.every || 60);
    $('sd-down').value = String(s?.downAfter ?? (s?.every >= 3600 ? 1 : 2));
    setKind(s?.kind || 'ping');
    $('sd-delete').hidden = !s;
    $('sd-dev').hidden = !!s;
    $('sd-save').textContent = s ? 'Save' : 'Add sensor';
    say('sd-problem', '');
    $('sensor-dialog').showModal();
    $('sd-fields').querySelector('input')?.focus();
  };
  $('sd-types').addEventListener('click', (e) => {
    const a = e.target.closest('[data-kind]');
    if (!a) return;
    e.preventDefault();
    setKind(a.dataset.kind);
    $('sd-fields').querySelector('input')?.focus();
  });
  const keep = (e) => { if (e.target.dataset.f) vals[e.target.dataset.f] = e.target.value; };
  $('sd-fields').addEventListener('input', keep);
  $('sd-fields').addEventListener('change', (e) => {
    keep(e);
    if (['login', 'value', 'privacy'].includes(e.target.dataset.f)) drawFields();
  });
  $('sd-fields').addEventListener('click', (e) => {
    const b = e.target.closest('button[data-v]');
    if (!b) return;
    vals[b.dataset.f] = b.dataset.v;
    drawFields();
  });
  $('sd-group').addEventListener('change', pickGroup);
  ['sd-down', 'sd-every'].forEach((id) => $(id).addEventListener('change', () => drawAlerts())); // the words under the alert setting follow them
  // Developer tools (Dev): a test address for a ping sensor that answers or goes down. What is added with it disappears after 30 seconds.
  $('sd-dev').addEventListener('click', (e) => {
    const b = e.target.closest('[data-fill]');
    if (!b) return;
    setKind('ping');
    vals.target = `${b.dataset.fill}-${String(1 + Math.floor(Math.random() * 99)).padStart(2, '0')}.rabbidlab.test`;
    $('sd-name').value = b.dataset.fill === 'down' ? 'Test sensor that goes down' : 'Test sensor';
    drawFields();
  });
  $('sd-cancel').addEventListener('click', () => $('sensor-dialog').close());
  // A device password typed here isn't kept by the page once the window closes, saved or not.
  $('sensor-dialog').addEventListener('close', () => { for (const k of ['password', 'privacyPassword']) delete vals[k]; });
  // What Check now found, as a status card: what answered and how, or what went wrong.
  const found = (f) => {
    const answered = f.ms == null ? '' : `Responded in ${ms(f.ms)}`;
    const title = !f.ok ? f.note || 'No response' : kind === 'port' ? `Port ${vals.port} is open` : kind === 'dns' || kind === 'cert' || signs() || onSeat() ? f.note || 'Responded' : answered || 'Responded';
    const line = !f.ok ? [f.detail, 'You can still add the sensor.'].filter(Boolean).join(' · ')
      : [kind === 'web' ? f.note : kind === 'port' || kind === 'dns' ? answered : '', f.detail].filter(Boolean).join(' · ');
    const look = !f.ok ? ' bad' : f.warn ? ' ember' : '';
    return `<div class="ustatus"><span class="big-ic${look}">${svg(f.ok && !f.warn ? 'check' : 'alert')}</span><div class="ustatus-text"><b>${esc(title)}</b><span>${esc(line)}</span></div></div>`;
  };
  const STATE = { ok: 'OK', warn: 'Warning', bad: 'Critical' };
  const watchRows = (parts) => `<div class="rows">${parts.map((p) => `<label class="row sd-watch"><input type="checkbox" data-watch="${esc(p.key)}"${!vals.watch || vals.watch.includes(p.key) ? ' checked' : ''}>`
    + `<span class="t"><b>${esc(p.name)}</b><span>${esc(p.now)}</span></span><span class="sd-now ${p.state}">${STATE[p.state] || ''}</span></label>`).join('')}</div>`;
  const pinNote = (pin) => {
    const bytes = pin.split(':');
    const short = bytes.length > 6 ? `${bytes.slice(0, 4).join(':')}:…:${bytes.slice(-2).join(':')}` : pin;
    return `<p class="sd-pin">${svg('alert')}<span>The device uses a self-signed certificate. ${esc(R.app())} trusts this certificate (<code title="${esc(pin)}">SHA-256 ${esc(short)}</code>) and warns if it changes.</span></p>`;
  };
  const foundAll = (f) => {
    if (signs()) vals.pin = f.pin || null;
    return (f.title ? found({ ...f, note: f.title }) : found(f)) + (f.parts?.length ? watchRows(f.parts) : '') + (f.pin ? pinNote(f.pin) : '');
  };
  $('sd-out').addEventListener('change', (e) => {
    if (!e.target.dataset.watch) return;
    vals.watch = [...$('sd-out').querySelectorAll('[data-watch]')].filter((x) => x.checked).map((x) => x.dataset.watch);
  });
  $('sd-try').addEventListener('click', async () => {
    say('sd-problem', '');
    $('sd-out').innerHTML = '';
    R.busy($('sd-pane'), 'Checking…');
    R.doing($('sd-try'), 'Checking');
    $('sd-save').disabled = true;
    try {
      $('sd-out').innerHTML = foundAll(await R.send('/api/sensors/try', form()));
    } catch (err) {
      say('sd-problem', err.message);
    } finally {
      R.busy($('sd-pane'), '');
      R.doing($('sd-try'));
      $('sd-save').disabled = false;
    }
  });
  $('sd-save').addEventListener('click', async () => {
    R.doing($('sd-save'), 'Saving');
    try {
      take(await R.send(editing ? `/api/sensors/${encodeURIComponent(editing.id)}` : '/api/sensors', form()));
      $('sensor-dialog').close();
      draw();
    } catch (err) {
      say('sd-problem', err.message);
    } finally {
      R.doing($('sd-save'));
    }
  });
  $('sd-delete').addEventListener('click', () => {
    if (!editing) return;
    const gone = editing;
    R.sure(`Delete ${gone.name}?`, 'The sensor history is also deleted.', 'Delete', async () => {
      try {
        take(await R.send(`/api/sensors/${encodeURIComponent(gone.id)}/delete`, {}));
        $('sensor-dialog').close();
        draw();
      } catch (err) {
        say('sd-problem', err.message);
      }
    });
  });

  $('sn-add').addEventListener('click', () => edit(null));
  $('sn-add-first').addEventListener('click', () => edit(null));
  $('sn-list').addEventListener('click', (e) => {
    const b = e.target.closest('[data-addto]');
    if (b) edit(null, b.dataset.addto);
  });

  // --- A sensor's alerts: timing, dependencies, destinations, and the summary ---

  // Down after its misses, in words: Down after 2 misses in a row, about 2 minutes.
  const downText = () => {
    const n = Number($('sd-down').value) || 2;
    const secs = n * (Number($('sd-every').value) || 60);
    const about = secs < 90 ? `${secs} seconds` : secs < 3600 ? `${Math.round(secs / 60)} minutes` : secs === 3600 ? '1 hour' : `${Math.round(secs / 3600)} hours`;
    return `Marked down after ${n === 1 ? '1 failed check' : `${n} failed checks in a row`} (about ${about}).`;
  };
  // The rows: its alert type, and Depends on: any other sensor, but not one that depends on this one already.
  const drawAlerts = () => {
    const mine = new Set(editing ? [editing.id, ...behindOf(editing.id).map((x) => x.id)] : []);
    const above = sensors.filter((x) => !mine.has(x.id));
    if (vals.dependsOn && !above.some((x) => x.id === vals.dependsOn)) vals.dependsOn = '';
    $('sd-alerts').innerHTML = typeRow(vals.rule) + alRow('Depends on', 'While the selected sensor is down, this sensor does not alert.',
      `<select data-al="dep" aria-label="Depends on"><option value="">None</option>${above.map((x) => `<option value="${esc(x.id)}"${x.id === vals.dependsOn ? ' selected' : ''}>${esc(x.name)} · ${esc(where(x))}</option>`).join('')}</select>`);
    drawSum();
  };
  const drawSum = () => {
    const dep = sensors.find((x) => x.id === vals.dependsOn);
    $('sd-alert-sum').innerHTML = `<p class="sd-sum">${svg('info')}<span>${esc(`${downText()}${dep ? ` No alerts while ${dep.name} is down.` : ''}`)}</span></p>`;
  };
  $('sd-alerts').addEventListener('change', (e) => {
    if (e.target.dataset.al === 'type') {
      pickType(e, vals.rule, (id) => {
        vals.rule = id;
        drawAlerts();
      });
      return;
    }
    if (e.target.dataset.al !== 'dep') return;
    vals.dependsOn = e.target.value;
    drawAlerts();
  });

  // --- Settings > Sensors: the credentials sensors sign in with ---

  // The cogwheel's menu shuts once a row in it is picked.
  $('sn-gear-menu').addEventListener('click', (e) => { if (e.target.closest('.am-link')) $('sn-gear-menu').hidePopover(); });
  const KINDS = { user: 'Username and password', key: 'API key', community: 'SNMP v2c community', snmpv3: 'SNMPv3 user' };
  const drawCreds = (list) => {
    $('sn-creds').innerHTML = list.length ? list.map((l) => `<div class="ds-row"><div class="ds-l"><b>${esc(l.name)}</b><span>${esc([KINDS[l.kind] || 'Credentials', l.username].filter(Boolean).join(' · '))}</span></div>`
      + `<div class="ds-r"><span class="ds-v">${l.used} sensor${l.used === 1 ? '' : 's'}</span></div></div>`).join('') : '<p class="ds-empty">No saved credentials. Credentials are saved when you add a sensor that signs in.</p>';
  };
  const loadCreds = async () => {
    try {
      drawCreds(await R.get('/api/sensors/logins'));
      say('sn-set-problem', '');
    } catch (err) {
      say('sn-set-problem', err.message);
      R.skeleton($('sn-creds'), '');
    }
  };
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] === 'settings' && e.detail[1] === 'sensors' && can('sensors.edit')) loadCreds();
  });

  // --- Alert when it's down, in Add a link: a sensor checks the link and alerts by the chosen alert type (links.js asks for these) ---

  let watching = null; // { on, type } for the link in the dialog; null when this person can't watch links
  const webAddress = (url = $('ln-url').value.trim()) => !url || /^https?:\/\//i.test(url) || !/^[a-z][a-z0-9+.-]*:\/\//i.test(url); // typed without a scheme, it's http
  // A link's alert as the sensors read last say it: on with its sensor's alert type, or off with the usual one.
  const watchOf = (link) => {
    const s = link?.sensor ? sensors.find((x) => x.id === link.sensor) : null;
    return { on: !!s, type: s ? s.type : startType };
  };
  const drawWatch = () => {
    if (!watching) return;
    const w = watching;
    const web = webAddress();
    if (!web) w.on = false;
    $('ln-watch').innerHTML = alRow('Alert when down', web ? 'Checked every minute from this server. Also listed under Sensors.' : 'Only web addresses (http:// or https://) can be checked.',
      `<input type="checkbox" class="switch" data-al="on" role="switch" aria-label="Alert when down"${w.on ? ' checked' : ''}${web ? '' : ' disabled'}>`) + (w.on ? typeRow(w.type) : '');
  };
  $('ln-watch').addEventListener('change', (e) => {
    if (e.target.dataset.al === 'on') {
      watching.on = e.target.checked;
      drawWatch();
    } else if (e.target.dataset.al === 'type') {
      pickType(e, watching.type, (id) => {
        watching.type = id;
        drawWatch();
      });
    }
  });
  $('ln-url').addEventListener('input', () => { if (watching) drawWatch(); }); // an ssh:// link can't be watched
  // Reloads the sensors and alert types, then derives the link's alert from them. Null if this person can't watch links or the read failed; the link is then saved as is.
  const readWatch = async (link) => {
    watching = null;
    if (!can('sensors.edit')) return null;
    try {
      if (can('sensors.view')) take(await R.get('/api/sensors'));
      if (can('sensors.alerts')) await R.notes.load();
    } catch {
      return null;
    }
    watching = watchOf(link);
    return watching;
  };
  const again = async () => { if (can('sensors.view')) take(await R.get('/api/sensors')); };
  R.watchLink = {
    // The Alerts part of the Add a link dialog.
    open: async () => {
      $('ln-alerts').hidden = true;
      if (!await readWatch(null)) return;
      $('ln-alerts').hidden = false;
      drawWatch();
    },
    // For the Edit link dialog (links.js): reload the link's alert to edit in place, what is known before that returns, whether an address can be checked, and an alert type in words.
    read: readWatch,
    known: (link) => (can('sensors.edit') ? watchOf(link) : null),
    web: webAddress,
    words: typeWords,
    says: alertWords, // an alert type that is not made yet, in the same words
    again, // the alert types, read again after one was made
    // What to send with the link: whether it's watched and by which alert type, or null to leave it as it is.
    form: () => (!watching ? null : { on: watching.on, type: watching.type }),
    // For the bar on Links: the alert types to pick for the links ticked, and the usual one.
    types: () => types,
    start: () => startType,
  };

  // --- Showing the page ---

  document.addEventListener('rabbidlab:show', (e) => {
    clearInterval(timer);
    if (!can('sensors.view')) return;
    if (e.detail[0] === 'sensors') refresh();
    else timer = setInterval(() => { if (!document.hidden) quietly(); }, 60000); // elsewhere it only needs the rail's dot
  });
  // The dot isn't asked for while the tab is behind another; it catches up when the tab is back in front.
  document.addEventListener('visibilitychange', () => { if (!document.hidden && R.where()[0] !== 'sensors' && can('sensors.view')) quietly(); });
  // On the page it keeps up with the checks every 10 seconds, drawn only when something changed.
  R.live({
    page: () => R.where()[0] === 'sensors' && can('sensors.view'),
    hold: () => tools.busy() || snGrid.busy(),
    every: 10000,
    read: () => R.get('/api/sensors'),
    now: () => answered,
    draw: (answer) => {
      take(answer);
      say('sn-problem', '');
      draw();
    },
    areas: () => [$('sn-list')],
  });
  document.addEventListener('rabbidlab:me', () => { if (can('sensors.view') && R.where()[0] !== 'sensors') refresh(); });

  // On Overview (home-pages.js).
  const FIRST = ['down', 'warn', 'wait', 'new', 'paused', 'up'];
  R.homePart('sensors', {
    group: 'Lab', title: 'Sensors', icon: 'activity', about: 'Every sensor, the ones that are down first', can: () => can('sensors.view'), open: ['Sensors', '#sensors'],
    cols: ['Sensor', 'Status', 'Reading', 'Checked'], none: 'No sensors yet.', every: 15000, read: () => R.get('/api/sensors'),
    rows: (got) => got.sensors.toSorted((a, b) => FIRST.indexOf(a.status) - FIRST.indexOf(b.status) || a.name.localeCompare(b.name))
      .map((s) => ({ id: s.id, tone: s.status === 'down' ? 'bad' : ['warn', 'wait'].includes(s.status) ? 'warn' : '', name: s.name, v: [WORD[s.status], said(s), { at: s.checked }] })),
    go: (id) => R.after('#sensors', () => answered, () => open(id)),
  });
})();
