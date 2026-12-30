// dragging the parts of a dashboard. a line shows where one lands, nothing moves until it's let go
(() => {
  const R = window.RabbidLab;

  const SLOP = 5; // pixels a press moves before it's a drag and not a click
  const BESIDE = 13; // from a part to the line when there's no other part on that side
  const EDGE = 70; // this near the foot of the window the page scrolls
  const TOP_EDGE = 50;
  const SCROLL = 12;

  function addFloating(className, html = '') {
    const box = document.createElement('div');
    box.className = className;
    box.popover = 'manual';
    box.innerHTML = html;
    document.body.append(box);
    box.showPopover();
    return box;
  }

  const outside = (value, start, end) => Math.max(start - value, value - end, 0);

  function distance(x, y, column) {
    const box = column.getBoundingClientRect();
    return outside(x, box.left, box.right) + outside(y, box.top, box.bottom);
  }

  function lineTop(column, previous, before) {
    const above = previous?.getBoundingClientRect();
    const below = before?.getBoundingClientRect();
    if (above && below) {
      return (above.bottom + below.top) / 2;
    }
    if (above) {
      return above.bottom + BESIDE;
    }
    if (below) {
      return below.top - BESIDE;
    }
    return column.getBoundingClientRect().top + 8;
  }

  // letting go isn't a click on what's under the pointer
  function swallowClick() {
    function swallow(event) {
      event.stopPropagation();
      event.preventDefault();
    }
    addEventListener('click', swallow, { capture: true, once: true });
    setTimeout(() => removeEventListener('click', swallow, true), 0);
  }

  // options: columns(), partsIn(column), shelf (its element), idOf(element), face(id), drop(id, column, before)
  // gives back what to call when the pointer goes down on something
  R.boardDrag = (options) => {
    const { shelf } = options;
    let held = null; // { element, id, line, ghost, x, y, target }

    function findTarget(x, y) {
      // the shelf lies over the columns
      if (y < shelf.getBoundingClientRect().bottom) {
        return { column: shelf, isSamePlace: true };
      }

      const [column] = options.columns().sort((a, b) => distance(x, y, a) - distance(x, y, b));
      const parts = options.partsIn(column);
      const index = parts.findIndex((part) => {
        const box = part.getBoundingClientRect();
        return y < box.top + box.height / 2;
      });
      const before = parts[index] || null;
      const previous = before ? parts[index - 1] : parts.at(-1);
      return { column, before, previous, isSamePlace: [before, previous].includes(held.element) };
    }

    function moveTo(x, y) {
      held.x = x;
      held.y = y;
      held.ghost.style.translate = `${x + 14}px ${y + 10}px`;
      held.target = findTarget(x, y);

      const { column, before, previous, isSamePlace } = held.target;
      shelf.classList.toggle('over', column === shelf);
      held.line.hidden = isSamePlace;
      if (isSamePlace) {
        return;
      }

      const box = column.getBoundingClientRect();
      held.line.style.left = `${box.left - 6}px`;
      held.line.style.top = `${lineTop(column, previous, before) - 2}px`;
      held.line.style.width = `${box.width + 12}px`;
    }

    function scrollStep() {
      const top = shelf.getBoundingClientRect().bottom;
      if (held.y > innerHeight - EDGE) {
        return SCROLL;
      }
      return held.y > top && held.y < top + TOP_EDGE ? -SCROLL : 0;
    }

    function scrollAtEdges() {
      if (!held) {
        return;
      }
      const step = scrollStep();
      if (step) {
        document.querySelector('.main').scrollTop += step;
        moveTo(held.x, held.y);
      }
      requestAnimationFrame(scrollAtEdges);
    }

    function pickUp(element, x, y) {
      const id = options.idOf(element);
      held = {
        element,
        id,
        line: addFloating('bd-mark'),
        ghost: addFloating('bd-ghost', options.face(id)),
      };
      element.classList.add('bd-lift');
      document.documentElement.classList.add('bd-moving');
      moveTo(x, y);
      requestAnimationFrame(scrollAtEdges);
    }

    function putDown(isDropped) {
      const { element, id, line, ghost, target } = held;
      held = null;
      line.remove();
      ghost.remove();
      element.classList.remove('bd-lift');
      document.documentElement.classList.remove('bd-moving');
      shelf.classList.remove('over');

      if (isDropped && (target.column === shelf || !target.isSamePlace)) {
        options.drop(id, target.column, target.before);
      }
    }

    return (press, element) => {
      if (press.button || held) {
        return;
      }
      const listeners = new AbortController();
      let isCancelled = false;

      function listen(type, run) {
        addEventListener(type, run, { capture: true, signal: listeners.signal });
      }

      function letGo(event) {
        listeners.abort();
        if (held || isCancelled) {
          swallowClick();
        }
        if (held) {
          putDown(event.type === 'pointerup');
        }
      }

      listen('pointermove', (event) => {
        const moved = Math.hypot(event.clientX - press.clientX, event.clientY - press.clientY);
        // the button is still down after Escape
        if (isCancelled || (!held && moved <= SLOP)) {
          return;
        }
        if (!held) {
          pickUp(element, event.clientX, event.clientY);
        }
        event.preventDefault();
        moveTo(event.clientX, event.clientY);
      });
      listen('pointerup', letGo);
      listen('pointercancel', letGo);
      listen('keydown', (event) => {
        if (event.key !== 'Escape' || !held) {
          return;
        }
        event.preventDefault();
        event.stopPropagation();
        isCancelled = true;
        putDown(false);
      });
    };
  };
})();
