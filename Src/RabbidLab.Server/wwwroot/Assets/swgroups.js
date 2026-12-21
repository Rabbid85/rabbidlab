// Software groups (SoftwareGroups.cs): packages from Software that install together, one after another, such as Help desk software. A tab of Software beside Packages; a group's
// side panel, where Install on computers opens the install page with the group on it (installs.js); and its own page (#seats/swgroups/new, #seats/swgroups/<id>) on the job page's
// frame (jobs.css), where packages are added by typing their name (findadd.js) and moved up or down.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, send, when, many, section, none, qa, closeX } = R;

  const TYPE_SHORT = { winget: 'winget', msi: 'MSI', exe: 'EXE', script: 'Script' };
  const MAX = 20; // packages in a group: what one install job takes (SoftwareGroups.MaxApps)
  const can = () => has('seats.installs');
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);
  const iconOf = (a) => (a.type === 'script' ? 'code' : a.type === 'winget' ? 'download' : 'box');
  const onText = (n) => (n ? many(n) : 'None');
  const pkgs = (n) => many(n, 'package');
  const versionOf = (a) => a.version || (a.type === 'winget' ? 'Latest' : '');

  let groups = null; // /api/devices/swgroups, read with the packages (installs.js)
  const groupOf = (id) => (groups || []).find((g) => g.id === id);
  const appsOf = (g) => g.apps.map((id) => D.app(id)).filter(Boolean);
  // The computers that have every package in the group, from Installed apps.
  const fullyOn = (list) => {
    if (!list.length) return 0;
    const [first, ...rest] = list.map((a) => new Set(a.on.map((x) => x.id)));
    return [...first].filter((id) => rest.every((s) => s.has(id))).length;
  };
  const rowOf = (g) => {
    const list = appsOf(g);
    return { ...g, list, full: fullyOn(list) };
  };
  const rows = () => (groups || []).map(rowOf);
  // For installs.js: the groups as read, the ones a package is in, and a group's panel.
  D.sg = {
    read: (got) => { groups = got; },
    of: (appId) => (groups || []).filter((g) => g.apps.includes(appId)),
    open: (id) => { if (groupOf(id)) openGroup(groupOf(id)); },
  };

  // --- The list -------------------------------------------------------------------------------------------------
  const picked = new Set(); // the ticked groups, by id
  const lead = { w: 18, head: '<label class="tk"><input type="checkbox" data-sg-tick-all aria-label="Select all"></label>',
    cell: (g) => `<label class="tk"><input type="checkbox" data-sg-tick="${esc(g.id)}" aria-label="Select ${esc(g.name)}"></label>` };
  const names = (g) => g.list.map((a) => a.name).join(', ');
  let G = null;
  const grid = () => (G ||= R.grid({
    el: $('dv-swgroups'), key: 'swgroups', sort: { key: 'name', dir: 1 }, lead,
    cols: [
      { key: 'name', label: 'Name', w: 230, fixed: true, get: (g) => g.name, cell: (g) => `<div class="who"><span class="pic">${svg('folder')}</span><b class="ell">${esc(g.name)}</b></div>` },
      { key: 'n', label: 'Packages', w: 100, on: true, get: (g) => g.list.length },
      { key: 'has', label: 'Contents', w: 360, on: true, nofilter: true, get: names, cell: (g) => `<span class="ell">${esc(names(g))}</span>` },
      { key: 'full', label: 'Fully installed on', w: 150, on: true, get: (g) => g.full, text: (g) => onText(g.full), cell: (g) => `<span${g.full ? '' : ' class="muted"'}>${esc(onText(g.full))}</span>` },
      { key: 'about', label: 'Description', w: 280, nofilter: true, get: (g) => g.about || '', cell: (g) => `<span class="ell muted">${esc(g.about || '')}</span>` },
      { key: 'by', label: 'Modified by', w: 130, get: (g) => g.by || '' },
      { key: 'changed', label: 'Modified', w: 150, nofilter: true, get: (g) => ms(g.changed), text: (g) => g.changed || '', cell: (g) => `<span class="muted">${esc(when(g.changed))}</span>` },
    ],
    row: (g) => ` data-row="sg:${esc(g.id)}"`,
    empty: () => D.more.swgroups.empty(), loading: () => !groups && !D.failed(),
    redraw: () => D.draw(),
  }));
  const fld = (key, label, type, value) => ({ key, label, type, get: value });
  const FIELDS = [['Software group', [fld('name', 'Name', 'text', (g) => g.name), fld('n', 'Packages', 'number', (g) => g.list.length), fld('has', 'Package', 'text', names),
    fld('full', 'Fully installed on', 'number', (g) => g.full), fld('by', 'Modified by', 'choice', (g) => g.by || '')]]];
  const pickedRows = () => rows().filter((g) => picked.has(g.id));

  D.lists.swgroups = ['Software groups', 'folder', 'Packages that install together, one after another, such as the software a team needs.'];
  D.more.swgroups = {
    // A tab beside Packages, as Local admins is beside Computers.
    under: 'installs',
    tabs: (make) => make('#seats/swgroups', D.at() === 'swgroups', 'folder', 'Software groups', groups ? groups.length : ''),
    table: 'dv-swgroups', grid, rows, count: () => groups?.length, can, noun: 'software groups', fields: () => FIELDS, load: () => D.loadApps(),
    empty: () => (!groups ? 'Could not load the list.' : groups.length ? 'No matching software groups.' : 'No software groups yet. Click New software group to make one.'),
    acts: { can, count: () => pickedRows().length, open: (button) => openActs(button) },
  };
  D.hooks.addSwGroup = () => { location.hash = '#seats/swgroups/new'; }; // New software group, from New in the banner's bar (devices.js)

  const drawTicks = () => {
    R.grid.ticks($('dv-swgroups'), 'sgTick', picked);
    D.drawPicked?.();
  };
  $('dv-swgroups').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('dv-swgroups'), 'sgTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-row]');
    if (!row) return;
    const key = row.dataset.row;
    if (panel.shows('devices', key)) panel.close();
    else if (groupOf(key.slice(3))) openGroup(groupOf(key.slice(3)));
  });
  const openActs = (button) => {
    const list = pickedRows();
    R.actions.open(button, {
      items: [{ act: 'install', label: 'Install on computers…', disabled: list.length !== 1 }, { act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' },
        '-', { act: 'delete', label: 'Delete…', hint: String(list.length), danger: true }],
      note: list.length > 1 ? 'Install one software group at a time.' : '',
      pick: (act) => {
        const now = pickedRows();
        if (act === 'clear') {
          picked.clear();
          drawTicks();
        } else if (act === 'export') grid().csv(grid().sorted(now), 'software-groups-ticked');
        else if (act === 'install' && now.length === 1) install(now[0]);
        else if (act === 'delete') remove(now);
      },
    });
  };

  // --- A group in the side panel ----------------------------------------------------------------------------------
  let shown = null; // the group that's open
  const openGroup = (g) => {
    shown = g;
    const r = rowOf(g);
    const strip = [['Packages', String(r.list.length)], ['Fully installed on', onText(r.full)], ['Modified by', g.by || 'Unknown']]
      .map(([l, v]) => `<div><span class="l">${l}</span><span class="v">${esc(v)}</span></div>`).join('');
    const line = (a, i) => `<div class="mrow acc-row" data-sg-app="${esc(a.id)}"><span class="sg-n">${i + 1}</span><span class="pic small">${svg(iconOf(a))}</span>`
      + `<div class="two"><b>${esc(a.name)}</b><small>${esc([TYPE_SHORT[a.type], versionOf(a)].filter(Boolean).join(' · '))}</small></div>${svg('right', 'acc-go')}</div>`;
    panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic">${svg('folder')}</span><div class="dw-name"><h2 id="dw-title">${esc(g.name)}</h2><p>Software group · ${esc(pkgs(r.list.length))}</p></div>${closeX}</div>`
      + `<div class="dw-bar">${R.editButton('data-sg-edit')}${qa('data-sg-install', 'download', 'Install on computers…')}${qa('data-sg-del', 'trash', 'Delete')}</div>`
      + `<div class="dw-strip">${strip}</div>`
      + (g.about ? section('Description', `<p class="dw-how">${esc(g.about)}</p>`) : '')
      + section(`Packages <small>${r.list.length}</small>`, r.list.length
        ? `<p class="dw-how">They install in this order, one at a time. If one fails, the packages after it do not install.</p><div class="dw-list">${r.list.map(line).join('')}</div>`
        : none('No packages. Edit the group to add some.'))
      + section('Modified', `<ul class="does"><li><b>When</b><span>${esc(when(g.changed))}</span></li>${g.by ? `<li><b>By</b><span>${esc(g.by)}</span></li>` : ''}</ul>`);
    panel.open('devices', `sg:${g.id}`);
    D.mark?.();
  };
  const install = (g) => {
    const list = appsOf(g);
    if (!list.length) {
      toast(`${g.name} has no packages.`, 'Edit the group to add some.', { tone: 'warn' });
      return;
    }
    D.install({ apps: list, name: g.name, group: g.id });
  };
  const remove = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    sure(one ? `Delete ${list[0].name}?` : `Delete ${list.length} software groups?`,
      `${one ? 'The group is removed. Its' : `${list.map((g) => g.name).join(', ')}. The groups are removed. Their`} packages stay in Software, and nothing is uninstalled from any computer.`, 'Delete', async () => {
        let failed = '';
        for (const g of list) {
          try {
            await send(`/api/devices/swgroups/${encodeURIComponent(g.id)}/delete`);
            picked.delete(g.id);
          } catch (e) {
            failed ||= e.message;
          }
        }
        if (panel.is('devices') && String(panel.key).startsWith('sg:')) panel.close();
        await D.loadApps().catch(() => {});
        D.draw();
        if (failed) toast(one ? `Could not delete ${list[0].name}.` : 'Could not delete some software groups.', failed, { tone: 'warn' });
        else toast(one ? 'Software group deleted.' : `${list.length} software groups deleted.`, one ? list[0].name : '');
      });
  };
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('devices') || !String(panel.key).startsWith('sg:') || !shown) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (on('data-sg-edit')) location.hash = `#seats/swgroups/${encodeURIComponent(shown.id)}`;
    else if (on('data-sg-install')) install(shown);
    else if (on('data-sg-del')) remove([shown]);
    else if (on('data-sg-app')) D.showApp(on('data-sg-app').dataset.sgApp);
  });

  // --- A group's own page -----------------------------------------------------------------------------------------
  let ed = null; // the group open: { id, was (its name when opened), name, about, apps (ids, in install order), ticked (Set), fresh (Map id → when it was added) }
  const pageRows = () => ed.apps.map((id) => D.app(id)).filter(Boolean);
  const mv = (attr, icon, tip, off) => `<button type="button" class="icon sg-mv" ${attr}${off ? ' disabled' : ''} data-tip="${tip}" aria-label="${tip}">${svg(icon)}</button>`;
  let PG = null;
  const pageGrid = () => (PG ||= R.grid({
    el: () => $('sg-table'), key: 'swgroup-packages', sort: { key: 'n', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-sgp-tick-all aria-label="Select all"></label>',
      cell: (a) => `<label class="tk"><input type="checkbox" data-sgp-tick="${esc(a.id)}" aria-label="Select ${esc(a.name)}"></label>` },
    cols: [
      { key: 'n', label: 'Order', w: 80, on: true, get: (a) => ed.apps.indexOf(a.id) + 1 },
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (a) => a.name, cell: (a) => `<div class="who"><span class="pic">${svg(iconOf(a))}</span><b class="ell">${esc(a.name)}</b></div>` },
      { key: 'publisher', label: 'Publisher', w: 150, get: (a) => a.publisher || '', cell: (a) => `<span class="ell">${esc(a.publisher || '')}</span>` },
      { key: 'type', label: 'Type', w: 90, on: true, get: (a) => TYPE_SHORT[a.type] || a.type },
      { key: 'version', label: 'Version', w: 110, on: true, get: versionOf, cell: (a) => `<span class="ell${a.version ? '' : ' muted'}">${esc(versionOf(a))}</span>` },
      { key: 'on', label: 'Installed on', w: 115, on: true, get: (a) => a.on.length, text: (a) => onText(a.on.length), cell: (a) => `<span${a.on.length ? '' : ' class="muted"'}>${esc(onText(a.on.length))}</span>` },
    ],
    tail: { w: 100, cell: (a) => {
      const i = ed.apps.indexOf(a.id);
      return `<span class="sg-do">${mv(`data-sg-up="${i}"`, 'arrow-up', 'Move up', i === 0)}${mv(`data-sg-down="${i}"`, 'arrow-down', 'Move down', i === ed.apps.length - 1)}${mv(`data-sg-x="${i}"`, 'x', 'Remove', false)}</span>`;
    } },
    row: (a) => ` data-sg-pkg="${esc(a.id)}"`,
    empty: () => 'No packages yet. Search for a package above to add it.',
    redraw: () => fillPage(),
  }));
  const part = (n, title, body, about = '') => `<section class="jb-part" data-sg-part="${n}"><div class="jb-ph"><h3><i>${n}</i>${title}</h3></div>${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const actButton = () => `<button type="button" class="small" id="sg-act" aria-haspopup="menu"${ed.ticked.size ? '' : ' disabled data-tip="Select packages first"'}>Actions`
    + `${ed.ticked.size ? `<b class="cnt">${ed.ticked.size}</b>` : ''}${svg('chevron-down', 'chev')}</button>`;
  const problem = (text) => {
    R.say('sg-problem', text);
    if (text) $('sg-problem').scrollIntoView({ block: 'center', behavior: 'smooth' });
  };
  const drawPage = () => {
    $('sg-edit').innerHTML = `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-sg-leave>${svg('back')}Software</button><h1>${esc(ed.was ? `Edit ${ed.was}` : 'New software group')}</h1></div>`
      + `<div class="jb-ebtns"><button type="button" data-sg-leave>Cancel</button><button type="button" class="primary" data-sg-save>${ed.was ? 'Save' : 'Create group'}</button></div></header>`
      + '<p class="hint problem" id="sg-problem" role="alert" hidden></p>'
      + '<div class="sg-page">'
      + part(1, 'General', `<div class="jb-name"><input data-sg-f="name" value="${esc(ed.name)}" maxlength="80" placeholder="Name" autocomplete="off" spellcheck="false" aria-label="Name">`
        + `<textarea data-sg-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(ed.about)}</textarea></div>`)
      + part(2, 'Packages', `<div class="gcard sg-card"><div class="gbar"><span id="sg-actw">${actButton()}</span><div id="sg-tools"></div><span class="grow"></span>`
        + `${R.findadd.box('data-sg-find', 'Search packages to add')}</div><div class="table adt drows" id="sg-table"></div></div>`,
      `Packages install in this order, one at a time. If one fails, the packages after it do not install. A group holds up to ${MAX} packages, and a package can be in more than one group.`)
      + '</div>';
    fillPage();
  };
  // The list and its Actions button again, with the order as it is now.
  const fillPage = () => {
    if (!ed || !$('sg-table')) return;
    const g = pageGrid();
    g.tools($('sg-tools'));
    g.draw(pageRows());
    R.grid.ticks($('sg-table'), 'sgpTick', ed.ticked);
    $('sg-actw').innerHTML = actButton();
    for (const [id, since] of ed.fresh) {
      if (Date.now() - since > 3000) ed.fresh.delete(id);
      else R.arrive($('sg-table').querySelector(`[data-sg-pkg="${CSS.escape(id)}"]`), since);
    }
  };
  const move = (from, to) => {
    const [id] = ed.apps.splice(from, 1);
    ed.apps.splice(to, 0, id);
    fillPage();
  };
  const openPageActs = (button) => R.actions.open(button, {
    items: [{ act: 'top', label: 'Move to top' }, { act: 'end', label: 'Move to bottom' }, { act: 'clear', label: 'Clear selection' },
      '-', { act: 'out', label: 'Remove from group', hint: String(ed.ticked.size), danger: true }],
    pick: (act) => {
      const these = ed.apps.filter((id) => ed.ticked.has(id));
      const rest = ed.apps.filter((id) => !ed.ticked.has(id));
      if (act === 'top') ed.apps = [...these, ...rest];
      if (act === 'end') ed.apps = [...rest, ...these];
      if (act === 'out') ed.apps = rest;
      if (act === 'out' || act === 'clear') ed.ticked.clear();
      fillPage();
    },
  });
  const save = async (button) => {
    problem('');
    R.doing(button, 'Saving');
    try {
      const made = await send('/api/devices/swgroups', { id: ed.id, name: ed.name.trim(), about: ed.about.trim(), apps: ed.apps });
      const fresh = !ed.was;
      const said = `${ed.name.trim()}: ${pkgs(ed.apps.length)}.`;
      ed = null;
      await D.loadApps();
      location.hash = '#seats/swgroups';
      D.draw();
      D.sg.open(made.id);
      toast(fresh ? 'Software group created.' : 'Software group saved.', said);
    } catch (e) {
      problem(e.message);
    }
    R.doing(button);
  };

  $('sg-edit').addEventListener('click', (e) => {
    if (!ed) return;
    const on = (s) => e.target.closest(s);
    const at = (s, k) => Number(on(s).dataset[k]);
    if (R.grid.tick(e, $('sg-table'), 'sgpTick', ed.ticked) !== null) {
      R.grid.ticks($('sg-table'), 'sgpTick', ed.ticked);
      $('sg-actw').innerHTML = actButton();
      return;
    }
    if (on('[data-sg-leave]')) { ed = null; location.hash = '#seats/swgroups'; return; }
    if (on('[data-sg-save]')) { save(on('[data-sg-save]')); return; }
    if (on('[data-sg-up]:not(:disabled)')) { const i = at('[data-sg-up]', 'sgUp'); move(i, i - 1); return; }
    if (on('[data-sg-down]:not(:disabled)')) { const i = at('[data-sg-down]', 'sgDown'); move(i, i + 1); return; }
    if (on('[data-sg-x]')) { const [id] = ed.apps.splice(at('[data-sg-x]', 'sgX'), 1); ed.ticked.delete(id); fillPage(); return; }
    if (on('#sg-act:not(:disabled)')) { openPageActs(on('#sg-act')); return; }
    const row = on('[data-sg-pkg]');
    if (row && !on('button, label, input')) D.showApp(row.dataset.sgPkg);
  });
  $('sg-edit').addEventListener('input', (e) => { if (ed && e.target.dataset.sgF) ed[e.target.dataset.sgF] = e.target.value; });
  // Typing a package's name or publisher drops down the matches; one picked goes to the end of the order.
  R.findadd.on($('sg-edit'), '[data-sg-find]', {
    items: () => D.apps().map((a) => ({ id: a.id, icon: iconOf(a), name: a.name, also: a.publisher, sub: [a.publisher, TYPE_SHORT[a.type], versionOf(a)].filter(Boolean).join(' · '),
      off: ed?.apps.includes(a.id) ? 'In the group' : (ed?.apps.length || 0) >= MAX ? 'The group is full' : '' })),
    pick: (x) => {
      ed.apps.push(x.id);
      ed.fresh.set(x.id, Date.now());
      problem('');
      fillPage();
    },
    none: (q) => `No packages match "${q}".`,
  });

  // #seats/swgroups/new or #seats/swgroups/<id> opens the page; anything else puts the banner and lists back.
  const open = async (id) => {
    if (!can()) { location.hash = '#seats'; return; }
    const want = id === 'new' ? null : decodeURIComponent(id);
    if (!D.apps().length || !groups || (want && !groupOf(want))) {
      try { await D.loadApps(); } catch (e) { R.oops(e); return; }
    }
    const g = want ? groupOf(want) : null;
    if (want && !g) {
      toast('That software group no longer exists.', '', { tone: 'warn' });
      location.hash = '#seats/swgroups';
      return;
    }
    ed = { id: g?.id || null, was: g?.name || '', name: g?.name || '', about: g?.about || '', apps: g ? g.apps.filter((x) => D.app(x)) : [], ticked: new Set(), fresh: new Map() };
    if (panel.is('devices')) panel.close();
    $('page-seats').classList.add('pk-open');
    $('sg-edit').hidden = false;
    drawPage();
    window.scrollTo(0, 0);
    if (!g) $('sg-edit').querySelector('[data-sg-f="name"]')?.focus();
  };
  const close = () => {
    ed = null;
    R.findadd.shut();
    $('sg-edit').hidden = true;
    $('sg-edit').innerHTML = '';
    if (!$('page-seats').querySelector('.pk-edit:not([hidden])')) $('page-seats').classList.remove('pk-open');
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , rest] = e.detail;
    if (page === 'seats' && rest?.[0] === 'swgroups' && rest[1]) open(rest[1]);
    else if (!$('sg-edit').hidden) close();
  });

  const H = D.hooks;
  const drawn0 = H.drawn;
  H.drawn = () => {
    drawn0?.();
    if (D.at() === 'swgroups') drawTicks();
  };
})();
