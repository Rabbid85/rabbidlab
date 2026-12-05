// Devices: the Activity tab on a computer's side panel. What happened on that computer, newest first under a heading for
// each day: what was run on it and how it ended, its client's updates and software changes, when it went offline and
// came back, and its help requests, each with who or what did it (/api/clients/{id}/activity, DeviceActivity.cs). The
// client's own window used to list this at the computer; it is only here now, as Datto has it ("Activity should show up
// here."). Over the list, the filter bar: a box to type in, a Date chip (pick a span, or type a number of days or two
// dates: R.picker.range) and a Kind chip ("should be a filter I can type or pick. not 12 buttons."). The filter stays as
// set from one computer to the next.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, get, none } = R;
  const D = R.devices;
  const KINDS = [['task', 'Tasks'], ['update', 'Updates'], ['link', 'Connection'], ['help', 'Help requests'], ['watch', 'Watched programs']];
  const f = { ...R.picker.days(7), kinds: new Set(), text: '' };
  const read = {}; // computer id → { key, entries, at } once read; wrong: why it couldn't be
  const asking = new Set();
  let shown = null; // the computer whose Activity tab is drawn

  const span = () => `since=${encodeURIComponent(f.since.toISOString())}${f.until ? `&until=${encodeURIComponent(f.until.toISOString())}` : ''}`;
  const load = (c) => {
    const key = span();
    if (asking.has(c.id + key)) return;
    asking.add(c.id + key);
    get(`/api/clients/${encodeURIComponent(c.id)}/activity?${key}`).then((got) => { read[c.id] = { key, entries: got.entries, at: Date.now() }; })
      .catch((err) => { read[c.id] = { key, entries: null, wrong: `Could not load the activity. ${err.message}`, at: Date.now() }; })
      .finally(() => { asking.delete(c.id + key); if (shown?.id === c.id) list(); });
  };

  // An entry's icon: its kind's, an alert for what went wrong with the connection.
  const icon = (e) => (e.kind === 'task' ? 'code' : e.kind === 'help' ? 'message' : e.kind === 'watch' ? 'shield' : e.kind === 'link' ? (e.tone === 'bad' ? 'alert' : 'check') : /^(Software|Inventory)/.test(e.title) ? 'box' : 'download');
  const dayOf = (d) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
  const dayName = (t) => {
    const today = dayOf(new Date());
    const d = new Date(t);
    return t === today ? 'Today' : t === dayOf(new Date(today - 43200000)) ? 'Yesterday'
      : d.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric', ...(d.getFullYear() === new Date().getFullYear() ? {} : { year: 'numeric' }) });
  };
  const wanted = (entries) => {
    const words = f.text.toLowerCase();
    return entries.filter((e) => (!f.kinds.size || f.kinds.has(e.kind)) && (!words || `${e.title} ${e.detail || ''} ${e.by || ''}`.toLowerCase().includes(words)));
  };
  const timeline = (entries) => {
    const days = new Map();
    entries.forEach((e) => { const at = new Date(e.at); const k = dayOf(at); if (!days.has(k)) days.set(k, []); days.get(k).push([e, at]); });
    return [...days].map(([k, rows]) => `<h4 class="da-day">${esc(dayName(k))}</h4><ol class="da-list">${rows.map(([e, at]) => `<li class="${e.tone === 'bad' ? 'bad' : ''}"><span>${svg(icon(e))}</span>`
      + `<div><b>${esc(e.title)}</b>${e.detail ? `<p>${esc(e.detail)}</p>` : ''}</div><small><b>${esc(at.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }))}</b>${e.by ? esc(e.by) : ''}</small></li>`).join('')}</ol>`).join('');
  };
  const chips = () => `<button type="button" class="fchip set" data-da="date"><span>Date</span><b>${esc(f.label)}</b>${svg('chevron-down', 'chev')}</button>`
    + `<button type="button" class="fchip${f.kinds.size ? ' set' : ''}" data-da="kind"><span>Kind</span>${f.kinds.size ? `<b>${esc(KINDS.filter(([k]) => f.kinds.has(k)).map(([, l]) => l).join(', '))}</b>` : ''}${svg('chevron-down', 'chev')}</button>`
    + (f.label !== 'Last 7 days' || f.kinds.size || f.text ? '<button type="button" class="tlink" data-da="clear">Clear</button>' : '');
  const body = (c) => {
    const got = read[c.id];
    if (!got || got.key !== span()) return '<div data-seat-skel></div>';
    if (!got.entries) return none(got.wrong);
    const rows = wanted(got.entries);
    return rows.length ? timeline(rows) : none(got.entries.length ? 'No activity matches this filter.' : 'No activity in this time.');
  };
  const pane = (c) => {
    shown = c;
    const got = read[c.id];
    // Read when the span changed, and again when what was read is a minute old.
    if (!got || got.key !== span() || Date.now() - got.at > 60000) load(c);
    return `<div class="fbar da-bar"><span class="fcombo"><input type="search" data-da="find" autocomplete="off" spellcheck="false" placeholder="Filter activity" aria-label="Filter activity" value="${esc(f.text)}"></span>`
      + `<span class="fchips" data-da-chips>${chips()}</span></div><div class="da-time" data-da-list>${body(c)}</div><p class="da-kept">Activity is kept for 180 days.</p>`;
  };
  // The chips and the list drawn again where they are: the box being typed in keeps its place.
  const list = () => {
    const el = R.panel.body.querySelector('[data-da-list]');
    if (!shown || !el) return;
    R.panel.body.querySelector('[data-da-chips]').innerHTML = chips();
    el.innerHTML = body(shown);
  };
  // Another span of time: the panel is drawn again, which reads it and shows placeholder rows meanwhile.
  const again = () => D.panelAgain();

  R.panel.body.addEventListener('input', (e) => {
    if (!e.target.matches('[data-da="find"]')) return;
    f.text = e.target.value.trim();
    list();
  });
  R.panel.body.addEventListener('click', (e) => {
    const b = e.target.closest('[data-da]');
    if (!b || b.dataset.da === 'find') return;
    if (b.dataset.da === 'date') R.picker.range(b, { key: 'devact.date', now: f.label, most: 180, pick: (r) => { Object.assign(f, r); again(); } });
    else if (b.dataset.da === 'kind') R.picker.open(b, { key: 'devact.kind', stars: false, items: KINDS.map(([key, label]) => ({ key, label })), picked: f.kinds, change: list });
    else if (b.dataset.da === 'clear') {
      Object.assign(f, R.picker.days(7), { text: '' });
      f.kinds.clear();
      const box = R.panel.body.querySelector('[data-da="find"]');
      if (box) box.value = '';
      again();
    }
  });

  // The tab, after the computer's own (Summary, Software, Updates) and before Jobs; not for the server's own row.
  const tabs0 = D.hooks.seatTabs;
  D.hooks.seatTabs = (c) => [...(c.server ? [] : [['activity', 'Activity', '']]), ...(tabs0?.(c) || [])];
  const pane0 = D.hooks.seatPane;
  D.hooks.seatPane = (c, tab) => {
    if (tab === 'activity' && !c.server) return pane(c);
    shown = null;
    return pane0 ? pane0(c, tab) : null;
  };
})();
