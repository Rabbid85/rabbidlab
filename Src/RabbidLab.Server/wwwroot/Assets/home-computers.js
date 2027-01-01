// Overview: the computers and how they are. a line of What needs you filters them, or puts its own list in their place
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const D = R.devices;
  const { ISSUES, STATES } = O;
  const { $, esc, svg, has, since, panel } = R;

  const SIDE_ROWS = 8;
  const ORDER = { bad: 0, warn: 1, off: 2, ok: 3 }; // worst first
  const LESS = ['health', 'group', 'seen'];
  const LESS_WAITING = ['group', 'when', 'about', 'kind', 'vendor'];
  const FIXES = Object.keys(ISSUES).filter((key) => ISSUES[key].fix);

  // issue: a tone or a problem, the list shows only those. waiting: the alerts, checks or devices in its place
  const middle = { issue: '', waiting: '' };
  const ticked = new Set();
  const waitingTicked = new Set();
  let isFixAsked = false;
  let grid = null;
  let filter = null;
  let waitingList = null;
  let columns = [];

  const page = $('hm');
  const pieceOf = (name) => page.querySelector(`[data-hm="${name}"]`);
  const isListed = (row) => !middle.issue || row.tone === middle.issue || row.issues.includes(middle.issue);
  const listedRows = () => O.computers.filter(isListed);
  const matchingRows = () => listedRows().filter(filter.test());
  const rowsOf = (ids) => O.computers.filter((row) => ids.has(row.id));
  const tickedComputers = () => rowsOf(ticked).map((row) => row.computer);
  const healthOf = (row) => STATES[row.tone];
  const issuesOrHealth = (row) => O.issueWords(row) || healthOf(row);
  const groupOf = (row) => R.groups.name(row.computer.group) || 'No group';

  function worstFirst() {
    return [...O.computers].sort((a, b) => ORDER[a.tone] - ORDER[b.tone] || b.issues.length - a.issues.length);
  }

  // --- the two lists in the middle ---
  function nameCell(row) {
    return `<div class="who hm-who"><i class="${row.tone}"></i><b class="ell">${esc(row.computer.computer)}</b></div>`;
  }

  function seenCell({ computer }) {
    return `<span class="muted">${computer.online ? 'Now' : esc(since(computer.lastSeen) || 'Never')}</span>`;
  }

  const COLUMNS = [
    { key: 'name', label: 'Name', w: 160, fixed: true, get: (row) => row.computer.computer, cell: nameCell },
    { key: 'health', label: 'Health', w: 115, on: true, get: (row) => ORDER[row.tone], word: healthOf, text: healthOf, cell: healthOf },
    {
      key: 'todo',
      label: 'What needs doing',
      w: 250,
      on: true,
      nofilter: true,
      get: (row) => O.issueWords(row) || '~',
      word: O.issueWords,
      text: O.issueWords,
      cell: (row) => (row.issues.length ? R.ell(O.issueWords(row)) : '<span class="muted">-</span>'),
    },
    { key: 'group', label: 'Group', w: 130, on: true, get: groupOf },
    {
      key: 'seen',
      label: 'Last seen',
      w: 95,
      on: true,
      nofilter: true,
      get: ({ computer }) => (computer.online ? Date.now() : R.toMs(computer.lastSeen)),
      text: (row) => row.computer.lastSeen || '',
      cell: seenCell,
    },
  ];

  function makeWaitingList() {
    const table = $('hm-a-table');
    return R.waiting.makeList({
      table,
      filterBar: $('hm-a-fbar'),
      tools: $('hm-a-tools'),
      count: $('hm-a-rows'),
      button: $('hm-a-go'),
      store: 'rabbidlab.overview',
      which: () => middle.waiting,
      ticked: () => waitingTicked,
      columns: (all, hasTicks) => O.fitColumns(all, table.clientWidth, { hasTicks, less: LESS_WAITING }),
      openOther: showWaiting,
      openRow(row) {
        const list = R.waiting.lists[middle.waiting];
        if (list.isElsewhere) {
          panel.backTo('Back to Overview', () => { location.hash = '#overview'; });
        }
        list.openRow(row);
      },
      emptied: () => showWaiting(''),
    });
  }

  function makeLists() {
    const table = $('hm-table');
    if (!table) {
      return;
    }
    grid = R.grid({
      el: table,
      key: 'overview',
      sort: { key: 'health', dir: 1 },
      cols: () => columns,
      picked: () => listedRows().filter((row) => ticked.has(row.id)).length,
      clear() {
        ticked.clear();
        drawTicks();
        grid.recount();
      },
      lead: R.grid.tickColumn('hmTick', (row) => row.computer.computer),
      row: (row) => ` data-hm-pc="${esc(row.id)}" tabindex="0"`,
      rowClass: (row) => (panel.shows('seats', row.id) ? 'dw-on' : ''),
      empty: () => (O.computers.length ? 'No computers match.' : 'No computers yet. Add one under Devices.'),
      redraw: fillTable,
    });
    filter = R.filter.bar({
      el: $('hm-fbar'),
      store: 'rabbidlab.overview',
      key: 'overview',
      grid: () => grid,
      noun: 'computers',
      rows: () => O.computers,
      redraw: fillTable,
    });
    table.addEventListener('click', (event) => {
      if (!R.grid.tick(event, table, 'hmTick', ticked)) {
        return;
      }
      // the one in the heading is for every page of the list
      if (event.target.matches('[data-hm-tick-all]')) {
        for (const { id } of matchingRows()) {
          if (event.target.checked) {
            ticked.add(id);
          } else {
            ticked.delete(id);
          }
        }
      }
      drawTicks();
      grid.recount();
    });
    R.grid.rightClick(table, 'hmTick', () => ticked, (place, ids) => openActions(place, rowsOf(ids)));
    waitingList = makeWaitingList();
  }

  function drawTicks() {
    const table = $('hm-table');
    const rows = matchingRows();
    const count = rows.filter((row) => ticked.has(row.id)).length;
    R.grid.ticks(table, 'hmTick', ticked);
    const all = table.querySelector('[data-hm-tick-all]');
    if (all) {
      all.checked = count > 0 && count === rows.length;
      all.indeterminate = count > 0 && count < rows.length;
    }
    drawFixButton();
  }

  function fillTable() {
    columns = O.fitColumns(COLUMNS, $('hm-table').clientWidth, { hasTicks: true, less: LESS });
    $('hm-table').removeAttribute('aria-busy');
    filter.draw();
    grid.tools($('hm-tools'), $('hm-rows'));
    grid.draw(matchingRows());
    drawTicks();
  }

  // --- drawing the part ---
  function stateButtons(toButton) {
    return Object.entries(STATES).map(([tone, name]) => toButton(tone, name)).join('');
  }

  const html = () => `
    <div data-hm="pcs">
      <section class="hm-sec hm-health" data-hm="list">
        <header>
          <h2>Computers</h2>
          <div class="hm-key" data-hm="key">
            ${stateButtons((tone, name) => `<button type="button" class="${tone}" data-hm-pick="${tone}"><i></i><b></b>${name}</button>`)}
          </div>
          <span class="grow"></span>
          <div class="gbar">
            <button type="button" class="small" id="hm-do"></button>
            <div id="hm-tools"></div>
            <span id="hm-rows"></span>
          </div>
        </header>
        <div class="hm-band" data-hm="band">
          ${stateButtons((tone, name) => `
            <button type="button" class="${tone}" data-hm-pick="${tone}" aria-label="${name}" data-tip="${name}" hidden></button>`)}
        </div>
        <div class="gcard">
          <div id="hm-fbar"></div>
          <div class="table adt drows" id="hm-table"></div>
        </div>
      </section>
      <section class="hm-sec" data-hm="area" hidden>
        <header>
          <h2 data-hm="area-name"></h2>
          <span class="grow"></span>
          <div class="gbar">
            <button type="button" class="small" id="hm-a-go"></button>
            <div id="hm-a-tools"></div>
            <span id="hm-a-rows"></span>
          </div>
        </header>
        <div class="gcard">
          <div id="hm-a-fbar"></div>
          <div class="table adt drows" id="hm-a-table"></div>
        </div>
      </section>
      <section class="hm-sec" data-hm="few" hidden>
        <header>
          <h2>Computers</h2>
          ${O.openLink(['Devices', '#seats', 'seats.view'])}
        </header>
        <div data-hm="few-rows"></div>
      </section>
    </div>`;

  function showPieces(isWide) {
    pieceOf('list').hidden = !isWide || !!middle.waiting;
    pieceOf('area').hidden = !middle.waiting;
    pieceOf('few').hidden = isWide;
  }

  function drawMiddle() {
    const place = O.find('pcs');
    if (!place?.isWide) {
      middle.waiting = '';
    }
    if (!place) {
      return;
    }

    showPieces(place.isWide);
    if (middle.waiting && !waitingList.draw()) {
      // nothing left in it
      middle.waiting = '';
      showPieces(true);
    }
    if (middle.waiting) {
      pieceOf('area-name').textContent = R.waiting.lists[middle.waiting].name;
    }
  }

  function drawHealth() {
    Object.keys(STATES).forEach((tone, index) => {
      const count = O.computers.filter((row) => row.tone === tone).length;
      const bar = pieceOf('band').children[index];
      const button = pieceOf('key').children[index];
      bar.style.setProperty('flex-grow', count);
      bar.hidden = !count;
      bar.classList.toggle('dim', middle.issue in STATES && middle.issue !== tone);
      button.querySelector('b').textContent = count;
      button.hidden = !count;
      button.setAttribute('aria-pressed', String(middle.issue === tone));
    });
  }

  function sideLine(row) {
    return O.line({
      className: 'hm-pc',
      attributes: `data-hm-pc="${esc(row.id)}"`,
      picture: `<i class="${row.tone}"></i>`,
      name: row.computer.computer,
      sub: issuesOrHealth(row),
    });
  }

  function drawComputers() {
    const place = O.find('pcs');
    if (!place || middle.waiting) {
      return;
    }
    if (D.reading()) {
      R.skeleton(place.isWide ? $('hm-table') : pieceOf('few-rows'), 'rows', 6);
      return;
    }
    if (!place.isWide) {
      const lines = worstFirst().slice(0, SIDE_ROWS).map(sideLine);
      O.write(pieceOf('few-rows'), lines.join('') || O.none('No computers yet.'));
      return;
    }
    drawHealth();
    fillTable();
  }

  function draw() {
    if (!D.reading()) {
      O.checkComputers();
      if (middle.issue && !listedRows().length) {
        middle.issue = '';
      }
    }
    for (const id of ticked) {
      if (!O.computers.some((row) => row.id === id)) {
        ticked.delete(id);
      }
    }
    R.waiting.draw();
    drawMiddle();
    O.parts.needs.draw();
    drawComputers();
  }

  // alerts, checks or devices changed
  function drawWaiting() {
    if (middle.waiting) {
      draw();
      return;
    }
    R.waiting.draw();
    O.parts.needs.draw();
  }

  // --- choosing what the middle shows ---
  // in one column it can be under what was clicked
  function scrollToList() {
    const list = O.find('pcs')?.element;
    if (list && list.getBoundingClientRect().top > innerHeight - 200) {
      const isCalm = matchMedia('(prefers-reduced-motion: reduce)').matches;
      list.scrollIntoView({ block: 'start', behavior: isCalm ? 'auto' : 'smooth' });
    }
  }

  function showIssue(issue) {
    ticked.clear();
    middle.waiting = '';
    middle.issue = middle.issue === issue ? '' : issue;
    draw();
    scrollToList();
  }

  function showWaiting(id) {
    middle.waiting = id;
    middle.issue = '';
    ticked.clear();
    waitingTicked.clear();
    if (id) {
      waitingList.reset();
    }
    draw();
  }

  // --- what fixes them ---
  function clearTicks() {
    ticked.clear();
    draw();
  }

  function startFix(key, computers) {
    isFixAsked = true;
    ISSUES[key].fix.run(computers, clearTicks);
  }

  // what was asked for runs now, so its computers aren't ticked any more
  function noteJobs() {
    if (isFixAsked && O.jobs.work.some((job) => job.left.some((id) => ticked.has(id)))) {
      isFixAsked = false;
      ticked.clear();
    }
  }

  // for the ticked ones, or for all with the problem when none is
  function fixOfIssue() {
    if (!ISSUES[middle.issue]?.fix) {
      return null;
    }
    const isTicked = (computer) => !tickedComputers().length || ticked.has(computer.id);
    return O.fixOf(middle.issue, O.withIssue(middle.issue).filter(isTicked));
  }

  const buttonLabel = (key) => ISSUES[key].fix.label.replace('…', '');
  const countBadge = (count) => (count ? `<b class="cnt">${count}</b>` : '');

  function fixButtonHtml(fix) {
    if (middle.issue === 'failed') {
      return 'See jobs';
    }
    if (!fix) {
      return `Actions${countBadge(tickedComputers().length)}${svg('chevron-down', 'chev')}`;
    }
    if (fix.progress) {
      return `${fix.isRunning ? O.spinner : ''}${fix.progress}`;
    }
    return `${svg(ISSUES[middle.issue].icon)}${buttonLabel(middle.issue)}${countBadge(fix.computers.length)}`;
  }

  function drawFixButton() {
    const button = $('hm-do');
    const fix = fixOfIssue();
    const isMenu = !fix && middle.issue !== 'failed';
    const isNoneTicked = !tickedComputers().length;

    button.hidden = isMenu && !FIXES.some((key) => O.fixable(key, O.computers.map((row) => row.computer)).length);
    button.disabled = isMenu ? isNoneTicked : !!fix?.progress;
    if (isMenu) {
      button.setAttribute('aria-haspopup', 'menu');
    } else {
      button.removeAttribute('aria-haspopup');
    }
    if (isMenu && isNoneTicked) {
      button.dataset.tip = 'Select computers first';
    } else {
      delete button.dataset.tip;
    }
    O.write(button, fixButtonHtml(fix));
  }

  function computersFor(key, computers) {
    // anything that's on can restart, not only what asks for it
    if (key === 'restart') {
      return O.fixable(key, computers.filter((computer) => computer.approved && !O.isOffline(computer)));
    }
    const withIssue = O.withIssue(key);
    return O.fixOf(key, computers.filter((computer) => withIssue.includes(computer)))?.computers || [];
  }

  function openActions(place, rows) {
    const computers = rows.map((row) => row.computer);
    const fixes = FIXES
      .map((key) => ({ key, computers: computersFor(key, computers) }))
      .filter((fix) => fix.computers.length);
    R.actions.open(place, {
      items: [
        ...fixes.map((fix) => ({
          act: fix.key,
          icon: ISSUES[fix.key].icon,
          label: buttonLabel(fix.key),
          hint: fix.computers.length === computers.length ? '' : `${fix.computers.length} of ${computers.length}`,
        })),
        '-',
        { act: 'export', icon: 'download', label: 'Export to CSV' },
      ],
      pick(act) {
        if (act === 'export') {
          grid.csv(grid.sorted(rows), 'overview-computers');
        } else {
          startFix(act, fixes.find((fix) => fix.key === act).computers);
        }
      },
    });
  }

  page.addEventListener('click', (event) => {
    if (!event.target.closest('#hm-do')) {
      return;
    }
    const fix = fixOfIssue();
    if (middle.issue === 'failed') {
      R.activity.showFailedJobs();
    } else if (fix) {
      startFix(middle.issue, fix.computers);
    } else {
      openActions($('hm-do'), rowsOf(ticked));
    }
  });

  // --- opening one ---
  function markOpenRow() {
    for (const row of $('hm-table')?.querySelectorAll('[data-hm-pc]') || []) {
      row.classList.toggle('dw-on', panel.shows('seats', row.dataset.hmPc));
    }
  }

  panel.el.addEventListener('close', () => {
    markOpenRow();
    // it may have been woken from the panel
    if (O.onPage()) {
      O.parts.needs.draw();
    }
  });

  Object.assign(O.clicks, {
    hmPick: showIssue,
    hmPc(id) {
      D.open(id);
      markOpenRow();
    },
    hmEvery() {
      showWaiting('');
      scrollToList();
    },
    hmLook(id) {
      showWaiting(id);
      scrollToList();
    },
  });

  O.parts.pcs = {
    title: 'Computers',
    icon: 'monitor',
    about: 'Every computer, the worst first',
    group: 'Devices',
    can: () => has('seats.view'),
    html,
    draw,
    peek() {
      const toLine = (row) => [row.tone === 'off' ? '' : row.tone, row.computer.computer, issuesOrHealth(row)];
      return D.reading() ? undefined : O.firstThree(worstFirst(), toLine, 'No computers yet.');
    },
  };

  Object.assign(O, {
    middle,
    makeLists,
    drawWaiting,
    noteJobs,
    fixComputers: (key, ids) => startFix(key, O.fixable(key, O.stillWith(key, ids))),
    refillWaiting() {
      if (middle.waiting) {
        waitingList.fill();
      }
    },
  });
})();
