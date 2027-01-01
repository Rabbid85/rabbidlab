// Network: the jobs that scan it, and the box over the page until something was scanned
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, panel, count, badge, nameCell } = R;
  const N = R.network;

  const table = $('net-jobs');
  const gate = $('net-gate');
  const picked = new Set(); // ids

  const jobs = () => N.data()?.jobs.list || [];

  // --- the grid ---
  function stepText(step) {
    if (step.kind !== 'scan' || !step.scan) {
      return step.title;
    }
    const { targets } = step.scan;
    return `${R.netjob.label(targets)} · ${count(targets.length, 'range')}`;
  }

  function rowClass(job) {
    const classes = [
      picked.has(job.id) && 'picked',
      panel.shows('job', job.id) && 'dw-on',
      !job.on && 'off',
    ];
    return classes.filter(Boolean).join(' ');
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 200,
      fixed: true,
      get: (job) => job.name,
      cell: (job) => nameCell('radar', job.name),
    },
    {
      key: 'what',
      label: 'Ranges',
      w: 220,
      on: true,
      get: (job) => job.steps.map(stepText).join(' → '),
    },
    {
      key: 'when',
      label: 'When',
      w: 190,
      on: true,
      get: (job) => R.jobs.whenWords(job),
    },
    {
      key: 'next',
      label: 'Next run',
      w: 140,
      on: true,
      get: (job) => R.jobs.nextText(job),
    },
    {
      key: 'last',
      label: 'Last run',
      w: 200,
      on: true,
      get: (job) => R.toMs(job.last?.started),
      text: (job) => (job.last ? R.jobs.pastWords(job.last.started) : 'Never run'),
      cell: (job) => R.jobs.runCell(job),
    },
    {
      key: 'status',
      label: 'Status',
      w: 100,
      on: true,
      get: (job) => R.jobs.statusOf(job)[0],
      cell: (job) => badge(...R.jobs.statusOf(job)),
    },
  ];

  const grid = R.grid({
    el: table,
    store: 'rabbidlab.network',
    key: 'scanjobs',
    cols: COLUMNS,
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('netJtick'),
    row: (job) => ` data-net-job="${esc(job.id)}" tabindex="0"`,
    rowClass,
    empty: () => 'No scan jobs yet. Make one to scan on a schedule.',
    loading: () => !N.data(),
    redraw: () => draw(),
    picked: () => picked.size,
    clear() {
      picked.clear();
      drawTicks();
    },
  });

  // --- the box ---
  function isGated() {
    const data = N.data();
    return !!data && !data.jobs.any && !data.devices.length && !data.lastScan && !data.scan;
  }

  function drawGate() {
    gate.hidden = !isGated();
    if (gate.hidden) {
      return;
    }

    const canScan = N.canScan();
    const lead = canScan
      ? 'Rabbid Lab does not ping or probe any address until you choose what to scan. Scan now runs once. A scan job repeats on a schedule.'
      : 'Rabbid Lab does not ping or probe any address until someone who can scan the network does.';
    const canMakeJob = N.data().jobs.canMake;
    gate.innerHTML = `
      <div class="dgate-card">
        <span class="big-ic">${svg('radar')}</span>
        <div class="ustatus-text">
          <b>The network has not been scanned</b>
          <span>${lead}</span>
        </div>
        <div class="dgate-acts">
          ${canScan ? '<button type="button" class="primary" data-net-first>Scan now</button>' : ''}
          ${canMakeJob ? '<button type="button" data-net-setup>New scan job</button>' : ''}
        </div>
      </div>`;
  }

  // --- drawing ---
  function drawTicks() {
    R.grid.ticks(table, 'netJtick', picked);
    R.grid.actions($('net-jact'), picked.size, 'Select jobs first');
    grid.recount();
  }

  function draw() {
    drawGate();
    const data = N.data();
    const isShown = !!data?.jobs.list && !isGated();
    $('net-sby').hidden = !isShown;
    if (!isShown) {
      return;
    }

    for (const id of [...picked]) {
      if (!jobs().some((job) => job.id === id)) {
        picked.delete(id);
      }
    }
    $('net-newjob').hidden = !data.jobs.canMake;
    grid.tools($('net-jtools'), $('net-jrows'));
    grid.draw(jobs());
    drawTicks();
  }

  // --- the menu ---
  function openMenu(place, ids) {
    const chosen = jobs().filter((job) => ids.has(job.id));
    const changeable = chosen.filter((job) => job.canChange);
    const run = {
      run: () => R.jobs.runNow(changeable),
      edit: () => R.jobs.edit(chosen[0]),
      on: () => R.jobs.turnOn(changeable.filter((job) => !job.on), true),
      off: () => R.jobs.turnOn(chosen.filter((job) => job.on), false),
      delete() {
        R.jobs.remove(chosen);
        chosen.forEach((job) => picked.delete(job.id));
      },
    };
    R.actions.open(place, {
      items: [
        { act: 'run', label: 'Run now', hint: String(changeable.length), disabled: !changeable.length },
        { act: 'edit', label: 'Edit…', disabled: chosen.length !== 1 || !changeable.length },
        { act: 'on', label: 'Turn on', disabled: !changeable.some((job) => !job.on) },
        { act: 'off', label: 'Turn off', disabled: !chosen.some((job) => job.on) },
        '-',
        { act: 'delete', label: 'Delete…', hint: String(chosen.length), danger: true },
      ],
      pick: (act) => run[act](),
    });
  }

  // --- clicks ---
  const openNewJob = () => R.netjob.open({ after: () => N.load() });

  gate.addEventListener('click', (event) => {
    if (event.target.closest('[data-net-setup]')) {
      openNewJob();
    } else if (event.target.closest('[data-net-first]')) {
      N.openScanNow();
    }
  });
  $('net-newjob').addEventListener('click', openNewJob);
  $('net-alljobs').addEventListener('click', () => { location.hash = '#jobs'; });
  $('net-jact').addEventListener('click', () => openMenu($('net-jact'), picked));
  R.grid.rightClick(table, 'netJtick', () => picked, openMenu);

  table.addEventListener('click', (event) => {
    const isTicked = R.grid.tick(event, table, 'netJtick', picked);
    if (isTicked !== null) {
      if (isTicked) {
        drawTicks();
      }
      return;
    }
    const row = event.target.closest('[data-net-job]');
    if (row && !event.target.closest('input, button, a')) {
      R.jobs.show(row.dataset.netJob);
    }
  });
  table.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-net-job]')) {
      event.target.click();
    }
  });

  N.jobs = {
    draw,
    mark() {
      for (const row of table.querySelectorAll('[data-net-job]')) {
        row.classList.toggle('dw-on', panel.shows('job', row.dataset.netJob));
      }
    },
  };
})();
