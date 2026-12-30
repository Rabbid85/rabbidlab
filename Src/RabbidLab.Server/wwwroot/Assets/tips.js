// the hints: data-tip="a few words" shows in a box of our own on hover or focus. A title becomes one
(() => {
  const EDGE = 8;

  // a popover, so it's over any window that's open
  const box = document.createElement('div');
  box.className = 'tipbox';
  box.popover = 'manual';
  box.setAttribute('role', 'tooltip');
  document.body.append(box);

  let hinted = null; // the element whose hint shows, or is about to
  let pressed = null;
  let timer = null;

  function useTitle(element) {
    const title = element.getAttribute('title');
    element.removeAttribute('title');
    if (!title) {
      return;
    }

    element.dataset.tip = title;
    if (!element.getAttribute('aria-label') && !element.textContent.trim()) {
      element.setAttribute('aria-label', title);
    }
  }

  function hintedAt(target) {
    const element = target.closest?.('[data-tip], [title]');
    if (element?.hasAttribute('title')) {
      useTitle(element);
    }
    return element?.dataset.tip ? element : null;
  }

  const isCut = (element) => element.scrollWidth > element.clientWidth + 1;

  // the words are on screen already, and not cut off
  function isRead(element) {
    const words = element.innerText ?? element.textContent;
    return words.includes(element.dataset.tip.trim()) && ![element, ...element.querySelectorAll('*')].some(isCut);
  }

  function hide() {
    clearTimeout(timer);
    hinted = null;
    box.classList.remove('show');
    if (box.matches(':popover-open')) {
      box.hidePopover();
    }
  }

  // under the element, or over it when there's no room
  function place(element) {
    const { left, top, bottom, width } = element.getBoundingClientRect();
    const isUp = bottom + EDGE + box.offsetHeight > innerHeight - EDGE;
    const middle = left + width / 2 - box.offsetWidth / 2;
    const furthest = innerWidth - box.offsetWidth - EDGE;
    box.classList.toggle('up', isUp);
    box.style.left = `${Math.max(EDGE, Math.min(middle, furthest))}px`;
    box.style.top = `${isUp ? Math.max(EDGE, top - box.offsetHeight - EDGE) : bottom + EDGE}px`;
  }

  function show(element) {
    if (!element.isConnected || isRead(element)) {
      return;
    }
    box.showPopover();
    box.textContent = element.dataset.tip;
    place(element);
    box.classList.add('show');
  }

  function showFor(element) {
    if (element === hinted) {
      return;
    }
    hide();
    if (element) {
      hinted = element;
      timer = setTimeout(show, 0, element);
    }
  }

  document.addEventListener('pointerover', ({ target, buttons }) => {
    const element = hintedAt(target);
    // while something is dragged, and on a button that was just clicked, it would only be in the way
    if (buttons || (element && element === pressed)) {
      hide();
      return;
    }
    pressed = null;
    showFor(element);
  });

  document.addEventListener('pointerdown', ({ target }) => {
    pressed = hintedAt(target);
  }, true);

  document.addEventListener('focusin', ({ target }) => {
    showFor(target.matches(':focus-visible') ? hintedAt(target) : null);
  });

  for (const event of ['pointerdown', 'scroll', 'focusout', 'keydown']) {
    document.addEventListener(event, hide, true);
  }
  window.addEventListener('blur', hide);
})();
