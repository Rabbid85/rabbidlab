// Skeleton engine: grey pulsing placeholders in the shape of what is loading, until a first read returns. Use it for anything waiting on a first read (R.skeleton); use the flask (R.busy) for something the user started.
//   R.skeleton(el, kind, count, options)   draws kind in el; kind '' removes it
//   R.skeleton.scan(root)                  draws every [data-skel="kind:count"] inside root, for HTML built as a string
//   R.skeleton.html(kind, count)           the placeholders as a string
//   R.skeleton.inline('num' | 'text')      one placeholder inside a line
// Kinds: rows, tiles, devices, grid (aligned under a grid's headings), panel, facts, timeline, form, lines.
(() => {
  const W = [45, 60, 30, 75];
  const bar = (i, k = 0) => `<i class="sk w${W[(i + k) % 4]}"></i>`;
  const lines = (i, n) => `<span class="sk-lines">${Array.from({ length: n }, (_, k) => bar(i, k)).join('')}</span>`;
  const row = (i) => `<div class="sk-row"><i class="sk sq"></i>${lines(i, 2)}<i class="sk end"></i></div>`;
  const gridWidths = (o) => (o.widths?.length ? o.widths : [36, ...Array.from({ length: o.cols || 5 }, () => 0)]);
  const facts = (n) =>`<div class="sk-facts">${Array.from({ length: n }, (_, i) => `<span>${bar(i, 2)}${bar(i, 1)}</span>`).join('')}</div>`;
  const SHAPES = {
    rows: (n) => Array.from({ length: n }, (_, i) => row(i)).join(''),
    tiles: (n) => `<i class="sk sk-head"></i><div class="sk-tiles">${Array.from({ length: n }, (_, i) => `<div class="sk-tile"><i class="sk sq"></i>${lines(i, 3)}</div>`).join('')}</div>`,
    // a name at the left, its parts in columns
    devices: (n) => Array.from({ length: n }, (_, i) => `
      <div class="sk-dev">
        ${lines(i, 3)}
        ${lines(i + 1, 4)}
        ${lines(i + 2, 4)}
        ${lines(i, 4)}
        ${lines(i + 3, 4)}
      </div>`).join(''),
    // widths: the grid's heading cell widths, so each placeholder sits under its column. lead: a tick column first. tail: the Columns button's cell last. Without widths: cols even columns after a tick column.
    grid: (n, o) => {
      const ws = gridWidths(o);
      const lead = !o.widths?.length || !!o.lead;
      const cell = (i, k) => (k === 0 && lead ? '<span><i class="sk tick"></i></span>' : k === ws.length - 1 && o.tail ? '<span></span>' : `<span>${bar(i, k)}</span>`);
      return Array.from({ length: n }, (_, i) => `<div class="sk-grow">${ws.map((_w, k) => cell(i, k)).join('')}</div>`).join('');
    },
    panel: (n) => `<div class="sk-phead"><i class="sk sq"></i>${lines(0, 2)}</div><div class="sk-chips"><i class="sk"></i><i class="sk"></i><i class="sk"></i></div>`
      + `${facts(4)}<div class="sk-chips tabs"><i class="sk"></i><i class="sk"></i><i class="sk"></i></div>${SHAPES.rows(n)}`,
    facts,
    timeline: (n) => `<div class="sk-steps">${Array.from({ length: n }, (_, i) => `<div class="sk-step"><i class="sk dot"></i>${lines(i, 3)}</div>`).join('')}</div>`,
    form: (n) => Array.from({ length: n }, (_, i) => `<div class="sk-field">${bar(i, 2)}<i class="sk box"></i></div>`).join(''),
    lines: (n) => `<div class="sk-para">${Array.from({ length: n }, (_, i) => bar(i, 3)).join('')}</div>`,
  };

  const clear = (el) => {
    if (!el) return;
    if (el.firstElementChild?.classList.contains('sk-wrap')) el.replaceChildren();
    el.removeAttribute('aria-busy');
  };
  const skeleton = (el, kind = 'rows', count = 6, options = {}) => {
    if (!el) return;
    if (!kind) { clear(el); return; }
    const shape = SHAPES[kind] || SHAPES.rows;
    el.innerHTML = `<div class="sk-wrap" data-sk="${kind}" aria-hidden="true">${shape(count, options)}</div>`;
    // The page's CSP refuses style attributes in markup, so the grid's column widths are set here.
    if (kind === 'grid') el.firstElementChild.style.setProperty('--sk-cols', gridWidths(options).map((w) => (w ? `${w}px` : 'minmax(0, 1fr)')).join(' '));
    el.setAttribute('aria-busy', 'true');
  };
  skeleton.clear = clear;
  skeleton.scan = (root = document) => root.querySelectorAll('[data-skel]').forEach((el) => {
    const [kind, count] = el.dataset.skel.split(':');
    skeleton(el, kind, Number(count) || 6);
  });
  // For HTML built as a string; the grid kind needs skeleton(el, …) instead, for its widths.
  skeleton.html = (kind = 'rows', count = 6, options = {}) => `<div class="sk-wrap" data-sk="${kind}" aria-hidden="true">${(SHAPES[kind] || SHAPES.rows)(count, options)}</div>`;
  skeleton.inline = (kind = 'text') => `<i class="sk sk-${kind === 'num' ? 'num' : 'text'}"></i>`;
  skeleton.kinds = Object.keys(SHAPES);
  window.RabbidSkeleton = skeleton;
})();
