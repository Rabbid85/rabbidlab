// a heading's menu, and the list of columns to show or hide
(() => {
  const R = window.RabbidLab;
  const G = R.gridParts;

  function openColumns(grid, button) {
    const { layout, options } = grid;
    const canHide = (column) => !column.fixed;
    R.picker.open(button, {
      key: `cols.${layout.nameOf('g')}`,
      right: true,
      stars: false,
      clear: false,
      items: layout.columns().filter(canHide).map(({ key, label }) => ({ key, label })),
      picked: new Set(layout.shown().filter(canHide).map((column) => column.key)),
      change: (picked) => {
        layout.write('cols', [...picked]);
        options.redraw();
      },
      foot: [{
        label: 'Reset columns, order, widths and sort',
        icon: 'refresh',
        run: () => {
          layout.reset();
          options.redraw();
        },
      }],
    });
  }

  function sortItems(grid, column) {
    if (column.nosort) {
      return [];
    }
    return [
      { label: 'Sort A to Z', icon: 'sort', run: () => grid.sort(column.key, 1) },
      { label: 'Sort Z to A', icon: 'sort-za', run: () => grid.sort(column.key, -1) },
      '-',
    ];
  }

  function pinItems(grid, column) {
    const pinned = grid.layout.pins()[column.key];
    const pinTo = (side) => () => {
      grid.layout.pin(column.key, side);
      grid.options.redraw();
    };
    const unpin = { label: 'Unpin', icon: 'pin-off', run: pinTo(null) };
    return [
      pinned === 'left' ? unpin : { label: 'Pin to left', icon: 'pin', run: pinTo('left') },
      pinned === 'right' ? unpin : { label: 'Pin to right', icon: 'pin-right', run: pinTo('right') },
    ];
  }

  function groupItem(grid, column) {
    const { on, keys } = grid.layout.grouping();
    if (on && keys.length === 1 && keys[0] === column.key) {
      return { label: 'Stop grouping', icon: 'list', run: () => grid.groupBy(keys, false) };
    }
    return { label: 'Group by this column', icon: 'list', run: () => grid.groupBy([column.key]) };
  }

  function hideColumn(grid, column) {
    const others = grid.layout.shown().filter((other) => !other.fixed && other.key !== column.key);
    grid.layout.write('cols', others.map((other) => other.key));
    grid.options.redraw();
  }

  function openHeadingMenu(grid, button) {
    const { layout } = grid;
    const column = layout.columnOf(button.dataset.gridMenu);

    R.picker.menu(button, [
      ...sortItems(grid, column),
      ...pinItems(grid, column),
      '-',
      !column.fixed && !column.nogroup && groupItem(grid, column),
      !column.fixed && { label: 'Hide column', icon: 'eye-off', run: () => hideColumn(grid, column) },
      '-',
      { label: 'Autosize all columns', icon: 'fit', run: () => G.fitColumns(grid, layout.shown().map(({ key }) => key)) },
      { label: 'Choose columns', icon: 'columns', run: () => openColumns(grid, button) },
    ], { key: `col.${layout.nameOf('g')}.${column.key}` });
  }

  Object.assign(G, { openColumns, openHeadingMenu });
})();
