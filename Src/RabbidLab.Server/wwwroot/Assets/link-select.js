// Changing several links at once: Select with its bar, and the bar that turns alerts on or off for many
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, count, toast } = R;
  const L = R.links;

  // '', select or alerts
  L.mode = '';
  // the ticks of the List view too
  L.picked = new Set();
  L.pickedLinks = () => L.all.filter(({ id }) => L.picked.has(id));
  L.canPick = (link) => (L.mode === 'alerts' ? L.isChecked(link) : L.canChange(link));

  const listArea = $('ln-list');
  const pickableIn = (group) => L.inGroup(group).filter(L.canPick);
  const allPicked = (links) => links.every(({ id }) => L.picked.has(id));

  L.pickAllButton = (group) => {
    const links = pickableIn(group);
    if (!links.length) {
      return '';
    }
    const verb = allPicked(links) ? 'Clear' : 'Select';
    return `<button type="button" class="link lw-all" data-tickall="${esc(group)}">${verb} all ${links.length}</button>`;
  };

  // --- the bars ---
  function drawSelectBar() {
    const number = L.pickedLinks().length;
    $('lb-n').textContent = number ? `${number} selected` : 'Select the links to change';
    for (const id of ['lb-who', 'lb-move', 'lb-watch', 'lb-hide', 'lb-delete']) {
      $(id).disabled = !number;
    }
    $('lb-who').hidden = !has('links.edit');
    $('lb-watch').hidden = !has('links.edit') || !has('sensors.edit');
  }

  function alertChanges() {
    const withAlerts = L.all.filter(({ sensor }) => sensor).map(({ id }) => id);
    return {
      on: [...L.picked].filter((id) => !withAlerts.includes(id)),
      off: withAlerts.filter((id) => !L.picked.has(id)),
      already: withAlerts.length,
    };
  }

  function alertChangesText({ on, off, already }) {
    const texts = [];
    if (on.length) {
      texts.push(`${on.length} to turn on`);
    }
    if (off.length) {
      texts.push(`${off.length} to turn off`);
    } else if (on.length && already) {
      texts.push(`${already} already on`);
    }
    return texts.join(' · ') || 'No changes';
  }

  function drawAlertsBar() {
    const changes = alertChanges();
    const { on, off } = changes;
    let button = off.length ? 'Turn alerts off' : 'Turn alerts on';
    if (on.length && off.length) {
      button = 'Save';
    }
    $('lw-n').textContent = L.picked.size;
    $('lw-more').textContent = alertChangesText(changes);
    $('lw-go-text').textContent = button;
    $('lw-go').disabled = !on.length && !off.length;
  }

  function drawBar() {
    if (L.mode === 'select') {
      drawSelectBar();
    } else if (L.mode === 'alerts') {
      drawAlertsBar();
    }
  }

  L.setMode = async (mode) => {
    L.mode = mode;
    L.picked.clear();
    $('page-links').classList.toggle('lw-mode', Boolean(mode));
    $('page-links').classList.toggle('lb-mode', mode === 'select');
    $('ln-tools').hidden = mode === 'select' || !$('ln-portals').hidden;
    $('lb-bar').hidden = mode !== 'select';
    $('lw-bar').hidden = mode !== 'alerts';

    if (mode === 'alerts') {
      L.all.filter(({ sensor }) => sensor).forEach(({ id }) => L.picked.add(id));
      await R.watchLink.read(null);
      const types = R.watchLink.types().map(({ id, name }) => [id, name]);
      $('lw-type').innerHTML = R.options(types, R.watchLink.start());
    }
    drawBar();
    L.draw();
  };

  // --- ticking ---
  function pickAll(group) {
    const links = pickableIn(group);
    const isClearing = allPicked(links);
    for (const { id } of links) {
      if (isClearing) {
        L.picked.delete(id);
      } else {
        L.picked.add(id);
      }
    }
  }

  function toggle(id) {
    if (L.picked.has(id)) {
      L.picked.delete(id);
    } else if (L.canPick(L.find(id))) {
      L.picked.add(id);
    }
  }

  // before the page's own clicks, or it opens the link
  listArea.addEventListener('click', (e) => {
    const button = e.target.closest('[data-tickall]');
    const card = e.target.closest('.ltile');
    if (!L.mode || (!button && !card)) {
      return;
    }
    e.preventDefault();
    e.stopPropagation();
    if (button) {
      pickAll(button.dataset.tickall);
    } else {
      toggle(card.dataset.id);
    }
    drawBar();
    L.draw();
  }, true);

  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && L.mode && !document.querySelector('dialog[open], .gear-menu:popover-open')) {
      L.setMode('');
    }
  });

  // --- alerts for many ---
  async function saveAlerts() {
    const { on, off } = alertChanges();
    R.doing($('lw-go'), 'Saving');
    try {
      const done = await R.send('/api/links/watch', { watch: on, unwatch: off, type: $('lw-type').value });
      const said = [
        done.watched && `Alerts are on for ${count(done.watched, 'link')}.`,
        done.stopped && `Alerts are off for ${count(done.stopped, 'link')}.`,
      ].filter(Boolean).join(' ');
      if (done.skipped.length) {
        toast(said || 'No changes made.', `Skipped: ${done.skipped.join('; ')}`, { tone: 'warn' });
      } else if (done.watched) {
        toast(said, 'Their sensors are listed under Sensors.', { action: { href: '#sensors', label: 'Open Sensors' } });
      } else {
        toast(said);
      }
      L.setMode('');
      L.refresh();
    } catch (err) {
      toast('The alerts were not changed.', err.message, { tone: 'warn' });
    }
    R.doing($('lw-go'));
  }
  $('lw-go').addEventListener('click', saveAlerts);
  $('lw-cancel').addEventListener('click', () => L.setMode(''));

  // --- changing the picked ones ---
  // items are links, or { id, … } with what to put back
  async function changeEach(items, change) {
    const { done, problem } = await R.sendEach(items, async (item) => {
      const link = L.find(item.id);
      try {
        await change(link, item);
      } catch (err) {
        err.message = `${link.name}: ${err.message}`;
        throw err;
      }
    });
    return { done, problem, failed: items.length - done };
  }

  async function finish({ done, problem, failed }, title, text = '', undo = null) {
    await L.refresh();
    drawBar();
    if (problem) {
      toast(failed === 1 ? 'One link was not changed.' : `${failed} links were not changed.`, problem, { tone: 'warn' });
    } else if (done) {
      toast(title, text, undo ? { action: { label: 'Undo', run: undo } } : {});
    }
  }

  const stillThere = (items) => items.filter(({ id }) => L.find(id));

  function saveLink(link, changes) {
    const { url, name, group, description, address, icon, iconFrom, place, catalog } = link;
    return R.send(`/api/links/${encodeURIComponent(link.id)}`, {
      url,
      name,
      group,
      description,
      address,
      icon,
      iconFrom,
      place,
      catalog,
      who: L.whoSees(link),
      roles: link.roles,
      ...changes,
    });
  }

  // --- who sees them ---
  const WHO_TEXTS = {
    all: ['for everyone', 'Everyone who can open Links sees them.'],
    roles: ['', 'Only people with those roles see them, and people who manage links.'],
    me: ['only yours', 'Nobody else sees them.'],
  };

  L.showTo = async (links, who, roles = null) => {
    const before = links.map((link) => ({ id: link.id, who: L.whoSees(link), roles: link.roles }));
    // their sensors are gone, nothing to go back to
    const canUndo = who !== 'me' || !links.some(({ sensor }) => sensor);
    const result = await changeEach(links, (link) => saveLink(link, { who, roles }));

    const [words, text] = WHO_TEXTS[who];
    const nowFor = roles ? `for ${L.roleNames(roles)}` : words;
    const title = `${count(result.done, 'link')} ${result.done === 1 ? 'is' : 'are'} now ${nowFor}.`;
    const undo = async () => {
      const back = await changeEach(stillThere(before), (link, was) => saveLink(link, { who: was.who, roles: was.roles }));
      finish(back, 'Changed back.');
    };
    finish(result, title, text, canUndo ? undo : null);
  };

  L.showOnlyToYou = (links) => {
    const withAlerts = links.filter(({ sensor }) => sensor).length;
    if (!withAlerts) {
      L.showTo(links, 'me');
      return;
    }
    const lead = withAlerts === 1
      ? 'One of them has alerts on. Its sensor is deleted, because sensors are shared.'
      : `${withAlerts} of them have alerts on. Their sensors are deleted, because sensors are shared.`;
    R.sure(`Make ${count(links.length, 'link')} only yours?`, lead, 'Change', () => L.showTo(links, 'me'));
  };

  L.pickRoles = (links, button, isRight) => {
    const picked = new Set();
    const show = () => {
      if (picked.size) {
        L.showTo(links, 'roles', [...picked]);
      } else {
        toast('No role was ticked.', 'Tick at least one role.');
      }
    };
    R.picker.open(button, {
      key: 'lb-roles',
      right: isRight,
      stars: false,
      clear: false,
      items: L.roles.map(({ id, name }) => ({ key: id, label: name })),
      picked,
      change: () => {},
      foot: [{ label: 'Show to these roles', icon: 'check', run: show }],
    });
  };

  // --- moving them ---
  async function moveOneByOne(links, group, title) {
    const before = links.map((link) => ({ id: link.id, group: link.group }));
    const result = await changeEach(links, (link) => saveLink(link, { group: group || null }));
    finish(result, title, '', async () => {
      finish(await changeEach(stillThere(before), (link, was) => saveLink(link, { group: was.group })), 'Moved back.');
    });
  }

  async function arrangeGroups(groups, problem) {
    try {
      for (const { group, ids } of groups) {
        L.take(await R.send('/api/links/arrange', { group, ids }));
      }
      return true;
    } catch (err) {
      toast(problem, err.message, { tone: 'warn' });
      return false;
    } finally {
      L.draw();
      drawBar();
    }
  }

  L.moveTo = async (chosen, group) => {
    const links = chosen.filter((link) => (link.group || '') !== group);
    if (!links.length) {
      toast('They are in that group already.');
      return;
    }
    const title = `${count(links.length, 'link')} moved to ${group || L.NO_GROUP}.`;

    // only people who manage links can change the order of a group
    if (!has('links.edit')) {
      moveOneByOne(links, group, title);
      return;
    }

    const idsIn = (name) => L.inGroup(name).map(({ id }) => id);
    const changed = new Set([...links.map((link) => link.group || ''), group]);
    const before = [...changed].map((name) => ({ group: name, ids: idsIn(name) }));
    const after = { group, ids: [...idsIn(group), ...links.map(({ id }) => id)] };
    if (await arrangeGroups([after], 'The links were not moved.')) {
      const undo = { label: 'Undo', run: () => arrangeGroups(before, 'Could not move them back.') };
      toast(title, '', { action: undo });
    }
  };

  // --- alerts, hide and delete ---
  L.setAlerts = async (links, isOn) => {
    const ids = links
      .filter((link) => L.isChecked(link) && !link.owner && Boolean(link.sensor) !== isOn)
      .map(({ id }) => id);
    if (!ids.length) {
      toast(isOn ? 'None of them can have alerts, or their alerts are on already.' : 'None of them has alerts on.');
      return;
    }
    try {
      await R.send('/api/links/watch', { watch: isOn ? ids : [], unwatch: isOn ? [] : ids });
    } catch (err) {
      toast('The alerts were not changed.', err.message, { tone: 'warn' });
      return;
    }
    const title = `Alerts are ${isOn ? 'on' : 'off'} for ${count(ids.length, 'link')}.`;
    finish({ done: ids.length }, title, isOn ? 'An alert is sent when one stops responding.' : '');
  };

  const hideEach = (links, isHidden) => changeEach(links, async ({ id }) => {
    L.take(await R.send('/api/links/hide', { id, hidden: isHidden }));
  });

  L.hide = async (chosen) => {
    const links = chosen.filter(({ id }) => !L.hidden.has(id));
    if (!links.length) {
      toast('They are hidden already.');
      return;
    }
    const result = await hideEach(links, true);
    const title = `${count(links.length, 'link')} hidden.`;
    finish(result, title, 'Only from your links. Everyone else still sees them.', async () => {
      finish(await hideEach(stillThere(links), false), `${count(links.length, 'link')} shown again.`);
    });
  };

  L.delete = (links) => {
    const sensors = links.filter(({ sensor }) => sensor).length;
    const lead = links.every(({ owner }) => owner)
      ? 'Only you see them, so nobody else loses them.'
      : 'They are deleted for all users.';
    const lost = `${sensors === 1 ? 'One sensor is' : `${sensors} sensors are`} deleted with them.`;
    R.deleteRows({
      rows: links,
      noun: 'link',
      lead: sensors ? `${lead} ${lost}` : lead,
      sendOne: ({ id }) => R.send(`/api/links/${encodeURIComponent(id)}/delete`, {}),
      after: async () => {
        await L.refresh();
        drawBar();
      },
    });
  };

  // --- the bar's buttons ---
  $('ln-select').addEventListener('click', () => L.setMode('select'));
  $('lb-done').addEventListener('click', () => L.setMode(''));
  $('lb-hide').addEventListener('click', () => L.hide(L.pickedLinks()));
  $('lb-delete').addEventListener('click', () => L.delete(L.pickedLinks()));

  $('lb-who').addEventListener('click', () => {
    const button = $('lb-who');
    const links = L.pickedLinks();
    R.picker.menu(button, [
      { head: 'Visible to' },
      { label: 'Everyone', icon: 'users', run: () => L.showTo(links, 'all') },
      { label: 'People with a role…', icon: 'shield', off: !L.roles.length, run: () => L.pickRoles(links, button, true) },
      { label: 'Only you', icon: 'user', off: !has('links.own'), run: () => L.showOnlyToYou(links) },
    ], { key: 'lb-who', right: true });
  });

  $('lb-move').addEventListener('click', () => {
    const links = L.pickedLinks();
    R.picker.menu($('lb-move'), [
      { head: 'Move to' },
      ...L.groups.map((group) => ({ label: group, icon: 'folder', run: () => L.moveTo(links, group) })),
      '-',
      { label: L.NO_GROUP, run: () => L.moveTo(links, '') },
    ], { key: 'lb-move', right: true });
  });

  $('lb-watch').addEventListener('click', () => {
    const links = L.pickedLinks();
    R.picker.menu($('lb-watch'), [
      { label: 'Turn on', icon: 'shield', run: () => L.setAlerts(links, true) },
      { label: 'Turn off', icon: 'x', run: () => L.setAlerts(links, false) },
    ], { key: 'lb-watch', right: true });
  });
})();
