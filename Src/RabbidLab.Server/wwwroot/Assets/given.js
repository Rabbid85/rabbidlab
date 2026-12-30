// the Given tab on a user: what Rabbid Lab gave them, what they have besides, and what was taken back
(() => {
  const R = window.RabbidLab;
  const { esc, svg, when, sameText, section, panelRow, none } = R;

  const ICONS = { account: 'user', group: 'users' };
  const SYSTEMS = { ad: 'Active Directory' };
  // the panel is drawn often, it only asks again after this
  const KEEP = 4000;

  const answers = new Map(); // by username: { at, entries, error }
  const keyOf = (user) => user.username.toLowerCase();

  async function load(user, redraw) {
    const key = keyOf(user);
    const before = answers.get(key);
    if (before && Date.now() - before.at < KEEP) {
      return;
    }

    answers.set(key, { ...before, at: Date.now() });
    try {
      const { entries } = await R.get(`/api/ad/users/${encodeURIComponent(user.username)}/given`);
      answers.set(key, { at: Date.now(), entries });
      if (JSON.stringify(entries) !== JSON.stringify(before?.entries)) {
        redraw();
      }
    } catch (error) {
      // the list from before is better than an error
      if (!before?.entries) {
        answers.set(key, { at: Date.now(), error: error.message });
        redraw();
      }
    }
  }

  const isHeld = (entry) => !entry.tookAt;

  // the number on the tab, null while it's being read
  function count(user, redraw) {
    load(user, redraw);
    const entries = answers.get(keyOf(user)).entries;
    return entries ? entries.filter(isHeld).length : null;
  }

  // --- the tab ---
  const listOf = (rows) => `<div class="dw-list">${rows.join('')}</div>`;
  const titleOf = (title, number) => `${esc(title)} <small>${number}</small>`;
  const iconOf = (entry) => ICONS[entry.kind] || 'key';

  function heldRow(entry) {
    const system = SYSTEMS[entry.system] || entry.system;
    return panelRow({
      icon: iconOf(entry),
      name: entry.what,
      about: `${system} · ${R.personName(entry.by)}, ${when(entry.at)} · ${entry.how}`,
    });
  }

  function heldSection(user, held) {
    const canOffboard = R.has('ad.enable') && user.enabled && !user.system && !R.offboard.active(user.username);
    const button = `
      <span class="dw-sec-do">
        <button type="button" class="small" data-given-offboard="${esc(user.username)}">${svg('user-off')}Offboard…</button>
      </span>`;
    const nothing = `${R.app()} has not given ${user.name || user.username} anything yet. What it creates and the groups it adds are recorded here.`;
    const list = held.length ? listOf(held.map(heldRow)) : none(nothing);
    return section(titleOf(`Given by ${R.app()}`, held.length), list, canOffboard ? button : '');
  }

  // groups another tool put them in, or somebody before Rabbid Lab was here
  function foundSection(user, held) {
    const isGiven = (group) => held.some((entry) => entry.kind === 'group' && sameText(entry.key, group.dn));
    const found = (user.groups || []).filter((group) => !isGiven(group));
    if (!found.length) {
      return '';
    }
    const lead = `${user.name || user.username} is in these groups, and ${R.app()} has no record of adding them. Offboarding removes these too.`;
    const rows = found.map((group) => panelRow({
      icon: 'users',
      name: `Group ${group.name}`,
      about: 'Active Directory · Added in another tool, or before this was recorded',
    }));
    return section(titleOf(`Found, not given by ${R.app()}`, found.length), `
      <p class="hint given-lead">${esc(lead)}</p>
      ${listOf(rows)}`);
  }

  function takenSection(taken) {
    if (!taken.length) {
      return '';
    }
    const rows = taken.map((entry) => panelRow({
      icon: iconOf(entry),
      name: entry.what,
      about: `Taken back ${when(entry.tookAt)} by ${R.personName(entry.tookBy)} · ${entry.tookHow}`,
      className: 'given-gone',
    }));
    return section(titleOf('Taken back', taken.length), listOf(rows));
  }

  function pane(user) {
    const { entries, error } = answers.get(keyOf(user));
    const title = esc(`Given by ${R.app()}`);
    if (error) {
      return section(title, `<p class="hint problem">${esc(error)}</p>`);
    }
    if (!entries) {
      return section(title, '<div data-skel="rows:3"></div>');
    }

    const held = entries.filter(isHeld);
    return heldSection(user, held) + foundSection(user, held) + takenSection(entries.filter((entry) => entry.tookAt));
  }

  document.addEventListener('click', (event) => {
    const button = event.target.closest('[data-given-offboard]');
    if (button) {
      R.offboard.open([button.dataset.givenOffboard]);
    }
  });

  R.given = { count, pane };
})();
