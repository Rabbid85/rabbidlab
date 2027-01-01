// the grid's part of a list bar: Group by, the count with Clear, and compact or relaxed rows
(() => {
  const R = window.RabbidLab;
  const G = R.gridParts;
  const { esc, svg, count } = R;
  const ROW_SIZES = [
    { size: 'compact', tip: 'Compact rows', icon: 'view-list' },
    { size: 'relaxed', tip: 'Relaxed rows', icon: 'view-rows' },
  ];
  const gridOn = new WeakMap(); // a bar -> the grid it shows, several lists can share one

  function countText(grid) {
    if (grid.loading()) {
      return '';
    }

    const items = count(grid.total, 'item');
    const ticked = G.valueOf(grid.options.picked);
    if (!ticked) {
      return items;
    }
    // the filter can hide some of them
    return ticked > grid.total ? `${ticked.toLocaleString()} selected` : `${ticked.toLocaleString()} of ${items} selected`;
  }

  function rowSizeButton({ size, tip, icon }) {
    return `
      <button type="button" data-density="${size}" aria-pressed="${G.rowSize() === size}" data-tip="${tip}" aria-label="${tip}">
        ${svg(icon)}
      </button>`;
  }

  function groupByHtml(grid) {
    const { on, columns } = grid.layout.grouping();
    const names = columns.map((column) => column.label).join(', ');
    return `
      <label class="gby">
        <input type="checkbox" data-grid-group-on${on && names ? ' checked' : ''}>
        <span>Group by</span>
      </label>
      <button type="button" class="gby-pick" data-grid-group-pick>${esc(names || 'Select a column')}${svg('chevron-down', 'chev')}</button>
      <span class="gcount"></span>
      ${grid.options.clear ? '<button type="button" class="linkish gclear" data-grid-clear hidden>Clear</button>' : ''}`;
  }

  function drawTools(grid) {
    const { bar, sizeBar } = grid;
    if (!bar || gridOn.get(bar) !== grid) {
      return;
    }

    const sizes = `<div class="vswitch">${ROW_SIZES.map(rowSizeButton).join('')}</div>`;
    R.redraw(bar, groupByHtml(grid) + (sizeBar ? '' : `<span class="grow"></span>${sizes}`));
    if (sizeBar) {
      R.redraw(sizeBar, sizes);
    }
    drawCount(grid);
  }

  function drawCount(grid) {
    if (!grid.bar || gridOn.get(grid.bar) !== grid) {
      return;
    }
    grid.bar.querySelector('.gcount').textContent = countText(grid);
    const clear = grid.bar.querySelector('[data-grid-clear]');
    if (clear) {
      clear.hidden = !G.valueOf(grid.options.picked);
    }
  }

  function pickGroups(grid, button) {
    const { layout } = grid;
    R.picker.open(button, {
      key: `group.${layout.nameOf('g')}`,
      items: layout.columns().filter((column) => !column.fixed && !column.nogroup).map(({ key, label }) => ({ key, label })),
      picked: new Set(layout.grouping().keys),
      change: (picked) => grid.groupBy([...picked]),
    });
  }

  // turned on with nothing picked yet, it asks what to group by
  function groupToggled(grid, box) {
    const { keys } = grid.layout.grouping();
    if (!box.checked || keys.length) {
      grid.groupBy(keys, box.checked);
      return;
    }

    box.checked = false;
    const pick = grid.bar.querySelector('[data-grid-group-pick]');
    pickGroups(grid, pick.offsetParent ? pick : box.closest('.gby'));
  }

  function toolClicked(grid, target) {
    if (target.closest('[data-grid-clear]')) {
      grid.options.clear();
      return;
    }

    const size = target.closest('[data-density]');
    if (size) {
      G.setRowSize(size.dataset.density);
      grid.options.redraw();
      return;
    }

    const pick = target.closest('[data-grid-group-pick]');
    if (pick) {
      pickGroups(grid, pick);
    }
  }

  function useBar(element, grid) {
    if (!gridOn.has(element)) {
      element.addEventListener('click', (event) => toolClicked(gridOn.get(element), event.target));
      element.addEventListener('change', (event) => {
        if (event.target.matches('[data-grid-group-on]')) {
          groupToggled(gridOn.get(element), event.target);
        }
      });
    }
    gridOn.set(element, grid);
  }

  // sizeBar: where the row size goes when it isn't at the end of the bar
  function setTools(grid, bar, sizeBar = null) {
    grid.bar = bar;
    grid.sizeBar = sizeBar;
    bar.classList.add('gtools');
    [bar, sizeBar].filter(Boolean).forEach((element) => useBar(element, grid));
    drawTools(grid);
  }

  Object.assign(G, { drawTools, drawCount, setTools });
})();
