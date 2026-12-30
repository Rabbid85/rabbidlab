// Roles and people: Give a role, and Edit on an assignment. The window asks who, which role, where in the domain and until when
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, count, day, sameText, initials, people } = R;
  const { whoName, hasDirectoryTasks, placePath } = people;

  const DAY = 86400000;
  const dialog = $('give-dialog');

  // editing is the assignment being changed, nothing when it's a new one
  let form = null;
  let ous = { list: [] };

  const twoDigits = (number) => String(number).padStart(2, '0');
  const isoDay = (date) => `${date.getFullYear()}-${twoDigits(date.getMonth() + 1)}-${twoDigits(date.getDate())}`;
  const inDays = (days) => new Date(Date.now() + days * DAY);
  const roleOf = () => people.role(form.role);
  const pathOf = (dn) => placePath(dn, ous.list);

  async function readOus() {
    if (ous.isAsked) {
      return;
    }
    ous = { list: [], isAsked: true, isLoading: true };
    try {
      ous = { list: await R.get('/api/ad/places'), isAsked: true };
    } catch (error) {
      ous = { list: [], isAsked: true, problem: error.message };
    }
    if (dialog.open) {
      draw();
    }
  }

  // --- opening ---
  // who is a row of the lists or what the search found
  function open({ who = null, role = '' } = {}) {
    form = { editing: null, who, role, places: 'all', ous: [], ends: 'never', date: isoDay(inDays(30)) };
    show('Give a role', 'Choose who gets the role, which role, where in Active Directory it works, and when it ends.', 'Give role');
    if (!who) {
      $('gv-find').focus();
    }
  }

  function edit(row) {
    const { member } = row;
    form = {
      editing: row,
      who: row,
      role: row.role.id,
      places: member.scope.length ? 'ous' : 'all',
      ous: member.scope.map((place) => place.dn),
      ends: member.ends ? 'date' : 'never',
      date: isoDay(member.ends && !people.isEnded(member) ? new Date(member.ends) : inDays(30)),
    };
    show('Change the assignment', `${whoName(row)} has ${row.role.name}. Change where it works, when it ends and why.`, 'Save', member.reason);
  }

  function show(title, lead, button, reason) {
    $('give-title').textContent = title;
    $('give-lead').textContent = lead;
    $('gv-go').textContent = button;
    $('gv-who-row').hidden = !!form.editing;
    $('gv-role-row').hidden = !!form.editing;
    $('gv-reason').value = reason || '';
    $('gv-find').value = '';
    $('gv-drop').hidden = true;
    $('gv-problem').hidden = true;
    if (people.may('ad.view')) {
      readOus();
    }
    draw();
    dialog.showModal();
  }

  // --- drawing ---
  function whoHtml(who) {
    const logonName = who.kind === 'user' && who.display ? ` · ${who.name}` : '';
    return `
      <div class="pp-picked">
        ${people.face(who)}
        ${people.twoLines(esc(whoName(who)), esc(people.KINDS[who.kind] + logonName))}
        <button type="button" class="icon" data-gv-clear data-tip="Clear" aria-label="Clear">${svg('x')}</button>
      </div>`;
  }

  function whyNotRole(role) {
    const { who } = form;
    if (!role.manage) {
      return `Only someone in a higher tier than ${role.name} can give it.`;
    }
    if (who && role.members.some((member) => member.kind === who.kind && sameText(member.name, who.name))) {
      return `${whoName(who)} already has ${role.name}.`;
    }
    return who?.kind === 'local' && role.id === 'user' ? 'Local accounts always have User.' : '';
  }

  function roleOption(role) {
    const why = whyNotRole(role);
    return `
      <label class="pp-ropt${why ? ' off' : ''}"${why ? ` data-tip="${esc(why)}"` : ''} data-color="${esc(role.color)}">
        <input type="radio" name="gv-role" value="${esc(role.id)}"${form.role === role.id ? ' checked' : ''}${why ? ' disabled' : ''}>
        <b>${esc(role.name)}</b>
        <span class="pp-rtier">${people.tierName(role.tier)}</span>
        <span class="pp-rn">${role.id === 'admin' ? 'Every permission' : count(role.permissions.length, 'permission')}</span>
      </label>`;
  }

  const hint = (text) => `<p class="pp-fh">${esc(text)}</p>`;

  // two buttons, one pressed
  function choice(name, now, options) {
    const buttons = options.map(([value, label]) => `<button type="button" data-gv-${name}="${value}" aria-pressed="${value === now}">${label}</button>`);
    return `<div class="seg pp-seg">${buttons.join('')}</div>`;
  }

  function ouChip(dn) {
    const path = pathOf(dn);
    return `<span class="gchip" data-tip="${esc(dn)}">${svg('folder')}${esc(path)}<button type="button" class="chip-x" data-gv-oux="${esc(dn)}" aria-label="${esc(`Remove ${path}`)}">${svg('x')}</button></span>`;
  }

  function ouPicker() {
    const free = ous.list.filter((place) => !form.ous.some((dn) => sameText(dn, place.dn)));
    const domain = ous.list.length ? people.domainOf(ous.list[0].dn) : [];
    // the OU tree starts at the domain, picking it does nothing
    const top = domain.length
      ? `<option value="${esc(domain.join(','))}" data-fixed="Select an OU. For everything, select Entire domain.">${esc(domain.map((part) => part.slice(3)).join('.'))}</option>`
      : '';
    return `
      <div class="ou-row pp-ourow">
        <select id="gv-ou" aria-label="Add an OU">
          <option value="">${ous.isLoading ? 'Reading OUs…' : 'Add an OU…'}</option>
          ${top}
          ${free.map((place) => `<option value="${esc(place.dn)}">${esc(place.path || place.name)}</option>`).join('')}
        </select>
        <button type="button" data-browse-ou="gv-ou"${free.length ? '' : ' disabled'}>${svg('folder')}Browse…</button>
      </div>
      <div class="scope-ous pp-ous">${form.ous.map(ouChip).join('') || '<span class="pp-fh">Add at least one OU. Child OUs are included.</span>'}</div>`;
  }

  function whereHtml(role) {
    if (!role) {
      return hint('Select a role first.');
    }
    if (role.id === 'admin') {
      return hint('Administrator works on everything, so Where does not apply.');
    }
    if (!hasDirectoryTasks(role)) {
      return hint(`${role.name} has no Active Directory tasks, so Where does not apply.`);
    }

    const isEverywhere = form.places === 'all';
    return choice('w', form.places, [['all', 'Entire domain'], ['ous', 'Only these OUs']])
      + (isEverywhere ? '' : ouPicker())
      + (ous.problem ? hint(`Could not list OUs: ${ous.problem}`) : '')
      + hint(isEverywhere
        ? 'Its Active Directory tasks work on every user, group and computer the service account can reach.'
        : 'Its Active Directory tasks work only on what is in these OUs.');
  }

  function endsHtml() {
    const isDated = form.ends === 'date';
    const box = `<input type="date" class="pp-input pp-date" id="gv-date" value="${form.date}" min="${isoDay(new Date())}" max="${isoDay(inDays(5 * 365))}" aria-label="Ends on">`;
    const ends = isDated
      ? 'The assignment stops working at the end of that day. It is recorded in Activity.'
      : 'The assignment stays until someone removes it.';
    return choice('e', form.ends, [['never', 'Never'], ['date', 'On a date']]) + (isDated ? box : '') + hint(ends);
  }

  function draw() {
    const { who } = form;
    // who changed, so the role may be one they already have
    if (!form.editing && roleOf() && whyNotRole(roleOf())) {
      form.role = '';
    }

    const roles = people.data.roles.toSorted((a, b) => a.tier - b.tier);
    $('gv-who').innerHTML = who ? whoHtml(who) : '';
    $('gv-adder').hidden = !!who;
    $('gv-roles').innerHTML = roles.map(roleOption).join('');
    $('gv-where').innerHTML = whereHtml(roleOf());
    $('gv-ends').innerHTML = endsHtml();
    R.paint(dialog);
    drawSummary();
  }

  function drawSummary() {
    const { who, places, date } = form;
    const role = roleOf();
    const needsOu = role && hasDirectoryTasks(role) && places === 'ous' && !form.ous.length;
    $('gv-go').disabled = !who || !role || needsOu || (form.ends === 'date' && !date);
    $('gv-sum').hidden = !who || !role;
    if (!who || !role) {
      return;
    }

    const ouNames = form.ous.map(pathOf).join(', ') || '…';
    const where = hasDirectoryTasks(role) ? ` in ${places === 'all' ? 'the entire domain' : ouNames}` : '';
    const until = form.ends === 'date' && date ? ` until ${day(`${date}T12:00`)}` : '';
    const nested = who.kind === 'group' ? ` Everyone in ${whoName(who)}, including nested groups, gets it when they sign in.` : '';
    $('gv-sum').innerHTML = `${svg('info')}<span><b>${esc(whoName(who))}</b> ${form.editing ? 'keeps' : 'gets'} <b>${esc(role.name)}</b>${esc(`${where + until}.${nested}`)}</span>`;
  }

  // --- finding who ---
  async function search(text) {
    const found = await R.get(`/api/roles/search?q=${encodeURIComponent(text)}`);
    // the domain can't be searched, so take the name as typed
    const typed = [
      { kind: 'group', name: text, display: null, description: `Add group ${text} as entered` },
      { kind: 'user', name: text, display: null, description: `Add user ${text} as entered` },
    ];
    return { items: found.problem ? [...found.entries, ...typed] : found.entries, note: found.problem };
  }

  function foundRow({ kind, name, display, description }, index) {
    const isNamed = kind === 'user' && display;
    const face = `<span class="pic ${kind}">${isNamed ? esc(initials(display)) : svg(people.ICONS[kind])}</span>`;
    const about = isNamed ? [name, description].filter(Boolean).join(' · ') : description || people.KINDS[kind];
    return R.option(` data-pick="${index}"`, face, display || name, about);
  }

  R.dropdown($('gv-adder'), {
    find: search,
    draw: foundRow,
    pick: (found) => {
      form.who = found;
      draw();
    },
  });

  // --- the OUs ---
  const isInside = (dn, ou) => sameText(dn, ou) || dn.toLowerCase().endsWith(`,${ou.toLowerCase()}`);

  // an OU comes with the ones in it
  function addOu(dn) {
    if (!form.ous.some((ou) => isInside(dn, ou))) {
      form.ous = [...form.ous.filter((ou) => !isInside(ou, dn)), dn];
    }
  }

  // --- saving ---
  async function save() {
    const { who, editing } = form;
    const role = roleOf();
    const places = hasDirectoryTasks(role) && form.places === 'ous' ? form.ous : [];
    const ends = form.ends === 'date' ? new Date(`${form.date}T23:59:59`).toISOString() : null;
    const { kind, name, display } = who;
    const member = { kind, name, display, scope: places, ends, reason: $('gv-reason').value.trim() || null };
    R.doing($('gv-go'), 'Saving');
    try {
      await R.send(`/api/roles/${encodeURIComponent(role.id)}/members${editing ? '/edit' : ''}`, member);
    } catch (error) {
      R.doing($('gv-go'));
      say('gv-problem', error.message);
      drawSummary();
      return;
    }

    R.doing($('gv-go'));
    dialog.close();
    const where = places.length ? ` in ${places.map(pathOf).join(', ')}` : '';
    R.toast(editing ? 'Assignment saved.' : 'Role given.', `${whoName(who)} has ${role.name}${where}${ends ? ` until ${day(ends)}` : ''}.`);
    await showSaved(people.idOf(role, { kind: who.kind, name: who.kind === 'everyone' ? 'ad' : who.name }), !editing);
  }

  async function showSaved(id, isNew) {
    if (isNew) {
      R.peopleLists.arrived(id);
    }
    await people.refresh();
    const row = people.assignment(id);
    if (row && (!isNew || !R.panel.is('people'))) {
      R.peoplePanel.openAssignment(row);
    }
  }

  // --- the window ---
  $('ppl-give').addEventListener('click', () => open());
  $('gv-cancel').addEventListener('click', () => dialog.close());
  $('gv-go').addEventListener('click', save);

  dialog.addEventListener('click', (e) => {
    const { gvClear, gvW, gvE, gvOux } = e.target.closest('[data-gv-clear], [data-gv-w], [data-gv-e], [data-gv-oux]')?.dataset || {};
    if (gvClear !== undefined) {
      form.who = null;
      draw();
      $('gv-find').focus();
    } else if (gvW) {
      form.places = gvW;
      draw();
    } else if (gvE) {
      form.ends = gvE;
      draw();
    } else if (gvOux) {
      form.ous = form.ous.filter((dn) => dn !== gvOux);
      draw();
    }
  });

  dialog.addEventListener('input', (e) => {
    if (e.target.id === 'gv-date') {
      form.date = e.target.value;
      drawSummary();
    }
  });

  dialog.addEventListener('change', (e) => {
    if (e.target.name === 'gv-role') {
      form.role = e.target.value;
      draw();
    } else if (e.target.id === 'gv-ou' && e.target.value) {
      if (!e.target.selectedOptions[0].dataset.fixed) {
        addOu(e.target.value);
      }
      draw();
    }
  });

  R.giveRole = { open, edit };
})();
