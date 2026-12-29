// Roles and people (#settings/people): reached from Settings, with the page to itself. Its lists (Roles, /assignments, /people, /local) are down the left with their views, and the open one has the filter bar over it. A role, assignment or person opens in the side panel. Only a higher tier can change or assign a role (Roles.cs).
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, initials, sure, sameText: same, count: plural, section: sec, qa, strip, badge, muted, closeX } = R;
  const SWATCHES = R.palette;
  const KIND = { group: 'Group', user: 'User', local: 'Local account', everyone: 'Everyone', windows: 'Built-in', all: 'Built-in' };
  const ICON = { group: 'users', user: 'user', local: 'key', everyone: 'users', windows: 'monitor', all: 'users' };
  const TABS = ['roles', 'assignments', 'people', 'local'];
  const TIER_SHORT = ['Administrator only. Every permission, every role.', 'Changes the roles below it and the people who have them.', 'Uses the lab. Changes no roles.'];
  const TIER_ABOUT = [
    'Only Administrator. It has every permission and can change and give every other role.',
    'People with a tier 1 role can change and give tier 2 roles, when their permissions allow it. They can reset passwords and MFA only for people whose other roles are all in tier 2.',
    'People whose roles are all in tier 2 cannot change or give roles. User, which everyone has, is in tier 2.',
  ];
  const DAY = 86400000;
  const EXPAND = 'rabbidlab.people.expand';
  let data = null; // what /api/roles said
  let tab = 'roles';
  let expand = (() => { try { return localStorage.getItem(EXPAND) === '1'; } catch { return false; } })();
  const picked = new Set(); // ticked assignments
  const pickedRoles = new Set(); // ticked roles
  const pickedPeople = new Set(); // ticked people
  const came = new Map(); // assignment id -> when it was given here, for the row's arrival
  const done = new WeakSet();

  const problem = (text) => say('ppl-problem', text);
  const role = (id) => data.roles.find((r) => r.id === id);
  const mine = (key) => data.me.can.includes(key);
  const allParts = () => data.catalog.flatMap((p) => p.actions.map((a) => a.key));
  const permsOf = (r) => new Set(r.id === 'admin' ? allParts() : r.permissions);
  const lower = (s) => s.charAt(0).toLowerCase() + s.slice(1);
  const tierName = (t) => `Tier ${t}`;
  const day = (iso) => new Date(iso).toLocaleDateString([], { day: 'numeric', month: 'short', year: 'numeric' });
  const daysLeft = (iso) => (new Date(iso) - Date.now()) / DAY;
  const ended = (m) => !!m?.ends && new Date(m.ends) <= Date.now();
  const since = (iso) => {
    if (!iso) return 'Never';
    const m = Math.floor((Date.now() - new Date(iso)) / 60000);
    const days = Math.floor(m / 1440);
    return m < 2 ? 'Just now' : m < 60 ? `${m} min ago` : m < 120 ? 'An hour ago' : m < 1440 ? `${Math.floor(m / 60)} hours ago` : days === 1 ? 'Yesterday' : `${days} days ago`;
  };
  const current = (el, on) => (on ? el.setAttribute('aria-current', 'page') : el.removeAttribute('aria-current'));
  const ell = (text) => `<span class="ell">${esc(text)}</span>`;
  const named = (r) => `<span class="pp-role" data-color="${esc(r.color)}"><span class="ell">${esc(r.name)}</span></span>`;

  // --- Every assignment ---

  // A role does something in Active Directory, so where it works matters.
  const scoped = (r) => r.id !== 'admin' && r.permissions.some((p) => data.scoped.includes(p));
  const aid = (r, m) => `${r.id}|${m.kind}|${String(m.name).toLowerCase()}`;
  // Every assignment as a row: each role's members, then the built-in ones nobody assigns or removes (Windows administrators, everyone's User, a local account's User).
  const assignments = () => {
    const out = [];
    data.roles.forEach((r) => r.members.forEach((m) => out.push({ id: aid(r, m), r, m, kind: m.kind, name: m.name, display: m.display })));
    if (data.windowsAdmins) out.push({ id: 'admin|windows', r: role('admin'), m: null, kind: 'windows', name: 'Windows administrators', built: `Members of the Administrators group on ${data.machine}. They sign in with a local account, or with .\\ before the username` });
    out.push({ id: 'user|all', r: role('user'), m: null, kind: 'all', name: 'All signed-in users', built: 'Everyone who signs in has User' });
    data.local.filter((a) => !out.some((x) => x.kind === 'local' && same(x.name, a.username)))
      .forEach((a) => out.push({ id: `user|local|${a.username.toLowerCase()}`, r: role('user'), m: null, kind: 'local', name: a.username, built: 'Local accounts always have User' }));
    return out;
  };
  // With People from groups on: under each group, everyone in it who has signed in (nested groups included).
  const reachOf = (x) => {
    if (x.kind === 'group') return data.people.filter((p) => p.source === 'ad' && p.groups.some((g) => same(g, x.name)));
    if (x.kind === 'everyone') return data.people.filter((p) => p.source === 'ad');
    if (x.kind === 'windows') return data.people.filter((p) => p.source === 'windows');
    return null;
  };
  const withPeople = (list) => list.flatMap((x) => [x, ...(expand ? (reachOf(x) || []).map((p) => ({ id: `${x.id}>${p.username.toLowerCase()}`, r: x.r, m: x.m, via: x, p, kind: 'user', name: p.username, display: p.name })) : [])]);
  const whoOf = (x) => (x.kind === 'everyone' ? 'Everyone in Active Directory' : x.display || x.name);
  const typeOf = (x) => (x.via ? 'User' : x.kind === 'user' && x.p?.source === 'windows' ? 'Built-in' : KIND[x.kind]);
  const pic = (x, cls = '') => `<span class="pic ${x.kind}${cls}">${x.kind === 'user' ? esc(initials(x.display || x.name)) : svg(ICON[x.kind])}</span>`;
  const whereText = (x) => {
    if (x.r.id === 'admin') return 'Everything';
    if (!scoped(x.r)) return '';
    const s = x.m?.scope?.length ? x.m.scope : x.r.scope;
    return s?.length ? s.map((o) => o.path).join(', ') : 'Entire domain';
  };
  const endsCell = (m) => (!m?.ends ? muted('Never') : ended(m) ? badge(`Ended ${day(m.ends)}`, 'grey') : daysLeft(m.ends) <= 14 ? badge(day(m.ends), 'amber') : ell(day(m.ends)));
  // Why an assignment can't be changed or removed here, or ''.
  const whyNot = (x) => {
    if (x.via) return `Comes from ${whoOf(x.via)}. Remove the group's assignment instead.`;
    if (x.built) return `${x.built}.`;
    if (!mine('access.members')) return 'Your roles do not include giving roles.';
    if (!x.r.manage) return `Only someone in a higher tier than ${x.r.name} can change who has it.`;
    return '';
  };
  const lastAdmin = (x) => x.r.id === 'admin' && x.r.members.filter((m) => !ended(m)).length <= 1 && !ended(x.m);

  // A person or local account: every role they get, how (direct, from a group, or everyone), and the assignment behind it.
  const personOf = (kind, name) => {
    const p = data.people.find((q) => (kind === 'local' ? q.source === 'local' : q.source !== 'local') && same(q.username, name));
    const got = [];
    const add = (r, how, m, via) => { if (!got.some((g) => g.r === r && g.m === m)) got.push({ r, how, m, via }); };
    data.roles.forEach((r) => r.members.forEach((m) => {
      if (ended(m)) return;
      if (m.kind === kind && same(m.name, name)) add(r, 'Given directly', m, null);
      else if (kind === 'user' && p?.source === 'ad' && m.kind === 'group' && p.groups.some((g) => same(g, m.name))) add(r, `From ${m.name}`, m, m.name);
      else if (kind === 'user' && p?.source === 'ad' && m.kind === 'everyone') add(r, 'Everyone in Active Directory', m, 'everyone');
    }));
    if (p?.source === 'windows') add(role('admin'), 'Windows administrators', null, 'windows');
    if (!got.some((g) => g.r.id === 'user')) add(role('user'), kind === 'local' ? 'Local accounts always have User' : 'Everyone has User', null, 'all');
    got.sort((a, b) => data.roles.indexOf(a.r) - data.roles.indexOf(b.r));
    const display = p?.name || data.roles.flatMap((r) => r.members).find((m) => m.kind === kind && same(m.name, name))?.display || null;
    const all = got.some((g) => g.r.id === 'admin');
    const can = all ? new Set(allParts()) : new Set(got.flatMap((g) => g.r.permissions));
    return { kind, name, display, p, got, can, top: Math.min(...got.map((g) => g.r.tier)), source: kind === 'local' ? 'local' : p?.source || 'ad' };
  };
  // How many people who have signed in hold a role, by any route. Computed once per draw of the lists.
  let counted = new Map();
  const peopleIn = (r) => {
    if (r.id === 'user') return null;
    if (!counted.has(r.id)) counted.set(r.id, data.people.filter((p) => personOf(p.source === 'local' ? 'local' : 'user', p.username).got.some((g) => g.r === r)).length);
    return counted.get(r.id);
  };

  // --- The four lists ---

  const ticks = (key, set, head) => ({ w: 18, head: `<label class="tk"><input type="checkbox" data-${key}-all aria-label="Select all"></label>`,
    cell: (x) => (head(x) ? `<label class="tk"><input type="checkbox" data-${key}-tick="${esc(x.id)}" aria-label="${esc(`Select ${x.name}`)}"${set.has(x.id) ? ' checked' : ''}></label>` : '') });
  const rolesGrid = R.grid({
    el: $('pp-roles-table'), key: 'roles', sort: { key: 'tier', dir: 1 }, group: { on: true, keys: ['tier'] },
    lead: ticks('pr', pickedRoles, (r) => !r.builtIn && r.manage && mine('access.roles')),
    cols: [
      { key: 'name', label: 'Role', w: 220, fixed: true, get: (r) => r.name, cell: (r) => `<div class="who"><span class="pic pp-rpic" data-color="${esc(r.color)}">${svg('shield')}</span><b class="ell">${esc(r.name)}</b>${r.manage ? '' : `<i class="pp-lock" data-tip="${esc(`Only someone in a higher tier than ${r.name} can change it`)}">${svg('lock')}</i>`}</div>` },
      { key: 'tier', label: 'Tier', w: 80, on: true, get: (r) => r.tier, text: (r) => tierName(r.tier), cell: (r) => ell(tierName(r.tier)),
        group: { key: (r) => r.tier, head: (rs) => `<span class="pp-th"><span class="pp-tn">${esc(tierName(rs[0].tier))}</span><span class="pp-tdesc">${esc(TIER_SHORT[rs[0].tier] || '')}</span></span>` } },
      { key: 'can', label: 'Can', w: 90, on: true, get: (r) => permsOf(r).size, text: (r) => `${permsOf(r).size} of ${allParts().length}`, cell: (r) => ell(`${permsOf(r).size} of ${allParts().length}`) },
      // The groups of computers it has a level in (groups.js).
      { key: 'computers', label: 'Computers', w: 190, on: true, get: (r) => computersOf(r), cell: (r) => ell(computersOf(r)) },
      { key: 'cant', label: 'Can\'t', w: 70, on: true, get: (r) => allParts().length - permsOf(r).size },
      { key: 'assign', label: 'Assignments', w: 110, on: true, get: (r) => assignments().filter((x) => x.r === r).length },
      { key: 'people', label: 'People', w: 90, on: true, get: (r) => peopleIn(r) ?? 1e6, text: (r) => (r.id === 'user' ? 'Everyone' : String(peopleIn(r))), cell: (r) => ell(r.id === 'user' ? 'Everyone' : String(peopleIn(r))) },
      { key: 'about', label: 'Description', w: 300, on: true, get: (r) => r.about || '' },
    ],
    row: (r) => ` data-pp-rrow="${esc(r.id)}" tabindex="0"`, rowClass: (r) => `${pickedRoles.has(r.id) ? 'picked' : ''}${R.panel.shows('people', `r:${r.id}`) ? ' dw-on' : ''}`,
    empty: () => 'No roles match.', loading: () => !data, redraw: () => drawTab(),
  });
  const ledger = R.grid({
    el: $('ppl-table'), key: 'assignments', sort: { key: 'role', dir: 1 },
    lead: ticks('pp', picked, (x) => !whyNot(x)),
    cols: [
      { key: 'who', label: 'Person or group', w: 240, fixed: true, get: whoOf, cell: (x) => `<div class="who">${pic(x)}<b class="ell">${esc(whoOf(x))}</b></div>` },
      { key: 'type', label: 'Type', w: 110, on: true, get: typeOf },
      { key: 'role', label: 'Role', w: 170, on: true, get: (x) => data.roles.indexOf(x.r), text: (x) => x.r.name, cell: (x) => named(x.r) },
      { key: 'tier', label: 'Tier', w: 70, on: true, get: (x) => x.r.tier, text: (x) => tierName(x.r.tier), cell: (x) => ell(tierName(x.r.tier)) },
      { key: 'where', label: 'Where', w: 210, on: true, get: whereText, cell: (x) => (whereText(x) ? ell(whereText(x)) : muted('-')) },
      { key: 'ends', label: 'Ends', w: 160, on: true, get: (x) => (x.m?.ends ? +new Date(x.m.ends) : 9e15), text: (x) => (x.m?.ends ? day(x.m.ends) : 'Never'), cell: (x) => endsCell(x.m) },
      { key: 'from', label: 'From group', w: 170, on: true, get: (x) => (x.via ? whoOf(x.via) : ''), cell: (x) => (x.via ? ell(whoOf(x.via)) : muted('-')) },
      { key: 'by', label: 'Added by', w: 140, on: true, get: (x) => (x.via ? '' : x.m?.addedBy || ''), cell: (x) => (x.via || !x.m?.addedBy ? muted('-') : ell(x.m.addedBy)) },
      { key: 'added', label: 'Added', w: 120, get: (x) => (x.m?.added && !x.via ? +new Date(x.m.added) : ''), text: (x) => (x.m?.added && !x.via ? day(x.m.added) : ''), cell: (x) => (x.m?.added && !x.via ? ell(day(x.m.added)) : muted('-')) },
      { key: 'reason', label: 'Reason', w: 260, get: (x) => (x.via ? '' : x.m?.reason || '') },
      { key: 'seen', label: 'Last sign-in', w: 130, get: (x) => (x.p?.lastSignIn ? +new Date(x.p.lastSignIn) : ''), text: (x) => (x.p ? since(x.p.lastSignIn) : ''), cell: (x) => (x.p ? ell(since(x.p.lastSignIn)) : muted('-')) },
    ],
    row: (x) => ` data-pp-row="${esc(x.id)}" tabindex="0"`, rowClass: (x) => `${x.via ? 'pp-via' : ''}${ended(x.m) ? ' off' : ''}${picked.has(x.id) ? ' picked' : ''}`,
    empty: () => (data && assignments().length ? 'No assignments match.' : 'No assignments.'), loading: () => !data, redraw: () => drawTab(),
  });
  // MFA as a person has it: set up, reset and waiting for its one-time code, a reset that ran out, or not yet.
  const mfaCell = (x) => (x.p?.mfa ? badge('Set up', 'green') : x.p?.mfaReset === 'expired' ? badge('Reset expired', 'red')
    : x.p?.mfaReset ? badge('Reset', 'amber') : badge('Not set up', 'amber'));
  // While company sign-in is on, what each account is set to (signwith.js). A Windows administrator of the server always uses its password.
  const withCol = { key: 'with', label: 'Signs in with', w: 150, on: true, get: (x) => R.signWith.name(data.company, x.p?.signIn || 'password') };
  const peopleGrid = R.grid({
    el: $('pp-people-table'), key: 'people', sort: { key: 'seen', dir: -1 },
    lead: ticks('pe', pickedPeople, () => true),
    cols: () => [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (x) => x.display || x.name, cell: (x) => `<div class="who">${pic({ kind: 'user', name: x.name, display: x.display })}<b class="ell">${esc(x.display || x.name)}</b></div>` },
      { key: 'logon', label: 'Logon name', w: 150, on: true, get: (x) => x.name, cell: (x) => `<span class="mono ell">${esc(x.name)}</span>` },
      { key: 'roles', label: 'Roles', w: 240, on: true, get: (x) => [...new Set(x.got.map((g) => g.r.name))].join(', ') },
      ...(data?.company ? [withCol] : []),
      { key: 'tier', label: 'Highest tier', w: 100, on: true, get: (x) => x.top, text: (x) => tierName(x.top), cell: (x) => ell(tierName(x.top)) },
      { key: 'can', label: 'Can', w: 90, on: true, get: (x) => x.can.size, text: (x) => `${x.can.size} of ${allParts().length}`, cell: (x) => ell(`${x.can.size} of ${allParts().length}`) },
      { key: 'mfa', label: 'MFA', w: 110, on: true, get: (x) => (x.p?.mfa ? 0 : 1), text: (x) => (x.p?.mfa ? 'Set up' : 'Not set up'), cell: mfaCell },
      { key: 'seen', label: 'Last sign-in', w: 130, on: true, get: (x) => (x.p?.lastSignIn ? +new Date(x.p.lastSignIn) : ''), text: (x) => since(x.p?.lastSignIn), cell: (x) => ell(since(x.p?.lastSignIn)) },
    ],
    row: (x) => ` data-pp-person="${esc(`user:${x.name}`)}" tabindex="0"`, rowClass: (x) => `${pickedPeople.has(x.id) ? 'picked' : ''}${R.panel.shows('people', `p:user:${x.name}`) ? ' dw-on' : ''}`,
    empty: () => (data && peopleRows().length ? 'Nobody matches.' : 'Nobody has signed in with Active Directory yet.'), loading: () => !data, redraw: () => drawTab(),
  });
  const localGrid = R.grid({
    el: $('pp-local-table'), key: 'locals', sort: { key: 'name', dir: 1 },
    cols: [
      { key: 'name', label: 'Username', w: 200, fixed: true, get: (x) => x.name, cell: (x) => `<div class="who">${pic({ kind: 'local', name: x.name })}<b class="ell">${esc(x.name)}</b></div>` },
      { key: 'roles', label: 'Roles', w: 240, on: true, get: (x) => [...new Set(x.got.map((g) => g.r.name))].join(', ') },
      { key: 'mfa', label: 'MFA', w: 110, on: true, get: (x) => (x.p?.mfa ? 0 : 1), text: (x) => (x.p?.mfa ? 'Set up' : 'Not set up'), cell: mfaCell },
      { key: 'created', label: 'Created', w: 120, on: true, get: (x) => (x.created ? +new Date(x.created) : ''), text: (x) => (x.created ? day(x.created) : ''), cell: (x) => (x.created ? ell(day(x.created)) : muted('-')) },
      { key: 'seen', label: 'Last sign-in', w: 130, on: true, get: (x) => (x.p?.lastSignIn ? +new Date(x.p.lastSignIn) : ''), text: (x) => since(x.p?.lastSignIn), cell: (x) => ell(since(x.p?.lastSignIn)) },
    ],
    row: (x) => ` data-pp-person="${esc(`local:${x.name}`)}" tabindex="0"`, rowClass: (x) => (R.panel.shows('people', `p:local:${x.name}`) ? 'dw-on' : ''),
    empty: () => (data?.local.length ? 'Nothing matches.' : 'No local accounts.'), loading: () => !data, redraw: () => drawTab(),
  });

  let drawnRows = new Map(); // assignment row id -> the row, as last drawn
  const actButton = (id, n, what) => {
    const act = $(id);
    act.disabled = !n;
    act.querySelector('.cnt').hidden = !n;
    act.querySelector('.cnt').textContent = n;
    if (n) delete act.dataset.tip;
    else act.dataset.tip = `Select ${what} first`;
  };
  const drawTicks = () => {
    $('ppl-table').querySelectorAll('[data-pp-tick]').forEach((b) => { b.checked = picked.has(b.dataset.ppTick); b.closest('.tr')?.classList.toggle('picked', b.checked); });
    $('pp-roles-table').querySelectorAll('[data-pr-tick]').forEach((b) => { b.checked = pickedRoles.has(b.dataset.prTick); b.closest('.tr')?.classList.toggle('picked', b.checked); });
    $('pp-people-table').querySelectorAll('[data-pe-tick]').forEach((b) => { b.checked = pickedPeople.has(b.dataset.peTick); b.closest('.tr')?.classList.toggle('picked', b.checked); });
    actButton('ppl-act', picked.size, 'assignments');
    actButton('pp-roles-act', pickedRoles.size, 'roles');
    actButton('pp-people-act', pickedPeople.size, 'people');
  };
  const markRows = () => document.querySelectorAll('#set-people [data-pp-row], #set-people [data-pp-rrow], #set-people [data-pp-person]').forEach((el) => {
    const key = el.dataset.ppRrow ? `r:${el.dataset.ppRrow}` : el.dataset.ppPerson ? `p:${el.dataset.ppPerson}` : keyOf(drawnRows.get(el.dataset.ppRow) || {});
    el.classList.toggle('dw-on', R.panel.is('people') && R.panel.key === key);
  });
  R.panel.el.addEventListener('close', markRows);
  const peopleRows = () => data.people.filter((p) => p.source !== 'local').map((p) => ({ id: `user:${p.username}`, ...personOf('user', p.username) }));
  const localRows = () => data.local.map((a) => ({ id: `local:${a.username}`, created: a.created, ...personOf('local', a.username) }));

  // --- The lists down the left with their views, and the filter bar over the open one ---

  const NOUN = { roles: 'roles', assignments: 'assignments', people: 'people', local: 'local accounts' };
  const GRIDS = { roles: rolesGrid, assignments: ledger, people: peopleGrid, local: localGrid };
  const ROWS = { roles: () => data.roles, assignments: () => withPeople(assignments()), people: peopleRows, local: localRows };
  // A list's views: its key, its name, the rows it keeps, and the tone of its count. The first is everything.
  const VIEWS = {
    roles: () => [['all', 'All roles', () => true], ...[...new Set(data.roles.map((r) => r.tier))].sort().map((t) => [`t${t}`, tierName(t), (r) => r.tier === t])],
    assignments: () => [['all', 'All assignments', () => true], ['dated', 'With an end date', (x) => !!x.m?.ends && !ended(x.m), 'amber'], ['ended', 'Ended', (x) => ended(x.m)], ['groups', 'To groups', (x) => x.kind === 'group']],
    people: () => [['all', 'Everyone', () => true], ['admins', 'Administrators', (x) => x.got.some((g) => g.r.id === 'admin')],
      ...(data.company ? [['password', R.signWith.name(data.company, 'password'), (x) => x.p?.signIn !== 'company'], ['company', data.company.name, (x) => x.p?.signIn === 'company']] : []),
      ['nomfa', 'No MFA', (x) => !x.p?.mfa, 'amber']],
    local: () => [['all', 'All local accounts', () => true]],
  };
  const view = { roles: 'all', assignments: 'all', people: 'all', local: 'all' }; // the view each list is on
  const viewed = (t) => VIEWS[t]().find((v) => v[0] === view[t]) || VIEWS[t]()[0];
  // The filter bar (filter.js): the find box, a chip for each column, saved filters. It narrows the open list's view.
  const bar = R.filter.bar({ el: $('pp-fbar'), store: 'rabbidlab.people', key: () => tab, grid: () => GRIDS[tab], noun: () => NOUN[tab], rows: () => (data ? ROWS[tab]().filter(viewed(tab)[2]) : []), redraw: () => drawTab() });
  const shownRows = () => ROWS[tab]().filter(viewed(tab)[2]).filter(bar.test());
  const drawNav = () => TABS.forEach((t) => {
    const rows = ROWS[t]();
    $(`pp-n-${t}`).textContent = t === 'assignments' ? assignments().length : rows.length;
    const views = t === tab ? VIEWS[t]() : [];
    $('pp-nav').querySelector(`[data-ppkids="${t}"]`).innerHTML = views.length < 2 ? '' : views.map((v) => {
      const n = rows.filter(v[2]).length;
      return `<a href="#" data-ppview="${v[0]}"${v[0] === viewed(t)[0] ? ' aria-current="page"' : ''}><span class="nm">${esc(v[1])}</span><small class="${n && v[3] ? `tone ${v[3]}` : ''}">${n}</small></a>`;
    }).join('');
  });
  const drawTab = () => {
    if (!data) return;
    counted = new Map();
    drawNav();
    bar.draw();
    const list = shownRows();
    if (tab === 'roles') {
      [...pickedRoles].forEach((id) => { if (!list.some((r) => r.id === id)) pickedRoles.delete(id); });
      rolesGrid.draw(list);
      rolesGrid.tools($('pp-roles-tools'), $('pp-roles-rows'));
      R.paint($('pp-roles-table'));
    } else if (tab === 'assignments') {
      [...picked].forEach((id) => { if (!list.some((x) => x.id === id && !whyNot(x))) picked.delete(id); });
      const rows = ledger.draw(list);
      drawnRows = new Map(rows.map((x) => [x.id, x]));
      ledger.tools($('ppl-tools'), $('ppl-rows'));
      R.paint($('ppl-table'));
      came.forEach((t, id) => {
        if (Date.now() - t > 2800) { came.delete(id); return; }
        const row = $('ppl-table').querySelector(`[data-pp-row="${CSS.escape(id)}"]`);
        if (row && !done.has(row)) { done.add(row); R.arrive(row, t); }
      });
    } else if (tab === 'people') {
      [...pickedPeople].forEach((id) => { if (!list.some((x) => x.id === id)) pickedPeople.delete(id); });
      peopleGrid.draw(list);
      peopleGrid.tools($('pp-people-tools'), $('pp-people-rows'));
    } else {
      localGrid.draw(list);
      localGrid.tools($('pp-local-tools'), $('pp-local-rows'));
    }
    drawTicks();
    markRows();
  };

  // --- A role in the side panel: its permissions (changed in place, then saved), its assignments, its name and tier ---

  const rp = { id: null, tab: 'can', edit: null, lv: null, pol: null, scr: null, form: null, open: new Set(), find: '' };
  const editWhy = (r) => (r.id === 'admin' ? 'Administrator always has every permission.' : !r.manage ? `Only someone in a higher tier than ${r.name} can change it.` : !mine('access.roles') ? 'Your roles do not include changing roles.' : '');
  const tierWhy = (r, t) => {
    if (r.id === 'admin') return 'Administrator is always tier 0.';
    if (r.id === 'user') return 'User is always tier 2.';
    if (t === 0) return 'Administrator is the only role in tier 0.';
    if (t <= data.me.tier) return `You can put a role only in a lower tier than your own (tier ${data.me.tier}).`;
    return '';
  };
  const formOf = (r) => ({ name: r.name, about: r.about || '', color: r.color, tier: r.tier });
  const formDirty = (r) => !!rp.form && (rp.form.name !== r.name || rp.form.about !== (r.about || '') || rp.form.color !== r.color || rp.form.tier !== r.tier);
  const editChanges = (r) => (rp.edit ? allParts().filter((k) => rp.edit.has(k) !== permsOf(r).has(k)).length : 0) + lvChanges(r) + polChanges(r) + scrChanges(r);

  // --- Device access: a role's level in each group of computers (groups.js keeps the groups, DeviceGroups.cs decides). x is { levels: { group id: level }, newGroups } ---
  const GROUP_KEY = 'View: sees the computers and their tabs. Run: also restarts, scripts, tools and installs, as far as this role\'s permissions go. Change: also their fields, group and notes. '
    + 'Remove: also decommissions them and removes them from Devices.';
  const groups = () => R.groups?.list() || [];
  const levelName = (n) => R.groups?.level(n) || '';
  // The level in a group: the role's own there, or the one of the group it is inside, or what it has for new groups.
  const effIn = (x, g) => x.levels[g.id] ?? (g.parent && R.groups.find(g.parent) ? effIn(x, R.groups.find(g.parent)) : x.newGroups);
  const lvOf = (r) => ({ levels: r.levels || {}, newGroups: r.newGroups || 0 });
  const lvNow = (r) => rp.lv || lvOf(r);
  const lvMoved = (x, was, g) => effIn(x, g) !== effIn(was, g) || (g.id in x.levels) !== (g.id in was.levels);
  const lvChanges = (r) => (rp.lv ? groups().filter((g) => lvMoved(rp.lv, lvOf(r), g)).length + (rp.lv.newGroups !== lvOf(r).newGroups ? 1 : 0) : 0);
  // In a few words, for the list: every group, the groups by name, or how many.
  const computersOf = (r) => {
    if (r.id === 'admin') return 'All computers';
    const got = groups().filter((g) => effIn(lvOf(r), g) > 0);
    return !groups().length ? '' : got.length === groups().length ? 'Every group' : got.length > 2 ? `${got.length} of ${groups().length} groups` : listed(got.map((g) => g.name)) || 'No computers';
  };
  // A line for each group with its level in a box, then what groups made later start with. o: { at, x, was (or null for a role being made), why, admin }.
  const accessView = (o) => {
    if (o.admin) return `<p class="pp-where">${svg('monitor')}<span>Every computer, in every group.</span></p>`;
    const chg = (moved) => (moved ? '<i class="pp-chg add">Will change</i>' : '');
    const box = (id, n, text, top) => {
      const no = o.why || (n > top ? 'Above your own roles\' level there.' : '');
      return `<button type="button" class="pp-lv pp-glv lv-${n === 0 ? 'none' : n === 4 ? 'all' : 'some'}" data-${o.at}-glv="${esc(id)}" aria-haspopup="menu" aria-expanded="false"${no ? ` disabled data-tip="${esc(no)}"` : ''}>`
        + `<span class="ell">${esc(text)}</span>${svg('chevron-down')}</button>`;
    };
    const line = (g) => {
      const n = effIn(o.x, g);
      const follows = !(g.id in o.x.levels) && g.parent;
      return `<div class="pp-gl${g.parent ? ' kid' : ''}"><span class="pp-two"><b>${esc(g.name)}${chg(o.was && lvMoved(o.x, o.was, g))}</b><small>${esc(plural(g.computers, 'computer', 'computers'))}</small></span>`
        + `${box(g.id, n, follows ? `Same as ${R.groups.name(g.parent)}` : levelName(n), g.mine)}</div>`;
    };
    return `<div class="pp-access">${groups().map(line).join('')}<div class="pp-gl pp-gnew"><span class="pp-two"><b>New groups${chg(o.was && o.x.newGroups !== o.was.newGroups)}</b><small>What a group of its own made later starts with</small></span>`
      + `${box('new', o.x.newGroups, levelName(o.x.newGroups), data.me.newGroups)}</div></div><p class="hint pp-gkey">${esc(GROUP_KEY)}</p>`;
  };
  // The list a level's box opens: the five levels, none above the person's own in that group, and for a group inside another, the same as that one.
  const groupMenu = (button, id, x, done) => {
    const g = id === 'new' ? null : R.groups.find(id);
    const top = g ? g.mine : data.me.newGroups;
    const own = g ? g.id in x.levels : true;
    const now = g ? effIn(x, g) : x.newGroups;
    const up = g?.parent && R.groups.find(g.parent);
    R.actions.open(button, { items: [...(up ? [{ act: 'same', label: `Same as ${up.name}`, hint: !own ? 'Now' : levelName(effIn(x, up)), disabled: !own }] : []),
      ...[0, 1, 2, 3, 4].map((n) => ({ act: String(n), label: levelName(n), hint: own && n === now ? 'Now' : n > top ? 'Above your own' : '', disabled: (own && n === now) || n > top }))],
    pick: (act) => {
      const next = { levels: { ...x.levels }, newGroups: x.newGroups };
      if (!g) next.newGroups = Number(act);
      else if (act === 'same') delete next.levels[g.id];
      else next.levels[g.id] = Number(act);
      done(next);
    } });
  };
  // Run and up on the Windows Servers is asked about once more: the role gets to run code on them as SYSTEM.
  const runsServers = (x) => groups().some((g) => R.groups.holds('servers', g.id) && effIn(x, g) >= 2);
  const askServers = (name, was, next, go) => {
    if (!runsServers(next) || runsServers(was)) { go(); return; }
    sure(`Let ${name} run things on the servers?`, `People with ${name} will be able to run scripts and tools on the computers in Servers as SYSTEM, as far as its permissions go. `
      + 'Anyone who can work on a domain controller can take over the domain.', 'Allow', go);
  };
  // --- Device policies: a role's level for each policy (policies.js keeps them, DevicePolicies.cs decides). x is { policies: { policy id: level }, newPolicies } ---
  const POLICY_KEY = 'View: sees the policy and which computers it reaches. Edit: also changes what it sets and which groups use it. Delete: also deletes one that no group uses. '
    + 'A role that edits new policies also makes them.';
  const pols = () => R.policies?.list() || [];
  const polName = (n) => R.policies?.level(n) || '';
  const polIn = (x, p) => x.policies[p.id] ?? x.newPolicies;
  const polOf = (r) => ({ policies: r.policies || {}, newPolicies: r.newPolicies || 0 });
  const polNow = (r) => rp.pol || polOf(r);
  const polChanges = (r) => (rp.pol ? pols().filter((p) => polIn(rp.pol, p) !== polIn(polOf(r), p)).length + (rp.pol.newPolicies !== polOf(r).newPolicies ? 1 : 0) : 0);
  // A line for each policy with its level in a box, then what policies made later start with. o: { at, x, was (or null for a role being made), why, admin }.
  const policyView = (o) => {
    if (o.admin) return `<p class="pp-where">${svg('policy')}<span>Every device policy, to view, edit and delete.</span></p>`;
    const chg = (moved) => (moved ? '<i class="pp-chg add">Will change</i>' : '');
    const box = (id, n, top) => {
      const no = o.why || (n > top ? 'Above your own roles\' level for it.' : '');
      return `<button type="button" class="pp-lv pp-glv lv-${n === 0 ? 'none' : n === 3 ? 'all' : 'some'}" data-${o.at}-plv="${esc(id)}" aria-haspopup="menu" aria-expanded="false"${no ? ` disabled data-tip="${esc(no)}"` : ''}>`
        + `<span class="ell">${esc(polName(n))}</span>${svg('chevron-down')}</button>`;
    };
    const line = (p) => `<div class="pp-gl"><span class="pp-two"><b>${esc(p.name)}${chg(o.was && polIn(o.x, p) !== polIn(o.was, p))}</b>`
      + `<small>${esc(p.mine ? `${plural(p.computers, 'computer', 'computers')}${p.groups.length ? ` in ${listed(p.groups.map((g) => R.groups?.name(g)).filter(Boolean))}` : ', no group uses it'}` : 'Your own roles cannot see it')}</small></span>`
      + `${box(p.id, polIn(o.x, p), p.mine)}</div>`;
    return `<div class="pp-access">${pols().map(line).join('')}<div class="pp-gl pp-gnew"><span class="pp-two"><b>New policies${chg(o.was && o.x.newPolicies !== o.was.newPolicies)}</b><small>What a policy made later starts with</small></span>`
      + `${box('new', o.x.newPolicies, data.me.newPolicies)}</div></div><p class="hint pp-gkey">${esc(POLICY_KEY)}</p>`;
  };
  // The list a policy's box opens: the four levels, none above the person's own for that policy. Every policy there is gets its own level as the first one is set,
  // so the level for new policies only reaches the ones made later.
  const policyMenu = (button, id, x, done) => {
    const p = id === 'new' ? null : R.policies.find(id);
    const top = p ? p.mine : data.me.newPolicies;
    const now = p ? polIn(x, p) : x.newPolicies;
    R.actions.open(button, { items: [0, 1, 2, 3].map((n) => ({ act: String(n), label: polName(n), hint: n === now ? 'Now' : n > top ? 'Above your own' : '', disabled: n === now || n > top })),
      pick: (act) => {
        const next = { policies: Object.fromEntries(pols().map((y) => [y.id, polIn(x, y)])), newPolicies: x.newPolicies };
        if (p) next.policies[p.id] = Number(act);
        else next.newPolicies = Number(act);
        done(next);
      } });
  };
  // The open role's levels for the policies, as the panel has them now.
  const policiesOf = (r) => policyView({ at: 'pp', x: polNow(r), was: polOf(r), why: editWhy(r), admin: r.id === 'admin' });
  // --- Scripts it runs: a level for every category, each category set apart from it, and each script of its own (ScriptAccess.cs). x is { cats: { category: level }, def, own: { script id: level } } ---
  const SCRIPT_KEY = 'Run: runs it without seeing what is in it. View: also reads it. Edit: also changes it. Delete: also removes it. A script in two categories runs only for a role with access to both. '
    + 'Every script runs as SYSTEM.';
  let scr = null; // /api/devices/scripts/access: the levels, the categories with someone's own level in each, and every script
  const scriptsAgain = async () => {
    try {
      scr = await R.get('/api/devices/scripts/access');
    } catch {
      scr = null;
    }
  };
  const sName = (n) => scr?.levels[n] || '';
  const scrOf = (r) => ({ cats: r.scriptCategories || {}, def: r.scriptDefault || 0, own: r.scriptOwn || {} });
  const scrNow = (r) => rp.scr || scrOf(r);
  const catIn = (x, c) => x.cats[c] ?? x.def;
  const owned = () => (scr?.scripts || []).filter((s) => s.own);
  const scrChanges = (r) => (rp.scr ? (scr?.categories || []).filter((c) => catIn(rp.scr, c.name) !== catIn(scrOf(r), c.name)).length + (rp.scr.def !== scrOf(r).def ? 1 : 0)
    + owned().filter((s) => (rp.scr.own[s.id] ?? 0) !== (scrOf(r).own[s.id] ?? 0)).length : 0);
  // Every category first, then each category with the scripts of its own listed in it under it. o: { at, x, was (or null for a role being made), why, admin, manage }.
  const scriptView = (o) => {
    if (o.admin) return `<p class="pp-where">${svg('code')}<span>Every script in every category, to view, run, edit and delete.</span></p>`;
    if (!scr) return '<p class="hint">The script categories could not be loaded.</p>';
    const chg = (moved) => (moved ? '<i class="pp-chg add">Will change</i>' : '');
    const box = (id, n, top, same) => {
      const no = o.why || (n > top ? 'Above your own roles\' level for it.' : '');
      return `<button type="button" class="pp-lv pp-glv lv-${n === 0 ? 'none' : n === 4 ? 'all' : 'some'}" data-${o.at}-slv="${esc(id)}" aria-haspopup="menu" aria-expanded="false"${no ? ` disabled data-tip="${esc(no)}"` : ''}>`
        + `<span class="ell">${esc(same ? `Default: ${sName(n)}` : sName(n))}</span>${svg('chevron-down')}</button>`;
    };
    const ownLine = (s) => `<div class="pp-gl pp-sown"><span class="pp-two"><b>${esc(s.name)}${chg(o.was && (o.x.own[s.id] ?? 0) !== (o.was.own[s.id] ?? 0))}</b>`
      + `<small>${esc(`Its own, set apart from ${R.listed(s.categories)}`)}</small></span>`
      + `${o.manage ? `<button type="button" class="icon pp-sback" data-${o.at}-sback="${esc(s.id)}" aria-label="Back to its categories" data-tip="Back to its categories">${svg('x')}</button>` : ''}`
      + `${box(`s:${s.id}`, o.x.own[s.id] ?? 0, s.mine, false)}</div>`;
    const line = (c) => {
      const mine = owned().filter((s) => s.categories[0] === c.name);
      return `<div class="pp-gl"><span class="pp-two"><b>${esc(c.name)}${chg(o.was && catIn(o.x, c.name) !== catIn(o.was, c.name))}</b>`
        + `<small>${esc(`${plural(c.scripts, 'script', 'scripts')}${mine.length ? `, ${mine.length} with ${mine.length === 1 ? 'its' : 'their'} own` : ''}`)}</small></span>`
        + `${box(`c:${c.name}`, catIn(o.x, c.name), c.mine, o.x.cats[c.name] === undefined)}</div>${mine.map(ownLine).join('')}`;
    };
    return `<div class="pp-access"><div class="pp-gl pp-gnew pp-sdef"><span class="pp-two"><b>Every category${chg(o.was && o.x.def !== o.was.def)}</b>`
      + '<small>Each category follows it unless set apart</small></span>'
      + `${box('def', o.x.def, scr.mine, false)}</div>${scr.categories.map(line).join('')}</div>`
      + (o.manage && scr.scripts.some((s) => !s.own) ? `<div class="pp-saddown"><button type="button" class="small" data-${o.at}-sown aria-haspopup="menu">${svg('plus')}A script of its own…</button></div>` : '')
      + `<p class="hint pp-gkey">${esc(SCRIPT_KEY)}</p>`;
  };
  // The list a box opens: a category can follow Every category; none above the person's own.
  const scriptMenu = (button, id, x, done) => {
    const [kind, key] = id === 'def' ? ['def', ''] : [id.slice(0, 1), id.slice(2)];
    const top = kind === 'def' ? scr.mine : kind === 'c' ? scr.categories.find((c) => c.name === key)?.mine ?? 0 : scr.scripts.find((s) => s.id === key)?.mine ?? 0;
    const now = kind === 'def' ? x.def : kind === 'c' ? x.cats[key] : x.own[key] ?? 0;
    const same = kind === 'c' ? [{ act: 'same', label: `Default: ${sName(x.def)}`, hint: now === undefined ? 'Now' : 'Follows Every category', disabled: now === undefined }] : [];
    R.actions.open(button, { items: [...same, ...scr.levels.map((l, n) => ({ act: String(n), label: l, hint: n === now ? 'Now' : n > top ? 'Above your own' : '', disabled: n === now || n > top }))],
      pick: (act) => {
        const next = { cats: { ...x.cats }, def: x.def, own: { ...x.own } };
        if (kind === 'def') next.def = Number(act);
        else if (kind === 'c' && act === 'same') delete next.cats[key];
        else if (kind === 'c') next.cats[key] = Number(act);
        else next.own[key] = Number(act);
        done(next);
      } });
  };
  // The open role's scripts, as the panel has them now. Giving a script levels of its own, or taking them away, is for every role at once, so it is done straight away.
  const scriptsOf = (r) => scriptView({ at: 'pp', x: scrNow(r), was: scrOf(r), why: editWhy(r), admin: r.id === 'admin', manage: R.has('access.roles') });
  const scriptOwn = async (r, id, own) => {
    const s = scr.scripts.find((x) => x.id === id);
    try {
      await R.send(`/api/devices/scripts/${encodeURIComponent(id)}/own`, { own });
      await Promise.all([scriptsAgain(), refresh()]);
      R.toast(own ? `${s.name} has its own levels now.` : `${s.name} follows ${R.listed(s.categories)} again.`,
        own ? `Every role starts with what ${R.listed(s.categories)} ${s.categories.length > 1 ? 'give' : 'gives'} it. Change ${r.name}'s here; the others are on their own roles and on the script.` : 'For every role.');
      openRole(role(r.id), true);
    } catch (err) {
      R.toast('Could not change the script.', err.message, { tone: 'warn' });
    }
  };
  // Permissions: a find box over the areas. Each area has a level (No access, View only, Everything, or some of it) and opens on its switches; while something is typed,
  // only the areas with a match show, open on what was found. A change waits in the bar at the foot until it is saved.
  const LEVEL = { none: 'No access', view: 'View only', all: 'Everything', some: 'Some' };
  const DANGER = { 'seats.scripts.edit': 'Runs any code as SYSTEM', 'seats.shell': 'Runs code as SYSTEM', 'seats.installs': 'Runs code as SYSTEM',
    'seats.workflows': 'Runs code as SYSTEM', 'seats.registry': 'Changes the computer', 'seats.files': 'Changes the computer', 'access.roles': 'Changes who can do what',
    'access.members': 'Changes who can do what', 'ad.connect': 'Holds the service account', 'gpo.change': 'Reaches every computer in the domain' };
  const viewOf = (p) => p.actions.filter((a) => a.key.endsWith('.view') || a.key === 'alerts.banner' || a.key === 'seats.new').map((a) => a.key);
  // What a permission needs is turned on with it, and turning that off turns it off too: Approve new computers and Reject new computers need View new computers.
  const needy = () => data.catalog.flatMap((p) => p.actions).filter((a) => a.needs?.length);
  const withNeeds = (set, key, on) => {
    if (on) needy().filter((a) => a.key === key).forEach((a) => a.needs.forEach((k) => set.add(k)));
    else needy().filter((a) => a.needs.includes(key)).forEach((a) => set.delete(a.key));
  };
  const levelOf = (has, p) => {
    const on = p.actions.filter((a) => has(a.key)).map((a) => a.key);
    const v = viewOf(p);
    return !on.length ? 'none' : on.length === p.actions.length ? 'all' : v.length && on.length === v.length && v.every((k) => on.includes(k)) ? 'view' : 'some';
  };
  const listed = (xs) => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} and ${xs.at(-1)}`);
  // In a sentence: everything in these areas, part of those, nothing in the rest.
  const sentence = (name, has) => {
    const n = (p) => p.actions.filter((a) => has(a.key)).length;
    const got = data.catalog.filter(n);
    if (!got.length) return `${name} can do nothing yet. Give it a level in the areas it is for.`;
    const full = got.filter((p) => n(p) === p.actions.length);
    const part = got.filter((p) => n(p) < p.actions.length);
    const rest = data.catalog.length - got.length;
    return `${name} can do ${allParts().filter(has).length} of the ${allParts().length} things.${full.length ? ` Everything in ${listed(full.map((p) => p.name))}.` : ''}`
      + `${part.length ? ` Part of ${listed(part.map((p) => `${p.name} (${n(p)} of ${p.actions.length})`))}.` : ''}${rest ? ` Nothing in ${rest === 1 ? '1 other area' : `${rest} other areas`}.` : ''}`;
  };
  // The areas, for a role or for one being made. o: { at (the attributes' prefix), has(k), was(k), open, find, why (why it can't be changed, or ''), tier (for the computers line) }.
  const permLine = (o, a) => {
    const now = o.has(a.key);
    const moved = now !== o.was(a.key);
    const lock = !!o.why || !mine(a.key);
    return `<label class="pp-p${now ? '' : ' off'}"><input type="checkbox" data-${o.at}-perm="${esc(a.key)}" aria-label="${esc(a.name)}"${now ? ' checked' : ''}${lock ? ' disabled' : ''}>`
      + `<span class="pp-two pp-wrap"><b>${esc(a.name)}${DANGER[a.key] ? `<i class="pp-risk">${esc(DANGER[a.key])}</i>` : ''}`
      + `${moved ? `<i class="pp-chg ${now ? 'add' : 'cut'}">${now ? 'Will be added' : 'Will be removed'}</i>` : ''}</b><small>${esc(a.about)}${!o.why && !mine(a.key) ? ' You cannot grant a permission your roles do not include.' : ''}</small></span></label>`;
  };
  const areasView = (o) => {
    const q = (o.find || '').trim().toLowerCase();
    const hit = (a) => !q || `${a.name} ${a.about}`.toLowerCase().includes(q);
    const got = data.catalog.filter((p) => p.actions.some(hit));
    if (!got.length) return `<p class="muted dw-empty">No permission has "${esc(o.find.trim())}" in its name or its sentence.</p>`;
    return `<div class="pp-areas">${got.map((p) => {
      const open = !!q || o.open.has(p.key);
      const lv = levelOf(o.has, p);
      const n = p.actions.filter((a) => o.has(a.key));
      const brief = lv === 'none' ? 'Nothing here.' : lv === 'all' ? (p.actions.length === 1 ? p.actions[0].name : `All ${p.actions.length}.`)
        : `${listed(n.slice(0, 3).map((a) => a.name))}${n.length > 3 ? `, and ${n.length - 3} more` : ''}.`;
      return `<div class="pp-ar${open ? ' open' : ''}"><div class="pp-arh"><button type="button" class="pp-aopen" data-${o.at}-aopen="${esc(p.key)}" aria-expanded="${open}">${svg('chevron-down')}<span class="pic">${svg(p.icon)}</span>`
        + `<span class="pp-two"><b>${esc(p.name)}</b><small>${esc(brief)}</small></span></button>`
        + `<button type="button" class="pp-lv lv-${lv}" data-${o.at}-lv="${esc(p.key)}" aria-haspopup="menu" aria-expanded="false"${o.why ? ` disabled data-tip="${esc(o.why)}"` : ''}><span>${LEVEL[lv]}${lv === 'some' ? `: ${n.length} of ${p.actions.length}` : ''}</span>${svg('chevron-down')}</button></div>`
        + (!open ? '' : `<div class="pp-ain">${p.key === 'ad' && o.tier ? `<p class="pp-where">${svg('tree')}<span>Where these work is set on each assignment.</span></p>` : ''}`
          // Where these work is the role's level in each group of computers (Device access, above).
          + (p.key === 'seats' && o.tier ? `<p class="pp-where">${svg('monitor')}<span>Which computers these work on is set under Device access.</span></p>` : '')
          + `${p.actions.filter(hit).map((a) => permLine(o, a)).join('')}</div>`)
        + '</div>';
    }).join('')}</div>`;
  };
  // The list a level box opens: No access, View only (when the area has a view), Everything, or one by one, which opens the area.
  const levelMenu = (button, p, has, done) => {
    const lv = levelOf(has, p);
    const v = viewOf(p);
    R.actions.open(button, { items: [['none', 'No access', ''], ...(v.length && v.length < p.actions.length ? [['view', 'View only', `${v.length} of ${p.actions.length}`]] : []), ['all', 'Everything', `All ${p.actions.length}`]]
      .map(([act, label, hint]) => ({ act, label, hint: act === lv ? 'Now' : hint, disabled: act === lv })).concat(['-', { act: 'pick', label: 'Choose one by one' }]),
    pick: done });
  };
  // A level on a set of permissions: only what the maker's own roles include is added.
  const levelTo = (set, p, lv) => {
    const v = viewOf(p);
    p.actions.forEach((a) => {
      const want = lv === 'all' || (lv === 'view' && v.includes(a.key));
      if (want && mine(a.key)) set.add(a.key);
      if (!want) set.delete(a.key);
    });
    p.actions.forEach((a) => withNeeds(set, a.key, set.has(a.key)));
  };
  const hasNow = (r) => (k) => (rp.edit ? rp.edit.has(k) : permsOf(r).has(k));
  const shortOf = (r) => (r.id === 'admin' ? 'Administrator can do everything. It cannot be changed.' : sentence(r.name, hasNow(r)));
  const areasOf = (r) => areasView({ at: 'pp', has: hasNow(r), was: (k) => permsOf(r).has(k), open: rp.open, find: rp.find, why: editWhy(r), tier: r.id === 'admin' ? 0 : r.tier });
  const accessOf = (r) => accessView({ at: 'pp', x: lvNow(r), was: lvOf(r), why: editWhy(r), admin: r.id === 'admin' });
  const saveBar = (r) => {
    const n = editChanges(r);
    return `<div class="pp-savebar${n ? ' on' : ''}" data-pp-savebar>${n ? `<span>${plural(n, 'change', 'changes')}, not saved yet.</span><span class="grow"></span>`
      + `<button type="button" class="link" data-pp-ecancel>Discard</button><button type="button" class="primary small" data-pp-esave>Save changes</button>` : ''}</div>`;
  };
  const canTab = (r) => `<p class="pp-short">${esc(shortOf(r))}</p>`
    + sec('Device access', `<div data-pp-access>${accessOf(r)}</div>`)
    + (pols().length ? sec('Device policies', `<div data-pp-policies>${policiesOf(r)}</div>`) : '')
    + sec('Scripts', `<div data-pp-scripts>${scriptsOf(r)}</div>`)
    + sec('Permissions', `<label class="side-find pp-pfind">${svg('search')}<input type="search" data-pp-pfind placeholder="Find a permission" aria-label="Find a permission" autocomplete="off" spellcheck="false" value="${esc(rp.find || '')}"></label>`
      + `<div data-pp-areas>${areasOf(r)}</div>`) + saveBar(r);
  // After a change: the areas, the sentence and the bar again, the rest of the panel as it is.
  const permsAgain = (r) => {
    const b = R.panel.body;
    const box = b.querySelector('[data-pp-areas]');
    if (!box) return openRole(r, true);
    box.innerHTML = areasOf(r);
    b.querySelector('[data-pp-access]').innerHTML = accessOf(r);
    if (b.querySelector('[data-pp-policies]')) b.querySelector('[data-pp-policies]').innerHTML = policiesOf(r);
    if (b.querySelector('[data-pp-scripts]')) b.querySelector('[data-pp-scripts]').innerHTML = scriptsOf(r);
    b.querySelector('.pp-short').textContent = shortOf(r);
    b.querySelector('[data-pp-savebar]').outerHTML = saveBar(r);
    R.paint(box);
  };
  const stagePerms = (r) => { rp.edit ||= new Set(permsOf(r)); };
  const settlePerms = (r) => { if (!editChanges(r)) rp.edit = null; };
  const whoTab = (r, as) => {
    const give = r.manage && mine('access.members');
    return `<div class="pp-ptools"><span class="grow"></span>${give ? `<button type="button" class="small primary" data-pp-rgive>${svg('user-plus')}Give this role</button>` : ''}</div>`
      + (as.length ? `<div class="dw-list">${as.map((x) => `<div class="mrow pp-mrow" data-pp-assign="${esc(x.id)}" tabindex="0">${pic(x)}<span class="pp-two"><b>${esc(whoOf(x))}</b><small>${esc(typeOf(x))}${x.m?.reason ? ` · ${esc(x.m.reason)}` : ''}</small></span>`
        + `<span class="pp-two pp-end">${scoped(r) ? ell(whereText(x)) : ''}<small>${x.m?.ends ? (ended(x.m) ? `Ended ${esc(day(x.m.ends))}` : `Until ${esc(day(x.m.ends))}`) : 'No end date'}</small></span></div>`).join('')}</div>`
        : '<p class="muted dw-empty">Nobody has this role.</p>');
  };
  const nameTab = (r) => {
    rp.form ||= formOf(r);
    const f = rp.form;
    const can = !editWhy(r);
    return `<div class="form pp-rform"><label for="pp-rname">Role name</label><input id="pp-rname" maxlength="40" autocomplete="off" value="${esc(f.name)}"${can && r.id !== 'user' ? '' : ' disabled'}>`
      + `<label for="pp-rabout">Description</label><input id="pp-rabout" maxlength="160" autocomplete="off" value="${esc(f.about)}"${can ? '' : ' disabled'}>`
      + `<p class="form-label">Tier</p><div class="seg pp-tier" role="radiogroup" aria-label="Tier">${[0, 1, 2].map((t) => {
        const no = can ? tierWhy(r, t) : editWhy(r);
        return `<button type="button" role="radio" data-pp-tier="${t}" aria-checked="${f.tier === t}" aria-pressed="${f.tier === t}"${no ? ` disabled data-tip="${esc(no)}"` : ''}>${esc(tierName(t))}</button>`;
      }).join('')}</div><p class="hint pp-tier-about">${esc(TIER_ABOUT[f.tier])}</p>`
      + `<p class="form-label">Colour</p><div class="swatches" role="radiogroup" aria-label="Colour">${SWATCHES.map((c) => `<button type="button" role="radio" data-pp-swatch="${c}" data-color="${c}" aria-label="${c}" aria-checked="${same(c, f.color)}"${can ? '' : ' disabled'}></button>`).join('')}</div></div>`
      + (can ? `<div class="pp-rsave"><button type="button" class="link" data-pp-freset${formDirty(r) ? '' : ' hidden'}>Reset</button><button type="button" class="primary small" data-pp-fsave${formDirty(r) ? '' : ' disabled'}>Save changes</button></div>` : '')
      + sec('Sign-in', '<p class="dw-how">MFA is required for every role. Everyone signs in with a password and a code from an authenticator app.</p>')
      + (!r.builtIn && can ? sec('Delete', `<p class="dw-how">Its assignments are removed. Permissions from other roles still apply.</p><button type="button" class="danger" data-pp-rdelete>${svg('trash')}Delete ${esc(r.name)}</button>`) : '');
  };
  const openRole = (r, again = false, tabName = null) => {
    if (!r) { R.panel.close(); return; }
    if (rp.id !== r.id) Object.assign(rp, { id: r.id, tab: 'can', edit: null, lv: null, pol: null, form: null, open: new Set(), find: '' });
    if (tabName) rp.tab = tabName;
    panelOn = { role: r.id };
    const total = allParts().length;
    const can = permsOf(r).size;
    const as = assignments().filter((x) => x.r === r);
    const y = R.panel.body.scrollTop;
    R.panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic pp-rpic" data-color="${esc(r.color)}">${svg('shield')}</span><div class="dw-name"><h2 id="dw-title">${esc(r.name)}</h2>`
      + `<p>${esc(r.about || `${tierName(r.tier)}. ${TIER_SHORT[r.tier]}`)}</p></div>${closeX}</div>`
      + `<div class="dw-bar">${r.manage && mine('access.members') ? qa('data-pp-rgive', 'user-plus', 'Give this role') : ''}`
      + `${R.me().previews ? qa('data-pp-rpreview', 'eye', 'Preview as') : ''}</div>`
      + strip([['Tier', esc(tierName(r.tier))], ['Can', `${can} of ${total}`], ['Can\'t', String(total - can)], ['Assignments', String(as.length)], ['People', r.id === 'user' ? 'Everyone' : String(peopleIn(r))]])
      + `<div class="tabs2 dw-tabs" role="tablist">${[['can', 'Permissions'], ['who', 'Assignments', as.length], ['name', 'Name and tier']].map(([k, l, n]) => `<a role="tab" data-pp-rtab="${k}"${rp.tab === k ? ' aria-current="true"' : ''}>${esc(l)}${n == null ? '' : `<small>${n}</small>`}</a>`).join('')}</div>`
      + `<div class="dw-panel">${rp.tab === 'who' ? whoTab(r, as) : rp.tab === 'name' ? nameTab(r) : canTab(r)}</div>`;
    R.paint(R.panel.body);
    if (!again) R.panel.open('people', `r:${r.id}`);
    else R.panel.body.scrollTop = y;
    markRows();
  };
  const saveRole = async (r, body, said) => {
    try {
      await R.send(`/api/roles/${encodeURIComponent(r.id)}`, { name: r.name, about: r.about || '', color: r.color, permissions: [...permsOf(r)].filter(() => r.id !== 'admin'), ...body });
      R.toast('Saved.', said);
      return true;
    } catch (err) {
      R.toast('Could not save the role.', err.message, { tone: 'warn' });
      return false;
    }
  };

  // --- An assignment or a person in the side panel ---

  const keyOf = (x) => (x.via || (x.kind === 'local' && x.built) ? `p:${x.kind}:${x.name}` : `a:${x.id}`);
  const head = (picHtml, title, sub) => `<div class="dw-head">${picHtml}<div class="dw-name"><h2 id="dw-title">${esc(title)}</h2><p>${esc(sub)}</p></div>`
    + `${closeX}</div>`;
  const gives = (r, where) => {
    if (r.id === 'admin') return '<ul class="does"><li><b>Everything</b><span>The Administrator role has every permission.</span></li></ul>';
    return `<ul class="does">${data.catalog.map((p) => {
      const on = p.actions.filter((a) => r.permissions.includes(a.key));
      return on.length ? `<li><b>${esc(p.name)}</b><span>${esc(on.map((a) => lower(a.name)).join(', '))}${p.key === 'ad' && where ? `. Where: ${esc(where)}` : ''}</span></li>` : '';
    }).join('') || '<li><span>No permissions.</span></li>'}</ul>`;
  };
  let panelOn = null; // what the side panel shows: { role }, { a } or { p }
  const openAssign = (x, again = false) => {
    const r = x.r;
    const m = x.m;
    const why = whyNot(x);
    const reach = reachOf(x);
    const person = ['user', 'local'].includes(x.kind);
    panelOn = { a: x.id };
    R.panel.body.innerHTML = head(pic(x, ' dw-pic'), whoOf(x), `${r.name} · ${tierName(r.tier)}`)
      + `<div class="dw-bar">${R.editButton('data-pp-edit', why)}${qa('data-pp-open-role', 'shield', `Open ${r.name}`)}`
      + (person ? qa('data-pp-open-person', 'user', `Open ${whoOf(x)}`) : '')
      + (why || lastAdmin(x) ? '' : qa('data-pp-remove', 'user-minus', 'Remove assignment')) + '</div>'
      + strip([['Type', esc(typeOf(x))], ['Role', esc(r.name)], ['Tier', esc(tierName(r.tier))], ['Where', esc(whereText(x) || 'Not used')], ['Ends', m?.ends ? (ended(m) ? badge(`Ended ${day(m.ends)}`, 'grey') : esc(day(m.ends))) : 'Never'],
        ['Added by', esc(m?.addedBy || 'Built-in')], ...(m?.added ? [['Added', esc(day(m.added))]] : [])])
      + (m?.reason ? sec('Reason', `<p class="dw-how">${esc(m.reason)}</p>`) : '')
      + (x.built ? sec('Built-in', `<p class="dw-how">${esc(x.built)}. It cannot be removed.</p>`) : '')
      + (ended(m) ? sec('Ended', `<p class="dw-how">This assignment ended on ${esc(day(m.ends))} and no longer gives ${esc(r.name)}. Edit it to set a new end date, or remove it.</p>`) : '')
      + (scoped(r) ? sec('Where', `<p class="dw-how">${esc(m?.scope?.length ? `Its Active Directory tasks work only on what is in ${m.scope.map((o) => o.path).join(', ')}, child OUs included.` : 'Its Active Directory tasks work on every user, group and computer the service account can reach.')}</p>`) : '')
      + sec(`Permissions <small>${r.id === 'admin' ? 'All' : r.permissions.length}</small>`, gives(r, whereText(x)))
      + (reach ? sec(`People <small>${reach.length}</small>`, reach.length ? `<div class="dw-list">${reach.map((p) => `<div class="mrow pp-mrow" data-pp-person="user:${esc(p.username)}" tabindex="0">${pic({ kind: 'user', name: p.username, display: p.name })}`
        + `<span class="pp-two"><b>${esc(p.name || p.username)}</b><small>${esc(p.username)}</small></span><span class="muted">${esc(since(p.lastSignIn))}</span></div>`).join('')}</div>`
        + `<p class="dw-how">${esc(x.kind === 'group' ? `Members of ${whoOf(x)}, including members of nested groups, get ${r.name} when they sign in. People who have not signed in yet are not listed.` : 'People who have signed in.')}</p>`
        : '<p class="muted dw-empty">Nobody it reaches has signed in yet.</p>') : '');
    R.paint(R.panel.body);
    if (!again) R.panel.open('people', keyOf(x));
    markRows();
  };
  const openPerson = (kind, name, again = false) => {
    const x = personOf(kind, name);
    panelOn = { p: `${kind}:${name}` };
    const local = kind === 'local';
    const does = x.got.some((g) => g.r.id === 'admin') ? '<li><b>Everything</b><span>The Administrator role has every permission.</span></li>'
      : data.catalog.map((p) => {
        const on = p.actions.filter((a) => x.can.has(a.key));
        return on.length ? `<li><b>${esc(p.name)}</b><span>${esc(on.map((a) => lower(a.name)).join(', '))}</span></li>` : '';
      }).join('') || '<li><span>No permissions.</span></li>';
    const giveable = mine('access.members') && (local || x.source === 'ad');
    R.panel.body.innerHTML = head(pic({ kind: local ? 'local' : 'user', name, display: x.display }, ' dw-pic'), x.display || name,
      local ? 'Local account' : x.source === 'windows' ? `Windows administrator · ${name.split('\\')[0]}` : `${name}${x.p?.domain ? ` · ${x.p.domain}` : ''}`)
      + '<div class="dw-bar">'
      + (giveable ? qa('data-pp-give-to', 'user-plus', 'Give a role') : '')
      + (local && mine('access.local') ? qa('data-password', 'key', 'New password') + qa('data-remove-account', 'trash', 'Delete account') : '')
      + ((x.p?.mfa || x.p?.mfaReset) && mine('access.mfa') ? qa('data-reset-mfa', 'refresh', 'Reset MFA') : '') + '</div>'
      + strip([['Account type', local ? 'Local account' : x.source === 'windows' ? 'Windows' : 'Active Directory'], ['Highest tier', esc(tierName(x.top))], ['Roles', String(x.got.length)],
        ['Can', `${x.can.size} of ${allParts().length}`], ['MFA', mfaCell(x)], ['Last sign-in', esc(since(x.p?.lastSignIn))]])
      + sec(`Roles <small>${x.got.length}</small>`, `<div class="dw-list">${x.got.map((g) => `<div class="mrow pp-mrow"${g.m ? ` data-pp-assign="${esc(aid(g.r, g.m))}" tabindex="0"` : ''}>`
        + `<span class="pp-two">${named(g.r)}<small>${esc(`${tierName(g.r.tier)} · ${g.how}`)}</small></span>`
        + `<span class="pp-two pp-end">${scoped(g.r) ? ell(whereText({ r: g.r, m: g.m })) : ''}<small>${g.m?.ends ? `Until ${esc(day(g.m.ends))}` : 'No end date'}</small></span></div>`).join('')}</div>`)
      + (data.company && x.p?.signIn ? sec('Sign-in', R.signWith.section(data.company, x)) : '')
      + sec('MFA', `<p class="dw-how">${esc(x.p?.mfa ? `Set up since ${R.when(x.p.mfa)}.` : 'Not set up. Setup is required at the next sign-in.')}</p>`)
      + sec('Effective permissions', `<ul class="does">${does}</ul>`);
    R.paint(R.panel.body);
    if (!again) R.panel.open('people', `p:${kind}:${name}`);
    markRows();
  };
  const openRow = (x) => {
    if (R.panel.is('people') && R.panel.key === keyOf(x)) { R.panel.close(); return; }
    if (x.via) openPerson('user', x.name);
    else if (x.kind === 'local' && x.built) openPerson('local', x.name);
    else openAssign(x);
  };
  const assignOf = (id) => assignments().find((x) => x.id === id);
  // The side panel follows the lists: drawn again as it is now, or closed when what it shows has gone.
  const panelAgain = () => {
    if (!R.panel.is('people') || !panelOn) return;
    if (panelOn.role) {
      const r = role(panelOn.role);
      if (r) openRole(r, true);
      else R.panel.close();
    } else if (panelOn.a) {
      const x = assignOf(panelOn.a);
      if (x) openAssign(x, true);
      else R.panel.close();
    } else {
      const [kind, ...rest] = panelOn.p.split(':');
      openPerson(kind, rest.join(':'), true);
    }
  };

  // --- Removing assignments and roles ---

  const TAKE_OUT = 'Permissions given only by these assignments are removed. Other roles are not affected.';
  const remove = (xs) => {
    const list = xs.filter((x) => !whyNot(x));
    if (!list.length) return;
    const one = list.length === 1 ? list[0] : null;
    sure(one ? `Remove ${whoOf(one)} from ${one.r.name}?` : `Remove ${list.length} assignments?`, TAKE_OUT, 'Remove', async () => {
      let n = 0;
      try {
        for (const x of list) {
          await R.send(`/api/roles/${encodeURIComponent(x.r.id)}/members/remove`, { kind: x.kind, name: x.name });
          n += 1;
          picked.delete(x.id);
        }
        R.toast('Removed.', one ? `${whoOf(one)} no longer has ${one.r.name}.` : `${n} assignments removed.`);
      } catch (err) {
        R.toast(n ? `Removed ${n} of ${list.length}.` : 'Could not remove the assignment.', err.message, { tone: 'warn' });
      }
      refresh();
    });
  };
  const deleteRoles = (rs) => {
    const list = rs.filter((r) => !r.builtIn && r.manage);
    if (!list.length) return;
    sure(list.length === 1 ? `Delete ${list[0].name}?` : `Delete ${list.length} roles?`, 'Their assignments are removed, and the people who had them lose what only these roles give.', 'Delete', async () => {
      try {
        for (const r of list) {
          await R.send(`/api/roles/${encodeURIComponent(r.id)}/delete`);
          pickedRoles.delete(r.id);
        }
        if (R.panel.is('people') && panelOn?.role && list.some((r) => r.id === panelOn.role)) R.panel.close();
        R.toast(list.length === 1 ? 'Role deleted.' : 'Roles deleted.', list.map((r) => r.name).join(', '));
      } catch (err) {
        R.toast('Could not delete the role.', err.message, { tone: 'warn' });
      }
      refresh();
    });
  };
  // Copy role: the New role window, starting from that role.
  const copyRole = (r) => {
    let n = 1;
    const base = `${r.name} copy`;
    while (data.roles.some((x) => same(x.name, n === 1 ? base : `${base} ${n}`))) n++;
    openNew({ name: (n === 1 ? base : `${base} ${n}`).slice(0, 40), from: `role:${r.id}` });
  };
  $('ppl-act').addEventListener('click', () => {
    const xs = [...picked].map(assignOf).filter(Boolean);
    R.actions.open($('ppl-act'), {
      items: [{ act: 'edit', label: 'Edit assignment…', disabled: xs.length !== 1 }, { act: 'clear', label: 'Clear selection' }, '-',
        { act: 'remove', label: 'Remove assignments…', hint: String(xs.length), danger: true }],
      pick: (act) => {
        if (act === 'edit' && xs.length === 1) openGive({ edit: xs[0] });
        else if (act === 'clear') { picked.clear(); drawTab(); }
        else if (act === 'remove') remove(xs);
      },
    });
  });
  $('pp-roles-act').addEventListener('click', () => {
    const rs = [...pickedRoles].map(role).filter(Boolean);
    R.actions.open($('pp-roles-act'), {
      items: [{ act: 'copy', label: 'Copy role…', disabled: rs.length !== 1 }, { act: 'clear', label: 'Clear selection' }, '-', { act: 'delete', label: 'Delete roles…', hint: String(rs.length), danger: true }],
      pick: (act) => {
        if (act === 'copy' && rs.length === 1) copyRole(rs[0]);
        else if (act === 'clear') { pickedRoles.clear(); drawTab(); }
        else if (act === 'delete') deleteRoles(rs);
      },
    });
  });
  // People: how the ticked accounts sign in while company sign-in is on (signwith.js), or a role for one of them.
  $('pp-people-act').addEventListener('click', () => {
    const xs = peopleRows().filter((x) => pickedPeople.has(x.id));
    const can = xs.filter((x) => x.p?.signIn);
    R.actions.open($('pp-people-act'), {
      items: [...(data.company?.change ? [{ act: 'with', label: 'Change sign-in…', disabled: !can.length }] : []),
        { act: 'give', label: 'Give a role…', disabled: xs.length !== 1 || xs[0].source !== 'ad' || !mine('access.members') }, { act: 'clear', label: 'Clear selection' }],
      pick: (act) => {
        if (act === 'with' && can.length) R.signWith.change(data.company, can, () => { pickedPeople.clear(); refresh(); });
        else if (act === 'give' && xs.length === 1) openGive({ who: { kind: 'user', name: xs[0].name, display: xs[0].display } });
        else if (act === 'clear') { pickedPeople.clear(); drawTab(); }
      },
    });
  });
  // Ticks and rows in each list.
  document.getElementById('set-people').addEventListener('change', (e) => {
    const t = e.target.closest('[data-pp-tick], [data-pr-tick], [data-pe-tick]');
    if (t) {
      const [set, id] = t.dataset.ppTick != null ? [picked, t.dataset.ppTick] : t.dataset.peTick != null ? [pickedPeople, t.dataset.peTick] : [pickedRoles, t.dataset.prTick];
      if (t.checked) set.add(id);
      else set.delete(id);
      drawTicks();
      return;
    }
    if (e.target.closest('[data-pp-all]')) {
      [...drawnRows.values()].filter((x) => !whyNot(x)).forEach((x) => (e.target.checked ? picked.add(x.id) : picked.delete(x.id)));
      drawTicks();
    } else if (e.target.closest('[data-pr-all]')) {
      shownRows().filter((r) => !r.builtIn && r.manage && mine('access.roles')).forEach((r) => (e.target.checked ? pickedRoles.add(r.id) : pickedRoles.delete(r.id)));
      drawTicks();
    } else if (e.target.closest('[data-pe-all]')) {
      shownRows().forEach((x) => (e.target.checked ? pickedPeople.add(x.id) : pickedPeople.delete(x.id)));
      drawTicks();
    }
  });
  const rowOpen = (el) => {
    if (el.dataset.ppRow) { const x = drawnRows.get(el.dataset.ppRow); if (x) openRow(x); return; }
    if (el.dataset.ppRrow) {
      if (R.panel.shows('people', `r:${el.dataset.ppRrow}`)) R.panel.close();
      else openRole(role(el.dataset.ppRrow));
      return;
    }
    if (el.dataset.ppPerson) {
      if (R.panel.shows('people', `p:${el.dataset.ppPerson}`)) { R.panel.close(); return; }
      const [kind, ...n] = el.dataset.ppPerson.split(':');
      openPerson(kind, n.join(':'));
    }
  };
  document.getElementById('set-people').addEventListener('click', (e) => {
    if (e.target.closest('.tk, button, a, input')) return;
    const el = e.target.closest('[data-pp-row], [data-pp-rrow], [data-pp-person]');
    if (el) rowOpen(el);
  });
  document.getElementById('set-people').addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && e.target.matches('[data-pp-row], [data-pp-rrow], [data-pp-person]')) rowOpen(e.target);
  });
  $('ppl-expand').checked = expand;
  $('ppl-expand').addEventListener('change', (e) => {
    expand = e.target.checked;
    try { localStorage.setItem(EXPAND, expand ? '1' : '0'); } catch { /* not kept, then */ }
    drawTab();
  });
  // A view under the open list.
  $('pp-nav').addEventListener('click', (e) => {
    const v = e.target.closest('[data-ppview]');
    if (!v) return;
    e.preventDefault();
    view[tab] = v.dataset.ppview;
    drawTab();
  });

  // Clicks in the side panel.
  R.panel.el.addEventListener('click', async (e) => {
    if (!R.panel.is('people') || !panelOn) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    // A role.
    if (panelOn.role) {
      const r = role(panelOn.role);
      if (!r) return;
      if (on('data-pp-rtab')) { rp.tab = on('data-pp-rtab').dataset.ppRtab; openRole(r, true); return; }
      if (on('data-pp-aopen')) {
        const k = on('data-pp-aopen').dataset.ppAopen;
        if (!(rp.find || '').trim()) { if (rp.open.has(k)) rp.open.delete(k); else rp.open.add(k); }
        permsAgain(r);
        return;
      }
      const lvb = on('data-pp-lv');
      if (lvb && !lvb.disabled) {
        const p = data.catalog.find((x) => x.key === lvb.dataset.ppLv);
        levelMenu(lvb, p, hasNow(r), (act) => {
          if (act === 'pick') rp.open.add(p.key);
          else {
            stagePerms(r);
            levelTo(rp.edit, p, act);
            settlePerms(r);
          }
          permsAgain(r);
        });
        return;
      }
      const glv = on('data-pp-glv');
      if (glv && !glv.disabled) {
        groupMenu(glv, glv.dataset.ppGlv, lvNow(r), (next) => askServers(r.name, lvNow(r), next, () => {
          rp.lv = next;
          if (!lvChanges(r)) rp.lv = null;
          permsAgain(r);
        }));
        return;
      }
      const plv = on('data-pp-plv');
      if (plv && !plv.disabled) {
        policyMenu(plv, plv.dataset.ppPlv, polNow(r), (next) => {
          rp.pol = next;
          if (!polChanges(r)) rp.pol = null;
          permsAgain(r);
        });
        return;
      }
      const slv = on('data-pp-slv');
      if (slv && !slv.disabled) {
        scriptMenu(slv, slv.dataset.ppSlv, scrNow(r), (next) => {
          rp.scr = next;
          if (!scrChanges(r)) rp.scr = null;
          permsAgain(r);
        });
        return;
      }
      // A script of its own: the scripts that follow their categories, by category. The cross puts one back for every role.
      const sown = on('data-pp-sown');
      if (sown) {
        R.actions.open(sown, { items: scr.categories.flatMap((c) => { const free = scr.scripts.filter((s) => !s.own && s.categories[0] === c.name);
          return free.length ? [{ act: '', label: c.name, disabled: true }, ...free.map((s) => ({ act: s.id, label: s.name }))] : []; }), pick: (id) => id && scriptOwn(r, id, true) });
        return;
      }
      const sback = on('data-pp-sback');
      if (sback) {
        const s = scr.scripts.find((x) => x.id === sback.dataset.ppSback);
        sure(`Put ${s.name} back to its categories?`, `Every role runs it again as ${R.listed(s.categories)} ${s.categories.length > 1 ? 'give' : 'gives'} it, and its own levels are gone.`, 'Put back', () => scriptOwn(r, s.id, false));
        return;
      }
      if (on('data-pp-ecancel')) { rp.edit = null; rp.lv = null; rp.pol = null; rp.scr = null; permsAgain(r); return; }
      if (on('data-pp-esave') && (rp.edit || rp.lv || rp.pol || rp.scr)) {
        const n = editChanges(r);
        const body = { ...(rp.edit ? { permissions: [...rp.edit] } : {}), ...(rp.lv ? { levels: rp.lv.levels, newGroups: rp.lv.newGroups } : {}), ...(rp.pol ? { policies: rp.pol.policies, newPolicies: rp.pol.newPolicies } : {}),
          ...(rp.scr ? { scriptCategories: rp.scr.cats, scriptDefault: rp.scr.def, scriptOwn: rp.scr.own } : {}) };
        if (await saveRole(r, body, `${r.name}: ${plural(n, 'change', 'changes')} saved.`)) {
          rp.edit = null;
          rp.lv = null;
          rp.pol = null;
          rp.scr = null;
          await scriptsAgain(); // their own level for a script may be what they just changed
          await R.groups?.again();
          await R.policies?.again(); // their own level for a policy may be what they just changed
          await refresh();
        }
        return;
      }
      if (on('data-pp-rgive')) { openGive({ role: r.id }); return; }
      if (on('data-pp-rpreview')) {
        R.previewAs(`role:${r.id}`, '#overview');
        return;
      }
      const tier = on('data-pp-tier');
      if (tier && !tier.disabled) { rp.form.tier = Number(tier.dataset.ppTier); openRole(r, true); return; }
      const sw = on('data-pp-swatch');
      if (sw && !sw.disabled) { rp.form.color = sw.dataset.ppSwatch; openRole(r, true); return; }
      if (on('data-pp-freset')) { rp.form = null; openRole(r, true); return; }
      if (on('data-pp-fsave') && rp.form) {
        const f = rp.form;
        if (await saveRole(r, { name: f.name, about: f.about, color: f.color, ...(f.tier !== r.tier ? { tier: f.tier } : {}) }, `${f.name} is saved.`)) { rp.form = null; await refresh(); }
        return;
      }
      if (on('data-pp-rdelete')) { deleteRoles([r]); return; }
    }
    const x = panelOn.a ? assignOf(panelOn.a) : null;
    const [pk, ...pn] = panelOn.p ? panelOn.p.split(':') : [];
    const pname = pn.join(':');
    if (on('data-pp-edit') && x && !whyNot(x)) openGive({ edit: x });
    else if (on('data-pp-remove') && x) remove([x]);
    else if (on('data-pp-open-role') && x) openRole(x.r, false, 'can');
    else if (on('data-pp-open-person') && x) openPerson(x.kind, x.name);
    else if (on('data-pp-person')) { const [k, ...n] = on('data-pp-person').dataset.ppPerson.split(':'); openPerson(k, n.join(':')); }
    else if (on('data-pp-assign')) { const a = assignOf(on('data-pp-assign').dataset.ppAssign); if (a) openAssign(a); }
    else if (on('data-pp-give-to') && pk) {
      const who = personOf(pk, pname);
      openGive({ who: { kind: pk, name: pname, display: who.display } });
    } else if (on('data-reset-mfa') && pk) {
      const who = personOf(pk, pname);
      sure(`Reset MFA for ${who.display || pname}?`, 'Their current authenticator app stops working. You receive a one-time code to give them, which they enter with their password to set up MFA on a new device.', 'Reset MFA', async () => {
        try {
          const given = await R.send('/api/mfa/reset', { source: who.source, username: pname });
          problem('');
          refresh();
          // Shown once: the server keeps only its hash.
          sure(`One-time code for ${who.display || pname}`, `They enter this code after their password at the next sign-in to set up MFA again. The code works once, expires in ${given.hours} hours and is not shown again.`,
            'Done', null, { code: given.code, safe: true, info: true });
        } catch (err) {
          R.toast('Could not reset MFA.', err.message, { tone: 'warn' });
          refresh();
        }
      });
    } else if (on('data-password') && pk === 'local') {
      $('password-lead').textContent = `For the local account ${pname}. All of its sessions are signed out.`;
      $('pw-new').value = '';
      $('pw-problem').hidden = true;
      $('password-dialog').dataset.user = pname;
      $('password-dialog').showModal();
    } else if (on('data-remove-account') && pk === 'local') {
      sure(`Delete the local account ${pname}?`, 'All of its sessions are signed out immediately, and its assignments are removed.', 'Delete account', async () => {
        try {
          await R.send(`/api/accounts/${encodeURIComponent(pname)}/remove`);
          R.panel.close();
          R.toast('Account deleted.', `${pname} can no longer sign in.`);
        } catch (err) {
          R.toast('Could not delete the account.', err.message, { tone: 'warn' });
        }
        refresh();
      });
    }
  });
  R.panel.el.addEventListener('change', (e) => {
    if (!R.panel.is('people') || !panelOn?.role) return;
    const s = e.target.closest('[data-pp-perm]');
    const r = role(panelOn.role);
    if (!s || !r || editWhy(r)) return;
    stagePerms(r);
    if (s.checked) rp.edit.add(s.dataset.ppPerm);
    else rp.edit.delete(s.dataset.ppPerm);
    withNeeds(rp.edit, s.dataset.ppPerm, s.checked);
    settlePerms(r);
    permsAgain(r);
  });
  R.panel.el.addEventListener('input', (e) => {
    if (!R.panel.is('people') || !panelOn?.role) return;
    if (e.target.matches('[data-pp-pfind]')) {
      rp.find = e.target.value;
      const r = role(panelOn.role);
      if (r) R.panel.body.querySelector('[data-pp-areas]').innerHTML = areasOf(r);
      return;
    }
    if (!rp.form) return;
    if (e.target.id === 'pp-rname') rp.form.name = e.target.value;
    else if (e.target.id === 'pp-rabout') rp.form.about = e.target.value;
    else return;
    const r = role(panelOn.role);
    const dirty = formDirty(r);
    R.panel.body.querySelector('[data-pp-fsave]')?.toggleAttribute('disabled', !dirty);
    R.panel.body.querySelector('[data-pp-freset]')?.toggleAttribute('hidden', !dirty);
  });
  // The box in a person's Sign-in part: changed there and then. A change that was not made puts the box back.
  R.panel.el.addEventListener('change', async (e) => {
    const box = e.target.closest('[data-sw-way]');
    if (!box || !R.panel.is('people') || !panelOn?.p) return;
    const [kind, ...n] = panelOn.p.split(':');
    const x = personOf(kind, n.join(':'));
    try {
      await R.signWith.set(data.company, [x], box.value);
    } catch (err) {
      box.value = x.p.signIn;
      if (!err.cancelled) R.toast('Could not change the sign-in.', err.message, { tone: 'warn' });
    }
    box.blur();
    refresh();
  });
  R.panel.el.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter' || !R.panel.is('people')) return;
    if (e.target.matches('[data-pp-person], [data-pp-assign]')) e.target.click();
  });
  $('pw-cancel').addEventListener('click', () => $('password-dialog').close());
  $('pw-save').addEventListener('click', async () => {
    try {
      await R.send(`/api/accounts/${encodeURIComponent($('password-dialog').dataset.user)}/password`, { password: $('pw-new').value });
      $('password-dialog').close();
      R.toast('Password changed.', 'All of its sessions are signed out.');
    } catch (err) {
      say('pw-problem', err.message);
    }
  });

  // --- Give a role, or change an assignment ---

  // The OUs to pick from, once asked for, with the problem when they can't be listed.
  let ous = null;
  const askOus = async () => {
    if (ous) return;
    ous = { list: [], loading: true };
    try {
      ous = { list: mine('ad.view') ? await R.get('/api/ad/places') : [] };
    } catch (err) {
      ous = { list: [], problem: err.message };
    }
    if ($('give-dialog').open) drawGive();
  };
  const pathOf = (dn) => data.roles.flatMap((r) => [...r.scope, ...r.members.flatMap((m) => m.scope || [])]).find((s) => same(s.dn, dn))?.path
    || ous?.list?.find((p) => same(p.dn, dn))?.path
    || dn.split(/(?<!\\),/).filter((p) => !/^DC=/i.test(p)).map((p) => p.slice(p.indexOf('=') + 1)).reverse().join(' / ') || dn;
  const under = (dn, top) => same(dn, top) || dn.toLowerCase().endsWith(`,${top.toLowerCase()}`);
  const tidy = (dns) => dns.filter((dn, i) => !dns.some((o, k) => k !== i && under(dn, o) && !same(dn, o)) && dns.findIndex((o) => same(o, dn)) === i);
  const isoDay = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

  let gv = null; // { edit, who, role, w, ous, e, date }
  const openGive = ({ who = null, role: rid = '', edit = null } = {}) => {
    if (!mine('access.members')) return;
    const m = edit?.m;
    gv = edit
      ? { edit, who: { kind: edit.kind, name: edit.name, display: edit.display }, role: edit.r.id, w: m.scope?.length ? 'ous' : 'all', ous: (m.scope || []).map((s) => s.dn),
        e: m.ends ? 'date' : 'never', date: isoDay(m.ends && !ended(m) ? new Date(m.ends) : new Date(Date.now() + 30 * DAY)) }
      : { edit: null, who, role: rid, w: 'all', ous: [], e: 'never', date: isoDay(new Date(Date.now() + 30 * DAY)) };
    $('give-title').textContent = edit ? 'Change the assignment' : 'Give a role';
    $('give-lead').textContent = edit ? `${whoOf(edit)} has ${edit.r.name}. Change where it works, when it ends and why.`
      : 'Choose who gets the role, which role, where in Active Directory it works, and when it ends.';
    $('gv-go').textContent = edit ? 'Save' : 'Give role';
    $('gv-who-row').hidden = !!edit;
    $('gv-role-row').hidden = !!edit;
    $('gv-reason').value = m?.reason || '';
    $('gv-find').value = '';
    $('gv-drop').hidden = true;
    $('gv-problem').hidden = true;
    drawGive();
    $('give-dialog').showModal();
    if (!edit && !who) $('gv-find').focus();
    if (mine('ad.view')) askOus();
  };
  const hasDirect = (r, who) => r.members.some((m) => m.kind === who.kind && same(m.name, who.name));
  const whyRole = (r) => {
    const who = gv.who;
    if (!r.manage) return `Only someone in a higher tier than ${r.name} can give it.`;
    if (who && hasDirect(r, who)) return `${whoOf(who)} already has ${r.name}.`;
    if (who?.kind === 'local' && r.id === 'user') return 'Local accounts always have User.';
    return '';
  };
  const drawGive = () => {
    const who = gv.who;
    $('gv-who').innerHTML = who ? `<div class="pp-picked">${pic(who)}<span class="pp-two"><b>${esc(whoOf(who))}</b><small>${esc(KIND[who.kind])}${who.kind === 'user' && who.display ? ` · ${esc(who.name)}` : ''}</small></span>`
      + `<button type="button" class="icon" data-gv-clear data-tip="Clear" aria-label="Clear">${svg('x')}</button></div>` : '';
    $('gv-adder').hidden = !!who;
    $('gv-roles').innerHTML = [0, 1, 2].map((t) => data.roles.filter((r) => r.tier === t).map((r) => {
      const off = whyRole(r);
      if (off && gv.role === r.id && !gv.edit) gv.role = '';
      return `<label class="pp-ropt${off ? ' off' : ''}"${off ? ` data-tip="${esc(off)}"` : ''} data-color="${esc(r.color)}"><input type="radio" name="gv-role" value="${esc(r.id)}"${gv.role === r.id ? ' checked' : ''}${off ? ' disabled' : ''}>`
        + `<b>${esc(r.name)}</b><span class="pp-rtier">${esc(tierName(r.tier))}</span><span class="pp-rn">${r.id === 'admin' ? 'Every permission' : plural(r.permissions.length, 'permission', 'permissions')}</span></label>`;
    }).join('')).join('');
    const r = gv.role ? role(gv.role) : null;
    const left = (ous?.list || []).filter((p) => !gv.ous.some((dn) => same(dn, p.dn)));
    const root = (ous?.list || [])[0]?.dn.split(/(?<!\\),/).filter((p) => /^DC=/i.test(p)).join(',');
    $('gv-where').innerHTML = !r ? '<p class="pp-fh">Select a role first.</p>'
      : r.id === 'admin' ? '<p class="pp-fh">Administrator works on everything, so Where does not apply.</p>'
        : !scoped(r) ? `<p class="pp-fh">${esc(r.name)} has no Active Directory tasks, so Where does not apply.</p>`
          : `<div class="seg pp-seg"><button type="button" data-gv-w="all" aria-pressed="${gv.w === 'all'}">Entire domain</button><button type="button" data-gv-w="ous" aria-pressed="${gv.w === 'ous'}">Only these OUs</button></div>`
            + (gv.w === 'ous' ? `<div class="ou-row pp-ourow"><select id="gv-ou" aria-label="Add an OU"><option value="">${ous?.loading ? 'Reading OUs…' : 'Add an OU…'}</option>`
              + (root ? `<option value="${esc(root)}" data-fixed="Select an OU. For everything, select Entire domain.">${esc(root.split(',').map((p) => p.slice(3)).join('.'))}</option>` : '')
              + left.map((p) => `<option value="${esc(p.dn)}">${esc(p.path || p.name)}</option>`).join('')
              + `</select><button type="button" data-browse-ou="gv-ou"${left.length ? '' : ' disabled'}>${svg('folder')}Browse…</button></div>`
              + `<div class="scope-ous pp-ous">${gv.ous.map((dn) => `<span class="gchip" data-tip="${esc(dn)}">${svg('folder')}${esc(pathOf(dn))}<button type="button" class="chip-x" data-gv-oux="${esc(dn)}" aria-label="${esc(`Remove ${pathOf(dn)}`)}">${svg('x')}</button></span>`).join('')
                || '<span class="pp-fh">Add at least one OU. Child OUs are included.</span>'}</div>` : '')
            + (ous?.problem ? `<p class="pp-fh">Could not list OUs: ${esc(ous.problem)}</p>` : '')
            + `<p class="pp-fh">${gv.w === 'all' ? 'Its Active Directory tasks work on every user, group and computer the service account can reach.' : 'Its Active Directory tasks work only on what is in these OUs.'}</p>`;
    $('gv-ends').innerHTML = `<div class="seg pp-seg"><button type="button" data-gv-e="never" aria-pressed="${gv.e === 'never'}">Never</button><button type="button" data-gv-e="date" aria-pressed="${gv.e === 'date'}">On a date</button></div>`
      + (gv.e === 'date' ? `<input type="date" class="pp-input pp-date" id="gv-date" value="${gv.date}" min="${isoDay(new Date())}" max="${isoDay(new Date(Date.now() + 5 * 365 * DAY))}" aria-label="Ends on">` : '')
      + `<p class="pp-fh">${gv.e === 'date' ? 'The assignment stops working at the end of that day. The activity log records it.' : 'The assignment stays until someone removes it.'}</p>`;
    R.paint($('give-dialog'));
    sumGive();
  };
  const placesOf = (r) => (r && scoped(r) && gv.w === 'ous' ? [...gv.ous] : []);
  const endsOf = () => (gv.e === 'date' && gv.date ? new Date(`${gv.date}T23:59:59`).toISOString() : null);
  const sumGive = () => {
    const r = gv.role ? role(gv.role) : null;
    const okWhere = !r || !scoped(r) || gv.w === 'all' || gv.ous.length;
    $('gv-go').disabled = !(gv.who && r && okWhere && (gv.e === 'never' || gv.date));
    const box = $('gv-sum');
    box.hidden = !(gv.who && r);
    if (box.hidden) return;
    const where = scoped(r) ? ` in ${gv.w === 'all' ? 'the entire domain' : gv.ous.length ? gv.ous.map(pathOf).join(', ') : '…'}` : '';
    box.innerHTML = `${svg('info')}<span><b>${esc(whoOf(gv.who))}</b> ${gv.edit ? 'keeps' : 'gets'} <b>${esc(r.name)}</b>${esc(where)}${gv.e === 'date' && gv.date ? ` until ${esc(day(`${gv.date}T12:00`))}` : ''}.`
      + `${gv.who.kind === 'group' ? ` Everyone in ${esc(whoOf(gv.who))}, including nested groups, gets it when they sign in.` : ''}</span>`;
  };
  R.dropdown($('gv-adder'), {
    find: async (text) => {
      const found = await search(text);
      return { items: found.entries, note: found.problem };
    },
    draw: (e, i) => entry(e, ` data-pick="${i}"`),
    pick: (x) => {
      gv.who = { kind: x.kind, name: x.name, display: x.display };
      drawGive();
    },
  });
  $('give-dialog').addEventListener('click', (e) => {
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (on('data-gv-clear')) { gv.who = null; drawGive(); $('gv-find').focus(); return; }
    if (on('data-gv-w')) { gv.w = on('data-gv-w').dataset.gvW; drawGive(); return; }
    if (on('data-gv-e')) { gv.e = on('data-gv-e').dataset.gvE; drawGive(); return; }
    if (on('data-gv-oux')) { gv.ous = gv.ous.filter((dn) => !same(dn, on('data-gv-oux').dataset.gvOux)); drawGive(); }
  });
  $('give-dialog').addEventListener('change', (e) => {
    if (e.target.name === 'gv-role') { gv.role = e.target.value; drawGive(); return; }
    if (e.target.id === 'gv-ou' && e.target.value) {
      const o = e.target.selectedOptions[0];
      if (!o?.dataset.fixed) gv.ous = tidy([...gv.ous, e.target.value]);
      drawGive();
      return;
    }
    if (e.target.id === 'gv-date') { gv.date = e.target.value; sumGive(); }
  });
  $('give-dialog').addEventListener('input', (e) => {
    if (e.target.id === 'gv-date') { gv.date = e.target.value; sumGive(); }
  });
  $('gv-cancel').addEventListener('click', () => $('give-dialog').close());
  $('gv-go').addEventListener('click', async () => {
    const r = role(gv.role);
    if (!r || !gv.who) return;
    const body = { kind: gv.who.kind, name: gv.who.name, display: gv.who.display, scope: placesOf(r), ends: endsOf(), reason: $('gv-reason').value.trim() || null };
    R.doing($('gv-go'), 'Saving');
    try {
      await R.send(`/api/roles/${encodeURIComponent(r.id)}/members${gv.edit ? '/edit' : ''}`, body);
      R.doing($('gv-go'));
      $('give-dialog').close();
      const where = scoped(r) && body.scope.length ? ` in ${body.scope.map(pathOf).join(', ')}` : '';
      const until = body.ends ? ` until ${day(body.ends)}` : '';
      R.toast(gv.edit ? 'Assignment saved.' : 'Role given.', `${whoOf(gv.who)} has ${r.name}${where}${until}.`);
      const id = aid(r, { kind: gv.who.kind, name: gv.who.kind === 'everyone' ? 'ad' : gv.who.name });
      if (!gv.edit) came.set(id, Date.now());
      await refresh();
      const x = assignOf(id);
      if (x && (gv.edit || !R.panel.is('people'))) openAssign(x, R.panel.is('people') && R.panel.key === keyOf(x));
    } catch (err) {
      R.doing($('gv-go'));
      say('gv-problem', err.message);
      sumGive();
    }
  });
  $('ppl-give').addEventListener('click', () => openGive());

  // Searching groups, people and local accounts, for Give a role.
  const search = async (text) => {
    const found = await R.get(`/api/roles/search?q=${encodeURIComponent(text)}`);
    // When the domain can't be searched, what's typed can still be given as a group or a person.
    if (found.problem && text) {
      found.entries.push({ kind: 'group', name: text, display: null, description: `Add group ${text} as entered` },
        { kind: 'user', name: text, display: null, description: `Add user ${text} as entered` });
    }
    return found;
  };
  const entry = (e, attrs) => R.option(attrs, `<span class="pic ${e.kind}">${e.kind === 'user' && e.display ? esc(initials(e.display)) : svg(ICON[e.kind])}</span>`,
    e.display || e.name, e.kind === 'user' && e.display ? `${e.name}${e.description ? ` · ${e.description}` : ''}` : e.description || KIND[e.kind]);

  // --- New local account, new role, Preview as ---

  $('ppl-local').addEventListener('click', () => {
    $('pd-user').value = '';
    $('pd-password').value = '';
    $('pd-problem').hidden = true;
    $('local-dialog').showModal();
    $('pd-user').focus();
  });
  $('pd-cancel').addEventListener('click', () => $('local-dialog').close());
  $('pd-go').addEventListener('click', async () => {
    const name = $('pd-user').value.trim();
    try {
      await R.send('/api/accounts', { username: name, password: $('pd-password').value, roles: [] });
      $('local-dialog').close();
      R.toast('Account created.', `${name} can sign in with the User role. Give it more roles here.`);
      await refresh();
      openPerson('local', name);
    } catch (err) {
      say('pd-problem', err.message);
    }
  });
  // --- New role: a blank role, a template or a copy of a role down the left; the whole role at the right, made in the tier under the maker's own on Create role ---
  // NinjaOne's blank and full roles, and Datto's Tier 1 Helpdesk, Internal IT and Account Manager, in Rabbid Lab's permissions.
  const TEMPLATES = [
    // acc: its level in the groups of computers, and what groups made later start with. None of it: no computers.
    // pol: its level for every device policy there is, and for the ones made later. None of it: no policies.
    // scr: its level for every script category. None of it: no scripts.
    { id: 'none', name: 'New role', about: 'Blank. Nothing is turned on.', keys: () => [] },
    { id: 'help', name: 'Help desk', about: 'First-line support: resets passwords, looks at a workstation, runs scripts on it. No command line, files or registry.',
      keys: () => ['overview.view', 'links.view', 'sensors.view', 'alerts.banner', 'seats.view', 'seats.processes', 'seats.screen', 'ad.view', 'ad.password'], acc: { workstations: 2 }, scr: 1 },
    { id: 'it', name: 'IT staff', about: 'Day-to-day administration: every tool on a computer, and users and groups. No roles, settings, script editing or new computers.',
      keys: () => ['overview.view', 'links.view', 'sensors.view', 'alerts.banner', 'network.view', 'seats.view', 'seats.wmi', 'seats.actions', 'seats.printers', 'seats.processes', 'seats.services',
        'seats.events', 'seats.shell', 'seats.files', 'seats.registry', 'seats.drives', 'seats.screen', 'seats.installs', 'ad.view', 'ad.create', 'ad.password', 'ad.enable',
        'ad.groups', 'ad.change', 'ad.delete', 'gpo.view', 'gpo.link', 'windows.view'], acc: { servers: 2, dcs: 1, workstations: 3 }, pol: 1, scr: 1 },
    { id: 'read', name: 'Read-only', about: 'For an auditor or a manager: sees every page, changes nothing.', keys: () => data.catalog.flatMap(viewOf), acc: { servers: 1, workstations: 1 }, accNew: 1, pol: 1 },
    { id: 'all', name: 'Everything', about: 'Every permission your roles let you give. Turn off what it should not do.', keys: () => allParts(), acc: { servers: 4, workstations: 4 }, accNew: 4, pol: 3, scr: 4 },
  ];
  let nr = null; // the role being made, while the window is open
  const nrSource = (id) => (id.startsWith('role:') ? role(id.slice(5)) : TEMPLATES.find((t) => t.id === id));
  const nrKeys = (id) => {
    const s = nrSource(id);
    const known = new Set(allParts());
    return new Set((s.keys ? s.keys() : [...permsOf(s)]).filter((k) => known.has(k) && mine(k)));
  };
  const nrLoad = (id) => {
    const was = nr.from ? nrSource(nr.from) : null;
    const s = nrSource(id);
    nr.from = id;
    nr.perms = nrKeys(id);
    // Its levels in the groups come along, none above the maker's own in a group.
    const acc = s.keys ? { levels: s.acc || {}, newGroups: s.accNew || 0 } : lvOf(s);
    nr.x = { levels: Object.fromEntries(Object.entries(acc.levels).filter(([k]) => R.groups?.find(k)).map(([k, v]) => [k, Math.min(v, R.groups.find(k).mine)])), newGroups: Math.min(acc.newGroups, data.me.newGroups) };
    // And its levels for the device policies, none above the maker's own for one.
    const from = s.keys ? { policies: {}, newPolicies: s.pol || 0 } : polOf(s);
    nr.pol = { policies: Object.fromEntries(pols().map((p) => [p.id, Math.min(polIn(from, p), p.mine)])), newPolicies: Math.min(from.newPolicies, data.me.newPolicies) };
    // And its levels for scripts, none above the maker's own for a category or a script.
    const fromS = s.keys ? { cats: {}, def: s.scr || 0, own: {} } : scrOf(s);
    const capS = (list, key, n) => Math.min(n, list?.find((y) => (y.name ?? y.id) === key)?.mine ?? 0);
    nr.scr = { cats: Object.fromEntries(Object.entries(fromS.cats).map(([c, n]) => [c, capS(scr?.categories, c, n)])), def: Math.min(fromS.def, scr?.mine ?? 0),
      own: Object.fromEntries(Object.entries(fromS.own).map(([id, n]) => [id, capS(scr?.scripts, id, n)])) };
    // The description follows what it starts from until it is typed over.
    if (!nr.about || (was && nr.about === (was.about || ''))) nr.about = id === 'none' ? '' : s.about || '';
  };
  const nrTaken = () => data.roles.some((r) => same(r.name, nr.name.trim()));
  const nrList = () => {
    const q = nr.ffind.trim().toLowerCase();
    const has = (...t) => !q || t.join(' ').toLowerCase().includes(q);
    const total = allParts().length;
    const line = (id, name, about, n) => `<button type="button" class="nr-src" data-nr-from="${esc(id)}" aria-pressed="${nr.from === id}"><span class="nr-line"><b>${esc(name)}</b><i>${n} of ${total}</i></span><small>${esc(about)}</small></button>`;
    const [blank, ...rest] = TEMPLATES;
    const ts = rest.filter((t) => has(t.name, t.about));
    const rs = data.roles.filter((r) => r.id !== 'admin' && has(r.name, r.about || ''));
    return (has(blank.name, blank.about, 'empty') ? line(blank.id, blank.name, blank.about, 0) : '')
      + (ts.length ? `<p class="nr-h">A template</p>${ts.map((t) => line(t.id, t.name, t.about, nrKeys(t.id).size)).join('')}` : '')
      + (rs.length ? `<p class="nr-h">A copy of a role</p>${rs.map((r) => line(`role:${r.id}`, r.name, r.about || 'As it is now.', nrKeys(`role:${r.id}`).size)).join('')}` : '')
      || `<p class="muted dw-empty">No template or role has "${esc(nr.ffind.trim())}" in its name or description.</p>`;
  };
  const nrAreas = () => areasView({ at: 'nr', has: (k) => nr.perms.has(k), was: (k) => nr.perms.has(k), open: nr.open, find: nr.find, why: '', tier: 0 });
  const nrDraw = () => {
    $('nr-list').innerHTML = nrList();
    $('nr-areas').innerHTML = nrAreas();
    $('nr-access').innerHTML = accessView({ at: 'nr', x: nr.x, was: null, why: '' });
    $('nr-policies').innerHTML = policyView({ at: 'nr', x: nr.pol, was: null, why: '' });
    $('nr-scripts').innerHTML = scriptView({ at: 'nr', x: nr.scr, was: null, why: '', manage: false });
    $('nr-short').textContent = sentence(nr.name.trim() || 'This role', (k) => nr.perms.has(k));
    $('nr-colors').querySelectorAll('[data-nr-color]').forEach((b) => b.setAttribute('aria-checked', String(same(b.dataset.nrColor, nr.color))));
    const s = nr.from && nrSource(nr.from);
    $('nr-sum').textContent = `${nr.perms.size} of ${allParts().length} things${nr.from === 'none' ? ' · started blank' : s ? ` · started from ${nr.from.startsWith('role:') ? `a copy of ${s.name}` : s.name}` : ''}`;
    $('nr-create').disabled = !nr.name.trim() || nrTaken();
    say('nr-problem', nr.name.trim() && nrTaken() ? `A role called ${nr.name.trim()} already exists.` : '');
    R.paint($('newrole-dialog'));
  };
  const openNew = (start = {}) => {
    nr = { name: start.name || '', about: '', color: SWATCHES[(data.roles.length * 3) % SWATCHES.length], from: '', perms: new Set(), x: { levels: {}, newGroups: 0 }, pol: { policies: {}, newPolicies: 0 }, scr: { cats: {}, def: 0, own: {} }, open: new Set(), ffind: '', find: '' };
    nrLoad(start.from || 'none');
    $('nr-name').value = nr.name;
    $('nr-about').value = nr.about;
    $('nr-ffind').value = '';
    $('nr-pfind').value = '';
    $('nr-colors').innerHTML = SWATCHES.map((c) => `<button type="button" role="radio" data-nr-color="${c}" data-color="${c}" aria-label="${c}"></button>`).join('');
    nrDraw();
    $('newrole-dialog').showModal();
    $('nr-name').focus();
  };
  $('role-new').addEventListener('click', () => openNew());
  // The groups of computers arrived or changed (groups.js): the list and an open role name them.
  document.addEventListener('rabbidlab:groups', () => {
    if (!here || !data) return;
    drawTab();
    if (panelOn?.role && R.panel.is('people') && !rp.edit && !rp.lv && !rp.pol && !rp.scr) openRole(role(panelOn.role), true);
  });
  // The device policies arrived or changed (policies.js): an open role names them.
  document.addEventListener('rabbidlab:policies', () => {
    if (!here || !data) return;
    if (panelOn?.role && R.panel.is('people') && !rp.edit && !rp.lv && !rp.pol && !rp.scr) openRole(role(panelOn.role), true);
  });
  $('nr-cancel').addEventListener('click', () => $('newrole-dialog').close());
  $('newrole-dialog').addEventListener('input', (e) => {
    if (!nr) return;
    const t = e.target;
    if (t.id === 'nr-name') { nr.name = t.value; nrDraw(); }
    if (t.id === 'nr-about') nr.about = t.value;
    // A find box redraws only its own list, so it keeps the focus.
    if (t.id === 'nr-ffind') { nr.ffind = t.value; $('nr-list').innerHTML = nrList(); }
    if (t.id === 'nr-pfind') { nr.find = t.value; $('nr-areas').innerHTML = nrAreas(); }
  });
  $('newrole-dialog').addEventListener('change', (e) => {
    const s = e.target.closest('[data-nr-perm]');
    if (!s || !nr) return;
    if (s.checked) nr.perms.add(s.dataset.nrPerm);
    else nr.perms.delete(s.dataset.nrPerm);
    withNeeds(nr.perms, s.dataset.nrPerm, s.checked);

    nrDraw();
  });
  $('newrole-dialog').addEventListener('click', async (e) => {
    if (!nr) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (on('data-nr-from')) {
      nrLoad(on('data-nr-from').dataset.nrFrom);
      $('nr-about').value = nr.about;
      nrDraw();
      return;
    }
    if (on('data-nr-color')) { nr.color = on('data-nr-color').dataset.nrColor; nrDraw(); return; }
    if (on('data-nr-aopen')) {
      const k = on('data-nr-aopen').dataset.nrAopen;
      if (!nr.find.trim()) { if (nr.open.has(k)) nr.open.delete(k); else nr.open.add(k); }
      $('nr-areas').innerHTML = nrAreas();
      return;
    }
    const glv = on('data-nr-glv');
    if (glv && !glv.disabled) {
      groupMenu(glv, glv.dataset.nrGlv, nr.x, (next) => askServers(nr.name.trim() || 'this role', nr.x, next, () => { nr.x = next; nrDraw(); }));
      return;
    }
    const plv = on('data-nr-plv');
    if (plv && !plv.disabled) {
      policyMenu(plv, plv.dataset.nrPlv, nr.pol, (next) => { nr.pol = next; nrDraw(); });
      return;
    }
    const slv = on('data-nr-slv');
    if (slv && !slv.disabled) {
      scriptMenu(slv, slv.dataset.nrSlv, nr.scr, (next) => { nr.scr = next; nrDraw(); });
      return;
    }
    const lvb = on('data-nr-lv');
    if (lvb) {
      const p = data.catalog.find((x) => x.key === lvb.dataset.nrLv);
      levelMenu(lvb, p, (k) => nr.perms.has(k), (act) => {
        if (act === 'pick') nr.open.add(p.key);
        else levelTo(nr.perms, p, act);
        nrDraw();
      });
      return;
    }
    if (e.target.closest('#nr-create') && !$('nr-create').disabled) {
      const from = nr.from;
      const s = nrSource(from);
      R.doing($('nr-create'), 'Creating');
      try {
        // A copy brings the role's Active Directory scope along too; its permissions are the ones set here.
        const made = await R.send('/api/roles', { name: nr.name.trim(), about: nr.about.trim(), color: nr.color, permissions: [...nr.perms], levels: nr.x.levels, newGroups: nr.x.newGroups,
          policies: nr.pol.policies, newPolicies: nr.pol.newPolicies,
          scriptCategories: nr.scr.cats, scriptDefault: nr.scr.def, scriptOwn: nr.scr.own,
          ...(from.startsWith('role:') && nr.perms.size ? { copy: from.slice(5) } : {}) });
        await R.groups?.again();
        $('newrole-dialog').close();
        await refresh();
        if (tab !== 'roles') location.hash = '#settings/people';
        const r = role(made.id);
        openRole(r, false, 'can');
        R.toast(`${r.name} was made.`, `It can do ${permsOf(r).size} of the ${allParts().length} things. ${from.startsWith('role:') ? `It began as a copy of ${s.name}. ` : from === 'none' ? '' : `It began from the ${s.name} template. `}Nobody has it yet.`);
      } catch (err) {
        say('nr-problem', err.message);
      }
      R.doing($('nr-create'));
    }
  });
  $('ppl-preview').addEventListener('click', () => R.preview.choose($('ppl-preview'), '#overview'));

  // --- Showing the page ---

  // Draws what the hash asks for from loaded data. Changing tab closes the side panel; an old #settings/people/role/<id> address opens that role in it.
  let lastTab = '';
  const route = () => {
    const [pageName, sub, rest] = R.where();
    if (pageName !== 'settings' || sub !== 'people' || !data) return;
    const asked = rest[0] === 'role' ? 'roles' : ['soon', 'groups'].includes(rest[0]) ? 'assignments' : TABS.includes(rest[0]) ? rest[0] : 'roles';
    tab = asked;
    if (lastTab && lastTab !== tab && R.panel.is('people')) R.panel.close();
    lastTab = tab;
    document.querySelectorAll('#set-people [data-pppane]').forEach((p) => { p.hidden = p.dataset.pppane !== tab; });
    $('pp-nav').querySelectorAll('[data-pptab]').forEach((a) => current(a, a.dataset.pptab === tab));
    $('pp-rule').textContent = `You are in tier ${data.me.tier}. A role can be changed only by someone in a higher tier. The same goes for giving the role to someone, and for resetting the passwords and MFA of the people who have it.`;
    $('rail-roles').textContent = data.roles.length;
    drawTab();
    if (rest[0] === 'role' && role(decodeURIComponent(rest[1] || ''))) {
      openRole(role(decodeURIComponent(rest[1])), false, rest[2] === 'display' ? 'name' : rest[2] === 'members' ? 'who' : 'can');
      history.replaceState(null, '', '#settings/people');
    } else {
      panelAgain();
    }
  };
  // Loads again, then draws.
  let failed = false; // the last read didn't work, so the next one that does draws
  const refresh = async () => {
    try {
      [data] = await Promise.all([R.get('/api/roles'), scriptsAgain()]);
      failed = false;
      problem('');
    } catch (err) {
      failed = true;
      problem(err.message);
      return;
    }
    $('rail-roles').textContent = data.roles.length;
    route();
  };
  // Opening the page reads the roles again; moving around inside it draws from what's loaded.
  let here = false;
  // It has the Settings page to itself while it shows: its lists in place of the Settings list, and its name as the page's.
  const own = (on) => {
    $('page-settings').classList.toggle('pp-own', on);
    $('pp-nav').hidden = !on;
    $('page-settings').querySelector('.page-head h1').textContent = on ? 'Roles and people' : 'Settings';
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const was = here;
    here = e.detail[0] === 'settings' && e.detail[1] === 'people' && R.has('access.view');
    own(here);
    if (!here) return;

    if (was && data) route();
    else refresh();
  });
  // The count in the rail, when the page itself hasn't asked already.
  document.addEventListener('rabbidlab:me', () => {
    if (R.has('access.view') && !here) refresh();
  });
  // While it's open: every 10 seconds, but not over a role being edited, or a window being filled in.
  const editing = () => !!rp.edit || (!!rp.form && !!role(rp.id) && formDirty(role(rp.id)));
  R.live({
    page: () => here,
    hold: () => editing() || $('give-dialog').open || $('local-dialog').open || R.signWith.busy(),

    every: 10000,
    read: () => R.get('/api/roles'),
    now: () => (failed ? null : data),
    draw: (got) => {
      data = got;
      failed = false;
      problem('');
      $('rail-roles').textContent = data.roles.length;
      route();
    },
    areas: () => [$('pp-roles-table'), $('ppl-table'), $('pp-people-table'), $('pp-local-table')],
  });

  // On Overview (home-pages.js).
  R.homePart('roles', {
    group: 'Settings', title: 'Roles and people', icon: 'user', about: 'Each role, and who was added last', can: () => R.has('access.view'), open: ['Roles and people', '#settings/people'],
    cols: ['Role', 'People', 'Added last', 'When'], none: 'No roles yet.', every: 60000, read: () => R.get('/api/roles'),
    rows: (got) => got.roles.map((r) => {
      const last = r.members.toSorted((a, b) => Date.parse(b.added || 0) - Date.parse(a.added || 0))[0];
      return { id: r.id, name: r.name, v: [{ text: r.id === 'user' ? 'Everyone' : r.members.length ? plural(r.members.length, 'member') : 'Nobody', n: r.members.length }, last ? last.display || last.name : '', last?.added ? { at: last.added } : ''] };
    }),
    go: (id) => { location.hash = `#settings/people/role/${encodeURIComponent(id)}`; },
  });
})();
