// the chips in a filter bar, each a column with its values to tick, and the bar opened out with all of them
(() => {
  const R = window.RabbidLab;
  const F = R.filter;
  const { esc, svg, saved, save } = R;
  const NONE = 'None'; // a row with nothing in that column
  const CHIPS = 5; // when nobody chose any
  const MOST_VALUES = 40; // more than that isn't worth a chip
  const NUMBERISH = /^[\d.,\s]+(%|gb|mb|ms|min|h|days?|hours?|minutes?)?$/i;
  const byName = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });

  // skip leaves out one chip
  function chipTests(bar, skip) {
    const { text } = bar.grid();
    return Object.entries(bar.state().chips)
      .map(([key, values]) => ({ values, column: key === skip ? null : bar.columnOf(key) }))
      .filter(({ column, values }) => column && values.size)
      .map(({ column, values }) => (row) => values.has(text(column, row) || NONE));
  }

  // a handful of values that rows share, not numbers or times
  function isWorthAChip(column, rows, text) {
    const most = Math.min(MOST_VALUES, Math.max(2, rows.length * 0.6));
    const values = new Set();
    for (const row of rows) {
      const value = column.get(row);
      if (typeof value === 'number' && value > 1e11) {
        return false; // a time
      }
      values.add(text(column, row));
      if (values.size > most + values.has('')) {
        return false;
      }
    }

    values.delete('');
    return values.size > 1 && ![...values].every((value) => NUMBERISH.test(value));
  }

  function usualChips(bar) {
    const chosen = saved(`${bar.name()}.chips`);
    if (chosen) {
      return chosen.filter(bar.columnOf);
    }

    const { cols, text } = bar.grid();
    const rows = bar.rows();
    const columns = cols().filter((column) => !column.nofilter);
    const keys = columns.filter((column) => column.filter).map((column) => column.key);
    for (const column of columns.filter((other) => !other.filter)) {
      if (keys.length >= CHIPS) {
        break;
      }
      if (isWorthAChip(column, rows, text)) {
        keys.push(column.key);
      }
    }
    return keys.slice(0, CHIPS);
  }

  // a link can pick something in a column that has no chip, then it gets one
  function shownChips(bar) {
    const { chips } = bar.state();
    const picked = Object.keys(chips).filter((key) => chips[key].size && bar.columnOf(key));
    return [...new Set([...usualChips(bar), ...picked])];
  }

  // rows: what is left once everything else that's picked is applied
  function valuesOf(bar, key, rows) {
    const column = bar.columnOf(key);
    const { text } = bar.grid();
    const found = new Map(); // value -> how many rows have it, and what the column sorts it by
    for (const row of rows) {
      const value = text(column, row) || NONE;
      const entry = found.get(value);
      if (entry) {
        entry.number += 1;
      } else {
        found.set(value, { number: 1, rank: column.get(row) });
      }
    }

    // in the column's own order when that isn't its words, like a status
    const isRanked = [...found.values()].every(({ rank }) => typeof rank === 'number');
    const rankOf = (value) => (isRanked ? found.get(value)?.rank : null);
    const compareRank = (a, b) => (rankOf(a) != null && rankOf(b) != null ? rankOf(a) - rankOf(b) : 0);
    const compare = (a, b) => (a === NONE) - (b === NONE) || compareRank(a, b) || byName.compare(a, b);

    return [...new Set([...found.keys(), ...bar.picked(key)])]
      .sort(compare)
      .map((value) => ({ key: value, label: value, n: found.get(value)?.number || 0 }));
  }

  function chipHtml(bar, key) {
    const values = bar.picked(key);
    const picked = values.length === 1 ? values[0] : `${values.length} selected`;
    return `
      <button type="button" class="fchip${values.length ? ' set' : ''}" data-fb="chip" data-k="${esc(key)}">
        <span>${esc(bar.columnOf(key).label)}</span>
        ${values.length ? `<b class="ell">${esc(picked)}</b>` : ''}
        ${svg('chevron-down', 'chev')}
      </button>`;
  }

  function openValues(bar, button) {
    const key = button.dataset.k;
    R.picker.open(button, {
      key: `chip.${bar.name()}.${key}`,
      stars: false,
      items: valuesOf(bar, key, bar.rows().filter(bar.test(key))),
      picked: bar.valuesPicked(key),
      change: bar.redraw,
    });
  }

  // any column can have a chip, the ones above are only where it starts
  function openChipList(bar, button) {
    const picked = new Set(shownChips(bar));
    R.picker.open(button, {
      key: `chips.${bar.name()}`,
      picked,
      items: bar.grid().cols().filter((column) => !column.nofilter || picked.has(column.key)).map(({ key, label }) => ({ key, label })),
      change: () => {
        const { chips } = bar.state();
        save(`${bar.name()}.chips`, [...picked]);
        Object.keys(chips).filter((key) => !picked.has(key)).forEach((key) => delete chips[key]);
        bar.redraw();
      },
    });
  }

  function isHidden(value, text) {
    return Boolean(text) && !value.toLowerCase().includes(text.trim().toLowerCase());
  }

  function valueRow({ key, label, n }, isPicked, find) {
    return `
      <label class="xpick-row"${isHidden(label, find) ? ' hidden' : ''}>
        <input type="checkbox" data-fw="${esc(key)}"${isPicked ? ' checked' : ''}>
        <span class="ell">${esc(label)}</span>
        <small class="xpick-n${n ? '' : ' zero'}">${n.toLocaleString()}</small>
      </label>`;
  }

  function findBox(label, find) {
    const hint = `Find in ${esc(label)}`;
    return `
      <input type="search" data-fwq value="${esc(find)}" placeholder="${hint}" aria-label="${hint}"
        autocomplete="off" spellcheck="false">`;
  }

  function wideColumn(bar, key, rows) {
    const { label } = bar.columnOf(key);
    const find = bar.state().finds[key];
    const isFinding = find !== undefined;
    const picked = bar.picked(key);
    const values = valuesOf(bar, key, rows.filter(F.allOf(chipTests(bar, key))));
    return `
      <div class="fw-col" data-k="${esc(key)}">
        <div class="fw-head">
          ${isFinding ? findBox(label, find) : `<span class="ell">${esc(label)}</span>`}
          <button type="button" class="gcols" data-fb="wfind" data-tip="${isFinding ? 'Close' : 'Find a value'}" aria-label="Find a value">
            ${svg(isFinding ? 'x' : 'search')}
          </button>
        </div>
        <div class="fw-rows">
          ${values.map((value) => valueRow(value, picked.includes(value.key), find)).join('') || '<p class="xpick-none">No values.</p>'}
        </div>
      </div>`;
  }

  function drawWide(bar, keys) {
    const wide = bar.find('.fwide');
    const isOpen = Boolean(saved(bar.wideKey));
    bar.find('[data-fb="wide"]').setAttribute('aria-expanded', String(isOpen));
    wide.hidden = !isOpen;
    if (!isOpen) {
      return;
    }

    // search and conditions are the same for every column, so once is enough
    const rows = bar.rows().filter(F.allOf(bar.otherTests()));
    const html = keys.map((key) => wideColumn(bar, key, rows)).join('')
      || '<p class="xpick-none">No filters shown. Use Add/remove filters to add some.</p>';

    const columns = () => [...wide.querySelectorAll('.fw-col')];
    const scrolled = new Map(columns().map((column) => [column.dataset.k, column.querySelector('.fw-rows').scrollTop]));
    const { scrollLeft } = wide;
    if (R.redraw(wide, html)) {
      wide.scrollLeft = scrollLeft;
      columns().forEach((column) => {
        column.querySelector('.fw-rows').scrollTop = scrolled.get(column.dataset.k) || 0;
      });
    }
  }

  function toggleWide(bar) {
    save(bar.wideKey, saved(bar.wideKey) ? null : true);
    bar.draw();
  }

  // the magnifier over a column: a box to find a value, or its name again
  function toggleFind(bar, button) {
    const { finds } = bar.state();
    const { k: key } = button.closest('.fw-col').dataset;
    if (key in finds) {
      delete finds[key];
    } else {
      finds[key] = '';
    }

    bar.draw();
    bar.find(`.fw-col[data-k="${CSS.escape(key)}"] [data-fwq]`)?.focus();
  }

  function valueTyped(bar, input) {
    const column = input.closest('.fw-col');
    bar.state().finds[column.dataset.k] = input.value;
    column.querySelectorAll('.xpick-row').forEach((row) => {
      row.hidden = isHidden(row.querySelector('.ell').textContent, input.value);
    });
  }

  function valueTicked(bar, box) {
    const picked = bar.valuesPicked(box.closest('.fw-col').dataset.k);
    if (box.checked) {
      picked.add(box.dataset.fw);
    } else {
      picked.delete(box.dataset.fw);
    }
    bar.redraw();
  }

  Object.assign(F, {
    chipTests,
    shownChips,
    chipHtml,
    openValues,
    openChipList,
    drawWide,
    toggleWide,
    toggleFind,
    valueTyped,
    valueTicked,
  });
})();
