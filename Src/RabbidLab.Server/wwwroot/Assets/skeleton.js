// grey placeholders in the shape of what's loading, for a first read. What somebody started themselves shows the flask, R.busy
(() => {
  const WIDTHS = [45, 60, 30, 75];

  const repeat = (number, draw) => Array.from({ length: number }, (_, index) => draw(index)).join('');
  // the seed is so two rows don't look the same
  const line = (seed) => `<i class="sk w${WIDTHS[seed % 4]}"></i>`;
  const lines = (number, seed) => `<span class="sk-lines">${repeat(number, (index) => line(seed + index))}</span>`;

  // --- the grid ---
  // widths are those of its headings, 0 takes what's left. Without them there's a tick column and then cols even ones
  const gridWidths = ({ widths, cols }) => widths || [36, ...Array(cols).fill(0)];

  function gridRow(row, options) {
    const { widths, lead, tail } = options;
    const all = gridWidths(options);
    const cells = all.map((_, index) => {
      if (index === 0 && (lead || !widths)) {
        return '<span><i class="sk tick"></i></span>';
      }
      const isEmpty = tail && index === all.length - 1;
      return `<span>${isEmpty ? '' : line(row + index)}</span>`;
    });
    return `<div class="sk-grow">${cells.join('')}</div>`;
  }

  // the csp drops style attributes, so the widths are set from here
  function setGridWidths(grid, options) {
    const columns = gridWidths(options).map((width) => (width ? `${width}px` : 'minmax(0, 1fr)'));
    grid.style.setProperty('--sk-cols', columns.join(' '));
  }

  // --- the kinds ---
  const row = (index) => `
    <div class="sk-row">
      <i class="sk sq"></i>
      ${lines(2, index)}
      <i class="sk end"></i>
    </div>`;

  const tile = (index) => `
    <div class="sk-tile">
      <i class="sk sq"></i>
      ${lines(3, index)}
    </div>`;

  const device = (index) => `
    <div class="sk-dev">
      ${lines(3, index)}
      ${lines(4, index + 1)}
      ${lines(4, index + 2)}
      ${lines(4, index)}
      ${lines(4, index + 3)}
    </div>`;

  const step = (index) => `
    <div class="sk-step">
      <i class="sk dot"></i>
      ${lines(3, index)}
    </div>`;

  const field = (index) => `
    <div class="sk-field">
      ${line(index + 2)}
      <i class="sk box"></i>
    </div>`;

  const KINDS = {
    rows: (count) => repeat(count, row),
    grid: (count, options) => repeat(count, (index) => gridRow(index, options)),
    tiles: (count) => `<i class="sk sk-head"></i><div class="sk-tiles">${repeat(count, tile)}</div>`,
    devices: (count) => repeat(count, device),
    timeline: (count) => `<div class="sk-steps">${repeat(count, step)}</div>`,
    form: (count) => repeat(count, field),
  };

  const html = (kind, count, options) => `<div class="sk-wrap" aria-hidden="true">${KINDS[kind](count, options)}</div>`;

  function clear(element) {
    if (element.firstElementChild?.classList.contains('sk-wrap')) {
      element.replaceChildren();
    }
    element.removeAttribute('aria-busy');
  }

  // most lists are simply drawn over it, and then nobody takes the mark off
  const watcher = new MutationObserver((changes) => {
    for (const { target } of changes) {
      if (target.ariaBusy && !target.querySelector(':scope > .sk-wrap')) {
        target.removeAttribute('aria-busy');
      }
    }
  });

  // kind '' takes it away
  function skeleton(element, kind, count, options) {
    if (!element) {
      return;
    }
    if (!kind) {
      clear(element);
      return;
    }
    element.innerHTML = html(kind, count, options);
    element.setAttribute('aria-busy', 'true');
    watcher.observe(element, { childList: true });
    if (kind === 'grid') {
      setGridWidths(element.firstElementChild, options);
    }
  }

  skeleton.html = html;

  // every data-skel="kind:count" under root
  skeleton.scan = (root) => {
    for (const element of root.querySelectorAll('[data-skel]')) {
      const [kind, count] = element.dataset.skel.split(':');
      skeleton(element, kind, Number(count));
    }
  };

  window.RabbidSkeleton = skeleton;
})();
