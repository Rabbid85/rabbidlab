// the tree in the window for picking from Active Directory: a line for each OU, and for what's in them when you tick
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;
  const { KINDS, keyOf } = R.placePicker;
  const { parentOf } = R.directory;

  const ICONS = Object.fromEntries(KINDS.map(({ key, icon }) => [key, icon]));
  const ARROWS = ['ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight'];

  // moved: another line was clicked. ticked: a tick changed. use: Enter, or a double-click on the one to pick
  // create makes the OU that was typed and gives back its DN, or nothing when it couldn't
  // clickTicks: nothing beside the tree is about the line that was clicked, so a name gets its tick and an OU opens
  function makeTree(host, find, { moved = () => {}, ticked, use, create, clickTicks = false }) {
    let state = null;

    // --- the lines ---
    const isHit = (name) => name.toLowerCase().includes(state.text);

    // while something is typed: what matches, and the OUs it's in
    function keysFound() {
      const keys = new Set();

      function visit(place) {
        const key = keyOf(place.dn);
        let isFound = isHit(place.name);
        for (const thing of state.thingsUnder(key).filter(({ name }) => isHit(name))) {
          keys.add(keyOf(thing.dn));
          isFound = true;
        }
        for (const child of state.placesUnder(key)) {
          isFound = visit(child) || isFound;
        }
        if (isFound) {
          keys.add(key);
        }
        return isFound;
      }

      visit(state.placeOf(state.top));
      return keys;
    }

    function readLines() {
      const found = state.text ? keysFound() : null;
      const isShown = (item) => !found || found.has(keyOf(item.dn));
      const lines = [];

      function visit(place, depth) {
        const key = keyOf(place.dn);
        const places = state.placesUnder(key).filter(isShown);
        const things = state.thingsUnder(key).filter(isShown);
        const canOpen = places.length + things.length > 0;
        const isOpen = canOpen && (Boolean(found) || state.unfolded.has(key));
        lines.push({ key, place, depth, canOpen, isOpen, isFaint: Boolean(found) && !isHit(place.name) });
        if (state.namingIn === key) {
          lines.push({ isNew: true, depth: depth + 1 });
        }
        if (isOpen) {
          places.forEach((child) => visit(child, depth + 1));
          lines.push(...things.map((thing) => ({ key: keyOf(thing.dn), thing, depth: depth + 1 })));
        }
      }

      if (state.top) {
        visit(state.placeOf(state.top), 0);
      }
      return lines;
    }

    const stepsHtml = (depth) => '<i></i>'.repeat(depth);

    function namingHtml({ depth }) {
      return `
        <div class="place-line naming">
          ${stepsHtml(depth)}<span class="place-arrow"></span>${svg('folder')}
          <input type="text" id="place-new" maxlength="64" placeholder="Name of the new OU" aria-label="Name of the new OU"
            autocomplete="off" spellcheck="false">
        </div>`;
    }

    // free is how many can still be ticked
    function tickHtml(name, { on, there, free }) {
      const isOn = free ? on === free : there > 0;
      return `
        <label class="place-tick">
          <input type="checkbox" tabindex="-1" data-place-tick aria-label="Select ${esc(name)}"
            ${isOn ? ' checked' : ''}${on && !isOn ? ' data-some' : ''}${free ? '' : ' disabled'}>
        </label>`;
    }

    function countWords({ all, on, free }, thing) {
      if (thing) {
        return free ? thing.note || '' : 'Already in it';
      }
      if (on && on < free) {
        return `${on.toLocaleString()} of ${free.toLocaleString()}`;
      }
      return all ? (free || all).toLocaleString() : '';
    }

    function arrowHtml({ key, place, canOpen, isOpen }) {
      if (!canOpen || key === state.top) {
        return '<span class="place-arrow"></span>';
      }
      return `
        <button type="button" class="place-arrow" tabindex="-1" data-place-fold
          aria-label="${isOpen ? 'Close' : 'Open'} ${esc(place.name)}">
          ${svg('chevron-down')}
        </button>`;
    }

    function countsOf({ key, thing }, counts) {
      if (!thing) {
        return counts.get(key) || { all: 0, on: 0, there: 0 };
      }
      return { all: 1, on: Number(state.isPicked(thing)), there: Number(state.isAlready(thing)) };
    }

    function lineHtml(line, counts) {
      if (line.isNew) {
        return namingHtml(line);
      }

      const { key, place, thing, depth, canOpen, isOpen, isFaint } = line;
      const { name } = place || thing;
      const count = countsOf(line, counts);
      count.free = count.all - count.there;
      const words = state.isMany ? countWords(count, thing) : '';
      const icon = key === state.top ? 'globe' : 'folder';
      const isFixed = place?.fixed && !state.isMany;
      return `
        <div class="place-line${isFaint ? ' faint' : ''}${isFixed ? ' fixed' : ''}" role="treeitem" data-place="${esc(key)}"
          aria-selected="${key === state.at}"${canOpen ? ` aria-expanded="${isOpen}"` : ''}>
          ${stepsHtml(depth)}${place ? arrowHtml(line) : '<span class="place-arrow"></span>'}
          ${state.isMany ? tickHtml(name, count) : ''}
          ${svg(thing ? ICONS[thing.kind] : icon)}
          <b>${esc(name)}</b>
          ${words ? `<small>${esc(words)}</small>` : ''}
        </div>`;
    }

    function emptyHtml() {
      const words = state.text ? `Nothing matches “${find.value.trim()}”.` : 'There is nothing to select.';
      return `<p class="place-none">${esc(words)}</p>`;
    }

    function draw() {
      const { scrollTop } = host;
      const counts = state.countAll();
      const lines = readLines();
      const isEmpty = !lines.length || (state.text && lines.length === 1 && lines[0].isFaint);
      host.innerHTML = isEmpty ? emptyHtml() : lines.map((line) => lineHtml(line, counts)).join('');
      for (const box of host.querySelectorAll('[data-some]')) {
        box.indeterminate = true;
      }
      host.scrollTop = scrollTop;
    }

    function showSelected() {
      host.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
    }

    // --- what a click or a key does ---
    function select(key) {
      state.at = key;
      draw();
      showSelected();
      moved();
    }

    function go(key) {
      const { dn } = state.thingOf(key) || state.placeOf(key);
      state.unfold(state.thingOf(key) ? parentOf(dn) : dn);
      select(key);
    }

    function tick(key) {
      state.tick(key);
      draw();
      ticked();
    }

    function clearFind() {
      find.value = '';
      state.text = '';
    }

    function fold(key) {
      if (state.text) {
        // everything found is unfolded, so this is only to see the rest of it
        clearFind();
        state.unfold(state.placeOf(key).dn);
      } else if (state.unfolded.has(key)) {
        state.unfolded.delete(key);
      } else {
        state.unfolded.add(key);
      }
      draw();
    }

    // --- naming a new OU, in the place it goes ---
    function stopNaming() {
      state.namingIn = '';
      draw();
      host.focus({ preventScroll: true });
    }

    async function make(box) {
      const name = box.value.trim();
      if (!name || box.disabled) {
        return;
      }
      box.disabled = true;
      const dn = await create(name, state.placeOf(state.namingIn).dn);
      if (dn) {
        state.namingIn = '';
        host.focus({ preventScroll: true });
        go(keyOf(dn));
      } else if (box.isConnected) {
        box.disabled = false;
        box.focus();
      }
    }

    function startNaming() {
      const { dn } = state.placeAt();
      clearFind();
      state.namingIn = keyOf(dn);
      state.unfold(dn);
      draw();
      const box = host.querySelector('#place-new');
      box.scrollIntoView({ block: 'nearest' });
      box.focus();
    }

    function nameKey(event) {
      if (event.key === 'Enter') {
        event.preventDefault();
        make(event.target);
      } else if (event.key === 'Escape') {
        // the window stays open
        event.preventDefault();
        stopNaming();
      }
    }

    host.addEventListener('focusout', ({ target }) => {
      if (target.id === 'place-new' && target.isConnected && !target.disabled && !target.value.trim()) {
        stopNaming();
      }
    });

    // --- the keyboard ---
    function step(key) {
      const lines = readLines().filter((line) => !line.isNew);
      const index = lines.findIndex((line) => line.key === state.at);
      const line = lines[index];
      if (key === 'ArrowDown' || key === 'ArrowUp') {
        const next = lines[index + (key === 'ArrowDown' ? 1 : -1)] || line || lines[0];
        if (next) {
          select(next.key);
        }
        return;
      }

      const isRight = key === 'ArrowRight';
      if (line?.canOpen && line.key !== state.top && line.isOpen !== isRight) {
        fold(line.key);
      } else if (isRight && line?.isOpen) {
        select(lines[index + 1].key);
      } else if (!isRight && state.at !== state.top) {
        const { dn } = state.thingOf(state.at) || state.placeOf(state.at);
        select(keyOf(parentOf(dn)));
      }
    }

    function pressed(event) {
      const { key, target } = event;
      const isInFind = target === find;
      if (target.id === 'place-new') {
        nameKey(event);
        return;
      }
      if (!state?.top || (!isInFind && target !== host)) {
        return;
      }

      const isSpace = key === ' ' && !isInFind;
      if (key === 'Enter' || isSpace) {
        event.preventDefault();
        // Enter in Find ticks what it found
        if (state.isMany && (isSpace || state.text)) {
          tick(state.at);
        } else {
          use();
        }
      } else if (ARROWS.includes(key) && !(isInFind && /Left|Right/.test(key))) {
        event.preventDefault();
        step(key);
      }
    }

    host.addEventListener('keydown', pressed);
    find.addEventListener('keydown', pressed);

    find.addEventListener('input', () => {
      if (!state) {
        return;
      }
      state.text = find.value.trim().toLowerCase();
      const hit = state.text && readLines().find((line) => line.thing || !line.isFaint);
      if (hit) {
        select(hit.key);
      } else {
        draw();
      }
    });

    // --- the mouse ---
    host.addEventListener('mousedown', (event) => {
      // typing in Find goes on where it was
      if (event.target.closest('[data-place]')) {
        event.preventDefault();
        if (document.activeElement !== find) {
          host.focus({ preventScroll: true });
        }
      }
    });

    function clickLine(key) {
      if (!clickTicks) {
        select(key);
        return;
      }
      state.at = key;
      if (state.thingOf(key)) {
        tick(key);
      } else if (key !== state.top) {
        fold(key);
      }
    }

    host.addEventListener('click', ({ target }) => {
      const key = target.closest('[data-place]')?.dataset.place;
      if (!key) {
        return;
      }
      if (target.closest('[data-place-fold]')) {
        fold(key);
      } else if (target.matches('[data-place-tick]')) {
        tick(key);
      } else if (!target.closest('.place-tick')) {
        clickLine(key);
      }
    });

    host.addEventListener('dblclick', ({ target }) => {
      const line = target.closest('[data-place]');
      if (!line || clickTicks || target.closest('button, label')) {
        return;
      }
      if (!state.isMany) {
        use();
      } else if (line.hasAttribute('aria-expanded')) {
        fold(line.dataset.place);
      } else {
        tick(line.dataset.place);
      }
    });

    function open(newState) {
      state = newState;
      host.scrollTop = 0;
      draw();
      showSelected();
    }

    return { open, draw, go, startNaming, isNaming: () => Boolean(state?.namingIn) };
  }

  R.placePicker.makeTree = makeTree;
})();
