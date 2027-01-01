// Connected apps: the page with both lists, and its part on Overview
(() => {
  const R = window.RabbidLab;
  const A = R.connectedApps;
  const { $, esc, get, has, listed, nameCell, muted, badge, panel, toMs } = R;

  let tab = 'apps';

  // --- the apps ---
  const number = (value) => `<span class="num">${value}</span>`;
  const rulesFor = (app) => A.data().rules.filter((rule) => rule.to.some((target) => target.app === app.id));

  const APP_COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 220,
      fixed: true,
      get: (app) => app.name,
      cell: (app) => R.pictureCell(A.appPicture(app), app.name),
    },
    { key: 'kind', label: 'Connected through', w: 170, on: true, get: (app) => app.kindName },
    { key: 'state', label: 'Status', w: 140, on: true, get: (app) => A.statusOf(app).text, cell: A.statusBadge },
    {
      key: 'matched',
      label: 'Accounts matched',
      w: 150,
      on: true,
      get: (app) => A.accountsIn(app, 'matched'),
      text: A.matchedText,
      cell: (app) => number(A.matchedText(app)),
    },
    {
      key: 'groups',
      label: 'Groups and roles',
      w: 140,
      on: true,
      get: (app) => app.groups.length,
      cell: (app) => number(app.groups.length),
    },
    {
      key: 'rules',
      label: 'Access rules',
      w: 120,
      on: true,
      get: (app) => rulesFor(app).length,
      cell: (app) => number(rulesFor(app).length),
    },
    {
      key: 'sync',
      label: 'Last sync',
      w: 150,
      on: true,
      get: (app) => (app.lastSync ? toMs(app.lastSync) : 0),
      text: A.lastSyncText,
      cell: (app) => muted(A.lastSyncText(app)),
    },
  ];

  // --- the rules ---
  // "Help desk: Agents and Editors · Wiki: Readers"
  const givesText = (rule, join) => A.gives(rule).map(({ app, names }) => `${app.name}: ${join(names)}`).join(' · ');

  function changesColumn(key, label, width, ...kinds) {
    const waiting = (rule) => A.changesOf(rule, ...kinds).length;
    return {
      key,
      label,
      w: width,
      on: true,
      get: waiting,
      cell: (rule) => (waiting(rule) ? badge(waiting(rule), 'amber') : muted('None')),
    };
  }

  const RULE_COLUMNS = [
    { key: 'ad', label: 'Members of', w: 200, fixed: true, get: (rule) => rule.adName, cell: (rule) => nameCell('users', rule.adName) },
    {
      key: 'gives',
      label: 'Get',
      w: 360,
      on: true,
      get: (rule) => givesText(rule, (names) => names.join(', ')),
      cell: (rule) => R.ell(givesText(rule, listed)),
    },
    { key: 'mode', label: 'Given', w: 140, on: true, get: (rule) => (rule.mode === 'auto' ? 'Automatically' : 'After approval') },
    { key: 'people', label: 'People', w: 90, on: true, get: (rule) => rule.people, cell: (rule) => number(rule.people) },
    changesColumn('wait', 'Waiting', 100, 'add', 'create'),
    changesColumn('hand', 'Given by hand', 130, 'drift'),
  ];

  // --- both lists ---
  function makeList({ table, key, sort, columns, nameOf, empty, rows, panelKind, open, menu }) {
    let made = null;

    function grid() {
      made ||= R.grid({
        el: $(table),
        key,
        sort: { key: sort, dir: 1 },
        lead: () => (A.canManage() ? R.grid.tickColumn('apTick', nameOf) : null),
        cols: columns,
        row: (row) => ` data-row="${esc(row.id)}"`,
        empty: () => empty,
        loading: () => !A.data(),
        redraw: draw,
        picked: () => ticked.rows().length,
        clear: () => ticked.clear(),
      });
      return made;
    }

    const ticked = R.tickedList({
      table: $(table),
      attr: 'apTick',
      grid,
      rows,
      file: key === 'apps' ? 'connected-apps' : 'access-rules',
      changed: drawActions,
      menu,
      open: (id) => {
        if (panel.shows(panelKind, id)) {
          panel.close();
        } else {
          open(id);
        }
      },
    });
    return { grid, ticked, rows };
  }

  const LISTS = {
    apps: makeList({
      table: 'ap-list',
      key: 'apps',
      sort: 'name',
      columns: APP_COLUMNS,
      nameOf: (app) => app.name,
      empty: 'No apps are connected yet. Select Connect an app to add one.',
      rows: () => A.data()?.apps || [],
      panelKind: 'app',
      open: (id) => A.openApp(A.findApp(id)),
      menu: openAppMenu,
    }),
    rules: makeList({
      table: 'ap-rules',
      key: 'apprules',
      sort: 'ad',
      columns: RULE_COLUMNS,
      nameOf: (rule) => rule.adName,
      empty: 'No access rules yet. Select Add a rule, or Give access on an app.',
      rows: () => A.data()?.rules || [],
      panelKind: 'aprule',
      open: (id) => A.openRule(A.findRule(id)),
      menu: openRuleMenu,
    }),
  };

  // --- drawing ---
  function drawNumbers() {
    const { apps, plan } = A.data();
    const people = new Set(apps.flatMap((app) => app.accounts.map((account) => account.user).filter(Boolean)));
    const needAttention = apps.filter((app) => ['red', 'amber'].includes(A.statusOf(app).tone));
    $('ap-n-apps').textContent = apps.length;
    $('ap-n-people').textContent = people.size;
    $('ap-n-diff').textContent = plan.length;
    R.num($('ap-n-bad'), needAttention.length, true);
    $('rail-apps').textContent = apps.length || '';
  }

  function drawActions() {
    const { grid, ticked } = LISTS[tab];
    R.grid.actions($('ap-acts'), ticked.rows().length, 'Select rows first');
    grid().recount();
  }

  function drawButtons() {
    const { apps, plan } = A.data();
    const isRules = tab === 'rules';
    $('ap-new').hidden = !A.canManage() || isRules;
    $('ap-rule').hidden = !A.canManage() || !isRules || !apps.length;
    $('ap-acts').hidden = !A.canManage();
    $('ap-review').hidden = !plan.length;

    const toReview = plan.filter((change) => change.kind !== 'blocked').length;
    const counter = $('ap-review').querySelector('.cnt');
    counter.hidden = !toReview;
    counter.textContent = toReview;
  }

  function drawTabs() {
    const { apps, rules } = A.data();
    for (const link of $('ap-tabs').querySelectorAll('[data-ap-tab]')) {
      if (link.dataset.apTab === tab) {
        link.setAttribute('aria-current', 'true');
      } else {
        link.removeAttribute('aria-current');
      }
    }
    $('ap-t-apps').textContent = apps.length;
    $('ap-t-rules').textContent = rules.length;
    $('ap-list').hidden = tab !== 'apps';
    $('ap-rules').hidden = tab !== 'rules';
  }

  function draw() {
    if (!A.data()) {
      return;
    }
    drawNumbers();
    if (!A.isOpen()) {
      return;
    }
    drawTabs();
    drawButtons();
    const { grid, ticked, rows } = LISTS[tab];
    grid().tools($('ap-tools'), $('ap-rows'));
    grid().draw(rows());
    ticked.draw();
  }

  A.onRead(draw);

  // --- clicks ---
  $('ap-tabs').addEventListener('click', ({ target }) => {
    const next = target.closest('[data-ap-tab]')?.dataset.apTab;
    if (!next || next === tab) {
      return;
    }
    LISTS[tab].ticked.picked.clear();
    tab = next;
    if (panel.is('app') || panel.is('aprule')) {
      panel.close();
    }
    draw();
  });

  const APP_ACTIONS = {
    sync: A.sync,
    pause: (apps) => A.pause(apps, true),
    resume: (apps) => A.pause(apps, false),
    remove: A.removeApps,
  };

  function openRuleMenu(place, rules) {
    LISTS.rules.ticked.openActions(place, rules, {
      last: [{ act: 'delete', label: 'Delete…', hint: String(rules.length), danger: true }],
      pick: () => A.deleteRules(rules),
    });
  }

  function openAppMenu(place, apps) {
    LISTS.apps.ticked.openActions(place, apps, {
      first: [
        { act: 'sync', label: 'Sync now' },
        { act: 'pause', label: 'Pause sync' },
        { act: 'resume', label: 'Resume sync' },
      ],
      last: [{ act: 'remove', label: 'Remove…', hint: String(apps.length), danger: true }],
      pick: (action) => APP_ACTIONS[action](apps),
    });
  }

  $('ap-acts').addEventListener('click', () => LISTS[tab].ticked.openMenu($('ap-acts')));

  $('ap-new').addEventListener('click', () => A.openConnect());
  $('ap-rule').addEventListener('click', () => A.openGive());
  $('ap-review').addEventListener('click', () => A.openReview());

  // --- reading it ---
  document.addEventListener('rabbidlab:show', ({ detail }) => {
    if (detail[0] !== 'apps') {
      return;
    }
    if (A.data()) {
      draw();
    } else {
      R.skeleton($('ap-list'), 'grid', 4, { cols: 6 });
    }
    A.load();
  });

  // the server syncs by itself too
  R.live({
    page: A.isOpen,
    every: 30000,
    read: () => get('/api/apps'),
    now: A.data,
    draw: A.take,
    areas: () => [$('ap-list'), $('ap-rules')],
  });

  // the sidebar shows how many there are
  document.addEventListener('rabbidlab:me', () => {
    if (has('apps.view') && !A.data()) {
      A.load();
    }
  });

  // --- Overview ---
  const HOME_TONES = { red: 'bad', amber: 'warn' };

  R.homePart('apps', {
    group: 'Apps',
    title: 'Connected apps',
    icon: 'plug',
    about: 'Each app, and when it last synced',
    can: () => has('apps.view'),
    open: ['Connected apps', '#apps'],
    cols: ['App', 'Status', 'Accounts matched', 'Last sync'],
    none: 'No apps are connected yet.',
    every: 60000,
    read: () => get('/api/apps'),
    rows: (answer) => answer.apps.map((app) => {
      const status = A.statusOf(app);
      return {
        id: app.id,
        tone: HOME_TONES[status.tone] || '',
        name: app.name,
        v: [status.text, A.matchedText(app), app.lastSync ? { at: app.lastSync } : 'Never'],
      };
    }),
    go: (id) => R.after('#apps', () => A.findApp(id), () => A.openApp(A.findApp(id))),
  });
})();
