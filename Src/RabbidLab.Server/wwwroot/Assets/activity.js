// Activity: every job, sign-in, change and event in one list. The side panels are in queue-panel.js and activity-entry.js
(() => {
  const R = window.RabbidLab;
  const A = R.activity;
  const Q = R.queue;
  const { $, esc, svg, has, get, panel, clock } = R;
  const { signHtml, stateWord } = A.rows;

  // the order of the groups when it's grouped by status
  const STATE_ORDER = [
    'running',
    'queued',
    'scheduled',
    'failed',
    'down',
    'offline',
    'warning',
    'done',
    'up',
    'online',
    'undone',
    'stopped',
    'retried',
    'skipped',
  ];
  const NOT_USERS = ['Automatic', 'Schedule', 'Workflow', 'Retry'];
  const WEEK = 7;

  let days = WEEK; // 1, 7, 30, or 0 for everything
  let answer = null;
  let rows = [];
  let isBroken = false; // the first read went wrong
  let openCount = null;
  let filterFromAddress = '';
  const picked = new Set();
  const unfolded = new Set();
  const runsOf = new Map(); // each run of a row with several, by the row's fold
  const table = $('act-table');

  const canSee = () => has('activity.view') || Q.canSee();
  const onPage = () => R.where()[0] === 'activity' && canSee();
  const jobInPanel = () => (panel.is('queue') ? panel.key : '');
  const findRow = (id) => rows.find((row) => row.id === id);
  const inState = (state) => rows.filter((row) => row.state === state);

  // --- the list ---
  function nameCell(row) {
    const button = row.times < 2 ? '' : `
      <button type="button" class="act-times" data-act-unfold="${esc(row.id)}" aria-expanded="${unfolded.has(row.fold)}"
        data-tip="${row.times} times">×${row.times}</button>`;
    return `
      <div class="act-name">
        ${signHtml(row)}
        <b class="ell">${esc(row.name)}</b>
        ${button}
      </div>`;
  }

  const stateCell = (state) => `<span class="act-state ${state}">${stateWord(state)}</span>`;

  // one of the times it happened
  function lineHtml(row) {
    return `
      <div class="act-line" data-act-line="${esc(row.id)}" tabindex="0">
        ${signHtml(row)}
        <time>${esc(clock(row.at))}</time>
        <span>${esc(row.detail || row.target)}</span>
        ${row.state === 'done' ? '' : stateCell(row.state)}
      </div>`;
  }

  const linesOf = (row) => row.same || runsOf.get(row.fold)?.rows;
  const isUnfolded = (row) => row.times > 1 && unfolded.has(row.fold);

  function linesUnder(row) {
    const lines = isUnfolded(row) && linesOf(row);
    return lines ? `<div class="act-lines">${lines.map(lineHtml).join('')}</div>` : '';
  }

  const isInPanel = (row) => panel.shows(row.job ? 'queue' : 'activity', row.id);

  function rowClass(row) {
    const classes = [
      isUnfolded(row) && 'unfolded',
      picked.has(row.id) && 'picked',
      isInPanel(row) && 'dw-on',
    ];
    return classes.filter(Boolean).join(' ');
  }

  function emptyText() {
    if (isBroken) {
      return 'Could not load the list.';
    }
    if (rows.length) {
      return 'Nothing matches.';
    }
    return days ? 'Nothing happened in this time.' : 'Nothing has happened yet.';
  }

  const plainColumn = (key, label, w) => ({ key, label, w, on: true, filter: true, get: (row) => row[key] });

  const grid = R.grid({
    el: table,
    key: 'activity',
    sort: null,
    group: { on: false, keys: [] },
    picked: () => picked.size,
    clear() {
      picked.clear();
      drawTicks();
    },
    lead: R.grid.tickColumn('actTick'),
    cols: [
      { key: 'name', label: 'Name', w: 236, fixed: true, nofilter: true, get: (row) => row.name, cell: nameCell },
      {
        key: 'state',
        label: 'Status',
        w: 86,
        on: true,
        filter: true,
        get: (row) => stateWord(row.state),
        cell: (row) => stateCell(row.state),
        group: {
          key: (row) => stateWord(row.state),
          rank: (row) => STATE_ORDER.indexOf(row.state),
        },
      },
      { key: 'detail', label: 'Details', w: 170, on: true, nofilter: true, nogroup: true, get: (row) => row.detail },
      plainColumn('category', 'Category', 104),
      plainColumn('type', 'Type', 112),
      plainColumn('target', 'Target', 104),
      plainColumn('by', 'User', 88),
      {
        key: 'when',
        label: 'Date',
        w: 150,
        on: true,
        nofilter: true,
        get: (row) => R.toMs(row.at),
        text: (row) => Q.dateText(row.at),
        cell: (row) => R.ell(Q.dateText(row.at)),
        group: {
          key: (row) => R.dayWord(row.at),
          rank: (row) => -R.toMs(row.at),
        },
      },
      { key: 'from', label: 'IP address', w: 130, get: (row) => row.from },
    ],
    tail: { w: 30, cell: linesUnder },
    row: (row) => ` data-act-row="${esc(row.id)}" tabindex="0"`,
    rowClass,
    empty: emptyText,
    loading: () => !answer && !isBroken,
    redraw: () => draw(),
  });

  const filter = R.filter.bar({
    el: $('act-fbar'),
    store: 'rabbidlab.activity',
    key: 'activity',
    grid: () => grid,
    noun: 'entries',
    rows: () => rows,
    redraw: () => draw(),
  });

  // --- drawing ---
  function showOpenCount(number) {
    $('rail-activity').textContent = number || '';
  }

  function drawNumbers() {
    const running = inState('running').length;
    const queued = inState('queued').length;
    const failedToday = inState('failed')
      .filter((row) => R.daysFromToday(row.at) === 0)
      .reduce((sum, row) => sum + row.times, 0);

    $('act-n-running').textContent = running;
    $('act-n-queued').textContent = queued;
    $('act-n-scheduled').textContent = inState('scheduled').length;
    R.num($('act-n-failed'), failedToday, true);
    showOpenCount(running + queued);
  }

  function drawTicks() {
    R.grid.ticks(table, 'actTick', picked);
    R.grid.actions($('act-actions'), picked.size, 'Select entries first');
    grid.recount();
  }

  function markOpenRow() {
    table.querySelectorAll('[data-act-row]').forEach((element) => {
      const row = findRow(element.dataset.actRow);
      element.classList.toggle('dw-on', !!row && isInPanel(row));
    });
  }

  // or every redraw starts the rings from the top again
  function keepRingsTurning() {
    table.querySelectorAll('.qu-sign.running').forEach((ring) => {
      ring.getAnimations().forEach((animation) => {
        animation.startTime = 0;
      });
    });
  }

  function drawOlder() {
    const { older } = answer;
    R.say('act-older', older ? `${R.count(older, 'older entry', 'older entries')} not shown. Export has all of them.` : '');
  }

  function draw() {
    if (!answer || !onPage()) {
      return;
    }

    [...picked].filter((id) => !findRow(id)).forEach((id) => picked.delete(id));
    drawNumbers();
    filter.draw();
    grid.tools($('act-tools'), $('act-count'));
    grid.draw(rows.filter(filter.test()));
    keepRingsTurning();
    drawTicks();
    drawOlder();
    readOpenRuns();
  }

  // --- reading ---
  function firstDay() {
    if (!days) {
      return '';
    }
    const date = new Date();
    date.setHours(0, 0, 0, 0);
    date.setDate(date.getDate() - days + 1);
    return date.toISOString();
  }

  // only what changed is sent again, as long as the first day is the same
  async function read() {
    const since = firstDay();
    const last = answer?.since === since ? answer : null;
    const id = jobInPanel();
    const wanted = new URLSearchParams({ since, known: last?.stamp || '' });
    const [list, detail] = await Promise.all([
      get(`/api/activity/list?${wanted}`),
      id ? Q.readDetail(id).catch(() => null) : null,
    ]);
    return {
      since,
      stamp: list.stamp,
      open: list.open,
      finished: list.finished || last.finished,
      rows: list.rows || last.rows,
      older: list.rows ? list.older : last.older,
      id,
      detail,
    };
  }

  function updatePanel({ id, detail }) {
    if (!id || !panel.shows('queue', id)) {
      return;
    }
    if (detail) {
      Q.panel.update(id, detail);
    } else {
      panel.close();
    }
  }

  function keep(news) {
    answer = news;
    rows = A.rows.foldRepeats(A.rows.of(answer));
    isBroken = false;
  }

  function show(news) {
    // other dates by now
    if (news.since !== firstDay()) {
      return;
    }
    keep(news);
    R.say('act-problem', '');
    draw();
    updatePanel(answer);
    A.entry.follow(rows);
  }

  async function load() {
    if (!onPage()) {
      return;
    }
    try {
      show(await read());
    } catch (error) {
      R.say('act-problem', error.message);
      if (!answer) {
        isBroken = true;
        grid.draw([]);
      }
    }
  }

  // something was done to the ticked ones
  function reload() {
    picked.clear();
    return load();
  }

  function shownNow() {
    const id = jobInPanel();
    return answer && { ...answer, id, detail: id ? Q.panel.detail() : null };
  }

  // the stamp stands for everything that's over
  function whatIsShown(shown) {
    return shown && [shown.since, shown.stamp, shown.open, shown.id, shown.detail];
  }

  R.live({
    page: onPage,
    every: () => (inState('running').length ? 3000 : 10000),
    read,
    now: shownNow,
    key: whatIsShown,
    draw: show,
    areas: () => [table],
  });

  // on the other pages only the number in the sidebar
  const readCount = () => get('/api/queue/count');

  function showCount(count) {
    openCount = count;
    showOpenCount(count.count);
  }

  R.live({
    page: () => Q.canSee() && !onPage(),
    every: 30000,
    read: readCount,
    now: () => openCount,
    draw: showCount,
  });

  function refresh() {
    if (onPage()) {
      load();
    } else if (Q.canSee()) {
      // it's only the number, the next turn tries again
      readCount().then(showCount).catch(() => {});
    }
  }

  // the server only sends the newest of a job's runs that day, the rest come when the row is opened
  async function readRuns(row) {
    const known = runsOf.get(row.fold);
    if (known?.times === row.times) {
      return;
    }
    runsOf.set(row.fold, { times: row.times, rows: known?.rows });

    try {
      const runId = row.id.slice(row.id.indexOf(':') + 1);
      const runs = await get(`/api/queue/run/${encodeURIComponent(runId)}/each`);
      runsOf.set(row.fold, { times: row.times, rows: runs.rows.map(A.rows.jobRow) });
      draw();
    } catch (error) {
      runsOf.delete(row.fold);
      unfolded.delete(row.fold);
      R.oops(error);
    }
  }

  function readOpenRuns() {
    rows.filter((row) => row.job && isUnfolded(row)).forEach(readRuns);
  }

  // --- filters from outside ---
  function setDays(number) {
    days = number;
    $('act-days').value = String(number);
  }

  // like { by: 'Sam' }, over every date
  function showOnly(values) {
    setDays(0);
    filterFromAddress = '';
    filter.clear();
    Object.entries(values).forEach(([key, value]) => filter.pick(key, [value]));
    if (location.hash === '#activity') {
      load();
    } else {
      location.hash = '#activity';
    }
  }

  const showFailedJobs = () => showOnly({ category: 'Jobs', state: 'Failed' });

  // #activity/signins shows only those, and plain #activity after it everything again
  function followAddress([name = '']) {
    const wanted = name === 'signins' ? name : '';
    if (wanted === filterFromAddress) {
      return;
    }
    filterFromAddress = wanted;
    filter.clear();
    if (wanted) {
      filter.pick('category', ['Sign-ins']);
    }
  }

  // --- the links under an entry in the side panel, to everything else of the same job, target or user ---
  function relatedLink(text, key, value) {
    return `
      <button type="button" class="act-all" data-act-all="${key}" data-act-value="${esc(value)}">
        ${esc(text)}
        ${svg('right')}
      </button>`;
  }

  function relatedHtml({ job, target, by }) {
    const isUser = !NOT_USERS.includes(by) && by !== target;
    const links = [
      job && relatedLink(`All activity of ${job}`, 'name', job),
      target && target !== 'This server' && relatedLink(`All activity on ${target}`, 'target', target),
      isUser && relatedLink(`All activity by ${by}`, 'by', by),
    ].filter(Boolean);
    return links.length ? R.section('Related activity', `<div class="act-related">${links.join('')}</div>`) : '';
  }

  panel.body.addEventListener('click', (event) => {
    const link = event.target.closest('[data-act-all]');
    if (link) {
      panel.close();
      showOnly({ [link.dataset.actAll]: link.dataset.actValue });
    }
  });

  // --- actions ---
  // every line of its own, a row that is folded too
  const linesToSave = (list) => list.flatMap((row) => row.same || [row]);

  function exactTime(iso) {
    const date = new Date(iso);
    return `${R.ymd(date)} ${date.toTimeString().slice(0, 8)}`;
  }

  // the hidden columns too, and the time to the second
  function saveRows(list) {
    const columns = grid.cols();
    const valueOf = (column, row) => (column.key === 'when' ? exactTime(row.at) : column.get(row));
    const headings = columns.map((column) => column.label);
    const lines = linesToSave(list).map((row) => columns.map((column) => valueOf(column, row)));
    R.saveCsv(`activity-${R.ymd(new Date())}`, [headings, ...lines]);
  }

  // the page holds the newest 5,000, a file gets all of them
  async function exportAll() {
    if (!answer) {
      return;
    }
    const button = $('act-export');
    button.disabled = true;
    try {
      const wanted = new URLSearchParams({ since: firstDay(), all: 'true' });
      const all = answer.older ? A.rows.of(await get(`/api/activity/list?${wanted}`)) : rows;
      saveRows(all.filter(filter.test()));
    } catch (error) {
      R.oops(error);
    } finally {
      button.disabled = false;
    }
  }

  const canUndo = (row) => !!row.change?.undo && !row.change.undone;

  async function undoRows(list) {
    if (await R.undo(list.map((row) => row.change.id), { host: table })) {
      list.forEach((row) => picked.delete(row.id));
      drawTicks();
    }
  }

  function openActions(place, ids) {
    const list = rows.filter((row) => ids.has(row.id));
    const able = (action) => list.filter((row) => row.job?.can.includes(action));
    const undoable = list.filter(canUndo);
    const forJobs = Object.keys(Q.actions).filter((action) => able(action).length).map((action) => ({
      act: action,
      icon: Q.actions[action].icon,
      label: Q.actions[action].label,
      hint: String(able(action).length),
    }));

    R.actions.open(place, {
      items: [
        ...forJobs,
        ...(undoable.length ? [{ act: 'undo', icon: 'history', label: 'Undo', hint: String(undoable.length) }] : []),
        { act: 'export', icon: 'csv', label: 'Export to CSV', hint: String(list.length) },
      ],
      pick: (action) => {
        if (action === 'undo') {
          undoRows(undoable);
        } else if (action === 'export') {
          saveRows(list);
        } else {
          Q.act(able(action).map((row) => row.job), action);
        }
      },
    });
  }

  function openReport() {
    const names = filter.picked('by');
    const user = names.length === 1 ? rows.find((row) => row.by === names[0])?.account : '';
    A.openReport({ days, user: user || '', kinds: [], onlyProblems: false });
  }

  // --- clicks ---
  function openRow(row) {
    if (row.job) {
      Q.panel.toggle(row.id);
    } else {
      A.entry.toggle(row);
    }
  }

  function toggleLines(row) {
    if (!unfolded.delete(row.fold)) {
      unfolded.add(row.fold);
    }
    draw();
  }

  function openLine(row, id) {
    openRow(linesOf(row).find((line) => line.id === id));
  }

  function rowClicked(target) {
    const row = findRow(target.closest('[data-act-row]')?.dataset.actRow);
    const line = target.closest('[data-act-line]');
    if (!row) {
      return;
    }
    if (target.closest('[data-act-unfold]')) {
      toggleLines(row);
    } else if (line) {
      openLine(row, line.dataset.actLine);
    } else if (!target.closest('.act-lines')) {
      openRow(row);
    }
  }

  table.addEventListener('click', (event) => {
    const ticked = R.grid.tick(event, table, 'actTick', picked);
    if (ticked) {
      drawTicks();
    }
    if (ticked === null) {
      rowClicked(event.target);
    }
  });
  table.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-act-row], [data-act-line]')) {
      rowClicked(event.target);
    }
  });

  $('act-actions').addEventListener('click', () => openActions($('act-actions'), picked));
  R.grid.rightClick(table, 'actTick', () => picked, openActions);
  $('act-export').addEventListener('click', exportAll);
  $('act-report').addEventListener('click', openReport);
  $('act-days').addEventListener('change', () => {
    setDays(Number($('act-days').value));
    load();
  });
  panel.el.addEventListener('close', markOpenRow);

  // --- coming from other pages ---
  let openNext = '';

  function openWaiting() {
    const id = openNext;
    openNext = '';
    if (id && onPage() && !panel.shows('queue', id)) {
      Q.panel.toggle(id);
    }
  }

  function openJob(id) {
    openNext = id;
    if (location.hash === '#activity') {
      load().then(openWaiting);
    } else {
      location.hash = '#activity';
    }
  }

  document.addEventListener('rabbidlab:show', async (event) => {
    const [page, , rest] = event.detail;
    if (page !== 'activity') {
      return;
    }
    if (answer) {
      draw();
    } else {
      R.skeleton(table, 'rows', 8);
    }
    followAddress(rest);
    await load();
    openWaiting();
  });

  document.addEventListener('rabbidlab:queue', refresh);
  document.addEventListener('rabbidlab:undone', refresh);
  document.addEventListener('rabbidlab:me', () => {
    if (!onPage()) {
      refresh();
    }
  });

  R.ahead(async () => {
    if (!canSee() || answer) {
      return;
    }
    const news = await read();
    if (!answer) {
      keep(news);
    }
  });

  Object.assign(A, {
    load,
    reload,
    refresh,
    openJob,
    showFailedJobs,
    relatedHtml,
    markOpenRow,
  });
})();
