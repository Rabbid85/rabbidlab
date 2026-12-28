// The alerts nobody has acknowledged, the domain checks that failed and the new network devices, each in a list with what to do on each line. Overview shows one in the middle in place of its computers; when those aren't there it opens in a window, and what opens from the window leads back to it.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, panel, count, toast, oops } = R;
  const box = $('wait-dialog');
  const table = $('wait-table');

  // While the window is open: { id (its list), picked (the ticked lines), up (the list it was opened from), top (how far it was scrolled) }
  let st = null;
  const ell = (text, cls = '') => `<span class="ell ${cls}">${esc(text)}</span>`;
  const named = (r) => `<span class="wt-name"><i class="${r.tone}">${svg(r.icon)}</i><b class="ell">${esc(r.name)}</b></span>`;
  const when = (iso) => {
    const d = new Date(iso);
    const back = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(iso).setHours(0, 0, 0, 0)) / 86400000);
    const time = d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
    return back === 0 ? time : back === 1 ? `Yesterday, ${time}` : `${d.toLocaleDateString([], { month: 'short', day: 'numeric' })}, ${time}`;
  };
  const whenCol = { key: 'when', label: 'When', w: 136, on: true, nofilter: true, get: (r) => Date.parse(r.at) || 0, text: (r) => when(r.at), cell: (r) => ell(when(r.at), 'muted') };
  const newDevices = () => (R.networkNow()?.devices || []).filter((d) => d.isNew);

  // --- What to do about an alert, as a link ---
  const link = (attr, label) => `<button type="button" class="wt-do" ${attr}>${esc(label)}</button>`;
  const todo = (r) => {
    if (r.f.approval === 'waiting') return link('data-wt-details', 'Approve or dismiss');
    if (r.f.kind.id === 'net.new' && newDevices().length) return link('data-wt-go="network"', 'See the device');
    const fix = r.pc && r.f.kind.fix ? R.overview.fixOf(r.f.kind.fix, [r.pc]) : null;
    if (fix?.doing) return `<span class="wt-doing">${fix.runs ? '<i class="hm-spin"></i>' : ''}${esc(fix.doing)}</span>`;
    if (fix) return link(`data-wt-fix="${r.f.kind.fix}"`, fix.label.replace('…', ''));
    return link('data-wt-details', 'See details');
  };

  // --- The three lists ---
  const again = async (button, redraw) => {
    R.doing(button, 'Running');
    try {
      const n = (await R.checkDomain()).filter((s) => s.tone === 'bad').length;
      if (n) toast(`${count(n, 'check')} still ${n === 1 ? 'fails' : 'fail'}.`, '', { tone: 'warn' });
      else toast('Every check passes now.');
    } catch (e) {
      oops(e);
    }
    R.doing(button);
    redraw();
  };
  const LISTS = {
    alerts: {
      noun: 'alerts', name: 'Alerts not acknowledged', title: (n) => count(n, 'alert'), sub: 'Nobody has acknowledged them yet.', page: ['Open Alerts', () => R.alerts.seeFired()], ticks: () => true, sort: { key: 'when', dir: -1 },
      rows: () => (R.alerts.waiting() || []).map((f) => {
        const pc = R.overview.computerOf(f);
        return { id: f.id, f, pc, at: f.at, name: f.kind.name, icon: f.kind.icon, tone: { critical: 'bad', warning: 'warn' }[f.severity] || '',
          where: pc?.computer || f.subjectName || f.subject || /^(.+?) \(/.exec(f.title)?.[1] || f.title, group: pc ? R.groups.name(pc.group) || 'No group' : f.kind.area };
      }),
      cols: [
        { key: 'name', label: 'Alert', w: 216, fixed: true, filter: true, get: (r) => r.name, cell: named },
        { key: 'where', label: 'Where', w: 218, on: true, nofilter: true, get: (r) => r.where, cell: (r) => ell(r.where) },
        { key: 'group', label: 'Group', w: 120, on: true, filter: true, get: (r) => r.group, cell: (r) => ell(r.group) },
        { key: 'what', label: 'What happened', w: 340, nofilter: true, get: (r) => r.f.title, cell: (r) => ell(r.f.title, 'muted') },
        whenCol,
        { key: 'todo', label: 'What to do', w: 146, on: true, nofilter: true, nosort: true, nogroup: true, get: () => '', cell: todo },
      ],
      go: (n) => `Acknowledge ${n || 'all'}`, run: (rows) => R.alerts.ack(rows.map((r) => r.id)),
      details: (r) => R.alerts.openFired(r.id),
    },
    domain: {
      noun: 'checks', name: 'Domain checks failed', title: (n) => `${count(n, 'check')} failed`, sub: 'Settings that leave the domain open to attack.', page: ['Open Domain health', () => { location.hash = '#ad/domain'; }], ticks: () => false, sort: { key: 'name', dir: 1 },
      rows: () => (R.failedChecks() || []).map((s) => ({ id: s.key, s, name: s.name, icon: 'shield', tone: 'bad' })),
      cols: [
        { key: 'name', label: 'Check', w: 250, fixed: true, nofilter: true, get: (r) => r.name, cell: named },
        { key: 'now', label: 'Now', w: 150, on: true, nofilter: true, get: (r) => r.s.now || '', cell: (r) => ell(r.s.now || '-') },
        { key: 'best', label: 'Recommended', w: 170, on: true, nofilter: true, get: (r) => r.s.recommended || '', cell: (r) => ell(r.s.recommended || '-') },
        { key: 'about', label: 'What it means', w: 330, on: true, nofilter: true, get: (r) => r.s.about || '', cell: (r) => ell(r.s.about || '-', 'muted') },
      ],
      go: () => 'Run again', run: (rows, button, redraw) => again(button, redraw), leaves: true,
      details: (r) => R.adOpen('domain', r.id),
    },
    network: {
      noun: 'devices', name: 'New devices on your network', title: (n) => count(n, 'new device'), sub: 'On your network for the first time.', page: ['Open Network', () => { location.hash = '#network'; }], ticks: () => R.networkParts.may(), sort: { key: 'when', dir: -1 },
      rows: () => newDevices().map((d) => ({ id: d.id, d, at: d.first, name: R.networkParts.name(d), icon: R.networkParts.kind(d)[1], tone: 'warn' })),
      cols: [
        { key: 'name', label: 'Device', w: 250, fixed: true, nofilter: true, get: (r) => r.name, cell: named },
        { key: 'ip', label: 'IP address', w: 130, on: true, nofilter: true, get: (r) => r.d.ip, cell: (r) => ell(r.d.ip) },
        { key: 'kind', label: 'Type', w: 150, on: true, filter: true, get: (r) => R.networkParts.kind(r.d)[0], cell: (r) => ell(R.networkParts.kind(r.d)[0]) },
        { key: 'vendor', label: 'Vendor', w: 160, on: true, filter: true, get: (r) => r.d.vendor || 'Unknown', cell: (r) => ell(r.d.vendor || 'Unknown', r.d.vendor ? '' : 'muted') },
        { ...whenCol, label: 'First seen' },
      ],
      go: (n) => (n ? `Mark ${n} as known` : 'Mark all as known'), run: (rows) => R.networkParts.known(rows.map((r) => r.d)),
      details: (r) => R.networkParts.open(r.d),
    },
  };
  const list = () => LISTS[st.id];

  // --- One of them on the screen, in the window or in the middle of Overview ---
  // o: { table, fbar, tools, rows, go (the button for the ticked lines, or for all), store, id() which list (none: nothing is shown), picked() the ticked lines, cols(cols) its columns there,
  // see(id) another list asked for by a line, details(r), none() nothing is left in it }
  const listIn = (o) => {
    let rows = [];
    let seen = ''; // the lines as they were last drawn
    const now = () => LISTS[o.id()];
    const grid = R.grid({
      el: o.table, store: o.store, key: () => `wait-${o.id()}`, sort: () => now().sort, picked: () => (o.id() ? matching().filter((r) => o.picked().has(r.id)).length : 0),
      lead: () => (now().ticks() ? { w: 18, head: '<label class="tk"><input type="checkbox" data-wt-tick-all aria-label="Select all"></label>',
        cell: (r) => `<label class="tk"><input type="checkbox" data-wt-tick="${esc(r.id)}" aria-label="Select ${esc(r.name)}${r.where ? `, ${esc(r.where)}` : ''}"></label>` } : null),
      cols: () => (o.cols ? o.cols(now().cols, now().ticks()) : now().cols), row: (r) => ` data-wt-row="${esc(r.id)}" tabindex="0"`,
      empty: () => `No ${now().noun} match.`, redraw: () => fill(),
    });
    const filter = R.filter.bar({ el: o.fbar, store: o.store, key: o.id, grid: () => grid, noun: () => now().noun, rows: () => rows, redraw: () => fill() });
    const matching = () => rows.filter(filter.test());
    // The heading's tick and the button stand for every page of what the filter shows. With nothing ticked, the button is for all of that.
    const ticks = () => {
      const shown = matching();
      const on = shown.filter((r) => o.picked().has(r.id));
      o.go.hidden = o.id() === 'network' && !now().ticks();
      o.go.textContent = now().go(on.length);
      o.go.disabled = !shown.length;
      const all = o.table.querySelector('[data-wt-tick-all]');
      if (!all) return;
      R.grid.ticks(o.table, 'wtTick', o.picked());
      all.checked = on.length > 0 && on.length === shown.length;
      all.indeterminate = on.length > 0 && on.length < shown.length;
    };
    const fill = () => {
      if (!o.id()) return;
      filter.draw();
      grid.tools(o.tools, o.rows);
      grid.draw(matching());
      ticks();
    };
    // Follows what the page reads. False when nothing is left in it.
    const draw = (force = false) => {
      if (!o.id() || o.go.querySelector('.btn-doing')) return true;
      rows = now().rows();
      if (!rows.length) return false;
      for (const id of o.picked()) if (!rows.some((r) => r.id === id)) o.picked().delete(id);
      const says = JSON.stringify([o.id(), rows.map((r) => [r.id, r.name, r.where, r.group, r.f ? todo(r) : r.s ? [r.s.now, r.s.recommended] : r.d.ip])]);
      if (!force && says === seen) return true;
      seen = says;
      fill();
      return true;
    };
    const rowOf = (e) => rows.find((r) => r.id === e.target.closest('[data-wt-row]')?.dataset.wtRow);
    o.table.addEventListener('click', (e) => {
      if (R.grid.tick(e, o.table, 'wtTick', o.picked())) {
        if (e.target.matches('[data-wt-tick-all]')) matching().forEach((r) => o.picked()[e.target.checked ? 'add' : 'delete'](r.id));
        ticks();
        grid.recount();
        return;
      }
      const r = rowOf(e);
      if (!r || e.target.closest('.tk')) return;
      const b = e.target.closest('.wt-do');
      if (b?.dataset.wtGo) o.see(b.dataset.wtGo);
      else if (b?.dataset.wtFix) R.overview.runFix(b.dataset.wtFix, [r.pc]);
      else o.details(r);
    });
    o.table.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-wt-row]')) o.details(rowOf(e)); });
    o.go.addEventListener('click', () => {
      const shown = matching();
      const on = shown.filter((r) => o.picked().has(r.id));
      now().run(on.length ? on : shown, o.go, () => { if (!draw(true)) o.none(); });
    });
    return { draw, fill, count: () => rows.length, fresh: () => { rows = now().rows(); filter.clear(); grid.turn(0); } };
  };

  // --- The window ---
  const shown = listIn({ table, fbar: $('wait-fbar'), tools: $('wait-tools'), rows: $('wait-rows'), go: $('wait-go'), store: 'rabbidlab.wait', id: () => st?.id, picked: () => st.picked,
    see: (id) => open(id, st), details: (r) => details(r), none: () => draw() });
  // A list with nothing left closes, or gives way to the one it was opened from.
  const draw = (force = false) => {
    if (!st) return;
    if (!shown.draw(force)) { if (st.up) back(); else box.close(); return; }
    $('wait-title').textContent = list().title(shown.count());
  };

  // --- Opening, and the ways back ---
  const NAMES = { alerts: 'alerts', domain: 'checks', network: 'devices' };
  const size = () => {
    box.style.height = '';
    if (shown.count() <= 10) box.style.height = `${box.offsetHeight}px`; // lines that leave don't make the window smaller
  };
  const show = (to, fresh) => {
    st = to;
    const n = list().rows().length;
    if (!n) { st = null; if (box.open) box.close(); return; }
    box.classList.toggle('few', n <= 10);
    $('wait-sub').textContent = list().sub;
    $('wait-page').firstElementChild.textContent = list().page[0];
    R.wayBack('wait-dialog', st.up && NAMES[st.up.id], back);
    // The windows that open over this one lead back to it.
    for (const id of ['fix-dialog', 'run-dialog']) R.wayBack(id, NAMES[st.id], () => $(id).close());
    if (!box.open) box.showModal();
    if (fresh) shown.fresh();
    draw(true);
    size();
    table.scrollTop = st.top || 0;
  };
  const open = (id, up = null) => { if (up) up.top = table.scrollTop; show({ id, picked: new Set(), up }, true); };
  const back = () => show(st.up, false);
  // A line's details open in the side panel, whose Back opens this window again as it was.
  const details = (r) => {
    const [was, to] = [st, list()];
    was.top = table.scrollTop;
    box.close();
    panel.backTo(`Back to ${NAMES[was.id]}`, () => {
      if (R.where()[0] !== 'overview') location.hash = '#overview';
      show(was, false);
    });
    to.details(r);
  };

  $('wait-page').addEventListener('click', () => { const [, go] = list().page; box.close(); go(); });
  $('wait-close').addEventListener('click', () => box.close());
  box.addEventListener('cancel', (e) => { if (e.target === box && st?.up) { e.preventDefault(); back(); } });
  box.addEventListener('close', () => {
    st = null;
    for (const id of ['fix-dialog', 'run-dialog']) R.wayBack(id);
  });
  addEventListener('resize', () => { if (st) size(); });
  addEventListener('hashchange', () => { if (st && R.where()[0] !== 'overview') box.close(); });

  R.waiting = { open: (id) => open(id), draw: () => draw(), on: () => box.open, listIn, lists: LISTS };
})();
