// Devices: ticks on computers, the Actions menu and what it does, and New over the list
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, toast, sure, panel, has, many, names, oops } = R;

  const WAKE_TIME = 3 * 60000;

  // --- who may do what ---
  // anything not here takes seats.actions
  const PERMISSIONS = {
    script: ['seats.scripts.run', 'seats.scripts.edit'],
    wmi: ['seats.wmi'],
    install: ['seats.installs'],
    remove: ['seats.remove'],
    decommission: ['seats.decommission'],
    group: ['seats.groups'],
    block: ['seats.block'],
    unblock: ['seats.block'],
  };
  const NEEDS_NOTHING = ['approve', 'export', 'here'];
  const canRunScripts = () => has('seats.scripts.run') || has('seats.scripts.edit');
  const canTick = () => canRunScripts() || ['seats.actions', 'seats.installs', 'seats.approve', 'seats.remove'].some((p) => has(p));

  // a role can have a different level in every group
  function reaches(permission, computer) {
    return has(permission) && R.groups.works(permission, computer.group);
  }

  function canUse(action, computer) {
    return (PERMISSIONS[action] || ['seats.actions']).some((permission) => reaches(permission, computer));
  }

  function isAllowed(action, computers) {
    if (NEEDS_NOTHING.includes(action)) {
      return true;
    }
    // these two also work on a computer that isn't approved
    const isForAny = action === 'remove' || action === 'group';
    const affected = computers.filter((computer) => !computer.server && (computer.approved || isForAny));
    return affected.every((computer) => canUse(action, computer));
  }

  // --- the menu ---
  function item(act, label, hint = '', danger = false) {
    return { act, label, hint: hint ? String(hint) : '', danger };
  }

  function greyOut(items, computers) {
    return items.map((entry) => {
      if (entry === '-') {
        return entry;
      }
      if (entry.sub) {
        return { ...entry, sub: greyOut(entry.sub, computers) };
      }
      if (isAllowed(entry.act, computers)) {
        return entry;
      }
      return { ...entry, disabled: true, hint: 'Past your level' };
    });
  }

  function hasUsable(items) {
    return items.some((entry) => {
      if (entry === '-') {
        return false;
      }
      if (entry.sub) {
        return hasUsable(entry.sub);
      }
      return !entry.disabled && !NEEDS_NOTHING.includes(entry.act);
    });
  }

  // a sub-menu with one thing in it is just that thing
  function subMenu(label, items) {
    const shown = items.filter(Boolean);
    return shown.length > 1 ? [{ label, sub: shown }] : shown;
  }

  const isReady = (computer) => computer.approved && !computer.server;
  const isPending = (computer) => !computer.approved && !computer.rejected;
  const isOff = (computer) => isReady(computer) && !computer.online;

  // rows, not computers: this server is in there without a client too
  D.computerInPanel = () => D.rows().find((computer) => panel.shows('seats', computer.id));

  // { act, menu, label, can(computers), run(computers) } from printers, packages and blocking
  const addedActions = [];
  D.addAction = (action) => addedActions.push(action);

  function addedItems(menu, computers) {
    return addedActions
      .filter((action) => action.menu === menu && action.can(computers))
      .map((action) => item(action.act, action.label));
  }

  function actionItems(computers) {
    if (!computers.some((computer) => computer.approved)) {
      return [];
    }

    const canAct = has('seats.actions');
    const off = computers.filter(isOff).length;
    const behind = computers.filter((computer) => computer.approved && computer.behind).length;

    const power = canAct ? [item('restart', 'Restart…'), item('shutdown', 'Shut down…'), item('wake', 'Wake', off)] : [];
    const sessions = canAct ? [item('lock', 'Lock…'), item('signout', 'Sign out all users…'), item('message', 'Send a message…')] : [];
    const run = [
      canRunScripts() && item('script', 'Run script…'),
      has('seats.wmi') && item('wmi', 'Run WMI query…'),
      canAct && item('gpupdate', 'Run gpupdate…'),
    ];
    const install = [
      canAct && item('updates', 'Windows updates…'),
      canAct && item('check', 'Check for updates…'),
      canAct && item('client', 'Update client…', behind),
      ...addedItems('Install', computers),
    ];
    const network = addedItems('Network', computers);

    return [
      ...subMenu('Power', power),
      ...subMenu('Sessions', sessions),
      ...subMenu('Run', run),
      ...subMenu('Install', install),
      ...(network.length ? ['-', ...network] : []),
    ];
  }

  function groupItems() {
    return has('seats.groups') ? [item('group', 'Change group…')] : [];
  }

  function leaveItems(computers) {
    const items = [];
    if (has('seats.decommission') && computers.some(isReady)) {
      items.push(item('decommission', 'Decommission…'));
    }
    if (has('seats.remove')) {
      items.push(item('remove', 'Remove from Devices…', '', true));
    }
    return items;
  }

  function computerItems(computer) {
    const items = [...actionItems([computer]), ...groupItems(), ...leaveItems([computer])];
    return greyOut(items, [computer]);
  }

  // the line above the menu when some of them can't do everything in it
  function menuNote(computers) {
    const all = computers.length;
    const pending = computers.filter(isPending).length;
    const off = computers.filter(isOff).length;
    const viewOnly = computers.filter((computer) => isReady(computer) && !hasUsable(computerItems(computer))).length;
    const them = (count) => (count === 1 ? 'it' : 'them');

    function someAre(count) {
      if (count === all) {
        return all === 1 ? 'It is' : 'They are';
      }
      return `${count} of ${all} ${count === 1 ? 'is' : 'are'}`;
    }

    const notes = [];
    if (viewOnly) {
      notes.push(`${someAre(viewOnly)} in a group your roles only view. Actions do not reach ${them(viewOnly)}.`);
    }
    if (pending) {
      const which = pending === all ? '' : ` to ${them(pending)}`;
      notes.push(`${someAre(pending)} pending approval. Only Approve and Remove apply${which}.`);
    }
    if (off) {
      notes.push(`${someAre(off)} offline. Jobs run on ${them(off)} when back online.`);
    }
    return notes.join(' ');
  }

  function openServerMenu(place) {
    const isInstalling = !!D.hooks.hereStarted?.();
    const label = isInstalling ? 'Installing client…' : 'Install client on this server';

    R.actions.open(place, {
      items: [{ act: 'here', label, disabled: isInstalling }],
      pick: () => D.hooks.installHere?.(),
    });
  }

  function openMenu(place, computers, inPanel) {
    if (computers.length === 1 && computers[0].server) {
      openServerMenu(place);
      return;
    }

    const items = [...actionItems(computers), ...groupItems()];
    if (!inPanel) {
      const pending = computers.filter(isPending).length;
      items.push('-');
      if (pending && has('seats.approve')) {
        items.push(item('approve', 'Approve', pending));
      }
      items.push(item('export', 'Export to CSV'));
    }
    items.push('-', ...leaveItems(computers));

    R.actions.open(place, {
      items: greyOut(items, computers),
      note: menuNote(computers),
      pick: (act) => doAction(act, computers, inPanel),
    });
  }

  // --- what the menu does ---
  function doAction(act, computers, inPanel) {
    const ready = computers.filter(isReady);

    switch (act) {
      case 'export':
        D.grid().csv(D.grid().sorted(computers), 'devices-ticked');
        break;
      case 'group':
        D.hooks.changeGroup(computers.filter((computer) => !computer.server));
        break;
      case 'approve':
        approve(computers.filter(isPending));
        break;
      case 'decommission':
        askDecommission(ready, inPanel);
        break;
      case 'remove':
        askRemove(computers, inPanel);
        break;
      case 'wake': {
        // one that just went to sleep still says online for a few minutes
        const off = ready.filter(isOff);
        wake(off.length ? off : ready);
        break;
      }
      case 'wmi':
        D.wmi.open(computers);
        break;
      default: {
        const added = addedActions.find((action) => action.act === act);
        if (added) {
          added.run(computers);
        } else {
          D.run(act, computers);
        }
      }
    }
  }

  async function sendToEach(computers, action) {
    const result = await R.sendEach(computers, (computer) => send(`/api/clients/${encodeURIComponent(computer.id)}/${action}`));
    D.reload();
    return result;
  }

  // "SALES-14" for one, "3 computers" for more
  const nameOrCount = (computers) => (computers.length === 1 ? computers[0].computer : many(computers.length));

  function sayFailed(verb, computers, { done, problem }) {
    const failed = computers.length - done;
    const which = computers.length === 1 ? computers[0].computer : `${failed} of ${computers.length} computers`;
    toast(`Could not ${verb} ${which}.`, problem, { tone: 'warn' });
  }

  function leave(computers, inPanel) {
    if (inPanel) {
      panel.close();
    }
    for (const { id } of computers) {
      D.picked.delete(id);
    }
  }

  async function approve(computers) {
    const result = await sendToEach(computers, 'approve');
    if (result.problem) {
      sayFailed('approve', computers, result);
    } else {
      toast(`${many(computers.length)} approved.`);
    }
  }

  function askRemove(computers, inPanel) {
    const isOne = computers.length === 1;
    const it = isOne ? 'it' : 'them';
    const lead = `${isOne ? '' : `${names(computers)}. `}Everything kept about ${it} is deleted: jobs, notes, activity and inventory. `
      + `${isOne ? 'Its' : 'Each'} client reconnects and needs approval again. To keep the history, decommission ${it} instead.`;

    sure(`Remove ${nameOrCount(computers)}?`, lead, 'Remove', async () => {
      const result = await sendToEach(computers, 'remove');
      leave(computers, inPanel);

      if (result.problem) {
        sayFailed('remove', computers, result);
      } else {
        toast(`${nameOrCount(computers)} removed.`);
      }
    });
  }

  function whenUninstalled(computers) {
    const online = computers.filter((computer) => computer.online).length;
    if (!online) {
      return 'when it is next on';
    }
    return online === computers.length ? 'at its next check-in, within 5 minutes' : 'at its next check-in, or when it is next on';
  }

  function askDecommission(computers, inPanel) {
    const isOne = computers.length === 1;
    const lead = `${isOne ? '' : `${names(computers)}. `}For a computer that is leaving. Its client is uninstalled ${whenUninstalled(computers)}, `
      + 'and the computer is kept under Decommissioned with its jobs, notes, activity and inventory. '
      + 'Until its client is told, Recommission brings it back as it was.';

    sure(`Decommission ${nameOrCount(computers)}?`, lead, 'Decommission', async () => {
      const result = await sendToEach(computers, 'decommission');
      leave(computers, inPanel);
      D.hooks.goneChanged?.();

      if (result.problem) {
        sayFailed('decommission', computers, result);
        return;
      }

      const where = isOne ? 'It is under Decommissioned, with its history.' : 'They are under Decommissioned, with their history.';
      toast(`${nameOrCount(computers)} decommissioned.`, where, {
        action: { label: 'Undo', run: () => undoDecommission(computers) },
      });
    });
  }

  async function undoDecommission(computers) {
    const { done, problem } = await sendToEach(computers, 'recommission');
    D.hooks.goneChanged?.();
    if (!problem) {
      return;
    }

    const late = computers.length === 1 ? computers[0].computer : many(computers.length - done);
    const why = 'Its client has been told to uninstall. Install the client on it again to bring it back.';
    toast(`Could not undo it for ${late}.`, why, { tone: 'warn' });
  }

  // --- waking them up ---
  const wokenAt = {};

  function isWaking(computer) {
    return !computer.online && Date.now() - (wokenAt[computer.id] || 0) < WAKE_TIME;
  }

  function redraw() {
    D.draw();
    D.panelAgain();
  }

  function checkAwake(sent) {
    redraw();

    const ids = sent.map((answer) => answer.client);
    const asleep = D.computers().filter((computer) => ids.includes(computer.id) && !computer.online);
    if (asleep.length) {
      const why = 'Check the Wake-on-LAN settings in the computer\'s panel. '
        + 'The BIOS must also allow wake from the network, with ErP or deep sleep disabled.';
      toast(`${names(asleep)} did not wake.`, why, { tone: 'warn' });
    }
  }

  async function wake(computers) {
    let results;
    try {
      ({ results } = await send('/api/devices/wake', { clients: computers.map((computer) => computer.id) }));
    } catch (error) {
      oops(error);
      return;
    }

    const sent = results.filter((answer) => answer.sent);
    const failed = results.filter((answer) => !answer.sent);
    for (const answer of sent) {
      wokenAt[answer.client] = Date.now();
    }
    if (sent.length) {
      setTimeout(() => checkAwake(sent), WAKE_TIME + 1000);
    }
    redraw();

    if (!sent.length) {
      const which = failed.length === 1 ? failed[0].computer : many(failed.length);
      toast(`Could not wake ${which}.`, failed[0].problem, { tone: 'warn' });
      return;
    }

    const title = `Wake-on-LAN packet sent to ${names(sent)}.`;
    const isAlreadyOn = computers.length === 1 && computers[0].online;
    if (failed.length) {
      toast(title, `${names(failed)}: ${failed[0].problem}`, { tone: 'warn' });
    } else if (isAlreadyOn) {
      toast(title, 'The computer is already online. Wake-on-LAN starts a computer that is asleep or shut down. It cannot turn on the display of a running computer.');
    } else {
      const senders = [...new Set(sent.flatMap((answer) => answer.via))].join(' and ');
      toast(title, `Sent from ${senders}. The computer shows as Online once Windows starts.`);
    }
  }

  // --- ticks ---
  // the other lists on this page keep their own ticks
  const listActions = () => D.more[D.at()]?.acts;
  const computerTicks = R.grid.tickColumn('tick');

  D.hooks.lead = () => {
    if (!canTick()) {
      return null;
    }
    const cell = (computer) => (computer.server ? '' : computerTicks.cell({ id: computer.id, name: computer.computer }));
    return { ...computerTicks, cell };
  };

  function isActionsShown() {
    const own = listActions();
    return own ? own.can() : D.at() === 'computers' && canTick();
  }

  function drawPicked() {
    const own = listActions();
    const count = own ? own.count() : D.picked.size;
    const button = $('dv-act');
    const counter = button.querySelector('.cnt');
    const selected = own ? `${count.toLocaleString()} selected` : `${many(count)} selected`;
    const nothing = own ? 'Select items first' : 'Select computers first';

    button.hidden = !isActionsShown();
    button.disabled = !count;
    button.dataset.tip = count ? selected : nothing;
    counter.hidden = !count;
    counter.textContent = count.toLocaleString();

    D.grid().recount?.();
    R.grid.ticks($('seats-table'), 'tick', D.picked);
  }

  const computersOf = (ids) => D.computers().filter((computer) => ids.has(computer.id));

  function clearTicks() {
    D.picked.clear();
    drawPicked();
  }

  $('seats-table').addEventListener('click', (event) => {
    if (R.grid.tick(event, $('seats-table'), 'tick', D.picked)) {
      drawPicked();
    }
  });

  $('dv-act').addEventListener('click', () => {
    const own = listActions();
    if (own) {
      own.open($('dv-act'));
    } else {
      openMenu($('dv-act'), computersOf(D.picked), false);
    }
  });
  R.grid.rightClick($('seats-table'), 'tick', () => D.picked, (place, ids) => openMenu(place, computersOf(ids), false));

  // --- a computer's panel ---
  D.hooks.seatBar = (computer) => {
    const items = computer.server ? [] : computerItems(computer);
    if (computer.server ? !has('seats.add') : !items.length) {
      return '';
    }

    if (!computer.server && !hasUsable(items)) {
      const group = R.groups.name(computer.group) || 'its group';
      return `<span class="seat-lock" data-tip="${esc(`Your roles only view ${group}`)}">${svg('lock')}View only</span>`;
    }
    return `
      <button type="button" class="small dw-acts" data-dv-menu aria-haspopup="menu">
        ${svg('menu')}Actions${svg('chevron-down', 'chev')}
      </button>`;
  };

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-dv-menu]');
    const computer = button && D.computerInPanel();
    if (computer) {
      openMenu(button, [computer], true);
    }
  });

  function markOpenRow() {
    for (const row of document.querySelectorAll('#page-seats [data-row], #dv-scripts [data-row]')) {
      row.classList.toggle('dw-on', panel.shows('devices', row.dataset.row));
    }
  }

  panel.el.addEventListener('close', markOpenRow);

  // --- New, over the list ---
  const NEW_THINGS = [
    { list: 'computers', icon: 'monitor', label: 'Add computers', can: () => has('seats.add'), run: () => D.hooks.addComputers() },
    { list: 'installs', icon: 'box', label: 'New software', can: () => has('seats.installs'), run: () => D.hooks.addApp() },
    { list: 'swgroups', icon: 'folder', label: 'New software group', can: () => has('seats.installs'), run: () => D.hooks.addSwGroup() },
    { list: 'watch', icon: 'shield', label: 'New program', can: () => has('seats.watch'), run: () => D.hooks.addWatch() },
    { list: 'policies', icon: 'policy', label: 'New policy', can: () => R.policies.canMake(), run: () => D.hooks.addPolicy() },
  ];

  const newThings = () => NEW_THINGS.filter((thing) => thing.can());

  const newThingHere = () => newThings().find((thing) => thing.list === D.at());

  $('dv-new').addEventListener('click', () => newThingHere().run());
  $('dv-new-more').addEventListener('click', () => R.picker.menu($('dv-new'), newThings(), { key: 'dv.new' }));

  const redraws = [];

  // runs after its list is drawn, while that's the open one
  D.onDraw = (list, redraw) => redraws.push({ list, redraw });

  D.hooks.drawn = () => {
    drawPicked();

    const thing = newThingHere();
    $('dv-new').hidden = !thing;
    $('dv-new-more').hidden = !thing;
    if (thing) {
      R.newLabel($('dv-new'), thing.icon, thing.label);
    }

    const isWmi = D.at() === 'wmi';
    $('dv-wq').hidden = !isWmi;
    if (isWmi) {
      D.wmi.draw();
    }

    markOpenRow();
    D.keepReadingJob();

    for (const { list, redraw } of redraws) {
      if (list === D.at()) {
        redraw();
      }
    }
  };

  // --- pages that open over the lists, for a package or a software group ---
  function openPage(page) {
    $('page-seats').classList.add('pk-open');
    page.hidden = false;
  }

  function closePage(page) {
    page.hidden = true;
    page.innerHTML = '';
    if (!$('page-seats').querySelector('.pk-edit:not([hidden])')) {
      $('page-seats').classList.remove('pk-open');
    }
  }

  D.hooks.waking = isWaking;
  Object.assign(D, { reaches, drawPicked, clearTicks, mark: markOpenRow, openPage, closePage, wake, approve });
})();
