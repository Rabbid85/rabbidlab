// Roles and people: a role in the side panel, with its permissions, its assignments, and its name and tier
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, qa, strip, section, none, ell, day, sameText, people } = R;
  const { may, canGive, tierName } = people;
  const { kinds } = R.roleLevels;

  const { panel } = R;
  const TIERS_ABOUT = [
    'Only Administrator. It has every permission and can change and give every other role.',
    'People with a tier 1 role can change and give tier 2 roles, when their permissions allow it. They can reset passwords and MFA only for people whose other roles are all in tier 2.',
    'People whose roles are all in tier 2 cannot change or give roles. User, which everyone has, is in tier 2.',
  ];

  // permissions, levels and form hold what isn't saved yet
  const nothingOpen = (id) => ({ id, tab: 'can', open: new Set(), find: '', permissions: null, levels: {}, form: null });
  let state = nothingOpen(null);

  const isRole = () => panel.is('people') && panel.key.startsWith('r:');
  const shown = () => (isRole() ? people.role(panel.key.slice(2)) : undefined);

  function whyLocked(r) {
    if (r.id === 'admin') {
      return 'Administrator always has every permission.';
    }
    if (!r.manage) {
      return `Only someone in a higher tier than ${r.name} can change it.`;
    }
    return may('access.roles') ? '' : 'Your roles do not include changing roles.';
  }

  function whyNotTier(r, tier) {
    if (r.id === 'user') {
      return 'User is always tier 2.';
    }
    if (tier === 0) {
      return 'Administrator is the only role in tier 0.';
    }
    const mine = people.data.me.tier;
    return tier <= mine ? `You can put a role only in a lower tier than your own (tier ${mine}).` : '';
  }

  // --- what isn't saved ---
  const levelsNow = (r, kind) => state.levels[kind] || kinds[kind].of(r);
  const hasNow = (r) => (key) => (state.permissions || people.permissionsOf(r)).has(key);

  function permissionChanges(r) {
    const has = hasNow(r);
    const had = people.permissionsOf(r);
    return people.allPermissions().filter((key) => has(key) !== had.has(key)).length;
  }

  function changesOf(r) {
    const levels = Object.entries(state.levels).map(([kind, x]) => kinds[kind].changes(x, kinds[kind].of(r)));
    return levels.reduce((sum, changes) => sum + changes, permissionChanges(r));
  }

  const formOf = (r) => ({ name: r.name, about: r.about, color: r.color, tier: r.tier });
  const isFormChanged = (r) => !!state.form && JSON.stringify(state.form) !== JSON.stringify(formOf(r));

  function hasChanges() {
    const r = shown();
    return !!r && (changesOf(r) > 0 || isFormChanged(r));
  }

  function discard() {
    state.permissions = null;
    state.levels = {};
  }

  function changePermissions(r, change) {
    state.permissions ||= new Set(people.permissionsOf(r));
    change(state.permissions);
    if (!permissionChanges(r)) {
      state.permissions = null;
    }
    drawChanges(r);
  }

  function changeLevels(r, kind, next) {
    state.levels[kind] = next;
    if (!kinds[kind].changes(next, kinds[kind].of(r))) {
      delete state.levels[kind];
    }
    drawChanges(r);
  }

  // --- the Permissions tab ---
  function sentenceOf(r) {
    return r.id === 'admin' ? 'Administrator can do everything. It cannot be changed.' : R.roleAreas.sentence(r.name, hasNow(r));
  }

  const levelsHtml = (r, kind) => kinds[kind].view({
    at: 'pp',
    x: levelsNow(r, kind),
    was: kinds[kind].of(r),
    why: whyLocked(r),
    isAdmin: r.id === 'admin',
    canGiveOwn: R.has('access.roles'),
  });

  const areaOptions = (r) => ({
    at: 'pp',
    has: hasNow(r),
    had: (key) => people.permissionsOf(r).has(key),
    open: state.open,
    find: state.find,
    why: whyLocked(r),
    withPlaces: r.id !== 'admin',
  });
  const areasHtml = (r) => R.roleAreas.view(areaOptions(r));

  function saveBar(r) {
    const changes = changesOf(r);
    if (!changes) {
      return '<div class="pp-savebar" data-pp-savebar></div>';
    }
    return `
      <div class="pp-savebar on" data-pp-savebar>
        <span>${count(changes, 'change')}, not saved yet.</span>
        <span class="grow"></span>
        <button type="button" class="link" data-pp-ecancel>Discard</button>
        <button type="button" class="primary small" data-pp-esave>Save changes</button>
      </div>`;
  }

  function permissionsTab(r) {
    const hasPolicies = R.roleLevels.allPolicies().length > 0;
    const find = `
      <label class="side-find pp-pfind">
        ${svg('search')}
        <input type="search" data-pp-pfind placeholder="Find a permission" aria-label="Find a permission" autocomplete="off" spellcheck="false" value="${esc(state.find)}">
      </label>`;
    return `
      <p class="pp-short">${esc(sentenceOf(r))}</p>
      ${section('Device access', `<div data-pp-kind="groups">${levelsHtml(r, 'groups')}</div>`)}
      ${hasPolicies ? section('Device policies', `<div data-pp-kind="policies">${levelsHtml(r, 'policies')}</div>`) : ''}
      ${section('Scripts', `<div data-pp-kind="scripts">${levelsHtml(r, 'scripts')}</div>`)}
      ${section('Permissions', `${find}<div data-pp-areas>${areasHtml(r)}</div>`)}
      ${saveBar(r)}`;
  }

  // not the whole panel, the find box would lose the focus
  function drawChanges(r) {
    const { body } = panel;
    const areas = body.querySelector('[data-pp-areas]');
    if (!areas) {
      draw(r);
      return;
    }

    areas.innerHTML = areasHtml(r);
    for (const box of body.querySelectorAll('[data-pp-kind]')) {
      box.innerHTML = levelsHtml(r, box.dataset.ppKind);
    }
    body.querySelector('.pp-short').textContent = sentenceOf(r);
    body.querySelector('[data-pp-savebar]').outerHTML = saveBar(r);
  }

  // --- the Assignments tab ---
  function endText(member) {
    if (!member?.ends) {
      return 'No end date';
    }
    return `${people.isEnded(member) ? 'Ended' : 'Until'} ${day(member.ends)}`;
  }

  function assignmentRow(r, row) {
    const reason = row.member?.reason ? ` · ${row.member.reason}` : '';
    return `
      <div class="mrow pp-mrow" data-pp-assign="${esc(row.id)}" tabindex="0">
        ${people.face(row)}
        ${people.twoLines(esc(people.whoName(row)), esc(people.typeName(row) + reason))}
        <span class="pp-two pp-end">
          ${people.hasDirectoryTasks(r) ? ell(people.whereText(r, row.member)) : ''}
          <small>${esc(endText(row.member))}</small>
        </span>
      </div>`;
  }

  function assignmentsTab(r, rows) {
    const give = r.manage && canGive() ? `<button type="button" class="small primary" data-pp-rgive>${svg('user-plus')}Give this role</button>` : '';
    const list = rows.length ? `<div class="dw-list">${rows.map((row) => assignmentRow(r, row)).join('')}</div>` : none('Nobody has this role.');
    return `<div class="pp-ptools"><span class="grow"></span>${give}</div>${list}`;
  }

  // --- the Name and tier tab ---
  function nameTab(r) {
    const form = state.form || formOf(r);
    const locked = whyLocked(r);
    const isOff = locked ? ' disabled' : '';
    const isChanged = isFormChanged(r);

    const tiers = [0, 1, 2].map((tier) => {
      const why = locked || whyNotTier(r, tier);
      const isOn = form.tier === tier;
      return `<button type="button" role="radio" data-pp-tier="${tier}" aria-checked="${isOn}" aria-pressed="${isOn}"${why ? ` disabled data-tip="${esc(why)}"` : ''}>${tierName(tier)}</button>`;
    });
    const colors = R.palette.map((color) => `
      <button type="button" role="radio" data-pp-swatch="${color}" data-color="${color}" aria-label="${color}" aria-checked="${sameText(color, form.color)}"${isOff}></button>`);
    const save = `
      <div class="pp-rsave">
        <button type="button" class="link" data-pp-freset${isChanged ? '' : ' hidden'}>Reset</button>
        <button type="button" class="primary small" data-pp-fsave${isChanged ? '' : ' disabled'}>Save changes</button>
      </div>`;
    const remove = section('Delete', `
      <p class="dw-how">Its assignments are removed. Permissions from other roles still apply.</p>
      <button type="button" class="danger" data-pp-rdelete>${svg('trash')}Delete ${esc(r.name)}</button>`);

    return `
      <div class="form pp-rform">
        <label for="pp-rname">Role name</label>
        <input id="pp-rname" maxlength="40" autocomplete="off" value="${esc(form.name)}"${r.id === 'user' ? ' disabled' : isOff}>
        <label for="pp-rabout">Description</label>
        <input id="pp-rabout" maxlength="160" autocomplete="off" value="${esc(form.about)}"${isOff}>
        <p class="form-label">Tier</p>
        <div class="seg pp-tier" role="radiogroup" aria-label="Tier">${tiers.join('')}</div>
        <p class="hint pp-tier-about">${esc(TIERS_ABOUT[form.tier])}</p>
        <p class="form-label">Colour</p>
        <div class="swatches" role="radiogroup" aria-label="Colour">${colors.join('')}</div>
      </div>
      ${locked ? '' : save}
      ${section('Sign-in', '<p class="dw-how">MFA is required for every role. Everyone signs in with a password and a code from an authenticator app.</p>')}
      ${r.builtIn || locked ? '' : remove}`;
  }

  // --- the panel ---
  function tabsHtml(rows) {
    const tabs = [['can', 'Permissions'], ['who', 'Assignments', rows.length], ['name', 'Name and tier']];
    const links = tabs.map(([key, label, number]) => {
      const isOpen = state.tab === key ? ' aria-current="true"' : '';
      return `<a role="tab" data-pp-rtab="${key}"${isOpen}>${label}${number === undefined ? '' : `<small>${number}</small>`}</a>`;
    });
    return `<div class="tabs2 dw-tabs" role="tablist">${links.join('')}</div>`;
  }

  function html(r) {
    const rows = people.assignments().filter((row) => row.role === r);
    const can = people.permissionsOf(r).size;
    const total = people.allPermissions().length;
    const picture = `<span class="pic dw-pic pp-rpic" data-color="${esc(r.color)}">${svg('shield')}</span>`;
    const facts = [
      ['Tier', tierName(r.tier)],
      ['Can', `${can} of ${total}`],
      ['Can\'t', String(total - can)],
      ['Assignments', String(rows.length)],
      ['People', people.peopleWith(r)],
    ];
    const tabs = { can: () => permissionsTab(r), who: () => assignmentsTab(r, rows), name: () => nameTab(r) };
    return `
      ${R.pictureHead(picture, r.name, r.about || `${tierName(r.tier)}. ${people.TIERS[r.tier]}`)}
      <div class="dw-bar">
        ${r.manage && canGive() ? qa('data-pp-rgive', 'user-plus', 'Give this role') : ''}
        ${R.me().previews ? qa('data-pp-rpreview', 'eye', 'Preview as') : ''}
      </div>
      ${strip(facts)}
      ${tabsHtml(rows)}
      <div class="dw-panel">${tabs[state.tab]()}</div>`;
  }

  function draw(r) {
    const { body } = panel;
    const { scrollTop } = body;
    body.innerHTML = html(r);
    R.paint(body);
    body.scrollTop = scrollTop;
  }

  function open(r, tab) {
    if (state.id !== r.id) {
      state = nothingOpen(r.id);
    }
    state.tab = tab || state.tab;
    draw(r);
    panel.open('people', `r:${r.id}`);
    R.peoplePanel.markRows();
  }

  function redraw() {
    const r = shown();
    if (r) {
      draw(r);
    } else {
      panel.close();
    }
  }

  // --- saving ---
  async function save(r, changes, said) {
    try {
      const { name, about, color, permissions } = r;
      await R.send(`/api/roles/${encodeURIComponent(r.id)}`, { name, about, color, permissions, ...changes });
      R.toast('Saved.', said);
      return true;
    } catch (error) {
      R.toast('Could not save the role.', error.message, { tone: 'warn' });
      return false;
    }
  }

  async function savePermissions(r) {
    const said = `${r.name}: ${count(changesOf(r), 'change')} saved.`;
    const levels = Object.entries(state.levels).map(([kind, x]) => kinds[kind].body(x));
    const changes = Object.assign({}, ...levels);
    if (state.permissions) {
      changes.permissions = [...state.permissions];
    }

    if (await save(r, changes, said)) {
      discard();
      // it may be a role I have, then my own levels are different now
      await R.groups.reload();
      await R.policies.reload();
      await people.refresh();
    }
  }

  async function saveForm(r) {
    const { tier, ...changes } = state.form;
    if (tier !== r.tier) {
      changes.tier = tier;
    }
    if (await save(r, changes, `${changes.name} is saved.`)) {
      state.form = null;
      await people.refresh();
    }
  }

  // --- clicks and typing ---
  function changeForm(r, change) {
    state.form = { ...(state.form || formOf(r)), ...change };
  }

  function openAreaMenu(button, r) {
    const area = R.roleAreas.find(button.dataset.ppLv);
    R.roleAreas.openMenu(button, area, hasNow(r), (level) => {
      if (level === 'pick') {
        state.open.add(area.key);
        drawChanges(r);
      } else {
        changePermissions(r, (permissions) => R.roleAreas.setLevel(permissions, area, level));
      }
    });
  }

  const clicks = {
    'pp-rtab': (tab, r) => {
      state.tab = tab.dataset.ppRtab;
      draw(r);
    },
    'pp-aopen': (button, r) => {
      R.roleAreas.toggle(areaOptions(r), button.dataset.ppAopen);
      drawChanges(r);
    },
    'pp-lv': openAreaMenu,
    'pp-sown': R.roleLevels.pickOwnScript,
    'pp-sback': (button, r) => R.roleLevels.putScriptBack(r, button.dataset.ppSback),
    'pp-ecancel': (button, r) => {
      discard();
      drawChanges(r);
    },
    'pp-esave': (button, r) => savePermissions(r),
    'pp-rgive': (button, r) => R.giveRole.open({ role: r.id }),
    'pp-rpreview': (button, r) => R.previewAs(`role:${r.id}`, '#overview'),
    'pp-tier': (button, r) => {
      changeForm(r, { tier: Number(button.dataset.ppTier) });
      draw(r);
    },
    'pp-swatch': (button, r) => {
      changeForm(r, { color: button.dataset.ppSwatch });
      draw(r);
    },
    'pp-freset': (button, r) => {
      state.form = null;
      draw(r);
    },
    'pp-fsave': (button, r) => saveForm(r),
    'pp-rdelete': (button, r) => R.peopleLists.deleteRoles([r]),
  };
  for (const [name, kind] of Object.entries(kinds)) {
    const attribute = `pp-${kind.attribute}`;
    clicks[attribute] = (button, r) => {
      kind.menu(button, button.getAttribute(`data-${attribute}`), levelsNow(r, name), r.name, (next) => changeLevels(r, name, next));
    };
  }

  panel.el.addEventListener('click', (e) => {
    const r = shown();
    if (!r) {
      return;
    }
    for (const [name, run] of Object.entries(clicks)) {
      const element = e.target.closest(`[data-${name}]:not(:disabled)`);
      if (element) {
        run(element, r);
        return;
      }
    }
  });

  panel.el.addEventListener('change', (e) => {
    const r = shown();
    if (r && e.target.matches('[data-pp-perm]')) {
      changePermissions(r, (permissions) => R.roleAreas.setPermission(permissions, e.target.dataset.ppPerm, e.target.checked));
    }
  });

  panel.el.addEventListener('input', (e) => {
    const r = shown();
    if (!r) {
      return;
    }
    if (e.target.matches('[data-pp-pfind]')) {
      state.find = e.target.value;
      panel.body.querySelector('[data-pp-areas]').innerHTML = areasHtml(r);
      return;
    }

    const field = { 'pp-rname': 'name', 'pp-rabout': 'about' }[e.target.id];
    if (field) {
      changeForm(r, { [field]: e.target.value });
      const isChanged = isFormChanged(r);
      panel.body.querySelector('[data-pp-fsave]').disabled = !isChanged;
      panel.body.querySelector('[data-pp-freset]').hidden = !isChanged;
    }
  });

  R.rolePanel = { open, redraw, shown, hasChanges };
})();
