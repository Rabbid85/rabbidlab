// Tools, Services: start, stop and restart them
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { esc, ell, muted } = R;

  const STATES = {
    Running: ['online', 'Running'],
    Stopped: ['offline', 'Stopped'],
    StartPending: ['waiting', 'Starting'],
    StopPending: ['waiting', 'Stopping'],
    Paused: ['waiting', 'Paused'],
    PausePending: ['waiting', 'Pausing'],
    ContinuePending: ['waiting', 'Resuming'],
  };
  const VERBS = {
    restart: { label: 'Restart', doing: 'Restarting', did: 'restarted' },
    stop: { label: 'Stop', doing: 'Stopping', did: 'stopped' },
    start: { label: 'Start', doing: 'Starting', did: 'started' },
  };

  const stateOf = (service) => STATES[service.status] || ['waiting', service.status];

  function stateCell(service) {
    const [tone, words] = stateOf(service);
    return `<span class="state ${tone}">${esc(words)}</span>`;
  }

  function canDo(service, verb) {
    if (list.isBusy(service)) {
      return false;
    }
    if (verb === 'start') {
      return service.status === 'Stopped' && service.start !== 'Disabled';
    }
    return service.status === 'Running' && service.canStop;
  }

  const COLUMNS = [
    {
      key: 'display',
      label: 'Name',
      w: 230,
      fixed: true,
      get: (service) => service.name,
      cell: (service) => `<b class="ell">${esc(service.name)}</b>`,
    },
    {
      key: 'name',
      label: 'Service',
      w: 140,
      on: true,
      get: (service) => service.id,
      cell: (service) => ell(service.id, 'muted'),
    },
    {
      key: 'status',
      label: 'Status',
      w: 100,
      on: true,
      get: (service) => stateOf(service)[1],
      cell: (service) => list.busyCell(service) || stateCell(service),
    },
    {
      key: 'start',
      label: 'Startup',
      w: 150,
      on: true,
      get: (service) => service.start,
      cell: (service) => muted(service.start || '-'),
    },
  ];

  const list = T.addList({
    id: 'services',
    name: 'Services',
    icon: 'gear',
    permission: 'seats.services',
    every: 8000,
    noun: 'service',
    sort: { key: 'display', dir: 1 },
    columns: COLUMNS,
    empty: 'No service matches.',
    find: (service) => `${service.name} ${service.id}`,
    rowsIn: (answer) => answer.services.map((service) => ({ ...service, id: service.name, name: service.display })),
    openMenu,
  });

  function openMenu(button, services) {
    R.actions.open(button, {
      items: Object.entries(VERBS).map(([verb, { label }]) => ({
        act: verb,
        label,
        disabled: !services.some((service) => canDo(service, verb)),
      })),
      pick: (verb) => list.change(services.filter((service) => canDo(service, verb)), {
        ...VERBS[verb],
        verb,
        sendOne: (service, computer) => computer.send('services/do', { name: service.id, what: verb }),
      }),
    });
  }
})();
