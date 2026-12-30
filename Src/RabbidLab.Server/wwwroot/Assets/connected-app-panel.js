// Connected apps: one app in the side panel, with who has what, whose accounts those are, and how it syncs
(() => {
  const R = window.RabbidLab;
  const A = R.connectedApps;
  const { esc, svg, send, toast, count, listed, none, panel, qa, badge, upperFirst } = R;

  const NOT_A_PERSON = '-';
  const ACCOUNT_STATES = {
    matched: { text: 'Matched', tone: 'green' },
    none: { text: 'Not matched', tone: 'amber' },
    torn: { text: 'Two accounts', tone: 'red' },
    np: { text: 'Not a person', tone: 'grey' },
  };
  const ACCOUNT_FILTERS = { all: 'All', matched: 'Matched', none: 'Not matched', torn: 'Two accounts', np: 'Not people' };

  let tab = 'access';
  let shownState = 'all';

  const rowsOrNone = (rows, nothing) => (rows.length ? `<div class="dw-list">${rows.join('')}</div>` : none(nothing));
  const oneAccount = (app) => (app.account === 'account' ? 'an account' : `a ${app.account}`);

  // --- Access ---
  function groupRow(app, group) {
    const from = group.rules.length ? `Given to members of ${listed(group.rules)}` : 'Not given by a rule';
    const canGive = A.canManage() && !group.rules.length;
    return `
      <div class="mrow">
        <span class="pic small">${svg('users')}</span>
        <div class="two">
          <b>${esc(group.name)}</b>
          <small>${esc(`${group.type} · ${A.accountCount(app, group.members.length)} · ${from}`)}</small>
        </div>
        ${canGive ? A.smallButton(`data-ap-give="${esc(group.id)}"`, 'link', 'Give by a rule') : ''}
      </div>`;
  }

  function accessTab(app) {
    const row = (group) => groupRow(app, group);
    const given = app.groups.filter((group) => group.rules.length);
    const rest = app.groups.filter((group) => !group.rules.length);
    const waiting = A.data().plan.filter((change) => change.app === app.id).length;
    const difference = `
      <p class="hint ap-diff">
        ${esc(`${count(waiting, 'difference', 'differences')} from the rules in ${app.name}.`)}
        <button type="button" class="dw-link" data-ap-review-app>Review changes</button>
      </p>`;
    const giveButton = A.canManage() ? A.smallButton('data-ap-give=""', 'plus', 'Give access') : '';
    return `
      ${waiting ? difference : ''}
      ${A.sectionWith(
        giveButton,
        `Given by access rules <small>${given.length}</small>`,
        rowsOrNone(given.map(row), `No rule gives a ${app.group} in ${app.name} yet.`),
      )}
      ${R.section(
        `Not given by a rule <small>${rest.length}</small>`,
        rowsOrNone(rest.map(row), `Every ${app.group} is given by a rule.`),
      )}`;
  }

  // --- Accounts ---
  function accountButton(account) {
    if (!A.canManage()) {
      return '';
    }
    if (account.state === 'none') {
      return `<button type="button" class="small" data-ap-match="${esc(account.id)}">Match to…</button>`;
    }
    if (account.state === 'torn') {
      return A.smallButton(`data-ap-use="${esc(account.id)}"`, 'check', 'Use this one');
    }
    if (account.state === 'np' || account.byHand) {
      return `<button type="button" class="dw-link" data-ap-auto="${esc(account.id)}">Match automatically</button>`;
    }
    return '';
  }

  function accountRow(account) {
    const ownName = account.name || account.id;
    const isNamedTwice = account.userName && account.userName !== account.name;
    const details = [
      account.email || account.login || account.id,
      account.active ? '' : 'Disabled in the app',
      account.byHand ? 'Matched by hand' : '',
    ];
    const state = ACCOUNT_STATES[account.state];
    return `
      <div class="mrow${account.active ? '' : ' ap-off'}">
        <span class="pic small">${svg(account.user ? 'user' : 'key')}</span>
        <div class="two">
          <b>${esc(isNamedTwice ? `${account.userName} (${ownName})` : ownName)}</b>
          <small>${esc(details.filter(Boolean).join(' · '))}</small>
        </div>
        ${badge(state.text, state.tone)}${accountButton(account)}
      </div>`;
  }

  function accountsTab(app) {
    const accounts = app.accounts.filter((account) => shownState === 'all' || account.state === shownState);
    const filters = Object.entries(ACCOUNT_FILTERS).map(([state, label]) => {
      const number = state === 'all' ? app.accounts.length : A.accountsIn(app, state);
      return `
        <button type="button" data-ap-show="${state}" aria-pressed="${shownState === state}">${label}<small>${number}</small></button>`;
    });
    const title = `${upperFirst(app.account)}s <small>${accounts.length}</small>`;
    return `
      <div class="seg ap-show" role="group" aria-label="Show">${filters.join('')}</div>
      ${R.section(title, rowsOrNone(accounts.map(accountRow), 'No accounts here.'))}`;
  }

  // --- Provisioning ---
  function matchingHint(app) {
    if (app.match === 'hand') {
      return 'Nothing is matched until you match each account under Accounts.';
    }
    const what = app.match === 'email' ? 'email address' : 'username';
    return `An account whose ${what} is the same as an Active Directory user's is that user's.`
      + ' Two accounts for one user wait until you pick one.';
  }

  function provisioningTab(app) {
    const isLocked = !A.canManage();
    const createState = `${app.create ? ' checked' : ''}${isLocked || !app.canCreate ? ' disabled' : ''}`;
    const createHint = app.create
      ? 'Without one, the person is listed as blocked and gets nothing.'
      : `People without ${oneAccount(app)} are listed as blocked until one is made in the app.`;
    const matching = `
      <div class="ap-set">
        <span>Match accounts to Active Directory users by</span>
        ${A.choiceButtons('data-ap-matchby', 'Match accounts by', A.MATCH_WAYS, app.match, isLocked)}
      </div>
      <p class="hint">${esc(matchingHint(app))}</p>`;
    const accounts = `
      <label class="ap-set">
        <span>Make ${esc(oneAccount(app))} for someone a rule gives access who has none</span>
        <input type="checkbox" class="switch" role="switch" data-ap-create${createState}>
      </label>
      <p class="hint">${esc(createHint)}</p>`;
    const ending = R.facts([
      [`An account left in no ${app.group}s`, `Disabled in ${esc(app.name)}`],
      [`A ${app.group} given by hand in the app`, 'Reported under Review changes. Nothing is taken away until you apply it.'],
    ], 'wide');
    return R.section('Matching', matching) + R.section('Accounts', accounts) + R.section('When access ends', ending);
  }

  // --- Activity ---
  function activityRow(line) {
    const isFailed = line.result === 'failed';
    return `
      <div class="mrow">
        <span class="pic small">${svg(isFailed ? 'alert' : 'check')}</span>
        <div class="two">
          <b class="ap-wrap">${esc(line.text)}</b>
          <small>${esc(`${R.when(line.at)} · ${line.by}`)}</small>
        </div>
        ${isFailed ? badge('Failed', 'red') : ''}
      </div>`;
  }

  const activityTab = (app) => R.section(`Activity <small>${app.log.length}</small>`, rowsOrNone(app.log.map(activityRow), 'Nothing yet.'));

  // --- the panel ---
  const TABS = {
    access: { label: 'Access', html: accessTab, number: (app) => app.groups.length },
    accounts: { label: 'Accounts', html: accountsTab, number: (app) => app.accounts.length },
    provision: { label: 'Provisioning', html: provisioningTab },
    activity: { label: 'Activity', html: activityTab, number: (app) => app.log.length },
  };

  function buttonsHtml(app) {
    if (!A.canManage()) {
      return qa('data-ap-sync disabled', 'refresh', 'Sync now');
    }
    return R.editButton('data-ap-edit')
      + qa('data-ap-sync', 'refresh', 'Sync now')
      + qa('data-ap-pause', app.paused ? 'play' : 'pause', app.paused ? 'Resume sync' : 'Pause sync')
      + qa('data-ap-remove', 'trash', 'Remove');
  }

  function tabsHtml(app) {
    const links = Object.entries(TABS).map(([key, { label, number }]) => {
      const counter = number ? `<small>${number(app)}</small>` : '';
      return `<a role="tab" data-ap-pane="${key}"${tab === key ? ' aria-current="true"' : ''}>${label}${counter}</a>`;
    });
    return `<div class="tabs2 dw-tabs" role="tablist">${links.join('')}</div>`;
  }

  function draw(app) {
    const address = app.settings.url || app.settings.domain || app.settings.folder;
    const scroll = panel.body.scrollTop;
    panel.body.innerHTML = `
      ${R.pictureHead(A.appPicture(app, 'dw-pic'), app.name, [app.kindName, address].filter(Boolean).join(' · '))}
      <div class="dw-bar">${buttonsHtml(app)}</div>
      ${app.problem ? `<p class="hint problem" role="alert">${esc(`The last sync failed: ${app.problem}`)}</p>` : ''}
      ${R.strip([
        ['Status', A.statusBadge(app)],
        ['Last sync', esc(A.lastSyncText(app))],
        ['Accounts matched', A.matchedText(app)],
        ['Matched by', A.MATCH_WAYS[app.match]],
      ])}
      ${tabsHtml(app)}
      <div class="dw-panel">${TABS[tab].html(app)}</div>`;
    panel.body.scrollTop = scroll;
  }

  function open(app, onTab = 'access') {
    tab = onTab;
    shownState = 'all';
    draw(app);
    panel.body.scrollTop = 0;
    panel.open('app', app.id);
  }

  A.openApp = open;

  A.onRead(() => {
    if (!panel.is('app')) {
      return;
    }
    const app = A.findApp(panel.key);
    if (app) {
      draw(app);
    } else {
      panel.close();
    }
  });

  // --- matching accounts ---
  const pick = (app, account, user) => send(`/api/apps/${app.id}/pick`, { account, user });
  const saveSettings = (app, settings) => A.change(() => send(`/api/apps/${app.id}/settings`, settings));

  async function openMatchMenu(button, app, account) {
    const nameOf = (user) => user.name || user.username;
    const choose = (user) => () => A.change(() => pick(app, account, user));
    let users = [];
    try {
      const answer = await R.keep('/api/ad/users', 60000);
      users = answer.users.filter((user) => !user.system && !user.service).sort((a, b) => nameOf(a).localeCompare(nameOf(b)));
    } catch {
      // no AD right now, Not a person still works
    }

    R.picker.menu(button, [
      { label: 'Not a person', icon: 'x', run: choose(NOT_A_PERSON) },
      '-',
      ...users.map((user) => ({ label: user.name ? `${user.name} (${user.username})` : user.username, run: choose(user.username) })),
    ], { key: `ap-match:${account}`, right: true });
  }

  // two accounts claim one user: this one gets them, the other ones are nobody's until somebody matches them
  function useAccount(app, id) {
    const user = app.accounts.find((account) => account.id === id).claims;
    const others = app.accounts.filter((account) => account.id !== id && account.claims && R.sameText(account.claims, user));
    return A.change(async () => {
      for (const other of others) {
        await pick(app, other.id, NOT_A_PERSON);
      }
      await pick(app, id, user);
      toast('Matched.', `The other ${others.length === 1 ? 'account is' : 'accounts are'} marked as not a person.`);
    });
  }

  // --- clicks ---
  // by data attribute, with its value
  const CLICKS = {
    apEdit: (app) => A.openConnect(app),
    apSync: (app) => A.sync([app]),
    apPause: (app) => A.pause([app], !app.paused),
    apRemove: (app) => A.removeApps([app]),
    apReviewApp: (app) => A.openReview((change) => change.app === app.id, app.name),
    apGive: (app, group) => A.openGive({ app: app.id, group }),
    apMatch: (app, account, button) => openMatchMenu(button, app, account),
    apUse: (app, account) => useAccount(app, account),
    apAuto: (app, account) => A.change(() => pick(app, account, null)),
    apPane: (app, value) => {
      tab = value;
      draw(app);
    },
    apShow: (app, value) => {
      shownState = value;
      draw(app);
    },
    apMatchby: (app, value) => {
      if (value !== app.match) {
        saveSettings(app, { match: value });
      }
    },
  };

  panel.el.addEventListener('click', ({ target }) => {
    const app = panel.is('app') && A.findApp(panel.key);
    const button = app && target.closest('button, a');
    const name = button && Object.keys(CLICKS).find((key) => key in button.dataset);
    if (name) {
      CLICKS[name](app, button.dataset[name], button);
    }
  });

  panel.el.addEventListener('change', ({ target }) => {
    if (panel.is('app') && target.matches('[data-ap-create]')) {
      saveSettings(A.findApp(panel.key), { create: target.checked });
    }
  });
})();
