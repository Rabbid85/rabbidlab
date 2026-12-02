// Sync (Directory): every domain controller with every other, then Microsoft 365 through Entra Connect (SyncRun.cs).
// The page: Sync all, Sync DCs and Sync Microsoft 365 with Delta or Full (the last two only where Entra Connect was found
// in the domain), then two grids (grid.js): each DC and Microsoft 365 with the flask and its line, and every change seen,
// newest first. Every row opens the side panel, where a failure says why and can retry.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, get, send, when, where, head, clock: time, count: plural, section, none, qa } = R;

  const ICON = { user: 'user', group: 'users', computer: 'laptop', contact: 'user', ou: 'folder', other: 'list' };
  const FILTERS = [['all', 'Everything'], ['user', 'Users'], ['group', 'Groups'], ['computer', 'Computers'], ['bad', 'Problems']];
  const FLASK_IN = 'M10 3.6v5.8L4.6 18.4A1.7 1.7 0 0 0 6.1 21h11.8a1.7 1.7 0 0 0 1.5-2.6L14 9.4V3.6z';
  const FLASK = 'M9 3h6M10 3v6.2L4.6 18.4A1.7 1.7 0 0 0 6.1 21h11.8a1.7 1.7 0 0 0 1.5-2.6L14 9.2V3';

  let data = null; // /api/sync
  let type = 'delta';
  let filter = 'all';
  let timer = null;
  let wasRunning = false;

  const at = (iso) => (iso && new Date(iso).toDateString() === new Date().toDateString() ? time(iso) : when(iso));
  const strip = (pairs) => `<div class="dw-strip">${pairs.map(([l, v]) => `<div><span class="l">${l}</span><span class="v">${esc(v)}</span></div>`).join('')}</div>`;
  const m365Label = (m) => (m.label || '').replace('{at}', time(m.at));
  const dcNames = () => (data?.dcs || []).map((d) => d.name);
  const missingSomewhere = (c) => dcNames().some((n) => c.places[n] === 'pending');

  // The flask fills with the part's progress, then gives way to a tick or a cross; the line along the row's foot does the same.
  const flask = (id) => {
    return `<span class="sy-ind"><svg class="fk-svg" viewBox="0 0 24 24"><defs><clipPath id="${id}"><path d="${FLASK_IN}"/></clipPath></defs><g clip-path="url(#${id})">`
      + `<rect class="fk-liq" x="0" y="0" width="24" height="24"/><circle class="fk-b" cx="10.6" cy="19" r="1"/><circle class="fk-b b2" cx="13.6" cy="19.4" r=".8"/></g><path class="fk-glass" d="${FLASK}"/></svg>`
      + `${svg('check', 'sy-ok')}${svg('x', 'sy-bad')}</span>`;
  };
  // A sync can finish between two answers, so the flask creeps up on its own while a row waits or runs, and a row that
  // has just finished fills to the top before the tick takes its place.
  const paint = (el, part, label) => {
    clearTimeout(Number(el.dataset.done || 0));
    const was = el.dataset.s;
    const going = part.s === 'wait' || part.s === 'run';
    const creep = going ? Math.min(part.s === 'run' ? 0.85 : 0.3, Number(el.dataset.creep || 0) + 0.12) : 0;
    el.dataset.creep = String(creep);
    // Only forward is animated: back to empty, or a new pass starting lower, jumps there.
    const show = (s, f) => {
      const snap = f < Number(el.dataset.f || 0) - 0.001 || (el.dataset.s === 'ok' && s !== 'ok');
      el.classList.toggle('snap', snap);
      el.dataset.s = s;
      el.dataset.f = String(f);
      el.querySelector('.fk-liq').style.transform = `scaleY(${f})`;
      el.querySelector('.sy-ln i').style.width = `${s === 'ok' ? 100 : s === 'idle' ? 0 : f * 100}%`;
      if (snap) requestAnimationFrame(() => requestAnimationFrame(() => el.classList.remove('snap')));
    };
    el.querySelector('.sy-lab').textContent = label;
    if (part.s === 'ok' && (was === 'wait' || was === 'run')) {
      show('run', 1);
      el.dataset.done = String(setTimeout(() => show('ok', 1), 1000));
      return;
    }
    show(part.s, going ? Math.max(part.s === 'run' ? part.f : 0, creep) : ['ok', 'bad'].includes(part.s) ? part.f : 0);
  };

  // --- Drawing ------------------------------------------------------------------------------------------------------
  const drawHero = () => {
    const changes = data.changes || [];
    const waiting = changes.filter(missingSomewhere).length;
    const reachable = data.dcs.filter((d) => d.s !== 'bad').length;
    $('sync-state').textContent = data.running ? 'Sync in progress.' : waiting ? `${plural(waiting, 'change')} pending replication.` : 'All domain controllers are in sync.';
    $('sync-n-waiting').textContent = String(waiting);
    $('sync-n-dcs').textContent = `${reachable} of ${data.dcs.length}`;
    // What the check for a sync to Entra ID found in the domain (SyncScan.cs EntraSync): Entra Connect, with when it last
    // synced from here; Entra Cloud Sync, which runs by itself; or neither.
    const kind = data.entra?.kind || '';
    $('sync-lead').textContent = kind === 'connect' ? 'Replicate changes between your domain controllers and sync to Microsoft 365.'
      : kind === 'cloud' ? 'Replicate changes between your domain controllers. Entra Cloud Sync sends them to Microsoft 365.' : 'Replicate changes between your domain controllers.';
    $('sync-l-m365').textContent = kind === 'connect' ? 'Last Microsoft 365 sync' : 'Sync to Entra ID';
    const n = $('sync-n-m365');
    n.textContent = kind === 'connect' ? (data.m365?.at ? at(data.m365.at) : 'Not yet') : kind === 'cloud' ? 'Cloud Sync' : 'None found';
    n.parentElement.dataset.tip = kind === 'connect' ? `Entra Connect on ${data.entra.server}${data.entra.tenant ? `, to ${data.entra.tenant}` : ''}.`
      : kind === 'cloud' ? 'The service account of Entra Cloud Sync was found in this domain. It syncs by itself, about every 2 minutes.'
        : 'Checked this domain for Entra Connect (its MSOL_ account) and Entra Cloud Sync (its service account). Neither was found.';
    $('rail-sync-dot').hidden = !data.dcs.some((d) => d.s === 'bad');
  };

  const actions = () => {
    const may = has('ad.change') && data.canSync;
    const why = !has('ad.change') ? 'Your role does not include syncing.' : !data.canSync ? 'Set up the service account first.' : '';
    const dcWhy = why || (!data.windows ? 'Syncing domain controllers requires Rabbid Lab on Windows.' : '');
    const btn = (run, cls, icon, label, off) => `<button type="button" class="${cls}" data-sy-run="${run}"${off ? ` disabled data-tip="${esc(off)}"` : ''}>${svg(icon)}${label}</button>`;
    // Without Entra Connect there is one sync, the domain controllers': Sync all would do the same.
    return `<div class="sy-acts">${data.m365 ? btn('all', 'primary sy-btn', 'refresh', 'Sync all', data.running ? 'A sync is running.' : dcWhy) : ''}`
      + `${btn('dcs', data.m365 ? 'sy-btn sy-btn2' : 'primary sy-btn', data.m365 ? 'server' : 'refresh', 'Sync DCs', data.running ? 'A sync is running.' : dcWhy)}`
      + `${data.m365 ? btn('m365', 'sy-btn sy-btn2', 'cloud', 'Sync Microsoft 365', data.running ? 'A sync is running.' : why) : ''}<span class="grow"></span>`
      + (data.m365 ? `<span class="sy-type"><span class="sy-typel">Microsoft 365</span><span class="sy-seg" role="group" aria-label="Microsoft 365 sync type">`
        + `<button type="button" data-sy-type="delta" aria-pressed="${type === 'delta'}" data-tip="Syncs only what changed. Usually under a minute.">Delta</button>`
        + `<button type="button" data-sy-type="full" aria-pressed="${type === 'full'}" data-tip="Re-imports every object. Minutes to hours.">Full</button></span></span>` : '')
      + '</div>'
      + (type === 'full' && data.m365 ? `<p class="sy-info">${svg('alert')}<span>A <b>full sync</b> re-imports every object from AD and Entra ID and re-applies every sync rule. It can take minutes on a small domain or hours on a large one, and other syncs wait until it finishes. Use it after changing sync rules or filtering, or when sync is stuck.</span></p>` : '');
  };

  // --- The two lists, as grids (grid.js) ----------------------------------------------------------------------------
  // The domain controllers, and Microsoft 365 where Entra Connect was found. The flask and the row's line are painted
  // after the grid has drawn, so a row is not drawn again while its sync runs.
  const has1 = (p) => p === 'origin' || p === 'ok';
  const ms = (iso) => new Date(iso).getTime();
  const dcPicked = new Set();
  const feedPicked = new Set();
  const tick = (attr, key, label, set) => `<label class="tk"><input type="checkbox" data-sy-${attr}="${esc(key)}" aria-label="Select ${esc(label)}"${set.has(key) ? ' checked' : ''}></label>`;
  const tickAll = (attr) => `<label class="tk"><input type="checkbox" data-sy-${attr}-all aria-label="Select all"></label>`;
  const dcList = () => [...data.dcs.map((d) => ({ key: `dc:${d.name}`, name: d.name, where: [d.site, d.readOnly ? 'read-only' : ''].filter(Boolean).join(', ') || d.host, part: d, label: d.label })),
    ...(data.m365 ? [{ key: 'm365', name: 'Microsoft 365', where: `Entra Connect on ${data.m365.server}`, part: data.m365, label: m365Label(data.m365) }] : [])];
  const DC_COLS = [
    { key: 'name', label: 'Domain controller', w: 260, fixed: true, get: (r) => r.name, cell: (r) => `<span class="sy-name">${flask(`sy-fk-${r.key.replace(/\W/g, '-')}`)}<b class="ell">${esc(r.name)}</b></span>` },
    { key: 'where', label: 'Where', w: 260, on: true, get: (r) => r.where },
    { key: 'state', label: 'State', w: 340, on: true, get: (r) => r.label, word: (r) => r.label, cell: () => '<span class="sy-st"><span class="sy-lab"></span></span>' },
  ];
  // Every change in the window: a copy made from here, or a change that reached every DC without one (where it was
  // made, what it is, how many DCs have it).
  const feedList = () => {
    const names = dcNames();
    const copied = new Set((data.feed || []).map((e) => e.change));
    return [...(data.feed || []).map((e) => ({ key: `feed:${e.id}`, at: e.at, kind: e.kind, bad: e.s !== 'ok', where: `${e.from} → ${e.to}`, name: e.name, what: e.what, s: e.s,
      word: e.s === 'bad' ? 'Failed' : e.s === 'notyet' ? 'Not replicated yet' : e.m ? 'Exported' : 'Replicated', icon: e.s === 'bad' ? 'x' : e.s === 'notyet' ? 'alert' : 'check' })),
    ...(data.changes || []).filter((c) => !copied.has(c.id)).map((c) => {
      const n = names.filter((x) => has1(c.places[x])).length;
      const s = n === names.length ? 'ok' : names.some((x) => c.places[x] === 'pending') ? 'pending' : 'unknown';
      return { key: `chg:${c.id}`, at: c.at, kind: c.kind, bad: s === 'pending', where: c.on || 'Unknown DC', name: c.name, what: c.what, s,
        word: n === names.length ? 'Replicated to all DCs' : `Replicated to ${n} of ${names.length} DCs`, icon: s === 'ok' ? 'check' : s === 'pending' ? 'history' : 'alert' };
    })].filter((x) => filter === 'all' || (filter === 'bad' ? x.bad : x.kind === filter));
  };
  const FEED_COLS = [
    { key: 'when', label: 'When', w: 150, on: true, nogroup: true, get: (r) => ms(r.at), text: (r) => r.at, cell: (r) => `<span class="muted ell">${esc(at(r.at))}</span>` },
    { key: 'where', label: 'Where', w: 180, on: true, get: (r) => r.where },
    { key: 'name', label: 'Name', w: 240, fixed: true, get: (r) => r.name, cell: (r) => `<span class="sy-obj">${svg(ICON[r.kind] || 'list')}<b>${esc(r.name)}</b></span>` },
    { key: 'what', label: 'Change', w: 360, on: true, get: (r) => r.what },
    { key: 'result', label: 'Result', w: 210, on: true, get: (r) => r.word, cell: (r) => `<span class="sy-cell" data-s="${esc(r.s)}">${svg(r.icon)}<span>${esc(r.word)}</span></span>` },
  ];
  // Made when the page's cards are (again): a grid listens on its own table.
  let dcGrid = null;
  let feedGrid = null;
  const makeGrids = () => {
    dcGrid = R.grid({ el: $('sy-rows'), store: 'rabbidlab.sync', key: 'dcs', cols: DC_COLS,
      lead: { w: 18, head: tickAll('dc'), cell: (r) => tick('dc', r.key, r.name, dcPicked) }, tail: { w: 8, cell: () => '<span class="sy-ln"><i></i></span>' },
      row: (r) => ` data-sy-open="${esc(r.key)}" data-s="idle"`, rowClass: (r) => (dcPicked.has(r.key) ? 'picked' : ''), empty: 'No domain controllers found.',
      redraw: () => draw(), picked: () => dcPicked.size });
    feedGrid = R.grid({ el: $('sy-feed'), store: 'rabbidlab.sync', key: 'changes', cols: FEED_COLS, sort: { key: 'when', dir: -1 },
      lead: { w: 18, head: tickAll('chg'), cell: (r) => tick('chg', r.key, r.name, feedPicked) },
      row: (r) => ` data-sy-open="${esc(r.key)}"`, rowClass: (r) => (feedPicked.has(r.key) ? 'picked' : ''), empty: () => (filter === 'all' ? 'No changes in the last day.' : 'No changes of this kind.'),
      redraw: () => draw(), picked: () => feedPicked.size });
  };
  // The ticks and each list's Actions, with how many are ticked.
  const actButton = (id, tip) => `<button type="button" class="small" id="${id}" aria-haspopup="menu" disabled data-tip="${tip}">Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}</button>`;
  const drawTicks = () => {
    for (const [table, attr, set, button, tip, grid] of [['sy-rows', 'syDc', dcPicked, 'sy-dc-act', 'Select rows first', dcGrid], ['sy-feed', 'syChg', feedPicked, 'sy-feed-act', 'Select changes first', feedGrid]]) {
      R.grid.ticks($(table), attr, set);
      const b = $(button);
      b.disabled = !set.size;
      b.dataset.tip = set.size ? '' : tip;
      b.querySelector('.cnt').hidden = !set.size;
      b.querySelector('.cnt').textContent = set.size;
      grid.recount();
    }
  };
  const openActs = (button) => {
    const dcs = button.id === 'sy-dc-act';
    const [set, grid, list, file] = dcs ? [dcPicked, dcGrid, dcList, 'sync-domain-controllers-selected'] : [feedPicked, feedGrid, feedList, 'sync-changes-selected'];
    R.actions.open(button, { items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }],
      pick: (act) => { if (act === 'export') grid.csv(grid.sorted(list().filter((r) => set.has(r.key))), file); else { set.clear(); drawTicks(); } } });
  };
  const drawLists = () => {
    const dcs = dcList();
    const feed = feedList();
    for (const [set, list] of [[dcPicked, dcs], [feedPicked, feed]]) [...set].forEach((k) => { if (!list.some((r) => r.key === k)) set.delete(k); });
    dcGrid.tools($('sy-dc-tools'));
    dcGrid.draw(dcs);
    for (const r of dcs) {
      const row = $('sy-rows').querySelector(`[data-sy-open="${CSS.escape(r.key)}"]`);
      if (row) paint(row, r.part, r.label);
    }
    feedGrid.tools($('sy-feed-tools'));
    feedGrid.draw(feed);
    drawTicks();
  };

  const draw = () => {
    const body = $('sync-body');
    R.skeleton(body, '');
    const changes = data.changes || [];
    const waiting = changes.filter(missingSomewhere).length;
    if (!body.querySelector('#sy-rows')) {
      body.innerHTML = '<div class="gcard sy-card"><div class="sy-head"><h2 id="sy-title"></h2><p class="muted" id="sy-sub"></p></div><div id="sy-acts"></div>'
        + `<div class="gbar">${actButton('sy-dc-act', 'Select rows first')}<div id="sy-dc-tools"></div></div><div class="table adt drows sy-dcs" id="sy-rows"></div></div>`
        + `<div class="gcard"><div class="gbar"><span class="sy-gtitle" id="sy-ftitle">Recent changes</span>${actButton('sy-feed-act', 'Select changes first')}<span class="sy-seg" id="sy-filters"></span><div id="sy-feed-tools"></div></div>`
        + '<div class="table adt drows" id="sy-feed"></div></div>';
      makeGrids();
    }
    $('sy-title').textContent = waiting ? `${plural(waiting, 'change')} pending replication` : 'All domain controllers are in sync';
    // The list keeps a day of changes, or more when a DC has been missing some for longer.
    const span = Date.now() - new Date(data.since) < 25 * 3600000 ? 'in the last day' : `since ${at(data.since)}`;
    $('sy-sub').textContent = `${changes.length ? plural(changes.length, 'change') : 'No changes'} ${span}${data.more ? ', the newest 300 shown' : ''}.${data.last ? ` Last sync at ${at(data.last)}.` : ''}`;
    $('sy-acts').innerHTML = actions();
    $('sy-filters').innerHTML = FILTERS.map(([v, t]) => `<button type="button" data-sy-filter="${v}" aria-pressed="${filter === v}">${t}</button>`).join('');
    drawLists();
    drawHero();
    if (panel.is('sync') && openKey) openPanel(openKey, true);
    else mark('');
  };

  // --- The side panel -----------------------------------------------------------------------------------------------
  let openKey = '';
  const changeList = (list, place) => `<div class="dw-list">${list.map((c) => `<div class="mrow"><span class="pic small">${svg(ICON[c.kind] || 'list')}</span>`
    + `<div class="two"><b>${esc(c.name)}</b><small>${esc(`${c.what} on ${c.on || 'an unknown DC'} at ${at(c.at)}`)}</small></div>`
    + `<span class="sy-cell" data-s="${esc(c.places[place])}">${svg(c.places[place] === 'notyet' ? 'alert' : 'history')}<span>${c.places[place] === 'notyet' ? 'Not replicated at sync time' : 'Pending'}</span></span></div>`).join('')}</div>`;
  const eventList = (list, word) => `<div class="dw-list">${list.map((e) => `<div class="mrow"><span class="pic small">${svg(ICON[e.kind] || 'list')}</span>`
    + `<div class="two"><b>${esc(e.name)}</b><small>${esc(`${e.what}, ${word(e)} ${at(e.at)}`)}</small></div></div>`).join('')}</div>`;
  const trouble = (error, advice) => section('What went wrong', `<div class="sy-err"><b>${esc(error)}</b>${advice ? `<p>${esc(advice)}</p>` : ''}</div>`);
  const details = (list) => `<ul class="does">${list.map((d) => {
    const i = d.indexOf(': ');
    return i > 0 ? `<li><b>${esc(d.slice(0, i))}</b><span>${esc(d.slice(i + 2))}</span></li>` : `<li><b>${esc(d)}</b><span></span></li>`;
  }).join('')}</ul>`;

  const dcPanel = (d) => {
    const missing = (data.changes || []).filter((c) => c.places[d.name] === 'pending');
    const copied = (data.feed || []).filter((e) => e.to === d.name && e.s === 'ok').slice(0, 8);
    const may = has('ad.change') && data.canSync && data.windows && !data.running;
    return head('server', d.name, [d.host, d.site, d.readOnly ? 'Read-only' : ''].filter(Boolean).join(' · '))
      + (d.s === 'bad' && may ? `<div class="dw-bar">${qa('data-sy-run="dcs"', 'refresh', 'Retry')}</div>` : '')
      + strip([['State', d.label], ['Site', d.site || 'Unknown'], ['Missing', String(missing.length)]])
      + (d.error ? trouble(d.error, d.advice) : '')
      + section(`Pending on this DC <small>${missing.length}</small>`, missing.length ? changeList(missing, d.name) : none('None. This domain controller is in sync.'))
      + (copied.length ? section('Recently replicated to this DC', eventList(copied, (e) => `from ${e.from} at`)) : '');
  };
  const m365Panel = () => {
    const m = data.m365;
    const open = (data.changes || []).filter((c) => ['pending', 'notyet'].includes(c.places.M365));
    const sent = (data.feed || []).filter((e) => e.m && e.s === 'ok').slice(0, 8);
    const may = has('ad.change') && data.canSync && !data.running;
    return head('cloud', 'Microsoft 365', `Entra Connect on ${m.server}`)
      + (may && m.client && m.online ? `<div class="dw-bar">${qa('data-sy-run="m365"', 'refresh', m.s === 'bad' ? 'Retry' : 'Sync Microsoft 365')}</div>` : '')
      + strip([['State', m365Label(m)], ['Last sync', m.at ? at(m.at) : 'Never'], ['Next scheduled sync', m.next ? at(m.next) : 'Every 30 minutes']])
      + (m.error ? trouble(m.error, m.advice) : '')
      + section(`Not exported yet <small>${open.length}</small>`, (open.length ? changeList(open, 'M365') : none('None. All synced changes have been exported.'))
        + '<p class="dw-how">Entra Connect also runs a delta sync every 30 minutes, so some of these may already be in Microsoft 365. Computers and OUs are not synced to Microsoft 365.</p>')
      + (sent.length ? section('Recently exported', eventList(sent, () => 'exported')) : '');
  };
  const feedPanel = (e) => {
    const word = e.s === 'bad' ? 'Failed' : e.s === 'notyet' ? 'Not replicated yet' : e.m ? 'Exported' : 'Replicated';
    const run = e.s === 'bad' ? 'dcs' : e.s === 'notyet' ? 'all' : '';
    const may = has('ad.change') && data.canSync && !data.running && (run !== 'dcs' || data.windows);
    return head(ICON[e.kind] || 'list', `${e.from} → ${e.to}`, `${at(e.at)} · ${e.name}, ${e.what.toLowerCase()}`)
      + (run && may ? `<div class="dw-bar">${qa(`data-sy-run="${run}"`, 'refresh', run === 'dcs' ? 'Retry' : 'Sync all')}</div>` : '')
      + strip([['Result', word], ['Change', e.name], ['Kind', e.kind === 'ou' ? 'OU' : e.kind.charAt(0).toUpperCase() + e.kind.slice(1)]])
      + (e.s !== 'ok' && e.why ? trouble(e.why, e.s === 'bad' ? (data.dcs.find((d) => d.name === e.to)?.advice || '') : 'Sync all replicates it to every domain controller first, then exports it to Microsoft 365.') : '')
      + section('What changed', e.details?.length ? details(e.details) : none(e.what));
  };
  // One change: where it is on each domain controller and in Microsoft 365, and what changed.
  const PLACE = { origin: 'Originating DC', ok: 'Replicated', pending: 'Pending', unknown: 'Unreachable' };
  const M365_PLACE = { ok: 'Exported', pending: 'Not exported yet', notyet: 'Not on every DC at sync time', na: 'Not synced to Microsoft 365' };
  const changePanel = (c) => {
    const missing = dcNames().some((n) => c.places[n] === 'pending');
    const may = has('ad.change') && data.canSync && data.windows && !data.running;
    const where = data.dcs.map((d) => `<div class="mrow"><span class="pic small">${svg('server')}</span><div class="two"><b>${esc(d.name)}</b><small>${esc(d.site || d.host)}</small></div>`
      + `<span class="sy-cell" data-s="${esc(c.places[d.name])}">${svg(has1(c.places[d.name]) ? 'check' : c.places[d.name] === 'pending' ? 'history' : 'alert')}<span>${PLACE[c.places[d.name]] || 'Unknown'}</span></span></div>`).join('')
      + (data.m365 ? `<div class="mrow"><span class="pic small">${svg('cloud')}</span><div class="two"><b>Microsoft 365</b><small>Entra Connect on ${esc(data.m365.server)}</small></div>`
        + `<span class="sy-cell" data-s="${esc(c.places.M365)}">${svg(c.places.M365 === 'ok' ? 'check' : c.places.M365 === 'na' ? 'minus' : 'history')}<span>${M365_PLACE[c.places.M365] || 'Unknown'}</span></span></div>` : '');
    return head(ICON[c.kind] || 'list', c.name, [c.what, c.sub].filter(Boolean).join(' · '))
      + (missing && may ? `<div class="dw-bar">${qa('data-sy-run="dcs"', 'refresh', 'Sync DCs')}</div>` : '')
      + strip([['Originating DC', c.on || 'Unknown'], ['When', at(c.at)], ['Kind', c.kind === 'ou' ? 'OU' : c.kind.charAt(0).toUpperCase() + c.kind.slice(1)]])
      + section('Replication status', `<div class="dw-list">${where}</div>`)
      + section('What changed', c.details?.length ? details(c.details) : none(c.what))
      + '<p class="dw-how">Active Directory stores only current values, so previous values are not shown.</p>';
  };
  const openPanel = (key, again = false) => {
    const d = key.startsWith('dc:') ? data.dcs.find((x) => x.name === key.slice(3)) : null;
    const e = key.startsWith('feed:') ? (data.feed || []).find((x) => x.id === key.slice(5)) : null;
    const c = key.startsWith('chg:') ? (data.changes || []).find((x) => x.id === key.slice(4)) : null;
    const html = d ? dcPanel(d) : key === 'm365' && data.m365 ? m365Panel() : e ? feedPanel(e) : c ? changePanel(c) : '';
    if (!html) {
      if (again) panel.close();
      return;
    }
    openKey = key;
    panel.body.innerHTML = html;
    if (!again) panel.open('sync', key);
    mark(key);
  };
  const mark = (key) => document.querySelectorAll('#page-sync [data-sy-open]').forEach((r) => r.classList.toggle('on', r.dataset.syOpen === key));

  // --- Reading and syncing ------------------------------------------------------------------------------------------
  const stopPolling = () => { clearTimeout(timer); timer = null; };
  // Asked again while the page is open: every second while a sync runs, so each step shows as it lands, and every 8 seconds
  // otherwise, so a change made anywhere shows up here by itself. Only an answer that differs is drawn.
  const again = (ms) => { if (where()[0] === 'sync' && !document.hidden) timer = setTimeout(() => load(), ms); };
  let drawn = '';
  const load = async (fresh = false) => {
    stopPolling();
    let next;
    try {
      next = await get(`/api/sync${fresh ? '?fresh=true' : ''}`);
    } catch (err) {
      // A look in the background that fails leaves the page as it was and tries again in a while.
      if (data && !fresh) { again(30000); return; }
      R.skeleton($('sync-body'), '');
      $('sync-body').innerHTML = `<div class="gcard sy-card"><p class="sy-problem">${esc(err.message)}</p></div>`;
      $('sync-state').textContent = 'Unable to read Active Directory.';
      if (!data) for (const id of ['sync-n-waiting', 'sync-n-dcs', 'sync-n-m365']) $(id).textContent = '—';
      return;
    }
    data = next;
    const text = JSON.stringify(data);
    if (text !== drawn || data.running || !$('sy-rows')) {
      drawn = text;
      draw();
    }
    if (wasRunning && !data.running) finished();
    wasRunning = data.running;
    again(data.running ? 1000 : 8000);
  };
  const finished = () => {
    const bad = data.dcs.filter((d) => d.s === 'bad').map((d) => d.name);
    const m = data.m365?.s === 'bad';
    if (data.problem) toast('Sync failed.', data.problem, { tone: 'warn' });
    else if (bad.length || m) toast('Sync completed with errors.', `${[...bad, ...(m ? ['Microsoft 365'] : [])].join(', ')} did not sync. Select a row for details.`, { tone: 'warn' });
    else if (data.what !== 'm365' && !data.copied) toast('Sync complete.', `All domain controllers were already in sync.${data.what === 'all' && data.m365?.s === 'ok' ? ' Microsoft 365 synced.' : ''}`);
    else toast('Sync complete.', 'All domain controllers are in sync.');
  };
  const run = async (what) => {
    try {
      data = await send('/api/sync', { what, full: type === 'full' });
      wasRunning = true;
      draw();
      timer = setTimeout(() => load(), 800);
    } catch (err) {
      toast('Sync could not start.', err.message, { tone: 'warn' });
    }
  };

  $('page-sync').addEventListener('click', (e) => {
    // A tick, then a list's Actions; anything else on a row opens it.
    for (const [id, attr, set] of [['sy-rows', 'syDc', dcPicked], ['sy-feed', 'syChg', feedPicked]]) {
      const table = $(id);
      if (!table?.contains(e.target)) continue;
      const ticked = R.grid.tick(e, table, attr, set);
      if (ticked !== null) {
        if (ticked) drawTicks();
        return;
      }
    }
    const acts = e.target.closest('#sy-dc-act, #sy-feed-act');
    if (acts) { openActs(acts); return; }
    const t = e.target.closest('[data-sy-run], [data-sy-type], [data-sy-filter], [data-sy-open]');
    if (!t || t.disabled) return;
    if (t.dataset.syRun) run(t.dataset.syRun);
    else if (t.dataset.syType) { type = t.dataset.syType; $('sy-acts').innerHTML = actions(); }
    else if (t.dataset.syFilter) { filter = t.dataset.syFilter; draw(); }
    else if (panel.shows('sync', t.dataset.syOpen)) { panel.close(); mark(''); }
    else openPanel(t.dataset.syOpen);
  });
  panel.body.addEventListener('click', (e) => {
    const t = e.target.closest('[data-sy-run]');
    if (t && panel.is('sync')) run(t.dataset.syRun);
  });
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] !== 'sync') { stopPolling(); return; }
    if (!data) R.skeleton($('sync-body'), 'rows', 6);
    load(true);
  });
  document.addEventListener('visibilitychange', () => { if (!document.hidden && where()[0] === 'sync' && data) load(); });
})();
