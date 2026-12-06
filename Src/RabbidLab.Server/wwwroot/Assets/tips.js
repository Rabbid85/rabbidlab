// Tooltips for every page. Give an element data-tip="A few words" and it shows in the console's own box (.tipbox in console.css) on hover or focus. Any title is converted to data-tip on first hover.
(() => {
  // A popover, so it is in the top layer above any dialog and positioned against the screen. Inside a glass dialog the backdrop filter would make the dialog its containing block and the box would land off to the side.
  const box = document.createElement('div');
  box.className = 'tipbox';
  box.popover = 'manual';
  box.setAttribute('role', 'tooltip');
  let tipFor = null;
  let timer = null;

  // The element with a hint at or above this one; a title becomes its data-tip here.
  const tipOf = (el) => {
    const t = el?.closest?.('[data-tip], [title]');
    if (t?.hasAttribute('title')) {
      const text = t.getAttribute('title');
      t.removeAttribute('title');
      if (text) {
        t.dataset.tip = text;
        if (!t.getAttribute('aria-label') && !t.textContent.trim()) t.setAttribute('aria-label', text);
      }
    }
    return t?.dataset.tip ? t : null;
  };
  const hide = () => {
    clearTimeout(timer);
    tipFor = null;
    box.classList.remove('show');
    if (box.matches(':popover-open')) box.hidePopover();
  };
  // A hint that only says what's already on screen stays hidden, unless that text is cut off.
  const clipped = (t) => [t, ...t.querySelectorAll('*')].some((e) => e.scrollWidth > e.clientWidth + 1);
  const repeats = (t) => (t.innerText ?? t.textContent ?? '').includes(t.dataset.tip.trim());
  const show = (t) => {
    if (repeats(t) && !clipped(t)) return;
    // Shown again each time, so it goes above a window or menu opened since.
    if (box.matches(':popover-open')) box.hidePopover();
    box.showPopover();
    box.textContent = t.dataset.tip;
    const r = t.getBoundingClientRect();
    const w = box.offsetWidth;
    const h = box.offsetHeight;
    const up = r.bottom + 8 + h > innerHeight - 8;
    box.classList.toggle('up', up);
    box.style.setProperty('left', `${Math.max(8, Math.min(r.left + r.width / 2 - w / 2, innerWidth - w - 8))}px`);
    box.style.setProperty('top', `${up ? Math.max(8, r.top - h - 8) : r.bottom + 8}px`);
    box.classList.add('show');
  };
  const later = (t, wait) => {
    if (t === tipFor) return;
    hide();
    if (!t) return;
    tipFor = t;
    timer = setTimeout(() => { if (tipFor === t && t.isConnected) show(t); }, wait);
  };

  document.body.append(box);
  // No tooltip while a button is held (a dragged column edge keeps passing under the pointer), and none for the element just pressed until the pointer leaves it.
  let pressed = null;
  document.addEventListener('pointerover', (e) => {
    const t = tipOf(e.target);
    if (e.buttons || (t && t === pressed)) { hide(); return; }
    pressed = null;
    later(t, 0);
  });
  document.addEventListener('pointerdown', (e) => { pressed = tipOf(e.target); }, true);
  document.addEventListener('focusin', (e) => later(e.target.matches?.(':focus-visible') ? tipOf(e.target) : null, 0));
  ['pointerdown', 'scroll', 'focusout', 'keydown'].forEach((ev) => document.addEventListener(ev, hide, true));
  window.addEventListener('blur', hide);
})();
