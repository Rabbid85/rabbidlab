// Automation, Jobs: the list of every job, for computers and for people
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { $, esc, has, panel, toast, sure, get, send, count, oops, listed, badge, nameCell, ell, muted, BRAKE } = R;

  const REPEATS = {
    hand: 'By hand',
    now: 'Once',
    once: 'Once',
    m5: 'Every few minutes',
    m15: 'Every few minutes',
    hour: 'Every hour',
    day: 'Every day',
    weekdays: 'Every day',
    week: 'Every week',
    month: 'Every month',
  };

  const NOTHING = { jobs: [], canManage: false, seesDevices: false };

  let data = null;
  let openNext = '';
  const picked = new Set();
  const table = $('jb-table');

  const onPage = () => R.where()[0] === 'jobs';
  // a job's own page is open over the list
  const isEditing = () => J.isEditing() || R.personJobs.editing();
  const canManage = () => !!data?.canManage;
  const canMake = () => canManage() || R.personJobs.canManage();
  const seesJobs = () => has('jobs.view') || has('jobs.manage');
  const canSee = () => seesJobs() || has('ad.view');

  const find = (id) => data?.jobs.find((job) => job.id === id);
  const names = () => new Set((data?.jobs || []).map((job) => job.name.toLowerCase()));

  function peopleJobs() {
    return (R.personJobs.listed() || []).map((job) => ({
      ...job,
      person: true,
      computers: null,
      when: 'hand',
      on: true,
      canChange: R.personJobs.canManage(),
      steps: job.steps.map((step) => ({ kind: step.kind, title: step.label })),
      last: job.last && { ...job.last, started: job.last.at },
    }));
  }

  const rows = () => [...(data?.jobs || []), ...peopleJobs()];

  // --- in words ---
  function iconOf(job) {
    const kind = job.steps[0]?.kind;
    return (job.person ? R.personJobs.icon(kind) : J.icon(kind)) || 'history';
  }

  // the word and the colour of its badge
  function statusOf(job) {
    if (!job.on) {
      return ['Off', 'grey'];
    }
    if (job.going) {
      const isWaiting = job.going.waiting && !job.going.doing;
      return [isWaiting ? 'Waiting' : 'Running', 'amber'];
    }
    if (!job.next && job.when !== 'hand') {
      return ['Finished', 'grey'];
    }
    return ['On', 'green'];
  }

  function resultText(job) {
    if (job.going) {
      return 'Running';
    }
    if (!job.last) {
      return 'Never run';
    }
    return job.last.state === 'failed' ? 'Failed' : 'Done';
  }

  function whereText(job) {
    if (job.person) {
      return job.makes ? 'A new user' : 'A user';
    }
    if (job.computers === null) {
      return 'This server';
    }
    return job.all || job.groups.length ? `${job.where} (${job.computers})` : job.where;
  }

  function groupText(job) {
    return job.person ? 'People' : J.KINDS[job.steps[0]?.kind]?.group || '';
  }

  // --- the list ---
  function bar(value, max, tone = '') {
    return `<meter class="jb-bar ${tone}" min="0" max="${max}" value="${value}"></meter>`;
  }

  function goingCell({ doing, waiting, step, at, steps }) {
    const text = waiting && !doing
      ? `Waiting for ${count(waiting, 'computer')} to connect`
      : `Running: ${step || 'starting'}`;
    return `
      <span class="jb-res">
        ${bar(at, steps, 'run')}
        <span class="ell">${esc(text)}</span>
      </span>`;
  }

  function lastTally(last) {
    if (last.failed) {
      return `${last.failed} failed`;
    }
    if (last.state === 'failed') {
      return 'Failed';
    }
    return last.of ? `${last.done} of ${last.of}` : 'Done';
  }

  function lastRunCell(job) {
    const { going, last } = job;
    if (going) {
      return goingCell(going);
    }
    if (!last) {
      return muted('Never run');
    }

    const tone = last.state === 'failed' ? 'bad' : '';
    // one on this server has no computers to count
    const done = last.of ? last.done : Number(!tone);
    const tip = last.problem ? ` data-tip="${esc(last.problem)}"` : '';
    return `
      <span class="jb-res ${tone}"${tip}>
        ${bar(done, last.of || 1, tone)}
        <span class="ell">${esc(`${J.pastWords(last.finished || last.started)} · ${lastTally(last)}`)}</span>
      </span>`;
  }

  function nextRunCell(job) {
    const text = J.nextText(job);
    return job.on && job.next ? ell(text) : muted(text);
  }

  const isOpen = (job) => panel.shows(job.person ? 'pjob' : 'job', job.id);

  function rowClass(job) {
    const classes = [
      picked.has(job.id) && 'picked',
      isOpen(job) && 'dw-on',
      !job.on && 'off',
    ];
    return classes.filter(Boolean).join(' ');
  }

  function emptyText() {
    if (!data) {
      return 'Could not load the list.';
    }
    if (rows().length) {
      return 'No jobs match.';
    }
    return canMake() ? 'No jobs yet. Select New job to make one.' : 'No jobs yet.';
  }

  const grid = R.grid({
    el: table,
    key: 'jobs',
    sort: { key: 'next', dir: 1 },
    group: { on: true, keys: ['kind'] },
    lead: () => (canMake() ? R.grid.tickColumn('jbTick') : null),
    picked: () => picked.size,
    clear: () => untick(rows()),
    cols: [
      {
        key: 'name',
        label: 'Name',
        w: 220,
        fixed: true,
        get: (job) => job.name,
        cell: (job) => nameCell(iconOf(job), job.name),
      },
      { key: 'kind', label: 'First step', w: 150, get: groupText },
      { key: 'steps', label: 'Steps', w: 220, on: true, get: J.stepsText, cell: (job) => ell(J.stepsText(job)) },
      { key: 'where', label: 'Runs on', w: 160, on: true, get: whereText },
      { key: 'when', label: 'When', w: 190, on: true, get: J.whenWords, cell: (job) => ell(J.whenWords(job)) },
      { key: 'repeats', label: 'Repeats', w: 140, get: (job) => REPEATS[job.when] || '' },
      {
        key: 'next',
        label: 'Next run',
        w: 150,
        on: true,
        get: (job) => (job.on && job.next ? R.toMs(job.next) : Number.MAX_SAFE_INTEGER),
        text: J.nextText,
        cell: nextRunCell,
      },
      {
        key: 'last',
        label: 'Last run',
        w: 220,
        on: true,
        get: (job) => R.toMs(job.last?.started),
        text: (job) => (job.last ? J.pastWords(job.last.started) : 'Never run'),
        cell: lastRunCell,
      },
      { key: 'result', label: 'Result', w: 110, get: resultText },
      {
        key: 'status',
        label: 'Status',
        w: 110,
        on: true,
        get: (job) => statusOf(job)[0],
        cell: (job) => badge(...statusOf(job)),
      },
      { key: 'alert', label: 'Failure alert', w: 170, get: (job) => (job.alert ? 'Sends an alert' : 'No alert') },
      { key: 'by', label: 'Changed by', w: 130, get: (job) => R.personName(job.by) },
    ],
    row: (job) => ` data-jb-row="${esc(job.id)}" tabindex="0"`,
    rowClass,
    empty: emptyText,
    loading: () => !data,
    redraw: () => draw(),
  });

  const filter = R.filter.bar({
    el: $('jb-fbar'),
    store: 'rabbidlab.jobs',
    key: 'scheduled',
    grid: () => grid,
    noun: 'jobs',
    rows,
    redraw: () => draw(),
  });

  function drawNumbers() {
    const jobs = rows();
    const running = jobs.filter((job) => statusOf(job)[0] === 'Running');
    const failed = jobs.filter((job) => job.on && job.last?.state === 'failed');

    $('jb-n-all').textContent = jobs.length;
    $('jb-n-running').textContent = running.length;
    R.num($('jb-n-failed'), failed.length, true);
    $('jb-n-off').textContent = jobs.filter((job) => !job.on).length;
    $('rail-jobs').textContent = jobs.length || '';
  }

  function untick(jobs) {
    jobs.forEach(({ id }) => picked.delete(id));
    drawTicks();
  }

  function drawTicks() {
    R.grid.ticks(table, 'jbTick', picked);
    R.grid.actions($('jb-act'), picked.size, 'Select jobs first');
    grid.recount();
  }

  function markOpenRow() {
    table.querySelectorAll('[data-jb-row]').forEach((element) => {
      const id = element.dataset.jbRow;
      element.classList.toggle('dw-on', panel.shows('job', id) || panel.shows('pjob', id));
    });
  }

  function draw() {
    if (data) {
      drawNumbers();
    }
    if (!onPage() || isEditing()) {
      return;
    }

    const jobs = rows();
    const ids = new Set(jobs.map((job) => job.id));
    [...picked].filter((id) => !ids.has(id)).forEach((id) => picked.delete(id));

    $('jb-new').hidden = !canMake();
    $('jb-act').hidden = !canMake();
    filter.draw();
    grid.tools($('jb-tools'), $('jb-rows'));
    grid.draw(jobs.filter(filter.test()));
    drawTicks();
    J.panel.redraw();
  }

  // --- reading ---
  async function read() {
    const [answer] = await Promise.all([
      seesJobs() ? get('/api/jobs') : NOTHING,
      has('ad.view') ? R.personJobs.load() : null,
    ]);

    const id = panel.is('job') ? panel.key : '';
    const isThere = answer.jobs.some((job) => job.id === id);
    const runs = isThere ? await get(`/api/jobs/${id}/runs`) : null;
    return { data: answer, runs: { job: id, runs } };
  }

  function show(answer) {
    data = answer.data;
    J.panel.setRuns(answer.runs);
    R.say('jb-problem', '');
    draw();
    // Network lists the scan jobs too
    document.dispatchEvent(new CustomEvent('rabbidlab:jobs'));
    openWaiting();
  }

  function openWaiting() {
    const job = openNext && rows().find(({ id }) => id === openNext);
    if (job && onPage() && !isEditing()) {
      openNext = '';
      openPanel(job);
    }
  }

  function openPanel(job) {
    if (job.person) {
      R.personJobs.open(job.id);
    } else {
      J.panel.open(job);
    }
    markOpenRow();
  }

  async function load() {
    try {
      show(await read());
    } catch (error) {
      R.say('jb-problem', error.message);
      if (!data) {
        data = NOTHING;
        draw();
      }
    }
  }

  R.live({
    page: () => onPage() && !isEditing(),
    every: () => (!data || data.jobs.some((job) => job.going) ? 4000 : 15000),
    read,
    now: () => ({ data, runs: J.panel.runs() }),
    draw: show,
    areas: () => [table],
  });

  // --- doing things ---
  const namesOf = (jobs) => (jobs.length === 1 ? jobs[0].name : count(jobs.length, 'job'));

  function eraseText(jobs, computers) {
    if (jobs.length > 1) {
      return `${listed(jobs.map((job) => job.name))} reimage ${count(computers, 'computer')}, and erase their disks.`;
    }
    const [job] = jobs;
    const where = job.groups.length ? `${count(computers, 'computer')}: ${job.where}` : job.where;
    return `It reimages ${where}. ${J.erasedText(J.reimageStep(job))}`;
  }

  // more than a few computers and they have to type how many
  function askErase(jobs, title, button, go) {
    const erasing = jobs.filter((job) => job.erases);
    if (!erasing.length) {
      go();
      return;
    }
    const computers = erasing.reduce((sum, job) => sum + job.erases, 0);
    const type = computers > BRAKE ? String(computers) : '';
    sure(title, eraseText(erasing, computers), button, go, { type });
  }

  async function runOne(job) {
    try {
      const run = await send(`/api/jobs/${job.id}/run`, { count: job.erases });
      if (run.state === 'failed') {
        toast(`${job.name} did not run.`, run.problem || '', { tone: 'warn' });
      } else {
        toast(`${job.name} started.`, `${J.stepsText(job)}, on ${whereText(job)}.`);
      }
    } catch (error) {
      oops(error);
    }
  }

  function runNow(jobs) {
    askErase(jobs, `Run ${namesOf(jobs)} now?`, 'Run now', async () => {
      for (const job of jobs) {
        await runOne(job);
      }
      await load();
    });
  }

  async function sendOn(jobs, on) {
    try {
      for (const job of jobs) {
        await send(`/api/jobs/${job.id}/on`, { on, count: job.erases });
      }
      toast(
        `${namesOf(jobs)} turned ${on ? 'on' : 'off'}.`,
        on ? 'It runs on its schedule again.' : 'It keeps its settings and does not run.');
    } catch (error) {
      oops(error);
    }
    await load();
  }

  function turnOn(jobs, on) {
    askErase(on ? jobs : [], `Turn on ${namesOf(jobs)}?`, 'Turn on', () => sendOn(jobs, on));
  }

  async function copy(jobs) {
    const people = jobs.filter((job) => job.person);
    const others = jobs.filter((job) => !job.person);
    if (people.length) {
      await R.personJobs.copy(people);
    }

    untick(jobs);
    if (!others.length) {
      draw();
      return;
    }

    try {
      for (const job of others) {
        await send('/api/jobs', { ...J.formOf(job), id: null, name: R.copyName(job.name, data.jobs), on: false });
      }
      toast(`${namesOf(others)} copied.`, 'The copy is turned off until you turn it on.');
    } catch (error) {
      oops(error);
    }
    await load();
  }

  async function sendDelete(jobs) {
    const people = jobs.filter((job) => job.person).map((job) => job.id);
    const others = jobs.filter((job) => !job.person).map((job) => job.id);

    try {
      if (others.length) {
        await send('/api/jobs/delete', { ids: others });
      }
      if (people.length) {
        await R.personJobs.del(people);
      }
      if (others.includes(panel.key) && panel.is('job')) {
        panel.close();
      }
      toast(`${namesOf(jobs)} deleted.`, 'What has already run stays in Activity.');
    } catch (error) {
      oops(error);
    }

    untick(jobs);
    await load();
  }

  function remove(jobs) {
    const lead = [
      jobs.some((job) => !job.person) && 'A run under way finishes.',
      jobs.some((job) => job.person) && 'What is already scheduled for people still runs.',
      'What has already run stays in Activity.',
    ];
    sure(`Delete ${namesOf(jobs)}?`, lead.filter(Boolean).join(' '), 'Delete', () => sendDelete(jobs));
  }

  function edit(job) {
    if (job.person) {
      location.hash = `#jobs/person/${job.id}`;
    } else if (J.onlyScans(job)) {
      R.netjob.open({ job, after: load });
    } else {
      location.hash = `#jobs/${job.id}`;
    }
  }

  // --- clicks ---
  table.addEventListener('click', (event) => {
    const ticked = R.grid.tick(event, table, 'jbTick', picked);
    if (ticked) {
      drawTicks();
    }
    if (ticked !== null) {
      return;
    }

    const id = event.target.closest('[data-jb-row]')?.dataset.jbRow;
    const job = id && rows().find((row) => row.id === id);
    if (!job) {
      return;
    }
    if (isOpen(job)) {
      panel.close();
    } else {
      openPanel(job);
    }
  });

  table.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-jb-row]')) {
      event.target.click();
    }
  });

  function openActions(place, ids) {
    const jobs = rows().filter((job) => ids.has(job.id));
    const mine = jobs.filter((job) => job.canChange);
    const others = mine.filter((job) => !job.person);
    const off = others.filter((job) => !job.on);
    const on = others.filter((job) => job.on);

    // one for a person asks who it's for, so those run one at a time
    const person = jobs.length === 1 && jobs[0].person ? jobs[0] : null;
    let able = [];
    if (person) {
      able = [person];
    } else if (others.length === mine.length) {
      able = mine.filter((job) => !J.hasNoComputers(job));
    }

    const actions = {
      run: () => (person ? R.personRun.open({ job: person.id }) : runNow(able)),
      edit: () => edit(jobs[0]),
      copy: () => copy(mine),
      on: () => turnOn(off, true),
      off: () => turnOn(on, false),
      export: () => grid.csv(grid.sorted(jobs), 'jobs'),
      delete: () => remove(mine),
    };

    R.actions.open(place, {
      items: [
        { act: 'run', label: person ? 'Run…' : 'Run now', hint: String(able.length), disabled: !able.length },
        { act: 'edit', label: 'Edit…', disabled: jobs.length !== 1 || !mine.length },
        { act: 'copy', label: 'Copy', disabled: !mine.length },
        { act: 'on', label: 'Turn on', disabled: !off.length },
        { act: 'off', label: 'Turn off', disabled: !on.length },
        { act: 'export', label: 'Export to CSV' },
        '-',
        { act: 'delete', label: 'Delete…', hint: String(mine.length), disabled: !mine.length, danger: true },
      ],
      pick: (action) => actions[action](),
    });
  }

  function makeNew() {
    const pages = { computers: '#jobs/new', person: '#jobs/person/new' };
    if (!canManage() || !R.personJobs.canManage()) {
      location.hash = canManage() ? pages.computers : pages.person;
      return;
    }
    R.actions.open($('jb-new'), {
      items: [
        { act: 'computers', label: 'For computers', icon: 'monitor' },
        { act: 'person', label: 'For a person', icon: 'user' },
      ],
      pick: (action) => {
        location.hash = pages[action];
      },
    });
  }

  $('jb-act').addEventListener('click', () => openActions($('jb-act'), picked));
  R.grid.rightClick(table, 'jbTick', () => picked, openActions);
  $('jb-new').addEventListener('click', makeNew);
  panel.el.addEventListener('close', markOpenRow);

  document.addEventListener('rabbidlab:devlist', (event) => {
    if (event.detail === 'people' && data) {
      draw();
    }
  });

  // for the number in the sidebar
  document.addEventListener('rabbidlab:me', () => {
    if (canSee() && !data) {
      load();
    }
  });

  // --- for other pages ---
  function open(id) {
    openNext = id;
    if (location.hash === '#jobs') {
      load();
    } else {
      location.hash = '#jobs';
    }
  }

  // over the page they're on, like Network's scan jobs
  async function showHere(id) {
    if (!find(id)) {
      await load();
    }
    if (find(id)) {
      J.panel.open(find(id));
    }
  }

  function showList() {
    $('jb-list-view').hidden = false;
    if (data) {
      draw();
    } else {
      R.skeleton(table, 'rows', 6);
    }
    load();
  }

  Object.assign(J, {
    load,
    loaded: () => !!data,
    find,
    names,
    canManage,
    seesDevices: () => data.seesDevices,
    statusOf,
    whereText,
    runCell: lastRunCell,
    bar,
    edit,
    runNow,
    turnOn,
    remove,
    markOpenRow,
    showList,
    open,
    show: showHere,
  });

  function homeRow(job) {
    return {
      id: `${job.person ? 'person' : 'job'}|${job.id}`,
      icon: iconOf(job),
      name: job.name,
      last: resultText(job),
      on: whereText(job),
      text: J.nextText(job),
      at: job.on && job.next,
    };
  }

  // the failed ones first, then what runs soonest
  function sortHome(list) {
    const isFailed = (row) => Number(row.last === 'Failed');
    const time = (row) => Date.parse(row.at) || Infinity;
    return list.toSorted((a, b) => isFailed(b) - isFailed(a) || time(a) - time(b) || a.name.localeCompare(b.name));
  }

  R.homePart('jobs', {
    group: 'Automation',
    title: 'Jobs',
    icon: 'history',
    about: 'Your jobs, when each ran and runs next',
    can: canSee,
    open: ['Jobs', '#jobs'],
    cols: ['Job', 'Last run', 'Runs on', 'Next run'],
    none: 'No jobs yet.',
    every: 30000,
    read: async () => {
      await load();
      return rows().map(homeRow);
    },
    rows: (list) => sortHome(list).map((row) => ({
      id: row.id,
      tone: { Failed: 'bad', Running: 'warn' }[row.last] || '',
      icon: row.icon,
      name: row.name,
      v: [row.last, row.on, { text: row.text, n: Date.parse(row.at) || '' }],
    })),
    go: (id) => {
      const [kind, key] = id.split('|');
      if (kind === 'person') {
        R.personJobs.open(key);
      } else {
        showHere(key);
      }
    },
  });
})();
