// the list in the windows for members: who is in a group or what somebody is in, with a tick on each
(() => {
  const R = window.RabbidLab;
  const { esc } = R;
  const { keyOf, columns } = R.members;

  function matches(text) {
    const wanted = text.trim().toLowerCase();
    return ({ name, about, where }) => `${name} ${about || ''} ${where || ''}`.toLowerCase().includes(wanted);
  }

  // subject, items, picked, empty and loading are read when it draws, the window is opened for something else every time
  // changed: a tick changed. open: a row was clicked, without it a click ticks the row. part: what the browser keeps its columns under
  function makeList(table, { part, subject, items, picked, empty, loading, changed, open }) {
    const isPicked = (item) => picked().has(keyOf(item));
    let shown = [];

    const grid = R.grid({
      el: table,
      store: 'rabbidlab.members',
      key: () => `${part}.${subject().isMembers ? 'members' : 'groups'}`,
      cols: () => columns(subject(), { opens: Boolean(open) }),
      sort: { key: 'name', dir: 1 },
      lead: R.grid.tickColumn('member', (item) => item.name, keyOf),
      row: (item) => ` tabindex="0" data-key="${esc(keyOf(item))}"`,
      empty: () => esc(empty()),
      loading,
      redraw: draw,
      picked: () => picked().size,
      clear() {
        picked().clear();
        changed();
      },
    });

    function draw() {
      shown = items();
      grid.draw(shown);
      R.grid.ticks(table, 'member', picked());

      // Select all goes for every page of this list
      const all = table.querySelector('[data-member-all]');
      const number = shown.filter(isPicked).length;
      all.checked = number > 0 && number === shown.length;
      all.indeterminate = number > 0 && !all.checked;
      grid.recount();
    }

    function tick(keys, isOn) {
      for (const key of keys) {
        if (isOn) {
          picked().add(key);
        } else {
          picked().delete(key);
        }
      }
      changed();
    }

    function use(row) {
      const { key } = row.dataset;
      if (open) {
        open(shown.find((item) => keyOf(item) === key));
      } else {
        tick([key], !picked().has(key));
      }
    }

    table.addEventListener('click', (event) => {
      if (event.target.matches('[data-member-all]')) {
        tick(shown.map(keyOf), event.target.checked);
        return;
      }
      const isTicked = R.grid.tick(event, table, 'member', picked());
      const row = event.target.closest('[data-key]');
      if (isTicked) {
        changed();
      } else if (isTicked === null && row) {
        use(row);
      }
    });

    table.addEventListener('keydown', (event) => {
      if ((event.key === 'Enter' || event.key === ' ') && event.target.matches('[data-key]')) {
        event.preventDefault();
        use(event.target);
      }
    });

    return { grid, draw };
  }

  Object.assign(R.members, { matches, makeList });
})();
