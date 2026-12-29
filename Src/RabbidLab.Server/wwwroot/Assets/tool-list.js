// the lists in the Tools tab: a tick and a menu on every row, and Actions for the ticked ones
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, toast, none, count } = R;

  const TICKS = R.grid.tickColumn('toolTick');

  // every tool draws its list in here, the grid looks for it
  const LIST_BOX = '<div id="tools-list"></div>';

  // rows gives all of them, draw gets the ones to show. every row needs an id and a name
  function rowList({ key, noun, sort, columns, empty, rows, redraw, openMenu, attributes = () => '', canTick = () => true }) {
    const picked = new Set();

    const grid = R.grid({
      el: () => $('tools-grid'),
      key: `tools-${key}`,
      headButton: true,
      sort,
      cols: columns,
      empty,
      lead: { ...TICKS, cell: (row) => (canTick(row) ? TICKS.cell(row) : '') },
      tail: {
        w: 34,
        cell: (row) => `
          <button type="button" class="tools-more" data-tool-more="${esc(row.id)}" data-tip="Actions"
            aria-label="Actions for ${esc(row.name)}" aria-haspopup="menu">${svg('dots')}</button>`,
      },
      row: (row) => ` data-tool-row="${esc(row.id)}"${attributes(row)}`,
      redraw,
    });

    const button = `
      <button type="button" class="small tools-acts" id="tools-acts" aria-haspopup="menu" disabled>
        Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}
      </button>`;

    function drawTicks() {
      R.grid.ticks($('tools-grid'), 'toolTick', picked);

      const actions = $('tools-acts');
      actions.disabled = !picked.size;
      actions.dataset.tip = picked.size ? `${picked.size.toLocaleString()} selected` : `Select ${noun} first`;

      const number = actions.querySelector('.cnt');
      number.hidden = !picked.size;
      number.textContent = picked.size.toLocaleString();
    }

    function draw(shown) {
      const there = new Set(rows().map((row) => row.id));
      for (const id of picked) {
        if (!there.has(id)) {
          picked.delete(id);
        }
      }

      if (!$('tools-grid')) {
        $('tools-list').innerHTML = '<div class="table" id="tools-grid"></div>';
      }
      grid.draw(shown);
      drawTicks();
    }

    function clear() {
      picked.clear();
      if ($('tools-grid')) {
        drawTicks();
      }
    }

    function clicked(event) {
      const actions = event.target.closest('#tools-acts');
      if (actions) {
        openMenu(actions, rows().filter((row) => picked.has(row.id)));
        return;
      }

      const table = $('tools-grid');
      if (!table?.contains(event.target)) {
        return;
      }

      const ticked = R.grid.tick(event, table, 'toolTick', picked);
      if (ticked) {
        drawTicks();
      }
      if (ticked !== null) {
        return;
      }

      const more = event.target.closest('[data-tool-more]');
      if (more) {
        openMenu(more, rows().filter((row) => row.id === more.dataset.toolMore));
        return;
      }

      // anywhere else on a row ticks it
      if (!event.target.closest('button, a')) {
        event.target.closest('[data-tool-row]')?.querySelector('.tk input')?.click();
      }
    }

    return { button, draw, clear, mount: (pane) => pane.addEventListener('click', clicked) };
  }

  // "Print Spooler was restarted on DC01.", or how many when there's more than one
  function sayDone({ rows, done, problem, verb, did, noun, where }) {
    const only = rows.length === 1 ? rows[0].name : '';
    if (done) {
      toast(`${only ? `${only} was` : count(done, `${noun} was`, `${plural(noun)} were`)} ${did} ${where}.`);
    }
    if (problem) {
      const left = count(rows.length - done, noun, plural(noun));
      toast(`Could not ${verb} ${only || left} ${where}.`, problem, { tone: 'warn' });
    }
  }

  const plural = (noun) => (noun.endsWith('s') ? `${noun}es` : `${noun}s`);

  function waitOrProblem(problem) {
    const list = $('tools-list');
    if (problem) {
      list.innerHTML = none(problem);
    } else if (!$('tools-wait')) {
      list.innerHTML = '<div id="tools-wait"></div>';
      R.skeleton($('tools-wait'), 'rows', 6);
    }
  }

  // a tool that is one list, read again and again: Processes, Services and Drives
  function addList({ id, name, icon, permission, every, noun, about = '', foot = '', find, rowsIn, drawn, ...list }) {
    let state = null;
    const table = rowList({ ...list, key: id, noun: plural(noun), rows: () => state.rows, redraw: draw });

    function reset() {
      state = { rows: [], isRead: false, problem: '', find: '', busy: new Map() };
      table.clear();
    }

    const reader = T.poll({
      tool: id,
      every,
      path: () => id,
      onAnswer: (answer) => {
        Object.assign(state, { rows: rowsIn(answer), isRead: true, problem: '' });
        draw();
      },
      onProblem: (problem) => {
        Object.assign(state, { rows: [], isRead: false, problem });
        draw();
      },
    });

    function draw() {
      if (!T.isShown(id)) {
        return;
      }

      $('tools-live').hidden = !state.isRead;
      $('tools-acts').hidden = !state.isRead;
      if (!state.isRead) {
        waitOrProblem(state.problem);
        return;
      }

      const typed = state.find.trim().toLowerCase();
      table.draw(typed ? state.rows.filter((row) => find(row).toLowerCase().includes(typed)) : state.rows);
      drawn?.();
    }

    function mount(pane) {
      const label = `Filter ${name.toLowerCase()}`;
      const start = find
        ? `<span class="fcombo">
            <input type="search" id="tools-find" autocomplete="off" spellcheck="false" placeholder="${label}" aria-label="${label}">
          </span>`
        : `<span class="tools-as">${about}</span>`;

      pane.innerHTML = `
        <div class="fbar tools-bar">
          ${start}
          ${table.button}
          <span class="tools-live" id="tools-live">Live</span>
        </div>
        ${T.LIST_BOX}
        ${foot ? `<p class="tools-foot">${foot}</p>` : ''}`;

      table.mount(pane);
      if (find) {
        $('tools-find').value = state.find;
        $('tools-find').addEventListener('input', (event) => {
          state.find = event.target.value;
          draw();
        });
      }

      draw();
      reader.read();
    }

    // the row says what's being done to it until it's done
    async function whileBusy(row, words, work, { busy } = state) {
      busy.set(row.id, words);
      draw();
      try {
        await work();
      } finally {
        busy.delete(row.id);
      }
    }

    async function change(rows, { doing, verb, did, sendOne }) {
      const computer = T.computer();
      const before = state;
      const { done, problem } = await R.sendEach(rows, (row) => (
        whileBusy(row, doing, () => sendOne(row, computer), before)
      ));
      if (computer.isOpen()) {
        table.clear();
      }
      sayDone({ rows, done, problem, verb, did, noun, where: `on ${computer.name}` });
      reader.read();
    }

    T.add({ id, name, icon, permission, mount, reset, stop: reader.stop });

    return {
      change,
      whileBusy,
      read: reader.read,
      clear: table.clear,
      isBusy: (row) => state.busy.has(row.id),
      // an empty string when nothing is going on
      busyCell: (row) => (state.busy.has(row.id) ? `<span class="state waiting">${esc(state.busy.get(row.id))}</span>` : ''),
    };
  }

  Object.assign(T, { LIST_BOX, rowList, addList, sayDone, waitOrProblem });
})();
