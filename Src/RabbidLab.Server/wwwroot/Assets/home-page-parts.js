// Overview: the parts of pages that have no script of their own to add them in
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { has, get } = R;

  function newestFirst(sessions) {
    return [...sessions].sort((a, b) => R.toMs(b.lastSeen) - R.toMs(a.lastSeen));
  }

  function windowsSessions() {
    return D.computers()
      .filter((computer) => computer.approved && computer.online && computer.user)
      .sort((a, b) => a.computer.localeCompare(b.computer));
  }

  R.homePart('sessions', {
    group: 'Devices',
    page: 'Devices',
    title: 'Sessions',
    icon: 'user-check',
    about: 'Who is signed in, and where',
    can: () => has('seats.view') || has('sessions.view'),
    open: ['Sessions', '#seats/sessions'],
    cols: ['Person', 'Where', 'Signed in to', 'Last seen'],
    none: 'Nobody is signed in.',
    every: 30000,
    on: ['computers'],
    read: async () => (has('sessions.view') ? get('/api/sessions') : []),
    rows: (sessions) => [
      ...windowsSessions().map((computer) => ({
        id: `pc|${computer.id}`,
        name: computer.user,
        v: [computer.computer, 'Windows', 'Now'],
      })),
      ...newestFirst(sessions).map((session) => ({
        id: `app|${session.id}`,
        name: session.name || R.personName(session.username),
        v: [session.address, R.app(), { at: session.lastSeen }],
      })),
    ],
    side({ v: [where, signedInTo, lastSeen] }) {
      return [signedInTo === 'Windows' ? where : [signedInTo, where].filter(Boolean).join(', '), lastSeen];
    },
    go(id) {
      const [kind, computer] = id.split('|');
      if (kind === 'pc') {
        D.open(computer);
      } else {
        location.hash = '#seats/sessions';
      }
    },
  });

  R.homePart('asks', {
    group: 'Devices',
    page: 'Devices',
    title: 'Help requests',
    icon: 'message',
    about: 'What people asked for from their computer',
    can: () => has('seats.view'),
    open: ['Devices', '#seats'],
    cols: ['Person', 'Request', 'Computer', 'When'],
    second: 520,
    none: 'Nobody asked for help in the last 30 days.',
    every: 30000,
    read: () => get('/api/dashboard/requests'),
    rows: (requests) => requests.map((request, index) => ({
      id: `${request.client}|${index}`,
      tone: request.sent ? '' : 'bad',
      name: request.person || request.computer,
      v: [request.text, request.computer, { at: request.at }],
    })),
    side: ({ v: [text, computer, when] }) => [`${computer}: ${text}`, when],
    go: (id) => D.open(id.split('|')[0], 'activity'),
  });

  R.homePart('updates', {
    group: 'Settings',
    title: 'Updates',
    icon: 'updates',
    about: 'Each version, and what is new in it',
    can: () => true,
    open: ['What’s new', '#whats-new'],
    cols: ['Version', 'What is new', 'Date'],
    none: 'No versions yet.',
    now: () => RELEASE_NOTES.slice(0, 100),
    rows: (releases) => releases.map(([version, notes]) => {
      const [date, , title] = RELEASE_INFO[version] || [];
      return { id: version, name: version, v: [title || notes[0], date ? { at: `${date}T00:00` } : ''] };
    }),
    go: (version) => R.showRelease(version),
  });

  const RESULT_TONES = { ok: '', warning: 'warn' };

  R.homePart('signins', {
    group: 'Activity',
    page: 'Activity',
    title: 'Sign-ins',
    icon: 'key',
    about: 'Who signed in here, and who could not',
    can: () => has('activity.view'),
    open: ['Activity', '#activity/signins'],
    cols: ['Person', 'What happened', 'From', 'When'],
    none: 'Nobody has signed in yet.',
    every: 30000,
    read: async () => (await get('/api/activity/find?kind=signins&count=50')).entries,
    rows: (entries) => entries.map((entry, index) => ({
      id: String(index),
      tone: RESULT_TONES[entry.result] ?? 'bad',
      name: R.personName(entry.by),
      v: [entry.title, entry.from, { at: entry.at }],
    })),
    go() {
      location.hash = '#activity/signins';
    },
  });
})();
