// Activity: jobs and everything else the server sends, made into rows of one list
(() => {
  const R = window.RabbidLab;
  const Q = R.queue;
  const { svg, toMs, personName, upperFirst } = R;

  // the menu's own icons
  const ICONS = {
    'Sign-ins': 'user',
    'Active Directory': 'users',
    'Group Policy': 'policy',
    Sync: 'refresh',
    Devices: 'monitor',
    Imaging: 'disk',
    Network: 'radar',
    Sensors: 'activity',
    Links: 'link',
    Bots: 'bot',
    Alerts: 'bell',
    'Connected apps': 'plug',
    'Microsoft cloud': 'cloud',
    Jobs: 'history',
    Workflows: 'org',
    Scripts: 'code',
    Settings: 'gear',
    Overview: 'overview',
  };

  // by what a job does first
  const JOB_TYPES = {
    script: 'Script',
    updates: 'Windows updates',
    check: 'Windows updates',
    scan: 'Network scan',
    restart: 'Restart',
    shutdown: 'Shutdown',
    signout: 'Sign-out',
    lock: 'Lock',
    install: 'Software',
    swgroup: 'Software',
    apps: 'Software',
    gpupdate: 'Group Policy',
    message: 'Message',
    wake: 'Wake-up',
    bitlocker: 'BitLocker',
    power: 'Power plan',
    printer: 'Printer',
    client: 'Client',
    reimage: 'Reimage',
    workflow: 'Workflow',
    create: 'New user',
    person: 'User',
    offboard: 'Offboarding',
    delete: 'Deleted user',
  };

  // a job has its own words
  const STATES = {
    undone: 'Undone',
    warning: 'Warning',
    down: 'Down',
    up: 'Up',
    offline: 'Offline',
    online: 'Online',
  };

  const OPEN = ['running', 'queued', 'scheduled'];
  const SIGNS = ['running', 'queued', 'failed', 'stopped'];
  const dayOf = (row) => new Date(row.at).toDateString();

  // fold stays the same when it runs again that day, id does not
  function jobRow(job) {
    return {
      id: job.id,
      fold: `${job.job}|${job.state}|${dayOf(job)}`,
      job,
      at: job.at,
      state: job.state,
      name: job.name,
      detail: upperFirst(Q.detailText(job)),
      category: 'Jobs',
      type: JOB_TYPES[job.kind] || 'Job',
      target: job.on,
      by: Q.startedBy(job),
      icon: Q.icon(job),
      times: job.times,
    };
  }

  // account is the name as it's kept, by the one that shows
  function entryRow(entry) {
    const by = personName(entry.by);
    return {
      ...entry,
      by,
      account: entry.by,
      target: entry.target === entry.by ? by : entry.target,
      icon: ICONS[entry.category],
      times: 1,
    };
  }

  // the same thing again that day is one row, but every change can be undone so it stays on its own
  function foldKey(row) {
    return row.job || row.change ? row.id : [dayOf(row), row.state, row.name, row.by, row.target].join('|');
  }

  function foldRepeats(rows) {
    return [...Map.groupBy(rows, foldKey).values()].map((same) => (
      same.length === 1 ? same[0] : { ...same[0], fold: same.at(-1).id, times: same.length, same }
    ));
  }

  const isOpen = (row) => OPEN.includes(row.state);

  // what is under way first, then what comes up, then what is over with the newest first
  function inOrder(rows) {
    const open = rows.filter(isOpen).sort((a, b) => (
      OPEN.indexOf(a.state) - OPEN.indexOf(b.state) || toMs(a.at) - toMs(b.at)
    ));
    const over = rows.filter((row) => !isOpen(row)).sort((a, b) => toMs(b.at) - toMs(a.at));
    return [...open, ...over];
  }

  const stateWord = (state) => STATES[state] || Q.states[state].name;

  function signHtml(row) {
    if (SIGNS.includes(row.state)) {
      return Q.signHtml(row.state);
    }
    return `<i class="act-icon ${row.state}">${svg(row.icon)}</i>`;
  }

  R.activity.rows = {
    jobRow,
    foldRepeats,
    inOrder,
    stateWord,
    signHtml,
    of: ({ open, finished, rows }) => inOrder([...[...open, ...finished].map(jobRow), ...rows.map(entryRow)]),
  };
})();
