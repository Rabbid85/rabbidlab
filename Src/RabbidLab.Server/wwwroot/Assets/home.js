// Overview: how the computers stand in one bar, how many need each thing done, the computers themselves, the jobs running now (Queue.cs) and what was done last. The bar's colours and the problems filter the list.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, get, live, since, many, panel } = R;
  const D = R.devices;
  const box = $('hm');
  const onPage = () => R.where()[0] === 'overview';
  const seesJobs = () => 'ad.view jobs.view jobs.manage seats.actions seats.installs seats.scripts.run seats.scripts.edit seats.workflows'.split(' ').some(has);

  // --- What is wrong with a computer ---
  let jobs = { running: [], failed: [] };
  const view = (k) => D.views.find((v) => v?.[0] === k)[2];
  const [updates, restart, disk] = ['updates', 'restart', 'disk'].map(view);
  const off = (c) => D.stateOf(c) === 'offline';
  // Tone, icon, name, whether a computer has it, and its name for one computer when that is another.
  const ISSUES = {
    down: ['bad', 'server', 'Servers offline', (c) => c.winServer && off(c), 'Server offline'],
    disk: ['bad', 'disk', 'Disks almost full', disk, 'Disk almost full'],
    antivirus: ['bad', 'shield', 'Antivirus off', (c) => c.inventory?.antivirus === false],
    failed: ['bad', 'alert', 'Jobs failed', (c) => jobs.failed.includes(c.id), 'Job failed'],
    updates: ['warn', 'download', 'Updates missing', updates],
    restart: ['warn', 'restart', 'Restart needed', restart],
    bitlocker: ['warn', 'lock', 'BitLocker off', (c) => !c.winServer && c.inventory?.bitLocker === false],
    waiting: ['warn', 'user-check', 'Waiting for approval', (c) => D.stateOf(c) === 'waiting'],
  };
  const STATES = [['bad', 'Problem'], ['warn', 'Needs attention'], ['ok', 'Healthy'], ['off', 'Offline']];
  const WORD = Object.fromEntries(STATES);
  const RANK = { bad: 0, warn: 1, off: 2, ok: 3 };
  // Every computer with its problems. One waiting for approval has only that.
  const read = () => D.computers().filter((c) => D.stateOf(c) !== 'rejected').map((c) => {
    const wrong = c.approved ? Object.keys(ISSUES).filter((k) => ISSUES[k][3](c)) : ['waiting'];
    return { id: c.id, c, wrong, tone: wrong.some((k) => ISSUES[k][0] === 'bad') ? 'bad' : wrong.length ? 'warn' : off(c) ? 'off' : 'ok' };
  });
  const todo = (x) => x.wrong.map((k) => ISSUES[k][4] || ISSUES[k][2]).join(', ');
  const group = (x) => R.groups.name(x.c.group) || 'No group';

  // --- The page ---
  let pcs = [];
  let picked = ''; // a tone or a problem, shown as a chip beside Computers
  let grid = null;
  let filter = null;
  const part = (k) => box.querySelector(`[data-hm="${k}"]`);
  const sec = (name, title) => `<section class="hm-sec"><header><h2>${title}</h2></header><div data-hm="${name}"></div></section>`;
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
    const [computers, work, log] = [has('seats.view'), seesJobs(), has('activity.view')];
    const side = (work ? sec('run', 'Running now') : '') + (log ? sec('news', 'Recent activity') : '');
    box.innerHTML = (computers ? `<section class="hm-sec"><header><h2>Device health</h2></header><div class="hm-band" data-hm="band">${STATES.map(([t, w]) => `<button type="button" class="${t}" data-hm-pick="${t}" aria-label="${w}" data-tip="${w}" hidden></button>`).join('')}</div>`
      + `<div class="hm-key" data-hm="key">${STATES.map(([t, w]) => `<button type="button" class="${t}" data-hm-pick="${t}"><i></i><b></b>${w}</button>`).join('')}</div>`
      + `<div class="hm-issues" data-hm="issues">${Object.entries(ISSUES).map(([k, [tone, icon, label]]) => `<button type="button" data-hm-pick="${k}"><i class="${tone}">${svg(icon)}</i><b></b><span>${label}</span></button>`).join('')}</div></section>` : '')
      + `<div class="hm-two${computers && side ? '' : ' one'}">${computers ? '<section class="hm-sec"><header><h2>Computers</h2><span data-hm="chip"></span></header>'
        + '<div id="hm-fbar"></div><div class="gcard"><div class="gbar"><div id="hm-tools"></div><span id="hm-rows"></span></div><div class="table adt drows" id="hm-table"></div></div></section>' : ''}`
      + `${side ? `<div class="hm-side">${side}</div>` : ''}</div>`
      + (computers || side ? '' : '<p class="hm-none">Your roles do not include computers, jobs or the activity log.</p>');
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
    if (!grid) return;
    if (D.reading()) {
      R.skeleton($('hm-table'), 'rows', 6);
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
    Object.keys(ISSUES).forEach((k, i) => {
      const n = pcs.filter((x) => x.wrong.includes(k)).length;
      const b = part('issues').children[i];
      b.querySelector('b').textContent = n;
      b.disabled = !n;
      b.setAttribute('aria-pressed', String(picked === k));
    });
    const word = WORD[picked] || ISSUES[picked]?.[2];
    part('chip').innerHTML = word ? `<button type="button" class="hm-chip" data-hm-pick="${picked}" aria-label="Show all computers">${word}${svg('x')}</button>` : '';
    fill();
  };

  const mark = () => $('hm-table')?.querySelectorAll('[data-hm-pc]').forEach((el) => el.classList.toggle('dw-on', panel.shows('seats', el.dataset.hmPc)));
  panel.el.addEventListener('close', mark);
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
  const gotNews = (got) => { news = got; drawNews(); };
  live({ page: () => onPage() && seesJobs(), every: () => (jobs.running.length ? 4000 : 15000), read: readJobs, now: () => jobs, draw: gotJobs });
  live({ page: () => onPage() && has('activity.view'), every: 30000, read: readNews, now: () => news, draw: gotNews });
  document.addEventListener('rabbidlab:computers', () => { if (onPage()) drawComputers(); });
  document.addEventListener('rabbidlab:groups', () => { if (onPage()) drawComputers(); });
  let built = ''; // the roles the page was built for
  const show = () => {
    if (!onPage()) return;
    const mine = `${has('seats.view')} ${seesJobs()} ${has('activity.view')}`;
    if (built !== mine) { build(); built = mine; }
    drawComputers();
    if (has('seats.view') && !R.groups.list().length) R.groups.load().then(drawComputers, () => {});
    if (seesJobs()) readJobs().then(gotJobs, () => {});
    if (has('activity.view')) readNews().then(gotNews, () => {});
  };
  document.addEventListener('rabbidlab:show', show);

  box.addEventListener('click', (e) => {
    const on = (name) => e.target.closest(`[data-hm-${name}]`);
    const pick = on('pick')?.dataset.hmPick;
    if (pick) { picked = picked === pick ? '' : pick; drawComputers(); return; }
    if (on('job')) { R.queue.open(on('job').dataset.hmJob); return; }
    if (on('pc')) open(on('pc').dataset.hmPc);
  });
  box.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-hm-pc]')) open(e.target.dataset.hmPc); });
})();
