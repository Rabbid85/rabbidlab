// Data grids for every table. A page gives R.grid its columns and rows; the grid handles sort, the column menu, resize, Group by, row density and paging over 25 rows. Layout is stored per grid in this browser.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, saved: read, save: keep } = R;
  const DENSITY = 'rabbidlab.ad.density';
  const density = () => (read(DENSITY) === 'relaxed' ? 'relaxed' : 'compact');
  const GAP = 20; // between columns, with the line in the middle
  const PAD = 16; // a row's own padding at each side (console.css .tr)
  const EXT = GAP / 2; // a pinned cell reaches half way into the gap at each side, so nothing shows through
  const of = (v) => (typeof v === 'function' ? v() : v);
  const blank = '<span class="muted">-</span>';
  // What a cell says, without its markup: for grouping, filtering and finding.
  const ENT = { '&amp;': '&', '&lt;': '<', '&gt;': '>', '&quot;': '"', '&#39;': "'" };
  const plain = (html) => String(html).replace(/<[^>]*>/g, '').replace(/&(amp|lt|gt|quot|#39);/g, (m) => ENT[m]).trim();
  // A cell's plain text ('' if blank). A column whose cell shows more than its value (Down 5 min) supplies the value as word(x).
  const text = (c, x) => {
    const v = c.word ? c.word(x) : c.cell ? plain(c.cell(x)) : c.get(x);
    return v == null || v === '-' ? '' : String(v);
  };
  const tools = new WeakMap(); // a list bar's tools element -> the grid it's showing
  const drawn = new WeakMap(); // a table -> the rows last drawn into it
  const PER = 'rabbidlab.grid.per'; // rows on a page, for every list
  const PERS = [25, 50, 100];
  const perPage = () => { const n = Number(read(PER)); return PERS.includes(n) ? n : PERS[0]; };
  const pagers = new WeakMap(); // a pager -> the grid it is for, and what it shows

  // clicks go to the grid that drew the table last. a side panel gets new tables all the time
  const owners = new WeakMap();
  function ownTable(table, handlers) {
    if (!owners.has(table)) {
      for (const type of Object.keys(handlers)) {
        table.addEventListener(type, (event) => owners.get(table)[type](event));
      }
    }
    owners.set(table, handlers);
  }

  // While a heading is dragged: its label following the pointer, and a line down the table where it lands.
  const ghost = document.createElement('div');
  ghost.className = 'col-ghost';
  ghost.hidden = true;
  const line = document.createElement('div');
  line.className = 'col-line';
  line.hidden = true;
  document.body.append(ghost, line);
  const MOVE = 6; // pixels a press moves before it's a drag and not a click
  const EDGE = 48; // this near a table's side while dragging, it scrolls that way

  // o: { el, key, store, cols, sort, lead: { w, head, cell }, tail: { w, cell }, row(x, i), rowClass(x), empty, loading, redraw, headButton }.
  // el, key, cols, sort, lead, tail and empty may be functions, for a grid that shows different pages. loading: true (or a function) shows placeholder rows instead of empty.
  // headButton: false hides the Columns button. For several tables sharing columns (one per group), el holds them and table() makes each.
  // Column: { key, label, w, get(x), cell(x), text(x), word(x), on, fixed, nosort, nogroup, group }. group: { key(x), head(xs), side(xs), rank(x), cls(xs) } for its group headings.
  // o.group: default grouping, { on, keys }.
  const grid = (o) => {
    const el = () => of(o.el);
    const name = (what) => `${o.store || 'rabbidlab.grid'}.${what}.${of(o.key)}`;
    // Every column, in the order it was dragged to (new ones keep their place at the end).
    const cols = () => {
      const all = of(o.cols) || [];
      const order = read(name('order'));
      if (!Array.isArray(order)) return all;
      const at = (c) => { const i = order.indexOf(c.key); return i < 0 ? 1000 + all.indexOf(c) : i; };
      return [...all].sort((a, b) => at(a) - at(b));
    };
    const g = {};
    g.cols = cols;
    g.text = text;
    // Group by: on or off, and the columns the rows are gathered by, outermost first.
    const groupSet = () => { const s = read(name('group')) ?? of(o.group); return { on: !!s?.on, keys: Array.isArray(s?.keys) ? s.keys : [] }; };
    const groupCols = () => { const s = groupSet(); return s.on ? s.keys.map((k) => cols().find((c) => c.key === k && !c.nogroup)).filter(Boolean) : []; };
    const folded = new Set(); // the groups that are closed, until the page is opened again
    // Opens or closes a group by its id (the grid's key, then /value for each grouped column), as a click on its heading would.
    g.fold = (id, shut) => (shut ? folded.add(id) : folded.delete(id));
    // Pinned columns: { key: 'left' | 'right' }. Shown first or last and sticky during horizontal scroll.
    const pins = () => { const p = read(name('pins')); return p && typeof p === 'object' && !Array.isArray(p) ? p : {}; };
    g.shown = () => {
      const keys = read(name('cols'));
      const p = pins();
      const side = (c) => (p[c.key] === 'left' ? 0 : p[c.key] === 'right' ? 2 : 1);
      return cols().filter((c) => c.fixed || (Array.isArray(keys) ? keys.includes(c.key) : c.on)).sort((a, b) => side(a) - side(b));
    };
    g.sortBy = () => {
      const s = read(name('sort'));
      return s && cols().some((c) => c.key === s.key && !c.nosort) ? s : of(o.sort) || null;
    };
    const widths = () => read(name('widths')) || {};
    const widthOf = (c, wd = widths()) => wd[c.key] || c.w || 150;
    // The tracks: the lead (a tick), each column at its width in pixels, and the tail taking what's left.
    const setTracks = (shown, list = shown.map((c) => `${widthOf(c)}px`)) => {
      const lead = of(o.lead);
      const tail = Math.max(of(o.tail)?.w || 8, o.headButton === false ? 0 : 30); // room for Columns at the end
      const t = el();
      t.style.setProperty('--cols', `${lead ? `${lead.w}px ` : ''}${list.join(' ')} minmax(${tail}px, 1fr)`);
      t.style.setProperty('--minw', `${(lead ? lead.w + GAP : 0) + shown.reduce((n, c) => n + widthOf(c) + GAP, 0) + tail + 32}px`);
      // Sticky offset for each pinned column: the distance of its outer edge from its side (sticky uses the border box).
      const px = list.map((w) => parseFloat(w));
      if (px.some((w) => Number.isNaN(w))) return; // being measured
      const p = pins();
      let x = PAD + (lead ? lead.w + GAP : 0);
      shown.forEach((c, i) => { if (p[c.key] === 'left') t.style.setProperty(`--gpin${i}`, `${x === PAD ? 0 : x - EXT}px`); x += px[i] + GAP; });
      let r = PAD + tail + GAP;
      for (let i = shown.length - 1; i >= 0; i -= 1) if (p[shown[i].key] === 'right') { t.style.setProperty(`--gpin${i}`, `${r - EXT}px`); r += px[i] + GAP; }
    };
    // Blanks go last either way.
    g.sorted = (list) => {
      const s = g.sortBy();
      const c = s && cols().find((x) => x.key === s.key);
      if (!c) return list;
      const val = (x) => { const v = c.get(x); return typeof v === 'number' ? v : String(v ?? '').toLowerCase(); };
      return [...list].sort((a, b) => {
        const x = val(a);
        const y = val(b);
        if (x === '' || y === '') return x === y ? 0 : x === '' ? 1 : -1;
        return (x < y ? -1 : x > y ? 1 : 0) * s.dir;
      });
    };
    // The heading and the rows, sorted and grouped: { rows (in the order shown), html }.
    const body = (list, paged = false) => {
      const sorted = g.sorted(list);
      const shown = g.shown();
      const s = g.sortBy();
      const lead = of(o.lead);
      const tail = of(o.tail);
      const by = groupCols();
      setTracks(shown);
      // Pinned cells: left ones first with a line after the last, right ones last with a line before the first. With any pinned, the ticks (left) or row buttons (right) stick too.
      const p = pins();
      const lefts = shown.filter((c) => p[c.key] === 'left').length;
      const rights = shown.filter((c) => p[c.key] === 'right').length;
      // Sticky offsets come from grid.css via data-gpl / data-gpr (the column's --gpinN), because CSP blocks style attributes.
      const pin = shown.map((c, i) => (i < lefts ? { cls: ` pin pin-l${i === lefts - 1 ? ' last' : ''}${i === 0 && !lead ? ' edge-l' : ''}`, at: ` data-gpl="${i}"` }
        : i >= shown.length - rights ? { cls: ` pin pin-r${i === shown.length - rights ? ' first' : ''}`, at: ` data-gpr="${i}"` } : { cls: '', at: '' }));
      const leadPin = lefts ? ' pin pin-l edge-l' : '';
      const tailPin = rights ? ' pin pin-r edge-r' : '';
      const head = shown.map((c, i) => `<div class="th-cell${pin[i].cls}" data-grid-col="${c.key}"${pin[i].at}>${c.nosort ? `<span class="th-sort still"><span class="lbl">${esc(c.label)}</span></span>`
        : `<button type="button" class="th-sort${s?.key === c.key ? ' on' : ''}" data-grid-sort="${c.key}" title="${esc(c.label)}"><span class="lbl">${esc(c.label)}</span>`
          + `${s?.key === c.key ? svg(s.dir > 0 ? 'arrow-up' : 'arrow-down', 'arr') : ''}</button>`}`
        + `<button type="button" class="th-menu" data-grid-menu="${c.key}" aria-label="${esc(c.label)} column options">${svg('dots')}</button><i class="th-grip" data-grid-grip="${c.key}" data-tip="Drag to resize"></i></div>`).join('');
      const button = o.headButton === false ? '' : `<button type="button" class="gcols" data-grid-cols data-tip="Columns" aria-label="Columns">${svg('columns')}</button>`;
      // rows: in the order shown, so a row's number is its place in what draw() gives back, grouped or not.
      const rows = [];
      const row = (x) => {
        const i = rows.push(x) - 1;
        return `<div class="tr${o.rowClass ? ` ${o.rowClass(x)}` : ''}"${o.row ? o.row(x, i) : ''}>${lead ? `<div class="lead${leadPin}">${lead.cell(x, i)}</div>` : ''}`
          + shown.map((c, k) => { const v = c.cell ? c.cell(x) : c.get(x); return `<div${pin[k].cls ? ` class="${pin[k].cls.trim()}"${pin[k].at}` : ''}>${c.cell ? v : v === '' || v == null ? blank : `<span class="ell">${esc(v)}</span>`}</div>`; }).join('')
          + `<div class="tr-tail${tailPin}">${tail?.cell ? tail.cell(x, i) : ''}</div></div>`;
      };
      // What to show, in order: a heading per value of the grouped column, then its rows (or the next column's headings) unless collapsed.
      const seq = [];
      const walk = (part, depth, path) => {
        if (depth >= by.length) { part.forEach((x) => seq.push({ x })); return; }
        const c = by[depth];
        const gc = c.group || {};
        const sets = new Map();
        part.forEach((x) => { const v = gc.key ? gc.key(x) : g.text(c, x) || 'None'; if (!sets.has(v)) sets.set(v, []); sets.get(v).push(x); });
        const rank = (v) => { const r = (gc.rank || c.get)(v); return typeof r === 'number' ? r : String(r ?? '').toLowerCase(); };
        [...sets].sort((a, b) => { const x = rank(a[1][0]); const y = rank(b[1][0]); return x < y ? -1 : x > y ? 1 : 0; }).forEach(([v, xs]) => {
          const id = `${of(o.key)}${path}/${v}`;
          const shut = folded.has(id);
          const cls = gc.cls ? gc.cls(xs) : '';
          seq.push({ depth, shut, xs, id, html: `<div class="tr grp${shut ? ' shut' : ''}${cls ? ` ${cls}` : ''}" data-grid-group="${esc(id)}" data-depth="${Math.min(depth, 3)}" tabindex="0"><div class="grp-cell">${svg('chevron-down', 'grp-chev')}`
            + `${gc.head ? gc.head(xs) : `<span class="ell">${esc(c.label)}: ${esc(v)}</span>`}<small>${xs.length.toLocaleString()}</small></div>${gc.side ? gc.side(xs) : ''}</div>` });
          if (!shut) walk(xs, depth + 1, `${path}/${v}`);
        });
      };
      walk(sorted, 0, '');
      // One page of it. Each row takes a slot, and so does a collapsed group. An open group's heading shows above its first row on the page.
      const places = seq.filter((e) => e.x || e.shut);
      const says = (e) => (e.x ? shown.slice(0, 3).map((c) => String(c.get(e.x) ?? '')).join('\u0001') : `\u0002${e.id}`);
      let from = 0;
      let to = places.length;
      if (paged) {
        const per = perPage();
        const was = turned.get(of(o.key));
        let page = 0;
        if (was?.go) page = was.page;
        else if (was?.page) {
          // The page follows its first row as rows come and go. If that row is gone or moved a page or more (filter, another view), go back to page one.
          const at = places.findIndex((e) => says(e) === was.says);
          page = at >= 0 && Math.abs(at - was.page * was.per) < was.per ? Math.floor(at / per) : 0;
        }
        const pages = Math.max(1, Math.ceil(places.length / per));
        page = Math.max(0, Math.min(page, pages - 1));
        from = page * per;
        to = Math.min(places.length, from + per);
        turned.set(of(o.key), { page, per, says: places[from] ? says(places[from]) : '' });
        paging = { page, pages, per, from, to, places: places.length };
      }
      let k = 0;
      let out = '';
      const open = []; // the open groups the next row is in, outermost first
      for (const e of seq) {
        if (!e.x && !e.shut) { open.length = e.depth; open[e.depth] = e; continue; }
        const on = k >= from && k < to;
        k += 1;
        if (!on) continue;
        if (e.shut) open.length = e.depth;
        for (const h of open) if (h && !h.put) { out += h.html; h.put = true; }
        if (e.x) out += row(e.x);
        else { rows.push(...e.xs); out += e.html; } // a closed group's rows are still part of the list: ticking everything counts them
      }
      const html = `<div class="tr th">${lead ? `<div class="lead${leadPin}">${lead.head || ''}</div>` : ''}${head}<div class="tr-tail${tailPin}">${button}</div></div>`
        + (sorted.length ? out : `<div class="empty">${of(o.empty) || 'No items.'}</div>`);
      return { rows, html, total: sorted.length };
    };
    // Paging: a list over 25 rows shows 25, 50 or 100 at a time (Rows per page, one setting for all lists, stored in this browser), with the pager below. The page keeps the only scroll bar.
    const turned = new Map(); // a list's key -> { page, per, says }: the page it is on, and what that page's first row says
    let paging = null; // the last draw's pages
    const first = () => turned.delete(of(o.key)); // sorted or grouped another way: the first page again
    const drawPager = (t) => {
      let p = t.nextElementSibling;
      const need = !!paging && paging.places > PERS[0];
      if (!p?.classList.contains('gpager')) {
        if (!need) return;
        p = document.createElement('div');
        p.className = 'gpager';
        t.after(p);
        const el0 = p;
        el0.addEventListener('click', (e) => { const b = e.target.closest('[data-grid-page]'); if (b && !b.disabled) pagers.get(el0)?.g.turn(Number(b.dataset.gridPage)); });
        el0.addEventListener('change', (e) => { if (e.target.matches('[data-grid-per]')) pagers.get(el0)?.g.per(Number(e.target.value)); });
      }
      p.hidden = !need;
      if (!need) { pagers.set(p, { g, html: '' }); return; }
      const { page, pages, per, places } = paging;
      const nums = (pages <= 7 ? [...Array(pages).keys()] : [...new Set([0, 1, page - 1, page, page + 1, pages - 2, pages - 1])].filter((n) => n >= 0 && n < pages)).sort((a, b) => a - b);
      let last = -1;
      const html = `<span class="gp-at">${(paging.from + 1).toLocaleString()} to ${paging.to.toLocaleString()} of ${places.toLocaleString()}</span>`
        + `<label class="gp-per">Rows per page<select data-grid-per aria-label="Rows per page">${PERS.map((n) => `<option${n === per ? ' selected' : ''}>${n}</option>`).join('')}</select></label><span class="grow"></span>`
        + `<nav class="gp-pages" aria-label="Pages"><button type="button" data-grid-page="${page - 1}"${page ? '' : ' disabled'}>Previous</button>`
        + nums.map((n) => { const gap = n - last > 1 ? '<span class="gp-gap">…</span>' : ''; last = n; return `${gap}<button type="button" data-grid-page="${n}"${n === page ? ' aria-current="page"' : ''}>${(n + 1).toLocaleString()}</button>`; }).join('')
        + `<button type="button" data-grid-page="${page + 1}"${page < pages - 1 ? '' : ' disabled'}>Next</button></nav>`;
      // The same pager again leaves it alone, with its open list or focus.
      if (pagers.get(p)?.g !== g || pagers.get(p).html !== html) p.innerHTML = html;
      pagers.set(p, { g, html });
    };
    // A new page starts at the top of its list, when that has scrolled out of sight.
    const toTop = () => {
      const m = document.querySelector('.main');
      const c = el().closest('.gcard') || el();
      if (!m || !m.contains(c)) return;
      const top = c.getBoundingClientRect().top - m.getBoundingClientRect().top;
      if (top < 0) m.scrollTop += top - 12;
    };
    g.turn = (n) => { turned.set(of(o.key), { page: Math.max(0, n), go: true }); o.redraw(); toTop(); };
    g.per = (n) => { keep(PER, n); o.redraw(); };
    // Draws the table that el is, and gives back the rows in the order shown.
    g.draw = (list) => {
      const t = el();
      ownTable(t, handlers);
      const { rows, html, total } = body(list, true);
      t.classList.add('dgrid', 'paged');
      t.classList.toggle('compact', density() === 'compact');
      t.classList.toggle('relaxed', density() === 'relaxed');
      // The same rows again leave the table alone, with its hover, focus and selection.
      const was = drawn.get(t);
      const same = !!was && was.html === html && was.loading === g.loading() && was.first === t.firstElementChild;
      if (same) {
        shownNow = total;
        drawPager(t);
        if (bar) drawTools();
        return rows;
      }
      t.innerHTML = html;
      drawn.set(t, { html, loading: g.loading(), first: t.firstElementChild });
      // Still being read: placeholder rows where the empty text would be, each block under its column's heading.
      const none = !rows.length && g.loading() ? t.querySelector(':scope > .empty') : null;
      if (none) {
        none.className = 'grid-loading';
        if (t.clientWidth) none.style.width = `${t.clientWidth}px`; // as wide as what shows, however wide the columns are
        const th = [...t.querySelectorAll(':scope > .th > div')];
        R.skeleton(none, 'grid', 8, { widths: th.length > 1 ? th.map((d) => d.offsetWidth) : null, lead: !!th[0]?.classList.contains('lead'), tail: true, cols: g.shown().length });
      }
      shownNow = total;
      drawPager(t);
      if (bar) drawTools();
      return rows;
    };
    // The grid's part of a list bar: Group by with its switch and field, the row count, and Compact or Relaxed. A page passes the element once (or on each draw when several grids share a bar).
    let bar = null;
    let rowsBar = null; // where Compact or Relaxed goes, when not at the end of the bar
    let shownNow = 0;
    g.loading = () => !!of(o.loading);
    // Row count; with ticks (o.picked), how many are ticked: "3/7 Items selected". Empty while loading.
    const count = () => {
      if (g.loading()) return '';
      const ticked = of(o.picked) || 0;
      return ticked ? `${ticked.toLocaleString()} of ${shownNow.toLocaleString()} ${shownNow === 1 ? 'item' : 'items'} selected`
        : `${shownNow.toLocaleString()} ${shownNow === 1 ? 'item' : 'items'}`;
    };
    // The count again, after the ticks changed without the rows being drawn.
    g.recount = () => {
      const el = bar && tools.get(bar) === g ? bar.querySelector('.gcount') : null;
      if (el) el.textContent = count();
    };
    const drawTools = () => {
      if (tools.get(bar) !== g) return; // another grid has the bar now
      const s = groupSet();
      const by = s.keys.map((k) => cols().find((c) => c.key === k)?.label).filter(Boolean).join(', ');
      const rows = `<div class="vswitch">${[['compact', 'Compact rows', 'view-list'], ['relaxed', 'Relaxed rows', 'view-rows']].map(([d, tip, icon]) => `<button type="button" data-density="${d}" aria-pressed="${density() === d}" data-tip="${tip}" aria-label="${tip}">${svg(icon)}</button>`).join('')}</div>`;
      bar.innerHTML = `<label class="gby"><input type="checkbox" data-grid-group-on${s.on && by ? ' checked' : ''}><span>Group by</span></label>`
        + `<button type="button" class="gby-pick" data-grid-group-pick>${esc(by || 'Select a column')}${svg('chevron-down', 'chev')}</button>`
        + `<span class="gcount">${count()}</span>${rowsBar ? '' : `<span class="grow"></span>${rows}`}`;
      if (rowsBar) rowsBar.innerHTML = rows;
    };
    const pickGroup = (button) => {
      const s = groupSet();
      R.picker.open(button, { key: `group.${name('g')}`, items: cols().filter((c) => !c.fixed && !c.nogroup).map((c) => ({ key: c.key, label: c.label })), picked: new Set(s.keys),
        change: (picked) => { keep(name('group'), { on: picked.size > 0, keys: [...picked] }); first(); o.redraw(); } });
    };
    // el: the list bar's part for this grid (Group by, count). rows: where Compact or Relaxed goes instead of the end of el (e.g. the end of its tabs).
    g.tools = (el, rows = null) => {
      bar = el;
      rowsBar = rows;
      tools.set(el, g);
      if (rows) tools.set(rows, g);
      el.classList.add('gtools');
      drawTools(); // before the first draw too, so a list still being read has its bar
      for (const node of [el, rows].filter(Boolean)) {
        if (node.dataset.gridTools) continue;
        node.dataset.gridTools = '1';
        // One set of listeners for the element: they go to whichever grid has it.
        node.addEventListener('change', (e) => { if (e.target.matches('[data-grid-group-on]')) tools.get(node).groupOn(e.target); });
        node.addEventListener('click', (e) => {
          const d = e.target.closest('[data-density]');
          if (d) tools.get(node).density(d.dataset.density);
          else if (e.target.closest('[data-grid-group-pick]')) tools.get(node).pickGroup(e.target.closest('[data-grid-group-pick]'));
        });
      }
    };
    g.pickGroup = pickGroup;
    g.density = (d) => { keep(DENSITY, d); o.redraw(); };
    // The switch: off, or on with what was picked; with nothing picked yet it opens the picker.
    g.groupOn = (box) => {
      const s = groupSet();
      if (box.checked && !s.keys.length) {
        box.checked = false;
        const pick = bar.querySelector('[data-grid-group-pick]');
        pickGroup(pick.offsetParent ? pick : box.closest('.gby')); // under the chip when the pick is hidden
        return;
      }
      keep(name('group'), { on: box.checked, keys: s.keys });
      first();
      o.redraw();
    };
    // One of several tables inside el, as HTML (cls: its own classes).
    g.table = (list, cls = '') => `<div class="table dgrid ${density()}${cls ? ` ${cls}` : ''}">${body(list).html}</div>`;
    // Downloads the given rows as CSV, with the visible columns in display order. A column's text() is what exports when get() is only for sorting.
    g.csv = (list, file) => {
      const cell = (v) => {
        // A leading quote keeps Excel from running a value that starts like a formula.
        const s = (v === null || v === undefined ? '' : String(v)).replace(/^[=+\-@\t\r]/, "'$&");
        return /[",\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
      };
      const shown = g.shown();
      const text = [shown.map((c) => cell(c.label)).join(','), ...g.sorted(list).map((x) => shown.map((c) => cell(c.text ? c.text(x) : c.get(x))).join(','))].join('\r\n');
      R.saveFile(`${file}.csv`, [`\uFEFF${text}`], 'text/csv');
    };
    // Columns: a tick for each column that can be hidden, and Reset (picker.js draws it).
    g.menu = (button) => {
      R.picker.open(button, { key: `cols.${name('g')}`, right: true, stars: false, clear: false,
        items: cols().filter((c) => !c.fixed).map((c) => ({ key: c.key, label: c.label })), picked: new Set(g.shown().filter((c) => !c.fixed).map((c) => c.key)),
        change: (picked) => { keep(name('cols'), [...picked]); o.redraw(); },
        foot: [{ label: 'Reset columns, order, widths and sort', icon: 'refresh', run: () => { ['cols', 'widths', 'sort', 'order', 'group', 'pins'].forEach((w) => keep(name(w), null)); o.redraw(); } }] });
    };
    // Fits columns to what's in them: every cell measured at its natural width.
    const fit = (keys) => {
      const shown = g.shown();
      const t = el();
      const wd = widths();
      const on = shown.map((c) => keys.includes(c.key));
      if (!on.some(Boolean)) return;
      t.classList.add('measuring');
      setTracks(shown, shown.map((c, i) => (on[i] ? 'max-content' : `${widthOf(c, wd)}px`)));
      const before = of(o.lead) ? 1 : 0;
      shown.forEach((c, i) => {
        if (!on[i]) return;
        const widest = Math.max(...[...t.querySelectorAll(`.tr:not(.grp) > :nth-child(${i + 1 + before})`)].map((cell) => cell.getBoundingClientRect().width));
        wd[c.key] = Math.min(700, Math.max(60, Math.ceil(widest) + 4));
      });
      t.classList.remove('measuring');
      keep(name('widths'), wd);
      setTracks(shown);
    };
    // A heading's menu: sort either way, pin to a side, group by it, hide it, fit all columns, choose columns.
    const colMenu = (button) => {
      const c = cols().find((x) => x.key === button.dataset.gridMenu);
      if (!c) return;
      const s = groupSet();
      const grouped = s.on && s.keys.length === 1 && s.keys[0] === c.key;
      const sort = (dir) => () => { keep(name('sort'), { key: c.key, dir }); first(); o.redraw(); };
      const side = pins()[c.key];
      const pin = (to) => () => { const p = pins(); if (to) p[c.key] = to; else delete p[c.key]; keep(name('pins'), Object.keys(p).length ? p : null); o.redraw(); };
      const unpin = { label: 'Unpin', icon: 'pin-off', run: pin(null) };
      R.picker.menu(button, [
        ...(c.nosort ? [] : [{ label: 'Sort A to Z', icon: 'sort', run: sort(1) }, { label: 'Sort Z to A', icon: 'sort-za', run: sort(-1) }, '-']),
        side === 'left' ? unpin : { label: 'Pin to left', icon: 'pin', run: pin('left') },
        side === 'right' ? unpin : { label: 'Pin to right', icon: 'pin-right', run: pin('right') },
        '-',
        ...(c.fixed || c.nogroup ? [] : [grouped ? { label: 'Stop grouping', icon: 'list', run: () => { keep(name('group'), { on: false, keys: s.keys }); first(); o.redraw(); } }
          : { label: 'Group by this column', icon: 'list', run: () => { keep(name('group'), { on: true, keys: [c.key] }); first(); o.redraw(); } }]),
        ...(c.fixed ? [] : [{ label: 'Hide column', icon: 'eye-off', run: () => { keep(name('cols'), g.shown().filter((x) => !x.fixed && x.key !== c.key).map((x) => x.key)); o.redraw(); } }]),
        '-',
        { label: 'Autosize all columns', icon: 'fit', run: () => fit(g.shown().map((x) => x.key)) },
        { label: 'Choose columns', icon: 'columns', run: () => g.menu(button) },
      ], { key: `col.${name('g')}.${c.key}` });
    };

    // Heading interactions: click to sort, drag sideways to move the column, drag an edge to resize, double-click an edge to fit.
    let sizing = false; // an edge is being dragged
    let moving = null; // the column whose heading is being dragged
    // A column being resized or moved: a page that redraws on its own waits for it.
    g.busy = () => sizing || !!moving;
    const headingClicked = (e) => {
      const cb = e.target.closest('[data-grid-cols]');
      if (cb) { g.menu(cb); return; }
      const mb = e.target.closest('[data-grid-menu]');
      if (mb && el().contains(mb)) { colMenu(mb); return; }
      // A group's heading opens and closes it.
      const gr = e.target.closest('[data-grid-group]');
      if (gr && el().contains(gr)) {
        if (folded.has(gr.dataset.gridGroup)) folded.delete(gr.dataset.gridGroup);
        else folded.add(gr.dataset.gridGroup);
        o.redraw();
        return;
      }
      const b = e.target.closest('[data-grid-sort]');
      if (!b || !el().contains(b)) return;
      const s = g.sortBy();
      keep(name('sort'), { key: b.dataset.gridSort, dir: s?.key === b.dataset.gridSort ? -s.dir : 1 });
      first();
      o.redraw();
    };
    // The click the browser sends after a drag lets go isn't a sort.
    const eatClick = () => {
      const eat = (c) => { c.stopPropagation(); c.preventDefault(); };
      window.addEventListener('click', eat, { capture: true, once: true });
      setTimeout(() => window.removeEventListener('click', eat, true), 0);
    };
    // Every drag ends the same way: on letting go, on Esc (back as it was), or when the window loses focus.
    const follow = (move, end) => {
      const up = () => done(true);
      const cancel = () => done(false);
      const esc = (k) => { if (k.key === 'Escape') { k.preventDefault(); done(false); } };
      const done = (ok) => {
        window.removeEventListener('pointermove', move);
        window.removeEventListener('pointerup', up);
        ['pointercancel', 'blur'].forEach((ev) => window.removeEventListener(ev, cancel));
        window.removeEventListener('keydown', esc, true);
        end(ok);
      };
      window.addEventListener('pointermove', move);
      window.addEventListener('pointerup', up);
      ['pointercancel', 'blur'].forEach((ev) => window.addEventListener(ev, cancel));
      window.addEventListener('keydown', esc, true);
    };

    // Resizing: the edge line follows the pointer, and the width is kept once it's let go.
    const resize = (e, grip) => {
      e.preventDefault();
      const key = grip.dataset.gridGrip;
      const start = e.clientX;
      const from = grip.closest('.th-cell').getBoundingClientRect().width;
      const shown = g.shown();
      const wd = widths();
      const was = wd[key];
      let frame = 0;
      sizing = true;
      grip.classList.add('on');
      document.body.classList.add('col-dragging');
      follow((m) => {
        wd[key] = Math.max(60, Math.round(from + m.clientX - start));
        if (!frame) frame = requestAnimationFrame(() => { frame = 0; setTracks(shown, shown.map((c) => `${widthOf(c, wd)}px`)); });
      }, (ok) => {
        cancelAnimationFrame(frame);
        if (!ok) { if (was == null) delete wd[key]; else wd[key] = was; }
        if (ok) keep(name('widths'), wd);
        setTracks(shown, shown.map((c) => `${widthOf(c, wd)}px`));
        grip.classList.remove('on');
        document.body.classList.remove('col-dragging');
        sizing = false;
        eatClick();
      });
    };

    // Moving a column: a press on a heading that travels sideways picks it up. The label follows the pointer, the column fades, a line shows where it lands, and the table scrolls near an edge. A press that doesn't travel is a click and sorts.
    const pickUp = (e, th) => {
      const key = th.dataset.gridCol;
      const row = th.parentElement;
      const table = th.closest('.table') || el();
      const x0 = e.clientX;
      const y0 = e.clientY;
      let on = false;
      let at = -1; // where it lands, among the headings shown
      let x = x0;
      let roll = 0;
      const heads = () => [...row.querySelectorAll(':scope > [data-grid-col]')];
      const from = () => heads().findIndex((h) => h.dataset.gridCol === key);
      const cells = () => {
        const nth = from() + 1 + (row.querySelector(':scope > .lead') ? 1 : 0);
        return el().querySelectorAll(`.tr:not(.grp) > :nth-child(${nth})`);
      };
      const place = () => {
        const hs = heads();
        at = hs.findIndex((h) => { const r = h.getBoundingClientRect(); return x < r.left + r.width / 2; });
        if (at < 0) at = hs.length;
        const f = from();
        // Next to where it is changes nothing: no line.
        if (at === f || at === f + 1) { line.hidden = true; return; }
        const box = table.getBoundingClientRect();
        const lx = at === 0 ? hs[0].getBoundingClientRect().left - GAP / 2 : hs[at - 1].getBoundingClientRect().right + GAP / 2;
        const top = Math.max(box.top, 0);
        line.style.cssText = `left:${Math.round(Math.min(Math.max(lx, box.left + 2), box.right - 2) - 1)}px;top:${top}px;height:${Math.max(0, Math.min(box.bottom, innerHeight) - top)}px`;
        line.hidden = false;
      };
      // Near the table's left or right side, it scrolls that way, faster the nearer.
      const scroll = () => {
        roll = 0;
        if (!on) return;
        const box = table.getBoundingClientRect();
        const near = x < box.left + EDGE ? -(box.left + EDGE - x) : x > box.right - EDGE ? x - (box.right - EDGE) : 0;
        if (!near || table.scrollWidth <= table.clientWidth) return;
        const before = table.scrollLeft;
        table.scrollLeft += Math.sign(near) * Math.min(24, 4 + Math.abs(near) / 2);
        if (table.scrollLeft !== before) place();
        roll = requestAnimationFrame(scroll);
      };
      follow((m) => {
        x = m.clientX;
        if (!on) {
          if (Math.abs(m.clientX - x0) < MOVE && Math.abs(m.clientY - y0) < MOVE) return;
          on = true;
          moving = key;
          ghost.innerHTML = `${svg('move')}<span>${esc(th.textContent.trim())}</span>`;
          ghost.hidden = false;
          cells().forEach((c) => c.classList.add('col-lift'));
          document.body.classList.add('col-moving');
        }
        ghost.style.transform = `translate(${m.clientX + 14}px, ${m.clientY + 12}px)`;
        place();
        if (!roll) roll = requestAnimationFrame(scroll);
      }, (ok) => {
        cancelAnimationFrame(roll);
        roll = 0;
        if (!on) return; // a click: it sorts
        eatClick();
        cells().forEach((c) => c.classList.remove('col-lift'));
        document.body.classList.remove('col-moving');
        ghost.hidden = true;
        line.hidden = true;
        moving = null;
        const hs = heads().map((h) => h.dataset.gridCol);
        const f = hs.indexOf(key);
        if (!ok || at < 0 || at === f || at === f + 1) return;
        // In front of the heading it was dropped before (hidden columns keep their places), or after the last one.
        const order = cols().map((c) => c.key).filter((k) => k !== key);
        const before = hs[at];
        order.splice(before ? order.indexOf(before) : order.indexOf(hs[hs.length - 1]) + 1, 0, key);
        keep(name('order'), order);
        o.redraw();
      });
    };

    const headingPressed = (e) => {
      if (e.button !== 0) return;
      const grip = e.target.closest('[data-grid-grip]');
      if (grip) { resize(e, grip); return; }
      if (e.target.closest('[data-grid-menu]')) return; // its ⋮ is a button, not a place to drag from
      const th = e.target.closest('[data-grid-col]');
      if (th && el().contains(th)) pickUp(e, th);
    };
    // A double-click on an edge fits that column.
    const edgeDoubleClicked = (e) => {
      const grip = e.target.closest('[data-grid-grip]');
      if (grip) fit([grip.dataset.gridGrip]);
    };
    const handlers = { click: headingClicked, pointerdown: headingPressed, dblclick: edgeDoubleClicked };
    if (el()) {
      ownTable(el(), handlers);
    }
    return g;
  };

  // A list that isn't a table (Links' tiles) still has columns to filter by: the cols() and text() a grid gives.
  grid.columns = (cols) => ({ cols: () => of(cols) || [], text });

  // A list whose rows go somewhere: a click on a row, or Enter on it, follows the link in it (link: its selector). Text being selected in a row isn't a click.
  grid.opens = (table, link) => {
    table.addEventListener('click', (e) => {
      if (!e.target.closest('a, button, input, label') && !String(getSelection())) e.target.closest('.tr')?.querySelector(link)?.click();
    });
    table.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('.tr')) e.target.querySelector(link)?.click(); });
  };

  // Row-arrive animation for every list: the row's space opens so rows below glide down, its cells slide in, the glow fades and its chip pops (.tr.arrive, grid.css). since: when it arrived, so a redraw continues the glow without reopening the space.
  const EASE = 'cubic-bezier(.22, 1, .36, 1)';
  const GLOW = 2800;
  R.arrive = (row, since = Date.now()) => {
    const gone = Date.now() - since;
    if (!row || gone >= GLOW) return;
    row.style.setProperty('--arrive-at', `${-gone}ms`);
    row.classList.add('arrive');
    setTimeout(() => row.classList.remove('arrive'), GLOW - gone);
    if (gone > 150 || matchMedia('(prefers-reduced-motion: reduce)').matches || !row.animate) return;
    const h = row.offsetHeight;
    row.style.overflow = 'hidden';
    row.animate([{ height: '0px', minHeight: '0px', opacity: 0 }, { height: `${h}px`, minHeight: '0px', opacity: 1 }], { duration: 420, easing: EASE })
      .finished.then(() => { row.style.overflow = ''; }, () => {});
    [...row.children].forEach((c, k) => c.animate([{ opacity: 0, transform: 'translateX(-14px)' }, { opacity: 1, transform: 'none' }],
      { duration: 460, delay: 140 + k * 28, easing: EASE, fill: 'backwards' }));
  };
  // A number that went up bumps once, in the accent colour.
  R.bump = (el) => {
    if (!el) return;
    el.classList.remove('bump');
    void el.offsetWidth;
    el.classList.add('bump');
  };

  // Ticks for every list that has them. attr is the boxes' data attribute in camelCase (gpoTick for data-gpo-tick; the heading box adds All). picked is a Set of ticked keys. ticks(): syncs the boxes to picked, marks each row, and sets the heading box to all, some or none.
  const tickBoxes = (table, attr) => [...table.querySelectorAll(`[${dataName(attr)}]`)];
  const dataName = (attr) => `data-${attr.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`)}`;

  function tickBox(attributes, label) {
    return `<label class="tk"><input type="checkbox" ${attributes} aria-label="${esc(label)}"></label>`;
  }

  grid.tickColumn = (attr, nameOf = (row) => row.name || row.computer) => ({
    w: 18,
    head: tickBox(`${dataName(attr)}-all`, 'Select all'),
    cell: (row) => tickBox(`${dataName(attr)}="${esc(row.id)}"`, `Select ${nameOf(row)}`),
  });

  grid.ticks = (table, attr, picked) => {
    const boxes = tickBoxes(table, attr);
    boxes.forEach((b) => {
      b.checked = picked.has(b.dataset[attr]);
      b.closest('.tr')?.classList.toggle('picked', b.checked);
    });
    const all = tickBoxes(table, `${attr}All`)[0];
    if (!all) return;
    const on = boxes.filter((b) => b.checked).length;
    all.checked = !!boxes.length && on === boxes.length;
    all.indeterminate = on > 0 && on < boxes.length;
  };
  // the Actions button over a list, with how many are ticked
  grid.actions = (button, number, tip) => {
    const counter = button.querySelector('.cnt');
    button.disabled = !number;
    button.dataset.tip = number ? '' : tip;
    counter.hidden = !number;
    counter.textContent = number.toLocaleString();
  };
  // tick(): a click on a row's box toggles it; with Shift, every row from the last one clicked to this one; the heading box ticks or clears all drawn rows. Returns null if the click wasn't on a tick, false for the label's own click (the box's follows), true if the selection changed.
  const lastTick = new WeakMap(); // a list → the row last clicked in it
  grid.tick = (e, table, attr, picked) => {
    const box = e.target.closest('.tk')?.querySelector('input');
    if (!box) return null;
    if (e.target !== box) return false;
    const boxes = tickBoxes(table, attr);
    const set = (b) => (box.checked ? picked.add(b.dataset[attr]) : picked.delete(b.dataset[attr]));
    if (box.dataset[`${attr}All`] !== undefined) boxes.forEach(set);
    else {
      const i = boxes.indexOf(box);
      const last = lastTick.get(table) ?? null;
      boxes.slice(e.shiftKey && last !== null ? Math.min(last, i) : i, (e.shiftKey && last !== null ? Math.max(last, i) : i) + 1).forEach(set);
      lastTick.set(table, i);
    }
    return true;
  };

  R.grid = grid;
})();
