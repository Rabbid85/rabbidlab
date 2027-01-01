// Devices, Printers: every document waiting on the print servers, and what can be done to one
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, get, send, clock, toMs } = R;
  const { head, section, strip, facts, qa, nameCell, ell, many } = R;
  const P = D.printers;

  const VERBS = {
    pause: ['Pausing', 'Paused'],
    resume: ['Resuming', 'Resumed'],
    restart: ['Restarting', 'Restarted'],
    cancel: ['Cancelling', 'Cancelled'],
  };
  const STATES = {
    Error: ['alert', 'bad'],
    Offline: ['alert', 'bad'],
    'Out of paper': ['alert', 'bad'],
    Paused: ['pause', 'warn'],
    Printing: ['printer', 'on'],
    Printed: ['check', 'ok'],
    Cancelling: ['x', ''],
  };

  const canManage = () => has('seats.printers');
  const pagesText = (job) => `${job.printed} of ${job.pages}`;

  // the id Windows gives a job is only unique in its own queue
  function jobsOf(queue) {
    return queue.jobs.map((job) => ({
      ...job,
      id: `${queue.share}|${job.id}`,
      number: job.id,
      name: job.document,
      printer: queue.printer,
      server: queue.server,
      share: queue.share,
    }));
  }

  // --- cells ---
  function stateCell(job) {
    const [icon, tone] = STATES[job.state] || ['clock', ''];
    return `<span class="pq-state ${tone}">${svg(icon)}${esc(job.state)}</span>`;
  }

  function pagesCell(job) {
    const total = Math.max(job.pages, 1);
    return `
      <span class="pq-pages"><progress max="${total}" value="${Math.min(job.printed, total)}"></progress>${pagesText(job)}</span>`;
  }

  // what a job can be told, Pause or Resume depending on what it's doing
  function actionsFor(job) {
    const first = job.state === 'Paused' ? ['resume', 'play', 'Resume'] : ['pause', 'pause', 'Pause'];
    return [first, ['restart', 'restart', 'Restart'], ['cancel', 'x', 'Cancel']];
  }

  function rowButtons(job) {
    if (!canManage()) {
      return '';
    }
    const buttons = actionsFor(job).map(([action, icon, label]) => `
      <button type="button" class="icon" data-pq-act="${action}" data-pq-id="${esc(job.id)}" data-tip="${label}"
        aria-label="${label} ${esc(job.document)}">${svg(icon)}</button>`);
    return `<span class="pq-acts">${buttons.join('')}</span>`;
  }

  const DOCUMENT = {
    key: 'document',
    label: 'Document',
    w: 200,
    fixed: true,
    get: (j) => j.document,
    cell: (j) => nameCell('printer', j.document),
  };
  const PRINTER = { key: 'printer', label: 'Printer', w: 150, on: true, get: (j) => j.printer, cell: (j) => ell(j.printer) };
  const SERVER = { key: 'server', label: 'Print server', w: 120, get: (j) => j.server };
  const POSITION = { key: 'position', label: 'Position', w: 80, get: (j) => j.position };
  const NUMBER = { key: 'id', label: 'Job ID', w: 80, get: (j) => j.number };
  const PROGRESS = [
    { key: 'state', label: 'Status', w: 125, on: true, get: (j) => j.state, cell: stateCell },
    { key: 'pages', label: 'Pages', w: 140, on: true, get: (j) => j.pages, text: pagesText, cell: pagesCell },
    { key: 'owner', label: 'Owner', w: 130, on: true, get: (j) => j.owner || '' },
    { key: 'computer', label: 'Computer', w: 120, on: true, get: (j) => j.computer || '' },
    {
      key: 'submitted',
      label: 'Submitted',
      w: 110,
      on: true,
      get: (j) => toMs(j.submitted),
      text: (j) => clock(j.submitted),
      cell: (j) => R.muted(clock(j.submitted)),
    },
  ];

  const FILTERS = [['Print job', [
    { key: 'printer', label: 'Printer', type: 'choice', get: (j) => j.printer },
    { key: 'owner', label: 'Owner', type: 'choice', get: (j) => j.owner || '' },
    { key: 'state', label: 'Status', type: 'choice', get: (j) => j.state },
    { key: 'computer', label: 'Computer', type: 'choice', get: (j) => j.computer || '' },
    { key: 'document', label: 'Document', type: 'text', get: (j) => j.document },
    { key: 'pages', label: 'Pages', type: 'number', get: (j) => j.pages },
    { key: 'server', label: 'Print server', type: 'choice', get: (j) => j.server },
  ]]];

  // --- the list ---
  let latest = { jobs: null, problem: '' };
  let madeGrid = null;

  const allJobs = () => latest.jobs || [];
  const findJob = (id) => allJobs().find((job) => job.id === id);

  async function readJobs() {
    try {
      const queues = await get('/api/devices/printers/jobs');
      return { jobs: queues.flatMap(jobsOf), problem: '' };
    } catch (error) {
      return { jobs: latest.jobs, problem: error.message };
    }
  }

  function emptyText() {
    return latest.jobs ? 'No documents are waiting in any print queue.' : `Could not load the print jobs. ${latest.problem}`;
  }

  function grid() {
    madeGrid ||= R.grid({
      el: $('dv-pjobs'),
      key: 'pjobs',
      sort: { key: 'submitted', dir: 1 },
      cols: [DOCUMENT, PRINTER, ...PROGRESS, SERVER, POSITION, NUMBER],
      lead: () => (canManage() ? R.grid.tickColumn('pjTick') : null),
      tail: { w: 100, cell: rowButtons },
      row: (job) => ` data-row="printjob:${esc(job.id)}"`,
      empty: emptyText,
      loading: () => !latest.jobs && !latest.problem,
      redraw: () => D.draw(),
      picked: () => list.rows().length,
      clear: () => list.clear(),
    });
    return madeGrid;
  }

  const list = R.tickedList({
    table: $('dv-pjobs'),
    attr: 'pjTick',
    grid,
    rows: allJobs,
    file: 'print-jobs-ticked',
    changed: () => D.drawPicked(),
    menu: openMenu,
    open: (row) => {
      if (panel.shows('devices', row)) {
        panel.close();
      } else {
        openJob(findJob(row.slice('printjob:'.length)));
      }
    },
  });

  function takeJobs(read) {
    latest = read;
    for (const id of list.picked) {
      if (!findJob(id)) {
        list.picked.delete(id);
      }
    }
  }

  async function load() {
    takeJobs(await readJobs());
  }

  const live = R.live({
    page: () => P.isJobsOpen(),
    every: 5000,
    read: readJobs,
    now: () => latest,
    draw: (read) => {
      takeJobs(read);
      D.draw();
    },
    areas: () => [$('dv-pjobs')],
  });

  // --- changing them ---
  async function sendChange(changed, action) {
    const byShare = Map.groupBy(changed, (job) => job.share);
    const problems = [];
    let done = 0;

    const { problem } = await R.sendEach([...byShare], async ([share, inQueue]) => {
      const answer = await send('/api/devices/printers/jobs', { share, ids: inQueue.map((job) => job.number), action });
      done += answer.done;
      problems.push(...answer.problems);
    });
    if (problem) {
      problems.push(problem);
    }

    return { done, problem: problems[0] };
  }

  async function change(changed, action, host) {
    const [doing, did] = VERBS[action];
    if (host) {
      R.busy(host, doing, many(changed.length, 'print job'));
    }
    const { done, problem } = await sendChange(changed, action);
    if (host) {
      R.busy(host, '');
    }

    // they closed Confirm it's you
    if (!done && !problem) {
      return;
    }

    if (problem) {
      toast(done ? `Done for ${done} of ${changed.length}.` : 'The print jobs could not be changed.', problem, { tone: 'warn' });
    } else {
      toast(`${did} ${many(done, 'print job')}.`, changed.length === 1 ? changed[0].document : '');
    }

    list.untick(changed);
    P.queue.clearTicks();
    live.now();
    P.queue.read();
  }

  function askChange(changed, action, host = null) {
    if (action !== 'cancel') {
      change(changed, action, host);
      return;
    }

    const title = changed.length === 1 ? 'Cancel this print job?' : `Cancel ${changed.length} print jobs?`;
    const lead = 'The documents are removed from the queue and do not print.';
    sure(title, lead, 'Cancel jobs', () => change(changed, action, host));
  }

  function openMenu(place, ticked, host = null) {
    R.actions.open(place, {
      items: [
        { act: 'pause', label: 'Pause' },
        { act: 'resume', label: 'Resume' },
        { act: 'restart', label: 'Restart' },
        '-',
        { act: 'cancel', label: 'Cancel…', hint: String(ticked.length), danger: true },
      ],
      pick: (action) => askChange(ticked, action, host),
    });
  }

  $('dv-pjobs').addEventListener('click', (event) => {
    const button = event.target.closest('[data-pq-act]');
    if (button) {
      askChange([findJob(button.dataset.pqId)], button.dataset.pqAct);
    }
  });

  // --- one of them in the panel ---
  let shown = null;
  const isShown = () => !!shown && panel.shows('devices', `printjob:${shown.id}`);

  function openJob(job) {
    shown = job;
    const buttons = actionsFor(job).map(([action, icon, label]) => qa(`data-pj-act="${action}"`, icon, label));
    const submitted = new Date(job.submitted).toLocaleString([], { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });

    panel.body.innerHTML = head('printer', job.document, `${job.printer} · ${job.server}`)
      + (canManage() ? `<div class="dw-bar">${buttons.join('')}</div>` : '')
      + strip([
        ['Status', stateCell(job)],
        ['Pages', pagesText(job)],
        ['Owner', esc(job.owner || 'Unknown')],
        ['Computer', esc(job.computer || 'Unknown')],
      ])
      + section('Details', facts([
        ['Submitted', job.submitted ? submitted : ''],
        ['Position in queue', job.position],
        ['Job ID', job.number],
        ['Printer', esc(job.printer)],
        ['Share', `<span class="mono">${esc(job.share)}</span>`],
      ], 'wide'));
    panel.open('devices', `printjob:${job.id}`);
    D.mark();
  }

  function drawAfter() {
    list.draw();
    if (!isShown()) {
      return;
    }

    // gone means it printed, or someone cancelled it
    const now = findJob(shown.id);
    if (!now) {
      panel.close();
    } else if (JSON.stringify(now) !== JSON.stringify(shown)) {
      openJob(now);
    }
  }

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-pj-act]');
    if (button && isShown()) {
      askChange([shown], button.dataset.pjAct, panel.body);
    }
  });

  // --- how long finished ones are kept, in Settings ---
  let choices = [];

  function drawKeep(keep) {
    $('ph-keep').innerHTML = choices.map((days) => `
      <button type="button" data-ph-keep="${days}" aria-pressed="${days === keep}">${days} days</button>`).join('');
  }

  document.addEventListener('rabbidlab:me', async () => {
    if (!has('seats.settings')) {
      return;
    }
    const history = await get('/api/devices/printers/history?count=0').catch(() => null);
    if (history) {
      choices = history.choices;
      drawKeep(history.keep);
    }
  });

  $('ph-keep').addEventListener('click', async (event) => {
    const button = event.target.closest('[data-ph-keep]');
    if (!button) {
      return;
    }

    try {
      const { keep } = await send('/api/devices/printers/history/keep', { days: Number(button.dataset.phKeep) });
      drawKeep(keep);
      toast('Print job history setting saved.', `Finished print jobs are kept for ${keep} days.`);
    } catch (error) {
      R.oops(error);
    }
  });

  P.jobs = {
    grid,
    filters: FILTERS,
    rows: allJobs,
    count: () => latest.jobs?.length ?? '',
    load,
    reload: live.now,
    drawAfter,
    emptyText,
    actions: {
      can: canManage,
      count: () => list.rows().length,
      open: list.openMenu,
    },
    jobsOf,
    askChange,
    openMenu,
    rowButtons,
    queueColumns: [DOCUMENT, ...PROGRESS, POSITION, NUMBER],
  };
})();
