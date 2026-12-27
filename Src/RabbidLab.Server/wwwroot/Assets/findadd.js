// Find and add: a box that drops down what matches as you type, to add things one at a time (a software group's packages). Click a match or press Enter and it is added, and the box
// is empty and ready for the next. R.findadd.box(attr, hold) is the box; R.findadd.on(root, selector, o) makes the boxes under root work, with o: { items() → [{ id, icon, name, sub,
// also (more to match, such as the publisher), off (why it can't be added, such as In the group) }], pick(item), none(q) }. One list is open at a time.
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;
  const SHOW = 8; // matches listed before "more"

  const drop = document.createElement('div');
  drop.className = 'fadd-drop';
  drop.id = 'fadd-drop';
  drop.setAttribute('role', 'listbox');
  drop.setAttribute('popover', 'manual');
  document.body.append(drop);
  let now = null; // what's open: { input, o, hits, hi }

  // A name that starts with what was typed comes first, then one with a word that starts with it, then one that has it anywhere. What else it matches on counts less.
  const rank = (text, q) => {
    const t = String(text || '').toLowerCase();
    return t.startsWith(q) ? 0 : t.split(/[\s.+_-]+/).some((w) => w.startsWith(q)) ? 1 : t.includes(q) ? 2 : 9;
  };
  const matches = (o, typed) => {
    const q = typed.trim().toLowerCase();
    return o.items().map((x) => ({ x, r: Math.min(rank(x.name, q), rank(x.also, q) + 3) })).filter((m) => m.r < 9)
      .sort((a, b) => a.r - b.r || a.x.name.localeCompare(b.x.name)).map((m) => m.x);
  };
  const shut = () => {
    if (now) now.input.setAttribute('aria-expanded', 'false');
    now?.input.closest('.fadd')?.classList.remove('open');
    now = null;
    if (drop.matches(':popover-open')) drop.hidePopover();
  };
  const place = () => {
    if (!now) return;
    const r = now.input.closest('.fadd').getBoundingClientRect();
    drop.style.top = `${r.bottom - 1}px`;
    drop.style.left = `${r.left}px`;
    drop.style.width = `${Math.max(r.width, 420)}px`;
  };
  const mark = () => drop.querySelectorAll('[data-fadd]').forEach((b) => b.classList.toggle('hi', Number(b.dataset.fadd) === now?.hi));
  const show = (input, o) => {
    const typed = input.value;
    if (!typed.trim()) { shut(); return; }
    const all = matches(o, typed);
    const hits = all.slice(0, SHOW);
    now = { input, o, hits, hi: hits.findIndex((x) => !x.off) };
    drop.innerHTML = (hits.length ? hits.map((x, i) => `<button type="button" class="fadd-hit" role="option" data-fadd="${i}"${x.off ? ' disabled' : ''}>${svg(x.icon)}<b>${esc(x.name)}</b>`
      + `<span>${esc(x.off || x.sub || '')}</span></button>`).join('') : `<p class="fadd-note">${esc(o.none(typed.trim()))}</p>`)
      + (all.length > SHOW ? `<p class="fadd-note">${all.length - SHOW} more. Keep typing to narrow the list.</p>` : '');
    mark();
    const host = input.closest('dialog') || document.body; // over a window, only what is in it can be clicked
    if (drop.parentNode !== host) host.append(drop);
    input.setAttribute('aria-expanded', 'true');
    input.closest('.fadd').classList.add('open');
    place();
    if (!drop.matches(':popover-open')) drop.showPopover();
  };
  const step = (d) => {
    const n = now.hits.length;
    for (let i = 1; i <= n; i += 1) {
      const j = (now.hi + d * i + n * n) % n;
      if (!now.hits[j].off) { now.hi = j; break; }
    }
    mark();
  };
  const choose = (x) => {
    if (!now || !x || x.off) return;
    const { input, o } = now;
    const root = input.closest('[data-fadd-root]');
    const sel = input.dataset.faddSel;
    shut();
    o.pick(x);
    // The page may have drawn the box again: the one there now is emptied and keeps the focus.
    const box = root?.querySelector(sel) || input;
    box.value = '';
    box.focus();
  };
  drop.addEventListener('pointerdown', (e) => e.preventDefault()); // the box keeps the focus
  drop.addEventListener('click', (e) => { const b = e.target.closest('[data-fadd]'); if (b && !b.disabled) choose(now?.hits[Number(b.dataset.fadd)]); });
  drop.addEventListener('pointermove', (e) => {
    const b = e.target.closest('[data-fadd]');
    if (b && !b.disabled && now && Number(b.dataset.fadd) !== now.hi) { now.hi = Number(b.dataset.fadd); mark(); }
  });
  addEventListener('resize', place);
  addEventListener('scroll', place, true);

  const box = (attr, hold) => `<label class="fadd">${svg('search')}<input ${attr} placeholder="${esc(hold)}" autocomplete="off" spellcheck="false" role="combobox" aria-autocomplete="list"`
    + ` aria-controls="fadd-drop" aria-expanded="false" aria-label="${esc(hold)}"></label>`;
  const on = (root, sel, o) => {
    root.dataset.faddRoot = '';
    const of = (e) => (e.target.matches?.(sel) ? e.target : null);
    root.addEventListener('input', (e) => { const i = of(e); if (i) { i.dataset.faddSel = sel; show(i, o); } });
    root.addEventListener('focusin', (e) => { const i = of(e); if (i?.value.trim()) { i.dataset.faddSel = sel; show(i, o); } });
    root.addEventListener('focusout', (e) => { if (of(e) && now?.input === e.target) shut(); });
    root.addEventListener('keydown', (e) => {
      if (!of(e) || !now || now.input !== e.target) return;
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); step(e.key === 'ArrowDown' ? 1 : -1); }
      else if (e.key === 'Enter') { e.preventDefault(); choose(now.hits[now.hi]); }
      else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); shut(); }
    });
  };

  R.findadd = { box, on, shut };
})();
