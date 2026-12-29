// The parts of Overview that belong to a page. Each page says what its part has at the end of its own script (R.homePart in parts.js), and every one is drawn here: a list in the middle, lines at a side, and a few rows beside the shelf while someone arranges their dashboard.
// A part is { group, page (when its title is not the page's name), title, icon, about, can(), open: [name, address], cols (the first is the name), second (how wide the second one is), none, go(id, row) }, with
// every and read(), or now() and on (the events that change it), and rows(what was read): { id, tone, icon, name, v (one for each column after the name: text, { at } for a time, or { text, n } to sort by n) }. find and search(text) give it a search box. side(row) is what a line says when it isn't the first and the last column.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, get } = R;
  const { line, put, none, ell, listOf } = R.homeParts;
  const D = R.devices;
  const DAY = 86400000;
  const FEW = 8;

  // --- The ones whose page has no script of its own ---
  R.homePart('sessions', {
    group: 'Devices', page: 'Devices', title: 'Sessions', icon: 'user-check', about: 'Who is signed in, and where', can: () => has('seats.view') || has('sessions.view'), open: ['Sessions', '#seats/sessions'],
    cols: ['Person', 'Where', 'Signed in to', 'Last seen'], none: 'Nobody is signed in.', every: 30000, on: ['computers'], read: () => (has('sessions.view') ? get('/api/sessions') : Promise.resolve([])),
    rows: (got) => [...D.computers().filter((c) => c.approved && c.online && c.user).sort((a, b) => a.computer.localeCompare(b.computer)).map((c) => ({ id: `pc|${c.id}`, name: c.user, v: [c.computer, 'Windows', 'Now'] })),
      ...got.toSorted((a, b) => Date.parse(b.lastSeen) - Date.parse(a.lastSeen)).map((s) => ({ id: `app|${s.id}`, name: s.name || s.username, v: [s.address, R.app(), { at: s.lastSeen }] }))],
    side: (r) => [r.v[1] === 'Windows' ? r.v[0] : r.v.slice(0, 2).reverse().filter(Boolean).join(', '), r.v[2]],
    go: (id) => { if (id.startsWith('pc|')) D.open(id.slice(3)); else location.hash = '#seats/sessions'; },
  });
  R.homePart('asks', {
    group: 'Devices', page: 'Devices', title: 'Help requests', icon: 'message', about: 'What people asked for from their computer', can: () => has('seats.view'), open: ['Devices', '#seats'],
    cols: ['Person', 'Request', 'Computer', 'When'], second: 520, none: 'Nobody asked for help in the last 30 days.', every: 30000, read: () => get('/api/dashboard/requests'),
    rows: (got) => got.map((r, i) => ({ id: `${r.client}|${i}`, tone: r.sent ? '' : 'bad', name: r.person || r.computer, v: [r.text, r.computer, { at: r.at }] })), side: (r) => [`${r.v[1]}: ${r.v[0]}`, r.v[2]],
    go: (id) => D.open(id.slice(0, id.lastIndexOf('|')), 'activity'),
  });
  R.homePart('updates', {
    group: 'Settings', title: 'Updates', icon: 'updates', about: 'Each version, and what is new in it', can: () => true, open: ['What’s new', '#whats-new'], cols: ['Version', 'What is new', 'Date'], none: 'No versions yet.', now: () => RELEASE_NOTES.slice(0, 100),
    rows: (got) => got.map(([v, notes]) => { const [date, , title] = RELEASE_INFO[v] || []; return { id: v, name: v, v: [title || notes[0], date ? { at: `${date}T00:00` } : ''] }; }), go: (v) => R.showRelease(v),
  });
  R.homePart('signins', {
    group: 'Settings', page: 'Activity log', title: 'Sign-ins', icon: 'key', about: 'Who signed in here, and who could not', can: () => has('activity.view'), open: ['Activity log', '#settings/activity/signins'],
    cols: ['Person', 'What happened', 'From', 'When'], none: 'Nobody has signed in yet.', every: 30000, read: () => get('/api/activity/find?kind=signins&count=50').then((a) => a.entries),
    rows: (got) => got.map((e, i) => ({ id: String(i), tone: e.result === 'ok' ? '' : e.result === 'warning' ? 'warn' : 'bad', name: e.by, v: [e.title, e.from, { at: e.at }] })), go: () => { location.hash = '#settings/activity/signins'; },
  });

  // --- Drawing them ---
  // The time today (Today when only the day is known), Yesterday, or the date.
  const dayOf = (iso) => {
    const d = new Date(iso);
    const back = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(d).setHours(0, 0, 0, 0)) / DAY);
    return back === 0 ? (iso.endsWith('T00:00') ? 'Today' : R.clock(iso)) : back === 1 ? 'Yesterday' : d.toLocaleDateString([], { month: 'short', day: 'numeric', ...(d.getFullYear() === new Date().getFullYear() ? {} : { year: 'numeric' }) });
  };
  // What a value says, and what it sorts by.
  const words = (x) => (x == null ? '' : typeof x !== 'object' ? String(x) : 'at' in x ? (x.at ? dayOf(x.at) : '') : x.text);
  const order = (x) => (x == null ? '' : typeof x !== 'object' ? x : 'at' in x ? Date.parse(x.at) || '' : x.n);
  const beside = (p, r) => (p.side ? p.side(r) : r.v.length > 1 ? [r.v[0], r.v.at(-1)] : r.v).map(words);

  // t: { at, looking, seen, reads, body }, from home-parts.js.
  R.homePages = (t) => {
    const all = {};
    for (const [id, p] of Object.entries(R.pageParts)) {
      let typed = ''; // in its search box
      let found = null; // what that found: { rows } or { problem }
      let timer = 0;
      let shown = ''; // its rows as last drawn after an event
      const from = p.read ? t.reads(id, p.read, p.every, () => draw())
        : { now: () => { const got = p.now(); return got == null ? null : got.problem ? got : { rows: got }; }, again: () => draw() };
      const rows = () => (from.now()?.rows ? p.rows(from.now().rows) : []);
      const nothing = () => (typeof p.none === 'function' ? p.none(from.now().rows) : p.none);
      const listed = () => (typed && found?.rows ? p.rows(found.rows) : rows());
      const empty = () => (typed ? found?.problem || 'No matches.' : nothing());
      const col = (label, i) => (i ? { key: `c${i}`, label, w: i === 1 ? p.second || 190 : 140, on: true, nogroup: true, get: (r) => order(r.v[i - 1]), text: (r) => words(r.v[i - 1]), cell: (r) => ell(words(r.v[i - 1]) || '-', i > 1 ? 'muted' : '') }
        : { key: 'name', label, w: 250, fixed: true, nogroup: true, get: (r) => r.name, cell: (r) => `<span class="hm-kind"><i class="${r.tone || ''}">${svg(r.icon || p.icon)}</i><b class="ell">${esc(r.name)}</b></span>` });
      const list = listOf({ key: id, sort: { key: '', dir: 1 }, less: p.cols.length > 3 ? ['c2'] : [], cols: () => p.cols.map(col), rows: listed, empty, row: (r) => ` data-hm-row="${esc(`${id}|${r.id}`)}" tabindex="0"` });
      const near = (r) => { const [sub = '', end = ''] = beside(p, r); return line({ at: `data-hm-row="${esc(`${id}|${r.id}`)}"`, icon: r.icon || p.icon, tone: r.tone, name: r.name, sub, end: end ? `<time>${esc(end)}</time>` : '' }); };
      const search = async (text) => {
        typed = text;
        if (!text) { found = null; draw(); return; }
        const got = await p.search(text).then((xs) => ({ rows: xs }), (e) => ({ problem: e.message, rows: [] }));
        if (typed !== text) return;
        found = got;
        draw();
      };
      const finder = (el) => {
        el.removeAttribute('aria-busy');
        el.innerHTML = `<label class="bd-find">${svg('search')}<input type="search" placeholder="${esc(p.find)}" aria-label="${esc(p.find)}" autocomplete="off" spellcheck="false"></label><div class="hm-found"></div>`;
        const input = el.querySelector('input');
        input.value = typed;
        input.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(() => search(input.value.trim()), 250); });
      };
      const draw = () => {
        const place = t.body(id, from);
        if (!place) return;
        if (p.find && !place.el.querySelector('.hm-found')) finder(place.el);
        const el = p.find ? place.el.querySelector('.hm-found') : place.el;
        if (place.wide) list(el);
        else put(el, listed().slice(0, FEW).map(near).join('') || none(empty()));
      };
      for (const e of p.on || []) {
        document.addEventListener(`rabbidlab:${e}`, () => {
          if (!t.at(id) && !t.looking(id)) return;
          const now = JSON.stringify(rows());
          if (now === shown) return;
          shown = now;
          draw();
          t.seen(id);
        });
      }
      all[id] = {
        title: p.title, icon: p.icon, about: p.about, group: p.group, page: p.page, can: p.can, open: p.open, draw, again: from.again,
        // The first of its rows, small; undefined until it was read, or in words why there are none.
        peek: () => {
          const got = from.now();
          if (!got?.rows) return got?.problem;
          const first = rows().slice(0, 3).map((r) => [r.tone, r.name, beside(p, r)[0]]);
          return first.length ? first : nothing();
        },
        go: (key) => { const r = listed().find((x) => String(x.id) === key); if (r) p.go(key, r); },
      };
    }
    // The line or row that was clicked: 'part|its id'.
    return { parts: all, open: (at) => { const i = at.indexOf('|'); all[at.slice(0, i)].go(at.slice(i + 1)); } };
  };
})();
