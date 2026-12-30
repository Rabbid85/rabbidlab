// Imaging, New computers: the ones started from the boot media, and how far the approved ones are
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, esc, svg, panel, toast, sure, get, send, when, head, section, strip, qa, nameCell, ell, muted, toMs } = R;

  const VIA = { usb: 'USB drive', iso: 'ISO file', network: 'Network boot' };
  const INSTALLING = {
    waiting: 'Approved',
    restarting: 'Approved',
    erasing: 'Erasing the disk',
    downloading: 'Downloading the image',
    applying: 'Installing Windows',
    starting: 'Starting Windows',
  };
  const HAS_PERCENT = ['downloading', 'applying'];

  const table = $('im-pc-table');
  let data = null;

  // the ones that wait, then the ones approved in the last week
  const rowsIn = ({ waiting, installs }) => [...waiting, ...installs];
  const rows = () => (data ? rowsIn(data) : []);
  const find = (id) => rows().find((computer) => computer.id === id);

  // --- in words ---
  // a computer has a name once it's approved
  const isApproved = (computer) => Boolean(computer.computer);
  const isInstalling = (computer) => computer.state in INSTALLING;
  const modelOf = ({ maker, model }) => [maker, model].filter(Boolean).join(' ') || 'Unknown model';
  const viaText = ({ via }) => VIA[via] || 'Boot media';

  function nameOf(computer) {
    if (isApproved(computer)) {
      return computer.computer;
    }
    return computer.serial ? `Serial ${computer.serial}` : modelOf(computer);
  }

  // how far the install is, then how its setup went
  function stateOf(computer) {
    const { state, percent, run } = computer;
    if (!isApproved(computer)) {
      return computer.here ? ['waiting', 'Waiting for approval'] : ['offline', 'Not responding'];
    }
    if (isInstalling(computer)) {
      const done = percent && HAS_PERCENT.includes(state) ? `, ${percent}%` : '';
      return ['run', INSTALLING[state] + done];
    }
    if (state === 'failed') {
      return ['bad', 'Failed'];
    }
    if (run?.state === 'running') {
      return ['run', `Setting up, step ${run.at + 1} of ${run.steps}`];
    }
    return run?.state === 'failed' ? ['bad', 'Setup failed'] : ['online', 'Done'];
  }

  function problemOf({ problem, run }) {
    return problem || (run?.state === 'failed' && run.problem) || '';
  }

  const canApprove = (computer) => Boolean(data?.canApprove && !isApproved(computer) && computer.here);

  // --- the list ---
  function setupCell(computer) {
    return canApprove(computer)
      ? `<button type="button" class="small primary" data-pc-approve="${esc(computer.id)}">Approve…</button>`
      : ell(computer.setupName || '');
  }

  const codeCell = (text) => `<span class="mono muted">${esc(text || '')}</span>`;

  const COLUMNS = [
    { key: 'serial', label: 'Computer', w: 200, fixed: true, get: nameOf, cell: (computer) => nameCell('laptop', nameOf(computer)) },
    { key: 'model', label: 'Model', w: 170, on: true, get: modelOf },
    {
      key: 'state',
      label: 'State',
      w: 210,
      on: true,
      get: (computer) => stateOf(computer)[1],
      cell: (computer) => I.stateMark(stateOf(computer), problemOf(computer)),
    },
    { key: 'setup', label: 'Setup', w: 150, on: true, get: (computer) => computer.setupName || '', cell: setupCell },
    { key: 'via', label: 'Started from', w: 120, on: true, get: viaText },
    {
      key: 'mac',
      label: 'MAC address',
      w: 160,
      on: true,
      get: (computer) => computer.mac || '',
      cell: (computer) => codeCell(computer.mac),
    },
    {
      key: 'address',
      label: 'IP address',
      w: 130,
      get: (computer) => computer.address || '',
      cell: (computer) => codeCell(computer.address),
    },
    {
      key: 'started',
      label: 'Started',
      w: 130,
      on: true,
      nofilter: true,
      get: (computer) => toMs(computer.started),
      text: (computer) => computer.started,
      cell: (computer) => muted(when(computer.started)),
    },
  ];

  const grid = R.grid({
    el: table,
    key: 'imaging-new',
    sort: { key: 'started', dir: -1 },
    lead: R.grid.tickColumn('pcTick', nameOf),
    cols: COLUMNS,
    row: (computer) => ` data-row="${esc(computer.id)}" tabindex="0"`,
    rowClass: I.rowClass('newpc'),
    empty: () => 'No new computers. A computer started from the boot media shows up here.',
    loading: () => !data,
    picked: () => list.rows().length,
    redraw: draw,
  });

  const list = R.tickedList({
    table,
    attr: 'pcTick',
    grid: () => grid,
    rows,
    file: 'new-computers-ticked',
    open: I.toggle('newpc', find, openPanel),
    changed: () => {
      R.grid.actions($('im-pc-act'), list.rows().length, 'Select computers first');
      grid.recount();
    },
  });

  function draw() {
    if (data) {
      $('im-n-new').textContent = data.waiting.length || '';
    }
    if (I.list !== 'computers') {
      return;
    }

    grid.tools($('im-pc-tools'), $('im-pc-rows'));
    grid.draw(rows());
    list.draw();
    if (panel.is('newpc')) {
      const open = find(panel.key);
      if (open) {
        I.redrawPanel(panelHtml(open));
      } else {
        panel.close();
      }
    }
  }

  async function load() {
    data = await get('/api/imaging/new');
    draw();
  }

  table.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-pc-approve]');
    if (button) {
      I.openApprove(find(button.dataset.pcApprove));
    }
  });

  $('im-pc-act').addEventListener('click', () => {
    const picked = list.rows();
    const isReady = picked.length === 1 && canApprove(picked[0]);
    list.openActions($('im-pc-act'), {
      first: data.canApprove ? [{ act: 'approve', label: 'Approve…', disabled: !isReady }] : [],
      last: I.canManage() ? [{ act: 'remove', label: 'Remove from list…', hint: String(picked.length), danger: true }] : [],
      pick: (act) => {
        if (act === 'approve') {
          I.openApprove(picked[0]);
        } else {
          removeComputers(picked);
        }
      },
    });
  });

  // --- the side panel ---
  const diskText = ({ name, size }) => `${name || 'Disk'}, ${Math.round(size / 1e9).toLocaleString()} GB`;

  function howText(computer) {
    if (!isApproved(computer)) {
      return computer.here
        ? 'Nothing on it has been changed.'
        : 'Nothing on it has been changed. It stopped responding: start it from the boot media again to approve it.';
    }
    if (isInstalling(computer)) {
      return 'Its disk is being erased and set up. Keep it plugged in and on the network cable.';
    }
    return computer.state === 'done' ? 'It is in Devices now, approved.' : 'Start it from the boot media to try again.';
  }

  function factsOf(computer) {
    const { serial, memory, disks, mac, address, by, finished, heard } = computer;
    return [
      ['Serial number', serial || 'None'],
      ['Model', modelOf(computer)],
      !isApproved(computer) && ['Memory', memory ? I.memoryText(memory) : 'Unknown'],
      disks && ['Disks', disks.map(diskText).join('; ') || 'None found'],
      ['MAC address', mac || 'Unknown'],
      ['IP address', address || 'Unknown'],
      by && ['Approved by', by],
      finished && ['Finished', when(finished)],
      heard && ['Last response', when(heard)],
    ].filter(Boolean);
  }

  function actionBar(computer) {
    const approve = `
      <button type="button" class="primary dw-edit" data-pc-approve>
        ${svg('check')}<span>Approve…</span>
      </button>`;
    return `
      <div class="dw-bar">
        ${canApprove(computer) ? approve : ''}
        ${isInstalling(computer) ? '' : qa('data-pc-remove', 'trash', 'Remove from list')}
      </div>`;
  }

  function panelHtml(computer) {
    const problem = problemOf(computer);
    return [
      head('laptop', nameOf(computer), modelOf(computer)),
      I.canManage() ? actionBar(computer) : '',
      strip([
        ['State', I.stateMark(stateOf(computer))],
        computer.setupName ? ['Setup', esc(computer.setupName)] : ['Started from', esc(viaText(computer))],
        ['Started', esc(when(computer.started))],
      ]),
      problem ? `<p class="hint problem">${esc(problem)}</p>` : '',
      section('Details', I.factList(factsOf(computer))),
      `<p class="im-under">${howText(computer)}</p>`,
    ].join('');
  }

  function openPanel(computer) {
    I.openPanel(table, 'newpc', computer.id, panelHtml(computer));
  }

  panel.el.addEventListener('click', ({ target }) => {
    const computer = panel.is('newpc') && find(panel.key);
    if (!computer) {
      return;
    }

    if (target.closest('[data-pc-remove]')) {
      removeComputers([computer]);
    } else if (target.closest('[data-pc-approve]')) {
      I.openApprove(computer);
    }
  });

  // --- taking them off the list ---
  function removeText(computers) {
    const isOne = computers.length === 1;
    const off = `${isOne ? 'It is' : 'They are'} taken off`;
    if (computers.every(isApproved)) {
      return `${off} this list. A computer that was set up stays in Devices.`;
    }
    return `${off} the list. Nothing on ${isOne ? 'it' : 'them'} is changed, `
      + `and starting ${isOne ? 'it' : 'one'} from the boot media again adds it back.`;
  }

  function removeComputers(computers) {
    const only = computers.length === 1 ? nameOf(computers[0]) : '';

    sure(`Remove ${only || `${computers.length} computers`}?`, removeText(computers), 'Remove', async () => {
      const { done, problem } = await R.sendEach(computers, (computer) => {
        const kind = isApproved(computer) ? 'installs' : 'new';
        return send(`/api/imaging/${kind}/${encodeURIComponent(computer.id)}/remove`);
      });
      if (!done && !problem) {
        return;
      }

      if (panel.is('newpc')) {
        panel.close();
      }
      await load().catch(() => {});
      if (problem) {
        toast('Could not remove every computer.', problem, { tone: 'warn' });
      } else if (only) {
        toast('Computer removed.', only);
      } else {
        toast(`${done} computers removed.`);
      }
    });
  }

  // --- keeping it current ---
  R.live({
    page: () => I.list === 'computers',
    every: 3000,
    areas: () => [$('im-computers')],
    read: () => get('/api/imaging/new'),
    now: () => data,
    draw: (now) => {
      data = now;
      draw();
    },
  });

  document.addEventListener('rabbidlab:show', () => {
    if (I.list !== 'computers' && panel.is('newpc')) {
      panel.close();
    }
    if (I.list) {
      draw();
      // the number in the menu shows on every list
      load().catch(() => {});
    }
  });

  // --- on Overview ---
  const TONES = { bad: 'bad', run: 'warn', waiting: 'warn' };

  function overviewRow(computer) {
    const [state, text] = stateOf(computer);
    return {
      id: computer.id,
      tone: TONES[state] || '',
      icon: 'laptop',
      name: nameOf(computer),
      v: [text, computer.setupName, { at: computer.started }],
    };
  }

  function openFromOverview(id) {
    const computer = find(id);
    if (computer) {
      openPanel(computer);
    }
  }

  R.homePart('imaging', {
    group: 'Lab',
    title: 'Imaging',
    icon: 'disk',
    about: 'Computers being set up, and the last ones',
    can: I.canSee,
    open: ['Imaging', '#imaging'],
    cols: ['Computer', 'Status', 'Setup', 'Started'],
    none: 'No computer is being set up.',
    every: 10000,
    read: () => get('/api/imaging/new'),
    rows: (now) => rowsIn(now).map(overviewRow),
    go: (id) => R.after('#imaging/computers', () => data, () => openFromOverview(id)),
  });

  Object.assign(I, { loadNewComputers: load, modelOf, diskText });
})();
