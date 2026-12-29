// Pickers and small menus for every list. R.picker.open: items to tick with a find box. R.picker.menu: a plain menu. R.picker.range: a time span. R.picker.choose: a drop-down's list. R.picker.find: one of a list with a line under each name. R.picker.sides: groups at the left, what is in one at the right. One box, opened under the button that asked.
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
  addEventListener('hashchange', () => R.picker.close()); // its button may be on the page that was left
  ['click', 'change', 'input', 'keydown'].forEach((ev) => box.addEventListener(ev, (e) => now?.[ev]?.(e)));

  // Placed under the button, kept inside the window; above it if there is no room below. wide: at least as wide as the button.
  const place = (anchor, right, wide) => {
    // An open modal dialog only takes clicks inside itself, so the box is appended to the button's dialog.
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

  // o: { key, items: [{ key, label, n }], picked (a Set, changed in place), change(picked), stars (true), starKey, clear (true), foot: [{ label, icon, run }], right }. An item with n shows the count where its star would be.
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

  // items: { label, icon, tip, on, off, danger, run, edit, remove } (edit adds a pencil, remove an x), { head }, or '-' for a divider.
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

  // A time span for a Date filter: presets to pick, a number of days to type, or two dates. o: { key, now (the current label), most (how many days back exist), pick({ label, since, until }) }. since is the first moment and until the last, or null for up to now.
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

  // A drop-down's list, under its box and the same width. The "new" entry is first, above a divider. o: { key, items() returning [{ key, label, on, tick, off, tip } | { head } | { key, add: label }], pick(key) }.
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

  // The parts find and sides share: a line with a name, the find box, and the arrow keys. Enter in the find box takes the first line.
  const named = (it) => `<button type="button" class="xfind-row" role="option" aria-selected="${!!it.on}" data-find="${esc(it.key)}"><span><b>${esc(it.name)}</b>${it.sub ? `<small>${esc(it.sub)}</small>` : ''}</span>${it.on ? svg('check') : ''}</button>`;
  const finder = (hint, label = hint) => `<label class="xfind-box">${svg('search')}<input type="search" placeholder="${esc(hint)}" aria-label="${esc(label)}" autocomplete="off" spellcheck="false"></label>`;
  const walk = (e, input, all, first) => {
    if (e.key === 'Enter' && e.target === input) { e.preventDefault(); first?.click(); }
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    all[(all.indexOf(document.activeElement) + (e.key === 'ArrowDown' ? 1 : all.length - (document.activeElement === input ? 0 : 1))) % all.length]?.focus();
  };

  // One to pick from a list with a name and a line under it; a find box once it is long. o: { key, top: [{ key, add: label }], items: [{ key, name, sub, on, of (its heading) }], what (what they are, for the find box), none (when there are no items), pick(key) }.
  const find = (anchor, o) => {
    if (!start(o.key)) return;
    const line = (it) => (it.add ? `<button type="button" class="xfind-row xfind-add" data-find="${esc(it.key)}">${svg('plus')}<b>${esc(it.add)}</b></button>` : named(it));
    box.className = 'gear-menu xpick xpick-find-one';
    box.innerHTML = `${o.top?.length ? `<div class="xfind-top">${o.top.map(line).join('')}</div>` : ''}${o.items.length > 8 ? finder('Search', `Search ${o.what}`) : ''}<div class="xfind-rows" role="listbox"></div>`;
    const input = box.querySelector('input');
    const draw = () => {
      const q = (input?.value || '').trim().toLowerCase();
      const got = o.items.filter((it) => `${it.name} ${it.sub || ''}`.toLowerCase().includes(q));
      box.querySelector('.xfind-rows').innerHTML = got.map((it, i) => (it.of && it.of !== got[i - 1]?.of ? `<p class="xfind-of">${esc(it.of)}</p>` : '') + line(it)).join('') || `<p class="xpick-none">${esc(o.items.length || !o.none ? `No ${o.what} match.` : o.none)}</p>`;
    };
    now = {
      key: o.key,
      input: draw,
      click: (e) => { const b = e.target.closest('[data-find]'); if (b) { box.hidePopover(); o.pick(b.dataset.find); } },
      keydown: (e) => walk(e, input, [...box.querySelectorAll('.xfind-row')], box.querySelector('.xfind-rows .xfind-row')),
      shut: () => anchor.setAttribute('aria-expanded', 'false'),
    };
    draw();
    place(anchor, true);
    anchor.setAttribute('aria-expanded', 'true');
    (input || box.querySelector('[aria-selected="true"]') || box.querySelector('.xfind-row'))?.focus();
    box.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
  };

  // Groups at the left, each with how many are in it; the one chosen shows its items at the right, with the group itself first. The find box looks through every group.
  // o: { key, hint (in the find box), groups: [{ key, name, on }], itself (the line under a group's own name), items: [{ key, name, sub, found (the line under it when searching), also (searched too), in: [group keys], on }], none (nothing in a group), pick(key) }.
  const sides = (anchor, o) => {
    if (!start(o.key)) return;
    let at = o.groups.find((g) => g.on) || o.groups.find((g) => o.items.some((it) => it.on && it.in.includes(g.key))) || o.groups[0];
    box.className = 'gear-menu xpick xpick-sides';
    box.innerHTML = `${finder(o.hint)}<div class="xsides"><div class="xsides-groups">${o.groups.map((g, i) => `<button type="button" class="xfind-row" data-side="${i}"><b>${esc(g.name)}</b><small>${o.items.filter((it) => it.in.includes(g.key)).length.toLocaleString()}</small>${svg('right')}</button>`).join('')}</div><div class="xsides-items" role="listbox"></div></div>`;
    const input = box.querySelector('input');
    const draw = () => {
      const q = input.value.trim().toLowerCase();
      const got = o.items.filter((it) => (q ? `${it.name}\n${it.also || ''}`.toLowerCase().includes(q) : it.in.includes(at.key)));
      box.querySelectorAll('[data-side]').forEach((b, i) => b.setAttribute('aria-pressed', !q && o.groups[i] === at));
      box.querySelector('.xsides-items').innerHTML = `${q ? '' : `<div class="xfind-top">${named({ ...at, sub: o.itself })}</div>`}<div class="xfind-rows">${got.map((it) => named(q ? { ...it, sub: it.found } : it)).join('') || `<p class="xpick-none">${q ? 'No matches.' : esc(o.none)}</p>`}</div>`;
    };
    now = {
      key: o.key,
      input: draw,
      click: (e) => {
        const side = e.target.closest('[data-side]');
        const b = e.target.closest('[data-find]');
        if (side) {
          at = o.groups[side.dataset.side];
          input.value = '';
          draw();
        } else if (b) { box.hidePopover(); o.pick(b.dataset.find); }
      },
      keydown: (e) => walk(e, input, [...box.querySelectorAll('.xsides-items .xfind-row')], box.querySelector('.xsides-items .xfind-row')),
      shut: () => anchor.setAttribute('aria-expanded', 'false'),
    };
    draw();
    // As tall as the room under the button, or over it, allows.
    const r = anchor.getBoundingClientRect();
    box.querySelector('.xsides').style.setProperty('--room', `${Math.max(innerHeight - r.bottom, r.top) - 70}px`);
    place(anchor, true);
    anchor.setAttribute('aria-expanded', 'true');
    input.focus();
    box.querySelectorAll('[aria-pressed="true"], [aria-selected="true"]').forEach((b) => b.scrollIntoView({ block: 'nearest' }));
  };

  R.picker = { open, menu, range, choose, find, sides, days, close: () => { if (box.matches(':popover-open')) box.hidePopover(); } };
})();
