// the window Restart, Install updates and Turn on BitLocker open, a list to tick or only the question for one computer
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, send, toast, say, many, names, count, ell, muted, BRAKE } = R;

  const WAITS = [
    [0, 'Now'],
    [1, 'In 1 minute'],
    [5, 'In 5 minutes'],
    [10, 'In 10 minutes'],
    [15, 'In 15 minutes'],
    [30, 'In 30 minutes'],
    [60, 'In 1 hour'],
    [120, 'In 2 hours'],
    [240, 'In 4 hours'],
    [480, 'In 8 hours'],
  ];

  const dialog = $('fix-dialog');
  const table = $('fix-table');

  // { action, name, computers, isOne, picked, isSending } while the window is open
  let open = null;

  const isOffline = (computer) => D.stateOf(computer) === 'offline';
  const userOf = (computer) => (isOffline(computer) ? '' : computer.user || '');
  const nameOf = (computers) => (computers.length === 1 ? computers[0].computer : many(computers.length));
  const chosen = () => open.computers.filter((computer) => open.picked.has(computer.id));

  // --- what each one does ---
  // sends the job, gives back what to do once the window is gone
  async function startJob(kind, computers, done, extra = {}) {
    const job = await send('/api/devices/run', {
      kind,
      clients: computers.map((computer) => computer.id),
      count: computers.length,
      ...extra,
    });

    return () => {
      const openActivity = { label: 'Activity', run: () => R.queue.open(`device:${job.id}`) };
      toast(done, `On ${names(computers)}.`, { action: openActivity });
      if (!R.waiting.on()) {
        D.openJob(job.id);
      }
    };
  }

  function restartWarning(computers, isNow) {
    const online = computers.filter((computer) => !isOffline(computer));
    const users = online.map(userOf).filter(Boolean);
    if (!online.length) {
      return '';
    }
    if (!users.length) {
      return 'Nobody is signed in.';
    }
    if (users.length === 1) {
      const what = isNow ? 'loses any unsaved work' : 'gets a warning now, with time to save';
      return `${users[0]} is signed in and ${what}.`;
    }
    const what = isNow ? 'lose any unsaved work' : 'get a warning now, with time to save';
    return `${users.length} people are signed in and ${what}.`;
  }

  const restart = {
    title: (on) => `Restart ${on}?`,
    button: 'Restart',
    about(computers) {
      const isNow = $('fix-when').value === '0';
      return restartWarning(computers, isNow) + D.later(computers, isNow ? 'within 15 minutes' : 'within a day');
    },
    start: (computers) => startJob('restart', computers, 'Restart requested.', { timer: Number($('fix-when').value) }),
  };

  const updates = {
    title: (on) => `Install updates on ${on}?`,
    button: 'Install',
    about(computers) {
      // no number unless every one of them was checked
      const missing = computers.map((computer) => computer.inventory?.missing || 0);
      const total = missing.every(Boolean) ? missing.reduce((sum, each) => sum + each, 0) : 0;
      const what = total ? `${count(total, 'update')} will be` : 'All missing updates are';
      return `${what} downloaded and installed. Nothing restarts by itself.${D.later(computers, 'within a day')}`;
    },
    start: (computers) => startJob('updates', computers, 'Update installation started.'),
  };

  function offlineText(offline, total) {
    if (!offline) {
      return '';
    }
    const starts = offline === 1 ? 'starts' : 'start';
    let who = `${offline} ${offline === 1 ? 'is' : 'are'}`;
    if (offline === total) {
      who = total === 1 ? 'The computer is' : 'The computers are';
    }
    return ` ${who} offline and ${starts} when back online.`;
  }

  const bitlocker = {
    title: (on) => `Turn on BitLocker on ${on}?`,
    button: 'Turn on',
    about(computers) {
      const offline = computers.filter(isOffline).length;
      return `The Windows drive is encrypted while people keep working. The recovery key is saved in Active Directory.${offlineText(offline, computers.length)}`;
    },
    async start(computers) {
      // two jobs can't have the same name
      const time = new Date().toLocaleString([], {
        month: 'short',
        day: 'numeric',
        hour: 'numeric',
        minute: '2-digit',
      });
      const started = await send('/api/jobs', {
        name: `Turn on BitLocker on ${nameOf(computers)}, ${time}`,
        on: true,
        steps: [{ kind: 'bitlocker' }],
        clients: computers.map((computer) => computer.id),
        when: 'now',
        offline: 'wait',
        fails: 'stop',
        alert: true,
      });

      return () => {
        if (started.problem) {
          toast('BitLocker was not turned on.', started.problem, { tone: 'warn' });
        } else {
          toast(`Turning on BitLocker on ${nameOf(computers)}.`);
        }
      };
    },
  };

  const ACTIONS = { restart, updates, bitlocker };

  // --- the list ---
  const groupOf = (computer) => R.groups.name(computer.group) || 'No group';
  const startedAt = (computer) => (isOffline(computer) ? 0 : Date.parse(computer.inventory?.started) || 0);

  const NAME = {
    key: 'name',
    label: 'Name',
    w: 160,
    fixed: true,
    nofilter: true,
    get: (computer) => computer.computer,
    cell: (computer) => `<b class="ell">${esc(computer.computer)}</b>`,
  };
  const USER = {
    key: 'user',
    label: 'Signed in',
    w: 150,
    on: true,
    filter: true,
    get: (computer) => userOf(computer) || 'Nobody',
    cell: (computer) => (userOf(computer) ? ell(userOf(computer)) : ell('Nobody', 'muted')),
  };
  const GROUP = {
    key: 'group',
    label: 'Group',
    w: 160,
    on: true,
    filter: true,
    get: groupOf,
    cell: (computer) => ell(groupOf(computer)),
  };
  const MISSING = {
    key: 'missing',
    label: 'Updates',
    w: 100,
    on: true,
    nofilter: true,
    get: (computer) => computer.inventory?.missing ?? -1,
    cell: (computer) => String(computer.inventory?.missing ?? muted('Not checked')),
  };
  const RUNNING = {
    key: 'up',
    label: 'Running for',
    w: 115,
    on: true,
    nofilter: true,
    get: startedAt,
    cell: (computer) => (startedAt(computer) ? ell(R.howLong(computer.inventory.started), 'muted') : muted('-')),
  };
  const STATUS = {
    key: 'state',
    label: 'Status',
    w: 100,
    on: true,
    filter: true,
    get: (computer) => (isOffline(computer) ? 'Offline' : 'Online'),
    cell: (computer) => (isOffline(computer) ? ell('Offline', 'muted') : ell('Online')),
  };

  const matching = () => open.computers.filter(filter.test());
  const pickedShown = () => matching().filter((computer) => open.picked.has(computer.id)).length;

  const grid = R.grid({
    el: table,
    key: () => `fix-${open?.name}`,
    sort: { key: 'name', dir: 1 },
    picked: () => (open ? pickedShown() : 0),
    lead: R.grid.tickColumn('fixTick'),
    cols: () => [NAME, USER, GROUP, ...(open?.name === 'updates' ? [MISSING] : []), RUNNING, STATUS],
    empty: 'No computers match.',
    redraw: () => drawList(),
  });

  const filter = R.filter.bar({
    el: $('fix-fbar'),
    store: 'rabbidlab.fix',
    key: () => open?.name,
    grid: () => grid,
    noun: 'computers',
    rows: () => open?.computers || [],
    redraw: () => drawList(),
  });

  // the top one is for everything the filter shows, not only this page
  function drawTicks() {
    R.grid.ticks(table, 'fixTick', open.picked);
    const all = table.querySelector('[data-fix-tick-all]');
    const shown = matching().length;
    const picked = pickedShown();
    all.checked = shown > 0 && picked === shown;
    all.indeterminate = picked > 0 && picked < shown;
  }

  function drawList() {
    if (!open || open.isOne) {
      return;
    }
    filter.draw();
    grid.tools($('fix-tools'), $('fix-rows'));
    grid.draw(matching());
    drawTicks();
  }

  // --- the question and the button ---
  function draw() {
    const computers = chosen();
    const hasToType = computers.length > BRAKE;
    const isTyped = $('fix-typed').value.trim() === String(computers.length);

    if (computers.length) {
      $('fix-title').textContent = open.action.title(nameOf(computers));
      $('fix-says').textContent = open.action.about(computers).trim();
    } else {
      $('fix-says').textContent = 'Select at least one computer.';
    }
    $('fix-type').classList.toggle('no', !hasToType);
    $('fix-ask').textContent = `Type ${computers.length} to confirm`;
    $('fix-go').disabled = !computers.length || (hasToType && !isTyped);
  }

  function openWindow(name, computers) {
    const isOne = computers.length === 1;
    const isBig = computers.length > BRAKE;
    open = {
      name,
      action: ACTIONS[name],
      computers,
      isOne,
      picked: new Set(computers.map((computer) => computer.id)),
      isSending: false,
    };

    dialog.classList.toggle('one', isOne);
    dialog.classList.toggle('few', !isOne && !isBig);
    $('fix-list').hidden = isOne;
    $('fix-fbar').hidden = isOne;
    $('fix-type').hidden = !isBig;
    $('fix-typed').value = '';
    $('fix-when').hidden = name !== 'restart';
    // an offline one may have someone on it by the time it's back
    $('fix-when').value = computers.some((computer) => isOffline(computer) || userOf(computer)) ? '5' : '0';
    $('fix-go').textContent = open.action.button;
    say('fix-problem', '');
    draw();
    dialog.showModal();

    if (isOne) {
      return;
    }
    filter.clear();
    grid.turn(0);
    if (!R.groups.list().length) {
      R.groups.load().then(drawList, () => {});
    }
  }

  async function start() {
    const { action } = open;
    open.isSending = true;
    R.doing($('fix-go'), 'Sending');
    try {
      const showStarted = await action.start(chosen());
      dialog.close();
      showStarted();
    } catch (error) {
      if (!error.cancelled) {
        say('fix-problem', error.message);
      }
    }

    R.doing($('fix-go'));
    if (open) {
      open.isSending = false;
      draw();
    }
  }

  function tick(event) {
    if (!R.grid.tick(event, table, 'fixTick', open.picked)) {
      return;
    }

    if (event.target.matches('[data-fix-tick-all]')) {
      for (const computer of matching()) {
        if (event.target.checked) {
          open.picked.add(computer.id);
        } else {
          open.picked.delete(computer.id);
        }
      }
    }
    drawTicks();
    grid.recount();
    draw();
  }

  // who is signed in and what's online moves on while they're reading
  function follow() {
    if (!open || open.isSending) {
      return;
    }

    open.computers = open.computers
      .map((computer) => D.computers().find((now) => now.id === computer.id))
      .filter((computer) => computer?.approved);
    if (!open.computers.length) {
      dialog.close();
      return;
    }
    drawList();
    draw();
  }

  $('fix-when').innerHTML = R.options(WAITS, 0);
  table.addEventListener('click', tick);
  $('fix-when').addEventListener('change', draw);
  $('fix-typed').addEventListener('input', draw);
  $('fix-typed').addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && !$('fix-go').disabled) {
      $('fix-go').click();
    }
  });
  $('fix-cancel').addEventListener('click', () => dialog.close());
  $('fix-go').addEventListener('click', start);
  dialog.addEventListener('close', () => {
    open = null;
  });
  document.addEventListener('rabbidlab:computers', follow);
  document.addEventListener('rabbidlab:groups', follow);

  R.fix = {
    open: openWindow,
    does: (name) => name in ACTIONS,
  };
})();
