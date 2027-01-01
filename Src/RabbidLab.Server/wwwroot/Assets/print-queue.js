// Devices, Printers: the Queue and History tabs of a printer on a print server
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, get, send, toMs, section, ell, oops } = R;
  const P = D.printers;

  const ACTIONS = {
    pause: { doing: 'Pausing printing', done: 'Printing paused.' },
    resume: { doing: 'Resuming printing', done: 'Printing resumed.' },
    purge: { doing: 'Cancelling all jobs', done: 'All print jobs cancelled.' },
  };

  const canManage = () => has('seats.printers');

  let queue = null; // { share, jobs, problem }
  let history = null; // { share, rows, servers, keep, error }
  const picked = new Set();

  // null when it's still another printer's
  const queueOf = (printer) => (queue?.share === printer.share ? queue : null);
  const historyOf = (printer) => (history?.share === printer.share ? history : null);

  // --- the queue ---
  function readQueue(printer) {
    return get(`/api/devices/printers/queue?share=${encodeURIComponent(printer.share)}`)
      .then((read) => ({ ...read, jobs: P.jobs.jobsOf(read) }));
  }

  function takeQueue(read) {
    queue = read;
    for (const id of picked) {
      if (!queue.jobs.some((job) => job.id === id)) {
        picked.delete(id);
      }
    }
  }

  const live = R.live({
    page: () => !!P.panel.queueShown(),
    every: 5000,
    read: () => readQueue(P.panel.queueShown().printer),
    now: () => queue,
    draw: (read) => {
      takeQueue(read);
      P.panel.draw();
    },
    // Windows gives each read its own time
    key: (read) => read && { ...read, at: '' },
  });

  let queueGrid = null;
  let drawn = null; // the printer they show

  function drawQueue(printer) {
    drawn = printer;
    queueGrid ||= R.grid({
      el: () => $('pq-jobs'),
      key: 'pqueue',
      sort: { key: 'position', dir: 1 },
      cols: P.jobs.queueColumns,
      lead: () => (canManage() ? R.grid.tickColumn('pqTick') : null),
      tail: { w: 100, cell: P.jobs.rowButtons },
      empty: () => 'No jobs in the queue.',
      loading: () => !queueOf(drawn),
      redraw: () => P.panel.draw(),
    });
    queueGrid.draw(queueOf(printer)?.jobs || []);
    drawTicks();
  }

  function actionsHtml() {
    const count = picked.size ? ` <small>${picked.size}</small>` : '';
    return `
      <button type="button" class="small" data-pq-acts${picked.size ? '' : ' disabled'}>
        Actions${count}${svg('chevron-down')}
      </button>`;
  }

  function drawTicks() {
    R.grid.ticks($('pq-jobs'), 'pqTick', picked);
    const button = panel.body.querySelector('[data-pq-acts]');
    if (button) {
      button.outerHTML = actionsHtml();
    }
  }

  function queueHtml(printer) {
    const read = queueOf(printer);
    return section(`Queue${read ? ` <small>${read.jobs.length}</small>` : ''}`, `
      ${read?.problem ? `<p class="hint problem">${esc(read.problem)}</p>` : ''}
      <div class="table adt pq-table" id="pq-jobs"></div>
      <p class="hint">Refreshed from ${esc(printer.server)} every 5 seconds.</p>`, canManage() ? actionsHtml() : '');
  }

  // --- the history ---
  function dayAndTime(iso) {
    return new Date(iso).toLocaleString([], { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
  }

  function resultCell(job) {
    const isPrinted = job.result === 'Printed';
    return `<span class="pq-state ${isPrinted ? 'ok' : ''}">${svg(isPrinted ? 'check' : 'x')}${esc(job.result)}</span>`;
  }

  const HISTORY_COLUMNS = [
    {
      key: 'at',
      label: 'Finished',
      w: 140,
      fixed: true,
      get: (job) => toMs(job.at),
      text: (job) => dayAndTime(job.at),
      cell: (job) => R.muted(dayAndTime(job.at)),
    },
    {
      key: 'document',
      label: 'Document',
      w: 200,
      on: true,
      get: (job) => job.document,
      cell: (job) => `<b class="ell">${esc(job.document)}</b>`,
    },
    { key: 'owner', label: 'Owner', w: 120, on: true, get: (job) => job.owner || '' },
    { key: 'computer', label: 'Computer', w: 110, on: true, get: (job) => job.computer || '' },
    { key: 'pages', label: 'Pages', w: 70, on: true, get: (job) => job.pages },
    { key: 'result', label: 'Result', w: 160, on: true, get: (job) => job.result, cell: resultCell },
  ];

  let historyGrid = null;

  function drawHistory(printer) {
    historyGrid ||= R.grid({
      el: () => $('pq-hist'),
      key: 'phistory',
      sort: { key: 'at', dir: -1 },
      cols: HISTORY_COLUMNS,
      empty: () => 'No finished jobs yet.',
      loading: () => !history,
      redraw: () => P.panel.draw(),
    });
    historyGrid.draw(historyOf(printer)?.rows || []);
  }

  async function readHistory(printer) {
    const { share } = printer;
    let read;
    try {
      read = await get(`/api/devices/printers/history?share=${encodeURIComponent(share)}`);
    } catch (error) {
      read = { rows: [], servers: [], error: error.message };
    }

    const shown = P.panel.queueShown();
    if (shown?.tab === 'history' && shown.printer.share === share) {
      history = { ...read, share };
      P.panel.draw();
    }
  }

  function historyHtml(printer) {
    const read = historyOf(printer);
    const problems = (read?.servers || []).filter((server) => server.problem).map((server) => `
      <p class="hint warn pq-why">${svg('alert')}<span>${esc(server.problem)}</span></p>`);

    return section(`History${read ? ` <small>${read.rows.length}</small>` : ''}`, `
      ${read?.error ? `<p class="hint problem">${esc(read.error)}</p>` : ''}
      ${problems.join('')}
      <div class="table adt pq-table" id="pq-hist"></div>
      <p class="hint">
        Jobs that finished in the last ${read?.keep || 30} days, read from the PrintService log on ${esc(printer.server)} every few minutes.
        How long they are kept is in Settings, Devices.
      </p>`);
  }

  // --- a printer was opened, or another of its tabs ---
  function read() {
    const shown = P.panel.queueShown();
    if (!shown) {
      return;
    }

    if (queue && !queueOf(shown.printer)) {
      queue = null;
      picked.clear();
    }
    live.now();
    if (shown.tab === 'history') {
      history = null;
      readHistory(shown.printer);
    }
  }

  // --- pause, resume or empty the whole queue ---
  async function sendChange(printer, action) {
    const { doing, done } = ACTIONS[action];
    R.busy(panel.body, doing, printer.name);
    try {
      await send('/api/devices/printers/queue', { share: printer.share, action });
      toast(done, `${printer.name} on ${printer.server}.`);
    } catch (error) {
      oops(error);
    }
    R.busy(panel.body, '');

    await D.reload();
    read();
  }

  function change(printer, action) {
    if (action !== 'purge') {
      sendChange(printer, action);
      return;
    }

    const title = `Cancel all jobs on ${printer.name}?`;
    const lead = 'Every document waiting in this queue is removed and does not print.';
    sure(title, lead, 'Cancel all jobs', () => sendChange(printer, action));
  }

  // --- clicks in the queue ---
  panel.el.addEventListener('click', (event) => {
    const table = $('pq-jobs');
    if (!table || !queue || !P.panel.queueShown()) {
      return;
    }

    if (R.grid.tick(event, table, 'pqTick', picked)) {
      drawTicks();
      return;
    }

    const menuButton = event.target.closest('[data-pq-acts]');
    const button = event.target.closest('[data-pq-act]');
    if (menuButton) {
      P.jobs.openMenu(menuButton, queue.jobs.filter((job) => picked.has(job.id)), panel.body);
    } else if (button) {
      P.jobs.askChange([queue.jobs.find((job) => job.id === button.dataset.pqId)], button.dataset.pqAct, panel.body);
    }
  });

  // the panel draws the table again, so this listens on the panel
  R.grid.rightClick(panel.el, 'pqTick', () => picked, (place, keys) => {
    P.jobs.openMenu(place, queue.jobs.filter((job) => keys.has(job.id)), panel.body);
  });

  P.queue = {
    html: (printer, tab) => (tab === 'queue' ? queueHtml(printer) : historyHtml(printer)),
    fill: (printer, tab) => (tab === 'queue' ? drawQueue(printer) : drawHistory(printer)),
    count: (printer) => queueOf(printer)?.jobs.length ?? printer.jobs,
    read,
    change,
    clearTicks: () => picked.clear(),
  };
})();
