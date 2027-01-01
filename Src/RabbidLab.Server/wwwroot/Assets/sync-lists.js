// the two lists of the Sync page: the DCs with Microsoft 365, and the recent changes
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, toMs } = R;
  const { sync } = R;
  const { at, eventIcon, eventWord, iconOf, isThere, m365Label, stateCell } = sync.parts;
  const { column } = R.directoryParts;

  const STORE = 'rabbidlab.sync';
  const CHANGE_ICONS = {
    ok: 'check',
    pending: 'history',
    unknown: 'alert',
  };

  // --- the rows ---
  function dcRow(dc) {
    return {
      key: `dc:${dc.name}`,
      name: dc.name,
      where: [dc.site, dc.readOnly && 'read-only'].filter(Boolean).join(', ') || dc.host,
      part: dc,
      label: dc.label,
    };
  }

  function dcRows() {
    const { dcs, m365 } = sync.data;
    const rows = dcs.map(dcRow);
    if (m365) {
      rows.push({
        key: 'm365',
        name: 'Microsoft 365',
        where: `Entra Connect on ${m365.server}`,
        part: m365,
        label: m365Label(m365),
      });
    }
    return rows;
  }

  function eventRow(event) {
    return {
      key: `feed:${event.id}`,
      at: event.at,
      kind: event.kind,
      isProblem: event.s !== 'ok',
      where: `${event.from} → ${event.to}`,
      name: event.name,
      what: event.what,
      state: event.s,
      word: eventWord(event),
      icon: eventIcon(event),
    };
  }

  function stateOf(change, names) {
    if (names.every((name) => isThere(change.places[name]))) {
      return 'ok';
    }
    return names.some((name) => change.places[name] === 'pending') ? 'pending' : 'unknown';
  }

  function changeRow(change) {
    const names = sync.dcNames();
    const state = stateOf(change, names);
    const reached = names.filter((name) => isThere(change.places[name])).length;
    return {
      key: `chg:${change.id}`,
      at: change.at,
      kind: change.kind,
      isProblem: state === 'pending',
      where: change.on || 'Unknown DC',
      name: change.name,
      what: change.what,
      state,
      word: state === 'ok' ? 'Replicated to all DCs' : `Replicated to ${reached} of ${names.length} DCs`,
      icon: CHANGE_ICONS[state],
    };
  }

  // a change we copied ourselves already has a row, unless the object changed again after that
  function wasCopied(change) {
    return sync.data.feed.some((event) => event.change === change.id && toMs(event.at) >= toMs(change.at));
  }

  function isShown(row) {
    if (sync.filter === 'bad') {
      return row.isProblem;
    }
    return sync.filter === 'all' || row.kind === sync.filter;
  }

  function changeRows() {
    const alone = sync.data.changes.filter((change) => !wasCopied(change));
    return [...sync.data.feed.map(eventRow), ...alone.map(changeRow)].filter(isShown);
  }

  // --- the columns ---
  function dcCell(row) {
    const id = `sy-fk-${row.key.replace(/\W/g, '-')}`;
    return `<span class="sy-name">${sync.flask.html(id)}<b class="ell">${esc(row.name)}</b></span>`;
  }

  const DC_COLUMNS = [
    column('name', 'Domain controller', 260, (row) => row.name, { fixed: true, cell: dcCell }),
    column('where', 'Where', 260, (row) => row.where, { on: true }),
    // the flask's paint writes the words
    column('state', 'State', 340, (row) => row.label, {
      on: true,
      word: (row) => row.label,
      cell: () => '<span class="sy-st"><span class="sy-lab"></span></span>',
    }),
  ];

  const CHANGE_COLUMNS = [
    column('when', 'When', 150, (row) => toMs(row.at), {
      on: true,
      nogroup: true,
      text: (row) => row.at,
      cell: (row) => R.ell(at(row.at), 'muted'),
    }),
    column('where', 'Where', 180, (row) => row.where, { on: true }),
    column('name', 'Name', 240, (row) => row.name, {
      fixed: true,
      cell: (row) => `<span class="sy-obj">${svg(iconOf(row.kind))}<b>${esc(row.name)}</b></span>`,
    }),
    column('what', 'Change', 360, (row) => row.what, { on: true }),
    column('result', 'Result', 210, (row) => row.word, {
      on: true,
      cell: (row) => stateCell(row.state, row.icon, row.word),
    }),
  ];

  // --- the lists ---
  const dcs = {
    table: 'sy-rows',
    tools: 'sy-dc-tools',
    button: 'sy-dc-act',
    attr: 'syDc',
    tip: 'Select rows first',
    file: 'sync-domain-controllers-selected',
    ticked: new Set(),
    rows: dcRows,
    grid: null,
  };
  const changes = {
    table: 'sy-feed',
    tools: 'sy-feed-tools',
    button: 'sy-feed-act',
    attr: 'syChg',
    tip: 'Select changes first',
    file: 'sync-changes-selected',
    ticked: new Set(),
    rows: changeRows,
    grid: null,
  };
  const LISTS = [dcs, changes];

  function makeGrid(list, options) {
    list.grid = R.grid({
      el: $(list.table),
      store: STORE,
      lead: R.grid.tickColumn(list.attr, (row) => row.name, (row) => row.key),
      row: (row) => ` data-sy-open="${esc(row.key)}"`,
      redraw: () => sync.draw(),
      picked: () => list.ticked.size,
      clear() {
        list.ticked.clear();
        drawTicks(list);
      },
      ...options,
    });
  }

  // a grid listens on its own table, so new tables need new grids
  function make() {
    makeGrid(dcs, {
      key: 'dcs',
      cols: DC_COLUMNS,
      tail: { w: 8, cell: () => '<span class="sy-ln"><i></i></span>' },
      row: (row) => ` data-sy-open="${esc(row.key)}" data-s="idle"`,
      empty: 'No domain controllers found.',
    });
    makeGrid(changes, {
      key: 'changes',
      cols: CHANGE_COLUMNS,
      sort: { key: 'when', dir: -1 },
      empty: () => (sync.filter === 'all' ? 'No changes in the last day.' : 'No changes of this kind.'),
    });
  }

  const actionsButton = ({ button, tip }) => `
    <button type="button" class="small" id="${button}" aria-haspopup="menu" disabled data-tip="${tip}">
      Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}
    </button>`;

  function drawTicks(list) {
    R.grid.ticks($(list.table), list.attr, list.ticked);
    R.grid.actions($(list.button), list.ticked.size, list.tip);
    list.grid.recount();
  }

  function forgetGone(list, rows) {
    const keys = new Set(rows.map((row) => row.key));
    for (const key of list.ticked) {
      if (!keys.has(key)) {
        list.ticked.delete(key);
      }
    }
  }

  function draw() {
    for (const list of LISTS) {
      const rows = list.rows();
      forgetGone(list, rows);
      list.grid.tools($(list.tools));
      list.grid.draw(rows);
      drawTicks(list);
    }
    for (const row of dcs.rows()) {
      const line = $(dcs.table).querySelector(`[data-sy-open="${CSS.escape(row.key)}"]`);
      if (line) {
        sync.flask.paint(line, row.part, row.label);
      }
    }
  }

  function openActions(list, place, keys) {
    R.actions.open(place, {
      items: [{ act: 'export', label: 'Export to CSV' }],
      pick: () => list.grid.csv(list.grid.sorted(list.rows().filter((row) => keys.has(row.key))), list.file),
    });
  }

  // the tables are made later, the page is always there
  for (const list of LISTS) {
    R.grid.rightClick($('page-sync'), list.attr, () => list.ticked, (place, keys) => openActions(list, place, keys));
  }

  // true when it was a tick or the Actions button, so nothing else opens
  function click(event) {
    for (const list of LISTS) {
      const table = $(list.table);
      const changed = table?.contains(event.target) ? R.grid.tick(event, table, list.attr, list.ticked) : null;
      if (changed) {
        drawTicks(list);
      }
      if (changed !== null) {
        return true;
      }
      if (event.target.closest(`#${list.button}`)) {
        openActions(list, $(list.button), list.ticked);
        return true;
      }
    }
    return false;
  }

  sync.lists = {
    make,
    draw,
    click,
    dcButton: () => actionsButton(dcs),
    changeButton: () => actionsButton(changes),
  };
})();
