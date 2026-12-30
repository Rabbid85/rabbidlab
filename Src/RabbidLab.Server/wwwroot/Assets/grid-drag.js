// dragging in the headings: an edge makes a column wider, the heading itself moves it
(() => {
  const R = window.RabbidLab;
  const G = R.gridParts;
  const { esc, svg } = R;
  const SMALLEST = 60;
  const WIDEST = 700; // when a column is fitted to what's in it
  const DRAG_STARTS = 6; // pixels, less than that is a click
  const EDGE = 48; // this close to the side of the table it starts scrolling

  // the heading under the pointer, and the line where it lands
  const ghost = document.createElement('div');
  ghost.className = 'col-ghost';
  ghost.hidden = true;
  const line = document.createElement('div');
  line.className = 'col-line';
  line.hidden = true;
  document.body.append(ghost, line);

  // Esc and leaving the window put it back as it was
  function followPointer(moved, ended) {
    const listeners = new AbortController();
    const { signal } = listeners;
    const end = (isDropped) => {
      listeners.abort();
      ended(isDropped);
    };

    window.addEventListener('pointermove', moved, { signal });
    window.addEventListener('pointerup', () => end(true), { signal });
    window.addEventListener('pointercancel', () => end(false), { signal });
    window.addEventListener('blur', () => end(false), { signal });
    window.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        end(false);
      }
    }, { signal, capture: true });
  }

  // the browser clicks the heading after a drag, and that would sort it
  function skipClick() {
    const skip = (event) => {
      event.stopPropagation();
      event.preventDefault();
    };
    window.addEventListener('click', skip, { capture: true, once: true });
    setTimeout(() => window.removeEventListener('click', skip, true), 0);
  }

  // a live update may have come in while the table was held still
  function letGo(grid) {
    grid.dragging = '';
    if (grid.isWaiting) {
      grid.isWaiting = false;
      grid.options.redraw();
    }
  }

  function resizeColumn(grid, event, grip) {
    event.preventDefault();
    const key = grip.dataset.gridGrip;
    const startX = event.clientX;
    const startWidth = grip.closest('.th-cell').getBoundingClientRect().width;
    const widths = grid.layout.widths();
    let frame = 0;

    grid.dragging = key;
    grip.classList.add('on');
    document.body.classList.add('col-dragging');

    followPointer((move) => {
      widths[key] = Math.max(SMALLEST, Math.round(startWidth + move.clientX - startX));
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => grid.layout.setTracks(grid.element(), widths));
    }, (isDropped) => {
      cancelAnimationFrame(frame);
      if (isDropped) {
        grid.layout.write('widths', widths);
      }
      grid.layout.setTracks(grid.element());
      grip.classList.remove('on');
      document.body.classList.remove('col-dragging');
      skipClick();
      letGo(grid);
    });
  }

  function placeUnder(pointer, headings) {
    const place = headings.findIndex((heading) => {
      const { left, width } = heading.getBoundingClientRect();
      return pointer < left + width / 2;
    });
    return place < 0 ? headings.length : place;
  }

  function drawLine(table, headings, place) {
    const area = table.getBoundingClientRect();
    const middle = place
      ? headings[place - 1].getBoundingClientRect().right + G.GAP / 2
      : headings[0].getBoundingClientRect().left - G.GAP / 2;
    const top = Math.max(area.top, 0);

    line.style.left = `${Math.round(Math.min(Math.max(middle, area.left + 2), area.right - 2) - 1)}px`;
    line.style.top = `${top}px`;
    line.style.height = `${Math.max(0, Math.min(area.bottom, innerHeight) - top)}px`;
    line.hidden = false;
  }

  // near a side it scrolls that way, faster the closer it gets
  function scrollSpeed(table, pointer) {
    const { left, right } = table.getBoundingClientRect();
    const past = Math.max(left + EDGE - pointer, pointer - (right - EDGE));
    if (past <= 0 || table.scrollWidth <= table.clientWidth) {
      return 0;
    }
    return Math.min(24, 4 + past / 2) * (pointer < left + EDGE ? -1 : 1);
  }

  // hidden columns keep their place, so it goes in front of the heading it was dropped before
  function orderAfter(layout, headings, key, place) {
    const order = layout.columns().map((column) => column.key).filter((other) => other !== key);
    const next = headings[place];
    const at = next ? order.indexOf(next.dataset.gridCol) : order.indexOf(headings.at(-1).dataset.gridCol) + 1;
    order.splice(at, 0, key);
    return order;
  }

  function moveColumn(grid, event, heading) {
    const key = heading.dataset.gridCol;
    const table = heading.closest('.table') || grid.element();
    const headings = [...heading.parentElement.querySelectorAll(':scope > [data-grid-col]')];
    const from = headings.indexOf(heading);
    const cellNumber = [...heading.parentElement.children].indexOf(heading) + 1;
    const cells = grid.element().querySelectorAll(`.tr:not(.grp) > :nth-child(${cellNumber})`);
    const start = { x: event.clientX, y: event.clientY };
    let pointer = start.x;
    let place = from;
    let frame = 0;

    const isSamePlace = () => place === from || place === from + 1;

    function pointAt() {
      place = placeUnder(pointer, headings);
      if (isSamePlace()) {
        line.hidden = true;
      } else {
        drawLine(table, headings, place);
      }
    }

    function scroll() {
      const before = table.scrollLeft;
      const speed = scrollSpeed(table, pointer);
      frame = 0;
      if (!speed) {
        return;
      }

      table.scrollLeft += speed;
      if (table.scrollLeft !== before) {
        pointAt();
      }
      frame = requestAnimationFrame(scroll);
    }

    function pickUp() {
      grid.dragging = key;
      ghost.innerHTML = `${svg('move')}<span>${esc(heading.textContent.trim())}</span>`;
      ghost.hidden = false;
      cells.forEach((cell) => cell.classList.add('col-lift'));
      document.body.classList.add('col-moving');
    }

    followPointer((move) => {
      const distance = Math.max(Math.abs(move.clientX - start.x), Math.abs(move.clientY - start.y));
      if (!grid.dragging && distance < DRAG_STARTS) {
        return;
      }
      if (!grid.dragging) {
        pickUp();
      }

      pointer = move.clientX;
      ghost.style.transform = `translate(${pointer + 14}px, ${move.clientY + 12}px)`;
      pointAt();
      frame ||= requestAnimationFrame(scroll);
    }, (isDropped) => {
      cancelAnimationFrame(frame);
      if (!grid.dragging) {
        return; // it was a click
      }

      skipClick();
      ghost.hidden = true;
      line.hidden = true;
      cells.forEach((cell) => cell.classList.remove('col-lift'));
      document.body.classList.remove('col-moving');

      if (isDropped && !isSamePlace()) {
        grid.layout.write('order', orderAfter(grid.layout, headings, key, place));
        grid.isWaiting = true;
      }
      letGo(grid);
    });
  }

  // as wide as the widest thing in them
  function fitColumns(grid, keys) {
    const { layout } = grid;
    const table = grid.element();
    const widths = layout.widths();
    const shown = layout.shown();
    const cellsBefore = G.valueOf(grid.options.lead) ? 2 : 1; // nth-child counts from 1

    const sizes = shown.map((column) => (keys.includes(column.key) ? 'max-content' : `${layout.widthOf(column, widths)}px`));

    table.classList.add('measuring');
    table.style.setProperty('--cols', layout.tracks(sizes));

    shown.forEach((column, place) => {
      if (keys.includes(column.key)) {
        const cells = [...table.querySelectorAll(`.tr:not(.grp) > :nth-child(${place + cellsBefore})`)];
        const widest = Math.max(...cells.map((cell) => cell.getBoundingClientRect().width));
        widths[column.key] = Math.min(WIDEST, Math.max(SMALLEST, Math.ceil(widest) + 4));
      }
    });

    table.classList.remove('measuring');
    layout.write('widths', widths);
    layout.setTracks(table);
  }

  function headingPressed(grid, event) {
    const grip = event.target.closest('[data-grid-grip]');
    const heading = event.target.closest('[data-grid-col]');
    if (event.button !== 0 || !heading || event.target.closest('[data-grid-menu]')) {
      return;
    }

    if (grip) {
      resizeColumn(grid, event, grip);
    } else {
      moveColumn(grid, event, heading);
    }
  }

  Object.assign(G, { headingPressed, fitColumns });
})();
