// Your own roles (RolesApi.cs, /api/me/roles): chips in the account menu that open a role with nothing to change, and Your roles with What you can do on Settings, Account. The role under your name in the top bar is drawn with the name (console.js).
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, get, section, strip, closeX, listed, skeleton } = R;
  if (!$('my-roles')) return;

  let mine = null; // /api/me/roles, read when the Account page or a role is first opened
  let asking = null;
  const open = new Set(); // the areas opened under What you can do
  const read = () => (asking ||= get('/api/me/roles').then((j) => { mine = j; return j; }).finally(() => { asking = null; }));
  const day = (iso) => new Date(iso).toLocaleDateString([], { day: 'numeric', month: 'short', year: 'numeric' });

  // How a role reached you, where its Active Directory tasks count, and until when.
  const from = (r) => {
    const groups = r.through.filter((m) => m.kind === 'group').map((m) => m.name);
    if (groups.length) return listed(groups);
    if (r.through.some((m) => m.kind === 'everyone')) return 'Everyone in Active Directory';
    if (r.through.length) return 'Your account';
    return r.id === 'admin' ? 'Windows administrators' : 'Everyone has it';
  };
  const how = (r) => {
    const groups = r.through.filter((m) => m.kind === 'group').map((m) => m.name);
    if (groups.length) return `You have it through ${listed(groups)}, ${groups.length === 1 ? 'an AD group' : 'AD groups'}.`;
    if (r.through.some((m) => m.kind === 'everyone')) return 'Everyone in Active Directory has it.';
    if (r.through.length) return 'It was given to your account.';
    return r.id === 'admin' ? 'Administrators of this server in Windows have it.' : 'Everyone who signs in has it.';
  };
  const where = (r) => {
    if (r.id === 'admin') return 'Everything';
    // Only Active Directory tasks are held to OUs.
    if (!r.permissions.some((p) => mine.scoped.includes(p))) return 'The whole lab';
    // One assignment with no OUs of its own or the role's covers everywhere.
    const each = (r.through.length ? r.through : [{ scope: [] }]).map((m) => (m.scope.length ? m.scope : r.scope));
    return each.some((s) => !s.length) ? 'All of Active Directory' : listed([...new Set(each.flat().map((s) => s.path))]);
  };
  // The groups of computers a role has a level in, by level: "View and run: Workstations and Laptops. View: Servers."
  const computers = (r) => {
    if (!r.computers) return 'Every computer';
    const by = [4, 3, 2, 1].map((n) => [n, r.computers.filter((c) => c.level === n).map((c) => c.name)]).filter(([, names]) => names.length);
    return by.map(([n, names]) => `${mine.levels[n]}: ${listed(names)}`).join('. ') || 'None';
  };
  // The device policies a role has a level for, by level: "View and edit: Workstations. View: Servers."
  const policies = (r) => [3, 2, 1].map((n) => [n, r.policies.filter((p) => p.level === n).map((p) => p.name)]).filter(([, names]) => names.length)
    .map(([n, names]) => `${mine.policyLevels[n]}: ${listed(names)}`).join('. ');
  // The script categories a role has a level for, the same way: "View and run: Checks. Run: Fixes."
  const scripts = (r) => [4, 3, 2, 1].map((n) => [n, (r.scripts || []).filter((c) => c.level === n).map((c) => c.name)]).filter(([, names]) => names.length)
    .map(([n, names]) => `${mine.scriptLevels[n]}: ${listed(names)}`).join('. ');
  const until = (r) => {
    if (!r.through.length || r.through.some((m) => !m.ends)) return 'No end date';
    return day(r.through.map((m) => m.ends).sort().pop());
  };

  // One area: its name and how much of it you have, opening on each permission, Yes or No.
  const areas = (has) => mine.catalog.map((p) => {
    const n = p.actions.filter((a) => has.has(a.key)).length;
    const on = open.has(p.key);
    return `<div class="my-area${n ? '' : ' none'}"><button type="button" class="my-ah" data-my-area="${esc(p.key)}" aria-expanded="${on}">${svg(p.icon)}<b>${esc(p.name)}</b><span>${n === p.actions.length ? 'All of it' : n ? `${n} of ${p.actions.length}` : 'Nothing'}</span>${svg('chevron-down', 'chev')}</button>`
      + (on ? `<ul>${p.actions.map((a) => `<li class="pp-li"><span class="pp-mk ${has.has(a.key) ? 'yes' : 'no'}">${svg(has.has(a.key) ? 'check' : 'x')}</span><span class="pp-two"><b>${esc(a.name)}</b><small>${esc(a.about)}</small></span>`
        + `<span class="my-${has.has(a.key) ? 'yes' : 'no'}">${has.has(a.key) ? 'Yes' : 'No'}</span></li>`).join('')}</ul>` : '') + '</div>';
  }).join('');
  const all = () => new Set(mine.roles.flatMap((r) => r.permissions));

  // --- Settings, Account: Your roles, then What you can do ---
  const drawPage = () => {
    skeleton($('my-roles'), '');
    skeleton($('my-can'), '');
    $('my-roles').innerHTML = mine.roles.map((r) => `<div class="ds-row my-role"><div class="ds-l"><button type="button" class="rchip" data-my-role="${esc(r.id)}" data-color="${esc(r.color)}"><i class="dot"></i>${esc(r.name)}</button><span>${esc(how(r))}</span></div>`
      + `<div class="ds-r my-facts"><span><small>Counts for</small>${esc(where(r))}</span><span><small>Until</small>${esc(until(r))}</span></div></div>`).join('');
    const has = all();
    const total = mine.catalog.reduce((n, p) => n + p.actions.length, 0);
    $('my-can').innerHTML = `<p class="hint">${has.size === total ? 'You can do everything.' : `You can do ${has.size} of the ${total} things, from all your roles together.`}</p>${areas(has)}`;
    R.paint($('my-roles'));
  };
  const showPage = async () => {
    try {
      await read();
      drawPage();
    } catch (err) {
      skeleton($('my-roles'), '');
      skeleton($('my-can'), '');
      $('my-roles').innerHTML = `<p class="hint problem">${esc(err.message)}</p>`;
      $('my-can').innerHTML = '';
    }
  };
  document.addEventListener('rabbidlab:show', (e) => { if (e.detail[0] === 'settings' && (e.detail[1] || 'account') === 'account') showPage(); });
  // A change to your roles signs in again or reads /api/signin again: what was read is dropped with it.
  document.addEventListener('rabbidlab:me', () => {
    mine = null;
    if (R.where()[0] === 'settings' && (R.where()[1] || 'account') === 'account') showPage();
  });
  $('my-can').addEventListener('click', (e) => {
    const b = e.target.closest('[data-my-area]');
    if (!b) return;
    if (!open.delete(b.dataset.myArea)) open.add(b.dataset.myArea);
    drawPage();
  });

  // --- A role of yours in the side panel, as Roles and people shows one, with nothing to change ---
  const openRole = async (id) => {
    let r;
    try {
      r = (mine || await read()).roles.find((x) => x.id === id);
    } catch (err) {
      R.toast('Could not read your roles.', err.message, { tone: 'warn' });
      return;
    }
    if (!r) return;
    const has = new Set(r.permissions);
    const total = mine.catalog.reduce((n, p) => n + p.actions.length, 0);
    const list = (yes) => mine.catalog.map((p) => {
      const acts = p.actions.filter((a) => has.has(a.key) === yes);
      return acts.length ? `<div class="pp-area"><p class="pp-ah">${svg(p.icon)}<b>${esc(p.name)}</b><span>${p.actions.filter((a) => has.has(a.key)).length} of ${p.actions.length}</span></p>`
        + `<ul>${acts.map((a) => `<li class="pp-li"><span class="pp-mk ${yes ? 'yes' : 'no'}">${svg(yes ? 'check' : 'x')}</span><span class="pp-two"><b>${esc(a.name)}</b><small>${esc(a.about)}</small></span></li>`).join('')}</ul></div>` : '';
    }).join('');
    R.panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic pp-rpic" data-color="${esc(r.color)}">${svg('shield')}</span><div class="dw-name"><h2 id="dw-title">${esc(r.name)}</h2><p>One of your roles</p></div>${closeX}</div>`
      + strip([['You have it through', esc(from(r))], ['Counts for', esc(where(r))], ['Until', esc(until(r))]])
      + section('Computers', `<p class="dw-how">${esc(r.computers ? computers(r) === 'None' ? 'It has no level in any group of computers.' : `${computers(r)}.` : 'Every computer, in every group.')}</p>`)
      + section('Device policies', `<p class="dw-how">${esc(r.policies ? policies(r) ? `${policies(r)}.` : 'It has no level for any device policy.' : 'Every device policy, to view, edit and delete.')}</p>`)
      + section('Scripts it runs', `<p class="dw-how">${esc(r.scripts ? scripts(r) ? `${scripts(r)}.` : 'It runs no scripts.' : 'Every script in every category, to view, run, edit and delete.')}</p>`)
      + `<p class="dw-how pp-lede">${esc(r.id === 'admin' ? 'Administrator can do everything.' : `${r.name} lets you do ${has.size} of the ${total} things.`)}</p>`
      + section(`${svg('check')}Can <small>${has.size}</small>`, list(true) || '<p class="muted dw-empty">Nothing yet.</p>')
      + section(`${svg('x')}Can't <small>${total - has.size}</small>`, list(false) || `<p class="muted dw-empty">Nothing. ${esc(r.name)} has every permission.</p>`);
    R.paint(R.panel.body);
    R.panel.open('myrole', `r:${r.id}`);
  };
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-my-role]');
    if (b) openRole(b.dataset.myRole);
  });
})();
