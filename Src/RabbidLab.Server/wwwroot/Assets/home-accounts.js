// Overview: the accounts that are locked out, and the passwords that expire
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const { esc, svg, has, get, count, ell, clock, daysFromToday, shortDate } = R;

  const SIDE_ROWS = 8;
  const FINE = 'No accounts are locked out, and no passwords expire this week.';

  const accounts = O.makeReader({
    ids: ['people'],
    read: () => get('/api/ad/help'),
    every: 60000,
    draw,
  });

  // --- in words ---
  const nameOf = (account) => account.name || account.username;
  const iconOf = (account) => (account.locked ? 'lock' : 'key');
  const isExpired = (account) => R.toMs(account.at) < Date.now();

  function toneOf(account) {
    if (account.locked) {
      return 'bad';
    }
    return isExpired(account) ? 'warn' : '';
  }

  function whatHappened(account) {
    if (account.locked) {
      return 'Locked out';
    }
    return isExpired(account) ? 'Password expired' : 'Password expires soon';
  }

  function detailsOf(account) {
    if (account.locked) {
      return account.wrong ? count(account.wrong, 'wrong password') : '';
    }
    if (isExpired(account)) {
      return 'Cannot sign in until it is changed';
    }
    const days = daysFromToday(account.at);
    return ['Today', 'Tomorrow'][days] || `In ${days} days`;
  }

  function whenWords(account) {
    if (account.locked) {
      return R.since(account.at);
    }
    const days = daysFromToday(account.at);
    if (days === 0) {
      return clock(account.at);
    }
    if (days === -1) {
      return 'Yesterday';
    }
    return days > 0 ? new Date(account.at).toLocaleDateString([], { weekday: 'long' }) : shortDate(account.at);
  }

  function helpButton(account) {
    if (!has('ad.password')) {
      return '';
    }
    const label = account.locked ? 'Unlock' : 'Reset password…';
    return `<button type="button" class="hm-do" data-hm-help="${esc(account.username)}">${label}</button>`;
  }

  // --- drawing them ---
  function whatCell(account) {
    return `
      <span class="hm-kind">
        <i class="${toneOf(account)}">${svg(iconOf(account))}</i>
        ${ell(whatHappened(account))}
      </span>`;
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 130,
      fixed: true,
      get: nameOf,
      cell: (account) => `<b class="ell">${esc(nameOf(account))}</b>`,
    },
    { key: 'what', label: 'What happened', w: 180, on: true, get: whatHappened, cell: whatCell },
    {
      key: 'why',
      label: 'Details',
      w: 220,
      on: true,
      nogroup: true,
      get: detailsOf,
      cell: (account) => ell(detailsOf(account) || '-', 'muted'),
    },
    {
      key: 'when',
      label: 'When',
      w: 110,
      on: true,
      nogroup: true,
      get: (account) => R.toMs(account.at),
      cell: (account) => ell(whenWords(account) || '-', 'muted'),
    },
  ];
  const HELP_COLUMN = {
    key: 'act',
    label: 'What to do',
    w: 130,
    on: true,
    nosort: true,
    nogroup: true,
    get: () => '',
    cell: helpButton,
  };

  const drawList = O.makeList({
    key: 'accounts',
    columns: () => (has('ad.password') ? [...COLUMNS, HELP_COLUMN] : COLUMNS),
    less: ['why', 'when'],
    rows: () => accounts.found,
    empty: FINE,
    row: (account) => ` data-hm-user="${esc(account.username)}" tabindex="0"`,
  });

  function sideLine(account) {
    return O.line({
      tag: 'div',
      icon: iconOf(account),
      tone: toneOf(account),
      name: nameOf(account),
      sub: whatHappened(account),
      end: helpButton(account),
    });
  }

  function draw() {
    const place = O.readyPlace('people', accounts);
    if (!place) {
      return;
    }
    if (place.isWide) {
      drawList(place.element);
      return;
    }
    O.write(place.element, accounts.found.slice(0, SIDE_ROWS).map(sideLine).join('') || O.none(FINE));
  }

  // --- helping one ---
  async function help(username, button) {
    const account = accounts.found.find((other) => other.username === username);
    const path = `/api/ad/users/${encodeURIComponent(username)}`;
    if (!account.locked) {
      const about = 'This also unlocks the account if it is locked out.';
      R.passwords.reset(nameOf(account), `${path}/password`, about, accounts.readNow);
      return;
    }

    R.doing(button, 'Unlocking');
    try {
      await R.send(`${path}/unlock`, {});
      R.toast(`${nameOf(account)}:`, 'unlocked.');
      await accounts.readNow();
    } catch (error) {
      R.oops(error);
    }
    // another domain controller can still have it locked
    R.doing(button);
  }

  function openUser(username) {
    R.panel.backTo('Back to Overview', () => { location.hash = '#overview'; });
    R.adOpenUser(username);
  }

  O.clicks.hmHelp = help;
  O.clicks.hmUser = openUser;

  O.parts.people = {
    title: 'Accounts',
    icon: 'users',
    about: 'Locked out, and passwords that expire',
    group: 'Directory',
    can: () => has('ad.view'),
    open: ['Active Directory', '#ad/users', 'ad.view'],
    draw,
    reader: accounts,
    peek() {
      const toLine = (account) => [toneOf(account), nameOf(account), whatHappened(account)];
      return accounts.found ? O.firstThree(accounts.found, toLine, FINE) : accounts.problem;
    },
  };
})();
