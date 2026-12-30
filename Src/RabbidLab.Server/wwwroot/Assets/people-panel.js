// Roles and people: an assignment or a person in the side panel, and what's done to them there
(() => {
  const R = window.RabbidLab;
  const { $, esc, qa, strip, section, none, muted, badge, ell, day, facts, lowerFirst, count, people } = R;
  const { face, whoName, tierName, isEnded, may, canGive, personOf } = people;

  const { panel } = R;
  const EVERYTHING = facts([['Everything', 'The Administrator role has every permission.']]);

  const personKey = ({ kind, name }) => `p:${kind}:${name}`;
  // someone who's in through a group, or a local account with just User, opens as a person
  const isPersonRow = (row) => !!row.via || (row.kind === 'local' && !!row.built);
  const keyOf = (row) => (isPersonRow(row) ? personKey(row) : `a:${row.id}`);

  // "user:CONTOSO\jo" is a kind and a name
  function splitKey(key) {
    const at = key.indexOf(':');
    return [key.slice(0, at), key.slice(at + 1)];
  }

  function shown() {
    const [what, id] = panel.is('people') ? splitKey(panel.key) : [];
    return {
      assignment: what === 'a' ? people.assignment(id) : undefined,
      person: what === 'p' ? personOf(...splitKey(id)) : undefined,
    };
  }

  // --- the pieces ---
  // what these permissions come to, a line for each area
  function permissionList(permissions, where = '') {
    const rows = people.data.catalog.map((area) => {
      const names = area.actions.filter((action) => permissions.has(action.key)).map((action) => lowerFirst(action.name));
      const place = area.key === 'ad' && where ? `. Where: ${where}` : '';
      return names.length > 0 && [area.name, esc(names.join(', ') + place)];
    });
    return rows.some(Boolean) ? facts(rows) : '<ul class="does "><li><span>No permissions.</span></li></ul>';
  }

  const headHtml = (row, title, about) => R.pictureHead(face(row, ' dw-pic'), title, about);
  const note = (text) => `<p class="dw-how">${esc(text)}</p>`;
  const withCount = (title, number) => `${title} <small>${number}</small>`;

  // --- an assignment ---
  function assignmentBar(row) {
    const why = people.whyLocked(row);
    const isPerson = row.kind === 'user' || row.kind === 'local';
    return `
      <div class="dw-bar">
        ${R.editButton('data-pp-edit', why)}
        ${qa('data-pp-open-role', 'shield', `Open ${row.role.name}`)}
        ${isPerson ? qa('data-pp-open-person', 'user', `Open ${whoName(row)}`) : ''}
        ${why || people.isLastAdmin(row) ? '' : qa('data-pp-remove', 'user-minus', 'Remove assignment')}
      </div>`;
  }

  function assignmentFacts({ role, member, ...row }) {
    const ends = isEnded(member) ? badge(`Ended ${day(member.ends)}`, 'grey') : day(member?.ends);
    return strip([
      ['Type', people.typeName(row)],
      ['Role', esc(role.name)],
      ['Tier', tierName(role.tier)],
      ['Where', esc(people.whereText(role, member) || 'Not used')],
      ['Ends', ends || 'Never'],
      ['Added by', esc(member?.addedBy || 'Built-in')],
      ...(member?.added ? [['Added', day(member.added)]] : []),
    ]);
  }

  function assignmentNotes({ role, member, built }) {
    const notes = [];
    if (member?.reason) {
      notes.push(['Reason', member.reason]);
    }
    if (built) {
      notes.push(['Built-in', `${built}. It cannot be removed.`]);
    }
    if (isEnded(member)) {
      notes.push(['Ended', `This assignment ended on ${day(member.ends)} and no longer gives ${role.name}. Edit it to set a new end date, or remove it.`]);
    }
    if (people.hasDirectoryTasks(role)) {
      const places = (member?.scope || []).map((place) => place.path);
      notes.push(['Where', places.length
        ? `Its Active Directory tasks work only on what is in ${places.join(', ')}, child OUs included.`
        : 'Its Active Directory tasks work on every user, group and computer the service account can reach.']);
    }
    return notes.map(([title, text]) => section(title, note(text))).join('');
  }

  function reachedRow(person) {
    const { username, name } = person;
    return `
      <div class="mrow pp-mrow" data-pp-person="user:${esc(username)}" tabindex="0">
        ${face({ kind: 'user', name: username, display: name })}
        ${people.twoLines(esc(name || username), esc(username))}
        ${muted(people.lastSeen(person.lastSignIn))}
      </div>`;
  }

  function reachedHtml(row) {
    const reached = people.reachedBy(row);
    if (!reached) {
      return '';
    }

    const about = row.kind === 'group'
      ? `Members of ${whoName(row)}, including members of nested groups, get ${row.role.name} when they sign in. People who have not signed in yet are not listed.`
      : 'People who have signed in.';
    const list = reached.length
      ? `<div class="dw-list">${reached.map(reachedRow).join('')}</div>${note(about)}`
      : none('Nobody it reaches has signed in yet.');
    return section(withCount('People', reached.length), list);
  }

  function drawAssignment(row) {
    const { role, member } = row;
    const isAdmin = role.id === 'admin';
    panel.body.innerHTML = `
      ${headHtml(row, whoName(row), `${role.name} · ${tierName(role.tier)}`)}
      ${assignmentBar(row)}
      ${assignmentFacts(row)}
      ${assignmentNotes(row)}
      ${section(withCount('Permissions', isAdmin ? 'All' : role.permissions.length), isAdmin ? EVERYTHING : permissionList(new Set(role.permissions), people.whereText(role, member)))}
      ${reachedHtml(row)}`;
    R.paint(panel.body);
  }

  function openAssignment(row) {
    drawAssignment(row);
    panel.open('people', `a:${row.id}`);
    markRows();
  }

  // --- a person or a local account ---
  function accountAbout({ source, name, person }) {
    if (source === 'local') {
      return 'Local account';
    }
    if (source === 'windows') {
      return `Windows administrator · ${name.split('\\')[0]}`;
    }
    return person?.domain ? `${name} · ${person.domain}` : name;
  }

  function personBar({ source, person }) {
    const isLocal = source === 'local';
    const hasMfa = person?.mfa || person?.mfaReset;
    return `
      <div class="dw-bar">
        ${source !== 'windows' && canGive() ? qa('data-pp-give-to', 'user-plus', 'Give a role') : ''}
        ${isLocal && may('access.local') ? qa('data-password', 'key', 'New password') + qa('data-remove-account', 'trash', 'Delete account') : ''}
        ${hasMfa && may('access.mfa') ? qa('data-reset-mfa', 'refresh', 'Reset MFA') : ''}
      </div>`;
  }

  function heldRow({ role, how, member }) {
    const link = member ? ` data-pp-assign="${esc(people.idOf(role, member))}" tabindex="0"` : '';
    return `
      <div class="mrow pp-mrow"${link}>
        <span class="pp-two">
          ${people.roleMark(role)}
          <small>${esc(`${tierName(role.tier)} · ${how}`)}</small>
        </span>
        <span class="pp-two pp-end">
          ${people.hasDirectoryTasks(role) ? ell(people.whereText(role, member)) : ''}
          <small>${member?.ends ? `Until ${day(member.ends)}` : 'No end date'}</small>
        </span>
      </div>`;
  }

  function drawPerson(row) {
    const { person, held, permissions, source } = row;
    const { company } = people.data;
    const types = { local: 'Local account', windows: 'Windows', ad: 'Active Directory' };
    const mfa = person?.mfa ? `Set up since ${R.when(person.mfa)}.` : 'Not set up. Setup is required at the next sign-in.';
    panel.body.innerHTML = `
      ${headHtml(row, whoName(row), accountAbout(row))}
      ${personBar(row)}
      ${strip([
        ['Account type', types[source]],
        ['Highest tier', tierName(row.tier)],
        ['Roles', String(held.length)],
        ['Can', `${permissions.size} of ${people.allPermissions().length}`],
        ['MFA', people.mfaBadge(row)],
        ['Last sign-in', people.lastSeen(person?.lastSignIn)],
      ])}
      ${section(withCount('Roles', held.length), `<div class="dw-list">${held.map(heldRow).join('')}</div>`)}
      ${company && person?.signIn ? section('Sign-in', R.signWith.section(company, people.toAccount(row))) : ''}
      ${section('MFA', note(mfa))}
      ${section('Effective permissions', row.isAdmin ? EVERYTHING : permissionList(permissions))}`;
    R.paint(panel.body);
  }

  function openPerson(kind, name) {
    drawPerson(personOf(kind, name));
    panel.open('people', personKey({ kind, name }));
    markRows();
  }

  // --- opening and following ---
  function openRow(row) {
    if (panel.shows('people', keyOf(row))) {
      panel.close();
    } else if (isPersonRow(row)) {
      openPerson(row.kind, row.name);
    } else {
      openAssignment(row);
    }
  }

  // the row that's open in the side panel stays lit
  function markRows() {
    for (const element of $('set-people').querySelectorAll('[data-pp-row], [data-pp-rrow], [data-pp-person]')) {
      element.classList.toggle('dw-on', panel.is('people') && keysOf(element.dataset).includes(panel.key));
    }
  }

  function keysOf({ ppRow, ppRrow, ppPerson }) {
    if (ppRow) {
      return [`a:${ppRow}`, keyOf(R.peopleLists.row(ppRow))];
    }
    return [ppRrow ? `r:${ppRrow}` : `p:${ppPerson}`];
  }

  panel.el.addEventListener('close', markRows);

  // closed when what it shows is gone
  function redraw() {
    const { assignment, person } = shown();
    if (assignment) {
      drawAssignment(assignment);
    } else if (person) {
      drawPerson(person);
    } else {
      panel.close();
    }
  }

  // --- what's done to a person ---
  function resetMfa({ source, name, display }) {
    const who = display || name;
    const lead = 'Their current authenticator app stops working. You receive a one-time code to give them, which they enter with their password to set up MFA on a new device.';
    R.sure(`Reset MFA for ${who}?`, lead, 'Reset MFA', async () => {
      try {
        const reset = await R.send('/api/mfa/reset', { source, username: name });
        const about = 'They enter this code after their password at the next sign-in to set up MFA again. '
          + `The code works once, expires in ${reset.hours} hours and is not shown again.`;
        // the server only keeps its hash, so this is the one time it shows
        R.sure(`One-time code for ${who}`, about, 'Done', null, { code: reset.code, safe: true, info: true });
      } catch (error) {
        R.toast('Could not reset MFA.', error.message, { tone: 'warn' });
      }
      people.refresh();
    });
  }

  function deleteAccount(name) {
    R.sure(`Delete the local account ${name}?`, 'All of its sessions are signed out immediately, and its assignments are removed.', 'Delete account', async () => {
      try {
        await R.send(`/api/accounts/${encodeURIComponent(name)}/remove`);
        panel.close();
        R.toast('Account deleted.', `${name} can no longer sign in.`);
      } catch (error) {
        R.toast('Could not delete the account.', error.message, { tone: 'warn' });
      }
      people.refresh();
    });
  }

  async function changeSignIn(box, row) {
    try {
      await R.signWith.set(people.data.company, [people.toAccount(row)], box.value);
    } catch (error) {
      box.value = row.person.signIn;
      if (!error.cancelled) {
        R.toast('Could not change the sign-in.', error.message, { tone: 'warn' });
      }
    }
    // the refresh waits while a box has the focus
    box.blur();
    people.refresh();
  }

  // --- clicks ---
  const assignmentClicks = {
    'pp-edit': (row) => R.giveRole.edit(row),
    'pp-remove': (row) => R.peopleLists.removeAssignments([row]),
    'pp-open-role': (row) => R.rolePanel.open(row.role, 'can'),
    'pp-open-person': (row) => openPerson(row.kind, row.name),
  };
  const personClicks = {
    'pp-give-to': (row) => R.giveRole.open({ who: row }),
    'reset-mfa': resetMfa,
    password: (row) => R.localAccounts.changePassword(row.name),
    'remove-account': (row) => deleteAccount(row.name),
  };

  function clicked(event, clicks) {
    return Object.keys(clicks).find((name) => event.target.closest(`[data-${name}]`));
  }

  panel.el.addEventListener('click', (e) => {
    if (!panel.is('people')) {
      return;
    }

    const { assignment, person } = shown();
    const personRow = e.target.closest('[data-pp-person]');
    const assignmentRow = e.target.closest('[data-pp-assign]');
    if (personRow) {
      openPerson(...splitKey(personRow.dataset.ppPerson));
    } else if (assignmentRow) {
      openAssignment(people.assignment(assignmentRow.dataset.ppAssign));
    } else if (assignment) {
      assignmentClicks[clicked(e, assignmentClicks)]?.(assignment);
    } else if (person) {
      personClicks[clicked(e, personClicks)]?.(person);
    }
  });

  panel.el.addEventListener('change', (e) => {
    const { person } = shown();
    if (person && e.target.matches('[data-sw-way]')) {
      changeSignIn(e.target, person);
    }
  });

  panel.el.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && panel.is('people') && e.target.matches('[data-pp-person], [data-pp-assign]')) {
      e.target.click();
    }
  });

  R.peoplePanel = { keyOf, splitKey, openRow, openAssignment, openPerson, redraw, markRows };
})();
