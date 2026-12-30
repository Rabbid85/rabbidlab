// a page made of parts in three columns that everyone arranges: edit, the shelf, dragging and saving
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;

  const COLUMNS = ['left', 'mid', 'right'];
  const SLIDE_TIME = 240;

  const isCalm = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

  function slide(part, from) {
    const to = part.getBoundingClientRect();
    if (!from) {
      part.animate([{ opacity: 0, scale: 0.98 }, { opacity: 1, scale: 1 }], { duration: SLIDE_TIME, easing: 'ease-out' });
      return;
    }

    const x = from.left - to.left;
    const y = from.top - to.top;
    if (Math.abs(x) + Math.abs(y) > 1) {
      const frames = [{ translate: `${x}px ${y}px` }, { translate: '0 0' }];
      part.animate(frames, { duration: SLIDE_TIME, easing: 'cubic-bezier(.2,.7,.2,1)' });
    }
  }

  // body, heading, edit, actions, shelf: its elements
  // parts: id to { title, icon, about, group, page, can(), peek() }
  // peek gives [[tone, name, what it says]], a sentence, or undefined while it's read
  // start(): the layout nobody changed, html(id): what's in a part, save(layout): says so itself
  // built(), changed(), looked(id), editing(isOn), cancelled(): what happened
  R.board = (options) => {
    const { body, heading, actions, parts } = options;
    let saved = {}; // as the server has it, with the parts this person's roles don't show
    let before = null; // the layout when editing started

    const columnOf = (name) => body.querySelector(`[data-bd-col="${name}"]`);
    const partOf = (id) => body.querySelector(`[data-bd-part="${id}"]`);
    const partsIn = (column) => [...column.querySelectorAll(':scope > [data-bd-part]')];
    const allParts = () => [...body.querySelectorAll('[data-bd-part]')];
    const idsIn = (name) => partsIn(columnOf(name)).map((part) => part.dataset.bdPart);
    const allowedIds = () => Object.keys(parts).filter((id) => parts[id].can());
    const isEditing = () => !!before;
    const isBuilt = () => !!columnOf('mid');

    const shelf = R.boardShelf({
      element: options.shelf,
      parts,
      idsNotShown: () => idsIn('off'),
      looked: options.looked,
    });

    // left, mid or right, '' while it isn't on the page
    function placeOf(id) {
      const name = partOf(id)?.parentElement.dataset.bdCol;
      return name && name !== 'off' ? name : '';
    }

    function settle() {
      const layout = columnOf('mid').parentElement;
      for (const name of COLUMNS) {
        layout.classList.toggle(`no-${name}`, !isEditing() && !idsIn(name).length);
      }
      if (isEditing()) {
        shelf.draw();
      }
      options.changed();
    }

    // everything slides from where it stood
    function change(work) {
      const shownParts = () => [...body.querySelectorAll('.bd-lay [data-bd-part]')];
      const places = new Map(shownParts().map((part) => [part, part.getBoundingClientRect()]));
      work();
      settle();
      if (!isCalm()) {
        shownParts().forEach((part) => slide(part, places.get(part)));
      }
    }

    function move(id, column, next = null) {
      const part = partOf(id);
      if (next) {
        next.before(part);
        return;
      }
      // the words of an empty column stay at the foot
      const last = partsIn(column).filter((other) => other !== part).at(-1);
      if (last) {
        last.after(part);
      } else {
        column.prepend(part);
      }
    }

    function arrange(layout) {
      const shown = COLUMNS.flatMap((name) => layout[name]);
      for (const name of COLUMNS) {
        layout[name].filter(partOf).forEach((id) => move(id, columnOf(name)));
      }
      allowedIds().filter((id) => !shown.includes(id)).forEach((id) => move(id, columnOf('off')));
    }

    // each part is made once, the ones not shown wait out of sight
    function build(layout) {
      const partBlock = (id) => `<div class="bd-part" data-bd-part="${id}">${options.html(id)}</div>`;
      saved = layout || options.start();
      body.innerHTML = `
        <div class="bd-lay">
          ${COLUMNS.map((name) => `<div class="bd-${name}" data-bd-col="${name}"></div>`).join('')}
        </div>
        <div data-bd-col="off" hidden>${allowedIds().map(partBlock).join('')}</div>`;
      body.removeAttribute('aria-busy');
      arrange(saved);
      options.built();
      settle();
    }

    function show(layout) {
      change(() => {
        saved = layout || options.start();
        arrange(saved);
      });
    }

    function isShowing(layout) {
      const other = layout || options.start();
      return COLUMNS.every((name) => saved[name].join() === other[name].join());
    }

    // --- editing ---
    function openPart(part) {
      part.firstElementChild.inert = false;
      part.removeAttribute('tabindex');
      part.removeAttribute('aria-label');
    }

    // the keyboard reaches the part itself, not what's in it
    function closePart(part) {
      const id = part.dataset.bdPart;
      const { title } = parts[id];
      part.firstElementChild.inert = true;
      part.insertAdjacentHTML('beforeend', `<button type="button" class="bd-x" data-bd-off="${id}" data-tip="Take off"
        aria-label="Take ${esc(title)} off">${svg('x')}</button>`);
      part.tabIndex = 0;
      part.setAttribute('aria-label', `${title}. The arrow keys move it, Delete takes it off.`);
    }

    function setEditing(isOn, layout = null) {
      change(() => {
        before = isOn ? Object.fromEntries(COLUMNS.map((name) => [name, idsIn(name)])) : null;
        if (layout) {
          arrange(layout);
        }

        body.classList.toggle('bd-on', isOn);
        heading.classList.toggle('bd-top', isOn);
        actions.hidden = !isOn;
        options.shelf.hidden = !isOn;
        shelf.clearSearch();

        body.querySelectorAll('.bd-x, .bd-foot').forEach((extra) => extra.remove());
        allParts().forEach(isOn ? closePart : openPart);
        if (isOn) {
          for (const name of COLUMNS) {
            columnOf(name).insertAdjacentHTML('beforeend', '<p class="bd-foot">Nothing here. Drag something in.</p>');
          }
        }
        options.editing(isOn);
      });
    }

    function edit() {
      R.panel.close();
      setEditing(true);
      document.querySelector('.main').scrollTo({ top: 0 });
    }

    function cancel() {
      setEditing(false, before);
      options.cancelled();
    }

    // what this person's roles don't show stays where it was
    function layoutToSave() {
      const layout = {};
      for (const name of COLUMNS) {
        const ids = idsIn(name);
        saved[name].forEach((id, index) => {
          if (!partOf(id)) {
            ids.splice(Math.min(index, ids.length), 0, id);
          }
        });
        layout[name] = ids;
      }
      return layout;
    }

    async function save() {
      const button = actions.querySelector('[data-bd-save]');
      const layout = layoutToSave();
      R.doing(button, 'Saving');
      try {
        await options.save(layout);
        saved = layout;
        setEditing(false);
      } catch (error) {
        R.toast('The dashboard was not saved.', error.message, { tone: 'warn' });
      } finally {
        R.doing(button);
      }
    }

    options.edit.addEventListener('click', edit);
    actions.addEventListener('click', (event) => {
      if (event.target.closest('[data-bd-save]')) {
        save();
      } else if (event.target.closest('[data-bd-cancel]')) {
        cancel();
      } else if (event.target.closest('[data-bd-reset]')) {
        change(() => arrange(options.start()));
      }
    });

    // --- moving a part ---
    const startDrag = R.boardDrag({
      columns: () => COLUMNS.map(columnOf),
      partsIn,
      shelf: options.shelf,
      idOf: (element) => element.dataset.bdPart || element.dataset.bdAdd,
      face: shelf.face,
      drop: (id, column, next) => change(() => move(id, column === options.shelf ? columnOf('off') : column, next)),
    });

    body.addEventListener('pointerdown', (event) => {
      const part = event.target.closest('[data-bd-part]');
      if (isEditing() && part && !event.target.closest('.bd-x')) {
        startDrag(event, part);
      }
    });
    options.shelf.addEventListener('pointerdown', (event) => {
      const button = event.target.closest('[data-bd-add]');
      if (button) {
        startDrag(event, button);
      }
    });

    function shortestColumn() {
      const height = (column) => partsIn(column).reduce((sum, part) => sum + part.offsetHeight, 0);
      return COLUMNS.map(columnOf).sort((a, b) => height(a) - height(b))[0];
    }

    options.shelf.addEventListener('click', (event) => {
      const id = event.target.closest('[data-bd-add]')?.dataset.bdAdd;
      if (!id) {
        return;
      }
      shelf.clearSearch();
      change(() => move(id, shortestColumn()));
      partOf(id).scrollIntoView({ block: 'nearest', behavior: isCalm() ? 'auto' : 'smooth' });
      partOf(id).focus({ preventScroll: true });
    });
    body.addEventListener('click', (event) => {
      const button = event.target.closest('[data-bd-off]');
      if (button) {
        change(() => move(button.dataset.bdOff, columnOf('off')));
      }
    });

    // [column, the part it goes before], nothing at an edge
    function targetOf(key, part) {
      const column = part.parentElement;
      const others = partsIn(column);
      const index = others.indexOf(part);
      const place = COLUMNS.indexOf(column.dataset.bdCol);

      switch (key) {
        case 'ArrowUp':
          return index > 0 && [column, others[index - 1]];
        case 'ArrowDown':
          return index < others.length - 1 && [column, others[index + 2]];
        case 'ArrowLeft':
          return place > 0 && [columnOf(COLUMNS[place - 1])];
        case 'ArrowRight':
          return place < COLUMNS.length - 1 && [columnOf(COLUMNS[place + 1])];
        case 'Delete':
          return [columnOf('off')];
        default:
          return null;
      }
    }

    body.addEventListener('keydown', (event) => {
      const part = event.target;
      if (!isEditing() || !part.matches('[data-bd-part]')) {
        return;
      }
      const target = targetOf(event.key, part);
      if (!target) {
        return;
      }
      event.preventDefault();
      change(() => move(part.dataset.bdPart, ...target));
      if (part.offsetParent) {
        part.focus();
      }
    });

    return {
      isBuilt,
      isEditing,
      isShowing,
      isLookedAt: (id) => isEditing() && shelf.pointedAt() === id,
      placeOf,
      layout: () => saved,
      build,
      show,
      edit,
      cancel,
      drawDetails: shelf.drawDetails,
    };
  };
})();
