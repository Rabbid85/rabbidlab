// the Active Directory pages, #ad/<page>/<view>: reading the open list, drawing it, its ticks and its clicks
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, count, sameText, say } = R;
  const { directory } = R;
  const { pages, lists, more, open, keyOf } = directory;
  const views = R.directoryViews;
  const table = $('dir-table');

  const COLUMNS = 'rabbidlab.ad.cols.';
  const LATER_COLUMNS = { users: 'role', computers: 'role', groups: 'privileged', dcs: 'current' };

  const ticked = { users: new Set(), groups: new Set(), computers: new Set(), audit: new Set() }; // keys
  let shown = []; // the rows on screen
  let filtered = []; // what the view and the filter leave, on every page of the list
  let empty = '';
  let wanted = null; // { page, find, then }: a row to open once its list is here

  const isOnPage = () => R.where()[0] === 'ad';
  const isNotSetUp = () => Boolean(directory.info) && !directory.info.state;
  const canView = () => R.has('ad.view');

  // these came later. Whoever had picked columns by then gets them once
  function addLaterColumns() {
    for (const [page, column] of Object.entries(LATER_COLUMNS)) {
      const name = COLUMNS + page;
      const chosen = R.saved(name);
      if (Array.isArray(chosen) && !chosen.includes(column) && !R.stored(`${name}.${column}`)) {
        R.save(name, [...chosen, column]);
      }
      R.store(`${name}.${column}`, '1');
    }
  }
  addLaterColumns();

  // --- the list and the filter over it ---
  const nameOf = (row) => row.name || row.username;

  const ACTIONS = {
    w: 28,
    cell: (row, index) => `
      <div class="tr-more">
        <button type="button" class="at-more" data-row-menu="${index}" data-tip="Actions" aria-label="Actions for ${esc(nameOf(row))}">
          ${svg('dots')}
        </button>
      </div>`,
  };

  const grid = R.grid({
    el: table,
    store: 'rabbidlab.ad',
    key: () => open.page,
    cols: () => pages[open.page].cols,
    sort: () => pages[open.page].sort,
    group: () => pages[open.page].group,
    rowClass: (row) => pages[open.page].rowClass?.(row) || '',
    lead: () => (ticked[open.page] ? R.grid.tickColumn('tick', nameOf, (row) => keyOf(open.page, row)) : null),
    tail: () => (ticked[open.page] ? ACTIONS : null),
    row: (row, index) => ` tabindex="0" data-i="${index}" data-key="${esc(keyOf(open.page, row))}"`,
    empty: () => empty,
    loading: () => !lists[open.page] && !open.problem && canView(),
    redraw: draw,
  });

  const filter = R.filter.bar({
    el: $('dir-fbar'),
    store: 'rabbidlab.ad',
    key: () => open.page,
    grid: () => grid,
    noun: () => pages[open.page].nouns[1],
    rows: views.rows,
    find: (row) => pages[open.page].find(row),
    fields: () => pages[open.page].fields || null,
    redraw: draw,
  });

  // --- ticks ---
  function tickedRows() {
    const keys = ticked[open.page];
    return grid.sorted((lists[open.page] || []).filter((row) => keys.has(keyOf(open.page, row))));
  }

  function drawTicks() {
    const keys = ticked[open.page];
    $('dir-act').hidden = !keys;
    if (keys) {
      R.grid.actions($('dir-act'), keys.size, `Select ${pages[open.page].nouns[1]} first`);
      R.grid.ticks(table, 'tick', keys);
    }
  }

  function forgetGoneTicks() {
    const list = lists[open.page];
    if (ticked[open.page] && list) {
      ticked[open.page] = ticked[open.page].intersection(new Set(list.map((row) => keyOf(open.page, row))));
    }
  }

  directory.clearTicks = (page) => {
    ticked[page].clear();
    drawTicks();
  };

  // --- drawing ---
  function accountWords({ problem, account, readOnly }) {
    if (problem) {
      return `Read-only (${account} sign-in failed)`;
    }
    return readOnly ? 'Read-only (no service account)' : `Service account: ${account}`;
  }

  function drawAccount(state) {
    $('dir-acct').textContent = accountWords(state);
    $('dir-broken').hidden = !state.problem;
    if (state.problem) {
      $('dir-broken-text').textContent = `Read-only: ${state.problemText} Lists and searches still work, `
        + 'read with this server\'s computer account. Changes are unavailable until this is fixed.';
    }
  }

  function emptyWords() {
    const list = lists[open.page];
    if (list?.length) {
      return filter.any() ? 'No items match the filter.' : 'No items in this view.';
    }
    return !list && open.problem ? esc(open.problem) : 'No items found.';
  }

  function drawBanner() {
    const html = pages[open.page].banner?.() || '';
    $('dir-banner').innerHTML = html;
    $('dir-banner').hidden = !html;
  }

  function drawList() {
    const page = pages[open.page];
    const isMatch = filter.test();
    filtered = views.rows().filter(isMatch);
    empty = emptyWords();
    forgetGoneTicks();

    filter.draw();
    grid.tools($('dir-tools'), $('dir-rows'));
    table.className = `table adt ${open.page} drows${page.hasTicks ? ' picks' : ''}`;
    shown = grid.draw(filtered);
    page.drawn?.(shown);
    drawTicks();

    $('dir-more').hidden = !more[open.page];
    $('dir-more').textContent = page.cutShort || 'Only the first 1,000 results are shown.';
  }

  function draw() {
    const state = directory.info?.state;
    views.countPage(open.page);
    R.directoryTop.draw();
    $('dir-setup').hidden = Boolean(state);
    $('dir-lib').hidden = !state;
    $('dir-rail').classList.toggle('lists', Boolean(state));
    $('dir-acct-row').hidden = !state;
    if (!state) {
      $('dir-broken').hidden = true;
      R.serviceAccount.showCard($('dir-setup'), directory.info);
      return;
    }

    drawAccount(state);
    views.drawTabs();
    drawList();
    views.drawViews();
    drawBanner();
    // the side panel goes with the page it was opened on
    if (R.panel.is('ad') && !R.directoryPanel.isOn(open.page)) {
      R.panel.close();
    }
    R.directoryPanel.markOpenRow();
  }

  // before the first read: the page without its numbers, and grey rows
  function drawEmpty() {
    $('dir-lib').hidden = false;
    R.directoryTop.draw();
    views.drawTabs();
    views.drawViews();
    drawTicks();
    filter.draw();
    grid.tools($('dir-tools'), $('dir-rows'));
    R.skeleton(table, 'rows', 8);
  }

  // --- reading ---
  const underWay = {};

  // opened while it's already being read ahead, no need to ask twice
  function loadOnce(page) {
    underWay[page] ||= pages[page].load().finally(() => {
      delete underWay[page];
    });
    return underWay[page];
  }

  // after a change. Throws when it can't
  async function read(page) {
    if (!directory.info?.state || !canView()) {
      return;
    }
    if (page === 'users') {
      R.offboard.load(); // the Offboarding column, it draws the list again by itself
    }
    lists[page] = await pages[page].load();
  }

  async function reload() {
    try {
      await read(open.page);
      say('dir-problem', '');
      draw();
    } catch {
      // the list stays as it was, live updates try again
    }
  }

  async function readFirst(page) {
    if (!directory.info?.state) {
      directory.info = await directory.readInfo();
      directory.forgetLists();
    }
    if (!directory.info.state || !canView() || lists[page]) {
      return;
    }
    if (page === 'users') {
      R.offboard.load();
    }
    const list = await loadOnce(page);
    lists[page] ??= list;
  }

  async function show(page) {
    open.problem = '';
    if (!directory.info?.state || !lists[page]) {
      drawEmpty();
    }

    let problem = '';
    try {
      await readFirst(page);
    } catch (error) {
      problem = error.message;
    }
    // another page was opened while this one was read
    if (!isOnPage() || open.page !== page) {
      return;
    }
    open.problem = problem;
    if (problem) {
      say('dir-problem', problem);
    }
    R.skeleton(table, '');
    draw();
    openWanted();
  }

  // what was read last is on screen already, this brings it up to date
  async function readAgain() {
    live.now();
    const info = await directory.readInfo().catch(() => null);
    if (info && JSON.stringify(info.state) !== JSON.stringify(directory.info?.state)) {
      directory.info = info;
      if (isOnPage()) {
        draw();
      }
    }
  }

  async function refresh() {
    const { page } = open;
    try {
      lists[page] = await pages[page].load(true);
      say('dir-problem', '');
    } catch (error) {
      say('dir-problem', error.message);
    }
    if (page === open.page) {
      draw();
      R.directoryPanel.draw();
    }
  }

  function everyMs() {
    const { every } = pages[open.page];
    return typeof every === 'function' ? every() : every;
  }

  const live = R.live({
    page: () => isOnPage() && canView(),
    hold: () => isNotSetUp() || (!lists[open.page] && !open.problem),
    every: everyMs,
    async read() {
      const { page } = open;
      directory.info ||= await directory.readInfo();
      if (!directory.info.state) {
        throw new Error('Not set up.');
      }
      if (page === 'users') {
        R.offboard.load();
      }
      const list = await pages[page].load();
      return { page, list, problem: '', info: list.info || null };
    },
    now: () => ({ page: open.page, list: lists[open.page], problem: open.problem, info: lists[open.page]?.info || null }),
    draw({ page, list }) {
      const before = JSON.stringify(R.directoryPanel.current().row);
      lists[page] = list;
      if (page !== open.page) {
        return;
      }
      if (open.problem) {
        open.problem = '';
        say('dir-problem', '');
      }
      draw();
      if (JSON.stringify(R.directoryPanel.current().row) !== before) {
        R.directoryPanel.draw();
      }
    },
    areas: () => [table],
  });

  // the audit last, it's the biggest
  R.ahead(async () => {
    if (!canView()) {
      return;
    }
    directory.info ||= await directory.readInfo();
    if (!directory.info.state) {
      return;
    }
    for (const page of ['users', 'groups', 'computers', 'recycle', 'audit']) {
      const list = lists[page] || await loadOnce(page).catch(() => null);
      if (list) {
        lists[page] ??= list;
        views.countPage(page);
      }
    }
    if (isOnPage()) {
      views.drawViews();
    }
  });

  // --- opening a row from somewhere else ---
  function openWanted() {
    if (!wanted || open.page !== wanted.page || !lists[open.page]) {
      return;
    }
    const { page, find, then } = wanted;
    const row = lists[page].find(find);
    wanted = null;
    if (!row) {
      return;
    }
    R.directoryPanel.open(page, row);
    if (then === 'menu') {
      // the search window has to be gone first, or it takes the focus back
      setTimeout(() => R.panel.el.querySelector('[data-dw-more]')?.click(), 60);
    } else if (then) {
      R.directoryCommands.run(then, page, [row]);
    }
  }

  // then is a command to start on it, or menu for its Actions
  function openWhenRead(page, find, then = '') {
    wanted = { page, find, then };
    if (isOnPage() && open.page === page) {
      openWanted();
    } else {
      location.hash = `#ad/${page}`;
    }
  }

  R.adOpen = (page, key, then) => openWhenRead(page, (row) => sameText(keyOf(page, row), key), then);
  R.adOpenUser = (username) => R.adOpen('users', username);
  R.adPeek = (page, key) => directory.find(page, key) || null;
  R.adMay = R.directoryCommands.may;

  directory.openChanged = (change) => {
    openWhenRead(directory.KIND_PAGES[change.kind], (row) => sameText(row.dn, change.dn));
  };

  // it can be made from another list, that one is read when it opens
  directory.created = (page) => {
    delete lists[page];
    reload();
  };

  // --- export ---
  function exportCsv(page, rows, name) {
    const { csv } = pages[page];
    const lines = rows.map((row) => csv.map(([, get]) => get(row)));
    R.saveCsv(`${directory.info.state.domain}-${name}`, [csv.map(([heading]) => heading), ...lines]);
  }

  $('dir-export').addEventListener('click', () => exportCsv(open.page, grid.sorted(filtered), `${open.page}-${open.view}`));

  $('dir-refresh').addEventListener('click', () => {
    R.refresh($('dir-refresh'), $('dir-lib'), pages[open.page].refreshing || 'Refreshing Active Directory…', refresh);
  });

  // --- clicks on the list ---
  // a ticked row's menu is for everything that's ticked
  function menuRows(row) {
    return ticked[open.page].has(keyOf(open.page, row)) ? tickedRows() : [row];
  }

  table.addEventListener('click', (event) => {
    const isTicked = ticked[open.page] ? R.grid.tick(event, table, 'tick', ticked[open.page]) : null;
    if (isTicked !== null) {
      drawTicks();
      return;
    }

    const dots = event.target.closest('[data-row-menu]');
    const row = event.target.closest('[data-i]');
    if (dots) {
      R.directoryMenu.openUnder(dots, open.page, menuRows(shown[Number(dots.dataset.rowMenu)]), { alignRight: true });
    } else if (row) {
      R.directoryPanel.toggle(open.page, shown[Number(row.dataset.i)]);
    }
  });

  table.addEventListener('contextmenu', (event) => {
    const line = ticked[open.page] && event.target.closest('[data-i]');
    if (!line) {
      return;
    }
    event.preventDefault();
    // from the keyboard there's no pointer
    const box = line.getBoundingClientRect();
    R.directoryMenu.openAt({
      x: event.clientX || box.left + 40,
      y: event.clientY || box.bottom,
      page: open.page,
      rows: menuRows(shown[Number(line.dataset.i)]),
    });
  });

  table.addEventListener('keydown', (event) => {
    if ((event.key === 'Enter' || event.key === ' ') && event.target.matches('[data-i]')) {
      event.preventDefault();
      R.directoryPanel.toggle(open.page, shown[Number(event.target.dataset.i)]);
    }
  });

  $('dir-act').addEventListener('click', () => R.directoryMenu.openUnder($('dir-act'), open.page, tickedRows()));

  // --- what happens elsewhere ---
  // an undo or an offboarding can touch any list
  function changedElsewhere() {
    for (const page of Object.keys(lists)) {
      if (page !== open.page) {
        delete lists[page];
      }
    }
    R.directoryMembership.forget();
    R.directoryHistory.readAgain();
    live.now();
  }

  document.addEventListener('rabbidlab:offboarded', changedElsewhere);
  document.addEventListener('rabbidlab:undone', () => {
    R.directoryAttributes.forget();
    changedElsewhere();
  });

  R.offboard.onChange(() => {
    if (open.page === 'users' && lists.users) {
      draw();
    }
    if (R.directoryPanel.isOn('users')) {
      R.directoryPanel.draw();
    }
  });

  document.addEventListener('rabbidlab:ad', () => {
    if (isOnPage()) {
      show(open.page);
    } else {
      R.directoryTop.draw();
    }
  });

  // --- showing ---
  let lastPage = ''; // '' while another part of the app is open

  document.addEventListener('rabbidlab:show', ({ detail: [name, , [page, view]] }) => {
    if (name !== 'ad') {
      lastPage = '';
      return;
    }
    const isNew = lastPage !== page;
    lastPage = page;
    open.page = page in pages ? page : 'users';
    open.view = views.find(view).key;
    say('dir-note', '');
    if (isNew) {
      // columns, sort and filter stay, what was typed doesn't
      filter.forget();
      open.tab = '';
      say('dir-problem', '');
    }

    const isKept = Boolean(lists[open.page]) && Boolean(directory.info?.state);
    show(open.page);
    if (isNew && isKept) {
      readAgain();
    }
  });

  Object.assign(directory, { read, reload, draw, drawBanner, exportCsv, openWhenRead });
})();
