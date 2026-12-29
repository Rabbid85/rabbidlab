// Queue (Queue.cs), under Automation: every job for computers and people in one list: what is running, queued, failed, scheduled and finished. Status says where each one is and how far.
// One that failed has its error under it. A row opens the side panel with its steps, its computers and what each wrote. R.queue.open(id) opens a line from another page.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, BRAKE } = R;
  const NEEDS = 'ad.view jobs.view jobs.manage seats.actions seats.installs seats.scripts.run seats.scripts.edit seats.workflows'.split(' ');
  const sees = () => NEEDS.some(has);
  const onPage = () => R.where()[0] === 'queue';

  // --- Words ---

  const STATE = { running: ['Running', 'amber'], queued: ['Queued', 'amber'], failed: ['Failed', 'red'], scheduled: ['Scheduled', 'grey'], done: ['Completed', 'green'], stopped: ['Stopped', 'grey'], retried: ['Retried', 'grey'], skipped: ['Not run', 'grey'] };
  // What is under way first, then what failed, what runs next, and what has finished.
  const ORDER = { running: 0, queued: 1, failed: 2, scheduled: 3, done: 4, stopped: 4, retried: 4, skipped: 4 };
  const PEOPLE_ICON = { create: 'user-plus', person: 'user', offboard: 'user-off', delete: 'trash' };
  const ACTS = { now: ['play', 'Run now'], retry: ['restart', 'Retry'], resolve: ['check', 'Mark as resolved'], again: ['restart', 'Run again'], stop: ['x', 'Stop'], skip: ['x', 'Skip this run'], cancel: ['x', 'Cancel'] };
  const label = (r, a) => ACTS[a][1];
  const icon = (r) => (r.person ? PEOPLE_ICON[r.kind] || 'user' : r.kind === 'workflow' ? 'org' : R.jobs.icon(r.kind) || R.devices.jobIcon(r.kind) || 'history');
  const by = (r) => (r.by === 'Try again' ? 'Retry' : r.by);
  // A day and a time: Today, 2:00 AM, Yesterday, Tomorrow, or the date.
  const stamp = (iso) => {
    const at = new Date(iso);
    const days = Math.round((new Date(at).setHours(0, 0, 0, 0) - new Date().setHours(0, 0, 0, 0)) / 86400000);
    const day = { '-1': 'Yesterday', 0: 'Today', 1: 'Tomorrow' }[days] || at.toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric' });
    return `${day}, ${R.clock(iso)}`;
  };
  const day = (iso) => {
    const at = new Date(iso);
    const far = Math.abs(at - Date.now()) > 300 * 86400000;
    return at.toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric', ...(far ? { year: 'numeric' } : {}) });
  };
  const when = (r) => `${day(r.at)}, ${R.clock(r.at)}`;
  const lower = (s) => s.charAt(0).toLowerCase() + s.slice(1);
  const planned = (r) => (!r.schedule ? r.detail : lower(r.job ? R.jobs.whenWords(r.schedule) : R.devices.whenText({ when: 'schedule', ...r.schedule })));
  // After its status: how far it is, why it is queued, where it failed, or how often it runs.
  const detail = (r) => (r.state === 'scheduled' ? planned(r) : [r.detail, r.again && `tries again at ${R.clock(r.again)}`].filter(Boolean).join(', '));
  const status = (r) => { const more = detail(r); return `${STATE[r.state][0]}${!more ? '' : `${/^(on|at|by|automatically)\b/.test(more) ? ' ' : ', '}${more}`}`; };

  // --- What the page has read ---

  let rows = null; // /api/queue
  let shown = null; // /api/queue/<from>/<id>, for the line open in the side panel
  let openNext = ''; // a line to open once the page shows
  const picked = new Set();
  const outputs = {}; // 'device:client' -> what each step wrote there
  const wide = new Set(); // 'line:client' opened or closed by hand
  const rowOf = (id) => rows?.find((r) => r.id === id);
  const path = (id) => { const at = id.indexOf(':'); return [id.slice(0, at), id.slice(at + 1)]; };
  const url = (id) => { const [from, key] = path(id); return `/api/queue/${from}/${encodeURIComponent(key)}`; };

  // --- The list ---

  const MARK = { done: 'check', failed: 'x', stopped: 'x', retried: 'restart' };
  const wrap = (s) => `<span class="qu-w">${esc(s)}</span>`;
  // Under one that failed: what went wrong on the first computers, and after it what can be done about it, in words.
  const under = (r) => {
    if (r.state !== 'failed') return '';
    const lines = r.errors.map((e) => `${e.name ? `<b>${esc(e.name)}</b>` : ''}<span>${esc(e.text)}</span>`);
    if (r.moreErrors) lines.push(`<span>and ${count(r.moreErrors, 'more computer')}</span>`);
    const acts = r.can.map((a) => `<button type="button" class="linkish" data-qu-do="${a}">${label(r, a)}</button>`).join('');
    return `<div class="qu-under">${(lines.length ? lines : ['']).map((l, i, all) => `<div>${l}${i === all.length - 1 ? acts : ''}</div>`).join('')}</div>`;
  };
  const grid = R.grid({
    el: $('qu-table'), key: 'queue', sort: null, group: { on: false, keys: [] }, picked: () => picked.size,
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-qu-tick-all aria-label="Select all"></label>',
      cell: (r) => `<label class="tk"><input type="checkbox" data-qu-tick="${esc(r.id)}" aria-label="Select ${esc(r.name)}"${picked.has(r.id) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'name', label: 'Name', w: 210, fixed: true, get: (r) => r.name, cell: (r) => `<div class="qu-name"><i class="qu-sign ${r.state}">${MARK[r.state] ? svg(MARK[r.state]) : ''}</i><b>${esc(r.name)}</b></div>` },
      { key: 'state', label: 'Status', w: 340, on: true, filter: true, get: (r) => STATE[r.state][0], text: status, cell: (r) => `<span class="qu-st ${r.state}"><b>${STATE[r.state][0]}</b><span>${esc(detail(r))}</span></span>`,
        group: { key: (r) => r.state, rank: (r) => Object.keys(STATE).indexOf(r.state), head: (xs) => `<span class="ell">${STATE[xs[0].state][0]}</span>` } },
      { key: 'when', label: 'Date', w: 164, on: true, nofilter: true, get: (r) => new Date(r.at).getTime(), text: when, cell: (r) => wrap(when(r)), group: { key: (r) => day(r.at) } },
      { key: 'on', label: 'Runs on', w: 130, on: true, filter: true, get: (r) => r.on, cell: (r) => wrap(r.on) },
      { key: 'by', label: 'Started by', w: 140, on: true, filter: true, get: by, cell: (r) => wrap(by(r)) },
      { key: 'for', label: 'For', w: 110, filter: true, get: (r) => (r.person ? 'People' : 'Computers') },
    ],
    tail: { w: 30, cell: under },
    row: (r) => ` data-qu-row="${esc(r.id)}" tabindex="0"`,
    rowClass: (r) => `${r.state === 'failed' ? 'err' : ''}${picked.has(r.id) ? ' picked' : ''}${panel.shows('queue', r.id) ? ' dw-on' : ''}`,
    empty: () => (!rows ? 'Could not load the list.' : rows.length ? 'Nothing matches.' : 'Nothing has run yet, and nothing is scheduled.'),
    loading: () => !rows, redraw: () => draw(),
  });
  const filter = R.filter.bar({ el: $('qu-fbar'), store: 'rabbidlab.queue', key: 'queue', grid: () => grid, noun: 'entries', rows: () => rows || [], redraw: () => draw() });

  const drawCount = (n) => { $('rail-queue').textContent = n || ''; };
  const drawTop = () => {
    const of = (state) => rows.filter((r) => r.state === state).length;
    const today = new Date().toDateString();
    const running = of('running');
    $('qu-n-running').textContent = running;
    $('qu-n-queued').textContent = of('queued');
    $('qu-n-scheduled').textContent = of('scheduled');
    R.num($('qu-n-failed'), rows.filter((r) => r.state === 'failed' && new Date(r.at).toDateString() === today).length, true);
    drawCount(running + of('queued'));
  };
  const drawTicks = () => {
    R.grid.ticks($('qu-table'), 'quTick', picked);
    $('qu-act').disabled = !picked.size;
    $('qu-act').dataset.tip = picked.size ? '' : 'Select entries first';
    $('qu-act').querySelector('.cnt').hidden = !picked.size;
    $('qu-act').querySelector('.cnt').textContent = picked.size;
    grid.recount();
  };
  const draw = () => {
    if (!rows) return;
    drawTop();
    if (!onPage()) return;
    [...picked].forEach((id) => { if (!rowOf(id)) picked.delete(id); });
    filter.draw();
    grid.tools($('qu-tools'), $('qu-rows'));
    grid.draw(rows.filter(filter.test()));
    // The rings of what runs turn on where they were when the list is drawn again.
    $('qu-table').querySelectorAll('.qu-sign.running').forEach((el) => el.getAnimations().forEach((a) => { a.startTime = 0; }));
    drawTicks();
  };

  // --- Reading: the list, and the line open in the side panel ---

  const read = async () => {
    const id = panel.is('queue') ? panel.key : '';
    const [list, one] = await Promise.all([get('/api/queue'), id ? get(url(id)).catch(() => null) : null]);
    return { rows: list.rows, id, one };
  };
  const inOrder = (xs) => { const now = Date.now(); return xs.sort((a, b) => ORDER[a.state] - ORDER[b.state] || Math.abs(new Date(a.at) - now) - Math.abs(new Date(b.at) - now)); }; // nearest to now first
  const take = (got) => {
    rows = inOrder(got.rows);
    R.say('qu-problem', '');
    draw();
    if (!got.id || !panel.shows('queue', got.id)) return;
    if (got.one) { shown = got.one; drawPanel(got.id, true); } else panel.close();
  };
  const load = async () => {
    try {
      take(await read());
    } catch (e) {
      R.say('qu-problem', e.message);
      if (!rows) { rows = []; draw(); }
    }
  };
  // While it is open: often while something runs, less often when nothing does.
  R.live({ page: onPage, every: () => (rows?.some((r) => r.state === 'running') ? 3000 : 10000), read, now: () => ({ rows, id: panel.is('queue') ? panel.key : '', one: panel.is('queue') ? shown : null }),
    draw: take, areas: () => [$('qu-table')] });
  // On any other page: only the count beside Queue.
  let counted = null;
  const readCount = () => get('/api/queue/count');
  R.live({ page: () => sees() && !onPage(), every: 30000, read: readCount, now: () => counted, draw: (got) => { counted = got; drawCount(got.count); } });

  // --- The side panel ---

  // Nothing of one that is queued has started, its first step included.
  const stepsOf = (r) => shown.steps.map((s) => (r.state === 'queued' && s.state === 'running' ? { ...s, state: 'queued' } : s));
  const stepWord = (s, r) => (s.of > 1 && (s.done > 0 || !['waiting', 'queued', 'skipped'].includes(s.state)) ? `${s.done} of ${s.of}` : { done: 'Done', running: 'Running', failed: 'Failed', skipped: 'Not run', queued: 'Queued', waiting: r.state === 'scheduled' ? '' : 'Not started' }[s.state] || '');
  const stepLine = (s, r) => `<li class="${esc(s.state)}"><i>${MARK[s.state] ? svg(MARK[s.state]) : ''}</i><span class="two"><b>${esc(s.name)}</b>${s.note ? `<small>${esc(s.note)}</small>` : ''}`
    + `${s.text ? `<details class="qu-what"><summary>${esc(s.limits)}</summary><pre class="code-box">${esc(s.text)}</pre></details>` : ''}</span><small>${esc(stepWord(s, r))}</small></li>`;
  const PC = { waiting: 'Queued', running: 'Running', done: 'Completed', failed: 'Failed', refused: 'Rejected', noanswer: 'No response', cancelled: 'Cancelled', expired: 'Was off' };
  const bad = (c) => ['failed', 'refused', 'noanswer'].includes(c.state);
  const secs = (s) => (s < 60 ? `${Math.round(s * 10) / 10} s` : `${Math.floor(s / 60)} min ${Math.round(s % 60)} s`);
  // What a computer wrote shows by itself for the first few that failed, or when there are only a few computers.
  const opened = (id, c, i) => c.steps.length > 0 && (wide.has(`${id}:${c.client}`) !== (shown.computers.length <= 3 || (bad(c) && i < 3)));
  const pcLine = (id, c, i) => {
    const pc = R.devices.computers()?.find((x) => x.id === c.client);
    const off = c.state === 'waiting' && pc && R.devices.stateOf(pc) === 'offline';
    const words = off ? 'Offline. It runs when the computer is back online' : c.problem || PC[c.state] || c.state;
    const on = opened(id, c, i);
    const wrote = on ? c.steps.map((s) => {
      const out = outputs[`${s.device}:${c.client}`];
      return `<p class="job-step"><b>${esc(s.title)}</b><small>${s.timedOut ? 'timed out' : `exit code ${s.exit ?? 'unknown'}`} · ${secs(s.seconds)}</small></p>${out ? `<pre class="code-box">${esc((out[s.i] || '').trim() || 'No output.')}</pre>` : ''}`;
    }).join('') : '';
    return `<div class="qu-pc${bad(c) ? ' bad' : ''}"><b>${esc(c.name)}</b><span>${esc(words)}</span>${c.steps.length ? `<button type="button" class="small" data-qu-out="${esc(c.client)}">${on ? 'Hide output' : 'Show output'}</button>` : ''}${wrote ? `<div>${wrote}</div>` : ''}</div>`;
  };
  const loadOutputs = (id) => {
    shown.computers.forEach((c, i) => {
      if (!opened(id, c, i)) return;
      for (const device of new Set(c.steps.map((s) => s.device))) {
        const key = `${device}:${c.client}`;
        // Each device job is read once for a computer, when it has written something.
        if (outputs[key]) continue;
        outputs[key] = [];
        get(`/api/devices/jobs/${device}/output/${encodeURIComponent(c.client)}`).then((got) => {
          outputs[key] = got.output;
          if (panel.shows('queue', id)) drawPanel(id, true);
        }).catch(() => { delete outputs[key]; });
      }
    });
  };
  const drawPanel = (id, again = false) => {
    const scroll = panel.body.scrollTop;
    const r = shown.row;
    const time = { running: 'Started', queued: 'Queued', scheduled: 'Runs' }[r.state] || 'Finished';
    const job = r.job && (r.person || has('jobs.view') || has('jobs.manage'));
    panel.body.innerHTML = head(icon(r), r.name, status(r))
      + `<div class="dw-bar">${r.can.map((a) => qa(`data-qu-do="${a}"`, ACTS[a][0], label(r, a))).join('')}${job ? qa('data-qu-job', 'history', 'Open job') : ''}`
      + `${r.workflow && (r.person || has('seats.workflows')) ? qa('data-qu-workflow', 'org', 'Open workflow') : ''}${r.person && r.user ? qa('data-qu-user', 'user', 'Open user') : ''}</div>`
      + strip([[r.person ? 'User' : 'Runs on', esc(r.on)], ['Started by', esc(by(r))], [time, esc(stamp(r.at))]])
      + (shown.about ? `<p class="dw-how">${esc(shown.about)}</p>` : '')
      + section('Steps', `<ol class="qu-steps">${stepsOf(r).map((s) => stepLine(s, r)).join('')}</ol>${shown.why && !shown.steps.some((s) => s.note?.includes(shown.why)) ? `<p class="jb-why">${svg('alert')}${esc(shown.why)}</p>` : ''}`)
      + (shown.computers.length ? section('Computers', `<div class="qu-pcs">${shown.computers.map((c, i) => pcLine(id, c, i)).join('')}</div>`) : '');
    if (again) panel.body.scrollTop = scroll;
    else panel.open('queue', id);
    loadOutputs(id);
    markRows();
  };
  const markRows = () => $('qu-table').querySelectorAll('[data-qu-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('queue', el.dataset.quRow)));
  panel.el.addEventListener('close', markRows);
  const openRow = async (id) => {
    if (panel.shows('queue', id)) { panel.close(); return; }
    try {
      shown = await get(url(id));
      drawPanel(id);
    } catch (e) {
      oops(e);
    }
  };

  // --- Doing things ---

  const call = (r, a) => {
    const [from, key] = path(r.id);
    if (r.person) return `/api/people/plans/${key.split('~')[0]}/${a === 'cancel' || a === 'resolve' ? a : 'run'}`;
    if (a === 'cancel' || a === 'stop') {
      return { run: `/api/queue/run/${key}/stop`, device: `/api/devices/jobs/${key}/cancel`, job: `/api/queue/job/${key}/skip` }[from];
    }
    if (from === 'job') return a === 'skip' ? `/api/queue/job/${key}/skip` : `/api/jobs/${key}/run`;
    return `/api/queue/${from}/${key}/${a}`;
  };
  const TOLD = { now: 'started.', retry: 'started again.', again: 'started again.', resolve: 'marked as resolved.', stop: 'stopped.', cancel: 'cancelled.', skip: 'skips its next run.' };
  // One line done: what came back, or null when it was turned down. More than a few computers come back with how many, to be typed.
  const once = async (r, a, typed = 0) => {
    try {
      return await send(call(r, a), { count: typed || r.erases || null }) || {};
    } catch (e) {
      if (e.answer?.count && !typed) sure(`${label(r, a)}: ${r.name}`, e.message, label(r, a), () => run([r], a, e.answer.count), { type: String(e.answer.count) });
      else oops(e);
      return null;
    }
  };
  const run = async (list, a, typed = 0) => {
    const done = [];
    for (const r of list) {
      const got = await once(r, a, typed);
      if (got) done.push([r, got]);
    }
    if (done.length) {
      const [[r, got]] = done;
      const wrong = got.state === 'failed' ? got.problem || got.steps?.find((s) => s.state === 'failed')?.detail || '' : null;
      if (done.length > 1) toast(`${count(done.length, 'entry', 'entries')} ${TOLD[a]}`);
      else if (wrong !== null) toast(`${r.name} failed.`, wrong, { tone: 'warn' });
      else toast(`${r.name} ${r.person && ['now', 'retry'].includes(a) ? 'completed.' : TOLD[a]}`, r.person ? r.on : a === 'retry' ? 'Only on what failed.' : r.on);
      if (done.some(([x]) => x.person)) {
        R.offboard.load();
        R.forget();
        document.dispatchEvent(new CustomEvent('rabbidlab:undone')); // the Users list reads again
      }
      picked.clear();
      // A run that started is what the panel shows next.
      if (done.length === 1 && got.id && panel.is('queue')) { shown = null; panel.close(); await load(); if (rowOf(got.id)) openRow(got.id); return; }
    }
    await load();
  };
  // Anything that erases, ends work under way, or does something to a person asks first.
  const act = (list, a) => {
    if (!list.length) return;
    const one = list.length === 1 ? list[0] : null;
    const name = one ? one.name : count(list.length, 'entry', 'entries');
    const go = () => run(list, a);
    const erases = ['now', 'retry', 'again'].includes(a) ? list.reduce((n, r) => n + r.erases, 0) : 0;
    const people = list.some((r) => r.person);
    if (erases) sure(`Run ${name}?`, `It reimages ${count(erases, 'computer')}, and erases their disks.`, 'Run now', go, { type: erases > BRAKE ? String(erases) : '' });
    else if (a === 'stop') sure(`Stop ${name}?`, 'A computer that has started a step finishes it. No more steps run after that.', 'Stop', go);
    else if (a === 'cancel' && people) sure(`Cancel ${name}${one ? ` for ${one.on}` : ''}?`, `${one ? 'This job and the ones after it do' : 'They and the jobs after them do'} not run. What has already been done stays as it is.`, one ? 'Cancel job' : 'Cancel jobs', go);
    else if (a === 'cancel') sure(`Cancel ${name}?`, one?.id.startsWith('job:') ? 'The job runs once, so it is turned off. You can turn it on again in Jobs.' : 'It does not run.', 'Cancel job', go);
    else if (people && ['now', 'retry'].includes(a)) sure(`Run ${name} now${one ? ` for ${one.on}` : ''}?`, one ? `It was set for ${stamp(one.at)}. It runs with your permissions.` : 'They run with your permissions.', 'Run now', go);
    else if (a === 'again') sure(`Run ${name} again?`, one ? `On ${one.on}.` : 'Each runs on the same computers.', 'Run again', go, { safe: true });
    else go();
  };

  // --- Clicks ---

  $('qu-table').addEventListener('click', (e) => {
    if (R.grid.tick(e, $('qu-table'), 'quTick', picked)) { drawTicks(); return; }
    if (e.target.closest('.tk')) return;
    const row = e.target.closest('[data-qu-row]');
    const doing = e.target.closest('[data-qu-do]');
    if (doing) { act([rowOf(row.dataset.quRow)], doing.dataset.quDo); return; }
    if (row) openRow(row.dataset.quRow);
  });
  $('qu-table').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-qu-row]')) openRow(e.target.dataset.quRow); });
  $('qu-act').addEventListener('click', () => {
    const list = rows.filter((r) => picked.has(r.id));
    const can = (a) => list.filter((r) => r.can.includes(a));
    R.actions.open($('qu-act'), {
      items: Object.keys(ACTS).filter((a) => can(a).length).map((a) => ({ act: a, icon: ACTS[a][0], label: ACTS[a][1], hint: String(can(a).length) })),
      pick: (a) => act(can(a), a),
    });
  });
  panel.body.addEventListener('click', (e) => {
    if (!panel.is('queue') || !shown) return;
    const doing = e.target.closest('[data-qu-do]');
    const out = e.target.closest('[data-qu-out]');
    if (doing) act([shown.row], doing.dataset.quDo);
    else if (e.target.closest('[data-qu-job]')) R.jobs.open(shown.row.job);
    else if (e.target.closest('[data-qu-workflow]')) (shown.row.person ? R.flows : R.workflows).show(shown.row.workflow);
    else if (e.target.closest('[data-qu-user]')) R.adOpenUser(shown.row.user);
    else if (out) {
      const key = `${panel.key}:${out.dataset.quOut}`;
      if (!wide.delete(key)) wide.add(key);
      drawPanel(panel.key, true);
    }
  });

  // --- When it shows, and from other pages ---

  document.addEventListener('rabbidlab:show', async (e) => {
    if (e.detail[0] !== 'queue') return;
    if (!rows) R.skeleton($('qu-table'), 'rows', 8);
    else draw();
    await load();
    const id = openNext;
    openNext = '';
    if (id && onPage()) openRow(id);
  });
  // Something was scheduled or undone elsewhere.
  ['rabbidlab:queue', 'rabbidlab:undone'].forEach((name) => document.addEventListener(name, () => { if (onPage()) load(); else if (sees()) readCount().then((got) => drawCount(got.count)).catch(() => {}); }));
  document.addEventListener('rabbidlab:me', () => { if (sees() && !onPage()) readCount().then((got) => { counted = got; drawCount(got.count); }).catch(() => {}); });
  R.queue = { open: (id) => { openNext = id; location.hash = '#queue'; }, icon };

  // On Overview (home-pages.js).
  R.homePart('queue', {
    group: 'Automation', title: 'Queue', icon: 'list', about: 'What is running, waiting and done', can: sees, open: ['Queue', '#queue'],
    cols: ['Job', 'Status', 'Runs on', 'Date'], none: 'Nothing has run yet, and nothing is scheduled.', every: 10000, read: () => get('/api/queue').then((got) => got.rows),
    rows: (got) => inOrder([...got]).map((r) => ({ id: r.id, tone: r.state === 'failed' ? 'bad' : ['running', 'queued'].includes(r.state) ? 'warn' : '', icon: icon(r), name: r.name, v: [status(r), r.on, { at: r.at }] })),
    go: (id) => R.queue.open(id),
  });
})();
