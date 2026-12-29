// What Overview can hold besides the computers, what needs you and what runs: the servers' readings, the next jobs, accounts that need help, links, certificates and a note. Each is a table or a few across in the middle, and lines at a side. The parts that belong to one page are in home-pages.js. home.js puts them all on the page.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, get, live, many, count } = R;
  const D = R.devices;
  const DAY = 86400000;

  // A list's columns, made to share its width. less: the ones a narrow list leaves out.
  const NARROW = 640;
  const fit = (cols, width, { lead = false, less = [] } = {}) => {
    if (!width) return cols;
    const on = cols.filter((c) => c.fixed || (c.on && !(width < NARROW && less.includes(c.key))));
    const room = width - (lead ? 104 : 66) - 20 * on.length; // what the ticks, the edges and the gaps leave
    const by = Math.max(0.85, room / on.reduce((n, c) => n + c.w, 0));
    return cols.map((c) => (on.includes(c) ? { ...c, w: Math.floor(c.w * by) } : { ...c, on: false }));
  };
  const line = (o) => `<${o.tag || 'button type="button"'} class="hm-near${o.cls ? ` ${o.cls}` : ''}" ${o.at || ''}>${o.pic || `<i class="${o.tone || ''}">${svg(o.icon)}</i>`}<span><b>${esc(o.name)}</b><small>${esc(o.sub)}</small></span>${o.end || ''}</${o.tag || 'button'}>`;
  const none = (text) => `<p class="hm-none">${esc(text)}</p>`;
  const ell = (text, cls = '') => `<span class="ell ${cls}">${esc(text)}</span>`;
  // Changes an element only when what it says did, and leaves the keyboard where it was.
  const said = new WeakMap();
  const put = (el, html) => {
    if (said.get(el) === html && el.firstChild) return;
    const at = [...el.querySelectorAll('button, a')].indexOf(document.activeElement);
    el.removeAttribute('aria-busy');
    el.innerHTML = html;
    said.set(el, html);
    if (at >= 0) el.querySelectorAll('button, a')[at]?.focus();
  };

  // A short list in the datagrid, with no bar of its own. o: { key, sort, cols(), less, rows(), empty, row(x), after(table) }
  const listOf = (o) => {
    let [t, grid, cols] = [null, null, []];
    const draw = (el) => {
      if (!t || !el.contains(t)) {
        el.innerHTML = '<div class="gcard"><div class="table adt drows"></div></div>';
        t = el.querySelector('.table');
        grid = R.grid({ el: t, key: `overview-${o.key}`, sort: o.sort, cols: () => cols, row: o.row, empty: o.empty, redraw: () => draw(el) });
      }
      const wide = t.clientWidth;
      cols = fit(o.cols(), wide, { less: o.less });
      grid.draw(o.rows());
      // Its rows brought a scroll bar, which takes room from the columns.
      if (t.clientWidth < wide) { cols = fit(o.cols(), t.clientWidth, { less: o.less }); grid.draw(o.rows()); }
      o.after?.(t);
    };
    return draw;
  };

  // at(id): where a part is while Overview shows it, { el (its body), wide (it is in the middle) }, or null. looking(id): the shelf shows a few of its rows. seen(id): they changed.
  const make = ({ at, looking, seen }) => {
    // Read (an address, or a function) while the part is on the page or looked at. What couldn't be read the first time says why; later the last answer stays.
    const reads = (id, from, every, draw) => {
      let last;
      const l = live({ page: () => !!at(id) || looking(id), every, now: () => last, draw: (got) => { last = got; draw(); seen(id); },
        read: () => (typeof from === 'function' ? from() : get(from)).then((rows) => ({ rows }), (e) => { if (last?.rows) throw e; return { problem: e.message }; }) });
      return { now: () => last, again: l.now };
    };
    // Its body, emptied when it went from the middle to a side or back. Waiting for its first answer, or saying what went wrong, it has nothing to draw.
    const body = (id, r = null) => {
      const p = at(id);
      if (!p) return null;
      if (p.el.dataset.wide !== String(p.wide)) {
        p.el.dataset.wide = p.wide;
        p.el.replaceChildren();
      }
      if (!r || r.now()?.rows) return p;
      if (r.now()) put(p.el, none(r.now().problem));
      else if (!p.el.firstChild) R.skeleton(p.el, 'rows', 3);
      return null;
    };
    // The first three rows of a part for the shelf: undefined until it was read, or in words why there are none. row(x): [tone, name, what it says].
    const peek = (r, rows, row, fine) => () => {
      if (r && !r.now()?.rows) return r.now()?.problem;
      const xs = rows();
      return xs && (xs.length ? xs.slice(0, 3).map(row) : fine);
    };

    // --- Servers ---
    const BARS = [['cpu', 'Processor'], ['memory', 'Memory'], ['disk', 'Disk C:']];
    const FEW = 8;
    const servers = () => D.computers().filter((c) => c.approved && c.winServer).sort((a, b) => a.computer.localeCompare(b.computer));
    const off = (c) => D.stateOf(c) === 'offline';
    const used = (c, k) => (off(c) ? null : k === 'disk' ? (c.inventory?.disk == null ? null : Math.round(100 - c.inventory.disk)) : loads.now()?.rows?.[c.id]?.[k] ?? null);
    const bar = (c, k) => (off(c) ? '<span class="muted">-</span>' : `<span class="hm-bar" data-hm-bar="${esc(c.id)} ${k}"><i><u></u></i><em></em></span>`);
    const runs = (c) => (off(c) ? 'Offline' : c.inventory?.started ? R.howLong(c.inventory.started) : '-');
    const fillBars = (el) => el.querySelectorAll('[data-hm-bar]').forEach((b) => {
      const [id, k] = b.dataset.hmBar.split(' ');
      const c = D.computers().find((x) => x.id === id);
      const n = c ? used(c, k) : null;
      b.className = `hm-bar${n >= 92 ? ' bad' : n >= 80 ? ' warn' : ''}`;
      b.querySelector('u').style.width = `${n ?? 0}%`;
      b.querySelector('em').textContent = n == null ? (loads.now() ? '-' : '') : `${n}%`;
    });
    const serverList = listOf({
      key: 'servers', sort: { key: 'name', dir: 1 }, less: ['up'], empty: 'No servers yet.', rows: servers, after: fillBars, row: (c) => ` data-hm-pc="${esc(c.id)}" tabindex="0"`,
      cols: () => [
        { key: 'name', label: 'Name', w: 130, fixed: true, get: (c) => c.computer, cell: (c) => `<b class="ell">${esc(c.computer)}</b>` },
        ...BARS.map(([k, label]) => ({ key: k, label, w: 150, on: true, nogroup: true, get: (c) => used(c, k) ?? -1, cell: (c) => bar(c, k) })),
        { key: 'up', label: 'Running for', w: 95, on: true, nogroup: true, get: (c) => (off(c) ? 0 : Date.now() - (Date.parse(c.inventory?.started) || Date.now())), cell: (c) => ell(runs(c), 'muted') },
      ],
    });
    const drawServers = () => {
      const p = body('servers');
      if (!p) return;
      if (D.reading()) { R.skeleton(p.el, 'rows', 3); return; }
      if (p.wide) { serverList(p.el); return; }
      const all = servers();
      put(p.el, all.length ? `<div class="hm-srv"><p><span></span>${BARS.map(([, label]) => `<span>${label}</span>`).join('')}</p>${all.slice(0, FEW).map((c) => `<button type="button" data-hm-pc="${esc(c.id)}"><b>${esc(c.computer)}</b>${BARS.map(([k]) => bar(c, k)).join('')}</button>`).join('')}</div>`
        + (all.length > FEW ? `<a class="golink hm-more" href="#seats">${many(all.length - FEW, 'more server')}${svg('right')}</a>` : '') : none('No servers yet.'));
      fillBars(p.el);
    };
    const loads = reads('servers', '/api/dashboard/servers', () => (servers().length > 20 ? 15000 : 5000), drawServers);

    // --- Coming up ---
    const drawNext = () => {
      const p = body('next', nexts);
      if (!p) return;
      const { rows } = nexts.now().rows;
      put(p.el, rows.map((r) => line({ at: `data-hm-next="${esc(r.id)}"`, icon: R.queue.icon(r), name: r.name, sub: r.on, end: `<time>${esc(R.jobs.nextText({ on: true, next: r.at }))}</time>` })).join('') || none('Nothing is scheduled.'));
    };
    const nexts = reads('next', '/api/queue/next', 30000, drawNext);
    const openNext = (id) => {
      const r = nexts.now().rows.rows.find((x) => x.id === id);
      if (r?.job && (has('jobs.view') || has('jobs.manage'))) R.jobs.show(r.job);
      else if (r) R.queue.open(r.id);
    };

    // --- Accounts ---
    const called = (a) => a.name || a.username;
    const days = (iso) => Math.round((new Date(iso).setHours(0, 0, 0, 0) - new Date().setHours(0, 0, 0, 0)) / DAY);
    const over = (a) => Date.parse(a.at) < Date.now();
    const what = (a) => (a.locked ? 'Locked out' : over(a) ? 'Password expired' : 'Password expires soon');
    const why = (a) => (a.locked ? (a.wrong ? count(a.wrong, 'wrong password') : '') : over(a) ? 'Cannot sign in until it is changed' : ['Today', 'Tomorrow'][days(a.at)] || `In ${days(a.at)} days`);
    const when = (a) => (a.locked ? R.since(a.at) || '' : !days(a.at) ? R.clock(a.at) : days(a.at) === -1 ? 'Yesterday' : new Date(a.at).toLocaleDateString([], days(a.at) > 0 ? { weekday: 'long' } : { month: 'short', day: 'numeric' }));
    const act = (a) => (has('ad.password') ? `<button type="button" class="hm-do" data-hm-help="${esc(a.username)}">${a.locked ? 'Unlock' : 'Reset password…'}</button>` : '');
    const tone = (a) => (a.locked ? 'bad' : over(a) ? 'warn' : '');
    const icon = (a) => (a.locked ? 'lock' : 'key');
    const FINE = 'No accounts are locked out, and no passwords expire this week.';
    const accountList = listOf({
      key: 'accounts', less: ['why', 'when'], empty: FINE, rows: () => people.now().rows, row: (a) => ` data-hm-user="${esc(a.username)}" tabindex="0"`,
      cols: () => [
        { key: 'name', label: 'Name', w: 130, fixed: true, get: called, cell: (a) => `<b class="ell">${esc(called(a))}</b>` },
        { key: 'what', label: 'What happened', w: 180, on: true, get: what, cell: (a) => `<span class="hm-kind"><i class="${tone(a)}">${svg(icon(a))}</i>${ell(what(a))}</span>` },
        { key: 'why', label: 'Details', w: 220, on: true, nogroup: true, get: why, cell: (a) => ell(why(a) || '-', 'muted') },
        { key: 'when', label: 'When', w: 110, on: true, nogroup: true, get: (a) => Date.parse(a.at) || 0, cell: (a) => ell(when(a) || '-', 'muted') },
        ...(has('ad.password') ? [{ key: 'act', label: 'What to do', w: 130, on: true, nosort: true, nogroup: true, get: () => '', cell: act }] : []),
      ],
    });
    const drawPeople = () => {
      const p = body('people', people);
      if (!p) return;
      if (p.wide) accountList(p.el);
      else put(p.el, people.now().rows.slice(0, FEW).map((a) => line({ tag: 'div', icon: icon(a), tone: tone(a), name: called(a), sub: what(a), end: act(a) })).join('') || none(FINE));
    };
    const people = reads('people', '/api/ad/help', 60000, drawPeople);
    const help = async (username, button) => {
      const a = people.now().rows.find((x) => x.username === username);
      if (!a) return;
      const path = `/api/ad/users/${encodeURIComponent(username)}`;
      if (!a.locked) { R.windowsAccounts.password(called(a), `${path}/password`, 'This also unlocks the account if it is locked out.', people.again); return; }
      R.doing(button, 'Unlocking');
      try {
        await R.send(`${path}/unlock`, {});
        R.toast(`${called(a)}:`, 'unlocked.');
        people.again();
      } catch (e) {
        R.oops(e);
        R.doing(button);
      }
    };

    // --- Links: the ones opened last, and always the ones that are down ---
    const DOWN = { down: 'Down', late: 'Not responding' };
    const worst = () => [...R.links.answers()].sort((a, b) => (b.tone === 'down') - (a.tone === 'down') || (b.last || '').localeCompare(a.last || ''));
    const says = (l) => DOWN[l.tone] || (l.tone === 'up' ? `Up, ${l.ms} ms` : l.tone === 'wait' ? 'Checking' : l.host);
    const drawLinks = () => {
      const p = body('links');
      if (!p) return;
      if (!R.links.answers()) { if (!p.el.firstChild) R.skeleton(p.el, 'rows', 3); return; }
      const shown = worst().slice(0, p.wide ? 12 : FEW);
      put(p.el, shown.length ? `<div class="hm-links">${shown.map((l) => `<a href="${esc(l.url)}" target="_blank" rel="noopener noreferrer" data-hm-link="${esc(l.id)}">${l.face}<span><b>${esc(l.name)}</b><small class="${DOWN[l.tone] ? 'bad' : ''}">${esc(says(l))}</small></span></a>`).join('')}</div>` : none('No links yet.'));
      R.paint(p.el);
    };

    // --- Certificates ---
    const near = (c) => (c.days < 14 ? 'bad' : c.days < 30 ? 'warn' : '');
    const left = (c) => (c.days < 0 ? 'Expired' : c.days ? `In ${count(c.days, 'day')}` : 'Today');
    const drawCerts = () => {
      const p = body('certs', certs);
      if (!p) return;
      put(p.el, certs.now().rows.slice(0, p.wide ? 12 : FEW).map((c) => line({ tag: 'div', icon: 'certificate', tone: near(c), name: c.name, sub: c.by,
        end: `<time>${left(c)}</time>` })).join('') || none('No certificates have been read yet.'));
    };
    const certs = reads('certs', '/api/dashboard/certificates', 600000, drawCerts);

    // --- The note, which saves by itself ---
    let [note, kept, timer] = ['', '', 0];
    const keep = async () => {
      clearTimeout(timer);
      if (note === kept) return;
      const text = note;
      try {
        await R.send('/api/me/dashboard/note', { text });
        kept = text;
      } catch (e) {
        R.toast('The note was not saved.', e.message, { tone: 'warn' });
      }
    };
    const drawNote = () => {
      const p = at('note');
      if (!p) return;
      const seen = R.me().preview;
      if (seen) { put(p.el, none(seen.role ? 'Everyone writes their own note here.' : `Only ${seen.name} can read this note.`)); return; }
      if (!p.el.firstChild) {
        p.el.innerHTML = '<textarea class="hm-note" rows="4" maxlength="5000" aria-label="Note" placeholder="Only you see what you write here."></textarea>';
        p.el.firstChild.addEventListener('input', (e) => { note = e.target.value; clearTimeout(timer); timer = setTimeout(keep, 900); });
        p.el.firstChild.addEventListener('blur', keep);
      }
      if (p.el.firstChild !== document.activeElement) p.el.firstChild.value = note;
    };

    const seesJobs = () => 'ad.view jobs.view jobs.manage seats.actions seats.installs seats.scripts.run seats.scripts.edit seats.workflows'.split(' ').some(has);
    // title, icon, about: on the shelf and in its heading. open: the link in the heading, with who can follow it. draw: from what it has. again: reads now.
    const parts = {
      servers: { title: 'Servers', icon: 'server', about: 'Processor, memory and disk, live', can: () => has('seats.view'), open: ['Sensors', '#sensors', 'sensors.view'], draw: drawServers, again: loads.again },
      next: { title: 'Coming up', icon: 'calendar', about: 'The next scheduled jobs', can: seesJobs, open: ['Jobs', '#jobs', 'jobs.view'], draw: drawNext, again: nexts.again },
      people: { title: 'Accounts', icon: 'users', about: 'Locked out, and passwords that expire', can: () => has('ad.view'), open: ['Active Directory', '#ad/users', 'ad.view'], draw: drawPeople, again: people.again },
      links: { title: 'Links', icon: 'link', about: 'Your links, up or down', can: () => has('links.view'), open: ['Links', '#links', 'links.view'], draw: drawLinks },
      certs: { title: 'Certificates', icon: 'certificate', about: 'The ones that expire first', can: () => has('links.view') || has('sensors.view'), open: ['Sensors', '#sensors', 'sensors.view'], draw: drawCerts, again: certs.again },
      note: { title: 'Note', icon: 'edit', about: 'Your own text', can: () => true, draw: drawNote },
    };
    const [first, words] = [(c) => ['cpu', 'memory', 'disk'].map((k) => [k, used(c, k)]).sort((a, b) => b[1] - a[1])[0], { cpu: 'Processor', memory: 'Memory', disk: 'Disk' }];
    const looks = {
      servers: ['Lab', peek(null, () => (D.reading() || !loads.now() ? undefined : servers()), (c) => { const [k, n] = first(c); return [off(c) || n >= 92 ? 'bad' : n >= 80 ? 'warn' : '', c.computer, off(c) ? 'Offline' : n == null ? '-' : `${words[k]} ${n}%`]; }, 'No servers yet.')],
      next: ['Automation', peek(nexts, () => nexts.now().rows.rows, (r) => ['', r.name, R.jobs.nextText({ on: true, next: r.at })], 'Nothing is scheduled.')],
      people: ['Directory', peek(people, () => people.now().rows, (a) => [tone(a), called(a), what(a)], FINE)],
      links: ['Lab', peek(null, () => R.links.answers() && worst(), (l) => [DOWN[l.tone] ? 'bad' : '', l.name, says(l)], 'No links yet.')],
      certs: ['Lab', peek(certs, () => certs.now().rows, (c) => [near(c), c.name, left(c)], 'No certificates have been read yet.')],
      note: ['Overview', () => (R.me().preview ? 'Everyone writes their own note here.' : note.trim() ? note.trim().split('\n').slice(0, 3).map((x) => ['', x, '']) : 'Only you see what you write here.')],
    };
    for (const [id, [group, look]] of Object.entries(looks)) Object.assign(parts[id], { group, peek: look });
    document.addEventListener('rabbidlab:links', () => { drawLinks(); seen('links'); });
    const pages = R.homePages({ at, looking, seen, reads, body });
    Object.assign(parts, pages.parts);
    return { parts, openRow: pages.open, seesJobs, openNext, help, setNote: (text) => { if (note === kept) { note = kept = text; drawNote(); } } };
  };

  R.homeParts = { make, fit, line, put, none, ell, listOf };
})();
