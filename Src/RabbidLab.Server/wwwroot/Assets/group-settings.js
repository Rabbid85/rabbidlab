// Settings, Devices: the computer groups themselves
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, send, toast, sure, listed, head, section, say, qa, strip, muted, ell, panel, sameText } = R;
  const G = R.groups;

  const how = (text) => `<p class="dw-how">${esc(text)}</p>`;

  // --- the list ---
  function rolesWord(group) {
    if (!group.roles) {
      return '';
    }
    const roles = group.roles.filter((role) => role.id !== 'admin' && role.level > 0).map((role) => role.name);
    return roles.length ? listed(['Administrator', ...roles]) : 'Administrator only';
  }

  function nameCell(group) {
    return `
      <div class="who${group.parent ? ' grp-in' : ''}">
        <span class="pic">${svg('folder')}</span>
        <b class="ell">${esc(group.name)}</b>
      </div>`;
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Group',
      w: 240,
      fixed: true,
      // sorts right under the group it's in
      get: (group) => (group.parent ? `${G.name(group.parent)}\n${group.name}` : group.name),
      text: (group) => group.name,
      cell: nameCell,
    },
    {
      key: 'computers',
      label: 'Computers',
      w: 110,
      on: true,
      get: (group) => group.computers,
    },
    {
      key: 'rule',
      label: 'A computer goes in by itself when',
      w: 270,
      on: true,
      get: (group) => group.rule || '',
      cell: (group) => (group.rule ? ell(group.rule) : muted('Only when someone puts it there')),
    },
    {
      key: 'roles',
      label: 'Roles with a level',
      w: 280,
      on: true,
      get: rolesWord,
      cell: (group) => ell(rolesWord(group)),
    },
  ];

  let groupGrid = null;
  function grid() {
    groupGrid ||= R.grid({
      el: $('grp-table'),
      key: 'groups',
      sort: { key: 'name', dir: 1 },
      headButton: false,
      cols: COLUMNS,
      row: (group) => ` data-grp-row="${esc(group.id)}" tabindex="0"`,
      empty: 'Could not load the groups.',
      loading: G.isLoading,
      redraw: drawList,
    });
    return groupGrid;
  }

  function drawList() {
    if ($('grp-table').offsetParent === null) {
      return;
    }
    grid().draw(G.list());
    grid().tools($('grp-tools'), $('grp-rows'));
    R.paint($('grp-table'));
  }

  $('grp-new').addEventListener('click', () => openWindow({}));
  $('grp-table').addEventListener('click', (event) => {
    const group = G.find(event.target.closest('[data-grp-row]')?.dataset.grpRow);
    if (!group) {
      return;
    }
    if (panel.shows('groups', group.id)) {
      panel.close();
    } else {
      openPanel(group);
    }
  });
  $('grp-table').addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-grp-row]')) {
      event.target.click();
    }
  });

  // --- its side panel ---
  const groupsInside = (group) => G.list().filter((other) => other.parent === group.id);
  const canDelete = (group) => !group.rule && !group.computers && !groupsInside(group).length;

  function buttonsHtml(group) {
    const buttons = [
      !group.parent && qa('data-grp-inside', 'plus', 'New group inside it'),
      qa('data-grp-rename', 'edit', 'Rename'),
      canDelete(group) && qa('data-grp-delete', 'trash', 'Delete'),
    ].filter(Boolean);
    return `<div class="dw-bar">${buttons.join('')}</div>`;
  }

  function panelHtml(group) {
    const parent = group.parent ? G.name(group.parent) : '';
    const inside = groupsInside(group).length;
    const policy = R.policies.of(group.id);

    const facts = [
      ['Computers', String(group.computers)],
      ['Inside', esc(parent || 'Nothing')],
      ['By itself', group.rule ? 'Yes' : 'No'],
      inside && ['Groups inside', String(inside)],
      policy && ['Device policy', esc(policy)],
    ].filter(Boolean);
    const rule = group.rule
      ? `${group.rule}. Anyone with Change computer groups can still move it by hand.`
      : 'Never. Someone puts it here from Devices, with Change group.';
    const levels = parent
      ? `A role has the level it has in ${parent} here, until it is given its own in Roles and people.`
      : 'A level is set on the role, in Roles and people, under Device access.';
    const made = group.made ? `, ${R.day(group.made)}` : '';

    return [
      head('folder', group.name, parent ? `Inside ${parent}` : 'Group'),
      G.canManage() ? buttonsHtml(group) : '',
      strip(facts),
      section('A computer goes in by itself when', how(rule)),
      section('Roles', G.rolesHtml(group) + how(levels)),
      group.by ? section('Made', how(`By ${R.personName(group.by)}${made}.`)) : '',
    ].join('');
  }

  function openPanel(group) {
    panel.body.innerHTML = panelHtml(group);
    R.paint(panel.body);
    panel.open('groups', group.id);
  }

  panel.el.addEventListener('click', (event) => {
    const group = panel.is('groups') && G.find(panel.key);
    if (!group) {
      return;
    }
    if (event.target.closest('[data-grp-inside]')) {
      openWindow({ parent: group.id });
    } else if (event.target.closest('[data-grp-rename]')) {
      openWindow({ group });
    } else if (event.target.closest('[data-grp-delete]')) {
      askDelete(group);
    }
  });

  function askDelete(group) {
    const lead = 'It holds no computers. A field or a watched program that was only for it stays, for no computer.';
    sure(`Delete the group ${group.name}?`, lead, 'Delete', async () => {
      try {
        await send(`/api/devices/groups/${encodeURIComponent(group.id)}/delete`);
        panel.close();
        toast(`${group.name} was deleted.`);
      } catch (error) {
        if (!error.cancelled) {
          toast(`Could not delete ${group.name}.`, error.message, { tone: 'warn' });
        }
      }
      G.reload();
    });
  }

  // --- the window: a new group, or a new name for one ---
  let renaming = null;
  let onMade = null;

  const dialog = document.createElement('dialog');
  dialog.className = 'dialog grp-new-dialog';
  dialog.setAttribute('aria-labelledby', 'grpn-title');
  dialog.innerHTML = `
    <h2 id="grpn-title"></h2>
    <p class="dialog-lead" id="grpn-lead"></p>
    <div class="form">
      <label for="grpn-name">Name</label>
      <input id="grpn-name" maxlength="40" autocomplete="off" placeholder="Front office, Kiosks, Lab">
      <label for="grpn-up" id="grpn-up-label">Inside</label>
      <select id="grpn-up"></select>
    </div>
    <div class="grp-facts" id="grpn-facts"></div>
    <p class="hint problem" id="grpn-problem" role="alert" hidden></p>
    <div class="dialog-foot">
      <button type="button" id="grpn-cancel">Cancel</button>
      <button type="button" class="primary" id="grpn-go"></button>
    </div>`;
  document.body.append(dialog);

  const typedName = () => $('grpn-name').value.trim();
  const chosenParent = () => G.find($('grpn-up').value);

  function drawWindow() {
    const name = typedName();
    const isTaken = G.list().some((group) => group.id !== renaming?.id && sameText(group.name, name));
    $('grpn-go').disabled = !name || isTaken;
    say('grpn-problem', isTaken ? `A group named ${name} already exists.` : '');

    const parent = chosenParent();
    $('grpn-facts').hidden = !!renaming;
    $('grpn-facts').innerHTML = R.facts([
      ['Computers go in', 'Only when someone puts them there, from Devices'],
      ['Roles', parent
        ? `The level each role has in ${esc(parent.name)}, until a role is given its own here`
        : 'Only Administrator works on it, until a role is given a level here'],
    ]);
  }

  function openWindow({ group = null, parent = '', made = null }) {
    renaming = group;
    onMade = made;

    const outer = G.list().filter((other) => !other.parent).map((other) => [other.id, other.name]);
    $('grpn-title').textContent = group ? `Rename ${group.name}` : 'New group';
    $('grpn-lead').textContent = group
      ? 'Only its name changes. Its computers and each role\'s level stay as they are.'
      : 'A group can stay empty until computers are put in it.';
    $('grpn-name').value = group?.name || '';
    $('grpn-up').innerHTML = R.options([['', 'Nothing: a group of its own'], ...outer], parent);
    $('grpn-up').hidden = !!group;
    $('grpn-up-label').hidden = !!group;
    $('grpn-go').textContent = group ? 'Save' : 'Create group';

    drawWindow();
    dialog.showModal();
    $('grpn-name').focus();
  }

  function sayMade(name, parent) {
    toast(`${name} was made.`, parent
      ? `It is inside ${parent.name}, and roles have the same level in it.`
      : 'Only Administrator works on it, until a role is given a level there.');
  }

  async function save() {
    const name = typedName();
    const parent = chosenParent();

    R.doing($('grpn-go'), 'Saving');
    try {
      const body = renaming ? { id: renaming.id, name } : { name, parent: parent?.id || null };
      const { id } = await send('/api/devices/groups', body);
      dialog.close();
      if (renaming) {
        toast(`${renaming.name} is now ${name}.`);
      } else {
        sayMade(name, parent);
      }
      await G.reload();
      onMade?.(id);
    } catch (error) {
      if (!error.cancelled) {
        say('grpn-problem', error.message);
      }
    }
    R.doing($('grpn-go'));
  }

  dialog.addEventListener('input', drawWindow);
  $('grpn-cancel').addEventListener('click', () => dialog.close());
  $('grpn-go').addEventListener('click', save);
  G.openNew = (made) => openWindow({ made });

  document.addEventListener('rabbidlab:groups', () => {
    drawList();
    if (panel.is('groups')) {
      const group = G.find(panel.key);
      if (group) {
        openPanel(group);
      } else {
        panel.close();
      }
    }
  });
})();
