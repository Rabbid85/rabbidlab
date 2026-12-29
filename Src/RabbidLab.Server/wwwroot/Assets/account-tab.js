// Devices, the Accounts tab on a computer: its own accounts, and who is in Administrators
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const A = D.accounts;
  const { esc, svg, has, panel, sure, get, chip, section, qa, none, day, count, muted, sameText, below } = R;

  const ADMINISTRATORS_SID = 'S-1-5-32-544';

  // --- what each computer answered ---
  const answers = {};
  const reading = new Set();
  let computerId = null;
  let opened = null; // an account opened in the tab: { kind, name }
  let view = 'members';
  let showsBuiltIn = false;
  let isAdding = false;
  const unfolded = new Set(); // domain groups, by sid

  const redraw = () => D.panelAgain();
  const findComputer = (id) => D.rows().find((computer) => computer.id === id);

  async function read(id) {
    answers[id] = { ...answers[id], isLoading: true, problem: '' };
    try {
      const { accounts, groups, admins } = await get(A.pathOf(id, 'accounts'));
      answers[id] = { accounts, groups, admins };
    } catch (error) {
      answers[id] = { ...answers[id], isLoading: false, problem: error.message };
    }

    if (panel.shows('seats', id)) {
      redraw();
    }
  }

  async function change(computer, path, values, done) {
    await A.change(computer, path, values, done);
    await read(computer.id);
    await A.reload();
  }

  // Windows in another language has another name for it
  function administratorsName(answer) {
    return answer.groups.find((group) => group.sid === ADMINISTRATORS_SID)?.name || 'Administrators';
  }

  function isAdministrator(account, answer) {
    if (!answer.admins) {
      return (account.groups || []).includes(administratorsName(answer));
    }
    return answer.admins.some((member) => member.kind === 'local' && sameText(A.shortName(member.name), account.name));
  }

  // --- local accounts ---
  const adminChip = () => chip('Administrator', 'ember', 'shield');
  const lockedChip = () => chip('Locked out', 'amber', 'lock');

  function accountHtml(computer, answer, account) {
    const canDelete = !account.builtIn && A.canDelete(computer.id);
    const about = A.lastSignIn(account.lastSignIn) + (account.neverExpires ? ' · Password never expires' : '');
    const chips = [
      isAdministrator(account, answer) && adminChip(),
      !account.enabled && A.disabledChip(),
      account.locked && lockedChip(),
    ].filter(Boolean);

    return `
      <div class="mrow acc-row" data-acc-open="local:${esc(account.name)}">
        ${A.picture('local')}
        <div class="two">
          <b>${esc(account.name)}</b>
          <small>${esc(about)}</small>
        </div>
        <span class="acc-chips">${chips.join('')}</span>
        ${canDelete ? A.iconButton(`data-acc-delete="${esc(account.name)}"`, 'trash', 'Delete', `Delete ${account.name}`) : ''}
      </div>`;
  }

  function builtInButton(accounts) {
    const builtIn = accounts.filter((account) => account.builtIn).length;
    if (!builtIn) {
      return '';
    }
    const label = showsBuiltIn ? 'Hide built-in accounts' : `Show ${count(builtIn, 'built-in account')}`;
    return `<button type="button" class="linkish acc-more" data-acc-builtin>${label}</button>`;
  }

  function accountsHtml(computer, answer) {
    const accounts = answer.accounts.filter((account) => showsBuiltIn || !account.builtIn);
    const list = accounts.length
      ? `<div class="dw-list">${accounts.map((account) => accountHtml(computer, answer, account)).join('')}</div>`
      : none('No accounts other than the built-in accounts.');
    const newButton = `<button type="button" class="small" data-acc-new>${svg('plus')}New account</button>`;

    return section(
      `Local accounts <small>${accounts.length}</small>`,
      list + builtInButton(answer.accounts),
      A.canCreate(computer.id) ? newButton : '',
    );
  }

  // --- Administrators ---
  function memberHtml(member, locals) {
    const account = A.localAccount(member, locals);
    const group = member.kind === 'group' ? A.groupOf(member.sid) : null;
    const isOpen = group && unfolded.has(member.sid);

    let about = A.typeOf(member, locals);
    if (group) {
      about += ` · ${group.people.length}${group.more ? '+' : ''} ${group.people.length === 1 ? 'member' : 'members'}`;
    }

    let opens = '';
    if (member.kind === 'local') {
      opens = `data-acc-open="local:${esc(A.shortName(member.name))}"`;
    } else if (member.kind === 'user') {
      opens = `data-acc-open="user:${esc(member.name)}"`;
    } else if (group) {
      opens = `data-acc-fold="${esc(member.sid)}"`;
    }

    const domain = A.domainOf(member.name);
    const userRow = (user) => {
      const name = `${domain}\\${user.account}`;
      return A.userHtml(user, domain, `class="mrow acc-row acc-sub" data-acc-open="user:${esc(name)}"`);
    };
    const canRemove = has('windows.change') && member.sid;
    const label = `Remove ${member.name} from Administrators`;

    return `
      <div class="mrow${opens ? ' acc-row' : ''}" ${opens}>
        ${A.picture(member.kind)}
        <div class="two">
          <b>${esc(member.name)}</b>
          <small>${esc(about)}</small>
        </div>
        <span class="acc-chips">${account && !account.enabled ? A.disabledChip() : ''}</span>
        <span class="acc-chev${isOpen ? ' up' : ''}">${group ? svg('chevron-down') : ''}</span>
        ${canRemove ? A.iconButton(`data-acc-remove="${esc(member.sid)}"`, 'x', 'Remove', label) : ''}
      </div>
      ${isOpen ? group.people.map(userRow).join('') : ''}`;
  }

  function personHtml(person) {
    let opens = '';
    if (person.kind === 'local') {
      opens = `data-acc-open="local:${esc(A.shortName(person.name))}"`;
    } else if (person.kind === 'user') {
      opens = `data-acc-open="user:${esc(person.name)}"`;
    }

    return `
      <div class="mrow${opens ? ' acc-row' : ''}" ${opens}>
        ${A.picture(person.kind)}
        <div class="two">
          <b>${esc(person.shown)}</b>
          <small>${esc(`${person.name} · ${person.unread ? 'Members not available' : A.howText(person)}`)}</small>
        </div>
        <span class="acc-chips">${person.enabled === false ? A.disabledChip() : ''}</span>
      </div>`;
  }

  function adminsAbout(computer, admins) {
    if (view === 'members') {
      const hasGroup = admins.some((member) => A.groupOf(member.sid));
      const tip = hasGroup ? ' Click a domain group to see its members.' : '';
      return `Members of this group are administrators of ${computer.computer}.${tip}`;
    }
    const unread = A.readsDomain()
      ? ''
      : ' Active Directory cannot be read from this server, so domain group members are not listed.';
    return `Every account with administrator rights on ${computer.computer}, including members of domain groups.${unread}`;
  }

  function adminsButtons(canAdd) {
    const addButton = `
      <button type="button" class="small" data-acc-add aria-pressed="${isAdding}">
        ${svg(isAdding ? 'x' : 'plus')}${isAdding ? 'Done' : 'Add'}
      </button>`;
    return `
      <div class="acc-right">
        <div class="seg">
          <button type="button" data-acc-view="members" aria-pressed="${view === 'members'}">Members</button>
          <button type="button" data-acc-view="people" aria-pressed="${view === 'people'}">Effective</button>
        </div>
        ${canAdd ? addButton : ''}
      </div>`;
  }

  const ADD_BOX = `
    <div class="adder acc-add">
      <label class="find">
        <svg><use href="#i-search"/></svg>
        <input type="search" id="acc-add-find" data-find placeholder="Local account or DOMAIN\\name" aria-label="Account to add"
          autocomplete="off" spellcheck="false">
      </label>
      <div class="drop" data-drop hidden></div>
    </div>`;

  // note says it's an older list, so nothing can be changed in it
  function adminsHtml(computer, admins, locals, note = '') {
    if (!admins) {
      const isOld = !computer.server && below(computer.version, A.FIRST_CLIENT);
      return section('Administrators', none(isOld
        ? `Requires client ${A.FIRST_CLIENT} or later. The client updates automatically within a few minutes.`
        : 'Windows did not return the group members.'));
    }

    const canAdd = A.canChange(computer.id) && !note;
    const rows = view === 'members'
      ? admins.map((member) => memberHtml(member, locals))
      : A.peopleOf(admins, locals).map(personHtml);

    return section(
      `Administrators <small>${rows.length}</small>`,
      `<p class="dw-how acc-lead">${esc(note || adminsAbout(computer, admins))}</p>
      ${isAdding && canAdd ? ADD_BOX : ''}
      <div class="dw-list">${rows.join('') || none('No members.')}</div>`,
      adminsButtons(canAdd),
    );
  }

  // --- one account, opened in the tab ---
  function headHtml(kind, name, about) {
    return `
      ${R.backLink('all accounts', 'data-acc-back')}
      <div class="acc-head">
        ${A.picture(kind, 'dw-pic')}
        <div>
          <h3>${esc(name)}</h3>
          <p>${esc(about)}</p>
        </div>
      </div>`;
  }

  function localButtons(computer, account) {
    const canChange = A.canChange(computer.id);
    const buttons = [
      canChange && qa('data-acc-password', 'key', 'Set password'),
      canChange && qa('data-acc-power', account.enabled ? 'user-off' : 'user-check', account.enabled ? 'Disable' : 'Enable'),
      !account.builtIn && A.canDelete(computer.id) && qa(`data-acc-delete="${esc(account.name)}"`, 'trash', 'Delete'),
    ].filter(Boolean);
    return buttons.length ? `<div class="dw-bar acc-bar">${buttons.join('')}</div>` : '';
  }

  function groupHtml(name, canChange) {
    return `
      <div class="mrow">
        <span class="pic small">${svg('users')}</span>
        <div class="two"><b>${esc(name)}</b></div>
        ${canChange ? A.iconButton(`data-acc-ungroup="${esc(name)}"`, 'x', 'Remove', `Remove from ${name}`) : ''}
      </div>`;
  }

  function groupsHtml(computer, answer, account) {
    const groups = account.groups || [];
    const others = answer.groups.map(({ name }) => name).filter((name) => !groups.includes(name));
    const canChange = A.canChange(computer.id);
    const list = groups.length
      ? `<div class="dw-list">${groups.map((name) => groupHtml(name, canChange)).join('')}</div>`
      : none('Not a member of any groups.');
    const picker = `
      <select class="gpick" data-acc-group aria-label="Add to a group">
        <option value="">Add to…</option>
        ${others.map((name) => `<option>${esc(name)}</option>`).join('')}
      </select>`;

    return section(`Groups <small>${groups.length}</small>`, list, canChange && others.length ? picker : '');
  }

  function localHtml(computer, answer, account) {
    const chips = [
      (account.groups || []).includes(administratorsName(answer)) && adminChip(),
      account.enabled ? chip('Enabled', 'ok') : A.disabledChip(),
      account.locked && lockedChip(),
      account.builtIn && chip('Built-in', 'muted'),
      account.neverExpires && chip('Password never expires', 'muted'),
    ].filter(Boolean);

    return headHtml('local', account.name, `${account.builtIn ? 'Built-in account' : 'Local account'} on ${computer.computer}`)
      + `<div class="dw-status acc-status">${chips.join('')}</div>`
      + localButtons(computer, account)
      + section('Account', `
        <div class="dw-facts">
          ${A.factHtml('Full name', account.fullName)}
          ${A.factHtml('Last sign-in', account.lastSignIn ? day(account.lastSignIn) : 'Never')}
          ${A.factHtml('Password set', account.passwordSet ? day(account.passwordSet) : '')}
          ${A.factHtml('Description', account.description)}
        </div>`)
      + groupsHtml(computer, answer, account);
  }

  function elsewhereHtml(computer, name) {
    const user = A.people().find((person) => sameText(person.name, name));
    const places = (user?.on || []).filter((place) => place.computer.id !== computer.id);

    const rows = places.map(({ computer: other, direct, via }) => `
      <div class="mrow acc-row" data-acc-pc="${esc(other.id)}">
        <span class="pic small">${svg(other.server ? 'server' : 'monitor')}</span>
        <div class="two">
          <b>${esc(other.computer)}</b>
          <small>${esc(A.howText({ direct, via }))}</small>
        </div>
        ${svg('right', 'acc-go')}
      </div>`);
    const empty = none(A.isRead() ? 'No other computers.' : 'Loading…');
    const list = rows.length ? `<div class="dw-list">${rows.join('')}</div>` : empty;

    return section(`Also an administrator of <small>${rows.length}</small>`, list);
  }

  function domainUserHtml(computer, answer) {
    const { name } = opened;
    const admins = answer.admins || A.find(computer.id)?.admins || [];
    const here = A.peopleOf(admins, answer.accounts).find((person) => sameText(person.name, name));
    const direct = admins.find((member) => member.kind === 'user' && sameText(member.name, name));

    let how = `Not an administrator of ${computer.computer}.`;
    if (here) {
      how = `${A.howText(here)}.${direct ? '' : ' To change this, remove the user from the group in Active Directory.'}`;
    }

    const adLink = `<a class="dw-qa" href="#ad/users">${svg('users')}<span>Open Active Directory</span></a>`;
    const removeButton = direct && A.canChange(computer.id)
      ? qa(`data-acc-remove="${esc(direct.sid)}"`, 'user-minus', 'Remove from Administrators')
      : '';

    return headHtml('user', here?.shown || name, `${name} · Domain user`)
      + `<div class="dw-bar acc-bar">${has('ad.view') ? adLink : ''}${removeButton}</div>`
      + section(`On ${esc(computer.computer)}`, `<p class="dw-how">${esc(how)}</p>`)
      + elsewhereHtml(computer, name);
  }

  // --- the tab ---
  function unreachableHtml(computer, problem) {
    const last = A.find(computer.id);
    const note = last?.checked ? `${computer.computer} is unreachable. Showing members as of ${R.when(last.checked)}.` : '';
    const retry = `<button type="button" class="small" data-acc-retry>${svg('refresh')}Try again</button>`;

    return section('Local accounts', `<p class="dw-how warn">${esc(problem || 'The computer is unreachable.')}</p>`, retry)
      + (last?.admins ? adminsHtml(computer, last.admins, last.locals, note) : '');
  }

  function tabHtml(computer) {
    const answer = answers[computer.id];
    if (!answer) {
      read(computer.id);
    }
    if (!answer?.accounts) {
      return !answer || answer.isLoading ? '<div data-seat-skel></div>' : unreachableHtml(computer, answer.problem);
    }

    if (opened?.kind === 'user') {
      return domainUserHtml(computer, answer);
    }
    const account = opened && answer.accounts.find(({ name }) => sameText(name, opened.name));
    if (account) {
      return localHtml(computer, answer, account);
    }

    opened = null;
    return accountsHtml(computer, answer) + adminsHtml(computer, answer.admins, answer.accounts);
  }

  // the panel redraws while someone may be typing a name
  function keepTyped() {
    const before = panel.body.querySelector('#acc-add-find');
    if (!before) {
      return;
    }

    const { value } = before;
    const hadFocus = document.activeElement === before;
    queueMicrotask(() => {
      const box = panel.body.querySelector('#acc-add-find');
      if (box) {
        box.value = value;
      }
      if (box && hadFocus) {
        box.focus();
      }
    });
  }

  D.addTab({
    key: 'accounts',
    label: 'Accounts',
    can: (computer) => has('windows.view') && computer.approved,
    // until the computer answers, what it reported last
    count: (computer) => {
      const accounts = answers[computer.id]?.accounts || A.find(computer.id)?.locals;
      if (accounts) {
        return accounts.filter((account) => !account.builtIn).length;
      }
      return reading.has(computer.id) || answers[computer.id]?.isLoading ? null : '–';
    },
    draw: (computer) => {
      keepTyped();
      return tabHtml(computer);
    },
    opened: async (computer) => {
      if (computerId !== computer.id) {
        opened = null;
        isAdding = false;
        unfolded.clear();
        A.forget(computer.id);
      }
      computerId = computer.id;
      if (!has('windows.view')) {
        return;
      }

      A.loadComputers();
      reading.add(computer.id);
      await A.loadIfOld();
      reading.delete(computer.id);
      if (panel.shows('seats', computer.id)) {
        redraw();
      }
    },
  });

  // --- adding someone to Administrators ---
  async function findInDomain(text, domain) {
    try {
      const found = await get(`/api/ad/find?q=${encodeURIComponent(A.shortName(text))}`);
      return found
        .filter(({ kind, username }) => username && (kind === 'user' || kind === 'group'))
        .map(({ kind, username, name }) => ({
          name: `${domain}\\${username}`,
          shown: name,
          kind,
          about: `${domain}\\${username} · ${kind === 'group' ? 'Domain group' : 'Domain user'}`,
        }));
    } catch {
      // no service account, a typed name still works
      return [];
    }
  }

  async function findAccounts(text) {
    const { accounts = [], admins } = answers[computerId] || {};
    const members = admins || [];
    const name = findComputer(computerId)?.computer || '';
    const domain = members
      .filter(({ kind }) => kind === 'user' || kind === 'group')
      .map((member) => A.domainOf(member.name))
      .find(Boolean);

    const locals = accounts
      .filter((account) => account.name.toLowerCase().includes(text.toLowerCase()))
      .map((account) => ({
        name: account.name,
        full: `${name}\\${account.name}`,
        shown: account.name,
        kind: 'local',
        about: account.builtIn ? 'Built-in account' : 'Local account',
      }));
    const others = domain && has('ad.view') ? await findInDomain(text, domain) : [];
    const found = [...locals, ...others].filter((one) => !members.some((member) => sameText(member.name, one.full || one.name)));

    if (text.includes('\\') && !found.some((one) => sameText(one.name, text))) {
      found.push({ name: text, shown: text, kind: 'user', about: 'Add by name' });
    }
    return found.slice(0, 30);
  }

  R.dropdown(panel.body, {
    none: 'No matches. Type DOMAIN\\name to add an account by name.',
    find: findAccounts,
    draw: (found, index) => R.option(` data-pick="${index}"`, A.picture(found.kind), found.shown, found.about),
    pick: (found) => {
      const computer = panel.is('seats') && findComputer(computerId);
      if (computer) {
        change(computer, 'admins', { add: [found.name] }, `${found.name} added to Administrators on ${computer.computer}.`);
      }
    },
  });

  // --- clicks ---
  const accountPath = (name, action) => `accounts/${encodeURIComponent(name)}/${action}`;

  function askRemove(computer, sid) {
    const member = (answers[computer.id]?.admins || []).find((one) => one.sid === sid);
    const name = member?.name || sid;
    const others = member?.kind === 'group' ? ' Members who are administrators through another group keep that access.' : '';

    sure(
      `Remove ${name} from Administrators?`,
      `${name} will no longer be an administrator of ${computer.computer}.${others}`,
      'Remove',
      () => change(computer, 'admins', { remove: [sid] }, `${name} removed from Administrators on ${computer.computer}.`),
    );
  }

  function askDelete(computer, name) {
    const lead = `${name} will be permanently deleted from ${computer.computer}. Its profile folder and files are kept.`;
    sure(`Delete ${name}?`, lead, `Delete ${name}`, () => {
      opened = null;
      return change(computer, accountPath(name, 'delete'), {}, `${name} deleted.`);
    });
  }

  function refreshAfter(computer) {
    return async () => {
      await read(computer.id);
      await A.reload();
    };
  }

  const CLICKS = {
    'acc-remove': (computer, sid) => askRemove(computer, sid),
    'acc-delete': (computer, name) => askDelete(computer, name),
    'acc-pc': (computer, id) => D.open(id, 'accounts'),
    'acc-fold': (computer, sid) => {
      if (!unfolded.delete(sid)) {
        unfolded.add(sid);
      }
      redraw();
    },
    'acc-open': (computer, account) => {
      const [kind] = account.split(':', 1);
      opened = { kind, name: account.slice(kind.length + 1) };
      redraw();
    },
    'acc-back': () => {
      opened = null;
      redraw();
    },
    'acc-builtin': () => {
      showsBuiltIn = !showsBuiltIn;
      redraw();
    },
    'acc-view': (computer, name) => {
      view = name;
      redraw();
    },
    'acc-add': () => {
      isAdding = !isAdding;
      redraw();
      // the cards get built a tick later and that drops the focus
      queueMicrotask(() => panel.body.querySelector('#acc-add-find')?.focus());
    },
    'acc-retry': (computer) => {
      read(computer.id);
      redraw();
    },
    'acc-new': (computer) => R.windowsAccounts.create({
      id: computer.id,
      name: computer.computer,
      server: !!computer.server,
      groups: answers[computer.id]?.groups || [],
      done: refreshAfter(computer),
    }),
    'acc-ungroup': (computer, group) => {
      change(computer, accountPath(opened.name, 'groups'), { remove: [group] }, `${opened.name} removed from ${group}.`);
    },
    'acc-password': (computer) => {
      const about = `On ${computer.computer}. Setting a password also unlocks the account if it is locked out.`;
      const path = A.pathOf(computer.id, accountPath(opened.name, 'password'));
      R.windowsAccounts.password(opened.name, path, about, refreshAfter(computer));
    },
    'acc-power': (computer) => {
      const { name, enabled } = answers[computer.id].accounts.find((account) => sameText(account.name, opened.name));
      change(computer, accountPath(name, 'enable'), { on: !enabled }, `${name} ${enabled ? 'disabled' : 'enabled'}.`);
    },
  };
  const CLICKABLE = Object.keys(CLICKS).map((name) => `[data-${name}]`).join(', ');

  panel.el.addEventListener('click', (event) => {
    const button = panel.shows('seats', computerId) && event.target.closest(CLICKABLE);
    const computer = button && findComputer(computerId);
    if (!computer) {
      return;
    }
    const name = Object.keys(CLICKS).find((one) => button.hasAttribute(`data-${one}`));
    CLICKS[name](computer, button.getAttribute(`data-${name}`));
  });

  panel.el.addEventListener('change', (event) => {
    const group = event.target.matches('[data-acc-group]') && event.target.value;
    const computer = group && opened && panel.shows('seats', computerId) && findComputer(computerId);
    if (computer) {
      change(computer, accountPath(opened.name, 'groups'), { add: [group] }, `${opened.name} added to ${group}.`);
    }
  });

  A.forget = (id) => {
    delete answers[id];
  };
  A.showAs = (name) => {
    view = name;
  };
})();
