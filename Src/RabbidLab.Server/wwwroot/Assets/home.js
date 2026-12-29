// Overview: the computers with how they stand, what in the lab is waiting for someone, the jobs running now (Queue.cs), what was done last, and what home-parts.js adds. Each person arranges their own (board.js, Dashboard.cs). With the computers in the middle, a line of What needs you changes the list there.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, get, live, since, many, panel, sure } = R;
  const { fit, line, put } = R.homeParts;
  const D = R.devices;
  const box = $('hm');
  const onPage = () => R.where()[0] === 'overview';
  // Where a part is while the page is shown: { el, wide }, or null.
  const at = (id) => { const c = onPage() && board.at(id); return c ? { el: box.querySelector(`[data-hm="${id}"]`), wide: c === 'mid' } : null; };
  const more = R.homeParts.make({ at, looking: (id) => onPage() && board.looking() === id, seen: (id) => { if (board.looking() === id) board.look(); } });
  const { seesJobs } = more;

  // --- What is wrong with a computer ---
  let jobs = { running: [], failed: [], work: [] };
  const view = (k) => D.views.find((v) => v?.[0] === k)[2];
  const [updates, restart, disk] = ['updates', 'restart', 'disk'].map(view);
  const off = (c) => D.stateOf(c) === 'offline';
  // tone, icon, name (one: for a single computer), what it means, whether a computer has it, and none: how the line under them says no computer has it.
  // fix: the button, the permission it takes, what it does, and the job that shows on the button while it runs.
  const ISSUES = {
    down: { tone: 'bad', icon: 'server', name: 'Servers offline', one: 'Server offline', about: 'Not connected to Rabbid Lab', none: 'servers offline', has: (c) => c.winServer && off(c),
      fix: { label: 'Wake', perm: 'seats.actions', run: (on) => D.wake(on).then(sent) } },
    disk: { tone: 'bad', icon: 'disk', name: 'Disks almost full', one: 'Disk almost full', about: 'Less than 15% free on C:', none: 'full disks', has: disk,
      fix: { label: 'Clear temp files…', perm: 'seats.scripts.run', run: (on) => D.run('script', on, 'builtin-clear-temp'), kind: 'script', pick: 'builtin-clear-temp' } },
    antivirus: { tone: 'bad', icon: 'shield', name: 'Antivirus off', about: 'Windows says it is not protected', none: 'computers with antivirus off', has: (c) => c.inventory?.antivirus === false },
    failed: { tone: 'bad', icon: 'alert', name: 'Jobs failed', one: 'Job failed', about: 'Not run again or marked as resolved', none: 'failed jobs', has: (c) => jobs.failed.includes(c.id) },
    updates: { tone: 'warn', icon: 'download', name: 'Updates missing', about: 'Windows updates that are not installed yet', none: 'missing updates', has: updates,
      fix: { label: 'Install updates…', perm: 'seats.actions', run: (on) => D.run('updates', on), kind: 'updates' } },
    restart: { tone: 'warn', icon: 'restart', name: 'Restart needed', about: 'An installation finishes after a restart', none: 'computers that need a restart', has: restart,
      fix: { label: 'Restart…', perm: 'seats.actions', run: (on) => D.run('restart', on), kind: 'restart' } },
    bitlocker: { tone: 'warn', icon: 'lock', name: 'BitLocker off', about: 'The Windows drive is not encrypted', none: 'computers with BitLocker off', has: (c) => !c.winServer && c.inventory?.bitLocker === false,
      fix: { label: 'Turn on BitLocker…', perm: 'seats.actions', also: 'jobs.manage', run: (on) => D.run('bitlocker', on), kind: 'bitlocker' } },
    waiting: { tone: 'warn', icon: 'user-check', name: 'Waiting for approval', about: 'The client is installed but not approved yet', none: 'computers waiting for approval', has: (c) => D.stateOf(c) === 'waiting',
      fix: { label: 'Approve…', perm: 'seats.approve', run: (on) => approve(on) } },
  };
  const STATES = [['bad', 'Problem'], ['warn', 'Needs attention'], ['ok', 'Healthy'], ['off', 'Offline']];
  const WORD = Object.fromEntries(STATES);
  const RANK = { bad: 0, warn: 1, off: 2, ok: 3 };
  // Every computer with its problems. One waiting for approval has only that.
  const read = () => D.computers().filter((c) => D.stateOf(c) !== 'rejected').map((c) => {
    const wrong = c.approved ? Object.keys(ISSUES).filter((k) => ISSUES[k].has(c)) : ['waiting'];
    return { id: c.id, c, wrong, tone: wrong.some((k) => ISSUES[k].tone === 'bad') ? 'bad' : wrong.length ? 'warn' : off(c) ? 'off' : 'ok' };
  });
  const worstFirst = () => [...pcs].sort((a, b) => RANK[a.tone] - RANK[b.tone] || b.wrong.length - a.wrong.length);
  const todo = (x) => x.wrong.map((k) => ISSUES[k].one || ISSUES[k].name).join(', ');
  const group = (x) => R.groups.name(x.c.group) || 'No group';

  // --- What fixes it ---
  const list = (xs, end = 'and') => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} ${end} ${xs.at(-1)}`);
  const names = (xs) => (xs.length > 4 ? `${xs.slice(0, 3).join(', ')} and ${xs.length - 3} more` : list(xs));
  const called = (on) => (on.length === 1 ? on[0].computer : `${on.length} computers`);
  const approve = (on) => sure(`Approve ${called(on)}?`, `${on.length === 1 ? '' : `${names(on.map((c) => c.computer))}. `}Approve only computers you recognize. Rabbid Lab can run jobs on ${on.length === 1 ? 'it' : 'them'} from then on.`, 'Approve', () => D.approve(on).then(sent), { safe: true });
  // The computers a problem's button is for: those this person's roles reach.
  const mine = (k, on) => { const { fix } = ISSUES[k]; return !fix || (fix.also && !has(fix.also)) ? [] : on.filter((c) => !c.server && (k === 'waiting' ? has(fix.perm) : D.reaches(fix.perm, c))); };

  // --- The page ---
  let pcs = [];
  let picked = ''; // a tone or a problem the list shows
  let see = ''; // the alerts, checks or devices shown in the middle instead of the computers
  const ticked = new Set(); // computers: what fixes them is then only for these
  const rowsTicked = new Set(); // lines of see's list
  let asked = false; // a job was asked for from the list: once it runs, the ticks go
  let [grid, filter, area] = [null, null, null];
  let fitted = [];
  const part = (k) => box.querySelector(`[data-hm="${k}"]`);
  const link = ([label, hash, perm]) => (!perm || has(perm) ? `<span class="grow"></span><a class="golink" href="${hash}">Open ${label}${svg('right')}</a>` : '');
  const sec = (title, inside, end = '') => `<section class="hm-sec"><header><h2>${title}</h2>${end}</header>${inside}</section>`;
  const START = { left: ['run', 'news'], mid: ['pcs', 'servers'], right: ['needs', 'next'] };
  // Someone whose roles show none of those starts with the links.
  const startOf = () => (Object.values(START).flat().some((id) => PARTS[id].can()) ? START : { left: [], mid: ['links'], right: [] });
  const PARTS = {
    pcs: { title: 'Computers', icon: 'monitor', about: 'Every computer, the worst first', can: () => has('seats.view'), group: 'Devices',
      peek: () => (D.reading() ? undefined : pcs.length ? worstFirst().slice(0, 3).map((x) => [x.tone === 'off' ? '' : x.tone, x.c.computer, todo(x) || WORD[x.tone]]) : 'No computers yet.') },
    needs: { title: 'What needs you', icon: 'alert', about: 'Problems, alerts and new devices', can: () => seesAny(), group: 'Overview', peek: () => (has('seats.view') && D.reading() ? undefined : waits().length ? waits().slice(0, 3) : 'Nothing needs doing.') },
    run: { title: 'Running now', icon: 'play', about: 'Jobs that are running and how far they are', can: seesJobs, group: 'Automation', peek: () => (jobs.running.length ? jobs.running.slice(0, 3).map((j) => ['', j.name, ` of ${all(j)}`]) : 'No jobs are running.') },
    news: { title: 'Recent activity', icon: 'activity', about: 'What was done last, and by whom', can: () => has('activity.view'), group: 'Overview', peek: () => news && (news.length ? news.slice(0, 3).map((e) => [e.result === 'ok' ? '' : e.result === 'warning' ? 'warn' : 'bad', e.title, clock(e.at)]) : 'No activity yet.') },
    ...more.parts,
  };
  const HTML = {
    pcs: () => '<div data-hm="pcs">'
      + `<section class="hm-sec hm-health" data-hm="list"><header><h2>Computers</h2><div class="hm-key" data-hm="key">${STATES.map(([t, w]) => `<button type="button" class="${t}" data-hm-pick="${t}"><i></i><b></b>${w}</button>`).join('')}</div>`
      + '<span class="grow"></span><div class="gbar"><button type="button" class="small" id="hm-do"></button><div id="hm-tools"></div><span id="hm-rows"></span></div></header>'
      + `<div class="hm-band" data-hm="band">${STATES.map(([t, w]) => `<button type="button" class="${t}" data-hm-pick="${t}" aria-label="${w}" data-tip="${w}" hidden></button>`).join('')}</div>`
      + '<div class="gcard"><div id="hm-fbar"></div><div class="table adt drows" id="hm-table"></div></div></section>'
      + `<section class="hm-sec" data-hm="area" hidden><header><h2 data-hm="area-name"></h2><span class="grow"></span><div class="gbar"><button type="button" class="small" id="hm-a-go"></button><div id="hm-a-tools"></div><span id="hm-a-rows"></span></div></header>`
      + '<div class="gcard"><div id="hm-a-fbar"></div><div class="table adt drows" id="hm-a-table"></div></div></section>'
      + `<section class="hm-sec" data-hm="few" hidden><header><h2>Computers</h2>${link(['Devices', '#seats', 'seats.view'])}</header><div data-hm="few-rows"></div></section></div>`,
    run: () => sec(PARTS.run.title, '<div data-hm="run"></div>', '<span class="grow"></span><span class="hm-says" data-hm="run-says"></span>'),
  };
  const boards = R.dashboards({ board: () => board, onPage, note: more.setNote });
  const board = R.board({
    el: box, top: box.parentElement.querySelector('.ptop'), edit: $('hm-edit'), acts: $('hm-acts'), shelf: $('hm-shelf'), parts: PARTS, start: startOf,
    html: (id) => (HTML[id] ? HTML[id]() : sec(PARTS[id].title, `<div data-hm="${id}"></div>`, PARTS[id].open ? link(PARTS[id].open) : '')),
    changed: () => { drawAll(); readNew(); }, looked: (id) => read1(id), editing: boards.editing, cancelled: boards.cancelled, save: boards.saved,
  });

  const shown = () => pcs.filter((x) => !picked || x.tone === picked || x.wrong.includes(picked));
  const COLS = [
    { key: 'name', label: 'Name', w: 160, fixed: true, get: (x) => x.c.computer, cell: (x) => `<div class="who hm-who"><i class="${x.tone}"></i><b class="ell">${esc(x.c.computer)}</b></div>` },
    { key: 'health', label: 'Health', w: 115, on: true, get: (x) => RANK[x.tone], word: (x) => WORD[x.tone], text: (x) => WORD[x.tone], cell: (x) => WORD[x.tone] },
    { key: 'todo', label: 'What needs doing', w: 250, on: true, nofilter: true, get: (x) => todo(x) || '~', word: todo, text: todo, cell: (x) => (x.wrong.length ? `<span class="ell">${esc(todo(x))}</span>` : '<span class="muted">-</span>') },
    { key: 'group', label: 'Group', w: 130, on: true, get: group },
    { key: 'seen', label: 'Last seen', w: 95, on: true, nofilter: true, get: (x) => (x.c.online ? Date.now() : Date.parse(x.c.lastSeen) || 0), text: (x) => x.c.lastSeen || '', cell: (x) => `<span class="muted">${x.c.online ? 'Now' : esc(since(x.c.lastSeen) || 'Never')}</span>` },
  ];
  const makeGrids = () => {
    const tick = (at, label) => `<label class="tk"><input type="checkbox" ${at} aria-label="Select ${esc(label)}"></label>`;
    grid = R.grid({
      el: $('hm-table'), key: 'overview', sort: { key: 'health', dir: 1 }, cols: () => fitted, picked: () => shown().filter((x) => ticked.has(x.id)).length,
      lead: { w: 18, head: tick('data-hm-tick-all', 'all'), cell: (x) => tick(`data-hm-tick="${esc(x.id)}"`, x.c.computer) },
      row: (x) => ` data-hm-pc="${esc(x.id)}" tabindex="0"`, rowClass: (x) => (panel.shows('seats', x.id) ? 'dw-on' : ''),
      empty: () => (!pcs.length ? 'No computers yet. Add one under Devices.' : 'No computers match.'), redraw: () => fill(),
    });
    filter = R.filter.bar({ el: $('hm-fbar'), store: 'rabbidlab.overview', key: 'overview', grid: () => grid, noun: 'computers', rows: () => pcs, redraw: () => fill() });
    const [table, less] = [$('hm-a-table'), ['group', 'when', 'about', 'kind', 'vendor']];
    area = R.waiting.listIn({
      table, fbar: $('hm-a-fbar'), tools: $('hm-a-tools'), rows: $('hm-a-rows'), go: $('hm-a-go'), store: 'rabbidlab.overview', id: () => see, picked: () => rowsTicked,
      cols: (cols, lead) => fit(cols, table.clientWidth, { lead, less }), see: (id) => look(id), none: () => look(''),
      details: (r) => {
        const list = R.waiting.lists[see];
        if (list.leaves) panel.backTo('Back to Overview', () => { location.hash = '#overview'; });
        list.details(r);
      },
    });
  };
  const build = (layout) => {
    board.build(layout);
    [grid, filter, area] = [null, null, null];
    if (part('list')) makeGrids();
    sized.disconnect();
    sized.observe(box.querySelector('.bd-mid'));
    board.settle();
  };
  const fill = () => {
    if (!grid || part('list').hidden) return;
    fitted = fit(COLS, $('hm-table').clientWidth, { lead: true, less: ['health', 'group', 'seen'] });
    filter.draw();
    grid.tools($('hm-tools'), $('hm-rows'));
    grid.draw(shown().filter(filter.test()));
    drawTicks();
  };
  const drawTicks = () => {
    const xs = shown().filter(filter.test());
    const on = xs.filter((x) => ticked.has(x.id)).length;
    R.grid.ticks($('hm-table'), 'hmTick', ticked);
    const all = $('hm-table').querySelector('[data-hm-tick-all]');
    if (all) [all.checked, all.indeterminate] = [on > 0 && on === xs.length, on > 0 && on < xs.length];
    drawDo();
  };
  // The computers in the middle: the list, or what a line of What needs you put in its place. At a side: the worst of them, by name.
  const drawComputers = () => {
    if (!D.reading()) pcs = read();
    for (const id of ticked) if (!pcs.some((x) => x.id === id)) ticked.delete(id);
    drawLab();
    const place = at('pcs');
    if (!place || see) return;
    if (D.reading()) {
      R.skeleton(place.wide ? $('hm-table') : part('few-rows'), 'rows', 6);
      return;
    }
    if (!place.wide) {
      put(part('few-rows'), worstFirst().slice(0, 8).map((x) => line({ cls: 'hm-pc', at: `data-hm-pc="${esc(x.id)}"`, pic: `<i class="${x.tone}"></i>`, name: x.c.computer, sub: todo(x) || WORD[x.tone] })).join('') || '<p class="hm-none">No computers yet.</p>');
      return;
    }
    if (picked && !shown().length) { picked = ''; drawLab(); }
    STATES.forEach(([t], i) => {
      const n = pcs.filter((x) => x.tone === t).length;
      const [bar, key] = [part('band').children[i], part('key').children[i]];
      bar.style.setProperty('flex-grow', n);
      bar.hidden = !n;
      bar.classList.toggle('dim', !!WORD[picked] && picked !== t);
      key.querySelector('b').textContent = n;
      key.hidden = !n;
      key.setAttribute('aria-pressed', String(picked === t));
    });
    fill();
  };

  // --- What needs you: a line for each thing that is wrong or waiting ---
  const AREAS = {
    alerts: { icon: 'bell', tone: 'bad', can: () => R.alerts.canSee(), read: () => R.alerts.waiting()?.map((f) => f.kind.name) },
    domain: { icon: 'shield', tone: 'bad', can: () => has('ad.view'), read: () => { const xs = R.domainChecks.failed(); return xs && xs.map((s) => s.name); } },
    network: { icon: 'radar', tone: 'warn', can: () => has('network.view'),
      read: () => { const n = R.networkNow(); return n && (n.devices.length ? n.devices.filter((d) => d.isNew).map(R.networkParts.name) : null); } },
  };
  const seesAny = () => has('seats.view') || Object.values(AREAS).some((a) => a.can());
  const spin = '<i class="hm-spin"></i>';
  // How a problem on these computers can be fixed: { label, on } or, while its job runs, { doing (how far it is), runs }. Null when this person can't.
  const fixOf = (k, on) => {
    const { fix } = ISSUES[k];
    const can = mine(k, on);
    if (!can.length) return null;
    const busy = fix.kind ? jobs.work.filter((w) => w.kind === fix.kind && (!fix.pick || w.pick === fix.pick)) : [];
    const left = can.filter((c) => !busy.some((w) => w.left.includes(c.id)) && !(k === 'down' && D.hooks.waking(c)));
    if (left.length) return { label: fix.label, on: left };
    const of = busy.filter((w) => can.some((c) => w.left.includes(c.id)));
    const [done, all] = ['done', 'of'].map((x) => of.reduce((n, w) => n + w[x], 0));
    const runs = k === 'down' || of.some((w) => w.running);
    return { doing: k === 'down' ? 'Waking' : runs || done ? `${done} of ${all} done` : 'Queued', runs };
  };
  const having = (k) => pcs.filter((x) => x.wrong.includes(k)).map((x) => x.c);
  const near = (o) => line({ cls: o.on ? 'on' : '', at: `${o.at}${o.on === undefined ? '' : ` aria-pressed="${o.on}"`}`, pic: o.doing?.runs ? spin : `<i class="${o.tone || ''}">${svg(o.icon)}</i>`, name: o.name, sub: o.doing?.doing || o.who, end: `<em>${o.n}</em>` });
  // With the computers in the middle a line changes the list there. Without them it opens what fixes it, or its window.
  const wrongLines = (main) => {
    const all = Object.keys(ISSUES).filter((k) => k !== 'failed' || seesJobs());
    const wrong = all.filter((k) => having(k).length);
    const none = all.filter((k) => !wrong.includes(k)).map((k) => ISSUES[k].none);
    return { fine: pcs.length && none.length ? `No ${list(none, 'or')}.` : '', html: wrong.map((k) => {
      const on = having(k);
      const fix = fixOf(k, on);
      const does = main ? `data-hm-pick="${k}"` : k === 'failed' ? 'data-hm-queue' : fix?.on ? `data-hm-fix="${k}" data-on="${esc(fix.on.map((c) => c.id).join())}"` : fix ? 'disabled' : 'data-hm-seats';
      return near({ ...ISSUES[k], n: on.length, who: names(on.map((c) => c.computer)), at: does, on: main ? picked === k : undefined, doing: fix?.doing ? fix : null });
    }).join('') };
  };
  const areaLines = (main) => Object.entries(AREAS).filter(([, a]) => a.can() && a.read()?.length).map(([id, a]) => {
    const xs = a.read();
    return near({ ...a, name: R.waiting.lists[id].name, n: xs.length, who: names([...new Set(xs)]), at: main ? `data-hm-look="${id}"` : `data-hm-area="${id}"`, on: main ? see === id : undefined });
  }).join('');
  // The same lines in short, for the shelf.
  const waits = () => [...(has('seats.view') ? Object.keys(ISSUES).filter((k) => having(k).length).map((k) => [ISSUES[k].tone, ISSUES[k].name, names(having(k).map((c) => c.computer))]) : []),
    ...Object.entries(AREAS).filter(([, a]) => a.can() && a.read()?.length).map(([id, a]) => [a.tone, R.waiting.lists[id].name, String(a.read().length)])];
  const drawNeeds = () => {
    const place = at('needs');
    if (!place) return;
    const main = !!at('pcs')?.wide;
    if (has('seats.view') && D.reading()) { if (!place.el.firstChild) R.skeleton(place.el, 'rows', 4); return; }
    const pc = has('seats.view') ? wrongLines(main) : { fine: '', html: '' };
    const rows = pc.html + areaLines(main);
    const ok = (text) => `<p class="hm-fine"><i>${svg('check')}</i><span>${text}</span></p>`;
    put(place.el, (main && pcs.length ? near({ icon: 'monitor', name: 'All computers', who: 'The worst first', n: pcs.length, at: 'data-hm-every', on: !see && !picked }) : '') + rows + ok(rows ? pc.fine || 'Nothing else is waiting.' : 'Nothing needs doing.'));
  };
  // The middle: the computers, or the list of what was looked at. One with nothing left gives way to the computers.
  const drawLab = () => {
    R.waiting.draw();
    const place = at('pcs');
    if (see && !place?.wide) see = '';
    if (place) {
      const hide = () => { part('list').hidden = !place.wide || !!see; part('area').hidden = !see; part('few').hidden = place.wide; };
      hide();
      if (see && !area.draw()) { see = ''; hide(); }
      if (see) part('area-name').textContent = R.waiting.lists[see].name;
    }
    drawNeeds();
  };
  const look = (id) => { see = id; picked = ''; ticked.clear(); rowsTicked.clear(); if (id) area.fresh(); drawComputers(); };
  // With everything in one column the list can be under what was clicked: it comes into view.
  const inSight = () => {
    const list = at('pcs')?.el;
    if (list && list.getBoundingClientRect().top > innerHeight - 200) list.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
  };

  // --- What to do about the ticked ones: Actions, or with a problem picked what fixes it, on all of its computers while none is ticked ---
  const fixes = Object.keys(ISSUES).filter((k) => ISSUES[k].fix);
  const plain = (k) => ISSUES[k].fix.label.replace('…', '');
  const tickedNow = () => pcs.filter((x) => ticked.has(x.id)).map((x) => x.c);
  let act = null; // what the button does
  const drawDo = () => {
    const b = $('hm-do');
    const on = tickedNow();
    const count = (n) => (n ? `<b class="cnt">${n}</b>` : '');
    const f = ISSUES[picked]?.fix ? fixOf(picked, having(picked).filter((c) => !on.length || ticked.has(c.id))) : null;
    const menu = !f && picked !== 'failed';
    act = picked === 'failed' ? () => { location.hash = '#queue'; } : f ? () => fixOn(picked, f.on) : () => openActs(b, on);
    b.hidden = menu && !fixes.some((k) => mine(k, pcs.map((x) => x.c)).length);
    b.disabled = menu ? !on.length : !!f?.doing;
    if (menu) b.setAttribute('aria-haspopup', 'menu'); else b.removeAttribute('aria-haspopup');
    if (menu && !on.length) b.dataset.tip = 'Select computers first'; else delete b.dataset.tip;
    put(b, picked === 'failed' ? 'See jobs' : f?.doing ? `${f.runs ? spin : ''}${f.doing}` : f ? `${svg(ISSUES[picked].icon)}${plain(picked)}${count(f.on.length)}` : `Actions${count(on.length)}${svg('chevron-down', 'chev')}`);
  };
  // The ones ticked can need different things: each fix says how many it is for when that isn't all of them.
  const openActs = (button, on) => {
    const able = fixes.map((k) => ({ k, on: k === 'restart' ? mine(k, on.filter((c) => c.approved && !off(c))) : fixOf(k, on.filter((c) => having(k).includes(c)))?.on || [] })).filter((x) => x.on.length);
    R.actions.open(button, { items: able.map((x) => ({ act: x.k, icon: ISSUES[x.k].icon, label: plain(x.k), hint: x.on.length === on.length ? '' : `${x.on.length} of ${on.length}` })), pick: (k) => fixOn(k, able.find((x) => x.k === k).on) });
  };
  const fixOn = (k, on) => { asked = true; ISSUES[k].fix.run(on); };
  const sent = () => { ticked.clear(); drawComputers(); };

  const mark = () => $('hm-table')?.querySelectorAll('[data-hm-pc]').forEach((el) => el.classList.toggle('dw-on', panel.shows('seats', el.dataset.hmPc)));
  panel.el.addEventListener('close', () => { mark(); if (onPage()) drawNeeds(); });
  const open = (id) => { D.open(id); mark(); };

  // --- Running now: the ring over every computer of the running jobs, and each job ---
  const RUN = [['done', 'Done'], ['running', 'Running'], ['queued', 'Queued'], ['failed', 'Failed']];
  const ROUND = 2 * Math.PI * 52;
  const all = (j) => j.done + j.running + j.queued + j.failed;
  const drawJobs = () => {
    const el = at('run')?.el;
    if (!el) return;
    part('run-says').textContent = jobs.running.length ? '' : 'No jobs are running';
    if (!jobs.running.length) {
      el.replaceChildren();
      return;
    }
    if (!el.querySelector('.hm-ring')) {
      el.innerHTML = `<div class="hm-ring"><div><svg viewBox="0 0 130 130" aria-hidden="true">${RUN.map(([t]) => `<circle class="${t}" cx="65" cy="65" r="52"/>`).join('')}</svg><p><b></b><span>done</span></p></div>`
        + `<ul>${RUN.map(([t, w]) => `<li class="${t}"><i></i><span>${w}</span><b></b></li>`).join('')}</ul></div><div class="hm-jobs"></div>`;
    }
    const of = jobs.running.reduce((n, j) => n + all(j), 0);
    let from = 0;
    RUN.forEach(([t], i) => {
      const n = jobs.running.reduce((sum, j) => sum + j[t], 0);
      const c = el.querySelectorAll('circle')[i];
      const len = (n / of) * ROUND;
      c.style.setProperty('stroke-dasharray', `${Math.max(0, len - (n && n < of ? 2 : 0))} ${ROUND}`);
      c.style.setProperty('stroke-dashoffset', -from);
      c.style.setProperty('opacity', n ? 1 : 0);
      from += len;
      el.querySelectorAll('.hm-ring li b')[i].textContent = n;
    });
    el.querySelector('.hm-ring p b').textContent = `${jobs.running.reduce((n, j) => n + j.done, 0)} of ${of}`;
    const list = jobs.running.slice(0, 6).map((j) => `<button type="button" data-hm-job="${esc(j.id)}"><i class="hm-spin"></i><span>${esc(j.name)}</span><b>${j.done} of ${all(j)}</b></button>`).join('')
      + (jobs.running.length > 6 ? `<a href="#queue">${many(jobs.running.length - 6, 'more job')}</a>` : '');
    if (el.lastElementChild.innerHTML !== list) el.lastElementChild.innerHTML = list;
  };

  // --- Recent activity ---
  let news = null;
  const clock = (iso) => { const d = new Date(iso); return d.toDateString() === new Date().toDateString() ? d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : d.toLocaleDateString([], { month: 'short', day: 'numeric' }); };
  const drawNews = () => {
    const el = at('news')?.el;
    if (!el) return;
    if (!news) { R.skeleton(el, 'rows', 5); return; }
    put(el, news.length ? news.map((e) => `<a class="hm-news" href="#settings/activity"><i class="${e.result === 'ok' ? '' : e.result === 'warning' ? 'warn' : 'bad'}">${svg(R.activityKinds[R.activityKind(e.area)][1])}</i>`
      + `<span><b>${esc(e.title)}</b><small>${esc(e.by)}</small></span><time>${esc(clock(e.at))}</time></a>`).join('') : '<p class="hm-none">No activity yet.</p>');
  };

  // --- Reading ---
  const readJobs = () => get('/api/queue/now');
  const readNews = () => get('/api/activity/find?count=6').then((a) => a.entries);
  const gotJobs = (got) => {
    jobs = got;
    if (asked && jobs.work.some((w) => w.left.some((id) => ticked.has(id)))) { asked = false; ticked.clear(); }
    drawJobs();
    drawComputers();
  };
  const again = () => readJobs().then(gotJobs, () => {});
  // What was just sent shows on its button right away.
  for (const id of ['run-dialog', 'fix-dialog']) $(id).addEventListener('close', () => { if (onPage() && seesJobs()) again(); });
  const gotNews = (got) => { news = got; drawNews(); };
  live({ page: () => onPage() && seesJobs(), every: () => (jobs.running.length ? 4000 : 15000), read: readJobs, now: () => jobs, draw: gotJobs });
  live({ page: () => onPage() && has('activity.view'), every: 30000, read: readNews, now: () => news, draw: gotNews });
  for (const e of ['computers', 'groups']) document.addEventListener(`rabbidlab:${e}`, () => { if (onPage() && board.drawn()) { drawComputers(); more.parts.servers.draw(); } });
  for (const e of ['alerts', 'domain', 'network']) document.addEventListener(`rabbidlab:${e}`, () => { if (onPage() && board.drawn()) { if (see) drawComputers(); else drawLab(); } });
  const drawAll = () => { drawComputers(); drawJobs(); drawNews(); for (const p of Object.values(more.parts)) p.draw(); };
  // What a part shows is read when it comes onto the page, and again each time the page opens.
  const been = new Set();
  const read1 = (id) => { const p = more.parts[id]; if (p?.again && !been.has(id)) { been.add(id); p.again(); } };
  const readNew = () => { for (const id of Object.keys(more.parts)) if (at(id)) read1(id); };
  // The lists follow the room they have.
  let wide = 0;
  const sized = new ResizeObserver(([e]) => {
    const now = Math.round(e.contentRect.width);
    if (!now || now === wide) return;
    wide = now;
    requestAnimationFrame(() => { if (!onPage() || !board.drawn()) return; drawAll(); if (see) area.fill(); });
  });
  let built = ''; // the roles the page was built for
  const show = async () => {
    if (!onPage()) return;
    been.clear();
    if (!board.drawn()) R.skeleton(box, 'rows', 8);
    const mineNow = await get('/api/me/dashboard').catch(() => null); // without an answer: as it was, or as everyone starts
    if (!onPage() || board.on()) return;
    const roles = Object.keys(PARTS).filter((id) => PARTS[id].can()).join() + ['sensors.view', 'jobs.view', 'ad.password'].map(has);
    const layout = mineNow && boards.take(mineNow);
    if (built !== roles || (mineNow && !board.is(layout))) { build(layout); built = roles; } else { drawAll(); readNew(); }
    if (has('seats.view') && !R.groups.list().length) R.groups.load().then(drawComputers, () => {});
    if (seesJobs()) again();
    if (has('activity.view')) readNews().then(gotNews, () => {});
  };
  document.addEventListener('rabbidlab:show', show);

  const runFix = (k, ids) => fixOn(k, mine(k, having(k).filter((c) => ids.includes(c.id))));
  // For the alerts window (waiting.js): the computer an alert's title names, and how a problem is fixed on the ones that still have it.
  R.overview = { computerOf: (f) => { const said = f.title.split(' '); return D.computers().find((c) => said.includes(c.computer)); }, fixOf: (k, on) => fixOf(k, having(k).filter((c) => on.includes(c))), runFix: (k, on) => runFix(k, on.map((c) => c.id)) };
  box.addEventListener('click', (e) => {
    const on = (name) => e.target.closest(`[data-hm-${name}]`);
    if ($('hm-table')?.contains(e.target) && R.grid.tick(e, $('hm-table'), 'hmTick', ticked)) {
      if (e.target.matches('[data-hm-tick-all]')) shown().filter(filter.test()).forEach((x) => ticked[e.target.checked ? 'add' : 'delete'](x.id));
      drawTicks();
      grid.recount();
      return;
    }
    if (e.target.closest('.tk')) return;
    const pick = on('pick')?.dataset.hmPick;
    if (pick) { ticked.clear(); see = ''; picked = picked === pick ? '' : pick; drawComputers(); inSight(); return; }
    if (on('every')) { look(''); inSight(); return; }
    if (on('look')) { look(on('look').dataset.hmLook); inSight(); return; }
    if (on('fix')) { runFix(on('fix').dataset.hmFix, on('fix').dataset.on.split(',')); return; }
    if (e.target.closest('#hm-do')) { act(); return; }
    if (on('queue')) { location.hash = '#queue'; return; }
    if (on('seats')) { location.hash = '#seats'; return; }
    if (on('area')) { R.waiting.open(on('area').dataset.hmArea); return; }
    if (on('row')) { more.openRow(on('row').dataset.hmRow); return; }
    if (on('job')) { R.queue.open(on('job').dataset.hmJob); return; }
    if (on('next')) { more.openNext(on('next').dataset.hmNext); return; }
    if (on('help')) { more.help(on('help').dataset.hmHelp, on('help')); return; }
    if (on('link')) { R.links.noteOpened(on('link').dataset.hmLink); return; }
    if (on('user')) { openUser(on('user').dataset.hmUser); return; }
    if (on('pc')) open(on('pc').dataset.hmPc);
  });
  const openUser = (username) => { panel.backTo('Back to Overview', () => { location.hash = '#overview'; }); R.adOpenUser(username); };
  box.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter') return;
    if (e.target.matches('.tr[data-hm-row]')) more.openRow(e.target.dataset.hmRow);
    else if (e.target.matches('.tr[data-hm-pc]')) open(e.target.dataset.hmPc);
    else if (e.target.matches('.tr[data-hm-user]')) openUser(e.target.dataset.hmUser);
  });
})();
