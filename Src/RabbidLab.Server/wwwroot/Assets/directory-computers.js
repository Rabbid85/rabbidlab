// the Computers list: its views, columns, filter fields and CSV
(() => {
  const R = window.RabbidLab;
  const { esc, daysAgo, fld, muted, nameCell } = R;
  const { directory } = R;
  const { isInactive } = directory;
  const {
    isServer, computerStatus,
    column, dateColumn, monoColumn, yesColumn, whereColumn, memberOfColumn, whereField, membershipFields,
  } = R.directoryParts;

  const ROLES = ['Domain controller', 'Server', 'Workstation'];

  async function load() {
    const answer = await R.get('/api/ad/computers');
    directory.more.computers = answer.more;
    return answer.computers;
  }

  function roleOrder(computer) {
    if (computer.controller) {
      return 0;
    }
    return isServer(computer) ? 1 : 2;
  }

  function statusOrder(computer) {
    if (!computer.enabled) {
      return 2;
    }
    return isInactive(computer.lastSignIn) ? 1 : 0;
  }

  const views = [
    ['View', [
      { key: 'all', label: 'All computers' },
      { key: 'servers', label: 'Servers', where: isServer },
      { key: 'workstations', label: 'Workstations', where: (computer) => !isServer(computer) },
    ]],
    ['Cleanup', [
      {
        key: 'stale',
        label: 'Inactive (90+ days)',
        tone: 'amber',
        where: (computer) => computer.enabled && isInactive(computer.lastSignIn),
      },
      { key: 'disabled', label: 'Disabled', where: (computer) => !computer.enabled },
    ]],
  ];

  const csv = [
    ['Computer', (computer) => computer.name],
    ['DNS host name', (computer) => computer.host],
    ['Operating system', (computer) => computer.os],
    ['Version', (computer) => computer.osVersion],
    ['Description', (computer) => computer.description],
    ['Organizational unit', (computer) => computer.where],
    ['Last sign-in', (computer) => computer.lastSignIn],
    ['Created', (computer) => computer.created],
    ['Enabled', (computer) => computer.enabled],
    ['Domain controller', (computer) => computer.controller],
    ['Distinguished name', (computer) => computer.dn],
  ];

  const cols = [
    column('name', 'Computer', 180, (computer) => computer.name, {
      fixed: true,
      cell: (computer) => nameCell(isServer(computer) ? 'server' : 'laptop', computer.name),
    }),
    column('os', 'Operating system', 175, (computer) => computer.os, { on: true }),
    column('osVersion', 'OS version', 120, (computer) => computer.osVersion),
    column('host', 'DNS host name', 200, (computer) => computer.host),
    whereColumn({ on: true }),
    column('description', 'Description', 240, (computer) => computer.description),
    column('location', 'Location', 140, (computer) => computer.location),
    dateColumn('lastSignIn', 'Last sign-in', 105, (computer) => computer.lastSignIn, {
      on: true,
      cell: (computer) => esc(daysAgo(computer.lastSignIn)),
    }),
    dateColumn('created', 'Created', 110, (computer) => computer.created),
    column('status', 'Status', 100, statusOrder, { on: true, filter: true, cell: computerStatus }),
    column('role', 'Role', 120, roleOrder, { on: true, cell: (computer) => ROLES[roleOrder(computer)] }),
    monoColumn('username', 'Pre-Windows 2000 name', 165, (computer) => computer.username),
    column('servicePack', 'Service pack', 120, (computer) => computer.servicePack),
    column('managedBy', 'Managed by', 140, (computer) => computer.managedBy),
    memberOfColumn(),
    dateColumn('passwordSet', 'Password last set', 130, (computer) => computer.passwordSet),
    dateColumn('changed', 'Changed', 110, (computer) => computer.changed),
    dateColumn('lapsExpires', 'LAPS password expires', 170, (computer) => computer.lapsExpires, {
      cell: (computer) => (computer.lapsExpires ? esc(R.day(computer.lapsExpires)) : muted('No LAPS password')),
    }),
    column('spns', 'Service principal names', 180, (computer) => computer.spns ?? 0),
    column('encryption', 'Kerberos encryption', 150, (computer) => computer.encryption || ''),
    monoColumn('sid', 'SID', 230, (computer) => computer.sid),
    monoColumn('dn', 'Distinguished name', 260, (computer) => computer.dn),
    yesColumn('enabled', 'Enabled', (computer) => computer.enabled),
    yesColumn('controller', 'Domain controller', (computer) => computer.controller),
    yesColumn('delegation', 'Trusted for delegation', (computer) => computer.delegation),
  ];

  const fields = [
    ['Computer', [
      fld('name', 'Name', 'text', (computer) => computer.name),
      fld('host', 'DNS host name', 'text', (computer) => computer.host),
      fld('description', 'Description', 'text', (computer) => computer.description),
      fld('os', 'Operating system', 'choice', (computer) => computer.os),
      fld('osVersion', 'OS version', 'choice', (computer) => computer.osVersion),
      fld('servicePack', 'Service pack', 'choice', (computer) => computer.servicePack),
      fld('location', 'Location', 'choice', (computer) => computer.location),
      whereField(),
      fld('username', 'Pre-Windows 2000 name', 'text', (computer) => computer.username),
      fld('managedBy', 'Managed by', 'choice', (computer) => computer.managedBy),
      fld('sid', 'SID', 'text', (computer) => computer.sid),
      fld('dn', 'Distinguished name', 'text', (computer) => computer.dn),
    ]],
    ['Account', [
      fld('enabled', 'Enabled', 'yes', (computer) => computer.enabled),
      fld('controller', 'Domain controller', 'yes', (computer) => computer.controller),
      fld('lastSignIn', 'Last sign-in', 'days', (computer) => computer.lastSignIn, { never: true }),
      fld('passwordSet', 'Password last set', 'days', (computer) => computer.passwordSet),
      fld('created', 'Created', 'days', (computer) => computer.created),
      fld('changed', 'Changed', 'days', (computer) => computer.changed),
      fld('lapsExpires', 'LAPS password expires', 'until', (computer) => computer.lapsExpires),
    ]],
    ['Security', [
      fld('delegation', 'Trusted for delegation', 'yes', (computer) => computer.delegation),
      fld('spns', 'Service principal names', 'number', (computer) => computer.spns ?? 0),
      fld('encryption', 'Kerberos encryption', 'choice', (computer) => computer.encryption),
    ]],
    membershipFields(),
  ];

  directory.pages.computers = {
    title: 'Computers',
    icon: 'laptop',
    nouns: ['computer', 'computers'],
    every: 30000,
    hasTicks: true,
    stats: ['all', 'servers', 'workstations', 'stale'],
    key: (computer) => computer.name,
    load,
    find: (computer) => [computer.name, computer.host, computer.os, computer.description, computer.where],
    sort: { key: 'name', dir: 1 },
    views,
    csv,
    cols,
    fields,
  };
})();
