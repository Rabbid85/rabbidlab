// Roles and people: what /api/roles said, and the words its lists, panels and windows share
(() => {
  const R = window.RabbidLab;
  const { esc, svg, get, initials, sameText, badge, muted, ell, day } = R;

  const DAY = 86400000;
  const DOMAIN = /^DC=/i;
  const ICONS = { group: 'users', user: 'user', local: 'key', everyone: 'users', windows: 'monitor', all: 'users' };
  const KINDS = { group: 'Group', user: 'User', local: 'Local account', everyone: 'Everyone', windows: 'Built-in', all: 'Built-in' };
  const TIERS = [
    'Administrator only. Every permission, every role.',
    'Changes the roles below it and the people who have them.',
    'Uses the lab. Changes no roles.',
  ];

  let data = null;
  let scripts = null; // the script categories and scripts, with the most I may give in each
  let onChange = () => {};

  // 900 people in 20 roles, so work these out once per draw
  let assignmentRows = null;
  const peopleRows = new Map();

  function forget() {
    assignmentRows = null;
    peopleRows.clear();
  }

  function setData(answer) {
    data = answer;
    forget();
  }

  async function readScripts() {
    try {
      scripts = await get('/api/devices/scripts/access');
    } catch {
      scripts = null;
    }
  }

  async function read() {
    const [answer] = await Promise.all([get('/api/roles'), readScripts()]);
    setData(answer);
  }

  const role = (id) => data.roles.find((r) => r.id === id);
  const may = (permission) => data.me.can.includes(permission);
  const allPermissions = () => data.catalog.flatMap((area) => area.actions.map((action) => action.key));
  const permissionsOf = (r) => new Set(r.id === 'admin' ? allPermissions() : r.permissions);
  const canGive = () => may('access.members');
  const canDelete = (r) => !r.builtIn && r.manage;

  const tierName = (tier) => `Tier ${tier}`;
  const isEnded = (member) => !!member?.ends && new Date(member.ends) <= Date.now();
  const isEndingSoon = (member) => new Date(member.ends) - Date.now() <= 14 * DAY;

  function lastSeen(iso) {
    if (!iso) {
      return 'Never';
    }

    const minutes = Math.floor((Date.now() - new Date(iso)) / 60000);
    const days = Math.floor(minutes / 1440);
    if (minutes < 2) {
      return 'Just now';
    }
    if (minutes < 60) {
      return `${minutes} min ago`;
    }
    if (minutes < 120) {
      return 'An hour ago';
    }
    if (minutes < 1440) {
      return `${Math.floor(minutes / 60)} hours ago`;
    }
    return days === 1 ? 'Yesterday' : `${days} days ago`;
  }

  // --- assignments ---
  // role, member (null for a built-in one), kind, name, display. built says why it's there, via is the group it came through
  const idOf = (r, member) => `${r.id}|${member.kind}|${String(member.name).toLowerCase()}`;

  function assignments() {
    assignmentRows ||= listAssignments();
    return assignmentRows;
  }

  function listAssignments() {
    const rows = data.roles.flatMap((r) => r.members.map((member) => ({
      id: idOf(r, member),
      role: r,
      member,
      kind: member.kind,
      name: member.name,
      display: member.display,
    })));

    if (data.windowsAdmins) {
      rows.push({
        id: 'admin|windows',
        role: role('admin'),
        member: null,
        kind: 'windows',
        name: 'Windows administrators',
        built: `Members of the Administrators group on ${data.machine}. They sign in with a local account, or with .\\ before the username`,
      });
    }
    rows.push({ id: 'user|all', role: role('user'), member: null, kind: 'all', name: 'All signed-in users', built: 'Everyone who signs in has User' });

    const withRole = new Set(rows.filter((row) => row.kind === 'local').map((row) => row.name.toLowerCase()));
    for (const { username } of data.local) {
      if (!withRole.has(username.toLowerCase())) {
        rows.push({
          id: `user|local|${username.toLowerCase()}`,
          role: role('user'),
          member: null,
          kind: 'local',
          name: username,
          built: 'Local accounts always have User',
        });
      }
    }
    return rows;
  }

  const assignment = (id) => assignments().find((row) => row.id === id);

  // who gets the role through it, of the people who have signed in. null when it's for one person
  function reachedBy(row) {
    const reaches = {
      group: (person) => person.source === 'ad' && person.groups.some((group) => sameText(group, row.name)),
      everyone: (person) => person.source === 'ad',
      windows: (person) => person.source === 'windows',
    }[row.kind];
    return reaches ? data.people.filter(reaches) : null;
  }

  function withPeople(rows) {
    return rows.flatMap((row) => [row, ...(reachedBy(row) || []).map((person) => ({
      id: `${row.id}>${person.username.toLowerCase()}`,
      role: row.role,
      member: row.member,
      via: row,
      person,
      kind: 'user',
      name: person.username,
      display: person.name,
    }))]);
  }

  const whoName = (row) => (row.kind === 'everyone' ? 'Everyone in Active Directory' : row.display || row.name);
  const typeName = (row) => (row.via ? 'User' : KINDS[row.kind]);

  // only AD tasks are held to OUs
  const hasDirectoryTasks = (r) => r.id !== 'admin' && r.permissions.some((key) => data.scoped.includes(key));

  function whereText(r, member) {
    if (r.id === 'admin') {
      return 'Everything';
    }
    if (!hasDirectoryTasks(r)) {
      return '';
    }
    const places = member?.scope?.length ? member.scope : r.scope;
    return places.length ? places.map((place) => place.path).join(', ') : 'Entire domain';
  }

  // why it can't be changed or removed, empty when it can
  function whyLocked(row) {
    if (row.via) {
      return `Comes from ${whoName(row.via)}. Remove the group's assignment instead.`;
    }
    if (row.built) {
      return `${row.built}.`;
    }
    if (!canGive()) {
      return 'Your roles do not include giving roles.';
    }
    return row.role.manage ? '' : `Only someone in a higher tier than ${row.role.name} can change who has it.`;
  }

  function isLastAdmin(row) {
    return row.role.id === 'admin' && !isEnded(row.member) && row.role.members.filter((member) => !isEnded(member)).length <= 1;
  }

  // --- people ---
  // kind is user or local. held is every role they have, how they got it and the assignment behind it
  function personOf(kind, name) {
    const key = `${kind}:${name}`;
    if (!peopleRows.has(key)) {
      peopleRows.set(key, readPerson(kind, name));
    }
    return peopleRows.get(key);
  }

  function readPerson(kind, name) {
    const person = data.people.find((p) => (kind === 'local') === (p.source === 'local') && sameText(p.username, name));
    const held = heldBy(kind, name, person);
    const isAdmin = held.some((given) => given.role.id === 'admin');
    const asMember = data.roles.flatMap((r) => r.members).find((member) => member.kind === kind && sameText(member.name, name));

    return {
      kind,
      name,
      person,
      held,
      isAdmin,
      display: person?.name || asMember?.display || null,
      permissions: isAdmin ? new Set(allPermissions()) : new Set(held.flatMap((given) => given.role.permissions)),
      tier: Math.min(...held.map((given) => given.role.tier)),
      source: kind === 'local' ? 'local' : person?.source || 'ad',
    };
  }

  function heldBy(kind, name, person) {
    const held = [];
    for (const r of data.roles) {
      for (const member of r.members.filter((m) => !isEnded(m))) {
        const how = howGiven(member, kind, name, person);
        if (how) {
          held.push({ role: r, how, member });
        }
      }
    }

    if (person?.source === 'windows') {
      held.push({ role: role('admin'), how: 'Windows administrators', member: null });
    }
    if (!held.some((given) => given.role.id === 'user')) {
      held.push({ role: role('user'), how: kind === 'local' ? 'Local accounts always have User' : 'Everyone has User', member: null });
    }
    return held.sort((a, b) => data.roles.indexOf(a.role) - data.roles.indexOf(b.role));
  }

  function howGiven(member, kind, name, person) {
    if (member.kind === kind && sameText(member.name, name)) {
      return 'Given directly';
    }
    if (kind !== 'user' || person?.source !== 'ad') {
      return '';
    }
    if (member.kind === 'group' && person.groups.some((group) => sameText(group, member.name))) {
      return `From ${member.name}`;
    }
    return member.kind === 'everyone' ? 'Everyone in Active Directory' : '';
  }

  const domainPeople = () => data.people
    .filter((person) => person.source !== 'local')
    .map((person) => ({ id: `user:${person.username}`, ...personOf('user', person.username) }));

  const localAccounts = () => data.local
    .map((account) => ({ id: `local:${account.username}`, created: account.created, ...personOf('local', account.username) }));

  // people who have signed in and have the role, however they got it
  function peopleWith(r) {
    const hasRole = ({ source, username }) =>
      personOf(source === 'local' ? 'local' : 'user', username).held.some((given) => given.role === r);
    return r.id === 'user' ? 'Everyone' : String(data.people.filter(hasRole).length);
  }

  // signwith.js calls the account p
  const toAccount = ({ name, display, person }) => ({ name, display, p: person });

  // --- pieces of html ---
  function face({ kind, name, display }, look = '') {
    const inside = kind === 'user' ? esc(initials(display || name)) : svg(ICONS[kind]);
    return `<span class="pic ${kind}${look}">${inside}</span>`;
  }

  const roleMark = (r) => `<span class="pp-role" data-color="${esc(r.color)}"><span class="ell">${esc(r.name)}</span></span>`;

  // two lines, the small one under it
  const twoLines = (top, under, look = '') => `<span class="pp-two${look}"><b>${top}</b><small>${under}</small></span>`;

  function endBadge(member) {
    if (!member?.ends) {
      return muted('Never');
    }
    if (isEnded(member)) {
      return badge(`Ended ${day(member.ends)}`, 'grey');
    }
    return isEndingSoon(member) ? badge(day(member.ends), 'amber') : ell(day(member.ends));
  }

  function mfaBadge({ person }) {
    if (person?.mfa) {
      return badge('Set up', 'green');
    }
    if (person?.mfaReset === 'expired') {
      return badge('Reset expired', 'red');
    }
    return badge(person?.mfaReset ? 'Reset' : 'Not set up', 'amber');
  }

  // --- distinguished names ---
  const partsOf = (dn) => dn.split(/(?<!\\),/);
  const domainOf = (dn) => partsOf(dn).filter((part) => DOMAIN.test(part));

  function placePath(dn, places = []) {
    const known = data.roles.flatMap((r) => [...r.scope, ...r.members.flatMap((member) => member.scope)]);
    const place = [...known, ...places].find((p) => sameText(p.dn, dn));
    const names = partsOf(dn).filter((part) => !DOMAIN.test(part)).map((part) => part.slice(part.indexOf('=') + 1));
    return place?.path || names.reverse().join(' / ') || dn;
  }

  R.people = {
    KINDS,
    ICONS,
    TIERS,
    get data() {
      return data;
    },
    get scripts() {
      return scripts;
    },
    setData,
    forget,
    read,
    readScripts,
    refresh: () => onChange(),
    whenChanged: (run) => {
      onChange = run;
    },
    problem: (text) => R.say('ppl-problem', text),
    role,
    may,
    canGive,
    canDelete,
    allPermissions,
    permissionsOf,
    tierName,
    isEnded,
    lastSeen,
    idOf,
    assignments,
    assignment,
    reachedBy,
    withPeople,
    whoName,
    typeName,
    hasDirectoryTasks,
    whereText,
    whyLocked,
    isLastAdmin,
    personOf,
    domainPeople,
    localAccounts,
    peopleWith,
    toAccount,
    face,
    roleMark,
    twoLines,
    endBadge,
    mfaBadge,
    domainOf,
    placePath,
  };
})();
