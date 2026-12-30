// Roles and people (#settings/people): its lists down the left with their views, the filter bar and the open list
(() => {
  const R = window.RabbidLab;
  const { $, esc, count, people } = R;
  const { isEnded, tierName } = people;

  const EXPAND = 'rabbidlab.people.expand';

  let open = 'roles';
  let isHere = false;
  let hasFailed = false; // the last read didn't work, draw the next one that does
  let isExpanded = R.stored(EXPAND) === '1';

  // --- the lists and their views ---
  const everything = (label) => ({ key: 'all', label, test: () => true });

  function tierViews() {
    const tiers = [...new Set(people.data.roles.map((role) => role.tier))].sort();
    return tiers.map((tier) => ({ key: `t${tier}`, label: tierName(tier), test: (role) => role.tier === tier }));
  }

  function signInViews() {
    const { company } = people.data;
    if (!company) {
      return [];
    }
    const isCompany = (row) => row.person?.signIn === 'company';
    return [
      { key: 'password', label: R.signWith.name(company, 'password'), test: (row) => !isCompany(row) },
      { key: 'company', label: company.name, test: isCompany },
    ];
  }

  // tone is the color of the count, view the one it's on
  const lists = {
    roles: {
      noun: 'roles',
      view: 'all',
      rows: () => people.data.roles,
      views: () => [everything('All roles'), ...tierViews()],
    },
    assignments: {
      noun: 'assignments',
      view: 'all',
      rows: () => (isExpanded ? people.withPeople(people.assignments()) : people.assignments()),
      views: () => [
        everything('All assignments'),
        { key: 'dated', label: 'With an end date', test: (row) => !!row.member?.ends && !isEnded(row.member), tone: 'amber' },
        { key: 'ended', label: 'Ended', test: (row) => isEnded(row.member) },
        { key: 'groups', label: 'To groups', test: (row) => row.kind === 'group' },
      ],
    },
    people: {
      noun: 'people',
      view: 'all',
      rows: people.domainPeople,
      views: () => [
        everything('Everyone'),
        { key: 'admins', label: 'Administrators', test: (row) => row.isAdmin },
        ...signInViews(),
        { key: 'nomfa', label: 'No MFA', test: (row) => !row.person?.mfa, tone: 'amber' },
      ],
    },
    local: {
      noun: 'local accounts',
      view: 'all',
      rows: people.localAccounts,
      views: () => [everything('All local accounts')],
    },
  };

  function openView() {
    const views = lists[open].views();
    return views.find((view) => view.key === lists[open].view) || views[0];
  }

  const viewRows = () => lists[open].rows().filter(openView().test);

  const filterBar = R.filter.bar({
    el: $('pp-fbar'),
    store: 'rabbidlab.people',
    key: () => open,
    grid: () => R.peopleLists.grid(open),
    noun: () => lists[open].noun,
    rows: () => (people.data ? viewRows() : []),
    redraw: () => draw(),
  });

  // --- drawing ---
  function viewLink({ key, label, test, tone }, rows) {
    const number = rows.filter(test).length;
    const isOpen = key === openView().key ? ' aria-current="page"' : '';
    return `<a href="#" data-ppview="${key}"${isOpen}><span class="nm">${esc(label)}</span><small class="${number && tone ? `tone ${tone}` : ''}">${number}</small></a>`;
  }

  function drawNav() {
    for (const [name, list] of Object.entries(lists)) {
      const rows = list.rows();
      // people under a group aren't assignments
      $(`pp-n-${name}`).textContent = rows.filter((row) => !row.via).length;
      const views = name === open ? list.views() : [];
      const links = views.length > 1 ? views.map((view) => viewLink(view, rows)) : [];
      $('pp-nav').querySelector(`[data-ppkids="${name}"]`).innerHTML = links.join('');
    }
  }

  function draw() {
    if (!people.data) {
      return;
    }
    people.forget();
    drawNav();
    filterBar.draw();
    R.peopleLists.draw(open, viewRows().filter(filterBar.test()));
    R.peoplePanel.markRows();
  }

  function redrawPanel() {
    if (!R.panel.is('people')) {
      return;
    }
    if (R.panel.key.startsWith('r:')) {
      R.rolePanel.redraw();
    } else {
      R.peoplePanel.redraw();
    }
  }

  function drawCount() {
    $('rail-roles').textContent = people.data.roles.length;
  }

  // --- the address ---
  const OLD_NAMES = { soon: 'assignments', groups: 'assignments' };

  // links to #settings/people/role/<id> open that role
  function show() {
    const [name, id, part] = R.where()[2];
    const asked = OLD_NAMES[name] || (lists[name] ? name : 'roles');
    if (asked !== open && R.panel.is('people')) {
      R.panel.close();
    }
    open = asked;

    for (const pane of document.querySelectorAll('#set-people [data-pppane]')) {
      pane.hidden = pane.dataset.pppane !== open;
    }
    for (const link of $('pp-nav').querySelectorAll('[data-pptab]')) {
      if (link.dataset.pptab === open) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
    }
    $('pp-rule').textContent = `You are in tier ${people.data.me.tier}. A role can be changed only by someone in a higher tier. `
      + 'The same goes for giving the role to someone, and for resetting the passwords and MFA of the people who have it.';
    draw();

    const role = name === 'role' && people.role(decodeURIComponent(id || ''));
    if (role) {
      R.rolePanel.open(role, { display: 'name', members: 'who' }[part] || 'can');
      history.replaceState(null, '', '#settings/people');
    } else {
      redrawPanel();
    }
  }

  // --- reading ---
  function drawAgain() {
    hasFailed = false;
    people.problem('');
    drawCount();
    if (isHere) {
      show();
    }
  }

  async function refresh() {
    try {
      await people.read();
    } catch (error) {
      hasFailed = true;
      people.problem(error.message);
      return;
    }
    drawAgain();
  }

  // the page has Settings to itself, name and all
  function takeSettings(isOn) {
    $('page-settings').classList.toggle('pp-own', isOn);
    $('pp-nav').hidden = !isOn;
    $('page-settings').querySelector('.page-head h1').textContent = isOn ? 'Roles and people' : 'Settings';
  }

  document.addEventListener('rabbidlab:show', (e) => {
    const [page, sub] = e.detail;
    const wasHere = isHere;
    isHere = page === 'settings' && sub === 'people' && R.has('access.view');
    takeSettings(isHere);
    if (!isHere) {
      return;
    }
    if (wasHere && people.data) {
      show();
    } else {
      refresh();
    }
  });

  // just for the count in the rail
  document.addEventListener('rabbidlab:me', () => {
    if (R.has('access.view') && !isHere) {
      refresh();
    }
  });

  // the lists and an open role name the groups and policies
  document.addEventListener('rabbidlab:groups', () => {
    if (isHere && people.data) {
      draw();
      redrawRole();
    }
  });
  document.addEventListener('rabbidlab:policies', () => {
    if (isHere && people.data) {
      redrawRole();
    }
  });

  function redrawRole() {
    if (R.rolePanel.shown() && !R.rolePanel.hasChanges()) {
      R.rolePanel.redraw();
    }
  }

  const windows = ['give-dialog', 'newrole-dialog', 'local-dialog', 'password-dialog'];

  R.live({
    page: () => isHere,
    hold: () => R.rolePanel.hasChanges() || windows.some((id) => $(id).open) || R.signWith.busy(),
    every: 10000,
    read: () => R.get('/api/roles'),
    now: () => (hasFailed ? null : people.data),
    draw: (answer) => {
      people.setData(answer);
      drawAgain();
    },
    areas: () => ['pp-roles-table', 'ppl-table', 'pp-people-table', 'pp-local-table'].map($),
  });

  people.whenChanged(refresh);
  R.peopleLists.onRedraw(draw);

  // --- clicks ---
  function openRow({ ppRow, ppRrow, ppPerson }) {
    if (ppRow) {
      R.peoplePanel.openRow(R.peopleLists.row(ppRow));
      return;
    }

    const key = ppRrow ? `r:${ppRrow}` : `p:${ppPerson}`;
    if (R.panel.shows('people', key)) {
      R.panel.close();
    } else if (ppRrow) {
      R.rolePanel.open(people.role(ppRrow));
    } else {
      R.peoplePanel.openPerson(...R.peoplePanel.splitKey(ppPerson));
    }
  }

  const ROW = '[data-pp-row], [data-pp-rrow], [data-pp-person]';

  $('set-people').addEventListener('click', (e) => {
    const row = !e.target.closest('.tk, button, a, input') && e.target.closest(ROW);
    if (row) {
      openRow(row.dataset);
    }
  });

  $('set-people').addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && e.target.matches(ROW)) {
      openRow(e.target.dataset);
    }
  });

  $('pp-nav').addEventListener('click', (e) => {
    const link = e.target.closest('[data-ppview]');
    if (link) {
      e.preventDefault();
      lists[open].view = link.dataset.ppview;
      draw();
    }
  });

  $('ppl-expand').checked = isExpanded;
  $('ppl-expand').addEventListener('change', (e) => {
    isExpanded = e.target.checked;
    R.store(EXPAND, isExpanded ? '1' : '0');
    draw();
  });

  $('ppl-preview').addEventListener('click', () => R.preview.choose($('ppl-preview'), '#overview'));

  // --- Overview ---
  function homeRow({ id, name, members }) {
    const time = (member) => Date.parse(member.added || 0);
    const last = members.toSorted((a, b) => time(b) - time(a))[0];
    const some = members.length ? count(members.length, 'member') : 'Nobody';
    return {
      id,
      name,
      v: [
        { text: id === 'user' ? 'Everyone' : some, n: members.length },
        last ? last.display || last.name : '',
        last?.added ? { at: last.added } : '',
      ],
    };
  }

  R.homePart('roles', {
    group: 'Settings',
    title: 'Roles and people',
    icon: 'user',
    about: 'Each role, and who was added last',
    can: () => R.has('access.view'),
    open: ['Roles and people', '#settings/people'],
    cols: ['Role', 'People', 'Added last', 'When'],
    none: 'No roles yet.',
    every: 60000,
    read: () => R.get('/api/roles'),
    rows: (answer) => answer.roles.map(homeRow),
    go: (id) => {
      location.hash = `#settings/people/role/${encodeURIComponent(id)}`;
    },
  });
})();
