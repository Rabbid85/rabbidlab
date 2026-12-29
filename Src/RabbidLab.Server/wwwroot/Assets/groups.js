// Devices: the group each computer is in, and moving it by hand. The server's DeviceGroups.cs decides who can work on what
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, get, send, toast, has, names, many, listed, section, say } = R;

  // indents a group under the one it's in, options can't be styled
  const INDENT = '\u00a0\u00a0\u00a0';

  let data = null;
  let isFailed = false;
  const groups = () => data?.groups || [];
  const find = (id) => groups().find((group) => group.id === id);
  const nameOf = (id) => find(id)?.name || '';
  const levelName = (level) => data?.levels[level] || '';
  const canManage = () => !!data?.canManage;

  // in this group, or in one inside it
  const holds = (id, groupId) => groupId === id || find(groupId)?.parent === id;

  // what the server says this person may do there
  const works = (permission, id) => !!find(id)?.works.includes(permission);

  async function load() {
    try {
      data = await get('/api/devices/groups');
      isFailed = false;
    } catch (error) {
      isFailed = true;
      throw error;
    }
  }

  async function reload() {
    await load().catch(() => {});
    D.draw();
    D.panelAgain();
    document.dispatchEvent(new CustomEvent('rabbidlab:groups')); // Roles and people shows them too
  }

  function options() {
    return groups().map((group) => [group.id, (group.parent ? INDENT : '') + group.name]);
  }

  // --- roles in a group. Without permission to see roles, the server leaves them out ---
  const otherRoles = (group) => (group?.roles || []).filter((role) => role.id !== 'admin');
  const rolesThatWork = (group) => otherRoles(group).filter((role) => role.level >= 2);
  const rolesThatLook = (group) => otherRoles(group).filter((role) => role.level === 1);
  const roleNames = (roles) => roles.map((role) => role.name);

  function rolesText(group) {
    if (!group.roles) {
      return 'What each role may do there is set on the role, in Roles and people.';
    }

    const working = roleNames(rolesThatWork(group));
    const looking = roleNames(rolesThatLook(group));
    const work = working.length ? `${listed(['Administrator', ...working])} work on it.` : 'Only Administrator works on it.';
    return looking.length ? `${work} ${listed(looking)} can view it.` : work;
  }

  function roleHtml(group, role) {
    const level = role.id === 'admin' ? 'Everything' : levelName(role.level);
    const isFollowing = role.id !== 'admin' && !role.own && group.parent;
    const from = isFollowing ? `, the same as ${nameOf(group.parent)}` : '';

    return `
      <li>
        <b class="role-name" data-color="${esc(role.color)}">${esc(role.name)}</b>
        <span>${esc(level + from)}</span>
      </li>`;
  }

  // call R.paint after, for the role colors
  function rolesHtml(group) {
    if (!group.roles) {
      return `<p class="dw-how">${esc(rolesText(group))}</p>`;
    }
    return `<ul class="does wide grp-does">${group.roles.map((role) => roleHtml(group, role)).join('')}</ul>`;
  }

  // --- a computer's group ---
  const canMove = (computer) => has('seats.groups') && !computer.server && works('seats.groups', computer.group);
  const isSetByHand = (computer) => !!computer.groupBy;

  function setByText(computer) {
    return `Set by ${computer.groupBy}${computer.groupWhy ? `: ${computer.groupWhy}` : ''}`;
  }

  // the group they'd all get by themselves, or '' when they don't agree
  function sharedAutoGroup(computers) {
    const [first] = computers;
    return computers.every((computer) => computer.groupAuto === first.groupAuto) ? first.groupAuto : '';
  }

  D.hooks.groupCell = (computer) => {
    const name = `<span class="ell">${esc(nameOf(computer.group))}</span>`;
    const pin = isSetByHand(computer) ? `<i class="grp-hand" data-tip="${esc(setByText(computer))}">${svg('pin')}</i>` : '';
    if (!canMove(computer)) {
      return `<span class="grp-cell">${name}${pin}</span>`;
    }

    return `
      <span class="grp-cell">
        <button type="button" class="grp-pick" data-grp-pick="${esc(computer.id)}" aria-haspopup="dialog">
          ${name}
          ${svg('chevron-down')}
        </button>
        ${pin}
      </span>`;
  };

  $('seats-table').addEventListener('click', (event) => {
    const button = event.target.closest('[data-grp-pick]');
    const computer = button && D.computers().find((c) => c.id === button.dataset.grpPick);
    if (computer) {
      openWindow([computer]);
    }
  });

  function whyThisGroup(computer, group) {
    const inside = group.parent ? `, inside ${nameOf(group.parent)}` : '';
    const where = `${computer.computer} is in ${group.name}${inside}.`;

    if (isSetByHand(computer)) {
      const reason = computer.groupWhy ? `: ${computer.groupWhy}` : '';
      return `${where} ${computer.groupBy} put it there${reason}. By itself it would be in ${nameOf(computer.groupAuto)}.`;
    }

    const rule = group.rule ? `: ${group.rule.charAt(0).toLowerCase()}${group.rule.slice(1)}` : '';
    return `${where} It got there by itself${rule}.`;
  }

  function moveHtml(computer) {
    if (canMove(computer)) {
      return `
        <div class="grp-acts">
          <button type="button" class="small" data-grp-change>${svg('folder')}Change group…</button>
        </div>`;
    }
    return has('seats.groups') ? '<p class="dw-how">Your roles\' level in this group does not reach moving it.</p>' : '';
  }

  D.addCard((computer) => {
    const group = !computer.server && find(computer.group);
    if (!group) {
      return '';
    }

    const setBy = isSetByHand(computer)
      ? `<span class="seat-lock" data-tip="${esc(setByText(computer))}">Set by ${esc(computer.groupBy)}</span>`
      : '<span class="seat-lock">Set by itself</span>';
    const body = [
      `<p class="dw-how">${esc(whyThisGroup(computer, group))}</p>`,
      D.hooks.groupNote(computer),
      rolesHtml(group),
      moveHtml(computer),
    ];
    return section('Group', body.join(''), setBy);
  });

  R.panel.el.addEventListener('click', (event) => {
    const computer = event.target.closest('[data-grp-change]') && D.computerInPanel();
    if (computer) {
      openWindow([computer]);
    }
  });

  // --- the Change group window ---
  let request = null; // { computers, to }, to is '' for the group each gets by itself

  const dialog = document.createElement('dialog');
  dialog.className = 'dialog grp-dialog';
  dialog.id = 'grp-dialog';
  dialog.setAttribute('aria-labelledby', 'grp-title');
  dialog.innerHTML = `
    <h2 id="grp-title">Change group</h2>
    <p class="dialog-lead" id="grp-lead"></p>
    <div class="form">
      <label for="grp-to">Group</label>
      <select id="grp-to"></select>
      <p class="form-label" id="grp-who-label">Who works on it there</p>
      <div class="grp-who" id="grp-who"></div>
      <label for="grp-why">Reason (optional)</label>
      <input id="grp-why" maxlength="120" autocomplete="off" placeholder="For example: the owner's own PC">
    </div>
    <p class="hint grp-warn" id="grp-warn" hidden></p>
    <p class="hint problem" id="grp-move-problem" role="alert" hidden></p>
    <div class="dialog-foot">
      <button type="button" id="grp-move-cancel">Cancel</button>
      <button type="button" class="primary" id="grp-move-go">Move</button>
    </div>`;
  document.body.append(dialog);

  // whoever works on a server runs scripts there as SYSTEM
  function serverWarning({ computers, to }) {
    const newGroup = (computer) => to || computer.groupAuto;
    const servers = computers.filter((computer) => computer.winServer && newGroup(computer) !== computer.group);

    const gainedRoles = servers.flatMap((computer) => {
      const already = rolesThatWork(find(computer.group)).map((role) => role.id);
      return rolesThatWork(find(newGroup(computer))).filter((role) => !already.includes(role.id));
    });
    const gained = [...new Set(roleNames(gainedRoles))];

    const canSeeRoles = !!groups()[0]?.roles;
    const isLeavingServers = servers.some((computer) => !holds('servers', newGroup(computer)));
    if (canSeeRoles ? !gained.length : !isLeavingServers) {
      return '';
    }

    const isOne = servers.length === 1;
    const which = isOne ? `${servers[0].computer} runs` : `${servers.length} of these computers run`;
    const roles = gained.length ? `${listed(gained)} will` : 'More roles may';
    return `${which} Windows Server. ${roles} be able to run scripts and tools on ${isOne ? 'it' : 'them'} as SYSTEM there. `
      + 'Anyone who can work on a domain controller can take over the domain.';
  }

  function groupChoices(autoGroup) {
    const choices = groups().map((group) => {
      const state = `${group.id === request.to ? ' selected' : ''}${works('seats.groups', group.id) ? '' : ' disabled'}`;
      return `<option value="${esc(group.id)}"${state}>${group.parent ? INDENT : ''}${esc(group.name)}</option>`;
    });
    const byItself = autoGroup ? `By itself: ${nameOf(autoGroup)}` : 'By itself: where each one belongs';

    return `
      ${canManage() ? '<option value="new">New group…</option>' : ''}
      <option value=""${request.to ? '' : ' selected'}>${esc(byItself)}</option>
      ${choices.join('')}`;
  }

  function drawWindow() {
    const { computers, to } = request;
    const autoGroup = sharedAutoGroup(computers);
    const group = find(to || autoGroup);
    const warning = serverWarning(request);

    $('grp-to').innerHTML = groupChoices(autoGroup);
    $('grp-who-label').textContent = group
      ? `Who works on ${computers.length === 1 ? 'it' : 'them'} in ${group.name}`
      : 'Who works on them';
    $('grp-who').innerHTML = group
      ? rolesHtml(group)
      : '<p class="dw-how">Each one goes back to the group it gets by itself, with that group\'s roles.</p>';
    R.paint($('grp-who'));
    $('grp-warn').textContent = warning;
    $('grp-warn').hidden = !warning;
  }

  // the group someone put them in, if it's the same one for all
  function currentChoice(computers) {
    const { group } = computers[0];
    return computers.every((computer) => isSetByHand(computer) && computer.group === group) ? group : '';
  }

  function leadText(computers, leftOut) {
    const [first] = computers;
    let which = `${names(computers)}.`;
    if (computers.length === 1) {
      const how = isSetByHand(first) ? `where ${first.groupBy} put it` : 'the group it gets by itself';
      which = `${first.computer} is in ${nameOf(first.group)}, ${how}.`;
    }

    const skipped = leftOut ? ` ${leftOut} that your roles cannot move ${leftOut === 1 ? 'is' : 'are'} left out.` : '';
    return `${which} A computer is in one group, and each role has a level there.${skipped}`;
  }

  function openWindow(selected) {
    const computers = selected.filter(canMove);
    if (!computers.length) {
      toast('You cannot move these computers.', 'Moving a computer takes View, run and change in the group it is in.', { tone: 'warn' });
      return;
    }

    request = { computers, to: currentChoice(computers) };
    $('grp-lead').textContent = leadText(computers, selected.length - computers.length);
    $('grp-why').value = computers.length === 1 ? computers[0].groupWhy || '' : '';
    say('grp-move-problem', '');
    drawWindow();
    dialog.showModal();
  }

  function sayMoved({ computers, to }) {
    const isOne = computers.length === 1;
    const which = isOne ? `${computers[0].computer} is` : `${many(computers.length)} are`;
    const where = nameOf(to || sharedAutoGroup(computers));
    const roles = find(to)?.roles ? rolesText(find(to)) : '';
    toast(`${which} ${where ? `now in ${where}` : 'back where each belongs'}.`, isOne ? roles : roles.replace('it.', 'them.'));
  }

  async function move() {
    const moving = request;
    R.doing($('grp-move-go'), 'Moving');
    try {
      const { moved } = await send('/api/clients/group', {
        clients: moving.computers.map((computer) => computer.id),
        group: moving.to || null,
        reason: $('grp-why').value.trim(),
      });
      await reload();
      await D.reload();
      D.panelAgain();
      if (moved) {
        sayMoved(moving);
      }
      dialog.close();
    } catch (error) {
      if (!error.cancelled) {
        say('grp-move-problem', error.message);
      }
    }
    R.doing($('grp-move-go'));
  }

  $('grp-to').addEventListener('change', () => {
    if ($('grp-to').value !== 'new') {
      request.to = $('grp-to').value;
      drawWindow();
      return;
    }

    // back to what it was, in case they cancel the new one
    drawWindow();
    R.groups.openNew((id) => {
      request.to = id;
      drawWindow();
    });
  });
  $('grp-move-cancel').addEventListener('click', () => dialog.close());
  $('grp-move-go').addEventListener('click', move);
  D.hooks.changeGroup = openWindow;

  R.groups = {
    list: groups,
    find,
    name: nameOf,
    holds,
    works,
    level: levelName,
    options,
    rolesHtml,
    canManage,
    isLoading: () => !data && !isFailed,
    load,
    reload,
  };

  document.addEventListener('rabbidlab:show', (event) => {
    const [page, tab] = event.detail;
    const isNamedThere = page === 'seats' || (page === 'settings' && (tab === 'seats' || tab === 'people'));
    if (isNamedThere && (has('seats.view') || has('access.view') || has('seats.settings'))) {
      reload();
    }
  });
})();
