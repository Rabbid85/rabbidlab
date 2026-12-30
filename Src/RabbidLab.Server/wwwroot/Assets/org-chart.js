// Active Directory's org chart, a small city with a building for each person. By reporting line or by department
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say } = R;
  const { displayName } = R.directoryParts;
  const { keyOf, readUsers, buildCompany, lineOf, chainOf, openAtFirst } = R.orgPeople;
  const { placeLines, placeDepartments } = R.orgLayout;
  const stage = R.orgStage;

  const MODES = [
    ['chart', 'org', 'Reporting lines'],
    ['departments', 'users', 'By department'],
  ];

  let account = null; // the answer of /api/ad
  let company = null;
  let scene = null;
  let mode = 'chart';
  let selected = '';
  let openTeams = null; // null until it's drawn once
  let focused = ''; // only this person's reporting line shows
  let focusedTeams = new Set(); // the open teams on it
  let fitted = ''; // what the zoom was set for
  let matches = [];

  const isOpenPage = () => R.where()[0] === 'org';
  const isFocused = () => mode === 'chart' && focused !== '';
  const nodeOf = (key) => scene.nodes.find((node) => node.key === key);

  // --- drawing ---
  function countWords() {
    const { users, alone } = company;
    if (isFocused()) {
      return `Reporting line of ${displayName(company.byKey.get(focused))}`;
    }
    if (mode === 'chart' && alone) {
      return `${users.length - alone} in reporting lines · ${alone} not in a reporting line`;
    }
    return `${users.length} users`;
  }

  function drawBar() {
    $('org-tabs').innerHTML = MODES.map(([key, icon, label]) => `
      <a href="#org" data-org-mode="${key}"${mode === key ? ' aria-current="true"' : ''}>${svg(icon)}${label}</a>`).join('');
    $('org-count').textContent = countWords();
    $('org-whole').hidden = !isFocused();
    for (const button of document.querySelectorAll('#org-tools [data-org-all]')) {
      button.hidden = mode !== 'chart' || isFocused();
    }
    say('org-note', company.tops.length ? '' : 'No users have a Manager set in Active Directory, so users are shown by department. Set the Manager attribute on each user to show reporting lines.');
  }

  function placeEverybody() {
    if (mode === 'departments') {
      return placeDepartments(company);
    }
    if (isFocused()) {
      return placeLines(lineOf(company, focused), focusedTeams);
    }
    openTeams ??= openAtFirst(company);
    return placeLines(company, openTeams);
  }

  function setZoom() {
    const shown = `${mode}:${focused}`;
    if (fitted === shown) {
      stage.apply();
      return;
    }
    fitted = shown;
    if (isFocused()) {
      stage.fitAround(scene, nodeOf(focused));
    } else {
      stage.fitReadable(scene, mode === 'departments');
    }
  }

  function draw() {
    // a hidden page has no size to fit it in
    if (!company || !isOpenPage()) {
      return;
    }
    if (!company.byKey.has(focused)) {
      focused = '';
    }
    if (!company.tops.length && !focused) {
      mode = 'departments';
    }

    drawBar();
    scene = placeEverybody();
    const drawing = R.orgDraw(company, scene, { selected, hasTeamButtons: mode === 'chart' });
    $('org-stage').hidden = false;
    $('org-svg').innerHTML = `<g id="org-world">${drawing}</g>`;
    if (scene.nodes.length) {
      setZoom();
    }
  }

  function drawPanel() {
    R.panel.body.innerHTML = R.orgPanel(company, selected, isFocused() && focused === selected);
  }

  function showPanel() {
    if (company.byKey.has(selected)) {
      drawPanel();
      R.panel.open('org', selected);
    } else if (R.panel.is('org')) {
      R.panel.close();
    }
  }

  function drawAll() {
    draw();
    showPanel();
  }

  // --- going to people ---
  function select(key) {
    if (key || selected) {
      selected = key;
      drawAll();
    }
  }

  function toggleTeam(key) {
    const teams = isFocused() ? focusedTeams : openTeams;
    if (!teams.delete(key)) {
      teams.add(key);
    }
    draw();
  }

  function showLineOf(key) {
    if (!company.byKey.has(key)) {
      return;
    }
    mode = 'chart';
    focused = key;
    selected = key;
    focusedTeams = chainOf(company, key);
    fitted = '';
    drawAll();
  }

  // opens every team above them and puts them in the middle
  function reveal(key) {
    if (mode === 'chart' && !isFocused()) {
      const [, ...managers] = chainOf(company, key);
      managers.forEach((manager) => openTeams.add(manager));
    }
    selected = key;
    drawAll();

    // somebody with no manager and no reports isn't on it
    const node = nodeOf(key);
    if (node) {
      stage.centerOn(node, 0.8);
    }
  }

  // --- find ---
  const wordsIn = (user) => [user.name, user.username, user.title, user.department].join(' ').toLowerCase();

  function matchButton(user) {
    const about = [user.title, user.department].filter(Boolean).join(' · ') || user.username;
    return `
      <button type="button" class="org-match" data-org-pick="${esc(keyOf(user.dn))}">
        <b>${esc(displayName(user))}</b>
        <small>${esc(about)}</small>
      </button>`;
  }

  function find() {
    const words = $('org-find').value.toLowerCase().split(/\s+/).filter(Boolean);
    const users = words.length && company ? company.users : [];
    matches = users.filter((user) => words.every((word) => wordsIn(user).includes(word))).slice(0, 8);
    $('org-matches').hidden = !words.length;
    $('org-matches').innerHTML = matches.map(matchButton).join('') || '<p class="org-nomatch">No matches.</p>';
  }

  function pickMatch(key) {
    $('org-matches').hidden = true;
    if (mode === 'chart') {
      showLineOf(key);
    } else {
      reveal(key);
    }
  }

  $('org-find').addEventListener('input', find);
  $('org-find').addEventListener('focus', find);
  $('org-find').addEventListener('keydown', ({ key }) => {
    if (key === 'Enter' && matches.length) {
      pickMatch(keyOf(matches[0].dn));
    } else if (key === 'Escape') {
      $('org-matches').hidden = true;
    }
  });

  // --- clicks ---
  function setMode(wanted) {
    if (mode !== wanted || focused) {
      mode = wanted;
      focused = '';
      fitted = '';
      drawAll();
    }
  }

  function setAllTeams(isOpen) {
    openTeams = new Set(isOpen ? company.reports.keys() : company.tops.map(({ dn }) => keyOf(dn)));
    fitted = '';
    draw();
  }

  function showEverybody() {
    const person = focused;
    focused = '';
    fitted = '';
    draw();
    reveal(person);
  }

  function changeZoom(way) {
    if (!scene.nodes.length) {
      return;
    }
    if (way === 'fit') {
      stage.fit(scene);
    } else {
      stage.zoom(way === 'in' ? 1.25 : 0.8);
    }
  }

  function saveAs(kind) {
    $('org-export-menu').hidePopover();
    R.orgExport(kind, scene, mode === 'departments');
  }

  // what each data- on a button does with its value
  const BUTTONS = {
    'org-mode': setMode,
    'org-zoom': changeZoom,
    'org-all': (way) => setAllTeams(way === 'open'),
    'org-export': saveAs,
    'org-pick': pickMatch,
    'org-go': (key) => (isFocused() && key !== focused ? showLineOf(key) : reveal(key)),
    'org-focus': showLineOf,
    'org-open': (username) => R.adOpenUser(username),
  };

  document.addEventListener('click', (event) => {
    if (!isOpenPage() || !company) {
      return;
    }
    if (!event.target.closest('#org-matches, #org-find')) {
      $('org-matches').hidden = true;
    }
    if (event.target.closest('#org-whole')) {
      showEverybody();
      return;
    }

    for (const [name, run] of Object.entries(BUTTONS)) {
      const button = event.target.closest(`[data-${name}]`);
      if (button) {
        event.preventDefault();
        run(button.getAttribute(`data-${name}`));
        return;
      }
    }
  });

  // its X or Escape
  R.panel.el.addEventListener('close', () => {
    if (R.panel.owner === 'org' && selected) {
      selected = '';
      draw();
    }
  });

  // --- reading ---
  function hideChart() {
    $('org-stage').hidden = true;
    $('org-tools').hidden = true;
  }

  function showChart() {
    $('org-tools').hidden = false;
    draw();
  }

  async function show() {
    say('org-problem', '');
    say('org-note', '');
    $('org-setup').hidden = true;
    if (company) {
      showChart();
    } else {
      hideChart();
      R.skeleton($('org-wait'), 'tiles', 8);
    }

    try {
      if (!account?.state) {
        account = await R.directory.readInfo();
      }
      if (!account.state) {
        hideChart();
        R.serviceAccount.showCard($('org-setup'), account);
        return;
      }

      const before = JSON.stringify(company?.users);
      const users = await readUsers(60000);
      if (JSON.stringify(users) !== before) {
        company = buildCompany(users);
        showChart();
      }
    } catch (error) {
      account = null;
      say('org-problem', error.message);
    } finally {
      R.skeleton($('org-wait'), '');
    }
  }

  R.ahead(async () => {
    if (R.has('ad.view') && !company) {
      account = await R.directory.readInfo();
      if (account.state) {
        company = buildCompany(await readUsers(60000));
      }
    }
  });

  R.live({
    page: isOpenPage,
    hold: () => !company || !account?.state,
    every: 60000,
    read: () => readUsers(30000),
    now: () => company.users,
    // a sign-in changes the user too, but nothing on the chart
    key: (users) => users.map((user) => [
      user.dn,
      user.managerDn,
      user.name,
      user.username,
      user.title,
      user.department,
      user.email,
      user.office,
      user.phone,
    ]),
    draw: (users) => {
      company = buildCompany(users);
      draw();
      if (R.panel.is('org')) {
        // they can be gone from AD by now
        if (company.byKey.has(selected)) {
          drawPanel();
        } else {
          R.panel.close();
        }
      }
    },
    areas: () => [$('org-stage')],
  });

  document.addEventListener('rabbidlab:show', ({ detail: [page] }) => {
    if (page === 'org') {
      show();
    }
  });
  document.addEventListener('rabbidlab:ad', () => {
    account = null;
    if (isOpenPage()) {
      show();
    }
  });

  // --- on Overview ---
  function managerRows({ reports, byKey, managerOf, users }) {
    const people = (number) => ({ text: R.count(number, 'person', 'people'), n: number });
    const rows = [...reports]
      .map(([key, team]) => ({ id: key, name: displayName(byKey.get(key)), v: [byKey.get(key).title, people(team.length)] }))
      .sort((a, b) => b.v[1].n - a.v[1].n || a.name.localeCompare(b.name));
    const without = users.length - managerOf.size;
    if (without) {
      rows.push({ id: '', tone: 'warn', name: 'No manager set', v: ['Users without one', people(without)] });
    }
    return rows;
  }

  R.homePart('org', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'Org chart',
    icon: 'org',
    about: 'Managers, and how many people report to them',
    can: () => R.has('ad.view'),
    open: ['Org chart', '#org'],
    cols: ['Manager', 'Title', 'Reports'],
    none: 'No users yet.',
    every: 300000,
    read: async () => buildCompany(await readUsers(60000)),
    rows: managerRows,
    go: (key) => {
      if (key) {
        R.after('#org', () => company, () => showLineOf(key));
      } else {
        location.hash = '#org';
      }
    },
  });

  R.orgChart = { select, toggleTeam };
})();
