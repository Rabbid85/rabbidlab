// lists with a tick on every row: the clicks, the Actions menu, the right-click, and deleting several at once
(() => {
  const R = window.RabbidLab;
  const { toast, sure } = R;

  // grid is a function because most lists only make theirs when they're first opened
  // button is its Actions button, tip what that says with nothing ticked. menu opens the Actions menu: it gets where, and the rows it's for
  function tickedList({ table, attr, grid, rows, file, open, changed, button, tip, menu }) {
    const picked = new Set();

    function rowsOf(keys) {
      return rows().filter((row) => keys.has(row.id));
    }

    const pickedRows = () => rowsOf(picked);

    function draw() {
      R.grid.ticks(table, attr, picked);
      if (button) {
        R.grid.actions(button, pickedRows().length, tip);
        grid().recount();
      }
      changed?.();
    }

    function clear() {
      picked.clear();
      draw();
    }

    // a row that was only right-clicked wasn't ticked, so the ticks on the others stay
    function untick(done) {
      for (const { id } of done) {
        picked.delete(id);
      }
      draw();
    }

    // first goes above Export, last goes at the bottom in red
    function openActions(place, forRows, { first = [], last = [], note = '', pick }) {
      R.actions.open(place, {
        items: [
          ...first,
          { act: 'export', label: 'Export to CSV' },
          ...(last.length ? ['-', ...last] : []),
        ],
        note,
        pick: (act) => {
          if (act === 'export') {
            grid().csv(grid().sorted(forRows), file);
          } else {
            pick(act, forRows);
          }
        },
      });
    }

    const openMenu = (from) => menu(from, pickedRows());
    button?.addEventListener('click', () => openMenu(button));
    R.grid.rightClick(table, attr, () => picked, (place, keys) => menu(place, rowsOf(keys)));

    table.addEventListener('click', (event) => {
      const ticked = R.grid.tick(event, table, attr, picked);
      if (ticked) {
        draw();
      }
      if (ticked !== null) {
        return;
      }

      // a row's own controls do their own thing
      const row = !event.target.closest('button, input, select, a') && event.target.closest('[data-row]');
      if (row) {
        open(row.dataset.row);
      }
    });

    table.addEventListener('keydown', ({ key, target }) => {
      if (key === 'Enter' && target.matches('[data-row]')) {
        open(target.dataset.row);
      }
    });

    return { picked, rows: pickedRows, draw, clear, untick, openActions, openMenu };
  }

  // one request each, so one that fails doesn't stop the rest
  async function sendEach(rows, sendOne) {
    let done = 0;
    let problem = '';

    for (const row of rows) {
      try {
        await sendOne(row);
        done += 1;
      } catch (error) {
        if (error.cancelled) {
          break;
        }
        problem ||= error.message;
      }
    }

    return { done, problem };
  }

  function deleteRows({ rows, noun, nouns = `${noun}s`, lead, sendOne, after }) {
    if (!rows.length) {
      return;
    }

    const only = rows.length === 1 ? rows[0].name : '';
    const title = only ? `Delete ${only}?` : `Delete ${rows.length} ${nouns}?`;

    sure(title, lead, 'Delete', async () => {
      const { done, problem } = await sendEach(rows, sendOne);

      // they closed Confirm it's you
      if (!done && !problem) {
        return;
      }

      await after();

      if (problem) {
        toast(`Could not delete ${only || `some ${nouns}`}.`, problem, { tone: 'warn' });
      } else if (only) {
        toast(`${noun[0].toUpperCase()}${noun.slice(1)} deleted.`, only);
      } else {
        toast(`${done} ${nouns} deleted.`);
      }
    });
  }

  Object.assign(R, { tickedList, sendEach, deleteRows });
})();
