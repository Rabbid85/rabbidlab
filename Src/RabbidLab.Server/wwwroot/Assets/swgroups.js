(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, send, when, many, section, none, qa, software, formPart } = R;
  const { nameCell, modified, manyOrNone, toMs, ell, head, strip } = R;

  // one install job takes 20, the server says no to more
  const MAX_PACKAGES = 20;

  let groups = null;
  let shown = null;
  let editor = null;

  const canInstall = () => has('seats.installs');
  const groupOf = (id) => (groups || []).find((group) => group.id === id);
  const packagesIn = (group) => group.apps.map(D.app).filter(Boolean);
  const packageNames = (row) => row.packages.map((item) => item.name).join(', ');
  const countPackages = (items) => many(items.length, 'package');

  D.sg = {
    read: (readGroups) => {
      groups = readGroups;
    },
    of: (packageId) => (groups || []).filter((group) => group.apps.includes(packageId)),
    open: (id) => {
      if (groupOf(id)) {
        openGroup(groupOf(id));
      }
    },
  };

  function fullyInstalledOn(packages) {
    if (!packages.length) {
      return 0;
    }

    const [first, ...others] = packages.map((item) => new Set(item.on.map((computer) => computer.id)));
    return [...first].filter((id) => others.every((computers) => computers.has(id))).length;
  }

  function rowOf(group) {
    const packages = packagesIn(group);
    return { ...group, packages, installed: fullyInstalledOn(packages) };
  }

  const rows = () => (groups || []).map(rowOf);

  const COLUMNS = [
    { key: 'name', label: 'Name', w: 230, fixed: true, get: (row) => row.name, cell: (row) => nameCell('folder', row.name) },
    { key: 'n', label: 'Packages', w: 100, on: true, get: (row) => row.packages.length },
    { key: 'has', label: 'Contents', w: 360, on: true, nofilter: true, get: packageNames, cell: (row) => ell(packageNames(row)) },
    {
      key: 'full',
      label: 'Fully installed on',
      w: 150,
      on: true,
      get: (row) => row.installed,
      text: (row) => manyOrNone(row.installed),
      cell: (row) => ell(manyOrNone(row.installed), row.installed ? '' : 'muted'),
    },
    { key: 'about', label: 'Description', w: 280, nofilter: true, get: (row) => row.about || '', cell: (row) => ell(row.about || '', 'muted') },
    { key: 'by', label: 'Modified by', w: 130, get: (row) => row.by || '' },
    {
      key: 'changed',
      label: 'Modified',
      w: 150,
      nofilter: true,
      get: (row) => toMs(row.changed),
      text: (row) => row.changed || '',
      cell: (row) => R.muted(when(row.changed)),
    },
  ];

  const FILTERS = [['Software group', [
    { key: 'name', label: 'Name', type: 'text', get: (row) => row.name },
    { key: 'n', label: 'Packages', type: 'number', get: (row) => row.packages.length },
    { key: 'has', label: 'Package', type: 'text', get: packageNames },
    { key: 'full', label: 'Fully installed on', type: 'number', get: (row) => row.installed },
    { key: 'by', label: 'Modified by', type: 'choice', get: (row) => row.by || '' },
  ]]];

  let madeGrid = null;

  function grid() {
    madeGrid ||= R.grid({
      el: $('dv-swgroups'),
      key: 'swgroups',
      sort: { key: 'name', dir: 1 },
      lead: R.grid.tickColumn('sgTick'),
      cols: COLUMNS,
      row: (row) => ` data-row="sg:${esc(row.id)}"`,
      empty: emptyText,
      loading: () => !groups && !D.failed(),
      picked: () => list.rows().length,
      redraw: () => D.draw(),
    });
    return madeGrid;
  }

  function emptyText() {
    if (!groups) {
      return 'Could not load the list.';
    }
    return groups.length ? 'No matching software groups.' : 'No software groups yet. Click New software group to make one.';
  }

  const list = R.tickedList({
    table: $('dv-swgroups'),
    attr: 'sgTick',
    grid,
    rows,
    file: 'software-groups-ticked',
    changed: () => D.drawPicked(),
    open: (row) => {
      if (panel.shows('devices', row)) {
        panel.close();
      } else {
        D.sg.open(row.slice('sg:'.length));
      }
    },
  });

  function openActions(button) {
    const picked = list.rows();

    list.openActions(button, {
      first: [{ act: 'install', label: 'Install on computers…', disabled: picked.length !== 1 }],
      last: [{ act: 'delete', label: 'Delete…', hint: String(picked.length), danger: true }],
      note: picked.length > 1 ? 'Install one software group at a time.' : '',
      pick: (act) => {
        if (act === 'install') {
          installGroup(picked[0]);
        } else {
          deleteGroups(picked);
        }
      },
    });
  }

  D.lists.swgroups = ['Software groups', 'folder', 'Packages that install together, one after another, such as the software a team needs.'];

  D.more.swgroups = {
    under: 'installs',
    table: 'dv-swgroups',
    noun: 'software groups',
    grid,
    rows,
    can: canInstall,
    load: () => D.loadApps(),
    count: () => groups?.length,
    fields: () => FILTERS,
    empty: emptyText,
    tabs: (makeTab) => makeTab('#seats/swgroups', D.at() === 'swgroups', 'folder', 'Software groups', groups ? groups.length : ''),
    acts: { can: canInstall, count: () => list.rows().length, open: openActions },
  };

  D.hooks.addSwGroup = () => {
    location.hash = '#seats/swgroups/new';
  };

  const drawnBefore = D.hooks.drawn;
  D.hooks.drawn = () => {
    drawnBefore?.();
    if (D.at() === 'swgroups') {
      list.draw();
    }
  };

  function openGroup(group) {
    shown = group;
    panel.body.innerHTML = groupPanel(rowOf(group));
    panel.open('devices', `sg:${group.id}`);
    D.mark();
  }

  function groupPanel(row) {
    const lines = row.packages.map(packageLine).join('');
    const packages = `
      <p class="dw-how">They install in this order, one at a time. If one fails, the packages after it do not install.</p>
      <div class="dw-list">${lines}</div>`;

    return [
      head('folder', row.name, `Software group · ${countPackages(row.packages)}`),
      `<div class="dw-bar">
        ${R.editButton('data-sg-edit')}
        ${qa('data-sg-install', 'download', 'Install on computers…')}
        ${qa('data-sg-delete', 'trash', 'Delete')}
      </div>`,
      strip([
        ['Packages', String(row.packages.length)],
        ['Fully installed on', esc(manyOrNone(row.installed))],
        ['Modified by', esc(row.by || 'Unknown')],
      ]),
      row.about ? section('Description', `<p class="dw-how">${esc(row.about)}</p>`) : '',
      section(`Packages <small>${row.packages.length}</small>`, lines ? packages : none('No packages. Edit the group to add some.')),
      modified(row.changed, row.by),
    ].join('');
  }

  function packageLine(item, index) {
    const details = [software.shortTypes[item.type], software.version(item)].filter(Boolean).join(' · ');
    return `
      <div class="mrow acc-row" data-sg-app="${esc(item.id)}">
        <span class="sg-n">${index + 1}</span>
        <span class="pic small">${svg(software.icon(item.type))}</span>
        <div class="two">
          <b>${esc(item.name)}</b>
          <small>${esc(details)}</small>
        </div>
        ${svg('right', 'acc-go')}
      </div>`;
  }

  panel.el.addEventListener('click', (event) => {
    if (!panel.is('devices') || !String(panel.key).startsWith('sg:')) {
      return;
    }

    const line = event.target.closest('[data-sg-app]');
    if (event.target.closest('[data-sg-edit]')) {
      location.hash = `#seats/swgroups/${encodeURIComponent(shown.id)}`;
    } else if (event.target.closest('[data-sg-install]')) {
      installGroup(shown);
    } else if (event.target.closest('[data-sg-delete]')) {
      deleteGroups([shown]);
    } else if (line) {
      D.showApp(line.dataset.sgApp);
    }
  });

  function installGroup(group) {
    const packages = packagesIn(group);
    if (!packages.length) {
      toast(`${group.name} has no packages.`, 'Edit the group to add some.', { tone: 'warn' });
      return;
    }

    D.install({ apps: packages, name: group.name, group: group.id });
  }

  function deleteGroups(picked) {
    const names = picked.map((group) => group.name).join(', ');
    const what = picked.length === 1 ? 'The group is removed. Its' : `${names}. The groups are removed. Their`;

    R.deleteRows({
      rows: picked,
      noun: 'software group',
      lead: `${what} packages stay in Software, and nothing is uninstalled from any computer.`,
      sendOne: async (group) => {
        await send(`/api/devices/swgroups/${encodeURIComponent(group.id)}/delete`);
        list.picked.delete(group.id);
      },
      after: async () => {
        if (panel.is('devices') && String(panel.key).startsWith('sg:')) {
          panel.close();
        }
        await D.loadApps().catch(R.oops);
        D.draw();
      },
    });
  }

  const PAGE_COLUMNS = [
    { key: 'n', label: 'Order', w: 80, on: true, get: (item) => editor.apps.indexOf(item.id) + 1 },
    { key: 'name', label: 'Name', w: 220, fixed: true, get: (item) => item.name, cell: (item) => nameCell(software.icon(item.type), item.name) },
    { key: 'publisher', label: 'Publisher', w: 150, get: (item) => item.publisher || '', cell: (item) => ell(item.publisher || '') },
    { key: 'type', label: 'Type', w: 90, on: true, get: (item) => software.shortTypes[item.type] },
    { key: 'version', label: 'Version', w: 110, on: true, get: software.version, cell: (item) => ell(software.version(item), item.version ? '' : 'muted') },
    {
      key: 'on',
      label: 'Installed on',
      w: 115,
      on: true,
      get: (item) => item.on.length,
      text: (item) => manyOrNone(item.on.length),
      cell: (item) => ell(manyOrNone(item.on.length), item.on.length ? '' : 'muted'),
    },
  ];

  let madePageGrid = null;

  function pageGrid() {
    madePageGrid ||= R.grid({
      el: () => $('sg-table'),
      key: 'swgroup-packages',
      sort: { key: 'n', dir: 1 },
      lead: R.grid.tickColumn('sgpTick'),
      cols: PAGE_COLUMNS,
      tail: { w: 100, cell: rowButtons },
      row: (item) => ` data-sg-pkg="${esc(item.id)}"`,
      empty: () => 'No packages yet. Search for a package above to add it.',
      redraw: () => drawPackages(),
    });
    return madePageGrid;
  }

  function rowButtons(item) {
    const index = editor.apps.indexOf(item.id);
    return `
      <span class="sg-do">
        ${rowButton('moveUp', 'arrow-up', 'Move up', index === 0)}
        ${rowButton('moveDown', 'arrow-down', 'Move down', index === editor.apps.length - 1)}
        ${rowButton('remove', 'x', 'Remove', false)}
      </span>`;
  }

  function rowButton(action, icon, label, disabled) {
    return `
      <button type="button" class="icon sg-mv" data-sg-do="${action}"${disabled ? ' disabled' : ''} data-tip="${label}" aria-label="${label}">
        ${svg(icon)}
      </button>`;
  }

  function actionsButton() {
    const ticked = editor.ticked.size;
    return `
      <button type="button" class="small" data-sg-do="openActions" aria-haspopup="menu"${ticked ? '' : ' disabled data-tip="Select packages first"'}>
        Actions${ticked ? `<b class="cnt">${ticked}</b>` : ''}${svg('chevron-down', 'chev')}
      </button>`;
  }

  function drawPage() {
    const title = editor.savedName ? `Edit ${editor.savedName}` : 'New software group';
    const nameFields = `
      <div class="jb-name">
        <input data-sg-field="name" value="${esc(editor.name)}" maxlength="80" placeholder="Name" autocomplete="off" spellcheck="false" aria-label="Name">
        <textarea data-sg-field="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(editor.about)}</textarea>
      </div>`;
    const packages = `
      <div class="gcard sg-card">
        <div class="gbar">
          <span id="sg-actions"></span>
          <div id="sg-tools"></div>
          <span class="grow"></span>
          ${R.findadd.box('data-sg-find', 'Search packages to add')}
        </div>
        <div class="table adt drows" id="sg-table"></div>
      </div>`;
    const packagesHelp = 'Packages install in this order, one at a time. If one fails, the packages after it do not install.'
      + ` A group holds up to ${MAX_PACKAGES} packages, and a package can be in more than one group.`;

    $('sg-edit').innerHTML = `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${R.backLink('Software', 'data-sg-do="leave"')}
          <h1>${esc(title)}</h1>
        </div>
        <div class="jb-ebtns">
          <button type="button" data-sg-do="leave">Cancel</button>
          <button type="button" class="primary" data-sg-do="save">${editor.savedName ? 'Save' : 'Create group'}</button>
        </div>
      </header>
      <p class="hint problem" id="sg-problem" role="alert" hidden></p>
      <div class="sg-page">
        ${formPart(1, 'General', nameFields)}
        ${formPart(2, 'Packages', packages, packagesHelp)}
      </div>`;
    drawPackages();
  }

  function drawPackages() {
    pageGrid().tools($('sg-tools'));
    pageGrid().draw(packagesIn(editor));
    drawTicks();

    for (const [id, addedAt] of editor.added) {
      if (Date.now() - addedAt > 3000) {
        editor.added.delete(id);
      } else {
        R.arrive($('sg-table').querySelector(`[data-sg-pkg="${CSS.escape(id)}"]`), addedAt);
      }
    }
  }

  function drawTicks() {
    R.grid.ticks($('sg-table'), 'sgpTick', editor.ticked);
    $('sg-actions').innerHTML = actionsButton();
  }

  function showProblem(text) {
    R.say('sg-problem', text);
    if (text) {
      $('sg-problem').scrollIntoView({ block: 'center', behavior: 'smooth' });
    }
  }

  function move(id, by) {
    const from = editor.apps.indexOf(id);
    editor.apps.splice(from, 1);
    editor.apps.splice(from + by, 0, id);
    drawPackages();
  }

  function removePackages(ids) {
    editor.apps = editor.apps.filter((id) => !ids.has(id));
    for (const id of [...ids]) {
      editor.ticked.delete(id);
    }
    drawPackages();
  }

  const PAGE_ACTIONS = {
    leave,
    save,
    openActions: openPageActions,
    moveUp: (button, id) => move(id, -1),
    moveDown: (button, id) => move(id, 1),
    remove: (button, id) => removePackages(new Set([id])),
  };

  function openPageActions(button) {
    R.actions.open(button, {
      items: [
        { act: 'top', label: 'Move to top' },
        { act: 'bottom', label: 'Move to bottom' },
        { act: 'clear', label: 'Clear selection' },
        '-',
        { act: 'remove', label: 'Remove from group', hint: String(editor.ticked.size), danger: true },
      ],
      pick: (act) => {
        const ticked = editor.apps.filter((id) => editor.ticked.has(id));
        const others = editor.apps.filter((id) => !editor.ticked.has(id));

        if (act === 'remove') {
          removePackages(editor.ticked);
          return;
        }
        if (act === 'top') {
          editor.apps = [...ticked, ...others];
        } else if (act === 'bottom') {
          editor.apps = [...others, ...ticked];
        } else {
          editor.ticked.clear();
        }
        drawPackages();
      },
    });
  }

  async function save(button) {
    const opened = editor;
    const name = opened.name.trim();
    showProblem('');
    R.doing(button, 'Saving');

    let saved;
    try {
      saved = await send('/api/devices/swgroups', { id: opened.id, name, about: opened.about.trim(), apps: opened.apps });
    } catch (error) {
      if (editor === opened) {
        R.doing(button);
        showProblem(error.message);
      }
      return;
    }

    toast(opened.savedName ? 'Software group saved.' : 'Software group created.', `${name}: ${countPackages(opened.apps)}.`);

    // it saved, so a failed reload isn't a failed save
    await D.loadApps().catch(R.oops);
    D.draw();
    if (editor === opened) {
      leave();
      D.sg.open(saved.id);
    }
  }

  function leave() {
    editor = null;
    location.hash = '#seats/swgroups';
  }

  async function open(id) {
    if (!canInstall()) {
      location.hash = '#seats';
      return;
    }

    const groupId = id === 'new' ? null : decodeURIComponent(id);

    // the console shows the page again whenever it rereads roles
    if (editor && editor.id === groupId) {
      return;
    }

    if (!D.apps().length || !groups || (groupId && !groupOf(groupId))) {
      try {
        await D.loadApps();
      } catch (error) {
        R.oops(error);
        return;
      }
    }

    const group = groupId ? groupOf(groupId) : null;
    if (groupId && !group) {
      toast('That software group no longer exists.', '', { tone: 'warn' });
      location.hash = '#seats/swgroups';
      return;
    }

    editor = startEditing(group);
    if (panel.is('devices')) {
      panel.close();
    }
    D.openPage($('sg-edit'));
    drawPage();
    window.scrollTo(0, 0);
    if (!group) {
      $('sg-edit').querySelector('[data-sg-field="name"]').focus();
    }
  }

  function startEditing(group) {
    return {
      id: group?.id || null,
      savedName: group?.name || '',
      name: group?.name || '',
      about: group?.about || '',
      apps: group ? packagesIn(group).map((item) => item.id) : [],
      ticked: new Set(),
      added: new Map(),
    };
  }

  function close() {
    editor = null;
    R.findadd.shut();
    D.closePage($('sg-edit'));
  }

  $('sg-edit').addEventListener('click', (event) => {
    if (!editor) {
      return;
    }

    const ticked = R.grid.tick(event, $('sg-table'), 'sgpTick', editor.ticked);
    if (ticked !== null) {
      drawTicks();
      return;
    }

    const button = event.target.closest('[data-sg-do]');
    const row = event.target.closest('[data-sg-pkg]');
    if (button) {
      PAGE_ACTIONS[button.dataset.sgDo](button, row?.dataset.sgPkg);
    } else if (row) {
      D.showApp(row.dataset.sgPkg);
    }
  });

  $('sg-edit').addEventListener('input', (event) => {
    const field = event.target.dataset.sgField;
    if (editor && field) {
      editor[field] = event.target.value;
    }
  });

  function whyNotAddable(item) {
    if (editor.apps.includes(item.id)) {
      return 'In the group';
    }
    return editor.apps.length >= MAX_PACKAGES ? 'The group is full' : '';
  }

  R.findadd.on($('sg-edit'), '[data-sg-find]', {
    items: () => D.apps().map((item) => ({
      id: item.id,
      icon: software.icon(item.type),
      name: item.name,
      also: item.publisher,
      sub: [item.publisher, software.shortTypes[item.type], software.version(item)].filter(Boolean).join(' · '),
      off: whyNotAddable(item),
    })),
    pick: (item) => {
      editor.apps.push(item.id);
      editor.added.set(item.id, Date.now());
      showProblem('');
      drawPackages();
    },
    none: (query) => `No packages match "${query}".`,
  });

  document.addEventListener('rabbidlab:show', (event) => {
    const [page, , path] = event.detail;

    if (page === 'seats' && path?.[0] === 'swgroups' && path[1]) {
      open(path[1]);
    } else if (!$('sg-edit').hidden) {
      close();
    }
  });
})();
