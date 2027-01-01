// the windows that change users, groups and computers: expiration, properties, rename, move and delete
(() => {
  const R = window.RabbidLab;
  const { $, count, day, sameText, say } = R;
  const { directory } = R;
  const { lists, parentOf, whereOf } = directory;
  const { requests, run, who } = R.directoryChanges;
  const { displayName, picture } = R.directoryParts;

  // --- account expiration, the last day it works ---
  let expiring = [];

  function openExpiration(users) {
    expiring = users;
    const expires = users.length === 1 ? users[0].accountExpires : null;
    $('exp-title').textContent = expires ? 'Change account expiration' : 'Set account expiration';
    $('exp-lead').textContent = `For ${who('users', users)}.`;
    // AD keeps the midnight after it
    const value = expires ? R.ymd(new Date(new Date(expires) - 1)) : '';
    $('exp-day').innerHTML = R.dateBox({ attributes: 'id="exp-date"', value, label: 'End of' });
    say('exp-problem', '');
    $('exp-dialog').showModal();
    $('exp-day').querySelector('button').focus();
  }

  function saveExpiration() {
    const date = $('exp-date').value;
    if (!date) {
      say('exp-problem', 'Select the last day the account can be used.');
      return;
    }

    $('exp-dialog').close();
    const verb = expiring.length === 1 ? 'expires' : 'expire';
    run('users', expiring, {
      doing: 'Setting account expiration',
      done: `${who('users', expiring)} ${verb} at the end of ${day(`${date}T12:00`)}.`,
      request: (user) => requests.user(user, 'expiry', { date }),
    });
  }

  $('exp-cancel').addEventListener('click', () => $('exp-dialog').close());
  $('exp-save').addEventListener('click', saveExpiration);

  // --- properties. box is the input, field is on the row, sent is the name the server wants ---
  const FIELDS = [
    { box: 'first', field: 'first', sent: 'first', on: ['users'] },
    { box: 'last', field: 'last', sent: 'last', on: ['users'] },
    { box: 'display', field: 'name', sent: 'display', on: ['users'] },
    { box: 'description', field: 'description', sent: 'description', on: ['users', 'groups', 'computers'] },
    { box: 'jobtitle', field: 'title', sent: 'title', on: ['users'] },
    { box: 'department', field: 'department', sent: 'department', on: ['users'] },
    { box: 'company', field: 'company', sent: 'company', on: ['users'] },
    { box: 'office', field: 'office', sent: 'office', on: ['users'] },
    { box: 'email', field: 'email', sent: 'email', on: ['users', 'groups'] },
    { box: 'phone', field: 'phone', sent: 'phone', on: ['users'] },
    { box: 'notes', field: 'notes', sent: 'notes', on: ['groups'] },
    { box: 'location', field: 'location', sent: 'location', on: ['computers'] },
  ];

  let editing = { page: 'users', rows: [], manager: undefined }; // manager: undefined leaves it, '' clears it, else a DN

  function editLead(page, rows) {
    if (rows.length > 1) {
      return 'Only the fields you fill in are changed. Blank fields are left unchanged.';
    }
    const where = whereOf(rows[0]);
    return page === 'users' ? `${rows[0].username}, in ${where}.` : `In ${where}.`;
  }

  function openEdit(page, rows) {
    editing = { page, rows, manager: undefined };
    const only = rows.length === 1 ? rows[0] : null;
    $('ued-title').textContent = `Edit ${who(page, rows)}`;
    $('ued-lead').textContent = editLead(page, rows);

    for (const { box, field, on } of FIELDS) {
      const input = $(`ued-${box}`);
      const isForOne = Boolean(input.closest('[data-one]'));
      input.closest('div').hidden = !on.includes(page) || (!only && isForOne);
      input.value = only?.[field] || '';
      input.placeholder = only ? '' : 'Leave unchanged';
    }

    $('ued-boss-row').hidden = page !== 'users';
    $('ued-manager').value = only?.manager || '';
    $('ued-manager').placeholder = only ? 'Search users' : 'Leave unchanged';
    say('ued-problem', '');
    $('ued-dialog').showModal();
    $('ued-fields').querySelector('div:not([hidden]) input').focus();
  }

  function changedFields() {
    const only = editing.rows.length === 1 ? editing.rows[0] : null;
    const form = {};
    for (const { box, field, sent } of FIELDS) {
      const input = $(`ued-${box}`);
      const value = input.value.trim();
      const isChanged = only ? value !== (only[field] || '') : value !== '';
      if (!input.closest('div').hidden && isChanged) {
        form[sent] = value;
      }
    }
    if (editing.manager !== undefined) {
      form.manager = editing.manager;
    }
    return form;
  }

  function saveEdit() {
    const { page, rows } = editing;
    const form = changedFields();
    $('ued-dialog').close();
    if (!Object.keys(form).length) {
      return;
    }
    run(page, rows, {
      doing: 'Saving',
      done: `Saved changes to ${who(page, rows)}.`,
      request: (row) => requests.edit(page, row, form),
    });
  }

  function findManagers(text) {
    const wanted = text.toLowerCase();
    const isMatch = (user) => [user.name, user.username].some((name) => String(name || '').toLowerCase().includes(wanted));
    return (lists.users || []).filter((user) => !user.system && !editing.rows.includes(user) && isMatch(user)).slice(0, 30);
  }

  R.dropdown($('ued-boss'), {
    none: 'No matching users.',
    find: findManagers,
    draw(user, index) {
      const name = displayName(user);
      return R.option(` data-pick="${index}"`, picture('user', name), name, user.title || user.username);
    },
    pick(user) {
      editing.manager = user.dn;
      $('ued-manager').value = displayName(user);
    },
  });
  $('ued-manager-x').addEventListener('click', () => {
    editing.manager = '';
    $('ued-manager').value = '';
  });
  $('ued-cancel').addEventListener('click', () => $('ued-dialog').close());
  $('ued-save').addEventListener('click', saveEdit);

  // --- rename, the display name goes with it ---
  let renaming = null;

  function openRename(user) {
    renaming = user;
    $('ren-lead').textContent = `${user.username}, in ${whereOf(user)}.`;
    $('ren-name').value = displayName(user);
    say('ren-problem', '');
    $('ren-dialog').showModal();
    $('ren-name').select();
  }

  function saveName() {
    const name = $('ren-name').value.trim();
    if (!name) {
      say('ren-problem', 'Enter the new name.');
      return;
    }

    $('ren-dialog').close();
    run('users', [renaming], {
      doing: 'Renaming',
      done: `Renamed ${displayName(renaming)} to ${name}.`,
      request: (user) => requests.user(user, 'rename', { name }),
    });
  }

  $('ren-cancel').addEventListener('click', () => $('ren-dialog').close());
  $('ren-save').addEventListener('click', saveName);
  $('ren-name').addEventListener('keydown', ({ key }) => {
    if (key === 'Enter') {
      saveName();
    }
  });

  // --- move to another OU ---
  function move(page, picked, ou) {
    const rows = picked.filter((row) => !sameText(parentOf(row.dn), ou));
    run(page, rows, {
      doing: 'Moving',
      done: `Moved ${who(page, rows)} to ${directory.placePath(ou)}.`,
      request: (row) => requests.move(page, row, ou),
    });
  }

  async function openMove(page, rows) {
    let places = [];
    try {
      places = await directory.readPlaces();
    } catch (error) {
      R.oops(error);
      return;
    }

    // opens on the OU they're all in, or where new users go
    const parent = parentOf(rows[0].dn);
    const isSamePlace = rows.every((row) => sameText(parentOf(row.dn), parent));
    R.placePicker.openOne({
      title: `Move ${who(page, rows)}`,
      lead: `Select the OU ${rows.length === 1 ? 'it moves' : 'they move'} to.`,
      places,
      at: isSamePlace ? parent : directory.info.state.newUsers,
      notHere: isSamePlace ? parent : '',
      canMake: R.has('ad.create'),
      contentsOf: directory.contentsOf,
      button: (name) => (name ? `Move to ${name}` : 'Move'),
      pick: ({ dn }) => move(page, rows, dn),
    });
  }

  // --- delete ---
  function deleteWords(page, rows) {
    const { domain } = directory.info.state;
    const isOne = rows.length === 1;
    const them = isOne ? 'it' : 'them';
    if (page === 'groups') {
      const groups = isOne ? 'The group is' : 'The groups are';
      return `${groups} permanently deleted from ${domain}. The members are not deleted, only removed from ${them}.`;
    }
    if (page === 'computers') {
      const accounts = isOne ? 'The computer account is' : 'The computer accounts are';
      const joined = isOne ? 'it is' : 'they are';
      return `${accounts} deleted from ${domain}. Users cannot sign in to ${them} with domain accounts until ${joined} joined `
        + 'to the domain again. Disabling can be undone. Deleting cannot.';
    }
    const users = isOne ? `${rows[0].username} is` : count(rows.length, 'account is', 'accounts are');
    return `${users} permanently deleted from ${domain}, along with any objects in ${them}. Disabling can be undone. Deleting cannot.`;
  }

  function askDelete(page, rows) {
    const name = who(page, rows);
    R.sure(`Delete ${name}?`, deleteWords(page, rows), `Delete ${name}`, () => run(page, rows, {
      doing: 'Deleting',
      done: `${name} deleted.`,
      request: (row) => requests.delete(page, row),
      isDelete: true,
    }));
  }

  R.directoryEdit = { openExpiration, openEdit, openRename, openMove, askDelete };
})();
