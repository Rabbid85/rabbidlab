// lists with a tick on every row: the clicks, the Actions menu, and deleting several at once
(() => {
  const R = window.RabbidLab;
  const { toast, sure } = R;

  // grid is a function because most lists only make theirs when they're first opened
  function tickedList({ table, attr, grid, rows, file, open, changed }) {
    const picked = new Set();

    function pickedRows() {
      return rows().filter((row) => picked.has(row.id));
    }

    function draw() {
      R.grid.ticks(table, attr, picked);
      changed?.();
    }

    function clear() {
      picked.clear();
      draw();
    }

    // first goes above Export, last goes at the bottom in red
    function openActions(button, { first = [], last = [], note = '', pick }) {
      R.actions.open(button, {
        items: [
          ...first,
          { act: 'export', label: 'Export selected' },
          { act: 'clear', label: 'Clear selection' },
          ...(last.length ? ['-', ...last] : []),
        ],
        note,
        pick: (act) => {
          if (act === 'export') {
            grid().csv(grid().sorted(pickedRows()), file);
          } else if (act === 'clear') {
            clear();
          } else {
            pick(act, pickedRows());
          }
        },
      });
    }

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

    return { picked, rows: pickedRows, draw, clear, openActions };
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
