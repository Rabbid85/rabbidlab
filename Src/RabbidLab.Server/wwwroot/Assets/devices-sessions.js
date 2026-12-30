// Devices, the Sessions list: everyone signed in to Rabbid Lab, and signing them out.
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, shortAgo, svg, toMs, when } = R;
  const D = R.devices;
  let made = null;

  // everyone has User, so it only shows when it's all they have
  function rolesOf({ roles }) {
    return roles.length > 1 ? roles.filter((role) => role.id !== 'user') : roles;
  }

  const nameOf = (session) => R.personName(session.name || session.username);
  const roleChip = (role) => `<span class="rchip" data-color="${esc(role.color)}">${esc(role.name)}</span>`;

  const COLUMNS = [
    {
      key: 'person',
      label: 'User',
      w: 155,
      fixed: true,
      get: nameOf,
      cell: (session) => `<b class="ell">${esc(nameOf(session))}</b>`,
    },
    {
      key: 'username',
      label: 'Username',
      w: 120,
      get: (session) => session.username,
      cell: (session) => `<span class="mono ell">${esc(session.username)}</span>`,
    },
    {
      key: 'roles',
      label: 'Roles',
      w: 130,
      on: true,
      get: (session) => rolesOf(session).map((role) => role.name).join(', '),
      cell: (session) => `<span class="chips-in">${rolesOf(session).map(roleChip).join('')}</span>`,
    },
    {
      key: 'using',
      label: 'Device',
      w: 155,
      on: true,
      get: (session) => session.device,
      cell: (session) => R.ell(session.device),
    },
    {
      key: 'address',
      label: 'Address',
      w: 110,
      on: true,
      get: (session) => D.addressText(session.address),
      cell: (session) => `<span class="mono muted ell">${esc(D.addressText(session.address))}</span>`,
    },
    {
      key: 'started',
      label: 'Signed in',
      w: 135,
      on: true,
      get: (session) => toMs(session.started),
      text: (session) => session.started || '',
      cell: (session) => `<span class="muted">${esc(when(session.started))}</span>`,
    },
    {
      key: 'lastSeen',
      label: 'Last seen',
      w: 75,
      on: true,
      get: (session) => toMs(session.lastSeen),
      text: (session) => session.lastSeen || '',
      cell: (session) => `<span class="muted">${esc(shortAgo(session.lastSeen))}</span>`,
    },
  ];

  // a tick for the session this page is in, signing out for the others
  function endCell(session) {
    if (session.current) {
      return `
        <span class="acts">
          <span class="sess-here" data-tip="Current session" aria-label="Current session">${svg('user-check')}</span>
        </span>`;
    }
    if (session.username !== R.me().username && !has('sessions.signout')) {
      return '<span class="acts"></span>';
    }

    const name = esc(nameOf(session));
    return `
      <span class="acts">
        <button type="button" class="icon" data-end data-tip="Sign out" aria-label="Sign out ${name}">${svg('logout')}</button>
      </span>`;
  }

  function grid() {
    made ||= R.grid({
      el: $('sessions-table'),
      key: 'sessions',
      cols: COLUMNS,
      tail: { w: 60, cell: endCell },
      row: (session) => ` data-session="${esc(session.id)}"`,
      empty: () => (D.areSessionsRead() ? 'No active sessions.' : 'Could not load sessions.'),
      loading: D.isReadingSessions,
      redraw: () => D.draw(),
    });
    return made;
  }

  async function signOut(id) {
    try {
      await R.send(`/api/sessions/${encodeURIComponent(id)}/signout`);
      D.sayProblem('');
    } catch (error) {
      D.sayProblem(error.cancelled ? '' : error.message);
    }
    D.reload();
  }

  $('sessions-table').addEventListener('click', (event) => {
    const row = event.target.closest('[data-end]')?.closest('[data-session]');
    if (row) {
      signOut(row.dataset.session);
    }
  });

  D.lists.sessions = ['Active sessions', 'users'];
  D.more.sessions = {
    table: 'sessions-table',
    grid,
    rows: D.sessions,
    count: () => D.sessions().length,
    can: () => has('sessions.view'),
    noun: 'people',
    // the roles' colors
    drawn: () => R.paint($('sessions-table')),
  };
})();
