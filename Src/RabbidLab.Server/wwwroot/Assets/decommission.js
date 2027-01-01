// Devices, Decommissioned: computers that left, with what we know about them until someone removes them
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, ell, muted, has, panel, toast, sure, get, send, when, many, names, nameCell } = R;

  let gone = null;

  const find = (id) => rows().find((computer) => computer.id === id);
  // grids and ticks want a name
  const named = (computer) => ({ ...computer, name: computer.computer });
  const rows = () => gone || [];
  const isHere = () => R.where()[0] === 'seats' && has('seats.view');
  const iconOf = (computer) => (/server/i.test(computer.os || '') ? 'server' : 'laptop');

  // once its client was told to uninstall there's nothing left to call off
  function canBringBack(computer) {
    return !computer.left && has('seats.decommission') && D.reaches('seats.decommission', computer);
  }

  function canRemove(computer) {
    return has('seats.remove') && D.reaches('seats.remove', computer);
  }

  function modelOf(computer) {
    const { manufacturer, model } = computer.inventory || {};
    return [manufacturer, model].filter(Boolean).join(' ');
  }

  // --- the list ---
  function clientCell(computer) {
    return computer.left
      ? '<span class="state offline">Told to uninstall</span>'
      : '<span class="state waiting">Still installed</span>';
  }

  const COLUMNS = [
    {
      key: 'computer',
      label: 'Computer',
      w: 180,
      fixed: true,
      get: (computer) => computer.name,
      cell: (computer) => nameCell(iconOf(computer), computer.name),
    },
    {
      key: 'os',
      label: 'Operating system',
      w: 200,
      on: true,
      get: (computer) => computer.os || '',
    },
    {
      key: 'when',
      label: 'Decommissioned',
      w: 150,
      on: true,
      get: (computer) => R.toMs(computer.decommissioned),
      text: (computer) => when(computer.decommissioned),
      cell: (computer) => ell(when(computer.decommissioned)),
    },
    {
      key: 'by',
      label: 'By',
      w: 130,
      on: true,
      get: (computer) => R.personName(computer.by),
    },
    {
      key: 'client',
      label: 'Client',
      w: 150,
      on: true,
      get: (computer) => (computer.left ? 'Told to uninstall' : 'Still installed'),
      cell: clientCell,
    },
    {
      key: 'seen',
      label: 'Last seen',
      w: 140,
      get: (computer) => R.toMs(computer.lastSeen),
      text: (computer) => when(computer.lastSeen),
      cell: (computer) => muted(when(computer.lastSeen)),
    },
    {
      key: 'model',
      label: 'Model',
      w: 190,
      get: modelOf,
    },
    {
      key: 'serial',
      label: 'Serial number',
      w: 140,
      get: (computer) => computer.inventory?.serial || '',
    },
  ];

  function emptyText() {
    if (!gone) {
      return 'Could not load the list.';
    }
    return 'No decommissioned computers. Decommission is under Actions on a computer: its client is uninstalled and its history is kept here.';
  }

  let madeGrid = null;

  function grid() {
    madeGrid ||= R.grid({
      el: $('dv-gone'),
      key: 'decommissioned',
      sort: { key: 'computer', dir: 1 },
      cols: COLUMNS,
      lead: () => (canTick() ? R.grid.tickColumn('goneTick') : null),
      picked: () => list.rows().length,
      clear: () => list.clear(),
      row: (computer) => ` data-row="gone:${esc(computer.id)}"`,
      empty: emptyText,
      loading: () => !gone && !D.failed(),
      redraw: () => D.draw(),
    });
    return madeGrid;
  }

  const canTick = () => has('seats.decommission') || has('seats.remove');

  const list = R.tickedList({
    table: $('dv-gone'),
    attr: 'goneTick',
    grid,
    rows,
    file: 'decommissioned-ticked',
    changed: () => D.drawPicked(),
    menu: openActions,
    open: (row) => {
      if (panel.shows('devices', row)) {
        panel.close();
      } else {
        openComputer(find(row.slice('gone:'.length)));
      }
    },
  });

  function openActions(place, ticked) {
    const back = ticked.filter(canBringBack);
    const removable = ticked.filter(canRemove);

    list.openActions(place, ticked, {
      first: [{ act: 'back', label: 'Recommission…', hint: String(back.length), disabled: !back.length }, '-'],
      last: [{ act: 'remove', label: 'Remove from Devices…', hint: String(removable.length), danger: true, disabled: !removable.length }],
      pick: (act) => {
        if (act === 'back') {
          askBringBack(back);
        } else {
          askRemove(removable);
        }
      },
    });
  }

  // --- reading ---
  function take(read) {
    gone = read;
    for (const id of list.picked) {
      if (!find(id)) {
        list.picked.delete(id);
      }
    }
  }

  const read = async () => (await get('/api/clients/gone')).map(named);

  async function load() {
    take(await read());
  }

  // its own list is read by Devices, this is for the number on the tab
  const live = R.live({
    page: () => isHere() && R.where()[2][0] !== 'gone',
    every: 30000,
    read,
    now: () => gone,
    draw: (answer) => {
      take(answer);
      D.draw();
    },
  });
  document.addEventListener('rabbidlab:show', live.now);

  async function reload() {
    await load().catch(() => {});
    D.draw();
  }

  // Decommission and its Undo are over on Computers
  D.hooks.goneChanged = reload;

  // --- bringing them back and removing them ---
  const nameOrCount = (computers) => (computers.length === 1 ? computers[0].name : many(computers.length));

  async function change(computers, action, did, about) {
    const { done, problem } = await R.sendEach(computers, async (computer) => {
      await send(`/api/clients/${encodeURIComponent(computer.id)}/${action}`);
      list.picked.delete(computer.id);
    });

    // they closed Confirm it's you
    if (!done && !problem) {
      return;
    }

    if (problem) {
      const which = computers.length === 1 ? computers[0].name : `${computers.length - done} of ${many(computers.length)}`;
      toast(`Could not complete the action on ${which}.`, problem, { tone: 'warn' });
    } else {
      toast(`${nameOrCount(computers)} ${computers.length === 1 ? 'was' : 'were'} ${did}.`, about);
    }
    D.reload();
    reload();
  }

  function askBringBack(computers) {
    const isOne = computers.length === 1;
    const lead = isOne
      ? 'For a computer that is staying after all. The uninstall is called off, and it goes back into Computers with its jobs, notes, activity and inventory.'
      : `${names(computers)}. For computers that are staying after all. The uninstall is called off, and they go back into Computers with their jobs, notes, activity and inventory.`;
    const about = isOne
      ? 'It is back in Computers. Its client was not uninstalled.'
      : 'They are back in Computers. Their clients were not uninstalled.';

    sure(`Recommission ${nameOrCount(computers)}?`, lead, 'Recommission', () => change(computers, 'recommission', 'recommissioned', about), { safe: true });
  }

  function askRemove(computers) {
    const isOne = computers.length === 1;
    const installed = computers.filter((computer) => !computer.left).length;
    let lead = isOne
      ? 'Everything kept about it is deleted: its jobs, notes, activity and inventory.'
      : `${names(computers)}. Everything kept about them is deleted: their jobs, notes, activity and inventory.`;
    if (installed) {
      lead += isOne
        ? ' Its client stays installed and asks to be approved again.'
        : ' A client that is still installed asks to be approved again.';
    }

    sure(`Remove ${nameOrCount(computers)} from Devices?`, lead, 'Remove', () => {
      change(computers, 'remove', 'removed', `What was kept about ${isOne ? 'it' : 'them'} is deleted.`);
    });
  }

  // --- one of them in the panel ---
  let shown = null;
  const isShown = () => !!shown && panel.shows('devices', `gone:${shown.id}`);

  function buttonsHtml(computer) {
    const buttons = [];
    if (canBringBack(computer)) {
      buttons.push(`<button type="button" class="small" data-gone-back>${svg('refresh')}Recommission…</button>`);
    }
    if (canRemove(computer)) {
      buttons.push(`<button type="button" class="small danger" data-gone-remove>${svg('trash')}Remove from Devices…</button>`);
    }
    return buttons.length ? `<div class="dw-bar">${buttons.join('')}</div>` : '';
  }

  function howItComesBack(computer) {
    if (computer.left) {
      return 'Install the client on it again. It then waits for approval, with its history.';
    }
    return 'Recommission it while its client is still installed: the uninstall is called off and it goes back into Computers as it was. '
      + 'Once its client has been told to uninstall, install the client on it again.';
  }

  function openComputer(computer) {
    shown = computer;
    const text = (words) => `<p class="dw-how">${esc(words)}</p>`;
    const client = computer.left
      ? `Told to uninstall ${when(computer.left)}`
      : 'Still installed. It is told to uninstall when the computer is next on';

    panel.body.innerHTML = R.head(iconOf(computer), computer.name, modelOf(computer) || computer.os || 'Computer')
      + buttonsHtml(computer)
      + R.strip([
        ['State', '<span class="state offline">Decommissioned</span>'],
        ['Operating system', esc(computer.os || 'Unknown')],
        ['Group', esc(R.groups.name(computer.group) || 'Unknown')],
      ])
      + R.section('Details', R.facts([
        ['Decommissioned', esc(when(computer.decommissioned) + (computer.by ? ` by ${R.personName(computer.by)}` : ''))],
        ['Its client', esc(client)],
        ['Last seen', esc(when(computer.lastSeen))],
        ['First connected', esc(when(computer.joined))],
        ['Client version', esc(computer.version || 'Unknown')],
        ['Serial number', esc(computer.inventory?.serial || 'Unknown')],
        ['Client ID', `<span class="mono">${esc(computer.id)}</span>`],
      ], 'wide'))
      + R.section('Kept', text('Its jobs, notes, activity and inventory are kept as they were. '
        + 'They show on the computer again when it comes back, and are deleted when it is removed.'))
      + R.section('Restore', text(howItComesBack(computer)));
    panel.open('devices', `gone:${computer.id}`);
    D.mark();
  }

  // the open one follows the list, and closes once it's back or removed
  function drawAfter() {
    list.draw();
    if (!isShown()) {
      return;
    }

    const now = find(shown.id);
    if (!now) {
      panel.close();
    } else if (JSON.stringify(now) !== JSON.stringify(shown)) {
      openComputer(now);
    }
  }

  panel.el.addEventListener('click', (event) => {
    if (!isShown()) {
      return;
    }
    if (event.target.closest('[data-gone-back]')) {
      askBringBack([shown]);
    } else if (event.target.closest('[data-gone-remove]')) {
      askRemove([shown]);
    }
  });

  D.lists.gone = [
    'Decommissioned',
    'power',
    'Computers taken out of use. What is known about each is kept until it is removed.',
  ];
  D.more.gone = {
    under: 'computers',
    tabs: (make) => make('#seats/gone', D.at() === 'gone', 'power', 'Decommissioned', gone ? gone.length : ''),
    table: 'dv-gone',
    grid,
    rows,
    count: () => (gone ? gone.length : ''),
    can: () => has('seats.view'),
    noun: 'computers',
    load,
    empty: emptyText,
    acts: {
      can: canTick,
      count: () => list.rows().length,
      open: list.openMenu,
    },
  };
  D.onDraw('gone', drawAfter);
})();
