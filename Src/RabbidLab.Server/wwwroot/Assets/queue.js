// Jobs that are running, waiting, coming up or over: their words, and what can be done with them. The list is in activity.js
(() => {
  const R = window.RabbidLab;
  const { svg, has, panel, toast, sure, get, send, count, oops, BRAKE } = R;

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

  // rank is the order on Overview
  const STATES = {
    running: { name: 'Running', rank: 0 },
    queued: { name: 'Queued', rank: 1 },
    failed: { name: 'Failed', rank: 2, mark: 'x' },
    scheduled: { name: 'Scheduled', rank: 3 },
    done: { name: 'Completed', rank: 4, mark: 'check' },
    stopped: { name: 'Stopped', rank: 4, mark: 'x' },
    retried: { name: 'Retried', rank: 4, mark: 'restart' },
    skipped: { name: 'Not run', rank: 4 },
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

  const canSee = () => CAN_SEE.some(has);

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
  const startedBy = (row) => (row.by === 'Try again' ? 'Retry' : R.personName(row.by));

  function signHtml(state) {
    const { mark } = STATES[state];
    return `<i class="qu-sign ${state}">${mark ? svg(mark) : ''}</i>`;
  }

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

  const dateText = (iso) => `${dayText(iso)}, ${R.clock(iso)}`;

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

  // where there is no ×24 beside it
  function timesText({ at, times }) {
    if (times < 2) {
      return '';
    }
    return R.daysFromToday(at) ? `${times} times` : `${times} times today`;
  }

  function statusText(row) {
    const { name } = STATES[row.state];
    const detail = [detailText(row), timesText(row)].filter(Boolean).join(', ');
    if (!detail) {
      return name;
    }
    // Failed on 2 computers, but Running, step 1 of 3
    const joins = /^(on|at|by|automatically)\b/.test(detail);
    return `${name}${joins ? '' : ','} ${detail}`;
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
      await R.activity.load();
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

    // swap the panel over to the run that just started
    const newRun = done.length === 1 && panel.is('queue') ? answer.id : '';
    if (newRun) {
      panel.close();
    }
    await R.activity.reload();
    if (newRun) {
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

  // what's under way first, and in each state the one nearest to now
  function sortRows(list) {
    const now = Date.now();
    const distance = (row) => Math.abs(R.toMs(row.at) - now);
    return list.sort((a, b) => STATES[a.state].rank - STATES[b.state].rank || distance(a) - distance(b));
  }

  function toneOf(state) {
    if (state === 'failed') {
      return 'bad';
    }
    return ['running', 'queued'].includes(state) ? 'warn' : '';
  }

  // from other pages
  const open = (id) => R.activity.openJob(id);

  R.queue = {
    open,
    act,
    canSee,
    icon: iconOf,
    actions: ACTIONS,
    states: STATES,
    signHtml,
    dayText,
    dateText,
    detailText,
    statusText,
    startedBy,
    timeText,
    readDetail,
  };

  R.homePart('queue', {
    group: 'Activity',
    title: 'Job activity',
    icon: 'list',
    about: 'Jobs that are running, waiting and done',
    can: canSee,
    open: ['Activity', '#activity'],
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
})();
