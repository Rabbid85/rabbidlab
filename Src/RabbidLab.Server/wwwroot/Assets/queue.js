// Automation, Queue: every job for computers and people in one list, the side panel is in queue-panel.js
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, BRAKE } = R;

  const CAN_SEE = [
    'ad.view',
    'jobs.view',
    'jobs.manage',
    'seats.actions',
    'seats.installs',
    'seats.scripts.run',
    'seats.scripts.edit',
    'seats.workflows',
  ];

  // rank is the order in the list, group is the order when it's grouped by status
  const STATES = {
    running: { name: 'Running', rank: 0, group: 0 },
    queued: { name: 'Queued', rank: 1, group: 1 },
    failed: { name: 'Failed', rank: 2, group: 2, mark: 'x' },
    scheduled: { name: 'Scheduled', rank: 3, group: 3 },
    done: { name: 'Completed', rank: 4, group: 4, mark: 'check' },
    stopped: { name: 'Stopped', rank: 4, group: 5, mark: 'x' },
    retried: { name: 'Retried', rank: 4, group: 6, mark: 'restart' },
    skipped: { name: 'Not run', rank: 4, group: 7 },
  };

  // told goes after the name in the toast
  const ACTIONS = {
    now: { icon: 'play', label: 'Run now', told: 'started.' },
    retry: { icon: 'restart', label: 'Retry', told: 'started again.' },
    resolve: { icon: 'check', label: 'Mark as resolved', told: 'marked as resolved.' },
    again: { icon: 'restart', label: 'Run again', told: 'started again.' },
    stop: { icon: 'x', label: 'Stop', told: 'stopped.' },
    skip: { icon: 'x', label: 'Skip this run', told: 'skips its next run.' },
    cancel: { icon: 'x', label: 'Cancel', told: 'cancelled.' },
  };

  const PERSON_ICONS = { create: 'user-plus', person: 'user', offboard: 'user-off', delete: 'trash' };
  const YEAR_SOON = 300 * 86400000;

  let rows = null;
  let openCount = null;
  let openNext = '';
  const picked = new Set();
  const table = $('qu-table');

  const canSee = () => CAN_SEE.some(has);
  const onPage = () => R.where()[0] === 'queue';
  const findRow = (id) => rows?.find((row) => row.id === id);
  const inState = (state) => rows.filter((row) => row.state === state);

  // --- in words ---
  function iconOf(row) {
    if (row.person) {
      return PERSON_ICONS[row.kind] || 'user';
    }
    if (row.kind === 'workflow') {
      return 'org';
    }
    return R.jobs.icon(row.kind) || R.devices.jobIcon(row.kind) || 'history';
  }

  // the server calls it Try again in runs that are already saved
  const startedBy = (row) => (row.by === 'Try again' ? 'Retry' : row.by);

  function dayText(iso) {
    const date = new Date(iso);
    const format = { weekday: 'short', month: 'short', day: 'numeric' };
    if (Math.abs(date - Date.now()) > YEAR_SOON) {
      format.year = 'numeric';
    }
    return date.toLocaleDateString([], format);
  }

  function timeText(iso) {
    const day = { '-1': 'Yesterday', 0: 'Today', 1: 'Tomorrow' }[R.daysFromToday(iso)];
    return `${day || dayText(iso)}, ${R.clock(iso)}`;
  }

  const dateText = (row) => `${dayText(row.at)}, ${R.clock(row.at)}`;

  function scheduleText(row) {
    if (!row.schedule) {
      return row.detail;
    }
    const text = row.job
      ? R.jobs.whenWords(row.schedule)
      : R.devices.whenText({ when: 'schedule', ...row.schedule });
    return R.lowerFirst(text);
  }

  function detailText(row) {
    if (row.state === 'scheduled') {
      return scheduleText(row);
    }
    const nextTry = row.again && `tries again at ${R.clock(row.again)}`;
    return [row.detail, nextTry].filter(Boolean).join(', ');
  }

  function statusText(row) {
    const { name } = STATES[row.state];
    const detail = detailText(row);
    if (!detail) {
      return name;
    }
    // Failed on 2 computers, but Running, step 1 of 3
    const joins = /^(on|at|by|automatically)\b/.test(detail);
    return `${name}${joins ? '' : ','} ${detail}`;
  }

  // --- the list ---
  function nameCell(row) {
    const { mark } = STATES[row.state];
    return `
      <div class="qu-name">
        <i class="qu-sign ${row.state}">${mark ? svg(mark) : ''}</i>
        <b>${esc(row.name)}</b>
      </div>`;
  }

  function statusCell(row) {
    return `
      <span class="qu-st ${row.state}">
        <b>${STATES[row.state].name}</b>
        <span>${esc(detailText(row))}</span>
      </span>`;
  }

  const plainCell = (text) => `<span class="qu-w">${esc(text)}</span>`;

  function errorLine(error) {
    const name = error.name ? `<b>${esc(error.name)}</b>` : '';
    return `${name}<span>${esc(error.text)}</span>`;
  }

  // what went wrong, with the buttons after the last line of it
  function errorsUnder(row) {
    if (row.state !== 'failed') {
      return '';
    }

    const lines = row.errors.map(errorLine);
    if (row.moreErrors) {
      lines.push(`<span>and ${count(row.moreErrors, 'more computer')}</span>`);
    }

    const buttons = row.can.map((action) =>
      `<button type="button" class="linkish" data-qu-do="${action}">${ACTIONS[action].label}</button>`);
    const last = (lines.pop() || '') + buttons.join('');
    return `<div class="qu-under">${[...lines, last].map((line) => `<div>${line}</div>`).join('')}</div>`;
  }

  function rowClass(row) {
    const classes = [
      row.state === 'failed' && 'err',
      picked.has(row.id) && 'picked',
      panel.shows('queue', row.id) && 'dw-on',
    ];
    return classes.filter(Boolean).join(' ');
  }

  function emptyText() {
    if (!rows) {
      return 'Could not load the list.';
    }
    return rows.length ? 'Nothing matches.' : 'Nothing has run yet, and nothing is scheduled.';
  }

  const grid = R.grid({
    el: table,
    key: 'queue',
    sort: null,
    group: { on: false, keys: [] },
    picked: () => picked.size,
    lead: R.grid.tickColumn('quTick'),
    cols: [
      { key: 'name', label: 'Name', w: 210, fixed: true, get: (row) => row.name, cell: nameCell },
      {
        key: 'state',
        label: 'Status',
        w: 340,
        on: true,
        filter: true,
        get: (row) => STATES[row.state].name,
        text: statusText,
        cell: statusCell,
        group: {
          key: (row) => row.state,
          rank: (row) => STATES[row.state].group,
          head: ([first]) => `<span class="ell">${STATES[first.state].name}</span>`,
        },
      },
      {
        key: 'when',
        label: 'Date',
        w: 164,
        on: true,
        nofilter: true,
        get: (row) => R.toMs(row.at),
        text: dateText,
        cell: (row) => plainCell(dateText(row)),
        group: { key: (row) => dayText(row.at) },
      },
      {
        key: 'on',
        label: 'Runs on',
        w: 130,
        on: true,
        filter: true,
        get: (row) => row.on,
        cell: (row) => plainCell(row.on),
      },
      {
        key: 'by',
        label: 'Started by',
        w: 140,
        on: true,
        filter: true,
        get: startedBy,
        cell: (row) => plainCell(startedBy(row)),
      },
      { key: 'for', label: 'For', w: 110, filter: true, get: (row) => (row.person ? 'People' : 'Computers') },
    ],
    tail: { w: 30, cell: errorsUnder },
    row: (row) => ` data-qu-row="${esc(row.id)}" tabindex="0"`,
    rowClass,
    empty: emptyText,
    loading: () => !rows,
    redraw: () => draw(),
  });

  const filter = R.filter.bar({
    el: $('qu-fbar'),
    store: 'rabbidlab.queue',
    key: 'queue',
    grid: () => grid,
    noun: 'entries',
    rows: () => rows || [],
    redraw: () => draw(),
  });

  function showOpenCount(number) {
    $('rail-queue').textContent = number || '';
  }

  function drawNumbers() {
    const today = new Date().toDateString();
    const failedToday = inState('failed').filter((row) => new Date(row.at).toDateString() === today);
    const running = inState('running').length;
    const queued = inState('queued').length;

    $('qu-n-running').textContent = running;
    $('qu-n-queued').textContent = queued;
    $('qu-n-scheduled').textContent = inState('scheduled').length;
    R.num($('qu-n-failed'), failedToday.length, true);
    showOpenCount(running + queued);
  }

  function drawTicks() {
    R.grid.ticks(table, 'quTick', picked);
    R.grid.actions($('qu-act'), picked.size, 'Select entries first');
    grid.recount();
  }

  function markOpenRow() {
    table.querySelectorAll('[data-qu-row]').forEach((element) => {
      element.classList.toggle('dw-on', panel.shows('queue', element.dataset.quRow));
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

  function draw() {
    if (!rows) {
      return;
    }
    drawNumbers();
    if (!onPage()) {
      return;
    }

    [...picked].filter((id) => !findRow(id)).forEach((id) => picked.delete(id));
    filter.draw();
    grid.tools($('qu-tools'), $('qu-rows'));
    grid.draw(rows.filter(filter.test()));
    keepRingsTurning();
    drawTicks();
  }

  // --- reading ---
  function splitId(id) {
    const colon = id.indexOf(':');
    return { from: id.slice(0, colon), key: id.slice(colon + 1) };
  }

  function readDetail(id) {
    const { from, key } = splitId(id);
    return get(`/api/queue/${from}/${encodeURIComponent(key)}`);
  }

  const openId = () => (panel.is('queue') ? panel.key : '');

  async function read() {
    const id = openId();
    const [list, detail] = await Promise.all([
      get('/api/queue'),
      id ? readDetail(id).catch(() => null) : null,
    ]);
    return { rows: list.rows, id, detail };
  }

  // what's under way first, and in each state the one nearest to now
  function sortRows(list) {
    const now = Date.now();
    const distance = (row) => Math.abs(R.toMs(row.at) - now);
    return list.sort((a, b) => STATES[a.state].rank - STATES[b.state].rank || distance(a) - distance(b));
  }

  function show(answer) {
    rows = sortRows(answer.rows);
    R.say('qu-problem', '');
    draw();

    if (!answer.id || !panel.shows('queue', answer.id)) {
      return;
    }
    if (answer.detail) {
      R.queue.panel.update(answer.id, answer.detail);
    } else {
      panel.close();
    }
  }

  async function load() {
    try {
      show(await read());
    } catch (error) {
      R.say('qu-problem', error.message);
      if (!rows) {
        rows = [];
        draw();
      }
    }
  }

  R.live({
    page: onPage,
    every: () => (!rows || inState('running').length ? 3000 : 10000),
    read,
    now: () => ({ rows, id: openId(), detail: openId() ? R.queue.panel.detail() : null }),
    draw: show,
    areas: () => [table],
  });

  // on the other pages only the number in the sidebar
  const readCount = () => get('/api/queue/count');

  function showCount(answer) {
    openCount = answer;
    showOpenCount(answer.count);
  }

  R.live({
    page: () => canSee() && !onPage(),
    every: 30000,
    read: readCount,
    now: () => openCount,
    draw: showCount,
  });

  function refresh() {
    if (onPage()) {
      load();
    } else if (canSee()) {
      // it's only the number, the next turn tries again
      readCount().then(showCount).catch(() => {});
    }
  }

  // --- doing things ---
  function addressOf(row, action) {
    const { from, key } = splitId(row.id);
    if (row.person) {
      const step = ['cancel', 'resolve'].includes(action) ? action : 'run';
      return `/api/people/plans/${key.split('~')[0]}/${step}`;
    }

    const ends = ['stop', 'skip', 'cancel'].includes(action);
    if (from === 'job') {
      return ends ? `/api/queue/job/${key}/skip` : `/api/jobs/${key}/run`;
    }
    if (!ends) {
      return `/api/queue/${from}/${key}/${action}`;
    }
    return from === 'run' ? `/api/queue/run/${key}/stop` : `/api/devices/jobs/${key}/cancel`;
  }

  // null when it was turned down
  async function sendAction(row, action, typed) {
    try {
      const answer = await send(addressOf(row, action), { count: typed || row.erases || null });
      return answer || {};
    } catch (error) {
      const number = error.answer?.count;
      if (!number || typed) {
        oops(error);
        return null;
      }

      // it wipes more computers than we thought, so they type how many
      const { label } = ACTIONS[action];
      const again = () => run([row], action, number);
      sure(`${label}: ${row.name}`, error.message, label, again, { type: String(number) });
      return null;
    }
  }

  function tellOne(row, action, answer) {
    if (answer.state === 'failed') {
      const why = answer.problem || answer.steps?.find((step) => step.state === 'failed')?.detail || '';
      toast(`${row.name} failed.`, why, { tone: 'warn' });
      return;
    }

    // a person's job is over by the time it answers
    if (row.person) {
      const told = ['now', 'retry'].includes(action) ? 'completed.' : ACTIONS[action].told;
      toast(`${row.name} ${told}`, row.on);
      return;
    }
    toast(`${row.name} ${ACTIONS[action].told}`, action === 'retry' ? 'Only on what failed.' : row.on);
  }

  function refreshPeople() {
    R.offboard.load();
    R.forget();
    document.dispatchEvent(new CustomEvent('rabbidlab:undone'));
  }

  async function run(list, action, typed = 0) {
    const done = [];
    for (const row of list) {
      const answer = await sendAction(row, action, typed);
      if (answer) {
        done.push({ row, answer });
      }
    }
    if (!done.length) {
      await load();
      return;
    }

    const [{ row, answer }] = done;
    if (done.length > 1) {
      toast(`${count(done.length, 'entry', 'entries')} ${ACTIONS[action].told}`);
    } else {
      tellOne(row, action, answer);
    }

    if (done.some((one) => one.row.person)) {
      refreshPeople();
    }
    picked.clear();

    // swap the panel over to the run that just started
    const newRun = done.length === 1 && panel.is('queue') ? answer.id : '';
    if (newRun) {
      panel.close();
    }
    await load();
    if (newRun && findRow(newRun)) {
      R.queue.panel.toggle(newRun);
    }
  }

  function askStop(name, go) {
    sure(`Stop ${name}?`, 'A computer that has started a step finishes it. No more steps run after that.', 'Stop', go);
  }

  function askCancel(list, name, go) {
    const one = list.length === 1 ? list[0] : null;
    if (list.some((row) => row.person)) {
      const what = one ? 'This job and the ones after it do' : 'They and the jobs after them do';
      sure(
        `Cancel ${name}${one ? ` for ${one.on}` : ''}?`,
        `${what} not run. What has already been done stays as it is.`,
        one ? 'Cancel job' : 'Cancel jobs',
        go);
      return;
    }

    const lead = one?.id.startsWith('job:')
      ? 'The job runs once, so it is turned off. You can turn it on again in Jobs.'
      : 'It does not run.';
    sure(`Cancel ${name}?`, lead, 'Cancel job', go);
  }

  function askRunForPeople(list, name, go) {
    const [first] = list;
    const one = list.length === 1;
    sure(
      `Run ${name} now${one ? ` for ${first.on}` : ''}?`,
      one
        ? `It was set for ${timeText(first.at)}. It runs with your permissions.`
        : 'They run with your permissions.',
      'Run now',
      go);
  }

  // wiping, stopping, or doing something to a person asks first
  function act(list, action) {
    if (!list.length) {
      return;
    }

    const name = list.length === 1 ? list[0].name : count(list.length, 'entry', 'entries');
    const go = () => run(list, action);
    const starts = ['now', 'retry', 'again'].includes(action);
    const erased = starts ? list.reduce((sum, row) => sum + row.erases, 0) : 0;

    if (erased) {
      const lead = `It reimages ${count(erased, 'computer')}, and erases their disks.`;
      sure(`Run ${name}?`, lead, 'Run now', go, { type: erased > BRAKE ? String(erased) : '' });
    } else if (action === 'stop') {
      askStop(name, go);
    } else if (action === 'cancel') {
      askCancel(list, name, go);
    } else if (['now', 'retry'].includes(action) && list.some((row) => row.person)) {
      askRunForPeople(list, name, go);
    } else if (action === 'again') {
      const lead = list.length === 1 ? `On ${list[0].on}.` : 'Each runs on the same computers.';
      sure(`Run ${name} again?`, lead, 'Run again', go, { safe: true });
    } else {
      go();
    }
  }

  function openActions() {
    const list = rows.filter((row) => picked.has(row.id));
    const able = (action) => list.filter((row) => row.can.includes(action));

    R.actions.open($('qu-act'), {
      items: Object.keys(ACTIONS).filter((action) => able(action).length).map((action) => ({
        act: action,
        icon: ACTIONS[action].icon,
        label: ACTIONS[action].label,
        hint: String(able(action).length),
      })),
      pick: (action) => act(able(action), action),
    });
  }

  // --- clicks ---
  table.addEventListener('click', (event) => {
    const ticked = R.grid.tick(event, table, 'quTick', picked);
    if (ticked) {
      drawTicks();
    }
    if (ticked !== null) {
      return;
    }

    const id = event.target.closest('[data-qu-row]')?.dataset.quRow;
    const button = event.target.closest('[data-qu-do]');
    if (button) {
      act([findRow(id)], button.dataset.quDo);
    } else if (id) {
      R.queue.panel.toggle(id);
    }
  });

  table.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-qu-row]')) {
      R.queue.panel.toggle(event.target.dataset.quRow);
    }
  });

  $('qu-act').addEventListener('click', openActions);
  panel.el.addEventListener('close', markOpenRow);

  // --- coming from other pages ---
  function openWaiting() {
    const id = openNext;
    openNext = '';
    if (id && onPage() && !panel.shows('queue', id)) {
      R.queue.panel.toggle(id);
    }
  }

  function open(id) {
    openNext = id;
    if (location.hash === '#queue') {
      load().then(openWaiting);
    } else {
      location.hash = '#queue';
    }
  }

  document.addEventListener('rabbidlab:show', async (event) => {
    if (event.detail[0] !== 'queue') {
      return;
    }
    if (rows) {
      draw();
    } else {
      R.skeleton(table, 'rows', 8);
    }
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
    if (canSee() && !rows) {
      const answer = await get('/api/queue');
      rows ||= sortRows(answer.rows);
    }
  });

  R.queue = {
    open,
    act,
    canSee,
    icon: iconOf,
    actions: ACTIONS,
    states: STATES,
    statusText,
    startedBy,
    timeText,
    readDetail,
    markOpenRow,
  };

  R.homePart('queue', {
    group: 'Automation',
    title: 'Queue',
    icon: 'list',
    about: 'What is running, waiting and done',
    can: canSee,
    open: ['Queue', '#queue'],
    cols: ['Job', 'Status', 'Runs on', 'Date'],
    none: 'Nothing has run yet, and nothing is scheduled.',
    every: 10000,
    read: async () => (await get('/api/queue')).rows,
    rows: (list) => sortRows([...list]).map((row) => ({
      id: row.id,
      tone: toneOf(row.state),
      icon: iconOf(row),
      name: row.name,
      v: [statusText(row), row.on, { at: row.at }],
    })),
    go: open,
  });

  function toneOf(state) {
    if (state === 'failed') {
      return 'bad';
    }
    return ['running', 'queued'].includes(state) ? 'warn' : '';
  }
})();
