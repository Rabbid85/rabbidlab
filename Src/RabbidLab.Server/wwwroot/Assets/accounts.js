// Windows accounts on the computers, and who is an administrator where. For the Accounts tab and Local admins
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, has, get, send, panel, toast, day, many, sameText, listed, oops } = R;

  const KEEP = 60000;
  const KINDS = {
    local: 'Local account',
    localgroup: 'Local group',
    user: 'Domain user',
    group: 'Domain group',
    computer: 'Domain computer',
    wellknown: 'Windows group',
    unknown: 'Unknown account',
  };
  const ICONS = { localgroup: 'users', group: 'users', wellknown: 'users', computer: 'monitor' };

  // --- names ---
  // CONTOSO\jdoe is jdoe
  const shortName = (name) => name.slice(name.indexOf('\\') + 1);
  const domainOf = (name) => (name.includes('\\') ? name.slice(0, name.indexOf('\\')) : '');

  function picture(kind, size = 'small') {
    return `<span class="pic ${size}">${svg(ICONS[kind] || 'user')}</span>`;
  }

  function lastSignIn(date) {
    if (!date) {
      return 'Never signed in';
    }
    const days = Math.floor((Date.now() - new Date(date)) / 86400000);
    if (days < 1) {
      return 'Last sign-in today';
    }
    return `Last sign-in ${days < 30 ? `${many(days, 'day')} ago` : day(date)}`;
  }

  function howText({ direct, via }) {
    if (!direct) {
      return `Member through ${listed(via)}`;
    }
    return via.length ? `Direct member, also through ${listed(via)}` : 'Direct member';
  }

  function localAccount(member, locals) {
    if (member.kind !== 'local') {
      return null;
    }
    return (locals || []).find((account) => sameText(account.name, shortName(member.name)));
  }

  function typeOf(member, locals) {
    return localAccount(member, locals)?.builtIn ? 'Built-in account' : KINDS[member.kind] || KINDS.unknown;
  }

  // --- every computer's Administrators, as last reported ---
  let fleet = null;
  let readAt = 0;
  let members = [];
  let people = [];

  const groupOf = (sid) => fleet?.groups?.[sid];
  const find = (id) => fleet?.computers.find((computer) => computer.id === id);

  async function load() {
    fleet = await get('/api/devices/admins');
    readAt = Date.now();
    people = listPeople();
    members = listMembers();
  }

  async function loadIfOld() {
    if (Date.now() - readAt > KEEP) {
      await load().catch(() => {});
    }
  }

  async function reload() {
    readAt = 0;
    await loadIfOld();
    D.draw();
  }

  // everyone who ends up an administrator, with the domain groups opened up
  function peopleOf(admins, locals) {
    const found = new Map();
    const inGroups = new Map();

    function add(key, person, group) {
      if (!found.has(key)) {
        found.set(key, { ...person, key, direct: false, via: [] });
      }
      if (group) {
        found.get(key).via.push(group);
      } else {
        found.get(key).direct = true;
      }
    }

    for (const member of admins || []) {
      const group = member.kind === 'group' && groupOf(member.sid);
      if (!group) {
        const account = localAccount(member, locals);
        add(member.name.toUpperCase(), {
          kind: member.kind,
          name: member.name,
          shown: member.kind === 'local' ? shortName(member.name) : member.name,
          enabled: account ? account.enabled : null,
          unread: member.kind === 'group' || member.kind === 'localgroup',
        });
        continue;
      }

      for (const user of group.people) {
        const name = `${domainOf(member.name)}\\${user.account}`;
        const person = { kind: 'user', name, shown: user.name || user.account, enabled: user.enabled };
        add(name.toUpperCase(), person, shortName(member.name));
        inGroups.set(user.account.toUpperCase(), person);
      }
    }

    // added by name, but a group knows more about them
    for (const person of found.values()) {
      const known = person.kind === 'user' && person.shown === person.name && inGroups.get(shortName(person.key));
      if (known) {
        person.shown = known.shown;
        person.enabled = known.enabled;
      }
    }

    const kind = (person) => (person.kind === 'user' ? '' : person.kind);
    return [...found.values()].sort((a, b) => kind(a).localeCompare(kind(b)) || a.shown.localeCompare(b.shown));
  }

  function sidOn(computer, name) {
    return (computer.admins || []).find((member) => sameText(member.name, name))?.sid || null;
  }

  // PC-01\admin and PC-02\admin are two accounts, a domain user is the same one everywhere
  function idOf(member, computer) {
    if (member.kind === 'local' || member.kind === 'localgroup') {
      return `${computer.id}|${member.name}`.toUpperCase();
    }
    return (member.sid || member.name).toUpperCase();
  }

  function listMembers() {
    const rows = new Map();
    const states = new Map(people.map((person) => [person.id, person.enabled]));

    for (const computer of fleet.computers) {
      for (const member of computer.admins || []) {
        const id = idOf(member, computer);
        if (!rows.has(id)) {
          const account = localAccount(member, computer.locals);
          const domainState = member.kind === 'user' ? states.get(member.name.toUpperCase()) : null;
          rows.set(id, {
            id,
            kind: member.kind,
            name: member.name,
            shown: member.name,
            sid: member.sid,
            type: typeOf(member, computer.locals),
            account,
            enabled: (account ? account.enabled : domainState) ?? null,
            on: [],
          });
        }
        rows.get(id).on.push({ computer, sid: member.sid, direct: true, via: [] });
      }
    }
    return [...rows.values()];
  }

  function listPeople() {
    const rows = new Map();

    for (const computer of fleet.computers) {
      for (const person of peopleOf(computer.admins, computer.locals)) {
        const id = person.kind === 'local' ? `${computer.id}|${person.key}` : person.key;
        if (!rows.has(id)) {
          rows.set(id, {
            ...person,
            id,
            type: typeOf(person, computer.locals),
            account: localAccount(person, computer.locals),
            on: [],
          });
        }

        const { direct, via } = person;
        rows.get(id).on.push({ computer, sid: direct ? sidOn(computer, person.name) : null, direct, via });
      }
    }
    return [...rows.values()];
  }

  // --- which computers take a change now, and this server's own row ---
  let server = null;
  let whyNot = {};
  let isRead = false;

  async function loadComputers() {
    if (!has('windows.view')) {
      return;
    }

    try {
      const computers = await get('/api/windows/computers');
      const own = computers.find((computer) => computer.server);
      server = own && {
        id: 'server',
        computer: own.name,
        os: own.os,
        server: true,
        approved: true,
        online: true,
        version: own.version,
        address: '::1',
        user: null,
      };
      whyNot = Object.fromEntries(computers
        .filter((computer) => !computer.ready)
        .map((computer) => [computer.id, computer.why || 'This computer cannot be changed right now.']));
    } catch {
      // the clients still list, only the server's row is missing
    }
    D.draw();
  }

  // a server with the client on it already has a row
  D.hooks.extra = () => {
    const isListed = !server || D.computers().some((computer) => sameText(computer.computer, server.computer));
    return isListed || !has('windows.view') ? [] : [server];
  };

  document.addEventListener('rabbidlab:show', (event) => {
    if (event.detail[0] === 'seats' && !isRead) {
      isRead = true;
      loadComputers();
    }
  });

  // --- changing them ---
  const pathOf = (id, path) => `/api/windows/${encodeURIComponent(id)}/${path}`;

  async function change(computer, path, values, done) {
    R.busy(panel.body, computer.server ? 'Applying changes on this server' : `Contacting ${computer.computer}`);
    try {
      const answer = await send(pathOf(computer.id, path), values);
      const warning = answer?.warning || '';
      toast(done, warning, warning ? { tone: 'warn' } : {});
    } catch (error) {
      oops(error);
    }
    R.busy(panel.body, '');
  }

  function iconButton(attributes, icon, tip, label) {
    return `
      <button type="button" class="at-more dw-x" ${attributes} data-tip="${tip}" aria-label="${esc(label)}">${svg(icon)}</button>`;
  }

  function factHtml(label, value) {
    return `
      <div class="dw-fact">
        <span class="l">${label}</span>
        <span class="v">${value ? esc(value) : R.muted('Not set')}</span>
      </div>`;
  }

  // somebody in a domain group
  function userHtml(user, domain, attributes = 'class="mrow"') {
    return `
      <div ${attributes}>
        ${picture('user')}
        <div class="two">
          <b>${esc(user.name || user.account)}</b>
          <small>${esc(`${domain}\\${user.account}`)}</small>
        </div>
        <span class="acc-chips">${user.enabled ? '' : disabledChip()}</span>
      </div>`;
  }

  const disabledChip = () => R.chip('Disabled', 'off', 'power');

  D.accounts = {
    FIRST_CLIENT: '1.1.183',
    shortName,
    domainOf,
    picture,
    lastSignIn,
    howText,
    typeOf,
    localAccount,
    groupOf,
    peopleOf,
    find,
    load,
    loadIfOld,
    loadComputers,
    reload,
    pathOf,
    change,
    iconButton,
    disabledChip,
    factHtml,
    userHtml,
    isRead: () => !!fleet,
    readsDomain: () => !fleet || !!fleet.groups,
    computers: () => fleet?.computers || [],
    members: () => members,
    people: () => people,
    canChange: (id) => has('windows.change') && !whyNot[id],
    canDelete: (id) => has('windows.delete') && !whyNot[id],
    canCreate: (id) => has('windows.create') && !whyNot[id],
  };
})();
