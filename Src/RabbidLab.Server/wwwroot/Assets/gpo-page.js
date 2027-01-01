// the Group Policy page: reading it, the numbers and views, the open list, its ticks and what New makes
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, say, stat, toast } = R;
  const policy = R.groupPolicy;
  const { VIEWS, LISTS } = policy;
  const table = $('gpo-table');

  const HALF_A_MINUTE = 30000;
  const NEEDS_RESTART = 'Group Policy Management is installed. Restart this server to finish the installation and enable '
    + 'GPO settings, new GPOs, copy, delete and backup.';
  const NOT_INSTALLED = 'Group Policy Management is not installed on this server. GPO settings, security filtering, new GPOs, '
    + 'copy, delete and backup require it. Links, names, status and WMI filters work without it.';

  const picked = new Set(); // ticked rows of the open list
  let wanted = ''; // a GPO another page asked for, until it's read

  const isOnPage = () => R.where()[0] === 'gpo';
  const list = () => LISTS[policy.list];
  const isNotSetUp = () => Boolean(policy.directory) && !policy.directory.state;

  const grid = R.grid({
    el: table,
    store: 'rabbidlab.gpo',
    key: () => policy.list,
    cols: () => list().cols,
    sort: () => list().sort,
    lead: () => (list().canTick() ? R.grid.tickColumn('gpoTick', (row) => row.name, (row) => list().key(row)) : null),
    row: (row) => ` data-gpo-row="${esc(list().key(row))}"`,
    empty: () => (policy.problem ? 'Could not load Group Policy.' : 'No items.'),
    loading: () => !policy.data && !policy.problem,
    redraw: draw,
    picked: () => tickedRows().length,
    clear() {
      picked.clear();
      drawTicks();
    },
  });

  const filterBar = R.filter.bar({
    el: $('gpo-fbar'),
    store: 'rabbidlab.gpo',
    key: () => policy.list,
    grid: () => grid,
    noun: () => list().noun,
    rows: () => list().rows(),
    redraw: draw,
  });

  const shownRows = () => list().rows().filter(filterBar.test());

  // --- the top and the left side ---
  // null while it's being read, a dash when it couldn't be
  function numberOf(test) {
    if (policy.data) {
      return policy.data.gpos.filter(test).length;
    }
    return policy.problem || isNotSetUp() ? '—' : null;
  }

  function drawNumbers() {
    const testOf = (key) => VIEWS.find((view) => view.key === key).test;
    $('gpo-stats').innerHTML = stat(numberOf(testOf('all')), 'GPOs')
      + stat(numberOf(testOf('linked')), 'Linked')
      + stat(numberOf(testOf('unlinked')), 'Not linked')
      + stat(numberOf(testOf('recent')), 'Modified this week');
  }

  function viewLink({ key, label, test, tone }) {
    const number = policy.data ? policy.data.gpos.filter(test).length : '';
    return `
      <a href="#gpo/gpos/${key}"${key === policy.view ? ' aria-current="page"' : ''}>
        <span class="nm">${esc(label)}</span>
        <small class="${number && tone ? `tone ${tone}` : ''}">${number}</small>
      </a>`;
  }

  function drawRail() {
    for (const link of $('gpo-rail').querySelectorAll('[data-gpo]')) {
      if (link.dataset.gpo === policy.list) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
    }
    $('gpo-views').innerHTML = policy.list === 'gpos' ? VIEWS.map(viewLink).join('') : '';

    const { data } = policy;
    $('gpo-n-gpos').textContent = data ? data.gpos.length : '';
    $('gpo-n-linked').textContent = data ? data.places.length : '';
    $('gpo-n-wmi').textContent = data ? data.filters.length : '';
    $('gpo-n-backups').textContent = data ? data.backups.length : '';
  }

  // --- New: what the open list holds, and the rest under its arrow ---
  const makers = () => Object.values(LISTS).filter(({ make }) => make.can());
  const makerHere = () => (list().make.can() ? list() : makers()[0]);

  function drawNew() {
    const maker = makerHere();
    for (const id of ['gpo-new', 'gpo-new-more']) {
      $(id).hidden = !maker;
      $(id).disabled = !policy.data;
    }
    if (maker) {
      R.newLabel($('gpo-new'), maker.icon, maker.make.label);
    }
  }

  function openMakeMenu() {
    const items = makers().map(({ icon, make }) => ({ label: make.label, icon, run: make.run }));
    // a backup makes nothing new, it gets a line above it
    const backup = makers().indexOf(LISTS.backups);
    if (backup > 0) {
      items.splice(backup, 0, '-');
    }
    R.picker.menu($('gpo-new'), items, { key: 'gpo.new' });
  }

  $('gpo-new').addEventListener('click', () => makerHere().make.run());
  $('gpo-new-more').addEventListener('click', openMakeMenu);

  // --- the list ---
  const rowsOf = (keys) => list().rows().filter((row) => keys.has(list().key(row)));
  const tickedRows = () => rowsOf(picked);

  function drawTicks() {
    const button = $('gpo-act');
    button.hidden = !list().canTick() || !policy.data;
    R.grid.actions(button, tickedRows().length, `Select ${list().noun} first`);
    R.grid.ticks(table, 'gpoTick', picked);
    grid.recount();
  }

  function drawNote() {
    const needsIt = policy.list === 'gpos' || policy.list === 'backups';
    $('gpo-note').hidden = !policy.data || policy.data.gpmc || !needsIt;
    if ($('gpo-note').hidden) {
      return;
    }
    if (R.gpmcWaiting()) {
      $('gpo-note').textContent = NEEDS_RESTART;
      return;
    }
    const install = has('gpo.change') ? ' <button type="button" class="linkish" data-install-gpmc>Install…</button>' : '';
    $('gpo-note').innerHTML = esc(NOT_INSTALLED) + install;
  }

  function markOpenRow() {
    for (const row of table.querySelectorAll('[data-gpo-row]')) {
      row.classList.toggle('dw-on', panel.shows('gpo', `${policy.list}:${row.dataset.gpoRow}`));
    }
  }

  function draw() {
    $('gpo-setup').hidden = !isNotSetUp();
    if (isNotSetUp()) {
      R.serviceAccount.showCard($('gpo-setup'), policy.directory);
    }
    drawNumbers();
    drawRail();
    drawNew();
    filterBar.draw();
    grid.tools($('gpo-tools'), $('gpo-rows'));
    say('gpo-problem', policy.problem);
    drawNote();

    if (policy.data || policy.problem) {
      grid.draw(shownRows());
    } else {
      R.skeleton(table, 'rows', 6);
    }
    drawTicks();
    markOpenRow();
  }

  table.addEventListener('click', (event) => {
    const isTicked = R.grid.tick(event, table, 'gpoTick', picked);
    if (isTicked !== null) {
      drawTicks();
      return;
    }
    const row = event.target.closest('[data-gpo-row]');
    if (row) {
      policy.panel.toggle(policy.list, row.dataset.gpoRow);
    }
  });

  const openActions = (place, keys) => policy.menu.openRows(place, policy.list, rowsOf(keys));
  $('gpo-act').addEventListener('click', () => openActions($('gpo-act'), picked));
  R.grid.rightClick(table, 'gpoTick', () => picked, openActions);

  $('gpo-export').addEventListener('click', () => grid.csv(grid.sorted(shownRows()), `group-policy-${policy.list}`));

  // --- reading ---
  async function load() {
    await policy.read();
    draw();
    policy.panel.draw();
    openWanted();
  }

  async function changed(said, more = '') {
    toast(said, more);
    await load();
  }

  const live = R.live({
    page: () => isOnPage() && has('gpo.view'),
    hold: () => !policy.directory?.state || policy.isReading() || policy.isChanging(),
    every: HALF_A_MINUTE,
    read: () => R.get('/api/gpo'),
    // null after a failed read, so the next one that works is drawn
    now: () => (policy.problem ? null : policy.data),
    draw(data) {
      policy.replaceData(data);
      draw();
      policy.panel.draw();
    },
    areas: () => [table],
  });

  $('gpo-refresh').addEventListener('click', () => {
    R.refresh($('gpo-refresh'), $('gpo-lib'), 'Refreshing Group Policy…', () => {
      policy.forgetAllSettings();
      return load();
    });
  });

  // set up, disconnected, or GPMC was just installed
  function readAgain() {
    policy.forget();
    if (isOnPage()) {
      load();
    }
  }

  document.addEventListener('rabbidlab:ad', readAgain);
  document.addEventListener('rabbidlab:gpmc', readAgain);

  R.ahead(async () => {
    if (has('gpo.view') && !policy.data) {
      await load();
    }
  });

  // --- showing ---
  function showList(name, view = 'all') {
    if (name !== policy.list) {
      picked.clear();
    }
    policy.list = name;
    policy.view = view;
  }

  document.addEventListener('rabbidlab:show', ({ detail: [page, , [name, view] = []] }) => {
    if (page !== 'gpo') {
      return;
    }
    const next = name in LISTS ? name : 'gpos';
    if (next !== policy.list && panel.is('gpo')) {
      panel.close();
    }
    const isView = next === 'gpos' && VIEWS.some(({ key }) => key === view);
    showList(next, isView ? view : 'all');
    draw();

    if (policy.data) {
      openWanted();
      live.now();
    } else {
      load();
    }
  });

  // from a filter it's used by, a computer it applied to, or once it's made
  function openGpo(id) {
    if (!isOnPage() || policy.list !== 'gpos') {
      showList('gpos');
      location.hash = '#gpo';
    }
    policy.panel.open('gpos', id);
    draw();
  }

  function openWanted() {
    if (wanted && policy.gpoOf(wanted)) {
      const id = wanted;
      wanted = '';
      openGpo(id);
    }
  }

  R.openGpo = (id) => {
    wanted = id.toUpperCase();
    location.hash = '#gpo';
  };

  function exportRows(rows) {
    grid.csv(grid.sorted(rows), `group-policy-${policy.list}-selected`);
  }

  Object.assign(policy, { load, changed, draw, openGpo, exportRows });
})();
