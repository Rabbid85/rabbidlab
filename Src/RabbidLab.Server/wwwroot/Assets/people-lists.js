// Roles and people: the four lists, what's ticked in them and their Actions menus
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, muted, ell, day, people } = R;
  const { role, may, canDelete, whoName, whereText, whyLocked, isEnded, tierName, lastSeen, face, permissionsOf, allPermissions } = people;
  const { computersOf } = R.roleLevels;

  const NOBODY = 1e6; // User is for everyone, sorts after any number
  const NEVER = 9e15;

  let redraw = () => {};
  let drawnRows = new Map(); // assignments as they were drawn, by id

  const time = (iso) => (iso ? Date.parse(iso) : '');
  const oneTo = (count) => `${count} of ${allPermissions().length}`;
  const roleNames = (row) => [...new Set(row.held.map((given) => given.role.name))].join(', ');
  const named = (row) => `<div class="who">${face(row)}<b class="ell">${esc(whoName(row))}</b></div>`;

  function ticks(name, picked, canTick) {
    return {
      w: 18,
      head: `<label class="tk"><input type="checkbox" data-${name}-all aria-label="Select all"></label>`,
      cell: (row) => (canTick(row)
        ? `<label class="tk"><input type="checkbox" data-${name}-tick="${esc(row.id)}" aria-label="${esc(`Select ${row.name}`)}"${picked.has(row.id) ? ' checked' : ''}></label>`
        : ''),
    };
  }

  // --- roles ---
  const pickedRoles = new Set();
  const canTickRole = (r) => canDelete(r) && may('access.roles');

  function roleCell(r) {
    const lock = r.manage ? '' : `<i class="pp-lock" data-tip="${esc(`Only someone in a higher tier than ${r.name} can change it`)}">${svg('lock')}</i>`;
    return `
      <div class="who">
        <span class="pic pp-rpic" data-color="${esc(r.color)}">${svg('shield')}</span>
        <b class="ell">${esc(r.name)}</b>
        ${lock}
      </div>`;
  }

  function tierHead(rows) {
    const { tier } = rows[0];
    return `<span class="pp-th"><span class="pp-tn">${esc(tierName(tier))}</span><span class="pp-tdesc">${esc(people.TIERS[tier])}</span></span>`;
  }

  const rolesGrid = R.grid({
    el: $('pp-roles-table'),
    key: 'roles',
    sort: { key: 'tier', dir: 1 },
    group: { on: true, keys: ['tier'] },
    lead: ticks('pr', pickedRoles, canTickRole),
    cols: [
      { key: 'name', label: 'Role', w: 220, fixed: true, get: (r) => r.name, cell: roleCell },
      {
        key: 'tier',
        label: 'Tier',
        w: 80,
        on: true,
        get: (r) => r.tier,
        text: (r) => tierName(r.tier),
        cell: (r) => ell(tierName(r.tier)),
        group: { key: (r) => r.tier, head: tierHead },
      },
      {
        key: 'can',
        label: 'Can',
        w: 90,
        on: true,
        get: (r) => permissionsOf(r).size,
        text: (r) => oneTo(permissionsOf(r).size),
        cell: (r) => ell(oneTo(permissionsOf(r).size)),
      },
      { key: 'computers', label: 'Computers', w: 190, on: true, get: computersOf, cell: (r) => ell(computersOf(r)) },
      { key: 'cant', label: 'Can\'t', w: 70, on: true, get: (r) => allPermissions().length - permissionsOf(r).size },
      { key: 'assign', label: 'Assignments', w: 110, on: true, get: (r) => people.assignments().filter((row) => row.role === r).length },
      {
        key: 'people',
        label: 'People',
        w: 90,
        on: true,
        get: (r) => (r.id === 'user' ? NOBODY : Number(people.peopleWith(r))),
        text: people.peopleWith,
        cell: (r) => ell(people.peopleWith(r)),
      },
      { key: 'about', label: 'Description', w: 300, on: true, get: (r) => r.about },
    ],
    row: (r) => ` data-pp-rrow="${esc(r.id)}" tabindex="0"`,
    rowClass: (r) => (pickedRoles.has(r.id) ? 'picked' : ''),
    empty: () => 'No roles match.',
    loading: () => !people.data,
    redraw: () => redraw(),
  });

  // --- assignments ---
  const pickedAssignments = new Set();
  const orDash = (text) => (text ? ell(text) : muted('-'));
  const dayColumn = (at) => ({ get: (row) => time(at(row)), text: (row) => day(at(row)), cell: (row) => orDash(day(at(row))) });
  const added = (row) => (row.via ? '' : row.member?.added);

  const assignmentsGrid = R.grid({
    el: $('ppl-table'),
    key: 'assignments',
    sort: { key: 'role', dir: 1 },
    lead: ticks('pp', pickedAssignments, (row) => !whyLocked(row)),
    cols: [
      { key: 'who', label: 'Person or group', w: 240, fixed: true, get: whoName, cell: named },
      { key: 'type', label: 'Type', w: 110, on: true, get: people.typeName },
      {
        key: 'role',
        label: 'Role',
        w: 170,
        on: true,
        get: (row) => people.data.roles.indexOf(row.role),
        text: (row) => row.role.name,
        cell: (row) => people.roleMark(row.role),
      },
      {
        key: 'tier',
        label: 'Tier',
        w: 70,
        on: true,
        get: (row) => row.role.tier,
        text: (row) => tierName(row.role.tier),
        cell: (row) => ell(tierName(row.role.tier)),
      },
      {
        key: 'where',
        label: 'Where',
        w: 210,
        on: true,
        get: (row) => whereText(row.role, row.member),
        cell: (row) => orDash(whereText(row.role, row.member)),
      },
      {
        key: 'ends',
        label: 'Ends',
        w: 160,
        on: true,
        get: (row) => time(row.member?.ends) || NEVER,
        text: (row) => day(row.member?.ends) || 'Never',
        cell: (row) => people.endBadge(row.member),
      },
      {
        key: 'from',
        label: 'From group',
        w: 170,
        on: true,
        get: (row) => (row.via ? whoName(row.via) : ''),
        cell: (row) => orDash(row.via && whoName(row.via)),
      },
      {
        key: 'by',
        label: 'Added by',
        w: 140,
        on: true,
        get: (row) => (row.via ? '' : row.member?.addedBy || ''),
        cell: (row) => orDash(!row.via && row.member?.addedBy),
      },
      { key: 'added', label: 'Added', w: 120, ...dayColumn(added) },
      { key: 'reason', label: 'Reason', w: 260, get: (row) => (row.via ? '' : row.member?.reason || '') },
      {
        key: 'seen',
        label: 'Last sign-in',
        w: 130,
        get: (row) => time(row.person?.lastSignIn),
        text: (row) => (row.person ? lastSeen(row.person.lastSignIn) : ''),
        cell: (row) => orDash(row.person && lastSeen(row.person.lastSignIn)),
      },
    ],
    row: (row) => ` data-pp-row="${esc(row.id)}" tabindex="0"`,
    rowClass: (row) => `${row.via ? 'pp-via' : ''}${isEnded(row.member) ? ' off' : ''}${pickedAssignments.has(row.id) ? ' picked' : ''}`,
    empty: () => (people.data && people.assignments().length ? 'No assignments match.' : 'No assignments.'),
    loading: () => !people.data,
    redraw: () => redraw(),
  });

  // --- people and local accounts ---
  const pickedPeople = new Set();

  const MFA = {
    key: 'mfa',
    label: 'MFA',
    w: 110,
    on: true,
    get: (row) => (row.person?.mfa ? 0 : 1),
    text: (row) => (row.person?.mfa ? 'Set up' : 'Not set up'),
    cell: people.mfaBadge,
  };
  const SEEN = {
    key: 'seen',
    label: 'Last sign-in',
    w: 130,
    on: true,
    get: (row) => time(row.person?.lastSignIn),
    text: (row) => lastSeen(row.person?.lastSignIn),
    cell: (row) => ell(lastSeen(row.person?.lastSignIn)),
  };
  const HELD = { key: 'roles', label: 'Roles', w: 240, on: true, get: roleNames };
  // a Windows administrator always uses the password
  const SIGNS_IN_WITH = {
    key: 'with',
    label: 'Signs in with',
    w: 150,
    on: true,
    get: (row) => R.signWith.name(people.data.company, row.person?.signIn || 'password'),
  };

  const peopleGrid = R.grid({
    el: $('pp-people-table'),
    key: 'people',
    sort: { key: 'seen', dir: -1 },
    lead: ticks('pe', pickedPeople, () => true),
    cols: () => [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: whoName, cell: named },
      { key: 'logon', label: 'Logon name', w: 150, on: true, get: (row) => row.name, cell: (row) => `<span class="mono ell">${esc(row.name)}</span>` },
      HELD,
      ...(people.data?.company ? [SIGNS_IN_WITH] : []),
      {
        key: 'tier',
        label: 'Highest tier',
        w: 100,
        on: true,
        get: (row) => row.tier,
        text: (row) => tierName(row.tier),
        cell: (row) => ell(tierName(row.tier)),
      },
      {
        key: 'can',
        label: 'Can',
        w: 90,
        on: true,
        get: (row) => row.permissions.size,
        text: (row) => oneTo(row.permissions.size),
        cell: (row) => ell(oneTo(row.permissions.size)),
      },
      MFA,
      SEEN,
    ],
    row: (row) => ` data-pp-person="${esc(row.id)}" tabindex="0"`,
    rowClass: (row) => (pickedPeople.has(row.id) ? 'picked' : ''),
    empty: () => (people.data && people.domainPeople().length ? 'Nobody matches.' : 'Nobody has signed in with Active Directory yet.'),
    loading: () => !people.data,
    redraw: () => redraw(),
  });

  const localGrid = R.grid({
    el: $('pp-local-table'),
    key: 'locals',
    sort: { key: 'name', dir: 1 },
    cols: [
      { key: 'name', label: 'Username', w: 200, fixed: true, get: (row) => row.name, cell: (row) => named({ kind: 'local', name: row.name }) },
      HELD,
      MFA,
      { key: 'created', label: 'Created', w: 120, on: true, ...dayColumn((row) => row.created) },
      SEEN,
    ],
    row: (row) => ` data-pp-person="${esc(row.id)}" tabindex="0"`,
    rowClass: () => '',
    empty: () => (people.data?.local.length ? 'Nothing matches.' : 'No local accounts.'),
    loading: () => !people.data,
    redraw: () => redraw(),
  });

  // --- a role just given here slides in ---
  const ARRIVING_MS = 2800;
  const arrivals = new Map(); // assignment id -> when
  const arrivedRows = new WeakSet();

  function arrived(id) {
    arrivals.set(id, Date.now());
  }

  function showArrivals(table) {
    for (const [id, at] of arrivals) {
      const row = table.querySelector(`[data-pp-row="${CSS.escape(id)}"]`);
      if (Date.now() - at > ARRIVING_MS) {
        arrivals.delete(id);
      } else if (row && !arrivedRows.has(row)) {
        arrivedRows.add(row);
        R.arrive(row, at);
      }
    }
  }

  // --- drawing ---
  // table is the card, tick the name its boxes have, menu its Actions button
  const lists = {
    roles: {
      grid: rolesGrid,
      table: 'pp-roles-table',
      tools: 'pp-roles-tools',
      count: 'pp-roles-rows',
      picked: pickedRoles,
      canTick: canTickRole,
      tick: 'pr',
      menu: 'pp-roles-act',
    },
    assignments: {
      grid: assignmentsGrid,
      table: 'ppl-table',
      tools: 'ppl-tools',
      count: 'ppl-rows',
      picked: pickedAssignments,
      canTick: (row) => !whyLocked(row),
      tick: 'pp',
      menu: 'ppl-act',
    },
    people: {
      grid: peopleGrid,
      table: 'pp-people-table',
      tools: 'pp-people-tools',
      count: 'pp-people-rows',
      picked: pickedPeople,
      canTick: () => true,
      tick: 'pe',
      menu: 'pp-people-act',
    },
    local: { grid: localGrid, table: 'pp-local-table', tools: 'pp-local-tools', count: 'pp-local-rows' },
  };

  function draw(name, rows) {
    const list = lists[name];
    const table = $(list.table);
    if (list.picked) {
      const canStay = new Set(rows.filter(list.canTick).map((row) => row.id));
      [...list.picked].filter((id) => !canStay.has(id)).forEach((id) => list.picked.delete(id));
    }

    const drawn = list.grid.draw(rows);
    list.shown = rows;
    if (name === 'assignments') {
      drawnRows = new Map(drawn.map((row) => [row.id, row]));
      list.shown = drawn;
    }
    list.grid.tools($(list.tools), $(list.count));
    R.paint(table);
    showArrivals(table);
    drawTicks();
  }

  function drawTicks() {
    for (const [name, { table, picked, tick, menu }] of Object.entries(lists)) {
      if (!picked) {
        continue;
      }
      for (const box of $(table).querySelectorAll(`[data-${tick}-tick]`)) {
        box.checked = picked.has(box.getAttribute(`data-${tick}-tick`));
        box.closest('.tr').classList.toggle('picked', box.checked);
      }
      drawMenuButton($(menu), picked.size, name);
    }
  }

  function drawMenuButton(button, count, what) {
    const badge = button.querySelector('.cnt');
    button.disabled = !count;
    badge.hidden = !count;
    badge.textContent = count;
    if (count) {
      delete button.dataset.tip;
    } else {
      button.dataset.tip = `Select ${what} first`;
    }
  }

  $('set-people').addEventListener('change', (e) => {
    for (const { picked, canTick, tick, shown } of Object.values(lists)) {
      if (!picked) {
        continue;
      }
      if (e.target.matches(`[data-${tick}-tick]`)) {
        setPicked(picked, e.target.getAttribute(`data-${tick}-tick`), e.target.checked);
        drawTicks();
      } else if (e.target.matches(`[data-${tick}-all]`)) {
        shown.filter(canTick).forEach((row) => setPicked(picked, row.id, e.target.checked));
        drawTicks();
      }
    }
  });

  function setPicked(picked, id, isOn) {
    if (isOn) {
      picked.add(id);
    } else {
      picked.delete(id);
    }
  }

  // --- the Actions menus ---
  const CLEAR = { act: 'clear', label: 'Clear selection' };

  function openMenu(button, picked, items, actions) {
    R.actions.open(button, {
      items,
      pick: (act) => {
        if (act === 'clear') {
          picked.clear();
          redraw();
        } else {
          actions[act]();
        }
      },
    });
  }

  $('ppl-act').addEventListener('click', () => {
    const rows = [...pickedAssignments].map(people.assignment).filter(Boolean);
    openMenu($('ppl-act'), pickedAssignments, [
      { act: 'edit', label: 'Edit assignment…', disabled: rows.length !== 1 },
      CLEAR,
      '-',
      { act: 'remove', label: 'Remove assignments…', hint: String(rows.length), danger: true },
    ], {
      edit: () => R.giveRole.edit(rows[0]),
      remove: () => removeAssignments(rows),
    });
  });

  $('pp-roles-act').addEventListener('click', () => {
    const rows = [...pickedRoles].map(role).filter(Boolean);
    openMenu($('pp-roles-act'), pickedRoles, [
      { act: 'copy', label: 'Copy role…', disabled: rows.length !== 1 },
      CLEAR,
      '-',
      { act: 'delete', label: 'Delete roles…', hint: String(rows.length), danger: true },
    ], {
      copy: () => R.newRole.copy(rows[0]),
      delete: () => deleteRoles(rows),
    });
  });

  $('pp-people-act').addEventListener('click', () => {
    const { company } = people.data;
    const rows = people.domainPeople().filter((row) => pickedPeople.has(row.id));
    const canChange = rows.filter((row) => row.person?.signIn);
    const cannotGive = rows.length !== 1 || rows[0].source !== 'ad' || !people.canGive();
    openMenu($('pp-people-act'), pickedPeople, [
      ...(company?.change ? [{ act: 'with', label: 'Change sign-in…', disabled: !canChange.length }] : []),
      { act: 'give', label: 'Give a role…', disabled: cannotGive },
      CLEAR,
    ], {
      with: () => R.signWith.change(company, canChange.map(people.toAccount), () => {
        pickedPeople.clear();
        people.refresh();
      }),
      give: () => R.giveRole.open({ who: rows[0] }),
    });
  });

  // --- removing ---
  function removeAssignments(rows) {
    const list = rows.filter((row) => !whyLocked(row));
    if (!list.length) {
      return;
    }

    const [first] = list;
    const isOne = list.length === 1;
    const title = isOne ? `Remove ${whoName(first)} from ${first.role.name}?` : `Remove ${list.length} assignments?`;
    R.sure(title, 'Permissions given only by these assignments are removed. Other roles are not affected.', 'Remove', async () => {
      let count = 0;
      try {
        for (const row of list) {
          await R.send(`/api/roles/${encodeURIComponent(row.role.id)}/members/remove`, { kind: row.kind, name: row.name });
          count += 1;
          pickedAssignments.delete(row.id);
        }
        R.toast('Removed.', isOne ? `${whoName(first)} no longer has ${first.role.name}.` : `${count} assignments removed.`);
      } catch (error) {
        R.toast(count ? `Removed ${count} of ${list.length}.` : 'Could not remove the assignment.', error.message, { tone: 'warn' });
      }
      people.refresh();
    });
  }

  function deleteRoles(rows) {
    const list = rows.filter(canDelete);
    if (!list.length) {
      return;
    }

    const isOne = list.length === 1;
    const lead = 'Their assignments are removed, and the people who had them lose what only these roles give.';
    R.sure(isOne ? `Delete ${list[0].name}?` : `Delete ${list.length} roles?`, lead, 'Delete', async () => {
      try {
        for (const r of list) {
          await R.send(`/api/roles/${encodeURIComponent(r.id)}/delete`);
          pickedRoles.delete(r.id);
          if (R.panel.shows('people', `r:${r.id}`)) {
            R.panel.close();
          }
        }
        R.toast(isOne ? 'Role deleted.' : 'Roles deleted.', list.map((r) => r.name).join(', '));
      } catch (error) {
        R.toast('Could not delete the role.', error.message, { tone: 'warn' });
      }
      people.refresh();
    });
  }

  R.peopleLists = {
    draw,
    arrived,
    grid: (name) => lists[name].grid,
    row: (id) => drawnRows.get(id),
    onRedraw: (run) => {
      redraw = run;
    },
    removeAssignments,
    deleteRoles,
  };
})();
