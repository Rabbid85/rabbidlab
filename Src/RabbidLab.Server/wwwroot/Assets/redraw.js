// puts new html in an element. the same html again leaves it alone, somebody may be pointing at it
(() => {
  const R = window.RabbidLab;
  const MOVES = ['data-tip', 'data-i']; // a hint, and a row's number: they change while the row is still the same
  const drawn = new WeakMap(); // element -> { html, first }

  function stepTo(element) {
    const names = [...element.attributes].filter(({ name }) => name.startsWith('data-') && !MOVES.includes(name));
    if (names.length) {
      return names.map(({ name, value }) => `[${name}="${CSS.escape(value)}"]`).join('');
    }
    return `:nth-child(${[...element.parentElement.children].indexOf(element) + 1})`;
  }

  function pathTo(element, container) {
    const steps = [];
    for (let at = element; at !== container; at = at.parentElement) {
      steps.unshift(stepTo(at));
    }
    return `:scope > ${steps.join(' > ')}`;
  }

  // the new html throws away the button the keyboard is on, so this goes to the same one again
  function keepFocus(container, draw) {
    const focused = container.querySelector(':focus-visible');
    if (!focused) {
      draw();
      return;
    }

    const path = pathTo(focused, container);
    const { selectionStart, selectionEnd } = focused;
    draw();

    const again = container.querySelector(path);
    again?.focus({ preventScroll: true });
    if (selectionStart != null) {
      again?.setSelectionRange(selectionStart, selectionEnd);
    }
  }

  // false when nothing had to change
  R.redraw = (element, html) => {
    const before = drawn.get(element);
    if (before?.html === html && before.first === element.firstElementChild) {
      return false;
    }

    keepFocus(element, () => {
      element.innerHTML = html;
    });
    drawn.set(element, { html, first: element.firstElementChild });
    return true;
  };
})();
