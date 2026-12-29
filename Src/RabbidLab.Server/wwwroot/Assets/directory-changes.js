// changing users, groups and computers: the request for each change, and sending one for everything picked
(() => {
  const R = window.RabbidLab;
  const { $, count, sameText, say } = R;
  const { directory } = R;
  const { lists, pages } = directory;
  const { displayName } = R.directoryParts;

  const userPath = (user) => `/api/ad/users/${encodeURIComponent(user.username)}`;
  const computerPath = (computer) => `/api/ad/computers/${encodeURIComponent(computer.name)}`;

  // users go by name, groups and computers mostly by DN
  const requests = {
    user: (user, action, form = {}) => [`${userPath(user)}/${action}`, form],
    flag: (user, flag, on) => requests.user(user, 'flag', { flag, on }),
    enable: (page, row, on) => [`${page === 'users' ? userPath(row) : computerPath(row)}/enable`, { on }],
    members: (group, { add = [], remove = [] }) => ['/api/ad/groups/members', { dn: group.dn, add, remove }],

    groups(page, row, { add = [], remove = [] }) {
      if (page === 'users') {
        return requests.user(row, 'groups', { add, remove });
      }
      return ['/api/ad/object/groups', { dn: row.dn, add, remove }];
    },

    move: (page, row, ou) => (page === 'users' ? requests.user(row, 'move', { ou }) : ['/api/ad/object/move', { dn: row.dn, ou }]),
    edit: (page, row, form) => (page === 'users' ? requests.user(row, 'edit', form) : ['/api/ad/object/edit', { dn: row.dn, ...form }]),

    delete(page, row) {
      if (page === 'groups') {
        return ['/api/ad/groups/delete', { dn: row.dn }];
      }
      return page === 'users' ? requests.user(row, 'delete') : [`${computerPath(row)}/delete`, {}];
    },
  };

  // the one's name, or 3 users
  function who(page, rows) {
    return rows.length === 1 ? displayName(rows[0]) : count(rows.length, ...pages[page].nouns);
  }

  // only the ones it isn't in yet, and never itself
  function notIn(row, groups) {
    const isIn = (group) => (row.groups || []).some((one) => sameText(one.dn, group.dn));
    return groups.filter((group) => !isIn(group) && !sameText(group.dn, row.dn)).map((group) => group.dn);
  }

  // one user is quick to read, anything else needs the whole list
  async function readAgain(page, row) {
    const index = page === 'users' && row ? (lists.users || []).findIndex((user) => sameText(user.username, row.username)) : -1;
    if (index >= 0) {
      const user = await R.get(userPath(row));
      R.forget();
      lists.users = lists.users.with(index, user);
    } else if (page === directory.open.page) {
      await directory.read(page);
    } else {
      delete lists[page];
    }
  }

  function undoAction(ids, host = null) {
    return ids.length ? { label: 'Undo', run: () => R.undo(ids, { host }), changes: ids } : null;
  }

  async function sendAll(rows, doing, request) {
    const result = { answers: [], failed: [], warnings: [], undoable: [] };
    for (const [index, row] of rows.entries()) {
      const name = displayName(row);
      R.busy($('dir-lib'), doing, rows.length > 1 ? `${index + 1} of ${rows.length}: ${name}` : name);
      try {
        const answer = await R.send(...request(row));
        result.answers.push([row, answer]);
        if (answer?.warning) {
          result.warnings.push(answer.warning);
        }
        if (answer?.change?.undo) {
          result.undoable.push(answer.change.id);
        }
      } catch (error) {
        result.failed.push(`${name}: ${error.message}`);
      }
    }
    return result;
  }

  function sayResult(rows, done, { failed, warnings, undoable }) {
    const action = undoAction(undoable, $('dir-lib'));
    if (!failed.length) {
      R.toast(done, warnings[0] || '', { tone: warnings.length ? 'warn' : '', action });
      return;
    }

    const worked = rows.length - failed.length;
    const title = worked ? `Completed for ${worked} of ${rows.length}.` : 'The operation failed.';
    R.toast(title, failed[0], { tone: 'warn', action });
    if (failed.length > 1) {
      say('dir-problem', failed.join(' '));
    }
  }

  // done is what the toast says when it all worked. answers [row, answer] for each one that did
  async function run(page, rows, { doing, done, request, isDelete = false }) {
    if (!rows.length) {
      // nothing to change, so the switch goes back
      R.directoryPanel.draw();
      return [];
    }

    say('dir-problem', '');
    say('dir-note', '');
    const result = await sendAll(rows, doing, request);
    try {
      await readAgain(page, rows.length === 1 && !isDelete ? rows[0] : null);
    } catch (error) {
      say('dir-problem', error.message);
    }
    R.busy($('dir-lib'), '');

    R.directoryMembership.forget();
    directory.draw();
    R.directoryPanel.draw();
    sayResult(rows, done, result);
    return result.answers;
  }

  R.directoryChanges = { requests, run, who, notIn, readAgain, undoAction };
})();
