// Pages keep themselves up to date: what a page shows is read again while it's open, and drawn only when it changed.
(() => {
  const R = window.RabbidLab;
  const RETRY = 30000;
  const WAIT = 2000;
  const FIELDS = 'input:not([type="checkbox"], [type="radio"], [type="button"], [data-fb]), textarea, select, [contenteditable="true"]';
  const WRITING = 'textarea:not([readonly], [disabled]), [contenteditable="true"]';

  let isPressed = false;
  let isDragging = false;

  function onAny(types, run, options = true) {
    for (const type of types) {
      addEventListener(type, run, options);
    }
  }

  onAny(['pointerdown'], () => {
    isPressed = true;
  });
  onAny(['pointerup', 'pointercancel'], () => {
    isPressed = false;
  });
  onAny(['dragstart'], () => {
    isDragging = true;
  });
  onAny(['dragend', 'drop'], () => {
    isDragging = false;
  });
  // letting go over a drop-down's list is never heard
  onAny(['pointermove'], (event) => {
    if (!event.buttons) {
      isPressed = false;
    }
  }, { capture: true, passive: true });
  onAny(['blur'], () => {
    isPressed = false;
    isDragging = false;
  }, false);

  function hasCursor(area) {
    const field = document.activeElement;
    return area.contains(field) && field.matches(FIELDS);
  }

  function hasUnsavedText(area) {
    return [...area.querySelectorAll(WRITING)].some((box) => (box.value ?? box.textContent).trim());
  }

  // data-live is a window that follows what the page reads
  function isWindowOpen() {
    return !!document.querySelector('dialog[open]:modal:not([data-live]), :popover-open:not(.tipbox)');
  }

  function isInTheWay(areas) {
    return isPressed
      || isDragging
      || isWindowOpen()
      || document.body.matches('.col-dragging, .col-moving, .dw-sizing')
      || [...document.querySelectorAll('[data-drop]:not([hidden]), .busy-cover')].some((element) => element.checkVisibility())
      || areas.some((area) => hasCursor(area) || hasUnsavedText(area));
  }

  function scrolledParts(areas) {
    return areas.map((area) => [area, ...area.querySelectorAll('.table')]);
  }

  // tables stay scrolled where they were
  function keepScroll(areas, draw) {
    const places = scrolledParts(areas).map((parts) => parts.map((part) => [part.scrollLeft, part.scrollTop]));
    draw();
    scrolledParts(areas).forEach((parts, area) => {
      parts.forEach((part, index) => {
        const [left, top] = places[area][index] || [0, 0];
        if (left) {
          part.scrollLeft = left;
        }
        if (top) {
          part.scrollTop = top;
        }
      });
    });
  }

  // page() is it open, read() and draw(answer), now() what is drawn, every how often, and hold(), areas() and key(answer) where needed
  function live(options) {
    let timer = 0;
    let isReading = false;
    let isAskedAgain = false;

    function every() {
      return typeof options.every === 'function' ? options.every() : options.every;
    }

    function ownAreas() {
      return (options.areas?.() || []).filter(Boolean);
    }

    function mustWait() {
      const panel = R.panel.el.open ? [R.panel.body] : [];
      return !!options.hold?.() || isInTheWay([...ownAreas(), ...panel]);
    }

    function isShown() {
      return options.page() && !document.hidden;
    }

    function asText(answer) {
      return JSON.stringify(options.key ? options.key(answer) : answer);
    }

    function stop() {
      clearTimeout(timer);
      timer = 0;
    }

    function schedule(milliseconds) {
      stop();
      if (isShown()) {
        timer = setTimeout(readAgain, milliseconds);
      }
    }

    function drawChanges(answer) {
      if (asText(answer) === asText(options.now())) {
        return;
      }

      try {
        keepScroll(ownAreas(), () => options.draw(answer));
      } catch (error) {
        console.error('Rabbid Lab: drawing what changed went wrong', error);
      }
    }

    async function readAgain() {
      stop();
      isAskedAgain ||= isReading;
      if (isReading || !isShown()) {
        return;
      }
      if (mustWait()) {
        schedule(WAIT);
        return;
      }

      isAskedAgain = false;
      isReading = true;
      let answer;
      try {
        answer = await options.read();
      } catch {
        schedule(RETRY);
        return;
      } finally {
        isReading = false;
      }

      // somebody started typing or dragging meanwhile, read again after that
      if (isShown() && mustWait()) {
        schedule(WAIT);
        return;
      }
      if (isShown()) {
        drawChanges(answer);
        schedule(isAskedAgain ? 0 : every());
      }
    }

    document.addEventListener('rabbidlab:show', () => {
      if (!options.page()) {
        stop();
      } else if (!timer && !isReading) {
        schedule(every());
      }
    });
    document.addEventListener('visibilitychange', () => {
      if (document.hidden) {
        stop();
      } else if (options.page()) {
        readAgain();
      }
    });
    document.addEventListener('rabbidlab:online', () => {
      if (options.page()) {
        readAgain();
      }
    });
    return { now: readAgain };
  }

  R.live = live;
})();
