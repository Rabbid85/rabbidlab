// everything that can be done to a user, group or computer: what each command does, and the permission it needs
(() => {
  const R = window.RabbidLab;
  const { directory } = R;
  const { pages, parentOf } = directory;
  const { requests, run, who } = R.directoryChanges;
  const { displayName } = R.directoryParts;
  const { openExpiration, openEdit, openRename, openMove, askDelete } = R.directoryEdit;

  const SIGN_IN = ['enable', 'disable', 'password', 'flag-on', 'flag-off', 'expiry', 'expiry-clear', 'delete'];

  // field is where the user has it. on and off are what the toast says
  const FLAGS = {
    mustchange: {
      field: 'mustChange',
      on: (name) => `${name} must change password at next sign-in.`,
      off: (name) => `Password change requirement cleared for ${name}.`,
    },
    noexpiry: {
      field: 'neverExpires',
      on: (name) => `Password set to never expire for ${name}.`,
      off: (name) => `Password set to expire per policy for ${name}.`,
    },
    // nobody knows how it's set, it's in the permissions
    cannotchange: {
      on: (name) => `Prevented ${name} from changing the password.`,
      off: (name) => `Allowed ${name} to change the password.`,
    },
    sensitive: {
      field: 'sensitive',
      on: (name) => `Marked ${name} as sensitive (cannot be delegated).`,
      off: (name) => `Allowed delegation for ${name}.`,
    },
    smartcard: {
      field: 'smartcard',
      on: (name) => `Smart card required for ${name}.`,
      off: (name) => `Smart card no longer required for ${name}.`,
    },
    reversible: {
      field: 'reversible',
      on: (name) => `Reversible password encryption enabled for ${name}.`,
      off: (name) => `Reversible password encryption disabled for ${name}.`,
    },
    des: {
      field: 'desOnly',
      on: (name) => `Set ${name} to use only Kerberos DES encryption types.`,
      off: (name) => `Kerberos DES-only setting cleared for ${name}.`,
    },
    preauth: {
      field: 'noPreauth',
      on: (name) => `Kerberos preauthentication disabled for ${name}.`,
      off: (name) => `Kerberos preauthentication enabled for ${name}.`,
    },
  };

  const DN = { key: 'dn', one: 'distinguished name', many: 'distinguished names', get: (row) => row.dn };
  const EMAIL = { key: 'email', one: 'email address', many: 'email addresses', get: (row) => row.email };
  const NAME = { key: 'name', one: 'name', many: 'names', get: displayName };
  const COPIES = {
    users: [
      NAME,
      { key: 'username', one: 'logon name', many: 'logon names', get: (user) => user.username },
      { key: 'upn', one: 'user principal name', many: 'user principal names', get: (user) => user.upn },
      EMAIL,
      DN,
    ],
    groups: [NAME, EMAIL, DN],
    computers: [NAME, { key: 'host', one: 'DNS host name', many: 'DNS host names', get: (computer) => computer.host }, DN],
  };

  // --- what the bigger commands do ---
  function turnOnOrOff(page, rows, on) {
    const changed = rows.filter((row) => row.enabled !== on);
    run(page, changed, {
      doing: on ? 'Enabling' : 'Disabling',
      done: `${who(page, changed)} ${on ? 'enabled' : 'disabled'}.`,
      request: (row) => requests.enable(page, row, on),
    });
  }

  function unlock(page, users) {
    const locked = users.filter((user) => user.locked);
    run(page, locked, {
      doing: 'Unlocking',
      done: `${who(page, locked)} unlocked.`,
      request: (user) => requests.user(user, 'unlock'),
    });
  }

  function clearExpiration(page, users) {
    const ending = users.filter((user) => user.accountExpires);
    run(page, ending, {
      doing: 'Removing account expiration',
      done: `Account expiration removed for ${who(page, ending)}.`,
      request: (user) => requests.user(user, 'expiry', { date: null }),
    });
  }

  function resetPassword(page, users) {
    const name = who(page, users);
    if (users.length === 1) {
      const [path] = requests.user(users[0], 'password');
      R.passwords.reset(name, path, 'This also unlocks the account if it is locked out.', directory.reload);
      return;
    }
    R.passwords.resetMany(users, (form) => run(page, users, {
      doing: 'Resetting passwords',
      done: `Passwords reset for ${name}.`,
      request: (user) => requests.user(user, 'password', form),
    }));
  }

  function setFlag(page, users, flag, on) {
    const { field } = FLAGS[flag];
    // AD won't take both
    const isStuck = (user) => flag === 'mustchange' && on && user.neverExpires;
    const changed = users.filter((user) => !field || (Boolean(user[field]) !== on && !isStuck(user)));
    if (!changed.length && users.some(isStuck)) {
      const how = 'Set the password to expire per policy before requiring a change at next sign-in.';
      R.toast('Password never expires.', how, { tone: 'warn' });
    }
    run(page, changed, {
      doing: 'Updating account options',
      done: FLAGS[flag][on ? 'on' : 'off'](who(page, changed)),
      request: (user) => requests.flag(user, flag, on),
    });
  }

  function copy(page, rows, key) {
    const { one, many, get } = COPIES[page].find((choice) => choice.key === key);
    const values = rows.map(get).filter(Boolean);
    if (!values.length) {
      R.toast(`No ${many} to copy.`, '', { tone: 'warn' });
      return;
    }
    R.copyText(values.join('\r\n'), values.length === 1 ? `the ${one}` : `${values.length} ${many}`);
  }

  function exportRows(page, rows) {
    directory.exportCsv(page, rows, rows.length === 1 ? displayName(rows[0]) : `${rows.length}-${pages[page].nouns[1]}`);
  }

  function openAttributes(row) {
    location.hash = `#attrs/${encodeURIComponent(parentOf(row.dn))}/${encodeURIComponent(row.dn)}`;
  }

  // --- the commands. needs is a permission, without one anybody who sees the list can do it ---
  const command = (needs, start) => ({ needs, run: start });
  const free = (start) => command('', start);

  const COMMANDS = {
    open: free((page, rows) => R.directoryPanel.open(page, rows[0])),
    openobj: free((page, rows) => directory.openChanged(rows[0])),
    attrs: free((page, rows) => openAttributes(rows[0])),
    copy: free(copy),
    export: free(exportRows),
    'members-view': free((page, groups) => R.members.openView(page, groups, true)),
    'groups-view': free((page, rows) => R.members.openView(page, rows, false)),

    offboard: command('ad.change', (page, users) => R.offboard.open(users.map((user) => user.username))),
    runflow: command('ad.change', (page, users) => R.personRun.runFor(users[0])),
    alertme: command('ad.change', (page, users) => R.alerts.addAboutUser(users[0])),

    enable: command('ad.enable', (page, rows) => turnOnOrOff(page, rows, true)),
    disable: command('ad.enable', (page, rows) => turnOnOrOff(page, rows, false)),
    unlock: command('ad.password', unlock),
    password: command('ad.password', resetPassword),
    expiry: command('ad.change', (page, users) => openExpiration(users)),
    'expiry-clear': command('ad.change', clearExpiration),
    'flag-on': command('ad.change', (page, users, flag) => setFlag(page, users, flag, true)),
    'flag-off': command('ad.change', (page, users, flag) => setFlag(page, users, flag, false)),

    edit: command('ad.change', openEdit),
    rename: command('ad.change', (page, users) => openRename(users[0])),
    move: command('ad.change', openMove),
    delete: command('ad.delete', (page, rows) => askDelete(page, rows.filter((row) => isSent('delete', page, row)))),
  };

  for (const [name, start] of Object.entries(R.directoryGroupCommands)) {
    COMMANDS[name] = command('ad.groups', start);
  }

  // flag-on:smartcard is flag-on with smartcard
  const nameOf = (text) => text.split(':')[0];

  // what your role can do
  function may(text) {
    const needs = /^flag-o(n|ff):mustchange$/.test(text) ? 'ad.password' : COMMANDS[nameOf(text)].needs;
    return !needs || R.has(needs);
  }

  const canChangeAny = () => ['ad.change', 'ad.password', 'ad.enable', 'ad.groups'].some((permission) => R.has(permission));

  // the server says no to these too, so they aren't offered
  function neverSent(page, row) {
    if (page === 'users') {
      return row.service ? SIGN_IN : [];
    }
    if (page === 'computers') {
      return row.controller ? ['enable', 'disable', 'move', 'delete'] : [];
    }
    return row.system || row.protected ? ['delete'] : [];
  }

  const isSent = (text, page, row) => !neverSent(page, row).includes(nameOf(text));
  const canRun = (text, page, row) => may(text) && isSent(text, page, row);

  function runCommand(text, page, rows) {
    const [name, argument] = text.split(':');
    COMMANDS[name].run(page, rows, argument);
  }

  R.directoryCommands = { FLAGS, COPIES, may, canChangeAny, isSent, canRun, run: runCommand };
})();
