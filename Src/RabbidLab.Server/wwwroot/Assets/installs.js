// Software on Devices: packages installed machine-wide as SYSTEM, either winget packages or MSI, EXE and PowerShell script packages on a file share (DeviceApps.cs, PackageScripts.cs).
// The list with the computers that have each, a package's side panel, and Install (a normal job). New software and Edit open the package's own page (package.js). Install on
// computers… opens the install page (jobs.js, #seats/install); from Computers' Actions it is a window. Installing needs Confirm it's you and shows in the Queue.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, get, send, say, when, BRAKE, many, names, section, none, qa, oops, closeX } = R;

  const CATEGORIES = ['Browsers', 'Developer tools', 'Admin tools', 'Utilities', 'Office', 'Media', 'Runtimes', 'Other'];
  const TYPES = { winget: 'winget package', msi: 'Windows Installer (MSI)', exe: 'Executable (EXE)', script: 'PowerShell script' };
  const TYPE_SHORT = { winget: 'winget', msi: 'MSI', exe: 'EXE', script: 'Script' };
  const RESTART = { required: 'Restart only if the installer requires it', never: 'Never restart', always: 'Always restart after install' };
  const DETECT = { product: 'MSI product code', file: 'File', registry: 'Registry key', script: 'Detection script' };
  const can = () => has('seats.installs');
  const appNames = (list) => (list.length <= 3 ? list.map((a) => a.name).join(', ') : `${list.length} packages`);
  const sourceOf = (a) => (a.type === 'winget' ? a.winget : a.path || '');
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);
  const byName = (a, b) => a.name.localeCompare(b.name);
  const source = (a) => (a.builtIn ? 'Built-in' : a.by || '');
  const onText = (n) => (n ? many(n) : 'None');

  let apps = null; // /api/devices/apps
  const appOf = (id) => (apps || []).find((a) => a.id === id);
  // The software groups come with the packages, in the same read (swgroups.js keeps them).
  const load = async () => {
    const [a, g] = await Promise.all([get('/api/devices/apps'), can() ? get('/api/devices/swgroups') : null]);
    apps = a;
    if (g) D.sg?.read(g);
  };
  // Workflows name their install steps by these (devices.js).
  D.apps = () => apps || [];
  D.loadApps = load;
  // The package page (package.js): a package by id, and its panel opened once it is saved, with its install script read again.
  D.app = appOf;
  D.showApp = (id) => { delete scripts[id]; if (appOf(id)) openApp(appOf(id)); };

  // --- The list -------------------------------------------------------------------------------------------------
  const picked = new Set(); // the ticked apps, by id
  const lead = { w: 18, head: '<label class="tk"><input type="checkbox" data-app-tick-all aria-label="Select all"></label>',
    cell: (a) => `<label class="tk"><input type="checkbox" data-app-tick="${esc(a.id)}" aria-label="Select ${esc(a.name)}"></label>` };
  let G = null;
  const grid = () => (G ||= R.grid({
    el: $('dv-installs'), key: 'installs', sort: { key: 'name', dir: 1 }, lead,
    cols: [
      { key: 'name', label: 'Name', w: 230, fixed: true, get: (a) => a.name, cell: (a) => `<div class="who"><span class="pic">${svg(a.type === 'script' ? 'code' : a.type === 'winget' ? 'download' : 'box')}</span><b class="ell">${esc(a.name)}</b></div>` },
      { key: 'type', label: 'Type', w: 90, on: true, get: (a) => TYPE_SHORT[a.type] || a.type },
      { key: 'version', label: 'Version', w: 110, on: true, get: (a) => a.version || (a.type === 'winget' ? 'Latest' : ''), cell: (a) => `<span class="ell${a.version ? '' : ' muted'}">${esc(a.version || (a.type === 'winget' ? 'Latest' : ''))}</span>` },
      { key: 'publisher', label: 'Publisher', w: 150, on: true, get: (a) => a.publisher || '', cell: (a) => `<span class="ell">${esc(a.publisher || '')}</span>` },
      { key: 'category', label: 'Category', w: 130, on: true, get: (a) => a.category },
      { key: 'on', label: 'Installed on', w: 115, on: true, get: (a) => a.on.length, text: (a) => onText(a.on.length), cell: (a) => `<span${a.on.length ? '' : ' class="muted"'}>${esc(onText(a.on.length))}</span>` },
      { key: 'about', label: 'Description', w: 320, on: true, nofilter: true, get: (a) => a.about || '', cell: (a) => `<span class="ell muted">${esc(a.about || '')}</span>` },
      { key: 'source', label: 'winget ID or path', w: 260, nofilter: true, get: sourceOf, cell: (a) => `<span class="mono muted ell">${esc(sourceOf(a))}</span>` },
      { key: 'by', label: 'Added by', w: 120, get: source },
      { key: 'changed', label: 'Modified', w: 150, nofilter: true, get: (a) => ms(a.changed), text: (a) => a.changed || '', cell: (a) => `<span class="muted">${esc(when(a.changed))}</span>` },
    ],
    row: (a) => ` data-row="app:${esc(a.id)}"`,
    empty: () => D.more.installs.empty(), loading: () => !apps && !D.failed(),
    redraw: () => D.draw(),
  }));
  const fld = (key, label, type, value) => ({ key, label, type, get: value });
  const FIELDS = [['Package', [fld('name', 'Name', 'text', (a) => a.name), fld('type', 'Type', 'choice', (a) => TYPE_SHORT[a.type] || a.type), fld('publisher', 'Publisher', 'choice', (a) => a.publisher || ''),
    fld('category', 'Category', 'choice', (a) => a.category), fld('on', 'Installed on', 'number', (a) => a.on.length), fld('by', 'Added by', 'choice', source), fld('source', 'winget ID or path', 'text', sourceOf)]]];
  const pickedRows = () => (apps || []).filter((a) => picked.has(a.id));

  D.lists.installs = ['Software', 'box', 'Packages to install on computers for all users: winget packages, and MSI, EXE and PowerShell script packages on a file share.'];
  D.more.installs = { table: 'dv-installs', grid, rows: () => apps || [], count: () => apps?.length, can, noun: 'packages', fields: () => FIELDS, load,
    // Its tab beside Software groups (swgroups.js).
    tabs: (make) => make('#seats/installs', D.at() === 'installs', 'box', 'Packages', apps ? apps.length : ''),
    empty: () => (apps ? 'No matching packages.' : 'Could not load the list.'),
    acts: { can, count: () => pickedRows().length, open: (button) => openActs(button) } };
  D.hooks.addApp = () => { location.hash = '#seats/installs/new'; }; // New software, from New at the top of the page (devices.js)

  // Ticks, like every list: what's ticked goes to Actions.
  const drawTicks = () => {
    R.grid.ticks($('dv-installs'), 'appTick', picked);
    D.drawPicked?.();
  };
  $('dv-installs').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('dv-installs'), 'appTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-row]');
    if (!row) return;
    const key = row.dataset.row;
    if (panel.shows('devices', key)) panel.close();
    else if (appOf(key.slice(4))) openApp(appOf(key.slice(4)));
  });

  // What Actions does with the ticked apps (actions.js).
  const openActs = (button) => {
    const rows = pickedRows();
    const mine = rows.filter((a) => !a.builtIn);
    R.actions.open(button, {
      items: [{ act: 'install', label: 'Install on computers…', hint: String(rows.length) }, { act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' },
        ...(mine.length ? ['-', { act: 'delete', label: 'Delete…', hint: String(mine.length), danger: true }] : [])],
      note: mine.length && mine.length < rows.length ? `${rows.length - mine.length} of ${rows.length} are built-in and cannot be deleted.` : '',
      pick: (act) => {
        const now = pickedRows();
        if (act === 'clear') {
          picked.clear();
          drawTicks();
        } else if (act === 'export') grid().csv(grid().sorted(now), 'installs-ticked');
        else if (act === 'install') installSoftware({ apps: now.sort(byName) });
        else if (act === 'delete') remove(now.filter((a) => !a.builtIn));
      },
    });
  };

  // --- An app in the side panel ---------------------------------------------------------------------------------
  let shown = null; // the app that's open
  const scripts = {}; // app id -> what installing it runs, once asked for
  const openApp = (a) => {
    shown = a;
    const ran = scripts[a.id];
    const wg = a.type === 'winget';
    const strip = [['Type', esc(TYPE_SHORT[a.type] || a.type)], ['Installed on', esc(onText(a.on.length))], ['Time limit', esc(`${a.timeLimit} min`)], ['Added by', esc(source(a) || 'Unknown')]]
      .map(([l, v]) => `<div><span class="l">${l}</span><span class="v">${v}</span></div>`).join('');
    const extras = a.extensions.length ? `<p class="dw-how">Also adds ${esc(a.extensions.map((x) => x.name).join(', '))} to VS Code for each user of the computer. The signed-in user gets it immediately, and other users at their first sign-in. It is added once per user, so if a user removes it, it is not added again.</p>`
      + `<pre class="code-box">${a.extensions.map((x) => `code --install-extension ${esc(x.id)}`).join('\n')}</pre>` : '';
    const d = a.detect;
    const detected = !d ? '' : d.type === 'file' ? `${d.value}${d.version ? `, version ${d.version} or later` : ''}` : d.value;
    const stepLine = (s) => `<li><b>${esc(`${s.when === 'before' ? 'Pre-install' : 'Post-install'}: ${s.type === 'powershell' ? 'PowerShell' : 'Command'}`)}</b><pre class="code-box">${esc(s.text)}</pre></li>`;
    const pkg = wg ? '' : section('Install command', `<pre class="code-box">${esc(a.commandLine || '')}</pre><p class="dw-how">${esc(`Runs from a copy of ${a.path} as Local System. Success codes: ${(a.codes || []).join(', ')}. ${RESTART[a.restart] || RESTART.required}.`)}</p>`)
      + (a.steps.length ? section('Pre- and post-install steps', `<ul class="pk-psteps">${a.steps.map(stepLine).join('')}</ul>`) : '')
      + (a.files.length ? section('Additional files', `<p class="dw-how">Copied to the installer's folder before it runs.</p><pre class="code-box">${esc(a.files.join('\n'))}</pre>`) : '')
      + section('Detection rule', `<p class="dw-how"><b>${esc(DETECT[d?.type] || 'None')}</b></p>${detected ? `<pre class="code-box">${esc(detected)}</pre>` : ''}`)
      + section('Uninstall command', a.uninstall ? `<pre class="code-box">${esc(a.uninstall)}</pre>` : none('None set.'));
    panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic">${svg(a.type === 'script' ? 'code' : wg ? 'download' : 'box')}</span><div class="dw-name"><h2 id="dw-title">${esc(a.name)}</h2>`
      + `<p>${esc([a.publisher, wg ? a.winget : TYPES[a.type], a.version ? `version ${a.version}` : ''].filter(Boolean).join(' · '))}</p></div>${closeX}</div>`
      + `<div class="dw-bar">${R.editButton('data-app-edit', a.builtIn ? 'Built-in apps cannot be edited.' : '')}${qa('data-app-install', 'download', 'Install…')}${a.builtIn ? '' : qa('data-app-del', 'trash', 'Delete')}</div>`
      + `<div class="dw-strip">${strip}</div>`
      + section('About', `<p class="dw-how">${esc(a.about || 'No description.')}</p>${wg ? `<p class="dw-how">winget installs it for all users as SYSTEM. If it is already installed, it is updated.</p>${extras}` : ''}`)
      + (D.sg ? section('Software groups', D.sg.of(a.id).length ? `<div class="sg-chips">${D.sg.of(a.id).map((g) => `<button type="button" class="sg-chip" data-app-sg="${esc(g.id)}">${svg('folder')}${esc(g.name)}</button>`).join('')}</div>`
        : none('Not in any software group.')) : '')
      + pkg
      + section(`Installed on <small>${a.on.length}</small>`, a.on.length ? `<div class="dw-list">${a.on.map((x) => `<div class="mrow acc-row" data-app-pc="${esc(x.id)}"><span class="pic small">${svg('monitor')}</span>`
        + `<div class="two"><b>${esc(x.computer)}</b><small>${esc(x.version ? `Version ${x.version}` : '')}</small></div>${svg('right', 'acc-go')}</div>`).join('')}</div>`
        : none(has('seats.view') ? "Not listed under Installed apps on any computer. A computer's list updates a minute or two after an install." : ''))
      + section('Install script', ran ? `<details class="job-what"><summary><b>Install ${esc(a.name)}</b><small>PowerShell · as Local System · time limit ${ran.minutes} min</small></summary><pre class="code-box">${esc(ran.text)}</pre></details>` : '<div data-app-skel></div>')
      + (a.jobs.length ? section(`Used by jobs <small>${a.jobs.length}</small>`, `<div class="dw-list">${a.jobs.map((w) => `<div class="mrow"><span class="pic small">${svg('history')}</span><div class="two"><b>${esc(w)}</b></div></div>`).join('')}</div>`) : '')
      + (a.builtIn ? '' : section('Modified', `<ul class="does"><li><b>When</b><span>${esc(when(a.changed))}</span></li>${a.by ? `<li><b>By</b><span>${esc(a.by)}</span></li>` : ''}</ul>`));
    panel.open('devices', `app:${a.id}`);
    D.mark?.();
    if (ran) return;
    const skel = panel.body.querySelector('[data-app-skel]');
    if (skel) R.skeleton(skel, 'rows', 2);
    get(`/api/devices/apps/${encodeURIComponent(a.id)}/script`).then((got) => {
      scripts[a.id] = got;
      if (shown?.id === a.id && panel.shows('devices', `app:${a.id}`)) openApp(appOf(a.id) || a);
    }).catch((err) => {
      const sk = shown?.id === a.id && panel.shows('devices', `app:${a.id}`) && panel.body.querySelector('[data-app-skel]');
      if (sk) sk.outerHTML = none(`Could not load the install script. ${err.message}`);
    });
  };
  const remove = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    const inGroups = [...new Set(list.flatMap((a) => D.sg?.of(a.id) || []).map((g) => g.name))];
    const also = inGroups.length ? ` ${one ? 'It is' : 'They are'} also removed from ${inGroups.length === 1 ? 'the software group' : 'the software groups'} ${inGroups.join(', ')}.` : '';
    sure(one ? `Delete ${list[0].name}?` : `Delete ${list.length} packages?`, `${one ? 'The package is removed' : `${appNames(list)}. The packages are removed`} from Software. Nothing is uninstalled from any computer.${also}`, 'Delete', async () => {
      let failed = '';
      for (const a of list) {
        try {
          await D.confirmed(() => send(`/api/devices/apps/${encodeURIComponent(a.id)}/delete`));
          picked.delete(a.id);
          delete scripts[a.id];
        } catch (e) {
          if (e.cancelled) break;
          failed ||= e.message;
        }
      }
      if (panel.is('devices') && String(panel.key).startsWith('app:')) panel.close();
      await load().catch(() => {});
      D.draw();
      if (failed) toast(one ? `Could not delete ${list[0].name}.` : 'Could not delete some packages.', failed, { tone: 'warn' });
      else toast(one ? 'Package deleted.' : `${list.length} packages deleted.`, one ? list[0].name : '');
    });
  };
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('devices') || !String(panel.key).startsWith('app:') || !shown) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (on('data-app-install')) installSoftware({ apps: [shown] });
    else if (on('data-app-edit')) location.hash = `#seats/installs/${encodeURIComponent(shown.id)}`;
    else if (on('data-app-del')) remove([shown]);
    else if (on('data-app-pc')) D.open(on('data-app-pc').dataset.appPc, 'software');
    else if (on('data-app-sg')) D.sg?.open(on('data-app-sg').dataset.appSg);
  });

  // --- Install: which apps on which computers ---
  // From this page the apps are given and the computers are picked; from Computers' Actions it is the other way round.
  let ins = null; // { apps, on, name } while the window is open
  const approved = () => D.computers().filter((c) => c.approved).sort((a, b) => a.computer.localeCompare(b.computer));
  const targets = () => {
    if (ins.on) return ins.on;
    const v = $('ins-on').value;
    if (v === 'ticked') return approved().filter((c) => D.picked.has(c.id));
    if (v === 'online') return approved().filter((c) => D.stateOf(c) === 'online');
    if (v === 'all') return approved();
    return approved().filter((c) => `c:${c.id}` === v);
  };
  const chosen = () => ins.apps || [appOf($('ins-app').value)].filter(Boolean);
  const drawIns = () => {
    const on = targets();
    const list = chosen();
    const n = on.length;
    for (const id of ['ins-count', 'ins-count-label']) $(id).hidden = n <= BRAKE;
    $('ins-count-label').textContent = `This affects ${n} computers. Type ${n} to confirm`;
    $('ins-go').disabled = !n || !list.length;
    const off = on.filter((c) => D.stateOf(c) === 'offline').length;
    const extras = list.filter((a) => a.extensions.length).map((a) => ` ${a.name} also adds ${a.extensions.map((x) => x.name).join(', ')} to VS Code for each user.`).join('');
    const wg = list.filter((a) => a.type === 'winget').length;
    const how = !list.length || wg === list.length ? `winget installs ${list.length > 1 ? 'them' : 'it'} for all users as SYSTEM. Packages that are already installed are updated.`
      : wg ? 'Each installs for all users as Local System: winget packages through winget, the others from their file share. A computer where a package is already detected is skipped.'
        : `${list.length > 1 ? 'They install' : 'It installs'} for all users as Local System, from the file share. A computer where it is already detected is skipped.`;
    $('ins-note').textContent = `${how}${extras}`
      + (!off ? '' : off < n ? ` ${off} ${off === 1 ? 'is offline and receives' : 'are offline and receive'} the job when back online, within a day.` : n === 1 ? ' The computer is offline. The job runs when it is back online, within a day.' : ' The computers are offline. The job runs when they are back online, within a day.')
      + ' The output and who ran it are recorded in the Queue.';
  };
  // name: a software group's, when its packages are the ones given.
  const openInstall = async ({ apps: given = null, on = null, name = '' }) => {
    if (!apps) {
      try {
        await load();
      } catch (e) {
        oops(e);
        return;
      }
    }
    const pcs = on ? on.filter((c) => c.approved && !c.server) : null;
    if (pcs && !pcs.length) {
      toast('No computers selected.', 'Select approved computers.', { tone: 'warn' });
      return;
    }
    ins = { apps: given, on: pcs, name };
    $('ins-title').textContent = !given ? 'Install software' : name ? `Install ${name}` : given.length === 1 ? `Install ${given[0].name}` : `Install ${given.length} packages`;
    const lead = [given && given.length > 1 ? `${name ? 'In this order: ' : ''}${given.map((a) => a.name).join(', ')}.` : '', pcs ? `On ${names(pcs)}.` : ''].filter(Boolean).join(' ');
    $('ins-lead').textContent = lead;
    $('ins-lead').hidden = !lead;
    for (const id of ['ins-app', 'ins-app-label']) $(id).hidden = !!given;
    if (!given) {
      const group = (label, list) => (list.length ? `<optgroup label="${esc(label)}">${list.sort(byName).map((a) => `<option value="${esc(a.id)}">${esc(a.name)}</option>`).join('')}</optgroup>` : '');
      $('ins-app').innerHTML = '<option value="" selected disabled>Select a package</option>' + CATEGORIES.map((c) => group(c, apps.filter((a) => a.category === c))).join('');
    }
    for (const id of ['ins-on', 'ins-on-label']) $(id).hidden = !!pcs;
    if (!pcs) {
      const all = approved();
      const ticked = all.filter((c) => D.picked.has(c.id)).length;
      const online = all.filter((c) => D.stateOf(c) === 'online').length;
      $('ins-on').innerHTML = `<option value="" disabled${ticked ? '' : ' selected'}>Select computers</option>`
        + (ticked ? `<option value="ticked" selected>Selected computers (${ticked})</option>` : '')
        + `<option value="online">All online computers (${online})</option><option value="all">All approved computers (${all.length})</option>`
        + (all.length ? `<optgroup label="Single computer">${all.map((c) => `<option value="c:${esc(c.id)}">${esc(c.computer)}${D.stateOf(c) === 'online' ? '' : ' (offline)'}</option>`).join('')}</optgroup>` : '');
    }
    $('ins-count').value = '';
    say('ins-problem', '');
    drawIns();
    $('ins-dialog').showModal();
  };
  for (const id of ['ins-app', 'ins-on']) $(id).addEventListener('change', drawIns);
  $('ins-cancel').addEventListener('click', () => $('ins-dialog').close());
  $('ins-go').addEventListener('click', async () => {
    const on = targets();
    const list = chosen();
    const body = { kind: 'install', apps: list.map((a) => a.id), clients: on.map((c) => c.id) };
    if (on.length > BRAKE) body.count = Number($('ins-count').value) || 0;
    R.doing($('ins-go'), 'Sending');
    try {
      const made = await D.confirmed(() => send('/api/devices/run', body));
      $('ins-dialog').close();
      picked.clear();
      drawTicks();
      toast('Installation requested.', `${ins.name || appNames(list)} on ${names(on)}.`);
      D.openJob(made.id);
      if (D.at() === 'jobs') D.reload();
    } catch (e) {
      if (!e.cancelled) say('ins-problem', e.message);
    }
    R.doing($('ins-go'));
  });

  // Install on computers… from Software opens the install page, laid out as New job is (jobs.js), for people who can make jobs; for anyone else, the window.
  const installSoftware = ({ apps: list = [], group = null, name = '' }) => {
    if (has('jobs.manage') && R.jobs?.install) R.jobs.install({ apps: group ? [] : list.map((a) => a.id), groups: group ? [group] : [], back: group ? '#seats/swgroups' : '#seats/installs' });
    else openInstall({ apps: list, name });
  };
  D.install = installSoftware; // a software group's Install on computers (swgroups.js)

  // In Computers' Actions, for the ticked computers, and in a computer's own Actions.
  const H = D.hooks;
  const items0 = H.actItems;
  H.actItems = (item) => [...(items0?.(item) || []), ...(can() ? [item('install', 'Install software…')] : [])];
  const act0 = H.act;
  H.act = (act, on) => (act === 'install' ? (openInstall({ on }), true) : act0?.(act, on) || false);
  const drawn0 = H.drawn;
  H.drawn = () => {
    drawn0?.();
    if (D.at() === 'installs') drawTicks();
  };

  // On Overview (home-pages.js).
  R.homePart('software', {
    group: 'Devices', page: 'Devices', title: 'Software', icon: 'box', about: 'Packages, and how many computers have each', can: () => has('seats.view') && can(), open: ['Software', '#seats/installs'],
    cols: ['Package', 'Installed on', 'Type', 'Changed'], none: 'No packages yet.', every: 60000, read: () => get('/api/devices/apps'),
    rows: (got) => got.toSorted((a, b) => b.on.length - a.on.length || byName(a, b)).map((a) => ({ id: a.id, name: a.name, v: [{ text: onText(a.on.length), n: a.on.length }, TYPE_SHORT[a.type] || a.type, { at: a.changed }] })),
    side: (r) => [r.v[0].n ? `On ${r.v[0].text}` : 'Not installed on any computer', r.v[2]],
    go: (id) => R.after('#seats/installs', () => appOf(id), () => D.showApp(id)),
  });
})();
