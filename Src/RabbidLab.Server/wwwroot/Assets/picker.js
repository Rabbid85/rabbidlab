// Pickers and small menus, for every list: the one place a pop-up list comes from. R.picker.open shows things to tick,
// with a find box and Clear all, and on each row a star (keeps it on top) or a number (how many rows have it).
// R.picker.menu shows a plain menu, R.picker.range a span of time to pick or type, and R.picker.choose a drop-down's own
// list. There's one box; it opens under the button that asked and closes on a click elsewhere.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, saved: read, save: keep } = R;

  const box = document.createElement('div');
  box.className = 'gear-menu xpick';
  box.setAttribute('popover', 'auto');
  document.body.append(box);
  let now = null; // what's open: { key, click(e), change(e), input(e), keydown(e), shut() }
  let shut = { key: '', at: 0 }; // what closed last, so the click on its own button doesn't open it again
  box.addEventListener('beforetoggle', (e) => {
    if (e.newState !== 'closed') return;
    shut = { key: now?.key || '', at: performance.now() };
    now?.shut?.();
    now = null;
  });
  ['click', 'change', 'input', 'keydown'].forEach((ev) => box.addEventListener(ev, (e) => now?.[ev]?.(e)));

  // Under the button, kept inside the window; above it when there's no room below. wide: at least as wide as the button.
  const place = (anchor, right, wide) => {
    // A window that is open over the page takes clicks only on what is inside it, so the box goes into the button's window.
    const home = anchor.closest('dialog') || document.body;
    if (box.parentNode !== home) home.append(box);
    const r = anchor.getBoundingClientRect();
    box.style.setProperty('min-width', wide ? `${r.width}px` : '');
    box.style.setProperty('left', '0px');
    box.style.setProperty('top', '0px');
    box.showPopover();
    const w = box.offsetWidth;
    const h = box.offsetHeight;
    const y = r.bottom + 6 + h > innerHeight - 8 && r.top - h - 6 > 8 ? r.top - h - 6 : r.bottom + 6;
    box.style.setProperty('left', `${Math.max(8, Math.min(right ? r.right - w : r.left, innerWidth - w - 8))}px`);
    box.style.setProperty('top', `${y}px`);
  };
  // False when this is the click that just closed it.
  const start = (key) => {
    if (box.matches(':popover-open')) {
      const same = now?.key === key;
      box.hidePopover();
      if (same) return false;
    } else if (shut.key === key && performance.now() - shut.at < 350) return false;
    return true;
  };

  // o: { key, items: [{ key, label, n }], picked (a Set, changed in place), change(picked), stars (true), starKey,
  //      clear (true), foot: [{ label, icon, run }], right }. An item with n shows the number where its star would be.
  const open = (anchor, o) => {
    if (!start(o.key)) return;
    const starKey = `rabbidlab.pick.star.${o.starKey || o.key}`;
    const fav = new Set(read(starKey) || []);
    const stars = o.stars !== false;
    box.className = 'gear-menu xpick xpick-list';
    box.innerHTML = `<label class="xpick-find">${svg('search')}<input type="search" placeholder="Search" aria-label="Search" autocomplete="off" spellcheck="false"></label>`
      + `${o.clear === false ? '' : '<button type="button" class="xpick-clear">Clear all</button>'}<div class="xpick-rows"></div>`
      + (o.foot?.length ? `<div class="am-links">${o.foot.map((f, i) => `<button type="button" class="am-link" data-pick-foot="${i}">${f.icon ? svg(f.icon) : ''}<span>${esc(f.label)}</span></button>`).join('')}</div>` : '');
    const find = box.querySelector('input');
    const rows = box.querySelector('.xpick-rows');
    const draw = () => {
      const q = find.value.trim().toLowerCase();
      const shown = o.items.filter((it) => it.label.toLowerCase().includes(q)).sort((a, b) => fav.has(b.key) - fav.has(a.key));
      rows.innerHTML = shown.length ? shown.map((it) => `<label class="xpick-row"><input type="checkbox" data-pick="${esc(it.key)}"${o.picked.has(it.key) ? ' checked' : ''}><span class="ell">${esc(it.label)}</span>`
        + (it.n != null ? `<small class="xpick-n${it.n ? '' : ' zero'}">${it.n.toLocaleString()}</small>`
          : stars ? `<button type="button" class="xpick-star${fav.has(it.key) ? ' on' : ''}" data-pick-star="${esc(it.key)}" aria-label="Pin to top">★</button>` : '')
        + '</label>').join('') : '<p class="xpick-none">No matches.</p>';
    };
    now = {
      key: o.key,
      input: (e) => { if (e.target === find) draw(); },
      change: (e) => {
        const k = e.target.dataset.pick;
        if (k === undefined) return;
        if (e.target.checked) o.picked.add(k);
        else o.picked.delete(k);
        o.change(o.picked);
      },
      click: (e) => {
        const star = e.target.closest('[data-pick-star]');
        if (star) {
          e.preventDefault();
          const k = star.dataset.pickStar;
          if (fav.has(k)) fav.delete(k);
          else fav.add(k);
          keep(starKey, [...fav]);
          draw();
        } else if (e.target.closest('.xpick-clear')) {
          o.picked.clear();
          o.change(o.picked);
          draw();
        } else if (e.target.closest('[data-pick-foot]')) {
          const f = o.foot[Number(e.target.closest('[data-pick-foot]').dataset.pickFoot)];
          box.hidePopover();
          f.run();
        }
      },
    };
    draw();
    place(anchor, o.right);
    find.focus();
  };

  // items: { label, icon, tip, on, off, danger, run, edit, remove } (edit puts a pencil beside it, remove a ×),
  // { head }, or '-' for a line.
  const menu = (anchor, items, o = {}) => {
    if (!start(o.key)) return;
    const list = items.filter(Boolean);
    const groups = [[]];
    list.forEach((it, i) => (it === '-' ? groups.push([]) : groups[groups.length - 1].push([it, i])));
    box.className = 'gear-menu xpick xpick-menu';
    box.innerHTML = groups.filter((g) => g.length).map((g) => `<div class="am-links">${g.map(([it, i]) => (it.head ? `<p class="cmd-head">${esc(it.head)}</p>`
      : `<div class="xpick-item"><button type="button" class="am-link${it.on ? ' on' : ''}${it.danger ? ' out' : ''}" data-pick-item="${i}"${it.off ? ' disabled' : ''}${it.tip ? ` data-tip="${esc(it.tip)}"` : ''}>${it.icon ? svg(it.icon) : ''}<span class="ell">${esc(it.label)}</span></button>`
        + `${it.edit ? `<button type="button" class="at-more xpick-x" data-pick-edit="${i}" data-tip="Rename" aria-label="Rename ${esc(it.label)}">${svg('edit')}</button>` : ''}`
        + `${it.remove ? `<button type="button" class="at-more xpick-x" data-pick-remove="${i}" data-tip="Remove" aria-label="Remove ${esc(it.label)}">${svg('x')}</button>` : ''}</div>`)).join('')}</div>`).join('');
    now = {
      key: o.key,
      click: (e) => {
        const b = e.target.closest('[data-pick-remove], [data-pick-edit], [data-pick-item]');
        if (!b) return;
        const it = list[Number(b.dataset.pickRemove ?? b.dataset.pickEdit ?? b.dataset.pickItem)];
        box.hidePopover();
        if (b.dataset.pickRemove !== undefined) it.remove();
        else if (b.dataset.pickEdit !== undefined) it.edit();
        else it.run?.();
      },
    };
    place(anchor, o.right);
  };

  // A span of time, for a Date filter ("should be a filter I can type or pick. not 12 buttons."): ready-made ones to pick,
  // a number of days to type, or two dates. o: { key, now (the label that is set), most (how many days back there is),
  // pick({ label, since, until }) } where since is the first moment and until the last, or null for up to now.
  const midnight = (back = 0) => { const d = new Date(); d.setHours(0, 0, 0, 0); d.setDate(d.getDate() - back); return d; };
  const days = (n) => ({ label: n === 1 ? 'Today' : `Last ${n} days`, since: midnight(n - 1), until: null });
  const range = (anchor, o) => {
    if (!start(o.key)) return;
    const most = o.most || 365;
    const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    const local = (text) => { const [y, m, d] = text.split('-').map(Number); return y && m && d ? new Date(y, m - 1, d) : null; };
    const short = (d) => d.toLocaleDateString([], { month: 'short', day: 'numeric' });
    const ready = [days(1), { label: 'Yesterday', since: midnight(1), until: midnight() }, ...[7, 30, most].filter((n, i, all) => n <= most && all.indexOf(n) === i).map(days)];
    const typed = /^Last (\d+) days$/.exec(o.now || '')?.[1];
    box.className = 'gear-menu xpick xpick-range';
    box.innerHTML = `<div class="am-links">${ready.map((r, i) => `<button type="button" class="am-link${r.label === o.now ? ' on' : ''}" data-range="${i}"><span class="ell">${r.label}</span></button>`).join('')}</div>`
      + `<div class="xpick-typed"><label>Last<input type="number" min="1" max="${most}" value="${typed || 10}" data-range-days aria-label="Number of days">days</label><button type="button" class="small" data-range-go="days">Apply</button></div>`
      + `<div class="xpick-typed"><label>From<input type="date" min="${iso(midnight(most))}" max="${iso(midnight())}" value="${iso(midnight(6))}" data-range-from aria-label="From"></label>`
      + `<label>to<input type="date" min="${iso(midnight(most))}" max="${iso(midnight())}" value="${iso(midnight())}" data-range-to aria-label="To"></label><button type="button" class="small" data-range-go="dates">Apply</button></div>`;
    const done = (r) => { box.hidePopover(); o.pick(r); };
    const go = (which) => {
      if (which === 'days') {
        const n = Math.round(Number(box.querySelector('[data-range-days]').value));
        if (n >= 1) done(days(Math.min(most, n)));
        return;
      }
      const [from, to] = [local(box.querySelector('[data-range-from]').value), local(box.querySelector('[data-range-to]').value)].sort((a, b) => a - b);
      if (!from || !to) return;
      const end = new Date(to);
      end.setDate(end.getDate() + 1);
      done({ label: from.getTime() === to.getTime() ? short(from) : `${short(from)} to ${short(to)}`, since: from, until: end });
    };
    now = {
      key: o.key,
      click: (e) => {
        const r = e.target.closest('[data-range]');
        if (r) done(ready[Number(r.dataset.range)]);
        else if (e.target.closest('[data-range-go]')) go(e.target.closest('[data-range-go]').dataset.rangeGo);
      },
      keydown: (e) => { if (e.key === 'Enter' && e.target.matches('input')) { e.preventDefault(); go(e.target.matches('[data-range-days]') ? 'days' : 'dates'); } },
    };
    place(anchor, o.right);
  };

  // A drop-down's own list, under its box and as wide: one line for each thing, the one chosen filled with its check at
  // the right end. What makes a new one is the first line, over a rule. A line that is ticked keeps the list open.
  // o: { key, items() giving [{ key, label, on, tick, off, tip } | { head } | { key, add: label }], pick(key) }.
  const choose = (anchor, o) => {
    if (!start(o.key)) return;
    const line = (it) => (it.head ? `<p class="xch-head">${esc(it.head)}</p>`
      : it.add ? `<button type="button" class="xch xch-add" data-choose="${esc(it.key)}">${svg('plus')}<span>${esc(it.add)}</span></button>`
        : `<button type="button" class="xch" ${it.tick ? `role="menuitemcheckbox" aria-checked="${!!it.on}" data-tick` : `role="option" aria-selected="${!!it.on}"`} data-choose="${esc(it.key)}"`
          + `${it.off ? ' disabled' : ''}${it.tip ? ` data-tip="${esc(it.tip)}"` : ''}><span>${esc(it.label)}</span>${svg('check')}</button>`);
    const draw = () => { box.innerHTML = o.items().map(line).join(''); };
    const lines = () => [...box.querySelectorAll('.xch:not(:disabled)')];
    box.className = 'gear-menu xpick xpick-choose';
    now = {
      key: o.key,
      click: (e) => {
        const b = e.target.closest('[data-choose]');
        if (!b || b.disabled) return;
        const k = b.dataset.choose;
        if (!b.hasAttribute('data-tick')) {
          box.hidePopover();
          return o.pick(k);
        }
        o.pick(k);
        draw();
        box.querySelector(`[data-choose="${CSS.escape(k)}"]`)?.focus();
      },
      keydown: (e) => {
        if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
        e.preventDefault();
        const all = lines();
        all[(all.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : all.length - 1)) % all.length]?.focus();
      },
      shut: () => anchor.setAttribute('aria-expanded', 'false'),
    };
    draw();
    place(anchor, false, true);
    anchor.setAttribute('aria-expanded', 'true');
    (box.querySelector('.xch[aria-selected="true"]:not(:disabled)') || lines()[0])?.focus();
  };

  R.picker = { open, menu, range, choose, days, close: () => { if (box.matches(':popover-open')) box.hidePopover(); } };
})();
