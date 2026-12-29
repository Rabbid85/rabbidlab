(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, get, send, when, section, none, qa, software } = R;
  const { nameCell, modified, manyOrNone, toMs, ell, head, strip } = R;

  let packages = null;
  let shown = null;
  const scripts = {};

  const canInstall = () => has('seats.installs');
  const packageOf = (id) => (packages || []).find((item) => item.id === id);
  const typeName = (item) => software.shortTypes[item.type] || item.type;
  const sourceOf = (item) => (item.type === 'winget' ? item.winget : item.path || '');
  const addedBy = (item) => (item.builtIn ? 'Built-in' : item.by || '');
  const mutedIf = (empty) => (empty ? 'muted' : '');

  async function load() {
    const [readPackages, readGroups] = await Promise.all([
      get('/api/devices/apps'),
      canInstall() ? get('/api/devices/swgroups') : null,
    ]);

    packages = readPackages;
    if (readGroups) {
      D.sg.read(readGroups);
    }
  }

  D.apps = () => packages || [];
  D.app = packageOf;
  D.loadApps = load;

  D.showApp = (id) => {
    // it may have just been saved, so read its script again
    delete scripts[id];
    if (packageOf(id)) {
      openPackage(packageOf(id));
    }
  };

  const COLUMNS = [
    { key: 'name', label: 'Name', w: 230, fixed: true, get: (item) => item.name, cell: (item) => nameCell(software.icon(item.type), item.name) },
    { key: 'type', label: 'Type', w: 90, on: true, get: typeName },
    { key: 'version', label: 'Version', w: 110, on: true, get: software.version, cell: (item) => ell(software.version(item), mutedIf(!item.version)) },
    { key: 'publisher', label: 'Publisher', w: 150, on: true, get: (item) => item.publisher || '', cell: (item) => ell(item.publisher || '') },
    { key: 'category', label: 'Category', w: 130, on: true, get: (item) => item.category },
    {
      key: 'on',
      label: 'Installed on',
      w: 115,
      on: true,
      get: (item) => item.on.length,
      text: (item) => manyOrNone(item.on.length),
      cell: (item) => ell(manyOrNone(item.on.length), mutedIf(!item.on.length)),
    },
    { key: 'about', label: 'Description', w: 320, on: true, nofilter: true, get: (item) => item.about || '', cell: (item) => ell(item.about || '', 'muted') },
    { key: 'source', label: 'winget ID or path', w: 260, nofilter: true, get: sourceOf, cell: (item) => ell(sourceOf(item), 'mono muted') },
    { key: 'by', label: 'Added by', w: 120, get: addedBy },
    {
      key: 'changed',
      label: 'Modified',
      w: 150,
      nofilter: true,
      get: (item) => toMs(item.changed),
      text: (item) => item.changed || '',
      cell: (item) => R.muted(when(item.changed)),
    },
  ];

  const FILTERS = [['Package', [
    { key: 'name', label: 'Name', type: 'text', get: (item) => item.name },
    { key: 'type', label: 'Type', type: 'choice', get: typeName },
    { key: 'publisher', label: 'Publisher', type: 'choice', get: (item) => item.publisher || '' },
    { key: 'category', label: 'Category', type: 'choice', get: (item) => item.category },
    { key: 'on', label: 'Installed on', type: 'number', get: (item) => item.on.length },
    { key: 'by', label: 'Added by', type: 'choice', get: addedBy },
    { key: 'source', label: 'winget ID or path', type: 'text', get: sourceOf },
  ]]];

  let madeGrid = null;

  function grid() {
    madeGrid ||= R.grid({
      el: $('dv-installs'),
      key: 'installs',
      sort: { key: 'name', dir: 1 },
      lead: R.grid.tickColumn('appTick'),
      cols: COLUMNS,
      row: (item) => ` data-row="app:${esc(item.id)}"`,
      empty: emptyText,
      loading: () => !packages && !D.failed(),
      picked: () => list.rows().length,
      redraw: () => D.draw(),
    });
    return madeGrid;
  }

  function emptyText() {
    return packages ? 'No matching packages.' : 'Could not load the list.';
  }

  const list = R.tickedList({
    table: $('dv-installs'),
    attr: 'appTick',
    grid,
    rows: D.apps,
    file: 'installs-ticked',
    changed: () => D.drawPicked(),
    open: (row) => {
      const item = packageOf(row.slice('app:'.length));
      if (panel.shows('devices', row)) {
        panel.close();
      } else if (item) {
        openPackage(item);
      }
    },
  });

  function openActions(button) {
    const picked = list.rows();
    const deletable = picked.filter((item) => !item.builtIn);
    const builtIn = picked.length - deletable.length;

    list.openActions(button, {
      first: [{ act: 'install', label: 'Install on computers…', hint: String(picked.length) }],
      last: deletable.length ? [{ act: 'delete', label: 'Delete…', hint: String(deletable.length), danger: true }] : [],
      note: deletable.length && builtIn ? `${builtIn} of ${picked.length} are built-in and cannot be deleted.` : '',
      pick: (act) => {
        if (act === 'install') {
          D.install({ apps: picked.toSorted(byName) });
        } else {
          deletePackages(deletable);
        }
      },
    });
  }

  function byName(a, b) {
    return a.name.localeCompare(b.name);
  }

  D.lists.installs = [
    'Software',
    'box',
    'Packages to install on computers for all users: winget packages, and MSI, EXE and PowerShell script packages on a file share.',
  ];

  D.more.installs = {
    table: 'dv-installs',
    noun: 'packages',
    grid,
    load,
    can: canInstall,
    rows: D.apps,
    count: () => packages?.length,
    fields: () => FILTERS,
    empty: emptyText,
    tabs: (makeTab) => makeTab('#seats/installs', D.at() === 'installs', 'box', 'Packages', packages ? packages.length : ''),
    acts: { can: canInstall, count: () => list.rows().length, open: openActions, clear: list.clear },
  };

  D.hooks.addApp = () => {
    location.hash = '#seats/installs/new';
  };

  const drawnBefore = D.hooks.drawn;
  D.hooks.drawn = () => {
    drawnBefore?.();
    if (D.at() === 'installs') {
      list.draw();
    }
  };

  function openPackage(item) {
    shown = item;
    panel.body.innerHTML = packagePanel(item);
    panel.open('devices', `app:${item.id}`);
    D.mark();

    if (!scripts[item.id]) {
      readScript(item);
    }
  }

  async function readScript(item) {
    const stillOpen = () => shown.id === item.id && panel.shows('devices', `app:${item.id}`);
    R.skeleton(panel.body.querySelector('[data-app-script]'), 'rows', 2);

    try {
      scripts[item.id] = await get(`/api/devices/apps/${encodeURIComponent(item.id)}/script`);
      if (stillOpen()) {
        openPackage(packageOf(item.id) || item);
      }
    } catch (error) {
      if (stillOpen()) {
        panel.body.querySelector('[data-app-script]').outerHTML = none(`Could not load the install script. ${error.message}`);
      }
    }
  }

  function packagePanel(item) {
    const isWinget = item.type === 'winget';
    const kind = isWinget ? item.winget : software.types[item.type];
    const subtitle = [item.publisher, kind, item.version && `version ${item.version}`].filter(Boolean).join(' · ');

    return [
      head(software.icon(item.type), item.name, subtitle),
      panelButtons(item),
      strip([
        ['Type', esc(typeName(item))],
        ['Installed on', esc(manyOrNone(item.on.length))],
        ['Time limit', `${item.timeLimit} min`],
        ['Added by', esc(addedBy(item) || 'Unknown')],
      ]),
      aboutSection(item),
      groupsSection(item),
      isWinget ? '' : settingsSections(item),
      computersSection(item),
      scriptSection(item),
      item.jobs.length ? jobsSection(item.jobs) : '',
      item.builtIn ? '' : modified(item.changed, item.by),
    ].join('');
  }

  function panelButtons(item) {
    return `
      <div class="dw-bar">
        ${R.editButton('data-app-edit', item.builtIn ? 'Built-in packages cannot be edited.' : '')}
        ${qa('data-app-install', 'download', 'Install…')}
        ${item.builtIn ? '' : qa('data-app-delete', 'trash', 'Delete')}
      </div>`;
  }

  function code(text) {
    return `<pre class="code-box">${esc(text)}</pre>`;
  }

  function aboutSection(item) {
    let body = `<p class="dw-how">${esc(item.about || 'No description.')}</p>`;

    if (item.type === 'winget') {
      body += '<p class="dw-how">winget installs it for all users as SYSTEM. If it is already installed, it is updated.</p>';
    }

    if (item.extensions.length) {
      const names = item.extensions.map((extension) => extension.name).join(', ');
      const commands = item.extensions.map((extension) => `code --install-extension ${extension.id}`).join('\n');
      body += `
        <p class="dw-how">
          Also adds ${esc(names)} to VS Code for each user of the computer. The signed-in user gets it immediately, and other users at their first sign-in.
          It is added once per user, so if a user removes it, it is not added again.
        </p>
        ${code(commands)}`;
    }

    return section('About', body);
  }

  function groupsSection(item) {
    const chips = D.sg.of(item.id).map((group) => `
      <button type="button" class="sg-chip" data-app-group="${esc(group.id)}">
        ${svg('folder')}${esc(group.name)}
      </button>`);

    return section('Software groups', chips.length ? `<div class="sg-chips">${chips.join('')}</div>` : none('Not in any software group.'));
  }

  function settingsSections(item) {
    const how = `Runs from a copy of ${item.path} as Local System. Success codes: ${item.codes.join(', ')}. ${software.restarts[item.restart]}.`;
    const steps = item.steps.map((step) => `
      <li>
        <b>${step.when === 'before' ? 'Pre-install' : 'Post-install'}: ${step.type === 'powershell' ? 'PowerShell' : 'Command'}</b>
        ${code(step.text)}
      </li>`);

    return [
      section('Install command', `${code(item.commandLine)}<p class="dw-how">${esc(how)}</p>`),
      steps.length ? section('Pre- and post-install steps', `<ul class="pk-psteps">${steps.join('')}</ul>`) : '',
      item.files.length ? section('Additional files', `<p class="dw-how">Copied to the installer's folder before it runs.</p>${code(item.files.join('\n'))}`) : '',
      section('Detection rule', `<p class="dw-how"><b>${esc(software.detections[item.detect.type])}</b></p>${code(detectedBy(item.detect))}`),
      section('Uninstall command', item.uninstall ? code(item.uninstall) : none('None set.')),
    ].join('');
  }

  function detectedBy(rule) {
    return rule.type === 'file' && rule.version ? `${rule.value}, version ${rule.version} or later` : rule.value;
  }

  function computersSection(item) {
    const lines = item.on.map((computer) => `
      <div class="mrow acc-row" data-app-computer="${esc(computer.id)}">
        <span class="pic small">${svg('monitor')}</span>
        <div class="two">
          <b>${esc(computer.computer)}</b>
          <small>${computer.version ? `Version ${esc(computer.version)}` : ''}</small>
        </div>
        ${svg('right', 'acc-go')}
      </div>`);

    let body = `<div class="dw-list">${lines.join('')}</div>`;
    if (!lines.length) {
      body = none(has('seats.view') ? "Not listed under Installed apps on any computer. A computer's list updates a minute or two after an install." : '');
    }
    return section(`Installed on <small>${item.on.length}</small>`, body);
  }

  function scriptSection(item) {
    const script = scripts[item.id];
    if (!script) {
      return section('Install script', '<div data-app-script></div>');
    }

    return section('Install script', `
      <details class="job-what">
        <summary>
          <b>Install ${esc(item.name)}</b>
          <small>PowerShell · as Local System · time limit ${script.minutes} min</small>
        </summary>
        ${code(script.text)}
      </details>`);
  }

  function jobsSection(jobs) {
    const lines = jobs.map((job) => `
      <div class="mrow">
        <span class="pic small">${svg('history')}</span>
        <div class="two"><b>${esc(job)}</b></div>
      </div>`);

    return section(`Used by jobs <small>${jobs.length}</small>`, `<div class="dw-list">${lines.join('')}</div>`);
  }

  panel.el.addEventListener('click', (event) => {
    if (!panel.is('devices') || !String(panel.key).startsWith('app:')) {
      return;
    }

    const clicked = (attribute) => event.target.closest(`[${attribute}]`);
    if (clicked('data-app-install')) {
      D.install({ apps: [shown] });
    } else if (clicked('data-app-edit')) {
      location.hash = `#seats/installs/${encodeURIComponent(shown.id)}`;
    } else if (clicked('data-app-delete')) {
      deletePackages([shown]);
    } else if (clicked('data-app-computer')) {
      D.open(clicked('data-app-computer').dataset.appComputer, 'software');
    } else if (clicked('data-app-group')) {
      D.sg.open(clicked('data-app-group').dataset.appGroup);
    }
  });

  function deletePackages(items) {
    R.deleteRows({
      rows: items,
      noun: 'package',
      lead: deleteText(items),
      sendOne: async (item) => {
        await D.confirmed(() => send(`/api/devices/apps/${encodeURIComponent(item.id)}/delete`));
        list.picked.delete(item.id);
        delete scripts[item.id];
      },
      after: async () => {
        if (panel.is('devices') && String(panel.key).startsWith('app:')) {
          panel.close();
        }
        await load().catch(R.oops);
        D.draw();
      },
    });
  }

  function deleteText(items) {
    const one = items.length === 1;
    const groups = [...new Set(items.flatMap((item) => D.sg.of(item.id)).map((group) => group.name))];
    const what = one ? 'The package is' : `${D.packageNames(items)}. The packages are`;
    const text = `${what} removed from Software. Nothing is uninstalled from any computer.`;

    if (!groups.length) {
      return text;
    }
    return `${text} ${one ? 'It is' : 'They are'} also removed from the software group${groups.length === 1 ? '' : 's'} ${groups.join(', ')}.`;
  }

  R.homePart('software', {
    group: 'Devices',
    page: 'Devices',
    title: 'Software',
    icon: 'box',
    about: 'Packages, and how many computers have each',
    can: () => has('seats.view') && canInstall(),
    open: ['Software', '#seats/installs'],
    cols: ['Package', 'Installed on', 'Type', 'Changed'],
    none: 'No packages yet.',
    every: 60000,
    read: () => get('/api/devices/apps'),
    rows: (items) => items.toSorted((a, b) => b.on.length - a.on.length || byName(a, b)).map((item) => ({
      id: item.id,
      name: item.name,
      v: [{ text: manyOrNone(item.on.length), n: item.on.length }, typeName(item), { at: item.changed }],
    })),
    side: (row) => [row.v[0].n ? `On ${row.v[0].text}` : 'Not installed on any computer', row.v[2]],
    go: (id) => R.after('#seats/installs', () => packageOf(id), () => D.showApp(id)),
  });
})();
