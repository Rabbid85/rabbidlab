// A page made of parts in three columns that each person arranges: Edit dashboard, a shelf with what isn't on the page, dragging, and Save. home.js uses it for Overview.
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;
  const COLS = ['left', 'mid', 'right'];
  const GROUPS = ['Overview', 'Lab', 'Devices', 'Directory', 'Microsoft cloud', 'Apps', 'Alerts', 'Automation', 'Help', 'Settings']; // as in the sidebar
  const PLAY = 240; // ms a part takes to slide to its new place
  const calm = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
  const main = () => document.querySelector('.main');

  // --- Dragging: a line shows where the part lands, and nothing moves until it is let go ---
  // o: { cols(), items(col), shelf (an element), idOf(el), face(id), drop(id, col, before) }
  const dragger = (o) => {
    let d = null; // { el, id, ghost, mark, x, y, to } while a part is held
    const float = (cls, html = '') => {
      const el = document.createElement('div');
      el.className = cls;
      el.popover = 'manual';
      el.innerHTML = html;
      document.body.append(el);
      el.showPopover();
      return el;
    };
    const past = (v, a, z) => Math.max(a - v, v - z, 0);
    // The column nearest the pointer, and the part it would go before (none: at the end). The shelf lies over the columns, so it comes first.
    const target = (x, y) => {
      const s = o.shelf.getBoundingClientRect();
      if (y < s.bottom) return { col: o.shelf, flat: true };
      const near = o.cols().map((col) => { const r = col.getBoundingClientRect(); return { col, far: past(x, r.left, r.right) + past(y, r.top, r.bottom) }; }).sort((a, b) => a.far - b.far)[0];
      const all = o.items(near.col);
      const i = all.findIndex((el) => { const r = el.getBoundingClientRect(); return y < r.top + r.height / 2; });
      const before = i < 0 ? null : all[i];
      const prev = before ? all[i - 1] : all.at(-1);
      return { col: near.col, before, prev, flat: all.includes(d.el) && (before === d.el || prev === d.el) };
    };
    const over = (x, y) => {
      Object.assign(d, { x, y });
      d.ghost.style.translate = `${x + 14}px ${y + 10}px`;
      const t = d.to = target(x, y);
      o.shelf.classList.toggle('over', t.col === o.shelf);
      d.mark.hidden = t.flat;
      if (t.flat) return;
      const r = t.col.getBoundingClientRect();
      const [up, down] = [t.prev?.getBoundingClientRect(), t.before?.getBoundingClientRect()];
      const y0 = up && down ? (up.bottom + down.top) / 2 : up ? up.bottom + 13 : down ? down.top - 13 : r.top + 8;
      Object.assign(d.mark.style, { left: `${r.left - 6}px`, top: `${y0 - 2}px`, width: `${r.width + 12}px` });
    };
    // Held near the top or the foot of the page, it scrolls.
    const roll = () => {
      if (!d) return;
      const [box, top] = [main(), o.shelf.getBoundingClientRect().bottom];
      const by = d.y > innerHeight - 70 ? 12 : d.y > top && d.y < top + 50 ? -12 : 0;
      if (by) { box.scrollTop += by; over(d.x, d.y); }
      requestAnimationFrame(roll);
    };
    const lift = (el, x, y) => {
      d = { el, id: o.idOf(el), mark: float('bd-mark'), ghost: float('bd-ghost', o.face(o.idOf(el))) };
      el.classList.add('bd-lift');
      document.documentElement.classList.add('bd-moving');
      over(x, y);
      requestAnimationFrame(roll);
    };
    const end = (drop) => {
      const { el, id, to, mark, ghost } = d;
      d = null;
      mark.remove();
      ghost.remove();
      el.classList.remove('bd-lift');
      document.documentElement.classList.remove('bd-moving');
      o.shelf.classList.remove('over');
      if (drop && (to.col === o.shelf || !to.flat)) o.drop(id, to.col, to.before);
    };
    return (e, el) => {
      if (e.button || d) return;
      const [x, y] = [e.clientX, e.clientY];
      const off = new AbortController();
      const on = (type, run) => addEventListener(type, run, { capture: true, signal: off.signal });
      const stop = (ev) => {
        off.abort();
        if (!d) return;
        // Letting go is not a click on what is under it.
        const no = (c) => { c.stopPropagation(); c.preventDefault(); };
        addEventListener('click', no, { capture: true, once: true });
        setTimeout(() => removeEventListener('click', no, true), 0);
        end(ev.type === 'pointerup');
      };
      on('pointermove', (ev) => {
        if (!d && Math.hypot(ev.clientX - x, ev.clientY - y) > 5) lift(el, ev.clientX, ev.clientY);
        if (!d) return;
        ev.preventDefault();
        over(ev.clientX, ev.clientY);
      });
      on('pointerup', stop);
      on('pointercancel', stop);
      on('keydown', (ev) => {
        if (ev.key !== 'Escape' || !d) return;
        ev.preventDefault();
        ev.stopPropagation();
        end(false);
      });
    };
  };

  // o: { el (the page's body), top (its heading), edit, acts, shelf (their elements), parts: { id: { group (in the shelf), page, title, icon, about, can(), peek() (what it has now: [[tone, name, what it says]], a sentence, or undefined while it is read) } }, looked(id) when the shelf shows a part's peek, start() (the layout nobody changed), html(id), changed() after parts moved, editing(on), cancelled(), save(layout) which also says so }
  R.board = (o) => {
    let saved = {}; // as the server has it, with what this person's roles don't show
    let was = null; // the layout when editing started
    const b = {};
    const col = (c) => o.el.querySelector(`[data-bd-col="${c}"]`);
    const part = (id) => o.el.querySelector(`[data-bd-part="${id}"]`);
    const items = (c) => [...c.querySelectorAll(':scope > [data-bd-part]')];
    const ids = () => Object.keys(o.parts).filter((id) => o.parts[id].can());
    const layout = () => Object.fromEntries([...COLS, 'off'].map((c) => [c, items(col(c)).map((p) => p.dataset.bdPart)]));
    const face = (id) => `${svg(o.parts[id].icon)}<b>${esc(o.parts[id].title)}</b>`;
    b.on = () => !!was;
    // Where a part is: left, mid or right, or '' while it isn't on the page.
    b.at = (id) => { const c = part(id)?.parentElement.dataset.bdCol; return c && c !== 'off' ? c : ''; };
    b.drawn = () => !!col('mid');

    const settle = () => {
      const lay = col('mid').parentElement;
      for (const c of COLS) lay.classList.toggle(`no-${c}`, !was && !items(col(c)).length);
      if (was) drawShelf();
      o.changed();
    };

    // --- The shelf: every part that is not on the page, under its group, and beside them what the one pointed at has now ---
    const find = o.shelf.querySelector('input');
    const [names, look] = ['.bd-cols', '.bd-look'].map((x) => o.shelf.querySelector(x));
    let looked = '';
    b.looking = () => (was ? looked : '');
    b.look = () => {
      look.hidden = !looked;
      if (!looked) return;
      const { title, about, peek } = o.parts[looked];
      const [h, p, rows] = look.children;
      [h.textContent, p.textContent] = [title, `${about}.`];
      const got = peek();
      if (got === undefined || got === null) { R.skeleton(rows, 'rows', 3); return; }
      rows.removeAttribute('aria-busy');
      rows.innerHTML = typeof got === 'string' ? `<p>${esc(got)}</p>` : got.map(([tone, name, says]) => `<span><b>${esc(name)}</b><em class="${tone || ''}">${esc(says)}</em></span>`).join('');
    };
    const lookAt = (id) => {
      looked = id;
      names.querySelectorAll('[data-bd-add]').forEach((x) => x.classList.toggle('at', x.dataset.bdAdd === id));
      b.look();
      if (id) o.looked(id);
    };
    const drawShelf = () => {
      const q = find.value.trim().toLowerCase();
      const off = layout().off;
      const hits = off.filter((id) => { const p = o.parts[id]; return `${p.title} ${p.about} ${p.page || ''} ${p.group}`.toLowerCase().includes(q); });
      const title = (id) => o.parts[id].title;
      const groups = GROUPS.map((g) => [g, hits.filter((id) => o.parts[id].group === g).sort((x, y) => title(x).localeCompare(title(y)))]).filter(([, xs]) => xs.length);
      names.innerHTML = groups.map(([g, xs]) => `<div><h3>${g}</h3>${xs.map((id) => `<button type="button" data-bd-add="${id}">${face(id)}</button>`).join('')}</div>`).join('') || `<p>${off.length ? 'No matches.' : 'Everything is on your dashboard.'}</p>`;
      lookAt(hits.includes(looked) ? looked : groups[0]?.[1][0] || '');
    };
    find.addEventListener('input', drawShelf);
    for (const type of ['pointerover', 'focusin']) names.addEventListener(type, (e) => { const id = e.target.closest('[data-bd-add]')?.dataset.bdAdd; if (id && id !== looked) lookAt(id); });
    // Everything slides from where it stood to where it stands now.
    const change = (how) => {
      const all = () => [...o.el.querySelectorAll('.bd-lay [data-bd-part]')];
      const seen = new Map(all().map((p) => [p, p.getBoundingClientRect()]));
      how();
      settle();
      if (calm()) return;
      for (const p of all()) {
        const [a, z] = [seen.get(p), p.getBoundingClientRect()];
        if (!a) p.animate([{ opacity: 0, scale: 0.98 }, { opacity: 1, scale: 1 }], { duration: PLAY, easing: 'ease-out' });
        else if (Math.abs(a.left - z.left) + Math.abs(a.top - z.top) > 1) p.animate([{ translate: `${a.left - z.left}px ${a.top - z.top}px` }, { translate: '0 0' }], { duration: PLAY, easing: 'cubic-bezier(.2,.7,.2,1)' });
      }
    };
    const put = (id, c, before = null) => {
      const last = items(c).filter((p) => p !== part(id)).at(-1);
      if (before) before.before(part(id));
      else if (last) last.after(part(id));
      else c.prepend(part(id));
    };
    const arrange = (lay) => {
      const on = COLS.flatMap((c) => lay[c]);
      for (const c of COLS) lay[c].filter((id) => part(id)).forEach((id) => put(id, col(c)));
      ids().filter((id) => !on.includes(id)).forEach((id) => put(id, col('off')));
    };
    // The page's parts, made once; what isn't on it waits out of sight.
    b.build = (lay) => {
      saved = lay || o.start();
      o.el.innerHTML = `<div class="bd-lay">${COLS.map((c) => `<div class="bd-${c}" data-bd-col="${c}"></div>`).join('')}</div>`
        + `<div data-bd-col="off" hidden>${ids().map((id) => `<div class="bd-part" data-bd-part="${id}">${o.html(id)}</div>`).join('')}</div>`;
      arrange(saved);
    };
    b.settle = settle;
    // Another dashboard on the same page.
    b.show = (lay) => change(() => { saved = lay || o.start(); arrange(saved); });
    b.layout = () => saved;
    b.is = (lay) => JSON.stringify(COLS.map((c) => saved[c])) === JSON.stringify(COLS.map((c) => (lay || o.start())[c]));

    const editing = (on, back = null) => change(() => {
      was = on ? layout() : null;
      if (back) arrange(back);
      o.el.classList.toggle('bd-on', on);
      o.top.classList.toggle('bd-top', on);
      o.acts.hidden = !on;
      o.shelf.hidden = !on;
      find.value = '';
      o.el.querySelectorAll('.bd-x, .bd-foot').forEach((x) => x.remove());
      if (on) for (const c of COLS) col(c).insertAdjacentHTML('beforeend', '<p class="bd-foot">Nothing here. Drag something in.</p>');
      o.el.querySelectorAll('[data-bd-part]').forEach((p) => {
        // Only the part itself can be reached with the keyboard while editing, not what is in it.
        p.firstElementChild.inert = on;
        if (!on) {
          p.removeAttribute('tabindex');
          p.removeAttribute('aria-label');
          return;
        }
        const { title } = o.parts[p.dataset.bdPart];
        p.insertAdjacentHTML('beforeend', `<button type="button" class="bd-x" data-bd-off="${p.dataset.bdPart}" data-tip="Take off" aria-label="Take ${esc(title)} off">${svg('x')}</button>`);
        p.tabIndex = 0;
        p.setAttribute('aria-label', `${title}. The arrow keys move it, Delete takes it off.`);
      });
      o.editing(on);
    });
    b.edit = () => { R.panel.close(); editing(true); main().scrollTo({ top: 0 }); };
    b.cancel = () => { editing(false, was); o.cancelled(); };
    // What the page holds now, with what this person's roles don't show left where it was.
    const whole = () => {
      const now = layout();
      return Object.fromEntries(COLS.map((c) => {
        const xs = [...now[c]];
        saved[c].forEach((id, i) => { if (!part(id)) xs.splice(Math.min(i, xs.length), 0, id); });
        return [c, xs];
      }));
    };
    const save = async () => {
      const button = o.acts.querySelector('[data-bd-save]');
      R.doing(button, 'Saving');
      try {
        const lay = whole();
        await o.save(lay);
        saved = lay;
        editing(false);
      } catch (e) {
        R.toast('The dashboard was not saved.', e.message, { tone: 'warn' });
      } finally {
        R.doing(button);
      }
    };

    o.edit.addEventListener('click', b.edit);
    o.acts.addEventListener('click', (e) => {
      if (e.target.closest('[data-bd-save]')) save();
      else if (e.target.closest('[data-bd-cancel]')) b.cancel();
      else if (e.target.closest('[data-bd-reset]')) change(() => arrange(o.start()));
    });
    const press = dragger({ cols: () => COLS.map(col), items, shelf: o.shelf, idOf: (x) => x.dataset.bdPart || x.dataset.bdAdd, face, drop: (id, c, before) => change(() => put(id, c === o.shelf ? col('off') : c, before)) });
    o.el.addEventListener('pointerdown', (e) => { const p = was && !e.target.closest('.bd-x') && e.target.closest('[data-bd-part]'); if (p) press(e, p); });
    o.shelf.addEventListener('pointerdown', (e) => { const x = e.target.closest('[data-bd-add]'); if (x) press(e, x); });
    // A click on the shelf, or Enter, puts it where there is the most room.
    o.shelf.addEventListener('click', (e) => {
      const id = e.target.closest('[data-bd-add]')?.dataset.bdAdd;
      if (!id) return;
      find.value = '';
      const tall = (c) => items(c).reduce((n, p) => n + p.offsetHeight, 0);
      change(() => put(id, COLS.map(col).sort((x, y) => tall(x) - tall(y))[0]));
      part(id).scrollIntoView({ block: 'nearest', behavior: calm() ? 'auto' : 'smooth' });
      part(id).focus({ preventScroll: true });
    });
    o.el.addEventListener('click', (e) => { const x = e.target.closest('[data-bd-off]'); if (x) change(() => put(x.dataset.bdOff, col('off'))); });
    o.el.addEventListener('keydown', (e) => {
      const p = e.target;
      if (!was || !p.matches('[data-bd-part]')) return;
      const c = p.parentElement;
      const [xs, at] = [items(c), COLS.indexOf(c.dataset.bdCol)];
      const i = xs.indexOf(p);
      const to = { ArrowUp: i > 0 && [c, xs[i - 1]], ArrowDown: i < xs.length - 1 && [c, xs[i + 2]], ArrowLeft: at > 0 && [col(COLS[at - 1])], ArrowRight: at < 2 && [col(COLS[at + 1])], Delete: [col('off')] }[e.key];
      if (!to) return;
      e.preventDefault();
      change(() => put(p.dataset.bdPart, ...to));
      if (p.offsetParent) p.focus();
    });
    return b;
  };
})();
