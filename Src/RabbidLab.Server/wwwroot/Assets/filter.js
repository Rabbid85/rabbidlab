// the filter bar over a list: Load filter, a search, a chip for each column worth one
(() => {
  const R = window.RabbidLab;
  const F = R.filter;
  const { esc, svg, options: optionsHtml, count } = R;
  const { valueOf } = R.gridParts;
  const ASKS = { number: 'Number', days: 'Days', until: 'Days' };
  const filters = {}; // what each list is filtered on, by its name

  function emptyFilter() {
    return {
      chips: {},
      col: '*',
      op: 'contains',
      text: '',
      adv: null,
    };
  }

  const FRAME = `
    <button type="button" class="tlink" data-fb="load">Load filter${svg('chevron-down', 'chev')}</button>
    <button type="button" class="gcols" data-fb="save" data-tip="Save this filter" aria-label="Save this filter">${svg('save')}</button>
    <span class="fcombo">
      <select data-fb="col" aria-label="Column"></select>
      <select data-fb="op" aria-label="Operator"></select>
      <input type="search" data-fb="text" autocomplete="off" spellcheck="false">
    </span>
    <span class="fchips"></span>
    <button type="button" class="fchip" data-fb="more">${svg('plus')}Add/remove filters</button>
    <span class="grow"></span>
    <button type="button" class="tlink" data-fb="clear" hidden>Clear</button>
    <button type="button" class="gcols" data-fb="wide" data-tip="Show all filters" aria-label="Show all filters" aria-expanded="false">
      ${svg('chevron-down')}
    </button>
    <div class="fwide" hidden></div>`;

  const CLICKS = {
    load: F.openSaved,
    save: F.saveFilter,
    more: F.openChipList,
    chip: F.openValues,
    adv: openConditions,
    clear: (bar) => bar.clear(),
    wide: F.toggleWide,
    wfind: F.toggleFind,
  };

  function openConditions(bar) {
    const noun = bar.noun('rows');
    F.open({
      title: `Filter ${noun}`,
      fields: bar.fields(),
      noun,
      now: bar.state().adv,
      rows: bar.rows,
      apply: (conditions) => {
        bar.state().adv = conditions;
        bar.redraw();
      },
    });
  }

  // another kind of column has other tests, and what was typed for the last one means nothing to it
  function searchChanged(bar, select) {
    const state = bar.state();
    const before = F.searchOf(bar).kind;
    state[select.dataset.fb] = select.value;

    const { kind, op } = F.searchOf(bar);
    state.op = op;
    if (kind !== before) {
      state.text = '';
      bar.find('[data-fb="text"]').value = '';
    }
    bar.redraw();
  }

  // a list can be thousands long, so it waits for a pause in the typing
  function searchTyped(bar, input) {
    bar.state().text = input.value;
    clearTimeout(bar.typing);
    bar.typing = setTimeout(bar.redraw, 150);
  }

  function build(bar) {
    const { el: element } = bar.options;
    if (element.dataset.fbar) {
      return;
    }
    element.dataset.fbar = '1';
    element.classList.add('fbar');
    element.innerHTML = FRAME;

    element.addEventListener('input', ({ target }) => {
      if (target.matches('[data-fwq]')) {
        F.valueTyped(bar, target);
      } else if (target.matches('[data-fb="text"]')) {
        searchTyped(bar, target);
      }
    });
    element.addEventListener('change', ({ target }) => {
      if (target.matches('[data-fw]')) {
        F.valueTicked(bar, target);
      } else if (target.matches('select')) {
        searchChanged(bar, target);
      }
    });
    element.addEventListener('click', (event) => {
      const button = event.target.closest('button[data-fb]');
      if (button) {
        CLICKS[button.dataset.fb](bar, button);
      }
    });
  }

  // the columns follow the list that shows, some pages have several
  function drawColumns(bar) {
    const { el: element } = bar.options;
    const state = bar.state();
    const select = bar.find('[data-fb="col"]');
    const columns = bar.grid().cols();
    const shown = `${bar.name()}|${columns.map((column) => column.key).join(',')}`;
    if (element.dataset.cols !== shown) {
      element.dataset.cols = shown;
      state.col = bar.columnOf(state.col) ? state.col : '*';
      select.innerHTML = optionsHtml([['*', 'Any column'], ...columns.map(({ key, label }) => [key, label])], state.col);
    }
    select.value = state.col;
  }

  function drawSearch(bar) {
    const state = bar.state();
    const { kind, op, hasInput } = F.searchOf(bar);
    const select = bar.find('[data-fb="op"]');
    const input = bar.find('[data-fb="text"]');
    const hint = ASKS[kind] || `Search ${bar.noun('this list')}`;
    state.op = op;

    if (select.dataset.kind !== kind) {
      select.dataset.kind = kind;
      select.innerHTML = optionsHtml(F.SEARCH_TESTS[kind], op);
    }
    select.value = op;
    input.hidden = !hasInput;
    input.inputMode = ASKS[kind] ? 'decimal' : 'search';
    input.placeholder = hint;
    input.setAttribute('aria-label', hint);
    if (input !== document.activeElement) {
      input.value = state.text;
    }
  }

  function conditionsChip(bar) {
    const { adv } = bar.state();
    return `
      <button type="button" class="fchip set" data-fb="adv" data-tip="${esc(F.words(bar.fields(), adv))}">
        ${svg('filter')}
        <span>Advanced</span>
        <b>${count(F.count(bar.fields(), adv), 'condition')}</b>
      </button>`;
  }

  function draw(bar) {
    build(bar);
    drawColumns(bar);
    drawSearch(bar);

    const keys = F.shownChips(bar);
    const chips = keys.map((key) => F.chipHtml(bar, key));
    R.redraw(bar.find('.fchips'), chips.join('') + (bar.hasConditions() ? conditionsChip(bar) : ''));
    F.drawWide(bar, keys);
    bar.find('[data-fb="clear"]').hidden = !bar.any();
  }

  function emptySearch(bar) {
    bar.state().text = '';
    if (bar.options.el.dataset.fbar) {
      bar.find('[data-fb="text"]').value = '';
    }
  }

  // options: el, store, key, grid, rows, noun, find, fields, redraw
  // find gives the texts Any column looks in, without it that's every column. no fields means no Advanced filter
  function makeBar(options) {
    const store = options.store || 'rabbidlab.grid';
    const bar = {
      options,
      wideKey: `${store}.filter.wide`,
      name: () => `${store}.filter.${valueOf(options.key)}`,
      noun: (other) => valueOf(options.noun) || other,
      grid: () => options.grid(),
      rows: () => options.rows(),
      fields: () => valueOf(options.fields) || [],
      redraw: () => options.redraw(),
      find: (selector) => options.el.querySelector(selector),
      columnOf: (key) => bar.grid().cols().find((column) => column.key === key),
      state: () => {
        filters[bar.name()] ||= { ...emptyFilter(), finds: {}, kinds: {} };
        return filters[bar.name()];
      },
      // the set itself, to change
      valuesPicked: (key) => {
        bar.state().chips[key] ||= new Set();
        return bar.state().chips[key];
      },
      hasConditions: () => Boolean(bar.state().adv && bar.fields().length),

      // everything but the chips
      otherTests: () => {
        const search = F.searchOf(bar);
        return [
          search.isOn && F.searchTest(bar, search),
          bar.hasConditions() && F.test(bar.fields(), bar.state().adv),
        ].filter(Boolean);
      },

      // skip leaves out one chip, to count what each of its values would give
      test: (skip) => F.allOf([...bar.otherTests(), ...F.chipTests(bar, skip)]),
      any: () => {
        const isPicked = Object.values(bar.state().chips).some((values) => values.size);
        return isPicked || bar.hasConditions() || F.searchOf(bar).isOn;
      },
      draw: () => draw(bar),

      clear() {
        Object.assign(bar.state(), emptyFilter());
        emptySearch(bar);
        bar.redraw();
      },

      // the page draws itself after these two
      forget: () => emptySearch(bar),
      rename(key, from, to) {
        const picked = bar.state().chips[key];
        if (picked?.delete(from)) {
          picked.add(to);
        }
      },

      // from outside the bar, like the list of groups next to Links
      pick(key, values) {
        bar.state().chips[key] = new Set(values);
        bar.redraw();
      },
      picked: (key) => [...(bar.state().chips[key] || [])],
    };
    return bar;
  }

  Object.assign(F, { bar: makeBar, openConditions });
})();
