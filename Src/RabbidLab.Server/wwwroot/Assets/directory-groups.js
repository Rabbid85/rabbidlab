// the Groups list: its views, columns, filter fields and CSV
(() => {
  const R = window.RabbidLab;
  const { badge, fld, nameCell } = R;
  const { directory } = R;
  const {
    NOTHING, groupType,
    column, dateColumn, monoColumn, yesColumn, whereColumn, memberOfColumn, whereField, membershipFields,
  } = R.directoryParts;

  async function load() {
    const groups = await R.get('/api/ad/groups');
    directory.more.groups = groups.more;
    return groups;
  }

  // Domain Users and the like count members by primary group, so AD says they have none
  const isEmpty = (group) => group.members === 0 && !group.moreMembers && !group.system;

  const membersCell = (group) => `<span class="num">${group.moreMembers ? '1,500+' : group.members.toLocaleString()}</span>`;

  const views = [
    ['Type', [
      { key: 'all', label: 'All groups' },
      { key: 'security', label: 'Security', where: (group) => group.security },
      { key: 'distribution', label: 'Distribution', where: (group) => !group.security },
      { key: 'privileged', label: 'Privileged', where: (group) => group.protected },
    ]],
    ['Cleanup', [{ key: 'empty', label: 'Empty groups', tone: 'amber', where: isEmpty }]],
  ];

  const csv = [
    ['Group', (group) => group.name],
    ['Description', (group) => group.description],
    ['Group type', groupType],
    ['Group scope', (group) => group.scope],
    ['Members', (group) => group.members],
    ['Privileged', (group) => group.protected],
    ['Organizational unit', (group) => group.where],
    ['Distinguished name', (group) => group.dn],
  ];

  const cols = [
    column('name', 'Group', 180, (group) => group.name, { fixed: true, cell: (group) => nameCell('users', group.name) }),
    column('type', 'Group type', 110, groupType, { on: true, cell: groupType }),
    column('privileged', 'Privileged', 105, (group) => (group.protected ? 0 : 1), {
      on: true,
      cell: (group) => (group.protected ? badge('Privileged', 'amber') : NOTHING),
    }),
    column('scope', 'Group scope', 120, (group) => group.scope, { on: true }),
    column('members', 'Members', 90, (group) => group.members, { on: true, cell: membersCell }),
    whereColumn({ on: true }),
    column('description', 'Description', 240, (group) => group.description),
    column('email', 'Email', 210, (group) => group.email),
    column('notes', 'Notes', 200, (group) => group.notes),
    monoColumn('username', 'Pre-Windows 2000 name', 165, (group) => group.username),
    column('managedBy', 'Managed by', 140, (group) => group.managedBy),
    memberOfColumn(),
    dateColumn('created', 'Created', 110, (group) => group.created),
    dateColumn('changed', 'Changed', 110, (group) => group.changed),
    monoColumn('sid', 'SID', 230, (group) => group.sid),
    monoColumn('dn', 'Distinguished name', 260, (group) => group.dn),
    yesColumn('system', 'Built-in', (group) => group.system),
  ];

  const fields = [
    ['Group', [
      fld('name', 'Name', 'text', (group) => group.name),
      fld('description', 'Description', 'text', (group) => group.description),
      fld('type', 'Group type', 'choice', groupType),
      fld('scope', 'Group scope', 'choice', (group) => group.scope),
      fld('members', 'Members', 'number', (group) => group.members),
      fld('protected', 'Privileged', 'yes', (group) => group.protected),
      fld('email', 'Email', 'text', (group) => group.email),
      whereField(),
      fld('username', 'Pre-Windows 2000 name', 'text', (group) => group.username),
      fld('managedBy', 'Managed by', 'choice', (group) => group.managedBy),
      fld('notes', 'Notes', 'text', (group) => group.notes),
      fld('system', 'Built-in', 'yes', (group) => group.system),
      fld('created', 'Created', 'days', (group) => group.created),
      fld('changed', 'Changed', 'days', (group) => group.changed),
      fld('sid', 'SID', 'text', (group) => group.sid),
      fld('dn', 'Distinguished name', 'text', (group) => group.dn),
    ]],
    membershipFields(),
  ];

  directory.pages.groups = {
    title: 'Groups',
    icon: 'users',
    nouns: ['group', 'groups'],
    every: 60000,
    hasTicks: true,
    stats: ['all', 'security', 'privileged', 'empty'],
    key: (group) => group.dn,
    load,
    find: (group) => [group.name, group.description, group.where],
    sort: { key: 'name', dir: 1 },
    views,
    csv,
    cols,
    fields,
  };
})();
