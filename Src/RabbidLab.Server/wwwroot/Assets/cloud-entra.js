// the Entra ID page: users, groups, devices and admin roles
(() => {
  const R = window.RabbidLab;
  const { esc, badge, facts, muted, none, since, toMs } = R;
  const {
    byName, column, textColumn, nameColumn, dayColumn, monoColumn, enabledColumn, sourceColumn, userColumns, isUnlicensed,
  } = R.cloud.parts;

  const PORTAL = 'https://entra.microsoft.com/#view';
  const STALE_DAYS = 90;

  const isStale = (device) => !device.seen || Date.now() - toMs(device.seen) > STALE_DAYS * 86400000;

  const users = {
    name: 'Users',
    one: 'User',
    noun: 'users',
    icon: 'user',
    path: '/api/cloud/entra/users',
    sort: byName,
    views: [
      { key: 'all', label: 'All users' },
      { key: 'enabled', label: 'Enabled', where: (user) => user.enabled },
      { key: 'disabled', label: 'Disabled', tone: 'grey', where: (user) => !user.enabled },
      { key: 'guests', label: 'Guests', where: (user) => user.guest },
      { key: 'synced', label: 'Synced from AD', where: (user) => user.synced },
      { key: 'cloud', label: 'Cloud only', where: (user) => !user.synced },
      { key: 'unlicensed', label: 'No licence', tone: 'amber', where: isUnlicensed },
    ],
    cols: userColumns,
    link: (user) => `${PORTAL}/Microsoft_AAD_UsersAndTenants/UserProfileMenuBlade/~/overview/userId/${user.id}`,
  };

  const groups = {
    name: 'Groups',
    one: 'Group',
    noun: 'groups',
    icon: 'users',
    path: '/api/cloud/entra/groups',
    sort: byName,
    views: [
      { key: 'all', label: 'All groups' },
      { key: 'm365', label: 'Microsoft 365', where: (group) => group.kind === 'Microsoft 365' },
      { key: 'security', label: 'Security', where: (group) => group.kind === 'Security' },
      { key: 'mailsec', label: 'Mail-enabled security', where: (group) => group.kind === 'Mail-enabled security' },
      { key: 'dl', label: 'Distribution lists', where: (group) => group.kind === 'Distribution list' },
      { key: 'dynamic', label: 'Dynamic membership', where: (group) => group.dynamic },
      { key: 'synced', label: 'Synced from AD', where: (group) => group.synced },
    ],
    cols: [
      nameColumn('Name', 230, 'users'),
      textColumn('kind', 'Group type', 170, { on: true }),
      textColumn('mail', 'Email', 230, { on: true, cell: (group) => (group.mail ? esc(group.mail) : muted('None')) }),
      column('members', 'Membership', 120, (group) => (group.dynamic ? 'Dynamic' : 'Assigned'), { on: true }),
      sourceColumn(),
      textColumn('description', 'Description', 260),
      dayColumn('created', 'Created'),
      monoColumn('id', 'Object ID', 290),
    ],
    link: (group) => `${PORTAL}/Microsoft_AAD_IAM/GroupDetailsMenuBlade/~/Overview/groupId/${group.id}`,
  };

  // Intune may not have looked at it, and that's no failure
  function compliantWord(device) {
    if (device.compliant === null) {
      return 'Not evaluated';
    }
    return device.compliant ? 'Yes' : 'No';
  }

  function compliantCell(device) {
    const word = compliantWord(device);
    if (device.compliant === null) {
      return muted(word);
    }
    return badge(word, device.compliant ? 'green' : 'amber');
  }

  const devices = {
    name: 'Devices',
    one: 'Device',
    noun: 'devices',
    icon: 'laptop',
    path: '/api/cloud/entra/devices',
    sort: byName,
    views: [
      { key: 'all', label: 'All devices' },
      { key: 'joined', label: 'Microsoft Entra joined', where: (device) => device.join === 'Microsoft Entra joined' },
      { key: 'hybrid', label: 'Hybrid joined', where: (device) => device.join === 'Hybrid joined' },
      { key: 'registered', label: 'Registered', where: (device) => device.join === 'Registered' },
      { key: 'noncompliant', label: 'Not compliant', tone: 'amber', where: (device) => device.compliant === false },
      { key: 'stale', label: 'No sign-in for 90 days', tone: 'amber', where: isStale },
    ],
    cols: [
      nameColumn('Name', 200, 'laptop'),
      textColumn('os', 'Operating system', 190, { on: true }),
      textColumn('join', 'Join type', 170, { on: true }),
      column('compliant', 'Compliant', 110, compliantWord, { on: true, cell: compliantCell }),
      column('seen', 'Last sign-in', 130, (device) => toMs(device.seen), {
        on: true,
        text: (device) => device.seen || '',
        cell: (device) => (device.seen ? esc(since(device.seen)) : muted('Never')),
      }),
      enabledColumn(),
      column('managed', 'Managed', 100, (device) => (device.managed ? 'Yes' : 'No')),
      dayColumn('registered', 'Registered'),
      monoColumn('id', 'Object ID', 290),
    ],
    link: (device) => `${PORTAL}/Microsoft_AAD_Devices/DeviceDetailsMenuBlade/~/Properties/objectId/${device.id}`,
  };

  function memberWords(member) {
    return member.upn || (member.kind === 'servicePrincipal' ? 'App' : member.kind);
  }

  function roleMembers(role) {
    if (!role.members.length) {
      return none('No one holds this role.');
    }
    return facts(role.members.map((member) => [member.name || member.id, esc(memberWords(member))]));
  }

  const roles = {
    name: 'Admin roles',
    one: 'Admin role',
    noun: 'roles',
    icon: 'crown',
    path: '/api/cloud/entra/roles',
    sort: byName,
    views: [
      { key: 'all', label: 'All roles' },
      { key: 'global', label: 'Global Administrator', tone: 'amber', where: (role) => role.name === 'Global Administrator' },
    ],
    cols: [
      nameColumn('Role', 240, 'crown'),
      column('count', 'Members', 100, (role) => role.members.length, { on: true }),
      column('members', 'Assigned to', 320, (role) => role.members.map((member) => member.name).join(', '), { on: true }),
      textColumn('description', 'Description', 360),
      monoColumn('id', 'Object ID', 290),
    ],
    tab: { key: 'members', label: 'Members', count: (role) => role.members.length, body: roleMembers },
    link: () => `${PORTAL}/Microsoft_AAD_IAM/RolesManagementMenuBlade/~/AllRoles`,
  };

  R.cloud.services.entra = {
    name: 'Entra ID',
    icon: 'user-check',
    portal: 'the Microsoft Entra admin center',
    lists: { users, groups, devices, roles },
  };
})();
