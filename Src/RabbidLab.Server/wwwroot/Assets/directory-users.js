// the Users list: its tabs, views, columns, filter fields and CSV
(() => {
  const R = window.RabbidLab;
  const { esc, badge, chip, daysAgo, fld, muted, toMs } = R;
  const { directory } = R;
  const { isInactive } = directory;
  const {
    NOTHING, displayName, daysUntil, isExpired, lastDay, picture, userStatus,
    column, dateColumn, monoColumn, yesColumn, whereColumn, memberOfColumn, whereField, membershipFields,
  } = R.directoryParts;

  const CUSTOM = Array.from({ length: 15 }, (_, index) => index + 1);

  // what the server sends along under more
  const extra = (name) => (user) => user.more?.[name];
  const custom = (number) => (user) => user.more?.custom?.[number];
  const aliases = (user) => (user.more?.aliases || []).join(', ');

  async function load() {
    const answer = await R.keep('/api/ad/users'); // the Org chart uses it too
    directory.more.users = answer.more;
    return answer.users;
  }

  function expiresSoon(user) {
    const days = user.passwordExpires ? daysUntil(user.passwordExpires) : -1;
    return user.enabled && days >= 0 && days <= 14;
  }

  function nameCell(user) {
    const name = displayName(user);
    return `<div class="who">${picture('user', name)}<b class="ell">${esc(name)}</b></div>`;
  }

  function roleCell(user) {
    if (user.service) {
      return chip('Service account', 'ember');
    }
    return user.protected ? badge('Privileged', 'amber') : NOTHING;
  }

  function roleOrder(user) {
    if (user.service) {
      return 0;
    }
    return user.protected ? 1 : 2;
  }

  function statusOrder(user) {
    if (user.locked) {
      return 0;
    }
    return user.enabled ? 1 : 2;
  }

  const views = [
    ['View', [
      { key: 'all', label: 'All users' },
      { key: 'enabled', label: 'Enabled', where: (user) => user.enabled },
      { key: 'disabled', label: 'Disabled', where: (user) => !user.enabled },
    ]],
    ['Needs attention', [
      { key: 'locked', label: 'Locked out', tone: 'red', quiet: true, where: (user) => user.locked },
      { key: 'expired', label: 'Expired passwords', tone: 'red', quiet: true, where: (user) => user.enabled && isExpired(user) },
      { key: 'expiring', label: 'Expiring passwords', tone: 'amber', quiet: true, where: expiresSoon },
      {
        key: 'inactive',
        label: 'Inactive (90+ days)',
        tone: 'amber',
        quiet: true,
        where: (user) => user.enabled && isInactive(user.lastSignIn),
      },
    ]],
    ['Review', [
      { key: 'privileged', label: 'Privileged accounts', quiet: true, where: (user) => user.protected },
      { key: 'noexpiry', label: 'Password never expires', quiet: true, where: (user) => user.neverExpires },
      { key: 'mustchange', label: 'Password change required', quiet: true, where: (user) => user.mustChange },
      { key: 'never', label: 'Never signed in', quiet: true, where: (user) => !user.lastSignIn },
      { key: 'ending', label: 'Accounts with an expiration date', quiet: true, where: (user) => Boolean(user.accountExpires) },
    ]],
  ];

  const csv = [
    ['Name', (user) => user.name],
    ['Logon name', (user) => user.username],
    ['User principal name', (user) => user.upn],
    ['Email', (user) => user.email],
    ['Department', (user) => user.department],
    ['Job title', (user) => user.title],
    ['Manager', (user) => user.manager],
    ['Organizational unit', (user) => user.where],
    ['Last sign-in', (user) => user.lastSignIn],
    ['Password last set', (user) => user.passwordSet],
    ['Password expires', (user) => user.passwordExpires],
    ['Password never expires', (user) => user.neverExpires],
    ['Must change password', (user) => user.mustChange],
    ['Account expires', (user) => user.accountExpires],
    ['Enabled', (user) => user.enabled],
    ['Locked out', (user) => user.locked],
    ['Privileged', (user) => user.protected],
    ['Created', (user) => user.created],
    ['Distinguished name', (user) => user.dn],
  ];

  const cols = [
    column('name', 'Name', 180, displayName, { fixed: true, cell: nameCell }),
    column('username', 'Pre-Windows 2000 logon name', 165, (user) => user.username, {
      on: true,
      cell: (user) => `<span class="mono">${esc(user.username)}</span>`,
    }),
    column('upn', 'User principal name', 230, (user) => user.upn),
    column('email', 'Email', 210, (user) => user.email),
    column('department', 'Department', 140, (user) => user.department, { on: true }),
    column('title', 'Job title', 150, (user) => user.title),
    column('company', 'Company', 140, (user) => user.company),
    column('office', 'Office', 120, (user) => user.office),
    column('phone', 'Phone', 120, (user) => user.phone),
    column('manager', 'Manager', 160, (user) => user.manager),
    whereColumn(),
    column('description', 'Description', 240, (user) => user.description),
    dateColumn('lastSignIn', 'Last sign-in', 105, (user) => user.lastSignIn, {
      on: true,
      cell: (user) => esc(daysAgo(user.lastSignIn)),
    }),
    dateColumn('passwordSet', 'Password last set', 130, (user) => user.passwordSet),
    dateColumn('passwordExpires', 'Password expires', 130, (user) => (user.neverExpires ? null : user.passwordExpires), {
      get: (user) => toMs(user.passwordExpires),
    }),
    dateColumn('accountExpires', 'Account expires', 130, (user) => user.accountExpires, {
      cell: (user) => (user.accountExpires ? esc(lastDay(user.accountExpires)) : muted('Never')),
    }),
    dateColumn('created', 'Created', 110, (user) => user.created),
    column('status', 'Status', 100, statusOrder, { on: true, filter: true, cell: userStatus }),
    column('role', 'Role', 120, roleOrder, { on: true, cell: roleCell }),
    column('offboarding', 'Offboarding', 220, (user) => R.offboard.sortOf(user.username) ?? 0, {
      on: true,
      cell: (user) => R.offboard.cell(user.username) || NOTHING,
      text: (user) => R.offboard.status(user.username),
    }),

    // the rest is hidden until picked under Columns
    column('first', 'First name', 110, (user) => user.first),
    column('last', 'Last name', 110, (user) => user.last),
    column('initials', 'Initials', 90, extra('initials')),
    column('mobile', 'Mobile', 110, extra('mobile')),
    column('ipPhone', 'IP phone', 110, extra('ipPhone')),
    column('fax', 'Fax', 110, extra('fax')),
    column('street', 'Street', 160, extra('street')),
    column('city', 'City', 110, extra('city')),
    column('state', 'State or province', 120, extra('state')),
    column('postalCode', 'ZIP or postal code', 130, extra('postalCode')),
    column('country', 'Country', 110, extra('country')),
    column('employeeId', 'Employee ID', 120, extra('employeeId')),
    column('employeeNumber', 'Employee number', 140, extra('employeeNumber')),
    column('employeeType', 'Employee type', 130, extra('employeeType')),
    monoColumn('homeFolder', 'Home folder', 170, extra('homeFolder')),
    column('homeDrive', 'Home drive', 100, extra('homeDrive')),
    monoColumn('profilePath', 'Profile path', 170, extra('profilePath')),
    column('logonScript', 'Logon script', 130, extra('logonScript')),
    column('webPage', 'Web page', 140, extra('webPage')),
    column('notes', 'Notes', 200, extra('notes')),
    column('aliases', 'Email aliases', 180, aliases),
    memberOfColumn(),
    column('logons', 'Logon count', 115, (user) => user.more?.logons ?? ''),
    column('badPasswords', 'Bad password count', 150, (user) => user.more?.badPasswords ?? ''),
    dateColumn('lastBadPassword', 'Last bad password', 145, extra('lastBadPassword')),
    dateColumn('changed', 'Changed', 110, extra('changed')),
    monoColumn('sid', 'SID', 230, extra('sid')),
    monoColumn('dn', 'Distinguished name', 260, (user) => user.dn),
    yesColumn('enabled', 'Enabled', (user) => user.enabled),
    yesColumn('locked', 'Locked out', (user) => user.locked),
    yesColumn('neverExpires', 'Password never expires', (user) => user.neverExpires),
    yesColumn('mustChange', 'Must change password', (user) => user.mustChange),
    yesColumn('smartcard', 'Smart card required', (user) => user.smartcard),
    yesColumn('sensitive', 'Account is sensitive and cannot be delegated', (user) => user.sensitive),
    yesColumn('delegation', 'Trusted for delegation', extra('delegation')),
    yesColumn('noPassword', 'Password not required', extra('noPasswordNeeded')),
    yesColumn('reversible', 'Reversible encryption', (user) => user.reversible),
    yesColumn('desOnly', 'DES encryption only', (user) => user.desOnly),
    yesColumn('noPreauth', 'No Kerberos preauthentication', (user) => user.noPreauth),
    ...CUSTOM.map((number) => column(`ext${number}`, `Custom attribute ${number}`, 130, custom(number))),
  ];

  const fields = [
    ['Account', [
      fld('enabled', 'Enabled', 'yes', (user) => user.enabled),
      fld('locked', 'Locked out', 'yes', (user) => user.locked),
      fld('protected', 'Privileged', 'yes', (user) => user.protected),
      fld('neverExpires', 'Password never expires', 'yes', (user) => user.neverExpires),
      fld('mustChange', 'User must change password at next sign-in', 'yes', (user) => user.mustChange),
      fld('lastSignIn', 'Last sign-in', 'days', (user) => user.lastSignIn, { never: true }),
      fld('passwordSet', 'Password last set', 'days', (user) => user.passwordSet),
      fld('passwordExpires', 'Password expires', 'until', (user) => (user.neverExpires ? null : user.passwordExpires)),
      fld('accountExpires', 'Account expires', 'until', (user) => user.accountExpires),
      fld('created', 'Created', 'days', (user) => user.created),
      fld('changed', 'Changed', 'days', extra('changed')),
      fld('lastBadPassword', 'Last bad password', 'days', extra('lastBadPassword')),
      fld('badPasswords', 'Bad password count', 'number', extra('badPasswords')),
      fld('logons', 'Logon count', 'number', extra('logons')),
    ]],
    ['Security', [
      fld('smartcard', 'Smart card required', 'yes', (user) => user.smartcard),
      fld('sensitive', 'Account is sensitive and cannot be delegated', 'yes', (user) => user.sensitive),
      fld('delegation', 'Trusted for delegation', 'yes', extra('delegation')),
      fld('noPassword', 'Password not required', 'yes', extra('noPasswordNeeded')),
      fld('reversible', 'Reversible encryption', 'yes', (user) => user.reversible),
      fld('desOnly', 'DES encryption only', 'yes', (user) => user.desOnly),
      fld('noPreauth', 'No Kerberos preauthentication', 'yes', (user) => user.noPreauth),
    ]],
    ['Identity', [
      fld('name', 'Name', 'text', (user) => user.name),
      fld('first', 'First name', 'text', (user) => user.first),
      fld('last', 'Last name', 'text', (user) => user.last),
      fld('initials', 'Initials', 'text', extra('initials')),
      fld('username', 'Pre-Windows 2000 logon name', 'text', (user) => user.username),
      fld('upn', 'User principal name', 'text', (user) => user.upn),
      fld('email', 'Email', 'text', (user) => user.email),
      fld('aliases', 'Email aliases', 'text', aliases),
      fld('description', 'Description', 'text', (user) => user.description),
      fld('notes', 'Notes', 'text', extra('notes')),
      fld('sid', 'SID', 'text', extra('sid')),
      fld('dn', 'Distinguished name', 'text', (user) => user.dn),
    ]],
    ['Organization', [
      fld('department', 'Department', 'choice', (user) => user.department),
      fld('title', 'Job title', 'choice', (user) => user.title),
      fld('company', 'Company', 'choice', (user) => user.company),
      fld('office', 'Office', 'choice', (user) => user.office),
      fld('manager', 'Manager', 'choice', (user) => user.manager),
      whereField(),
      fld('employeeId', 'Employee ID', 'text', extra('employeeId')),
      fld('employeeNumber', 'Employee number', 'text', extra('employeeNumber')),
      fld('employeeType', 'Employee type', 'choice', extra('employeeType')),
    ]],
    ['Contact and address', [
      fld('phone', 'Phone', 'text', (user) => user.phone),
      fld('mobile', 'Mobile', 'text', extra('mobile')),
      fld('ipPhone', 'IP phone', 'text', extra('ipPhone')),
      fld('fax', 'Fax', 'text', extra('fax')),
      fld('street', 'Street', 'text', extra('street')),
      fld('city', 'City', 'choice', extra('city')),
      fld('state', 'State or province', 'choice', extra('state')),
      fld('postalCode', 'ZIP or postal code', 'text', extra('postalCode')),
      fld('country', 'Country', 'choice', extra('country')),
      fld('webPage', 'Web page', 'text', extra('webPage')),
    ]],
    ['Profile', [
      fld('homeFolder', 'Home folder', 'text', extra('homeFolder')),
      fld('homeDrive', 'Home drive', 'choice', extra('homeDrive')),
      fld('profilePath', 'Profile path', 'text', extra('profilePath')),
      fld('logonScript', 'Logon script', 'choice', extra('logonScript')),
    ]],
    membershipFields(),
    ['Custom attributes', CUSTOM.map((number) => fld(`ext${number}`, `Custom attribute ${number}`, 'text', custom(number)))],
  ];

  directory.pages.users = {
    title: 'Users',
    icon: 'user',
    nouns: ['user', 'users'],
    every: 30000,
    hasTicks: true,
    stats: ['all', 'locked', 'expired', 'inactive'],
    key: (user) => user.username,
    load,
    // the accounts Windows and AD made for themselves have a tab of their own
    tabs: [
      { key: 'people', label: 'People', icon: 'user', where: (user) => !user.system },
      { key: 'system', label: 'System accounts', icon: 'key', where: (user) => user.system },
    ],
    find: (user) => [user.name, user.username, user.upn, user.email, user.title, user.department, user.where],
    sort: { key: 'name', dir: 1 },
    views,
    csv,
    cols,
    fields,
  };
})();
