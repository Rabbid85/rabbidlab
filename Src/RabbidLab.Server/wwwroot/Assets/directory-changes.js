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

  // where the work and what came of it are shown. clear is for an Undo that was cancelled
  const thePage = { host: $('dir-lib'), tell: R.toast, clear: R.toasts.closeWorking };
  let shownIn = thePage;

  // a window that's open over the page shows it itself, nothing gives it back to the page
  function showIn(place = thePage) {
    shownIn = place;
  }

  const tell = (...words) => shownIn.tell(...words);

  function undoAction(ids, place = {}) {
    return ids.length ? { label: 'Undo', run: () => R.undo(ids, place), changes: ids } : null;
  }

  async function sendAll(rows, { doing, request, isInOrder }) {
    const { host } = shownIn;
    const result = { answers: [], failed: [], warnings: [], undoable: [] };
    for (const [index, row] of rows.entries()) {
      const isStuck = result.failed.length + result.warnings.length > 0;
      if (isInOrder && isStuck) {
        break;
      }

      const name = displayName(row);
      R.busy(host, doing, rows.length > 1 ? `${index + 1} of ${rows.length}: ${name}` : name);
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

  function sayResult(rows, done, { answers, failed, warnings, undoable }) {
    const action = undoAction(undoable, shownIn);
    const problems = [...failed, ...warnings];
    if (!problems.length) {
      tell(done, '', { action });
      return;
    }

    let title = 'Some changes failed.';
    if (failed.length) {
      title = answers.length ? `Completed for ${answers.length} of ${rows.length}.` : 'The operation failed.';
    }
    tell(title, problems[0], { tone: 'warn', action });
    if (problems.length > 1) {
      say('dir-problem', problems.join(' '));
    }
  }

  // done is what it says when it all worked. isInOrder stops at the first one that didn't. answers [row, answer] for each one that did
  async function run(page, rows, { doing, done, request, isDelete = false, isInOrder = false }) {
    if (!rows.length) {
      // nothing to change, so the switch goes back
      R.directoryPanel.draw();
      return [];
    }

    say('dir-problem', '');
    say('dir-note', '');
    const { host } = shownIn;
    const result = await sendAll(rows, { doing, request, isInOrder });
    try {
      await readAgain(page, rows.length === 1 && !isDelete ? rows[0] : null);
    } catch (error) {
      say('dir-problem', error.message);
    }
    R.busy(host, '');

    R.directoryMembership.forget();
    directory.draw();
    R.directoryPanel.draw();
    sayResult(rows, done, result);
    return result.answers;
  }

  R.directoryChanges = { requests, run, who, readAgain, undoAction, showIn, tell };
})();
