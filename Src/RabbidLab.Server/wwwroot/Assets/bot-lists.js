// the lists on a bot's page: a table with ticks, the Actions menu, and a row in the side panel. The commands and the log are here
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { esc, svg, panel, muted, nameCell, qa, send, toast } = R;

  function nameColumn(label, w, icon) {
    return {
      key: 'name',
      label,
      w,
      on: true,
      fixed: true,
      get: (row) => row.name,
      cell: (row) => nameCell(icon, row.name),
    };
  }

  function textColumn(key, label, w, textOf = (row) => row[key] || '') {
    return { key, label, w, on: true, get: textOf, text: textOf, cell: (row) => muted(textOf(row)) };
  }

  function timeColumn(key, label, w) {
    const textOf = (row) => (row[key] ? R.when(row[key]) : '');
    return {
      key,
      label,
      w,
      on: true,
      nofilter: true,
      get: (row) => new Date(row[key] || 0).getTime(),
      text: textOf,
      cell: (row) => muted(textOf(row)),
    };
  }

  function makeCard() {
    const card = document.createElement('div');
    card.className = 'gcard';
    card.innerHTML = `
      <div class="gbar">
        <button type="button" class="small" data-bt-acts aria-haspopup="menu" disabled>
          Actions<b class="cnt" hidden></b>${svg('chevron-down')}
        </button>
        <div data-bt-tools></div>
        <span data-bt-rows></span>
        <span class="grow"></span>
      </div>
      <div class="table adt drows"></div>`;
    return card;
  }

  // columns, rows, sort, empty and isLoading are the table's, and adder is the button that makes one: { attribute, label }
  // actions are the Actions menu's own, and run does one of them
  // buttons are the side panel's for a row: { icon, label, run }. under is the line below the name, more goes at the end
  function makeList(key, { icon, columns, rows, sort, empty, isLoading, adder, actions, run, buttons, under, more }) {
    const owner = `bot-${key}`;
    const card = makeCard();
    const table = card.querySelector('.table');
    const bar = card.querySelector('.gbar');
    const grids = {};
    let shownButtons = [];

    // each platform has columns of its own
    function grid() {
      const { platform } = B.open();
      grids[platform] ||= R.grid({
        el: table,
        key: owner,
        sort: sort(platform),
        lead: R.grid.tickColumn('btTick'),
        cols: columns(platform),
        row: (row) => ` data-row="${esc(row.id)}" tabindex="0"`,
        rowClass: (row) => (panel.shows(owner, row.id) ? 'dw-on' : ''),
        empty: () => empty,
        loading: () => Boolean(isLoading?.()),
        redraw: drawRows,
        picked: () => list.rows().length,
        clear: () => list.clear(),
      });
      return grids[platform];
    }

    const list = R.tickedList({
      table,
      attr: 'btTick',
      grid,
      rows,
      file: owner,
      button: card.querySelector('[data-bt-acts]'),
      tip: 'Select rows first',
      menu: openActions,
      open: (id) => {
        if (panel.shows(owner, id)) {
          panel.close();
        } else {
          rows().filter((row) => row.id === id).forEach(openRow);
        }
      },
    });

    function drawRows() {
      if (!B.open() || !card.isConnected) {
        return;
      }
      grid().tools(card.querySelector('[data-bt-tools]'), card.querySelector('[data-bt-rows]'));
      grid().draw(rows());
      list.draw();
    }

    function draw(body) {
      bar.querySelector('[data-bt-adder]')?.remove();
      const button = B.mayManage() && adder?.();
      if (button) {
        bar.insertAdjacentHTML('afterbegin', B.button(`data-bt-adder ${button.attribute}`, 'plus', button.label));
      }
      body.append(card);
      drawRows();
    }

    function openRow(row) {
      const facts = columns(B.open().platform)
        .filter((column) => !column.fixed && !column.isUnderName)
        .map((column) => [column.label, esc(column.text(row) || 'None')]);
      shownButtons = (B.mayManage() && buttons?.(row)) || [];
      const buttonsHtml = shownButtons.map(({ isEdit, icon: picture, label }, index) => (isEdit
        ? R.editButton(`data-bt-do="${index}"`)
        : qa(`data-bt-do="${index}"`, picture, label)));

      panel.body.innerHTML = `
        ${R.head(icon, row.name, under(row))}
        ${buttonsHtml.length ? `<div class="dw-bar">${buttonsHtml.join('')}</div>` : ''}
        ${R.strip(facts)}
        ${more?.(row) || ''}`;
      panel.open(owner, row.id);
      drawRows();
    }

    panel.el.addEventListener('click', ({ target }) => {
      const button = panel.is(owner) && target.closest('[data-bt-do]');
      if (button) {
        shownButtons[button.dataset.btDo].run();
      }
    });
    // the row it showed isn't marked any more
    panel.el.addEventListener('close', drawRows);

    function openActions(place, ticked) {
      const last = (B.mayManage() && actions?.(ticked.length)) || [];
      list.openActions(place, ticked, { last, pick: run });
    }

    function leave() {
      list.picked.clear();
      drawRows();
    }

    return { draw, drawRows, leave };
  }

  // the same for every row that was ticked in the list
  async function forEachRow(key, rows, sendOne, done) {
    const result = await R.sendEach(rows, sendOne);
    if (result.problem) {
      B.failed({ message: result.problem });
    } else if (result.done) {
      toast(done);
    }
    B.pages[key].leave();
    panel.close();
    await B.reload().catch(() => {});
  }

  const setCommand = (row, isOn) => send(B.pathOf(B.open().id, '/commands'), { command: row.id, on: isOn });

  function commandButtons(row) {
    return [{
      icon: 'power',
      label: row.on ? 'Turn off' : 'Turn on',
      run: () => {
        panel.close();
        B.change('/commands', { command: row.id, on: !row.on }, `${row.name} turned ${row.on ? 'off' : 'on'}.`);
      },
    }];
  }

  const COMMAND_COLUMNS = [
    nameColumn('Command', 140, 'code'),
    { ...textColumn('about', 'What it does', 280), isUnderName: true },
    textColumn('who', 'Who can use it', 230),
    textColumn('state', 'State', 90),
  ];

  B.pages.commands = makeList('commands', {
    icon: 'code',
    columns: () => COMMAND_COLUMNS,
    rows: () => (B.open()?.commands || []).map((command) => ({
      ...command,
      id: command.name,
      name: `/${command.name}`,
      state: command.on ? 'On' : 'Off',
    })),
    sort: () => ({ key: 'name', dir: 1 }),
    empty: '',
    actions: () => [{ act: 'on', label: 'Turn on' }, { act: 'off', label: 'Turn off' }],
    run: (act, rows) => forEachRow('commands', rows, (row) => setCommand(row, act === 'on'), `Commands turned ${act}.`),
    buttons: commandButtons,
    under: (row) => row.about,
  });

  const ACTIVITY_COLUMNS = [
    nameColumn('What happened', 380, 'history'),
    textColumn('by', 'By', 160),
    timeColumn('at', 'When', 180),
  ];

  B.pages.activity = {
    icon: 'history',
    name: 'Activity',
    ...makeList('activity', {
      icon: 'history',
      columns: () => ACTIVITY_COLUMNS,
      rows: () => (B.open()?.log || []).map((line, index) => ({ ...line, id: String(index), name: line.text })),
      sort: () => ({ key: 'at', dir: -1 }),
      empty: 'Nothing yet.',
      under: () => 'Activity',
    }),
  };

  B.lists = { makeList, forEachRow, nameColumn, textColumn, timeColumn };
})();
