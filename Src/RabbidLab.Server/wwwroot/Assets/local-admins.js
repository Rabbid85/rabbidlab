// Devices, Local admins: who is an administrator, across every computer
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const A = D.accounts;
  const { $, esc, svg, has, panel, toast, sure, send, chip, section, none, day, many, listed, toMs, ell, muted, closeX } = R;

  const TABLES = { members: 'dv-admins', people: 'dv-adminp' };
  const MOST_NAMED = 6;

  let view = 'members'; // the group as Windows has it, or everyone it comes down to
  const rows = () => (view === 'people' ? A.people() : A.members());
  const list = () => lists[view];

  // --- the lists ---
  function stateText(enabled) {
    if (enabled === null) {
      return '';
    }
    return enabled ? 'Enabled' : 'Disabled';
  }

  function stateCell(row) {
    if (row.enabled === null) {
      return muted('-');
    }
    return `<span class="state ${row.enabled ? 'online' : 'offline'}">${stateText(row.enabled)}</span>`;
  }

  function signInCell(row) {
    if (row.kind !== 'local') {
      return muted('-');
    }
    return muted(row.account?.lastSignIn ? day(row.account.lastSignIn) : 'Never');
  }

  function membershipText(row) {
    if (row.unread) {
      return 'Members not available';
    }
    const isDirect = row.on.some((place) => place.direct);
    const isThroughGroup = row.on.some((place) => place.via.length);
    if (isDirect && isThroughGroup) {
      return 'Direct and through groups';
    }
    return isDirect ? 'Direct' : 'Through groups';
  }

  function nameHtml(row) {
    return `<div class="who">${A.picture(row.kind, '')}<b class="ell">${esc(row.shown)}</b></div>`;
  }

  const TYPE = { key: 'type', label: 'Type', w: 140, on: true, get: (row) => row.type };
  const ON = {
    key: 'on',
    label: 'Administrator of',
    w: 140,
    on: true,
    get: (row) => row.on.length,
    text: (row) => many(row.on.length),
    cell: (row) => many(row.on.length),
  };
  const STATE = { key: 'state', label: 'State', w: 90, on: true, get: (row) => stateText(row.enabled), cell: stateCell };

  const COLUMNS = {
    members: [
      { key: 'member', label: 'Member', w: 250, fixed: true, get: (row) => row.name, cell: nameHtml },
      TYPE,
      ON,
      STATE,
      {
        key: 'last',
        label: 'Last sign-in',
        w: 130,
        on: true,
        get: (row) => toMs(row.account?.lastSignIn),
        text: (row) => row.account?.lastSignIn || '',
        cell: signInCell,
      },
      { key: 'sid', label: 'SID', w: 300, get: (row) => row.sid || '', cell: (row) => ell(row.sid || '', 'mono muted') },
    ],
    people: [
      { key: 'person', label: 'Name', w: 180, fixed: true, get: (row) => row.shown, cell: nameHtml },
      { key: 'account', label: 'Account', w: 210, on: true, get: (row) => row.name, cell: (row) => ell(row.name, 'mono') },
      { ...TYPE, w: 120 },
      ON,
      { key: 'how', label: 'Membership', w: 180, on: true, get: membershipText },
      STATE,
    ],
  };

  const FIELDS = [
    { key: 'name', label: 'Name', type: 'text', get: (row) => row.name },
    { key: 'type', label: 'Type', type: 'choice', get: (row) => row.type },
    { key: 'state', label: 'State', type: 'choice', get: (row) => stateText(row.enabled) },
    { key: 'on', label: 'Administrator of (computers)', type: 'number', get: (row) => row.on.length },
  ];

  const canTick = () => has('windows.change') || has('windows.delete');

  function makeGrid(name, key, sortBy) {
    let made = null;
    return () => {
      made ||= R.grid({
        el: $(TABLES[name]),
        key,
        sort: { key: sortBy, dir: 1 },
        lead: () => (canTick() ? R.grid.tickColumn('admTick') : null),
        picked: () => lists[name].rows().length,
        cols: COLUMNS[name],
        row: (row) => ` data-row="admin:${esc(row.id)}"`,
        empty: emptyText,
        loading: () => !A.isRead() && !D.failed(),
        redraw: () => D.draw(),
      });
      return made;
    };
  }

  function makeList(name, grid) {
    return R.tickedList({
      table: $(TABLES[name]),
      attr: 'admTick',
      grid,
      rows: name === 'people' ? A.people : A.members,
      file: 'local-admins-ticked',
      changed: () => D.drawPicked(),
      open: (key) => {
        if (panel.shows('devices', key)) {
          panel.close();
        } else {
          openRow(key.slice('admin:'.length));
        }
      },
    });
  }

  const grids = {
    members: makeGrid('members', 'admins', 'member'),
    people: makeGrid('people', 'admin-people', 'person'),
  };
  const lists = {
    members: makeList('members', grids.members),
    people: makeList('people', grids.people),
  };

  function emptyText() {
    if (!A.isRead()) {
      return 'Could not load the list.';
    }
    if (!A.computers().length) {
      return 'No computers yet.';
    }
    return `No computers have reported their Administrators group yet. Clients ${A.FIRST_CLIENT} and later report it within 30 minutes.`;
  }

  function viewLink(name, label, count) {
    return `
      <a href="#seats/admins" data-adm-view="${name}"${view === name ? ' aria-current="page"' : ''}>
        <span class="nm">${label}</span>
        <small>${A.isRead() ? count : ''}</small>
      </a>`;
  }

  const countText = () => (A.isRead() ? A.members().length : '');

  D.lists.admins = ['Local admins', 'shield', 'Members of the Administrators group on each computer.'];
  D.more.admins = {
    under: 'computers', // it's a tab there
    tabs: (tab) => tab('#seats/admins', D.at() === 'admins', 'shield', 'Local admins', countText()),
    views: () => viewLink('members', 'Members', A.members().length) + viewLink('people', 'Effective members', A.people().length),
    tables: Object.values(TABLES),
    get table() {
      return TABLES[view];
    },
    grid: () => grids[view](),
    rows,
    count: countText,
    can: () => has('windows.view'),
    load: A.load,
    every: 30000, // the server's own group is read from Windows each time
    noun: 'administrators',
    fields: () => [['Administrator', FIELDS]],
    empty: emptyText,
    acts: {
      can: canTick,
      count: () => list().rows().length,
      open: openActions,
    },
  };

  D.onDraw('admins', () => list().draw());

  $('dv-views').addEventListener('click', (event) => {
    const link = event.target.closest('[data-adm-view]');
    if (!link) {
      return;
    }

    event.preventDefault();
    if (view !== link.dataset.admView) {
      list().picked.clear();
      if (panel.is('devices')) {
        panel.close();
      }
      view = link.dataset.admView;
      D.draw();
    }
  });

  // --- several at once ---
  // only what was added to the computer itself, the rest is up to the group in AD
  function removable(ticked) {
    return ticked.flatMap((row) => row.on
      .filter((place) => place.direct && place.sid && A.canChange(place.computer.id))
      .map(({ computer, sid }) => ({ computer, sid, name: row.name })));
  }

  function deletable(ticked) {
    return ticked
      .filter((row) => row.account && !row.account.builtIn && A.canDelete(row.on[0].computer.id))
      .map((row) => ({ computer: row.on[0].computer, name: row.name }));
  }

  function firstOf(names) {
    const more = names.length - MOST_NAMED;
    if (more <= 0) {
      return listed(names);
    }
    return `${names.slice(0, MOST_NAMED).join(', ')} and ${more} more`;
  }

  function openActions(button) {
    const ticked = list().rows();
    const memberships = removable(ticked);
    const accounts = deletable(ticked);
    const usable = new Set([...memberships, ...accounts].map(({ name }) => name)).size;
    const left = ticked.length - usable;

    list().openActions(button, {
      first: memberships.length
        ? [{ act: 'remove', label: 'Remove from Administrators…', hint: String(memberships.length) }]
        : [],
      last: accounts.length
        ? [{ act: 'delete', label: 'Delete local accounts…', hint: String(accounts.length), danger: true }]
        : [],
      note: usable && left
        ? `${left} of ${ticked.length} selected cannot be changed: built-in accounts or computers still loading.`
        : '',
      pick: (act) => {
        if (act === 'remove') {
          askRemove(memberships);
        } else {
          askDelete(accounts);
        }
      },
    });
  }

  async function sendToEach(targets, sendOne, done) {
    const computers = new Set(targets.map(({ computer }) => computer.id)).size;
    R.busy($('dv-lib'), `Contacting ${computers === 1 ? targets[0].computer.computer : many(computers)}`);
    const result = await R.sendEach(targets, sendOne);
    R.busy($('dv-lib'), '');

    // they closed Confirm it's you
    if (!result.done && !result.problem) {
      return;
    }

    const failed = targets.length - result.done;
    if (failed) {
      const why = 'Computers that did not respond may be offline. The other changes were applied.';
      toast(`${failed} of ${targets.length} changes failed.`, why, { tone: 'warn' });
    } else {
      toast(done);
    }

    targets.forEach(({ computer }) => A.forget(computer.id));
    list().picked.clear();
    await A.reload();
  }

  function askRemove(memberships) {
    const [first] = memberships;
    const isOne = memberships.length === 1;
    const what = `${memberships.length} memberships`;
    const where = firstOf(memberships.map(({ name, computer }) => `${name} on ${computer.computer}`));

    sure(
      `Remove ${isOne ? first.name : what} from Administrators?`,
      `${where}. Members of domain groups stay administrators wherever those groups are added.`,
      'Remove',
      () => sendToEach(
        memberships,
        ({ computer, sid }) => send(A.pathOf(computer.id, 'admins'), { remove: [sid] }),
        `Removed from Administrators: ${isOne ? where : what}.`,
      ),
    );
  }

  function askDelete(accounts) {
    const what = accounts.length === 1 ? accounts[0].name : `${accounts.length} local accounts`;

    sure(
      `Delete ${what}?`,
      `${firstOf(accounts.map(({ name }) => name))}. This cannot be undone. Profile folders and their files are kept.`,
      'Delete',
      () => sendToEach(
        accounts,
        ({ computer, name }) => send(A.pathOf(computer.id, `accounts/${encodeURIComponent(A.shortName(name))}/delete`), {}),
        `Deleted ${what}.`,
      ),
    );
  }

  // --- the panel ---
  function accountHtml(account) {
    const state = account.enabled ? chip('Enabled', 'ok') : A.disabledChip();
    return `
      <div class="dw-status acc-status">${state}${account.neverExpires ? chip('Password never expires', 'muted') : ''}</div>`
      + section('Account', `
        <div class="dw-facts">
          ${A.factHtml('Last sign-in', account.lastSignIn ? day(account.lastSignIn) : 'Never')}
          ${A.factHtml('Description', account.description)}
        </div>`);
  }

  function groupMembersHtml(row) {
    const group = A.groupOf(row.sid);
    if (!group) {
      const why = A.readsDomain()
        ? 'This group is not in this domain, so its members are not available.'
        : 'Active Directory cannot be read from this server, so the members are not available.';
      return section('Members', none(why));
    }

    const users = group.people.map((user) => A.userHtml(user, A.domainOf(row.name))).join('');
    return section(`Members <small>${group.people.length}</small>`, users ? `<div class="dw-list">${users}</div>` : none('No members.'));
  }

  function placeText(row, place) {
    if (view === 'people') {
      return row.unread ? 'Members not available' : A.howText(place);
    }
    return row.kind === 'local' ? 'Local account' : 'Member of Administrators';
  }

  function placeHtml(row, place) {
    const { computer, sid } = place;
    const canRemove = sid && A.canChange(computer.id);
    const label = `Remove ${row.name} from Administrators on ${computer.computer}`;

    return `
      <div class="mrow acc-row" data-adm-pc="${esc(computer.id)}">
        <span class="pic small">${svg(computer.server ? 'server' : 'monitor')}</span>
        <div class="two">
          <b>${esc(computer.computer)}</b>
          <small>${esc(placeText(row, place))}</small>
        </div>
        ${canRemove ? A.iconButton(`data-adm-out="${esc(computer.id)}"`, 'x', 'Remove', label) : svg('right', 'acc-go')}
      </div>`;
  }

  function openRow(id) {
    const row = rows().find((one) => one.id === id);
    if (!row) {
      panel.close();
      return;
    }

    const isPeople = view === 'people';
    const directoryLink = `
      <div class="dw-bar">
        <a class="dw-qa" href="#ad/users">${svg('users')}<span>Open Active Directory</span></a>
      </div>`;

    panel.body.innerHTML = `
      <div class="dw-head">
        ${A.picture(row.kind, 'dw-pic')}
        <div class="dw-name">
          <h2 id="dw-title">${esc(row.shown)}</h2>
          <p>${esc(isPeople ? row.name : row.type)}</p>
        </div>
        ${closeX}
      </div>`
      + (isPeople && row.kind === 'user' && has('ad.view') ? directoryLink : '')
      + (!isPeople && row.account ? accountHtml(row.account) : '')
      + (!isPeople && row.kind === 'group' ? groupMembersHtml(row) : '')
      + section(
        `Administrator of <small>${row.on.length}</small>`,
        `<div class="dw-list">${row.on.map((place) => placeHtml(row, place)).join('')}</div>`,
      );
    panel.open('devices', `admin:${id}`);
    D.mark();
  }

  function askRemoveHere(row, place) {
    const { computer, sid } = place;
    const title = `Remove ${row.name} from Administrators?`;
    sure(title, `${row.name} will no longer be an administrator of ${computer.computer}.`, 'Remove', async () => {
      const done = `${row.name} removed from Administrators on ${computer.computer}.`;
      await A.change(computer, 'admins', { remove: [sid] }, done);
      A.forget(computer.id);
      await A.reload();
      if (panel.shows('devices', `admin:${row.id}`)) {
        openRow(row.id);
      }
    });
  }

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-adm-out], [data-adm-pc]');
    if (!button) {
      return;
    }

    if ('admPc' in button.dataset) {
      A.showAs(view);
      D.open(button.dataset.admPc, 'accounts');
      return;
    }

    const row = rows().find(({ id }) => panel.shows('devices', `admin:${id}`));
    const place = row?.on.find(({ computer }) => computer.id === button.dataset.admOut);
    if (place) {
      askRemoveHere(row, place);
    }
  });

  // --- Overview ---
  R.homePart('admins', {
    group: 'Devices',
    page: 'Devices',
    title: 'Local admins',
    icon: 'crown',
    about: 'Who is an administrator, and on how many computers',
    can: () => has('windows.view') && has('seats.view'),
    open: ['Local admins', '#seats/admins'],
    cols: ['Member', 'Administrator of', 'Type', 'State'],
    none: 'No computer has reported its administrators yet.',
    every: 300000,
    read: async () => {
      await A.load();
      return A.members().map((row) => ({
        id: row.id,
        name: row.name,
        type: row.type,
        on: row.on.length,
        state: stateText(row.enabled),
      }));
    },
    rows: (admins) => admins
      .toSorted((a, b) => b.on - a.on || a.name.localeCompare(b.name))
      .map((row) => ({ id: row.id, name: row.name, v: [{ text: many(row.on), n: row.on }, row.type, row.state] })),
    go: (id) => R.after('#seats/admins', () => D.at() === 'admins' && A.isRead(), () => {
      view = 'members';
      D.draw();
      openRow(id);
    }),
  });
})();
