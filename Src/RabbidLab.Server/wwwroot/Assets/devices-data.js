// The computers with the client and everyone who is signed in, for every page that shows them.
(() => {
  const R = window.RabbidLab;
  const { $, get, has, live, say, where } = R;
  const STATES = { online: 'Online', offline: 'Offline', waiting: 'Pending', rejected: 'Rejected' };

  // what other scripts add to the page and to a computer's panel
  const hooks = {};

  let computers = [];
  let sessions = [];
  let areComputersRead = false;
  let areSessionsRead = false;
  let problem = '';
  let listDrawn = '';

  // a rejected one stays listed, so it can't ask again unseen
  function stateOf(computer) {
    if (computer.rejected) {
      return 'rejected';
    }
    if (!computer.approved) {
      return 'waiting';
    }
    return computer.online ? 'online' : 'offline';
  }

  function stateHtml(computer) {
    const blocked = hooks.netState(computer);
    if (blocked) {
      return blocked;
    }

    const state = stateOf(computer);
    if (state === 'offline' && hooks.waking(computer)) {
      return '<span class="state waiting">Waking</span>';
    }
    return `<span class="state ${state}">${STATES[state]}</span>`;
  }

  function addressText(address) {
    if (address === '::1' || address === '127.0.0.1') {
      return 'This server';
    }
    return (address || '').replace(/^::ffff:/i, '');
  }

  // this server has a row too, with or without the client
  function rows() {
    return [...hooks.extra(), ...computers];
  }

  function drawCount() {
    $('rail-seats').textContent = rows().filter((computer) => stateOf(computer) === 'online').length || '';
  }

  function takeComputers(list) {
    computers = list;
    areComputersRead = true;
    document.dispatchEvent(new CustomEvent('rabbidlab:computers'));
    R.needs.look();
  }

  function takeSessions(list) {
    sessions = list;
    areSessionsRead = true;
  }

  // why it failed, or nothing
  async function readComputers() {
    if (!has('seats.view')) {
      return '';
    }
    try {
      takeComputers(await get('/api/clients'));
      return '';
    } catch (error) {
      return error.message;
    }
  }

  async function readSessions() {
    if (!has('sessions.view')) {
      return '';
    }
    try {
      takeSessions(await get('/api/sessions'));
      return '';
    } catch (error) {
      return error.message;
    }
  }

  async function readList() {
    try {
      await R.devices.openList().load?.();
      return '';
    } catch (error) {
      return error.message;
    }
  }

  // over the list, for a read or a button that failed
  function sayProblem(text) {
    say('seats-problem', text);
  }

  function setProblem(text) {
    if (text || problem) {
      problem = text;
      sayProblem(text);
    }
  }

  // the open list as text, to see whether it changed
  function listText() {
    const { every, load, rows: listRows } = R.devices.openList();
    return load && every !== 0 ? JSON.stringify(listRows()) : '';
  }

  async function reload() {
    const isOpen = R.devices.isOpen();
    const problems = await Promise.all([readComputers(), isOpen && readSessions()]);
    setProblem(problems.find(Boolean) || '');
    R.devices.draw();

    if (isOpen && R.devices.openList().load) {
      const listProblem = await readList();
      setProblem(problem || listProblem);
      R.devices.draw();
      listDrawn = listText();
    }
  }

  function drawChanges() {
    setProblem('');
    R.devices.drawAgain();
  }

  // while Devices is open, as often as the open list wants
  live({
    page: () => where()[0] === 'seats' && R.devices.isOpen(),
    every: () => R.devices.openList().every || 10000,
    read: async () => {
      const [newComputers, newSessions] = await Promise.all([
        has('seats.view') ? get('/api/clients') : computers,
        has('sessions.view') ? get('/api/sessions') : sessions,
      ]);
      const list = R.devices.openList();
      if (list.every !== 0) {
        await list.load?.();
      }
      return { computers: newComputers, sessions: newSessions, list: listText(), problem: '' };
    },
    now: () => ({ computers, sessions, list: listDrawn, problem }),
    draw: (answer) => {
      takeComputers(answer.computers);
      takeSessions(answer.sessions);
      listDrawn = answer.list;
      drawChanges();
    },
    areas: () => [$(R.devices.openList().table)],
  });

  // anywhere else for the count in the sidebar, Overview shows them too
  live({
    page: () => where()[0] !== 'seats' && has('seats.view'),
    every: () => (where()[0] === 'overview' ? 10000 : 60000),
    read: () => get('/api/clients'),
    now: () => computers,
    draw: (answer) => {
      takeComputers(answer);
      drawChanges();
    },
  });

  R.devices = {
    hooks,
    lists: {},
    more: {},
    picked: new Set(),
    STATES,
    stateOf,
    stateHtml,
    addressText,
    groupName: (computer) => R.groups.name(computer.group),
    computers: () => computers,
    sessions: () => sessions,
    rows,
    failed: () => problem,
    reading: () => !areComputersRead && !problem,
    isReadingSessions: () => !areSessionsRead && !problem,
    isRead: () => areComputersRead,
    areSessionsRead: () => areSessionsRead,
    setProblem,
    sayProblem,
    drawCount,
    reload,
  };
})();
