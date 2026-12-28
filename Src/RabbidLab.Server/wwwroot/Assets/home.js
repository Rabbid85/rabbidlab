// Overview: how the computers stand in one bar, what in the lab is waiting for someone with a button for each, the computers themselves, the jobs running now (Queue.cs) and what was done last. The bar's colours and the problems filter the list.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, get, send, live, since, many, panel, sure, toast, oops } = R;
  const D = R.devices;
  const box = $('hm');
  const onPage = () => R.where()[0] === 'overview';
  const seesJobs = () => 'ad.view jobs.view jobs.manage seats.actions seats.installs seats.scripts.run seats.scripts.edit seats.workflows'.split(' ').some(has);

  // --- What is wrong with a computer ---
  let jobs = { running: [], failed: [], work: [] };
  const view = (k) => D.views.find((v) => v?.[0] === k)[2];
  const [updates, restart, disk] = ['updates', 'restart', 'disk'].map(view);
  const off = (c) => D.stateOf(c) === 'offline';
  // tone, icon, name (one: for a single computer), what it means, whether a computer has it, and none: how the line under them says no computer has it.
  // fix: the button, the permission it takes, what it does, and the job that shows on the button while it runs.
  const ISSUES = {
    down: { tone: 'bad', icon: 'server', name: 'Servers offline', one: 'Server offline', about: 'Not connected to Rabbid Lab', none: 'servers offline', has: (c) => c.winServer && off(c),
      fix: { label: 'Wake', perm: 'seats.actions', run: (on) => D.wake(on).then(drawComputers) } },
    disk: { tone: 'bad', icon: 'disk', name: 'Disks almost full', one: 'Disk almost full', about: 'Less than 15% free on C:', none: 'full disks', has: disk,
      fix: { label: 'Clear temp files…', perm: 'seats.scripts.run', run: (on) => D.run('script', on, 'clear-temp'), kind: 'script', pick: 'clear-temp' } },
    antivirus: { tone: 'bad', icon: 'shield', name: 'Antivirus off', about: 'Windows says it is not protected', none: 'computers with antivirus off', has: (c) => c.inventory?.antivirus === false },
    failed: { tone: 'bad', icon: 'alert', name: 'Jobs failed', one: 'Job failed', about: 'Not run again or marked as resolved', none: 'failed jobs', has: (c) => jobs.failed.includes(c.id) },
    updates: { tone: 'warn', icon: 'download', name: 'Updates missing', about: 'Windows updates that are not installed yet', none: 'missing updates', has: updates,
      fix: { label: 'Install updates…', perm: 'seats.actions', run: (on) => D.run('updates', on), kind: 'updates' } },
    restart: { tone: 'warn', icon: 'restart', name: 'Restart needed', about: 'An installation finishes after a restart', none: 'computers that need a restart', has: restart,
      fix: { label: 'Restart…', perm: 'seats.actions', run: (on) => D.run('restart', on), kind: 'restart' } },
    bitlocker: { tone: 'warn', icon: 'lock', name: 'BitLocker off', about: 'The Windows drive is not encrypted', none: 'computers with BitLocker off', has: (c) => !c.winServer && c.inventory?.bitLocker === false,
      fix: { label: 'Turn on BitLocker…', perm: 'seats.actions', also: 'jobs.manage', run: (on) => encrypt(on), kind: 'bitlocker' } },
    waiting: { tone: 'warn', icon: 'user-check', name: 'Waiting for approval', about: 'The client is installed but not approved yet', none: 'computers waiting for approval', has: (c) => D.stateOf(c) === 'waiting',
      fix: { label: 'Approve…', perm: 'seats.approve', run: (on) => approve(on) } },
  };
  const STATES = [['bad', 'Problem'], ['warn', 'Needs attention'], ['ok', 'Healthy'], ['off', 'Offline']];
  const WORD = Object.fromEntries(STATES);
  const RANK = { bad: 0, warn: 1, off: 2, ok: 3 };
  // Every computer with its problems. One waiting for approval has only that.
  const read = () => D.computers().filter((c) => D.stateOf(c) !== 'rejected').map((c) => {
    const wrong = c.approved ? Object.keys(ISSUES).filter((k) => ISSUES[k].has(c)) : ['waiting'];
    return { id: c.id, c, wrong, tone: wrong.some((k) => ISSUES[k].tone === 'bad') ? 'bad' : wrong.length ? 'warn' : off(c) ? 'off' : 'ok' };
  });
  const todo = (x) => x.wrong.map((k) => ISSUES[k].one || ISSUES[k].name).join(', ');
  const group = (x) => R.groups.name(x.c.group) || 'No group';

  // --- What fixes it ---
  const list = (xs, end = 'and') => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} ${end} ${xs.at(-1)}`);
  const names = (xs) => (xs.length > 4 ? `${xs.slice(0, 3).join(', ')} and ${xs.length - 3} more` : list(xs));
  const called = (on) => (on.length === 1 ? on[0].computer : `${on.length} computers`);
  const approve = (on) => sure(`Approve ${called(on)}?`, `${on.length === 1 ? '' : `${names(on.map((c) => c.computer))}. `}Approve only computers you recognize. Rabbid Lab can run jobs on ${on.length === 1 ? 'it' : 'them'} from then on.`, 'Approve', () => D.approve(on), { safe: true });
  // A job of its own, run once: its name has the time, as two jobs can't have the same one.
  const encrypt = (on) => sure(`Turn on BitLocker on ${called(on)}?`, `${on.length === 1 ? '' : `${names(on.map((c) => c.computer))}. `}The Windows drive is encrypted with the computer's TPM. The recovery key is saved in Active Directory.`, 'Turn on BitLocker', async () => {
    const time = new Date().toLocaleString([], { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
    try {
      const r = await D.confirmed(() => send('/api/jobs', { name: `Turn on BitLocker on ${called(on)}, ${time}`, on: true, steps: [{ kind: 'bitlocker' }], clients: on.map((c) => c.id), when: 'now', offline: 'wait', fails: 'stop', alert: true }));
      if (r.problem) toast('BitLocker was not turned on.', r.problem, { tone: 'warn' });
      else toast(`Turning on BitLocker on ${called(on)}.`);
      again();
    } catch (e) {
      oops(e);
    }
  }, { safe: true, type: on.length > R.BRAKE ? String(on.length) : '' });
  // The computers a problem's button is for: those this person's roles reach.
  const mine = (k, on) => { const { fix } = ISSUES[k]; return !fix || (fix.also && !has(fix.also)) ? [] : on.filter((c) => !c.server && (k === 'waiting' ? has(fix.perm) : D.reaches(fix.perm, c))); };

  // --- The page ---
  let pcs = [];
  let picked = ''; // a tone or a problem, shown as a chip beside Computers
  let grid = null;
  let filter = null;
  const part = (k) => box.querySelector(`[data-hm="${k}"]`);
  const sec = (name, title, about = '') => `<section class="hm-sec"><header><h2>${title}</h2>${about ? `<p>${about}</p>` : ''}</header><div data-hm="${name}"></div></section>`;
  const shown = () => pcs.filter((x) => !picked || x.tone === picked || x.wrong.includes(picked));
  const makeGrid = () => R.grid({
    el: () => $('hm-table'), key: 'overview', sort: { key: 'health', dir: 1 },
    cols: [
      { key: 'name', label: 'Name', w: 160, fixed: true, get: (x) => x.c.computer, cell: (x) => `<div class="who hm-who"><i class="${x.tone}"></i><b class="ell">${esc(x.c.computer)}</b></div>` },
      { key: 'health', label: 'Health', w: 115, on: true, get: (x) => RANK[x.tone], word: (x) => WORD[x.tone], text: (x) => WORD[x.tone], cell: (x) => WORD[x.tone] },
      { key: 'todo', label: 'What needs doing', w: 230, on: true, nofilter: true, get: (x) => todo(x) || '~', word: todo, text: todo, cell: (x) => (x.wrong.length ? `<span class="ell">${esc(todo(x))}</span>` : '<span class="muted">-</span>') },
      { key: 'group', label: 'Group', w: 110, on: true, get: group },
      { key: 'seen', label: 'Last seen', w: 95, on: true, nofilter: true, get: (x) => (x.c.online ? Date.now() : Date.parse(x.c.lastSeen) || 0), text: (x) => x.c.lastSeen || '', cell: (x) => `<span class="muted">${x.c.online ? 'Now' : esc(since(x.c.lastSeen) || 'Never')}</span>` },
    ],
    row: (x) => ` data-hm-pc="${esc(x.id)}" tabindex="0"`, rowClass: (x) => (panel.shows('seats', x.id) ? 'dw-on' : ''),
    empty: () => (!pcs.length ? 'No computers yet. Add one under Devices.' : 'No computers match.'), redraw: () => fill(),
  });
  const build = () => {
    const [computers, needs, work, log] = [has('seats.view'), seesAny(), seesJobs(), has('activity.view')];
    const side = (work ? sec('run', 'Running now') : '') + (log ? sec('news', 'Recent activity') : '');
    box.innerHTML = (computers ? `<section class="hm-sec"><header><h2>Device health</h2><p>Click a color to see only those computers.</p></header><div class="hm-band" data-hm="band">${STATES.map(([t, w]) => `<button type="button" class="${t}" data-hm-pick="${t}" aria-label="${w}" data-tip="${w}" hidden></button>`).join('')}</div>`
      + `<div class="hm-key" data-hm="key">${STATES.map(([t, w]) => `<button type="button" class="${t}" data-hm-pick="${t}"><i></i><b></b>${w}</button>`).join('')}</div>`
      + '</section>' : '')
      + `<div class="hm-two${(computers || needs) && side ? '' : ' one'}">${computers || needs ? `<div class="hm-main">${needs ? sec('needs', 'What needs you', 'Everything in the lab that is waiting for someone.') : ''}`
        + `${computers ? '<section class="hm-sec"><header><h2>Computers</h2><p>The worst first. Click one to open it.</p><span data-hm="chip"></span></header>'
        + '<div id="hm-fbar"></div><div class="gcard"><div class="gbar"><div id="hm-tools"></div><span id="hm-rows"></span></div><div class="table adt drows" id="hm-table"></div></div></section>' : ''}</div>` : ''}`
      + `${side ? `<div class="hm-side">${side}</div>` : ''}</div>`
      + (needs || side ? '' : '<p class="hm-none">Your roles do not include anything shown here.</p>');
    told = '';
    grid = computers ? makeGrid() : null;
    filter = computers ? R.filter.bar({ el: $('hm-fbar'), store: 'rabbidlab.overview', key: 'overview', grid: () => grid, noun: 'computers', rows: () => pcs, redraw: () => fill() }) : null;
  };
  const fill = () => {
    if (!grid) return;
    filter.draw();
    grid.tools($('hm-tools'), $('hm-rows'));
    grid.draw(shown().filter(filter.test()));
  };
  const drawComputers = () => {
    if (!grid) { drawNeeds(); return; }
    if (D.reading()) {
      R.skeleton($('hm-table'), 'rows', 6);
      drawNeeds();
      return;
    }
    pcs = read();
    if (picked && !shown().length) picked = '';
    STATES.forEach(([t], i) => {
      const n = pcs.filter((x) => x.tone === t).length;
      const [bar, key] = [part('band').children[i], part('key').children[i]];
      bar.style.setProperty('flex-grow', n);
      bar.hidden = !n;
      bar.classList.toggle('dim', !!WORD[picked] && picked !== t);
      key.querySelector('b').textContent = n;
      key.disabled = !n;
      key.setAttribute('aria-pressed', String(picked === t));
    });
    const word = WORD[picked] || ISSUES[picked]?.name;
    part('chip').innerHTML = word ? `<button type="button" class="hm-chip" data-hm-pick="${picked}" aria-label="Show all computers">${word}${svg('x')}</button>` : '';
    drawNeeds();
    fill();
  };

  // --- What needs you: a line for each thing that is wrong or waiting, by the part of the lab it is in ---
  const AREAS = {
    alerts: { name: 'Alerts', icon: 'bell', tone: 'bad', title: 'Not acknowledged', about: 'Nobody has said they are on these yet', see: 'See alerts', can: () => R.alerts.can(), read: () => R.alerts.waiting()?.map((f) => f.kind.name) },
    domain: { name: 'Domain health', icon: 'shield', tone: 'bad', title: 'Checks failed', about: 'Settings that leave the domain open to attack', see: 'See checks', can: () => has('ad.view'), read: () => { const xs = R.failedChecks(); return xs && xs.map((s) => s.name); } },
    network: { name: 'Network', icon: 'radar', tone: 'warn', title: 'New devices', about: 'On your network for the first time', see: 'See devices', can: () => has('network.view'),
      read: () => { const n = R.networkNow(); return n && (n.devices.length ? n.devices.filter((d) => d.isNew).map(R.networkParts.name) : null); } },
  };
  const seesAny = () => has('seats.view') || Object.values(AREAS).some((a) => a.can());
  let told = ''; // the lines as they were last drawn
  const line = (o) => `<div class="hm-row${o.on ? ' on' : ''}"><button type="button" class="hm-line" ${o.attr}><i class="${o.tone}">${svg(o.icon)}</i><b>${o.n}</b><span><b>${o.title}</b><small>${o.about}</small></span><em>${esc(o.who)}</em></button>${o.button}</div>`;
  const fine = (text) => `<p class="hm-fine"><i>${svg('check')}</i><span>${text}</span></p>`;
  // The button that fixes a problem on these computers; none when this person can't.
  const fixButton = (k, on, main = '') => {
    const { fix } = ISSUES[k];
    const can = mine(k, on);
    if (!can.length) return '';
    // While its job runs, the button says how far it is.
    const busy = fix.kind ? jobs.work.filter((w) => w.kind === fix.kind && (!fix.pick || w.pick === fix.pick)) : [];
    const left = can.filter((c) => !busy.some((w) => w.left.includes(c.id)) && !(k === 'down' && D.hooks.waking(c)));
    if (left.length) return `<button type="button" class="small${main}" data-hm-fix="${k}" data-on="${esc(left.map((c) => c.id).join())}">${fix.label}</button>`;
    const of = busy.filter((w) => can.some((c) => w.left.includes(c.id)));
    const [done, all] = ['done', 'of'].map((x) => of.reduce((n, w) => n + w[x], 0));
    const runs = k === 'down' || of.some((w) => w.running);
    return `<button type="button" class="small" disabled>${runs ? '<i class="hm-spin"></i>' : ''}${k === 'down' ? 'Waking' : runs || done ? `${done} of ${all} done` : 'Queued'}</button>`;
  };
  const button = (k, on) => (k === 'failed' ? '<button type="button" class="small" data-hm-queue>See jobs</button>' : fixButton(k, on) || `<button type="button" class="small" data-hm-see="${k}">See computers</button>`);
  const having = (k) => pcs.filter((x) => x.wrong.includes(k)).map((x) => x.c);
  const wrongLines = () => {
    if (D.reading()) return '<p class="hm-fine"><i class="sk"></i><span class="sk"></span></p>';
    if (!pcs.length) return '<p class="hm-fine"><span>No computers yet.</span></p>';
    const all = Object.keys(ISSUES).filter((k) => k !== 'failed' || seesJobs());
    const wrong = all.filter((k) => having(k).length);
    if (!wrong.length) return fine('Nothing needs doing.');
    const none = all.filter((k) => !wrong.includes(k)).map((k) => ISSUES[k].none);
    return wrong.map((k) => { const [on, i] = [having(k), ISSUES[k]]; return line({ ...i, title: i.name, n: on.length, who: names(on.map((c) => c.computer)), attr: `data-hm-pick="${k}" aria-pressed="${picked === k}"`, on: picked === k, button: button(k, on) }); }).join('')
      + (none.length ? fine(`No ${list(none, 'or')}.`) : '');
  };
  const areaLines = (id) => {
    const a = AREAS[id];
    const xs = a.read();
    if (!xs) return '<p class="hm-fine"><i class="sk"></i><span class="sk"></span></p>';
    return xs.length ? line({ ...a, n: xs.length, who: names([...new Set(xs)]), attr: `data-hm-area="${id}"`, on: panel.shows('byday', id), button: `<button type="button" class="small" data-hm-area="${id}">${a.see}</button>` }) : fine('Nothing is waiting.');
  };
  const drawNeeds = () => {
    R.byday.draw();
    const el = part('needs');
    if (!el) return;
    const area = (name, html) => `<div class="hm-area"><h3>${name}</h3><div>${html}</div></div>`;
    // An area that isn't set up has nothing to say.
    const html = (has('seats.view') ? area('Computers', wrongLines()) : '') + Object.keys(AREAS).filter((id) => AREAS[id].can() && AREAS[id].read() !== null).map((id) => area(AREAS[id].name, areaLines(id))).join('');
    if (html === told) return;
    told = html;
    // Whoever is on a line with the keyboard stays on it.
    const at = [...el.querySelectorAll('button')].indexOf(document.activeElement);
    el.innerHTML = html;
    el.classList.toggle('big', [...el.querySelectorAll('.hm-line > b')].some((b) => b.textContent.length > 2));
    if (at >= 0) el.querySelectorAll('button')[at]?.focus();
  };

  const mark = () => $('hm-table')?.querySelectorAll('[data-hm-pc]').forEach((el) => el.classList.toggle('dw-on', panel.shows('seats', el.dataset.hmPc)));
  panel.el.addEventListener('close', () => { mark(); if (onPage()) drawNeeds(); });
  const open = (id) => { D.open(id); mark(); };

  // --- Running now: the ring over every computer of the running jobs, and each job ---
  const RUN = [['done', 'Done'], ['running', 'Running'], ['queued', 'Queued'], ['failed', 'Failed']];
  const ROUND = 2 * Math.PI * 52;
  const all = (j) => j.done + j.running + j.queued + j.failed;
  const drawJobs = () => {
    const el = part('run');
    if (!el) return;
    if (!jobs.running.length) {
      el.innerHTML = '<p class="hm-none">No jobs are running.</p>';
      return;
    }
    if (!el.querySelector('.hm-ring')) {
      el.innerHTML = `<div class="hm-ring"><div><svg viewBox="0 0 130 130" aria-hidden="true">${RUN.map(([t]) => `<circle class="${t}" cx="65" cy="65" r="52"/>`).join('')}</svg><p><b></b><span>done</span></p></div>`
        + `<ul>${RUN.map(([t, w]) => `<li class="${t}"><i></i><span>${w}</span><b></b></li>`).join('')}</ul></div><div class="hm-jobs"></div>`;
    }
    const of = jobs.running.reduce((n, j) => n + all(j), 0);
    let at = 0;
    RUN.forEach(([t], i) => {
      const n = jobs.running.reduce((sum, j) => sum + j[t], 0);
      const c = el.querySelectorAll('circle')[i];
      const len = (n / of) * ROUND;
      c.style.setProperty('stroke-dasharray', `${Math.max(0, len - (n && n < of ? 2 : 0))} ${ROUND}`);
      c.style.setProperty('stroke-dashoffset', -at);
      c.style.setProperty('opacity', n ? 1 : 0);
      at += len;
      el.querySelectorAll('.hm-ring li b')[i].textContent = n;
    });
    el.querySelector('.hm-ring p b').textContent = `${jobs.running.reduce((n, j) => n + j.done, 0)} of ${of}`;
    const list = jobs.running.slice(0, 6).map((j) => `<button type="button" data-hm-job="${esc(j.id)}"><i class="hm-spin"></i><span>${esc(j.name)}</span><b>${j.done} of ${all(j)}</b></button>`).join('')
      + (jobs.running.length > 6 ? `<a href="#queue">${many(jobs.running.length - 6, 'more job')}</a>` : '');
    if (el.lastElementChild.innerHTML !== list) el.lastElementChild.innerHTML = list;
  };

  // --- Recent activity ---
  let news = null;
  const at = (iso) => { const d = new Date(iso); return d.toDateString() === new Date().toDateString() ? d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : d.toLocaleDateString([], { month: 'short', day: 'numeric' }); };
  const drawNews = () => {
    if (!part('news') || !news) return;
    part('news').innerHTML = news.length ? news.map((e) => `<a class="hm-news" href="#settings/activity"><i class="${e.result === 'ok' ? '' : e.result === 'warning' ? 'warn' : 'bad'}">${svg(R.activityKinds[R.activityKind(e.area)][1])}</i>`
      + `<span><b>${esc(e.title)}</b><small>${esc(e.by)}</small></span><time>${esc(at(e.at))}</time></a>`).join('') : '<p class="hm-none">No activity yet.</p>';
  };

  // --- Reading ---
  const readJobs = () => get('/api/queue/now');
  const readNews = () => get('/api/activity/find?count=6').then((a) => a.entries);
  const gotJobs = (got) => { jobs = got; drawJobs(); drawComputers(); };
  const again = () => readJobs().then(gotJobs, () => {});
  // What was just sent shows on its button right away.
  $('run-dialog').addEventListener('close', () => { if (onPage() && seesJobs()) again(); });
  const gotNews = (got) => { news = got; drawNews(); };
  live({ page: () => onPage() && seesJobs(), every: () => (jobs.running.length ? 4000 : 15000), read: readJobs, now: () => jobs, draw: gotJobs });
  live({ page: () => onPage() && has('activity.view'), every: 30000, read: readNews, now: () => news, draw: gotNews });
  for (const e of ['computers', 'groups']) document.addEventListener(`rabbidlab:${e}`, () => { if (onPage()) drawComputers(); });
  for (const e of ['alerts', 'domain', 'network']) document.addEventListener(`rabbidlab:${e}`, () => { if (onPage()) drawNeeds(); });
  let built = ''; // the roles the page was built for
  const show = () => {
    if (!onPage()) return;
    const roles = `${has('seats.view')} ${seesAny()} ${seesJobs()} ${has('activity.view')}`;
    if (built !== roles) { build(); built = roles; }
    drawComputers();
    if (has('seats.view') && !R.groups.list().length) R.groups.load().then(drawComputers, () => {});
    if (seesJobs()) again();
    if (has('activity.view')) readNews().then(gotNews, () => {});
  };
  document.addEventListener('rabbidlab:show', show);

  const runFix = (b) => { const [k, ids] = [b.dataset.hmFix, b.dataset.on.split(',')]; ISSUES[k].fix.run(mine(k, having(k).filter((c) => ids.includes(c.id)))); };
  // For what opens from the side (byday.js): the computer an alert's title names, and the button that fixes a problem on the ones that still have it.
  R.overview = { draw: drawNeeds, computerOf: (f) => { const said = f.title.split(' '); return D.computers().find((c) => said.includes(c.computer)); }, fix: (k, on) => fixButton(k, having(k).filter((c) => on.includes(c)), ' primary') };
  panel.el.addEventListener('click', (e) => { const b = panel.is('byday') && e.target.closest('[data-hm-fix]'); if (b) runFix(b); });
  box.addEventListener('click', (e) => {
    const on = (name) => e.target.closest(`[data-hm-${name}]`);
    const pick = on('pick')?.dataset.hmPick;
    if (pick) { picked = picked === pick ? '' : pick; drawComputers(); return; }
    if (on('see')) { picked = on('see').dataset.hmSee; drawComputers(); $('hm-fbar').scrollIntoView({ block: 'center', behavior: 'smooth' }); return; }
    if (on('fix')) { runFix(on('fix')); return; }
    if (on('queue')) { location.hash = '#queue'; return; }
    if (on('area')) { R.byday.toggle(on('area').dataset.hmArea); return; }
    if (on('job')) { R.queue.open(on('job').dataset.hmJob); return; }
    if (on('pc')) open(on('pc').dataset.hmPc);
  });
  box.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-hm-pc]')) open(e.target.dataset.hmPc); });
})();
