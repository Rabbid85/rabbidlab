// saved filters: the Load filter menu, and the window that names one
(() => {
  const R = window.RabbidLab;
  const F = R.filter;
  const { $, saved, save, toast, sameText } = R;
  const LONGEST_NAME = 60;
  let naming = null; // { taken, done } while the window is open

  function nameTyped() {
    const name = $('fsave-name').value.trim();
    const isTaken = naming.taken(name);
    $('fsave-note').hidden = !isTaken;
    $('fsave-note').textContent = isTaken ? `A filter named ${name} already exists. Saving replaces it.` : '';
    $('fsave-go').disabled = !name;
  }

  // what is the filter in words. taken says if the name is in use, done gets the new one
  function askName({ title, button, name, what, taken, done }) {
    naming = { taken, done };
    $('fsave-title').textContent = title;
    $('fsave-go').textContent = button;
    $('fsave-name').value = name.slice(0, LONGEST_NAME);
    $('fsave-what').textContent = what;
    nameTyped();
    $('fsave-dialog').showModal();
    $('fsave-name').select();
  }

  function useName() {
    const name = $('fsave-name').value.trim();
    if (name) {
      $('fsave-dialog').close();
      naming.done(name);
    }
  }

  $('fsave-name').addEventListener('input', nameTyped);
  $('fsave-name').addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      useName();
    }
  });
  $('fsave-go').addEventListener('click', useName);
  $('fsave-cancel').addEventListener('click', () => $('fsave-dialog').close());

  function savedFilters(bar) {
    return saved(`${bar.name()}.saved`) || [];
  }

  function keepFilters(bar, filters) {
    save(`${bar.name()}.saved`, filters.length ? filters : null);
  }

  function filterWords(bar) {
    const { chips, adv } = bar.state();
    const picked = Object.entries(chips).filter(([key, values]) => values.size && bar.columnOf(key));
    const search = F.searchOf(bar);
    return [
      ...picked.map(([key, values]) => `${bar.columnOf(key).label}: ${[...values].join(', ')}`),
      search.isOn && F.searchWords(search),
      adv && F.words(bar.fields(), adv),
    ].filter(Boolean).join(' · ');
  }

  function saveFilter(bar) {
    const { chips, col, op, text, adv } = bar.state();
    const what = filterWords(bar);
    if (!what) {
      toast('No filter to save.', 'Set a filter or search first.');
      return;
    }

    const picked = Object.entries(chips).filter(([, values]) => values.size).map(([key, values]) => [key, [...values]]);
    const filter = {
      what,
      chips: Object.fromEntries(picked),
      col,
      op,
      text: text.trim(),
      adv,
    };
    askName({
      title: 'Save filter',
      button: 'Save filter',
      name: what,
      what,
      taken: (name) => savedFilters(bar).some((other) => sameText(other.name, name)),
      done: (name) => {
        const others = savedFilters(bar).filter((other) => !sameText(other.name, name));
        keepFilters(bar, [...others, { name, ...filter }]);
        toast('Filter saved.', `${name} is available under Load filter.`);
      },
    });
  }

  function renameFilter(bar, filter) {
    const isOther = (other, name) => other.name !== filter.name && sameText(other.name, name);
    askName({
      title: 'Rename filter',
      button: 'Save',
      name: filter.name,
      what: filter.what || filter.name,
      taken: (name) => savedFilters(bar).some((other) => isOther(other, name)),
      done: (name) => {
        const left = savedFilters(bar).filter((other) => !isOther(other, name));
        keepFilters(bar, left.map((other) => (other.name === filter.name ? { ...other, name } : other)));
      },
    });
  }

  // a column it filtered on may be gone by now
  function useFilter(bar, { chips = {}, col, op = 'contains', text = '', adv = null }) {
    const picked = Object.entries(chips).filter(([key]) => bar.columnOf(key));
    Object.assign(bar.state(), {
      chips: Object.fromEntries(picked.map(([key, values]) => [key, new Set(values)])),
      col: bar.columnOf(col) ? col : '*',
      op,
      text,
      adv,
    });

    const shown = F.shownChips(bar);
    const missing = picked.map(([key]) => key).filter((key) => !shown.includes(key));
    if (missing.length) {
      save(`${bar.name()}.chips`, [...shown, ...missing]);
    }
    bar.find('[data-fb="text"]').value = text;
    bar.redraw();
  }

  function savedItem(bar, filter) {
    const { name, what } = filter;
    return {
      label: name,
      icon: 'filter',
      tip: what !== name ? what : '',
      run: () => useFilter(bar, filter),
      edit: () => renameFilter(bar, filter),
      remove: () => keepFilters(bar, savedFilters(bar).filter((other) => other.name !== name)),
    };
  }

  function openSaved(bar, button) {
    const items = savedFilters(bar).map((filter) => savedItem(bar, filter));
    const advanced = {
      label: 'Advanced filter…',
      icon: 'columns',
      on: Boolean(bar.state().adv),
      run: () => F.openConditions(bar),
    };
    R.picker.menu(button, [
      { head: 'Saved filters' },
      ...(items.length ? items : [{ label: 'No saved filters', off: true }]),
      ...(bar.fields().length ? ['-', advanced] : []),
    ], { key: `load.${bar.name()}` });
  }

  Object.assign(F, { saveFilter, openSaved });
})();
