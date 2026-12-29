// Tools, Processes: what's running on the computer, and ending it
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { esc, ell, muted, sure, count } = R;

  const megabytes = (bytes) => `${Math.round(bytes / 2 ** 20).toLocaleString()} MB`;
  const percent = (process) => `${process.cpu.toFixed(1)}%`;

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 170,
      fixed: true,
      get: (process) => process.name,
      cell: (process) => `<b class="ell">${esc(process.name)}</b>`,
    },
    {
      key: 'pid',
      label: 'PID',
      w: 60,
      on: true,
      get: (process) => process.pid,
      text: (process) => process.id,
      cell: (process) => muted(process.pid),
    },
    {
      key: 'user',
      label: 'User',
      w: 150,
      on: true,
      get: (process) => process.user,
      cell: (process) => ell(process.user || '-', 'muted'),
    },
    {
      key: 'cpu',
      label: 'CPU',
      w: 70,
      on: true,
      get: (process) => process.cpu,
      text: percent,
      cell: (process) => list.busyCell(process) || `<span class="tools-num${process.cpu >= 25 ? ' hot' : ''}">${percent(process)}</span>`,
    },
    {
      key: 'memory',
      label: 'Memory',
      w: 85,
      on: true,
      get: (process) => process.memory,
      text: (process) => megabytes(process.memory),
      cell: (process) => `<span class="tools-num">${megabytes(process.memory)}</span>`,
    },
    {
      key: 'path',
      label: 'Path',
      w: 320,
      get: (process) => process.path,
      cell: (process) => ell(process.path || '-', 'muted'),
    },
  ];

  const list = T.addList({
    id: 'processes',
    name: 'Processes',
    icon: 'activity',
    permission: 'seats.processes',
    every: 3000,
    noun: 'process',
    sort: { key: 'cpu', dir: -1 },
    columns: COLUMNS,
    empty: 'No process matches.',
    find: (process) => `${process.name} ${process.pid} ${process.user}`,
    rowsIn: (answer) => answer.processes.map((process) => ({ ...process, id: String(process.pid) })),
    openMenu,
  });

  function openMenu(button, processes) {
    const label = processes.length === 1 ? 'End process…' : `End ${processes.length.toLocaleString()} processes…`;
    R.actions.open(button, {
      items: [{ act: 'end', label, danger: true }],
      pick: () => askEnd(processes),
    });
  }

  function askEnd(processes) {
    const { name } = T.computer();
    const only = processes.length === 1;
    const title = only ? `End ${processes[0].name}?` : `End ${count(processes.length, 'process', 'processes')}?`;
    const lead = only
      ? `It closes on ${name} at once, and anything not saved in it is lost.`
      : `${T.firstNames(processes)}. They close on ${name} at once, and anything not saved in them is lost.`;

    sure(title, lead, 'End', () => list.change(processes, {
      doing: 'Ending',
      verb: 'end',
      did: 'ended',
      sendOne: ({ pid, name: process }, computer) => computer.send('processes/end', { pid, name: process }),
    }));
  }
})();
