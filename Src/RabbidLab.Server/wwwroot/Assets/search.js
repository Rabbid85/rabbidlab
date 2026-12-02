// Ctrl+K search: one window in the middle of the screen that finds pages, Active Directory users, groups and computers,
// devices, network devices, links, sensors, settings and actions. Ctrl+K or / opens it, and so does Search in the top bar;
// arrows move, Enter opens, Esc closes. What is highlighted shows at the right with its facts and what you can do to it; the
// right arrow moves into that. G then a letter goes to a page. Each person can change those letters in Settings ›
// Keyboard shortcuts; they're kept on the server for them (UserKeys.cs), and Reset puts the defaults back.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, get, send, toast } = R;
  const can = (perms) => !perms || perms.split(/\s+/).some((p) => has(p));

  // Every page that has a shortcut: its key by default, where it is in the sidebar, and who can see it.
  const PAGES = [
    { id: 'overview', label: 'Overview', icon: 'overview', where: 'Lab', key: 'o', hash: '#overview', can: 'overview.view' },
    { id: 'links', label: 'Links', icon: 'link', where: 'Lab', key: 'l', hash: '#links', can: 'links.view' },
    { id: 'sensors', label: 'Sensors', icon: 'activity', where: 'Lab', key: 's', hash: '#sensors', can: 'sensors.view' },
    { id: 'devices', label: 'Devices', icon: 'monitor', where: 'Lab', key: 'd', hash: '#seats', can: 'seats.view sessions.view' },
    { id: 'network', label: 'Network', icon: 'radar', where: 'Lab', key: 'n', hash: '#network', can: 'network.view' },
    { id: 'users', label: 'Users', icon: 'user', where: 'Active Directory', key: 'u', hash: '#ad/users', can: 'ad.view ad.connect' },
    { id: 'groups', label: 'Groups', icon: 'users', where: 'Active Directory', key: 'g', hash: '#ad/groups', can: 'ad.view ad.connect' },
    { id: 'computers', label: 'Computers', icon: 'laptop', where: 'Active Directory', key: 'c', hash: '#ad/computers', can: 'ad.view ad.connect' },
    { id: 'gpo', label: 'Group Policy', icon: 'policy', where: 'Directory', key: 'p', hash: '#gpo', can: 'gpo.view' },
    { id: 'domain', label: 'Domain health', icon: 'shield', where: 'Directory', key: 'h', hash: '#ad/domain', can: 'ad.view ad.connect' },
    { id: 'sync', label: 'Sync', icon: 'refresh', where: 'Directory', key: 'y', hash: '#sync', can: 'ad.view' },
    { id: 'apps', label: 'Connected apps', icon: 'plug', where: 'Apps', key: '', hash: '#apps', can: 'apps.view' },
    { id: 'alerts', label: 'Alerts', icon: 'bell', where: 'Alerts', key: 'a', hash: '#alerts', can: 'sensors.alerts' },
    { id: 'workflows', label: 'Workflows', icon: 'org', where: 'Automation', key: 'f', hash: '#workflows', can: 'ad.view' },
    { id: 'lifecycle', label: 'Lifecycle', icon: 'calendar', where: 'Automation', key: '', hash: '#lifecycle', can: 'ad.view' },
    { id: 'people', label: 'Roles and people', icon: 'shield', where: 'Settings', key: 'r', hash: '#settings/people', can: 'access.view' },
    { id: 'wiki', label: 'Wiki', icon: 'book', where: 'Help', key: 'w', hash: '#wiki' },
    { id: 'settings', label: 'Settings', icon: 'gear', where: 'Help', key: 't', hash: '#settings' },
    { id: 'whats-new', label: 'What’s new', icon: 'new', where: 'Help', key: '', hash: '#whats-new' },
  ];
  const GROUPS = ['Recent', 'Pages', 'Users', 'Groups', 'Computers', 'Devices', 'Network', 'Links', 'Sensors', 'Settings', 'Actions'];

  // --- Your keys: the defaults, with yours over them ------------------------------------------------------------------
  let mine = {}; // page id -> letter, or '-' for none (/api/me/keys)
  const keyOf = (p) => {
    const k = mine[p.id] ?? p.key;
    return k && k !== '-' ? k : '';
  };
  const loadKeys = () => get('/api/me/keys').then((r) => { mine = r.keys || {}; drawKeys(); }).catch(() => {});

  // --- Doing what an item says ------------------------------------------------------------------------------------------
  // Goes to a page, then waits for something on it (a button, a list) before doing the rest.
  const after = (hash, find, then) => {
    if (location.hash !== hash) location.hash = hash;
    const started = Date.now();
    const look = () => {
      const el = find();
      if (el && !el.disabled) then(el);
      else if (Date.now() - started < 8000) setTimeout(look, 150);
    };
    setTimeout(look, 60);
  };
  const openPc = (id) => after('#seats', () => (R.devices.computers().some((c) => c.id === id) ? document.body : null), () => R.devices.open(id));
  // What a result does, as data, so a recent one can do it again after a reload.
  const run = (go) => {
    if (go.t === 'hash') location.hash = go.h;
    else if (go.t === 'ad') R.adOpen(go.page, go.key);
    else if (go.t === 'pc') openPc(go.id);
    else if (go.t === 'net') R.openNetwork(go.id);
    else if (go.t === 'url') window.open(go.u, '_blank', 'noopener');
    else if (go.t === 'act') ACTIONS.find((a) => a.id === go.id)?.run();
  };
  const ACTIONS = [
    { id: 'scan', label: 'Scan the network', icon: 'radar', hint: 'Network', words: 'ping sweep discover find devices', can: 'network.scan', run: () => after('#network', () => $('net-scan'), (b) => b.click()) },
    { id: 'sync', label: 'Sync domain controllers', icon: 'refresh', hint: 'Sync', words: 'replicate replication repadmin', can: 'ad.change', run: () => after('#sync', () => document.querySelector('[data-sy-run="dcs"]'), (b) => b.click()) },
    { id: 'updates', label: 'Check for updates', icon: 'updates', hint: 'Updates', words: 'update upgrade version', can: 'updates.install', run: () => $('hero-check').click() },
    { id: 'link', label: 'Add a link', icon: 'plus', hint: 'Links', words: 'new bookmark site', can: 'links.edit', run: () => after('#links', () => $('ln-add'), (b) => b.click()) },
    { id: 'sensor', label: 'Add a sensor', icon: 'plus', hint: 'Sensors', words: 'new check monitor ping', can: 'sensors.edit', run: () => after('#sensors', () => $('sn-add'), (b) => b.click()) },
    { id: 'alert', label: 'New alert', icon: 'bell', hint: 'Alerts', words: 'notify notification rule', can: 'sensors.alerts', run: () => after('#alerts', () => $('ea-new'), (b) => b.click()) },
    { id: 'keys', label: 'Keyboard shortcuts', icon: 'grip', hint: 'Settings', words: 'keys hotkeys shortcut', run: () => { location.hash = '#settings/keys'; } },
    { id: 'signout', label: 'Sign out', icon: 'logout', hint: 'Your account', words: 'log off logout', run: () => $('signout').click() },
  ];

  // --- What there is to find ------------------------------------------------------------------------------------------
  let sensors = null; // /api/sensors, read when the window opens
  let net = null; // /api/network, when Network hasn't read it
  const fresh = () => {
    if (can('sensors.view')) get('/api/sensors').then((r) => { sensors = r.sensors || []; if (open) draw(); }).catch(() => {});
    if (can('network.view') && !R.networkNow?.()) get('/api/network').then((r) => { net = r; if (open) draw(); }).catch(() => {});
  };
  // Settings' pages and their parts, as the Settings sidebar lists them for you; one that's also under Pages shows there only.
  const nameOf = (a) => (a?.querySelector('span') || a)?.textContent.trim() || ''; // without a count beside it
  const settingsItems = () => [...document.querySelectorAll('#page-settings nav a[data-sub]')].filter((a) => !a.hidden && !a.classList.contains('dev-only')
    && can(a.dataset.can) && can(document.querySelector(`#page-settings nav a[data-sub="${a.dataset.sub}"]:not([data-sec])`)?.dataset.can)
    && !PAGES.some((p) => p.hash === a.getAttribute('href'))).map((a) => {
    const sec = a.dataset.sec;
    const main = nameOf(a);
    const parent = sec ? nameOf(document.querySelector(`#page-settings nav a[data-sub="${a.dataset.sub}"]:not([data-sec])`)) : '';
    return { ref: `set:${a.dataset.sub}:${sec || ''}`, group: 'Settings', icon: 'gear', label: sec ? `${parent} › ${main}` : main, hint: 'Settings', go: { t: 'hash', h: a.getAttribute('href') } };
  });
  // of: the thing itself, for the preview's facts.
  const everything = () => {
    const out = PAGES.filter((p) => can(p.can)).map((p) => ({ ref: `page:${p.id}`, group: 'Pages', icon: p.icon, label: p.label, hint: p.where, key: keyOf(p), go: { t: 'hash', h: p.hash } }));
    if (has('seats.view')) {
      R.devices.computers().forEach((c) => out.push({ ref: `pc:${c.id}`, group: 'Devices', icon: c.server ? 'server' : 'monitor', label: c.computer, hint: c.os || '', go: { t: 'pc', id: c.id }, of: c }));
    }
    const nd = R.networkNow?.() || net;
    (nd?.devices || []).forEach((d) => out.push({ ref: `net:${d.id}`, group: 'Network', icon: 'radar', label: d.name || d.ip, hint: d.name ? d.ip : d.vendor || '', words: `${d.ip} ${d.vendor || ''} ${d.mac || ''}`, go: { t: 'net', id: d.id }, of: d }));
    (R.linksNow?.()?.links || []).forEach((l) => out.push({ ref: `link:${l.id}`, group: 'Links', icon: 'link', label: l.name || l.url, hint: String(l.url || '').replace(/^https?:\/\//, ''), words: l.url, go: { t: 'url', u: l.url }, of: l }));
    (sensors || []).forEach((s) => out.push({ ref: `sensor:${s.id}`, group: 'Sensors', icon: 'activity', label: s.name, hint: s.target || s.type || '', words: `${s.type || ''} ${s.target || ''}`, go: { t: 'hash', h: '#sensors' }, of: s }));
    out.push(...settingsItems());
    ACTIONS.filter((a) => can(a.can)).forEach((a) => out.push({ ref: `act:${a.id}`, group: 'Actions', icon: a.icon, label: a.label, hint: a.hint, words: a.words, go: { t: 'act', id: a.id } }));
    return out;
  };
  // Active Directory is asked as you type: users, groups and computers whose names match (/api/ad/find).
  const AD_GROUP = { user: 'Users', group: 'Groups', computer: 'Computers' };
  const AD_PAGE = { user: 'users', group: 'groups', computer: 'computers' };
  const AD_ICON = { user: 'user', group: 'users', computer: 'laptop' };
  const adFound = new Map(); // query -> results
  let adAsking = '';
  let adTimer = 0;
  const askAd = (q) => {
    clearTimeout(adTimer);
    if (!has('ad.view') || q.length < 2 || adFound.has(q)) return;
    adTimer = setTimeout(async () => {
      adAsking = q;
      draw();
      try {
        const rows = await get(`/api/ad/find?q=${encodeURIComponent(q)}`);
        adFound.set(q, rows.map((m) => ({ ref: `ad:${m.kind}:${m.dn}`, group: AD_GROUP[m.kind] || 'Users', icon: AD_ICON[m.kind] || 'user', label: m.name,
          hint: m.kind === 'user' ? m.username || '' : m.where || '', words: `${m.username || ''} ${m.where || ''}`, go: { t: 'ad', page: AD_PAGE[m.kind] || 'users', key: m.kind === 'group' ? m.dn : m.kind === 'computer' ? m.name : m.username }, of: m })));
      } catch {
        adFound.set(q, []);
      }
      if (adAsking === q) adAsking = '';
      if (open) draw();
    }, 220);
  };

  // --- Recent: the last few things opened from here, in this browser ---------------------------------------------------
  const recentKey = () => `rabbidlab.search.recent.${R.me()?.username || ''}`;
  const recent = () => { try { return JSON.parse(localStorage.getItem(recentKey()) || '[]'); } catch { return []; } };
  const remember = (x) => {
    if (x.group === 'Pages' || x.group === 'Actions' || x.group === 'Settings') return;
    const item = { ref: x.ref, kind: x.group.replace(/s$/, ''), icon: x.icon, label: x.label, hint: x.hint, go: x.go };
    try { localStorage.setItem(recentKey(), JSON.stringify([item, ...recent().filter((r) => r.ref !== x.ref)].slice(0, 6))); } catch { /* not kept, then */ }
  };

  // --- Matching -----------------------------------------------------------------------------------------------------------
  const words = (q) => q.toLowerCase().split(/\s+/).filter(Boolean);
  const hits = (list, q) => {
    const w = words(q);
    const text = (x) => `${x.label} ${x.hint || ''} ${x.words || ''} ${x.group}`.toLowerCase();
    const starts = (x) => (x.label.toLowerCase().startsWith(w[0]) ? 0 : 1);
    return list.filter((x) => w.every((t) => text(x).includes(t))).sort((a, b) => starts(a) - starts(b));
  };
  const mark = (label, q) => {
    const w = words(q).sort((a, b) => b.length - a.length)[0];
    const i = w ? label.toLowerCase().indexOf(w) : -1;
    return i < 0 ? esc(label) : `${esc(label.slice(0, i))}<mark>${esc(label.slice(i, i + w.length))}</mark>${esc(label.slice(i + w.length))}`;
  };

  // --- The window -------------------------------------------------------------------------------------------------------
  const layer = $('search');
  const input = $('search-q');
  const list = $('search-list');
  let open = false;
  let items = [];
  let at = 0;
  const kbd = (k) => `<kbd class="kbd">${esc(k)}</kbd>`;
  const keysOf = (k) => (k ? `<span class="srch-keys">${kbd('G')}${kbd(k.toUpperCase())}</span>` : '<span class="srch-keys"></span>');
  const pick = () => {
    const q = input.value.trim();
    if (!q) {
      const all = everything();
      const back = recent().map((r) => ({ ...r, group: 'Recent' })).slice(0, 3);
      return [...back, ...all.filter((x) => x.group === 'Pages'), ...all.filter((x) => x.group === 'Actions')];
    }
    askAd(q.toLowerCase());
    const found = hits([...everything(), ...(adFound.get(q.toLowerCase()) || [])], q);
    return GROUPS.flatMap((g) => found.filter((x) => x.group === g).slice(0, g === 'Pages' ? 8 : 6));
  };
  const draw = () => {
    const q = input.value.trim();
    items = pick();
    at = Math.min(at, Math.max(0, items.length - 1));
    let g = '';
    const waiting = q && adAsking === q.toLowerCase() ? '<p class="srch-wait">Searching Active Directory…</p>' : '';
    list.innerHTML = (items.length ? items.map((x, i) => {
      const head = x.group !== g ? `<p class="srch-g">${esc((g = x.group))}</p>` : '';
      return `${head}<div class="srch-it" data-si="${i}" role="option" id="srch-${i}"><span class="pic small">${svg(x.icon)}</span><span class="srch-l">${mark(x.label, q)}</span>`
        + `<span class="srch-h">${esc(x.group === 'Recent' ? x.kind : x.hint || '')}</span>${keysOf(x.key)}</div>`;
    }).join('') : waiting ? '' : `<p class="srch-none">No results for <b>${esc(q)}</b>. Try a name, a computer, an address or a page.</p>`) + waiting;
    marked();
  };
  const marked = () => {
    list.querySelectorAll('[data-si]').forEach((el) => {
      const on = Number(el.dataset.si) === at;
      el.classList.toggle('on', on);
      el.setAttribute('aria-selected', String(on));
      if (on) {
        el.scrollIntoView({ block: 'nearest' });
        input.setAttribute('aria-activedescendant', el.id);
      }
    });
    drawPrev();
  };

  // --- The preview: what is highlighted, at the right, with its facts and what you can do to it ------------------------
  const prev = $('search-prev');
  let side = -1; // the row of the preview the keys are on; -1 while they are in the list
  let acts = []; // what the preview's rows do, in order
  const KIND = { Pages: 'Page', Users: 'Person', Groups: 'Group', Computers: 'Computer', Devices: 'Device', Network: 'Network device', Links: 'Link', Sensors: 'Sensor', Settings: 'Setting', Actions: 'Action' };
  const BY_GO = { ad: { users: 'Users', groups: 'Groups', computers: 'Computers' }, pc: 'Devices', net: 'Network', url: 'Links' };
  // A recent thing as it is now, when it is still there to be found.
  const whole = (x) => {
    if (x.group !== 'Recent') return x;
    const now = everything().find((y) => y.ref === x.ref);
    const g = BY_GO[x.go?.t];
    return now || { ...x, group: (typeof g === 'object' ? g[x.go.page] : g) || (x.kind === 'Sensor' ? 'Sensors' : 'Pages') };
  };
  const cap = (s) => String(s || '').replace(/^./, (c) => c.toUpperCase());
  const facts = (x) => {
    const o = x.of || {};
    switch (x.group) {
      case 'Pages': return [['Section', x.hint], ['Shortcut', x.key ? `G then ${x.key.toUpperCase()}` : 'None']];
      case 'Users': case 'Groups': case 'Computers': {
        // What the search answered with, and more when the list it is in has been read (users.js).
        const full = R.adPeek?.(x.go.page, x.go.key);
        return [...(x.group === 'Users' ? [['Logon name', o.username || x.go.key]] : []),
          ...(full && x.group !== 'Groups' ? [['Status', full.locked ? 'Locked out' : full.enabled === false ? 'Disabled' : 'Enabled'], ['Last sign-in', full.lastSignIn ? R.when(full.lastSignIn) : 'Never']] : []),
          ...(full && x.group === 'Groups' ? [['Group type', full.security ? 'Security' : 'Distribution'], ['Group scope', full.scope]] : []),
          ['OU', o.where || full?.where]];
      }
      case 'Devices': return [['Status', o.online ? 'Online' : 'Offline'], ['Operating system', o.os], ['Signed in', o.user], ['Last seen', o.lastSeen ? R.when(o.lastSeen) : ''], ['Client', o.version]];
      case 'Network': return [['Type', cap(o.kind)], ['IP address', o.ip], ['Status', o.isNew ? 'New' : o.online ? 'Online' : 'Offline'], ['Vendor', o.vendor], ['MAC address', o.mac]];
      case 'Links': return [['Address', x.hint], ['Group', o.group]];
      case 'Sensors': return [['Type', cap(o.type)], ['Target', o.target], ['Status', cap(o.status)]];
      case 'Actions': return [['Where', x.hint]];
      default: return [['Where', x.hint]];
    }
  };
  // A thing's own panel has its buttons: this waits for the panel to open, then presses one.
  const inPanel = (find) => {
    const started = Date.now();
    const look = () => {
      const b = R.panel.el.open ? find(R.panel.el) : null;
      if (b && !b.disabled) b.click();
      else if (Date.now() - started < 6000) setTimeout(look, 120);
    };
    setTimeout(look, 150);
  };
  // What you can do to it from here: rows for what is done most, and Actions, which opens the thing's own panel with its
  // Actions menu open (the whole menu, as on its page).
  const does = (x) => {
    const open = { label: x.group === 'Actions' ? 'Run' : 'Open', icon: 'arrow', run: () => run(x.go) };
    if (x.go.t === 'ad') {
      const { page, key } = x.go;
      const may = (cmd) => !!R.adMay?.(cmd);
      const full = R.adPeek?.(page, key);
      return { rows: [open,
        ...(page === 'users' && full?.locked && may('unlock') ? [{ label: 'Unlock account', icon: 'unlock', run: () => R.adOpen(page, key, 'unlock') }] : []),
        ...(page === 'users' && may('password') ? [{ label: 'Reset password…', icon: 'key', run: () => R.adOpen(page, key, 'password') }] : []),
        ...(page === 'groups' && may('members-add') ? [{ label: 'Add members…', icon: 'user-plus', run: () => R.adOpen(page, key, 'members-add') }] : [])],
      more: () => R.adOpen(page, key, 'menu') };
    }
    if (x.go.t === 'pc') return { rows: [open], more: () => { run(x.go); inPanel((p) => p.querySelector('.dw-acts, [data-dw-more]')); } };
    if (x.go.t === 'net' && has('network.scan')) return { rows: [open, { label: 'Scan again', icon: 'refresh', run: () => { run(x.go); inPanel((p) => p.querySelector('[data-net-again]')); } }] };
    return { rows: [open] };
  };
  const sideRows = () => [...prev.querySelectorAll('[data-sp]')].sort((a, b) => a.dataset.sp - b.dataset.sp);
  const sideMark = () => {
    const rows = sideRows();
    side = Math.min(side, rows.length - 1);
    rows.forEach((r, n) => { r.classList.toggle('on', n === side); r.classList.toggle('ent', n === Math.max(0, side)); });
    rows[side]?.scrollIntoView({ block: 'nearest' });
  };
  let prevFor = ''; // what the preview shows, so the same thing again is not drawn again
  const drawPrev = () => {
    const x0 = items[at];
    if (!x0) { prev.innerHTML = ''; prevFor = ''; acts = []; side = -1; return; }
    const x = whole(x0);
    const d = does(x);
    const fs = facts(x).filter(([, v]) => v !== undefined && v !== null && v !== '');
    const html = `<div class="srch-ph"><span class="pic">${svg(x.icon)}</span><div><b>${esc(x.label)}</b><small>${esc(KIND[x.group] || x.group)}</small></div></div>`
      + (fs.length ? `<dl class="srch-facts">${fs.map(([l, v]) => `<dt>${esc(l)}</dt><dd>${esc(v)}</dd>`).join('')}</dl>` : '')
      + `<div class="srch-dos"><div class="srch-doh"><p>What you can do</p>${d.more ? `<button type="button" class="small srch-more" data-sp="${d.rows.length}">Actions${svg('chevron-down', 'chev')}</button>` : ''}</div>`
      + `${d.rows.map((a, n) => `<div class="srch-do" data-sp="${n}">${svg(a.icon)}<span>${esc(a.label)}</span><span class="srch-ent">${kbd('Enter')}</span></div>`).join('')}</div>`;
    acts = [...d.rows.map((a) => a.run), ...(d.more ? [d.more] : [])];
    if (`${x0.ref}|${html}` !== prevFor) { prev.innerHTML = html; prevFor = `${x0.ref}|${html}`; side = -1; }
    sideMark();
  };
  // One of the preview's rows: the window shuts, the thing is remembered as opened, and it is done.
  const doAct = (n) => {
    const x = items[at];
    const act = acts[n];
    if (!x || !act) return;
    hide();
    remember(x);
    act();
  };
  prev.addEventListener('click', (e) => { const r = e.target.closest('[data-sp]'); if (r) doAct(Number(r.dataset.sp)); });
  prev.addEventListener('mousemove', (e) => { const r = e.target.closest('[data-sp]'); if (r && Number(r.dataset.sp) !== side) { side = Number(r.dataset.sp); sideMark(); } });
  const show = () => {
    if (!R.me()) return;
    open = true;
    layer.hidden = false;
    input.value = '';
    at = 0;
    fresh();
    draw();
    input.focus();
  };
  const hide = () => {
    if (!open) return;
    open = false;
    layer.hidden = true;
    input.blur();
  };
  const choose = (i = at) => {
    const x = items[i];
    if (!x) return;
    hide();
    remember(x);
    run(x.go);
  };
  input.addEventListener('input', () => { at = 0; draw(); });
  list.addEventListener('click', (e) => { const it = e.target.closest('[data-si]'); if (it) choose(Number(it.dataset.si)); });
  list.addEventListener('mousemove', (e) => { const it = e.target.closest('[data-si]'); if (it && Number(it.dataset.si) !== at) { at = Number(it.dataset.si); marked(); } });
  layer.querySelector('[data-search-shut]').addEventListener('click', hide);
  $('top-search').addEventListener('click', show);

  // --- The keys: Ctrl+K and / anywhere, arrows, Enter and Esc while it's open, G then a letter for a page ------------------
  const chord = $('search-chord');
  let waitG = 0;
  let chordTimer = 0;
  const chordShow = (on) => {
    clearTimeout(chordTimer);
    chord.hidden = !on;
    if (!on) return;
    const pages = PAGES.filter((p) => can(p.can) && keyOf(p));
    chord.innerHTML = `${kbd('G')}<span>then ${pages.slice(0, 8).map((p) => `<b>${esc(keyOf(p).toUpperCase())}</b> ${esc(p.label)}`).join(', ')}${pages.length > 8 ? ', …' : ''}</span>`;
    chordTimer = setTimeout(() => { waitG = 0; chord.hidden = true; }, 1600);
  };
  window.addEventListener('keydown', (e) => {
    const k = String(e.key || '').toLowerCase();
    const ctrl = e.ctrlKey || e.metaKey;
    if (ctrl && k === 'k' && !e.altKey && !e.shiftKey) {
      if (document.querySelector('dialog[open]:modal') || !R.me()) return;
      e.preventDefault();
      if (open) hide(); else show();
      return;
    }
    if (open) {
      // Up and down move in the list, or in the preview once the right arrow has gone into it (the left arrow comes back).
      if (k === 'arrowdown' || k === 'arrowup') {
        e.preventDefault();
        const n = side >= 0 ? sideRows().length : items.length;
        if (!n) return;
        if (side >= 0) { side = (side + (k === 'arrowdown' ? 1 : -1) + n) % n; sideMark(); } else { at = (at + (k === 'arrowdown' ? 1 : -1) + n) % n; marked(); }
      } else if (k === 'arrowright' && side < 0 && input.selectionStart === input.value.length && sideRows().length && !prev.hidden && prev.offsetParent) { e.preventDefault(); side = 0; sideMark(); }
      else if (k === 'arrowleft' && side >= 0) { e.preventDefault(); side = -1; sideMark(); }
      else if (k === 'enter') { e.preventDefault(); if (side >= 0) doAct(side); else choose(); }
      else if (k === 'escape') { e.preventDefault(); e.stopPropagation(); hide(); }
      else if (k === 'tab') e.preventDefault(); // focus stays in the box
      return;
    }
    const typing = e.target instanceof Element && e.target.closest('input, textarea, select, [contenteditable="true"], [contenteditable=""]');
    if (typing || ctrl || e.altKey || !R.me() || document.querySelector('dialog[open]:modal')) return;
    if (waitG) {
      waitG = 0;
      chordShow(false);
      const to = PAGES.find((p) => can(p.can) && keyOf(p) === k);
      if (to) { e.preventDefault(); location.hash = to.hash; }
      return;
    }
    if (k === 'g' && !e.shiftKey) { waitG = Date.now(); chordShow(true); }
    else if (k === '/') { e.preventDefault(); show(); }
  }, true);

  // --- Settings › Keyboard shortcuts: a letter for each page you can see, kept for you ----------------------------------
  const drawKeys = () => {
    const box = $('keys-list');
    if (!box || box.contains(document.activeElement)) return;
    box.innerHTML = PAGES.filter((p) => can(p.can)).map((p) => `<div class="ds-row"><div class="ds-l"><b>${esc(p.label)}</b><span>${esc(p.where)}${mine[p.id] && mine[p.id] !== p.key ? ` · Default ${p.key ? `G then ${p.key.toUpperCase()}` : 'none'}` : ''}</span></div>`
      + `<div class="ds-r keys-r">${kbd('G')}<span class="keys-then">then</span><input class="ds-input keys-in" data-key-page="${p.id}" value="${esc(keyOf(p).toUpperCase())}" maxlength="1" autocomplete="off" spellcheck="false" aria-label="Key after G for ${esc(p.label)}" placeholder="–"></div></div>`).join('');
    $('keys-reset').disabled = !Object.keys(mine).length;
  };
  const saveKeys = async (page, value) => {
    const k = value.trim().toLowerCase();
    const next = Object.fromEntries(PAGES.map((p) => [p.id, keyOf(p) || '-']));
    next[page] = k || '-';
    const twice = k && PAGES.find((p) => p.id !== page && next[p.id] === k);
    if (twice) {
      R.say('keys-problem', `G then ${k.toUpperCase()} already goes to ${twice.label}. Change that one first, or pick another letter.`);
      drawKeys();
      return;
    }
    try {
      mine = (await send('/api/me/keys', { keys: next })).keys || {};
      R.say('keys-problem', '');
      const p = PAGES.find((x) => x.id === page);
      toast('Shortcut saved.', k ? `G then ${k.toUpperCase()} goes to ${p.label}.` : `${p.label} has no shortcut.`);
    } catch (e) {
      if (!e.cancelled) R.say('keys-problem', e.message);
    }
    drawKeys();
  };
  $('keys-list').addEventListener('change', (e) => { const i = e.target.closest('[data-key-page]'); if (i) saveKeys(i.dataset.keyPage, i.value); });
  $('keys-list').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-key-page]')) e.target.blur(); });
  $('keys-list').addEventListener('focusout', () => setTimeout(drawKeys, 0));
  $('keys-reset').addEventListener('click', async () => {
    try {
      mine = (await send('/api/me/keys/reset', {})).keys || {};
      R.say('keys-problem', '');
      toast('Shortcuts reset.', 'Every page has its default letter again.');
    } catch (e) {
      if (!e.cancelled) R.say('keys-problem', e.message);
    }
    drawKeys();
  });
  document.addEventListener('rabbidlab:me', loadKeys);
  document.addEventListener('rabbidlab:show', (e) => { if (e.detail[0] === 'settings' && e.detail[1] === 'keys') drawKeys(); });
})();
