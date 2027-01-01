// every table in the app. a page gives its columns and rows, this does the rest
(() => {
  const R = window.RabbidLab;
  const G = R.gridParts;
  const { valueOf } = G;
  const owners = new WeakMap(); // table -> the grid that drew it last, side panels keep making new tables

  function sortClicked(grid, key) {
    const sort = grid.layout.sortBy();
    grid.sort(key, sort?.key === key ? -sort.dir : 1);
  }

  function toggleGroup(grid, id) {
    grid.fold(id, !grid.closed.has(id));
    grid.options.redraw();
  }

  function clicked(grid, event) {
    const button = event.target.closest('[data-grid-cols], [data-grid-menu], [data-grid-group], [data-grid-sort]');
    if (!button) {
      return;
    }

    const { gridMenu, gridGroup, gridSort } = button.dataset;
    if (gridMenu) {
      G.openHeadingMenu(grid, button);
    } else if (gridGroup) {
      toggleGroup(grid, gridGroup);
    } else if (gridSort) {
      sortClicked(grid, gridSort);
    } else {
      G.openColumns(grid, button);
    }
  }

  function keyPressed(grid, event) {
    if (event.target.matches('[data-grid-group]') && ['Enter', ' '].includes(event.key)) {
      event.preventDefault();
      toggleGroup(grid, event.target.dataset.gridGroup);
    }
  }

  function edgeDoubleClicked(grid, event) {
    const grip = event.target.closest('[data-grid-grip]');
    if (grip) {
      G.fitColumns(grid, [grip.dataset.gridGrip]);
    }
  }

  function own(table, grid) {
    if (!owners.has(table)) {
      table.addEventListener('click', (event) => clicked(owners.get(table), event));
      table.addEventListener('keydown', (event) => keyPressed(owners.get(table), event));
      table.addEventListener('dblclick', (event) => edgeDoubleClicked(owners.get(table), event));
      table.addEventListener('pointerdown', (event) => G.headingPressed(owners.get(table), event));
    }
    owners.set(table, grid);
  }

  // grey rows, each block under its own heading
  function drawLoading(table, columns) {
    const place = table.querySelector(':scope > .grid-loading');
    const headings = [...table.querySelectorAll(':scope > .th > div')];
    if (table.clientWidth) {
      place.style.width = `${table.clientWidth}px`; // the columns can be wider than what shows
    }

    R.skeleton(place, 'grid', 8, {
      widths: headings.length > 1 ? headings.map((heading) => heading.offsetWidth) : null,
      lead: headings[0].classList.contains('lead'),
      tail: true,
      cols: columns,
    });
  }

  // gives back the rows on the page in the order they're shown
  function draw(grid, list) {
    if (grid.busy()) {
      grid.isWaiting = true;
      return grid.rows;
    }

    let page;
    const { rows, headings, body } = G.tableParts(grid, list, (places, shown) => {
      page = G.pageOf(grid, places, shown);
      return page;
    });
    const isLoading = !list.length && grid.loading();
    const table = grid.element();
    const rowSize = G.rowSize();
    grid.rows = rows;
    grid.total = list.length;

    own(table, grid);
    grid.layout.setTracks(table);
    table.classList.add('dgrid', 'paged');
    table.classList.toggle('compact', rowSize === 'compact');
    table.classList.toggle('relaxed', rowSize === 'relaxed');

    const isNew = R.redraw(table, headings + (isLoading ? '<div class="grid-loading"></div>' : body));
    if (isNew && isLoading) {
      drawLoading(table, grid.layout.shown().length);
    }
    G.drawPager(grid, table, page);
    G.drawTools(grid);
    return rows;
  }

  // one of several tables that share their columns
  function tableOf(grid, list, names) {
    grid.layout.setTracks(grid.element());
    const { headings, body } = G.tableParts(grid, list);
    return `<div class="table dgrid ${G.rowSize()} ${names}">${headings}${body}</div>`;
  }

  function saveRows(grid, list, file) {
    const shown = grid.layout.shown();
    const headings = shown.map((column) => column.label);
    const lines = G.sorted(grid, list).map((row) => shown.map((column) => (column.text || column.get)(row)));
    R.saveCsv(file, [headings, ...lines]);
  }

  // options: el, key, store, cols, sort, group, lead, tail, row, rowClass, empty, loading, picked, clear, headButton, redraw
  function makeGrid(options) {
    const layout = G.layoutOf(options);
    const closed = new Set(); // groups, until the page is opened again

    const grid = {
      options,
      layout,
      closed,
      pageOn: new Map(), // the page each list is on, one grid can show several
      rows: [],
      total: 0,
      dragging: '',
      element: () => valueOf(options.el),
      key: () => valueOf(options.key),
      loading: () => Boolean(valueOf(options.loading)),
      busy: () => Boolean(grid.dragging),
      cols: layout.columns,
      shown: layout.shown,
      sortBy: layout.sortBy,
      text: G.text,
      sorted: (list) => G.sorted(grid, list),
      draw: (list) => draw(grid, list),
      table: (list, names = '') => tableOf(grid, list, names),
      csv: (list, file) => saveRows(grid, list, file),
      tools: (bar, sizeBar) => G.setTools(grid, bar, sizeBar),
      recount: () => G.drawCount(grid),
      turn: (page) => G.turn(grid, page),

      fold(id, isClosed) {
        if (isClosed) {
          closed.add(id);
        } else {
          closed.delete(id);
        }
      },

      sort(key, dir) {
        layout.write('sort', { key, dir });
        grid.pageOn.delete(grid.key());
        options.redraw();
      },

      groupBy(keys, on = keys.length > 0) {
        layout.write('group', { on, keys });
        grid.pageOn.delete(grid.key());
        options.redraw();
      },
    };

    if (grid.element()) {
      own(grid.element(), grid);
    }
    return grid;
  }

  // for tiles, that still have columns to filter by
  makeGrid.columns = (columns) => ({
    cols: () => valueOf(columns) || [],
    text: G.text,
  });

  // the whole row follows the link in it. selecting text in a row isn't a click
  makeGrid.opens = (table, link) => {
    const open = (row) => row?.querySelector(link)?.click();

    table.addEventListener('click', (event) => {
      if (!event.target.closest('a, button, input, label') && !String(getSelection())) {
        open(event.target.closest('.tr'));
      }
    });
    table.addEventListener('keydown', (event) => {
      if (event.key === 'Enter' && event.target.matches('.tr')) {
        open(event.target);
      }
    });
  };

  R.grid = makeGrid;
})();
