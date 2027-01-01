// cells, pictures and words that the Active Directory lists and their side panel share
(() => {
  const R = window.RabbidLab;
  const { esc, svg, badge, day, fld, initials, muted, toMs } = R;
  const { KIND_ICONS, isInactive, whereOf } = R.directory;
  const DAY = 86400000;
  const NOTHING = muted('-');

  const displayName = (row) => row.name || row.username;
  const isServer = (computer) => /server/i.test(computer.os || '');
  const daysUntil = (iso) => Math.floor((new Date(iso) - Date.now()) / DAY);
  const isExpired = (user) => Boolean(user.passwordExpires) && daysUntil(user.passwordExpires) < 0;
  const groupType = (group) => (group.security ? 'Security' : 'Distribution');
  const groupNames = (row) => (row.groups || []).map((group) => group.name);

  // AD keeps the midnight after the last day an account works
  const lastDay = (iso) => day(new Date(new Date(iso) - 1));

  function picture(kind, name, look = '') {
    if (kind === 'user') {
      return `<span class="pic user ${look}">${esc(initials(name))}</span>`;
    }
    return `<span class="pic ${look}">${svg(KIND_ICONS[kind] || 'folder')}</span>`;
  }

  function userStatus(user) {
    if (user.locked) {
      return badge('Locked out', 'red');
    }
    if (!user.enabled) {
      return badge('Disabled', 'grey');
    }
    return isExpired(user) ? badge('Password expired', 'red') : badge('Enabled', 'green');
  }

  function computerStatus(computer) {
    if (!computer.enabled) {
      return badge('Disabled', 'grey');
    }
    return isInactive(computer.lastSignIn) ? badge('Inactive', 'amber') : badge('Enabled', 'green');
  }

  function passwordWords(user) {
    if (user.mustChange) {
      return 'Must change at next sign-in';
    }
    if (user.neverExpires) {
      return 'Never expires';
    }
    return user.passwordExpires ? `Expires ${day(user.passwordExpires)}` : '';
  }

  // --- cells ---
  const dateCell = (iso) => (iso ? esc(day(iso)) : muted('Never'));
  const monoCell = (value) => (value ? `<span class="mono ell">${esc(value)}</span>` : '');
  const mutedCell = (value) => R.ell(value, 'muted');

  // a number opens the window with who or what it counts
  function countCell(command, text, tip = '') {
    return `<button type="button" class="count-link" data-view="${command}" data-tip="${esc(tip)}">${text}</button>`;
  }

  const groupsCell = (row) => countCell('groups-view', groupNames(row).length.toLocaleString(), groupNames(row).join(', '));
  const membersText = (group) => (group.moreMembers ? '1,500+' : group.members.toLocaleString());
  const membersCell = (group) => countCell('members-view', membersText(group));

  // --- columns. w is in pixels ---
  const column = (key, label, w, get, options = {}) => ({ key, label, w, get, ...options });

  function dateColumn(key, label, w, read, options = {}) {
    return column(key, label, w, (row) => toMs(read(row)), { cell: (row) => dateCell(read(row)), ...options });
  }

  function monoColumn(key, label, w, read) {
    return column(key, label, w, read, { cell: (row) => monoCell(read(row)) });
  }

  // wide enough for its own heading
  function yesColumn(key, label, read) {
    return column(key, label, Math.max(110, label.length * 7 + 30), (row) => Boolean(read(row)), {
      cell: (row) => (read(row) ? 'Yes' : muted('No')),
      text: (row) => (read(row) ? 'Yes' : 'No'),
    });
  }

  const whereColumn = (options) => column('where', 'Organizational unit', 145, whereOf, options);
  const memberOfColumn = () => column('memberOf', 'Member of', 110, (row) => groupNames(row).length, { cell: groupsCell });

  const whereField = () => fld('where', 'Organizational unit', 'ou', (row) => row.where || '');
  const membershipFields = () => ['Membership', [
    fld('groups', 'Member of group', 'member', groupNames),
    fld('memberOf', 'Number of groups', 'number', (row) => groupNames(row).length),
  ]];

  R.directoryParts = {
    DAY,
    NOTHING,
    displayName,
    isServer,
    daysUntil,
    isExpired,
    groupType,
    lastDay,
    picture,
    userStatus,
    computerStatus,
    passwordWords,
    monoCell,
    mutedCell,
    membersText,
    membersCell,
    column,
    dateColumn,
    monoColumn,
    yesColumn,
    whereColumn,
    memberOfColumn,
    whereField,
    membershipFields,
  };
})();
