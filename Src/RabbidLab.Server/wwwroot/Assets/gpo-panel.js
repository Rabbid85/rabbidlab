// Group Policy's side panel: a GPO with its tabs, an OU, a WMI filter or a backup
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, head, section, strip, facts, none, badge, muted, count, since, stamp, ell } = R;
  const policy = R.groupPolicy;
  const { gpoOf, placeOf, filterOf, backupOf, linksOf, usedBy, nameOf, statusBadge, linkedCell, filterCell } = policy;

  const EDITS = { edit: 'Edit settings', full: 'Edit settings, delete, modify security', custom: 'Custom' };
  const NEEDS_GPMC = 'Group Policy Management is not installed on this server. Install it to view this.';

  let open = { kind: '', id: '' }; // kind is the list it's from
  let tab = 'details';

  const isOpen = (kind) => panel.is('gpo') && open.kind === kind;

  // --- parts more than one of them has ---
  const titled = (text, look = '') => `<span class="ell ${look}" title="${esc(text)}">${esc(text)}</span>`;
  const mono = (text) => `<span class="mono">${esc(text)}</span>`;
  const heading = (label, number) => `${label} <small>${number}</small>`;
  const how = (html) => `<p class="dw-how">${html}</p>`;

  function actionsButton(canAct) {
    if (!canAct) {
      return '';
    }
    return `
      <div class="dw-bar">
        <button type="button" class="small dw-acts" data-gpo-menu aria-haspopup="menu">
          ${svg('menu')}Actions${svg('chevron-down', 'chev')}
        </button>
      </div>`;
  }

  // a list in the panel, or a line when there's nothing in it
  const listHtml = (id, rows, empty) => (rows.length ? `<div class="table" id="${id}"></div>` : none(empty));

  function drawGrid({ id, key, cols, rows, sort = null, tail = null }) {
    const el = panel.body.querySelector(`#${id}`);
    if (!el) {
      return;
    }
    R.grid({
      el,
      key,
      cols,
      sort,
      tail,
      headButton: true,
      row: (row) => (row.gpo ? ` data-gpo-link="${esc(`${row.gpo}|${row.place.dn}`)}"` : ''),
      empty: 'No items.',
      redraw: draw,
    }).draw(rows);
  }

  const ORDER = { key: 'order', label: 'Link order', w: 55, get: (link) => link.order };
  const LINK_STATE = [
    {
      key: 'enforced',
      label: 'Enforced',
      w: 80,
      on: true,
      get: (link) => Number(link.enforced),
      cell: (link) => (link.enforced ? badge('Enforced', 'amber') : muted('No')),
    },
    {
      key: 'on',
      label: 'Link enabled',
      w: 60,
      on: true,
      get: (link) => Number(link.enabled),
      cell: (link) => (link.enabled ? badge('Yes', 'green') : badge('No', 'grey')),
    },
  ];

  function linkButton() {
    if (!has('gpo.link')) {
      return null;
    }
    const button = `
      <button type="button" class="at-more dw-x" data-gpo-link-menu data-tip="Edit link" aria-label="Edit link">${svg('dots')}</button>`;
    return { w: 34, cell: () => button };
  }

  // --- a GPO's tabs ---
  function versionText(directory, sysvol) {
    if (sysvol === undefined || sysvol === null) {
      return String(directory);
    }
    return directory === sysvol
      ? `${directory} (AD and SYSVOL match)`
      : `AD ${directory}, SYSVOL ${sysvol} (not yet replicated)`;
  }

  function halfText(isUsed, isOn) {
    if (!isUsed) {
      return 'None';
    }
    return isOn ? 'Enabled' : 'Disabled';
  }

  function whereLinked(gpo) {
    const { length } = linksOf(gpo.id);
    return length ? `Linked to ${policy.locations(length)}` : 'Not linked';
  }

  function detailsPane(gpo, { data }) {
    return section('Details', facts([
      ['Status', statusBadge(gpo)],
      ['Linked to', esc(whereLinked(gpo))],
      ['WMI filter', filterCell(gpo)],
      data?.owner && ['Owner', esc(data.owner)],
      ['Created', esc(stamp(gpo.created))],
      ['Modified', esc(`${stamp(gpo.changed)} (${since(gpo.changed)})`)],
      ['Computer version', esc(versionText(gpo.computerVersion, data?.sysvolComputer))],
      ['User version', esc(versionText(gpo.userVersion, data?.sysvolUser))],
      ['Computer settings', esc(halfText(gpo.hasComputer, policy.isComputerOn(gpo)))],
      ['User settings', esc(halfText(gpo.hasUser, policy.isUserOn(gpo)))],
      ['Unique ID', mono(gpo.id)],
    ]));
  }

  function linksPane(gpo) {
    const links = linksOf(gpo.id);
    const add = has('gpo.link') ? `<button type="button" class="small" data-gpo-do="link">${svg('plus')}Link to an OU</button>` : '';
    const table = listHtml('gpo-p-links', links, 'This GPO is not linked, so it does not apply anywhere.');
    return section(heading('Links', links.length), table, add);
  }

  function drawLinks(gpo) {
    drawGrid({
      id: 'gpo-p-links',
      key: 'gpo-links',
      cols: [
        {
          key: 'where',
          label: 'Linked to',
          w: 150,
          fixed: true,
          get: (link) => link.place.path,
          cell: (link) => `<span class="ell" title="${esc(link.place.path)}">${esc(link.place.name)}</span>`,
        },
        { ...ORDER, on: true },
        ...LINK_STATE,
      ],
      rows: linksOf(gpo.id),
      sort: { key: 'where', dir: 1 },
      tail: linkButton(),
    });
  }

  // the tabs that come from the GPO's report
  function reportPane({ data, problem }, html) {
    if (!policy.data.gpmc) {
      return none(NEEDS_GPMC);
    }
    if (problem) {
      return `<p class="hint problem">${esc(problem)}</p>`;
    }
    return data ? html(data) : '<div data-gpo-skel></div>';
  }

  function settingsPane(gpo, { computer, user }) {
    const off = badge('Disabled', 'amber');
    const report = `/api/gpo/${encodeURIComponent(gpo.id)}/report`;
    return section(
      heading('Computer configuration', computer.length),
      listHtml('gpo-p-comp', computer, 'No computer settings.'),
      policy.isComputerOn(gpo) ? '' : off,
    )
      + section(
        heading('User configuration', user.length),
        listHtml('gpo-p-user', user, 'No user settings.'),
        policy.isUserOn(gpo) ? '' : off,
      )
      + how(`From the GPO's settings report. Edit settings in the Group Policy Management Editor (gpmc.msc).
        <a href="${report}">Save full report</a>`);
  }

  const SETTING_COLUMNS = [
    { key: 'setting', label: 'Setting', w: 230, fixed: true, get: (setting) => setting.name, cell: (setting) => titled(setting.name) },
    { key: 'value', label: 'Value', w: 180, on: true, get: (setting) => setting.value, cell: (setting) => titled(setting.value) },
    { key: 'area', label: 'Path', w: 280, get: (setting) => setting.area, cell: (setting) => titled(setting.area, 'muted') },
  ];

  function drawSettings({ computer, user }) {
    drawGrid({ id: 'gpo-p-comp', key: 'gpo-settings', cols: SETTING_COLUMNS, rows: computer });
    drawGrid({ id: 'gpo-p-user', key: 'gpo-settings', cols: SETTING_COLUMNS, rows: user });
  }

  // --- Delegation: who it applies to, and who can change it ---
  function addTrusteeHtml() {
    if (!has('gpo.change')) {
      return '';
    }
    return `
      <div class="adder gpo-add">
        <label class="find">
          ${svg('search')}
          <input type="search" id="gpo-who-find" data-find placeholder="Add a group, user or computer"
            aria-label="Add to security filtering" autocomplete="off" spellcheck="false">
        </label>
        <div class="drop" data-drop hidden></div>
      </div>`;
  }

  function removeTrusteeButton(name) {
    if (!has('gpo.change')) {
      return '';
    }
    return `
      <button type="button" class="at-more dw-x" data-gpo-unapply="${esc(name)}" data-tip="Remove"
        aria-label="Remove ${esc(name)} from security filtering">${svg('x')}</button>`;
  }

  function appliesHtml(trustees) {
    const lines = trustees.map(({ name }) => ({ name, detail: 'Read and apply', right: removeTrusteeButton(name) }));
    const about = 'The settings in this GPO apply only to these groups, users and computers, in the locations where it is linked.';
    return section(
      heading('Security filtering', lines.length),
      how(about) + addTrusteeHtml() + (lines.length ? policy.linesHtml(lines) : none('None. This GPO does not apply to anyone.')),
    );
  }

  function delegationPane({ who, owner }) {
    const canEdit = (trustee) => trustee.denied || trustee.access in EDITS;
    const readers = who.filter((trustee) => trustee.access === 'read' && !trustee.denied);
    const editors = who.filter(canEdit);
    const readLines = readers.map(({ name }) => ({ name, detail: 'Read' }));
    const editLines = editors.map(({ name, access, denied }) => ({ name, detail: denied ? 'Denied' : EDITS[access] }));

    return appliesHtml(who.filter((trustee) => trustee.access === 'apply' && !trustee.denied))
      + (readLines.length ? section(heading('Read access', readLines.length), policy.linesHtml(readLines)) : '')
      + section(heading('Edit permissions', editLines.length), policy.linesHtml(editLines))
      + how(`Edit permissions are set on the GPO's Delegation tab in Group Policy Management.${owner ? ` Owner: ${esc(owner)}.` : ''}`);
  }

  // --- a GPO ---
  const notesKey = (gpo) => `gpo:${gpo.id}`;

  function tabsHtml(gpo, { data }) {
    const settings = data ? data.computer.length + data.user.length : 0;
    const tabs = [
      ['details', 'Details'],
      ['links', 'Links', linksOf(gpo.id).length],
      ['settings', 'Settings', settings],
      ['who', 'Delegation'],
      ['notes', 'Notes', R.notesTab.count(notesKey(gpo), () => redrawGpo(gpo.id))],
    ];
    const html = tabs.map(([key, label, number]) => `
      <a role="tab" data-gpo-tab="${key}"${tab === key ? ' aria-current="true"' : ''}>
        ${label}${number ? ` <small>${number}</small>` : ''}
      </a>`);
    return `<div class="tabs2 dw-tabs" role="tablist">${html.join('')}</div>`;
  }

  function gpoHtml(gpo) {
    const report = policy.settingsOf(gpo.id);
    const panes = {
      details: () => detailsPane(gpo, report),
      links: () => linksPane(gpo),
      settings: () => reportPane(report, (data) => settingsPane(gpo, data)),
      who: () => reportPane(report, delegationPane),
      notes: () => R.notesTab.pane(notesKey(gpo), gpo.name),
    };
    const canAct = ['gpo.change', 'gpo.link', 'gpo.delete', 'seats.actions'].some((permission) => has(permission));

    return head('policy', gpo.name, whereLinked(gpo))
      + actionsButton(canAct)
      + strip([
        ['Status', statusBadge(gpo)],
        ['Linked to', linkedCell(gpo)],
        ['WMI filter', filterCell(gpo)],
        ['Modified', esc(since(gpo.changed))],
      ])
      + tabsHtml(gpo, report)
      + panes[tab]();
  }

  function fillGpo(gpo) {
    const skeleton = panel.body.querySelector('[data-gpo-skel]');
    if (skeleton) {
      R.skeleton(skeleton, 'rows', 4);
    }
    const { data } = policy.settingsOf(gpo.id);
    if (tab === 'links') {
      drawLinks(gpo);
    } else if (tab === 'settings' && data) {
      drawSettings(data);
    }
  }

  // --- the domain or an OU ---
  function inheritanceText(place) {
    if (place.domain) {
      return 'GPOs linked to the domain apply to all objects in it, unless an OU blocks inheritance and the link is not enforced.';
    }
    return place.blocked
      ? 'Inheritance is blocked. GPOs linked higher up do not apply here unless they are enforced.'
      : 'GPOs linked higher up also apply here. GPOs linked here are applied after them and take precedence.';
  }

  function placeHtml(place) {
    return head(place.domain ? 'globe' : 'folder', place.name, place.path)
      + actionsButton(has('gpo.link'))
      + section(heading('Linked GPOs', place.links.length), listHtml('gpo-p-here', place.links, 'No linked GPOs.'))
      + section('Inheritance', how(esc(inheritanceText(place))));
  }

  function fillPlace(place) {
    drawGrid({
      id: 'gpo-p-here',
      key: 'gpo-here',
      cols: [
        { ...ORDER, fixed: true },
        { key: 'gpo', label: 'GPO', w: 160, on: true, get: (link) => nameOf(link.gpo), cell: (link) => ell(nameOf(link.gpo)) },
        ...LINK_STATE,
      ],
      rows: place.links.map((link) => ({ ...link, place })),
      sort: { key: 'order', dir: 1 },
      tail: linkButton(),
    });
  }

  // --- a WMI filter ---
  function filterHtml(filter) {
    const users = usedBy(filter);
    const lines = users.map((gpo) => ({
      name: gpo.name,
      detail: policy.statusOf(gpo)[0],
      right: svg('right', 'acc-go'),
      attr: `data-gpo-open="${esc(gpo.id)}"`,
    }));
    const unused = 'Not used by any GPO';

    return head('filter', filter.name, users.length ? `Used by ${count(users.length, 'GPO')}` : unused)
      + actionsButton(has('gpo.change'))
      + section('Details', facts([
        ['Namespace', esc(filter.space)],
        ['Query', mono(filter.query)],
        filter.queries > 1 && ['Queries', esc(`${filter.queries} (editing keeps only the first)`)],
        ['Description', filter.description ? esc(filter.description) : muted('None')],
        ['Author', filter.author ? esc(filter.author) : muted('Not set')],
        ['Modified', esc(stamp(filter.changed))],
        ['ID', mono(filter.id)],
      ]))
      + section(heading('Used by', users.length), users.length ? policy.linesHtml(lines) : none(`${unused}.`));
  }

  // --- a backup ---
  function backupHtml(backup) {
    const gpo = gpoOf(backup.gpo);
    return head('history', backup.name, `Backed up ${stamp(backup.at)}`)
      + actionsButton(has('gpo.change') && policy.data.gpmc)
      + section('Details', facts([
        ['GPO', esc(backup.name)],
        ['Backed up', esc(stamp(backup.at))],
        ['By', backup.by ? esc(R.personName(backup.by)) : muted('Not set')],
        ['Comment', backup.comment ? esc(backup.comment) : muted('None')],
        ['GPO status', gpo ? esc(`In the domain as ${gpo.name}`) : badge('Deleted', 'amber')],
        ['GPO ID', mono(backup.gpo)],
        ['Backup ID', mono(backup.id)],
      ]))
      + how('Restoring a backup restores the GPO settings. A deleted GPO is restored with its original ID. '
        + 'Links are not included in a backup and are not changed.');
  }

  // --- opening and drawing ---
  const KINDS = {
    gpos: { find: gpoOf, html: gpoHtml, fill: fillGpo },
    linked: { find: placeOf, html: placeHtml, fill: fillPlace },
    wmi: { find: filterOf, html: filterHtml },
    backups: { find: backupOf, html: backupHtml },
  };

  const openRow = () => KINDS[open.kind].find(open.id);

  function fillPanel(row) {
    const { html, fill } = KINDS[open.kind];
    panel.body.innerHTML = html(row);
    fill?.(row);
  }

  function draw() {
    if (!panel.is('gpo') || !policy.data) {
      return;
    }
    const row = openRow();
    if (row) {
      fillPanel(row);
    } else {
      panel.close();
    }
  }

  function show(kind, id) {
    open = { kind, id };
    tab = 'details';
    const row = openRow();
    if (!row) {
      return;
    }
    policy.retrySettings(id);
    // filled first, or its resize handle gets the focus
    fillPanel(row);
    panel.open('gpo', `${kind}:${id}`);
  }

  // a second click on its row closes it
  function toggle(kind, id) {
    if (panel.shows('gpo', `${kind}:${id}`)) {
      panel.close();
      return;
    }
    show(kind, id);
    policy.draw();
  }

  // its report or its notes are here
  function redrawGpo(id) {
    if (panel.shows('gpo', `gpos:${id}`)) {
      draw();
    }
  }

  panel.el.addEventListener('close', () => {
    if (R.where()[0] === 'gpo') {
      policy.draw();
    }
  });

  // --- clicks ---
  function openLinkMenu(target, line) {
    const [gpoId, dn] = line.dataset.gpoLink.split('|');
    const link = placeOf(dn)?.links.find(({ gpo }) => gpo === gpoId);
    if (link && has('gpo.link')) {
      policy.menu.openLink(target.closest('[data-gpo-link-menu]') || line, { ...link, place: placeOf(dn) });
    }
  }

  panel.el.addEventListener('click', ({ target }) => {
    if (!panel.is('gpo')) {
      return;
    }

    const find = (name) => target.closest(`[data-gpo-${name}]`);
    if (find('tab')) {
      tab = find('tab').dataset.gpoTab;
      draw();
    } else if (find('menu')) {
      policy.menu.openInPanel(find('menu'), open.kind, openRow());
    } else if (find('link')) {
      openLinkMenu(target, find('link'));
    } else if (find('open')) {
      policy.openGpo(find('open').dataset.gpoOpen);
    } else if (find('unapply')) {
      policy.trustees.askRemove(openRow(), find('unapply').dataset.gpoUnapply);
    } else if (find('do')) {
      policy.windows.link({ gpos: [openRow()] });
    }
  });

  policy.panel = {
    draw,
    redrawGpo,
    open: show,
    toggle,
    gpo: () => (isOpen('gpos') ? openRow() : null),
    // what the flask goes over while a change runs
    cover: () => (panel.is('gpo') ? panel.body : $('gpo-lib')),
  };
})();
