// what Actions has for users, groups, computers and audit rows, in the order it's used
(() => {
  const R = window.RabbidLab;
  const { count } = R;
  const { pages } = R.directory;
  const { FLAGS, COPIES, may, isSent, run } = R.directoryCommands;

  // one thing in it is just that thing
  function subMenu(label, items) {
    const sub = items.filter(Boolean);
    const things = sub.filter((item) => item !== '-');
    return things.length > 1 ? { label, sub } : things[0];
  }

  function itemsFor(page, rows) {
    const [one, many] = pages[page].nouns;
    const total = rows.length;
    const isOne = total === 1;

    // left out when your role can't, or when it's never sent for any of them
    function item(command, label, options = {}) {
      const isOffered = may(command) && rows.some((row) => isSent(command, page, row));
      return isOffered ? { act: command, label, ...options } : null;
    }

    const forOne = (command, label) => item(command, label, { disabled: !isOne });

    // only for the ones it changes something for
    function some(isFor, command, label) {
      const number = rows.filter(isFor).length;
      if (!number) {
        return null;
      }
      return item(command, label, { hint: number < total ? `${number} of ${total}` : '' });
    }

    // there's nothing for it to do, and the hint says why
    const off = (command, label, hint) => item(command, label, { disabled: true, hint });

    function toggle(flag, onLabel, offLabel) {
      const isOn = (user) => Boolean(user[FLAGS[flag].field]);
      return [
        some((user) => !isOn(user), `flag-on:${flag}`, onLabel),
        some(isOn, `flag-off:${flag}`, offLabel),
      ];
    }

    function onOff() {
      const accounts = isOne ? 'account' : 'accounts';
      return [
        some((row) => !row.enabled, 'enable', `Enable ${accounts}`),
        some((row) => row.enabled, 'disable', `Disable ${accounts}`),
        some((row) => row.locked, 'unlock', `Unlock ${accounts}`),
      ];
    }

    // --- groups ---
    const isInGroup = (row) => row.groups?.length > 0;
    const hasMembers = (group) => group.members > 0 || group.moreMembers;
    const addTo = item('groups-add', 'Add to groups…');
    const removeFrom = some(isInGroup, 'groups-remove', 'Remove from groups…')
      || off('groups-remove', 'Remove from groups…', 'In no groups');
    const viewGroups = item('groups-view', 'View groups');
    const removeFromAll = some(isInGroup, 'groups-remove-all', 'Remove from all groups…');

    const ownGroups = () => [
      viewGroups,
      addTo,
      removeFrom,
      removeFromAll,
      subMenu('Copy groups', [item('groups-copy', `From another ${one}…`), forOne('groups-copy-to', `To other ${many}…`)]),
    ];

    const ownMembers = () => [
      item('members-view', 'View members'),
      item('members-add', 'Add members…'),
      some(hasMembers, 'members-remove', 'Remove members…') || off('members-remove', 'Remove members…', 'No members'),
      subMenu('Copy members', [item('members-copy', 'From another group…'), forOne('members-copy-to', 'To other groups…')]),
      subMenu('Member of', [
        viewGroups,
        addTo,
        removeFrom,
        removeFromAll,
        '-',
        item('groups-copy', 'Copy groups from another group…'),
        forOne('groups-copy-to', 'Copy groups to other groups…'),
      ]),
    ];

    // --- users ---
    function account() {
      const expiry = isOne && rows[0].accountExpires ? 'Change account expiration…' : 'Set account expiration…';
      return subMenu('Account', [
        ...onOff(),
        '-',
        item('expiry', expiry),
        some((user) => user.accountExpires, 'expiry-clear', 'Remove account expiration'),
        '-',
        R.has('ad.enable') && item('offboard', isOne ? 'Offboard…' : `Offboard ${total} users…`),
      ]);
    }

    function password() {
      return subMenu('Password', [
        item('password', isOne ? 'Reset password…' : `Reset password for ${total} users…`),
        '-',
        some((user) => !user.mustChange && !user.neverExpires, 'flag-on:mustchange', 'Require password change at next sign-in'),
        some((user) => user.mustChange, 'flag-off:mustchange', 'Clear password change requirement'),
        '-',
        ...toggle('noexpiry', 'Set password to never expire', 'Set password to expire per policy'),
        '-',
        item('flag-on:cannotchange', 'Prevent user from changing password'),
        item('flag-off:cannotchange', 'Allow user to change password'),
      ]);
    }

    function security() {
      return subMenu('Security', [
        ...toggle('sensitive', 'Mark as sensitive (cannot be delegated)', 'Allow delegation'),
        ...toggle('smartcard', 'Require smart card for interactive sign-in', 'Do not require smart card'),
        '-',
        ...toggle('reversible', 'Store password using reversible encryption', 'Do not store password using reversible encryption'),
        ...toggle('des', 'Use only Kerberos DES encryption types', 'Clear Kerberos DES-only setting'),
        ...toggle('preauth', 'Do not require Kerberos preauthentication', 'Require Kerberos preauthentication'),
      ]);
    }

    // --- all of it ---
    const properties = forOne('open', 'Properties');
    const exportThem = item('export', 'Export to CSV');

    if (page === 'audit') {
      const canOpen = isOne && R.directoryAudit.canOpen(rows[0]);
      return [properties, canOpen && item('openobj', `Open ${rows[0].name}`), exportThem];
    }

    const own = {
      users: () => [...ownGroups(), '-', account(), password(), security()],
      groups: ownMembers,
      computers: () => [...ownGroups(), '-', subMenu('Account', onOff())],
    };
    const isUsers = page === 'users';
    const gone = rows.filter((row) => isSent('delete', page, row)).length;

    return [
      ...own[page](),
      '-',
      properties,
      item('edit', 'Edit…'),
      isUsers && forOne('rename', 'Rename…'),
      item('move', 'Move…'),
      isUsers && R.has('ad.enable') && forOne('runflow', 'Run a job or workflow…'),
      '-',
      subMenu('More', [
        ...COPIES[page].map((copy) => item(`copy:${copy.key}`, `Copy ${isOne ? copy.one : copy.many}`)),
        '-',
        forOne('attrs', 'View in attribute browser'),
        isUsers && R.alerts.canSee() && forOne('alertme', 'Alert me about this user…'),
      ]),
      exportThem,
      '-',
      item('delete', gone === 1 ? 'Delete…' : `Delete ${count(gone, one, many)}…`, { danger: true }),
    ];
  }

  // place is what R.actions.open takes
  function open(place, page, rows, { isInPanel = false } = {}) {
    if (!rows.length) {
      return;
    }
    // the panel has the properties already
    const items = itemsFor(page, rows).filter((item) => item && !(isInPanel && item.act === 'open'));
    R.actions.open(place, { items, pick: (command) => run(command, page, rows) });
  }

  R.directoryMenu = { open };
})();
