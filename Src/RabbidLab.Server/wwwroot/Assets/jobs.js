// Jobs (Jobs.cs, JobSchedule.cs, JobRuns.cs), under Automation, in two tabs: Scheduled (#jobs) and Run history (#jobs/history), everything run on computers, which devices.js
// keeps and draws (D.home.history). Scheduled is every job in the app's own list, grouped by what each does first; a row opens the side panel
// with Edit, Run now, Turn on or off, its steps, its runs and what happens when something goes wrong. #jobs/new and #jobs/<id> are a job's own page: five numbered parts,
// and at the side the computers it runs on and a run step by step. Software's Install on computers… is the same page at #seats/install, with Software in the place of Steps,
// Scripts' Run scripts is it at #scripts/run, with Scripts in the place of Steps, and Imaging's Reimage computers is it at #imaging/reimage, with a setup.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, none, badge, listed, BRAKE } = R;

  // --- Words ---

  // What a step can do: its group in Add a step, its picture, its name, and what it does.
  const KINDS = {
    script: { group: 'Scripts', icon: 'code', name: 'Run a script' },
    workflow: { group: 'Workflows', icon: 'org', name: 'Run a workflow' },
    scan: { group: 'Network', icon: 'radar', name: 'Scan the network', about: 'Ranges you choose from this server’s networks and Active Directory sites, or type in. It runs on this server.' },
    updates: { group: 'Devices', icon: 'updates', name: 'Install Windows updates', about: 'Every missing update, antivirus definitions too. Feature updates and optional drivers stay out. It does not restart.' },
    restart: { group: 'Devices', icon: 'restart', name: 'Restart', about: 'Whoever is signed in gets 5 minutes’ warning.' },
    shutdown: { group: 'Devices', icon: 'power', name: 'Shut down', about: 'Whoever is signed in gets 5 minutes’ warning.' },
    install: { group: 'Devices', icon: 'box', name: 'Install software', about: 'A package from Software, for every user of the computer.' },
    swgroup: { group: 'Devices', icon: 'folder', name: 'Install a software group', about: 'The packages of a software group, in its order, for every user of the computer.' },
    gpupdate: { group: 'Devices', icon: 'policy', name: 'Refresh Group Policy', about: 'gpupdate /force for the computer and everyone signed in.' },
    message: { group: 'Devices', icon: 'message', name: 'Send a message', about: 'A message on the screen of everyone signed in, for up to an hour.' },
    wake: { group: 'Devices', icon: 'wake', name: 'Wake computers up', about: 'Wake-on-LAN, from this server or a computer on the same network. Put it before the steps the computers run.' },
    bitlocker: { group: 'Devices', icon: 'lock', name: 'Turn on BitLocker', about: 'Encrypts the system drive with its TPM. The recovery key is kept in Active Directory, on the computer object.' },
    power: { group: 'Devices', icon: 'plug', name: 'Set the power plan', about: 'Balanced and never sleeping while plugged in, or High performance.' },
    apps: { group: 'Devices', icon: 'trash', name: 'Remove built-in apps', about: 'Games and consumer apps, or everything but the Store and system apps, for every user.' },
    reimage: { group: 'Devices', icon: 'disk', name: 'Reimage', about: 'Erases the disk, puts Windows on it and runs a setup from Imaging.' },
  };
  const GROUPS = ['Scripts', 'Workflows', 'Network', 'Devices'];
  const ON_SERVER = ['scan', 'wake'];
  const onComputers = (kind) => !ON_SERVER.includes(kind);
  // A job works on computers unless it only scans the network. One with no steps yet shows its computers too.
  const usesComputers = (job) => !job.steps.length || job.steps.some((s) => s.kind !== 'scan');
  const reimageOf = (job) => job.steps.find((s) => s.kind === 'reimage');

  const WHEN = [['hand', 'Only when someone selects Run now'], ['now', 'Once, now'], ['once', 'Once, at a set time'], ['m5', 'Every 5 minutes'], ['m15', 'Every 15 minutes'], ['hour', 'Every hour'], ['day', 'Every day'],
    ['weekdays', 'Every weekday'], ['week', 'Every week'], ['month', 'Every month']];
  const TIMED = ['once', 'day', 'weekdays', 'week', 'month'];
  const repeats = (when) => !['hand', 'now', 'once'].includes(when);
  const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']; // 0 is Sunday, as the server keeps it
  const ordinal = (n) => `${n}${n % 10 === 1 && n !== 11 ? 'st' : n % 10 === 2 && n !== 12 ? 'nd' : n % 10 === 3 && n !== 13 ? 'rd' : 'th'}`;
  const MONTH_DAYS = [...Array.from({ length: 28 }, (_, i) => [String(i + 1), `The ${ordinal(i + 1)}`]), ['last', 'The last day'], ['2tue', 'The second Tuesday']];
  const ENDS = [['never', 'Never'], ['date', 'On a date'], ['count', 'After a number of runs']];
  const BUSY = [['skip', 'Skip this run'], ['queue', 'Queue this run after it']];
  const RETRY = [['0', 'Do not try again'], ['1', 'Try again once, 5 minutes later'], ['3', 'Try again 3 times, 5 minutes apart']];
  const FAILS = [['stop', 'Stop there'], ['goon', 'Run the rest']];
  const OFFLINE = [['wait', 'Run it when it comes back online'], ['skip', 'Skip it this time']];
  const ALERT = [['yes', 'Send the alert “A job fails”'], ['no', 'Send no alert']];
  // A Reimage step's settings (Installs.cs): what happens to user files, and to a computer someone is signed in to.
  const FILES = [['copy', 'Copy them to a shared folder first'], ['erase', 'Erase them']];
  const SIGNED = [['warn', 'Warn them, then start in 15 minutes'], ['skip', 'Skip that computer'], ['now', 'Start right away']];
  // What a Reimage step erases. files is the shared folder it copies to first, or nothing.
  const erasedWords = (step) => (step.set?.files ? `Windows and programs are erased. User files are copied to ${step.set.files[0].trim() || 'a shared folder'} first.` : 'Everything on the disk is erased: Windows, programs and user files.');
  const wordOf = (list, key) => list.find(([k]) => k === String(key))?.[1] || '';

  const timeOf = (hhmm) => {
    const [h, m] = (hhmm || '00:00').split(':').map(Number);
    return new Date(2000, 0, 1, h, m).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  };
  const dateOf = (ymd) => (ymd ? new Date(`${ymd}T12:00`).toLocaleDateString([], { month: 'short', day: 'numeric' }) : '');

  // When a job runs, in words: Every Sunday at 3:00 AM, until Jan 31.
  const whenWords = (j) => {
    const at = timeOf(j.at);
    const words = {
      hand: 'Only when someone selects Run now', now: 'Once, as it was saved', once: `Once, ${dateOf(j.date)} at ${at}`, m5: 'Every 5 minutes', m15: 'Every 15 minutes', hour: 'Every hour',
      day: `Every day at ${at}`, weekdays: `Every weekday at ${at}`, week: `Every ${DAYS[j.day]} at ${at}`,
      month: `Every month, on ${wordOf(MONTH_DAYS, j.monthDay).toLowerCase()}, at ${at}`,
    }[j.when] || '';
    if (!repeats(j.when) || j.ends === 'never') return words;
    return j.ends === 'date' ? `${words}, until ${dateOf(j.until)}` : `${words}, ${count(j.times, 'time')}`;
  };
  const stepsWords = (j) => j.steps.map((s) => s.title).join(' → ');

  // A time to come, from now: In 22 minutes, Today, 2:00 PM, Tomorrow, Sunday, or the date.
  const nextWords = (iso) => {
    const at = new Date(iso);
    const minutes = Math.round((at - Date.now()) / 60000);
    if (minutes < 1) return 'Now';
    if (minutes < 60) return `In ${count(minutes, 'minute')}`;
    const days = Math.round((new Date(at).setHours(0, 0, 0, 0) - new Date().setHours(0, 0, 0, 0)) / 86400000);
    const time = R.clock(iso);
    if (days === 0) return `Today, ${time}`;
    if (days === 1) return `Tomorrow, ${time}`;
    if (days < 7) return `${DAYS[at.getDay()]}, ${time}`;
    return `${at.toLocaleDateString([], { month: 'short', day: 'numeric' })}, ${time}`;
  };
  // A time gone: Today, 2:00 AM, Yesterday, or the date.
  const pastWords = (iso) => {
    const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(iso).setHours(0, 0, 0, 0)) / 86400000);
    const time = R.clock(iso);
    if (days === 0) return `Today, ${time}`;
    if (days === 1) return `Yesterday, ${time}`;
    return `${new Date(iso).toLocaleDateString([], { month: 'short', day: 'numeric' })}, ${time}`;
  };

  // --- What the page has read ---

  let data = null; // /api/jobs
  let catalog = null; // /api/jobs/catalog, for a job's own page
  let runsOf = { job: '', runs: null }; // /api/jobs/<id>/runs, for the job open in the side panel
  // The job on its own page: { job, named (a name was typed), adding (the Add list is open), was (its name before), el (the page it is drawn in),
  // install and back on Software's install page (the address Cancel goes to), run and back on the Run scripts page, find (what is typed in Add scripts) }
  let editing = null;
  const host = () => editing?.el || $('jb-edit');
  let openNext = ''; // a job just saved: its side panel opens once the list has it
  const picked = new Set();
  const runShown = new Map(); // a run in the side panel opened or closed by hand, so a redraw keeps it that way. The newest is open until it is closed.
  const onPage = () => R.where()[0] === 'jobs';
  const jobOf = (id) => data?.jobs.find((j) => j.id === id);
  const may = () => !!data?.canManage;

  // How a job is doing now: [word, badge tone].
  const statusOf = (j) => {
    if (!j.on) return ['Off', 'grey'];
    if (j.going) return j.going.doing || !j.going.waiting ? ['Running', 'amber jb-running'] : ['Waiting', 'amber'];
    if (!j.next && j.when !== 'hand') return ['Finished', 'grey'];
    return ['On', 'green'];
  };
  const resultOf = (j) => (j.going ? 'Running' : !j.last ? 'Never run' : j.last.state === 'failed' ? 'Failed' : 'Done');
  // When it runs next, in words; a job that only runs by hand is not scheduled.
  const nextText = (j) => (!j.on ? 'Turned off' : j.next ? nextWords(j.next) : j.when === 'hand' ? 'Not scheduled' : 'None');
  // A job that does nothing but scan the network has a window of its own (netjob.js) instead of the job page.
  const onlyScans = (j) => j.steps.length > 0 && j.steps.every((s) => s.kind === 'scan');
  const REPEATS = { hand: 'By hand', now: 'Once', once: 'Once', m5: 'Every few minutes', m15: 'Every few minutes', hour: 'Every hour', day: 'Every day', weekdays: 'Every day', week: 'Every week', month: 'Every month' };
  const whereWords = (j) => (j.computers === null ? (catalog ? `${catalog.server}, this server` : 'This server') : j.all || j.groups.length ? `${j.where} (${j.computers})` : j.where);

  // A run as a small bar and a few words. A run on computers counts them; one on this server only says how it went.
  const bar = (value, max, cls = '') => `<meter class="jb-bar${cls}" min="0" max="${max}" value="${value}"></meter>`;
  const runCell = (j) => {
    if (j.going) {
      const g = j.going;
      const words = g.waiting && !g.doing ? `Waiting for ${count(g.waiting, 'computer')} to connect` : `Running: ${g.step || 'starting'}`;
      return `<span class="jb-res">${bar(g.at, g.steps, ' run')}<span class="ell">${esc(words)}</span></span>`;
    }
    const last = j.last;
    if (!last) return '<span class="muted">Never run</span>';
    const failed = last.state === 'failed';
    let tally = 'Done';
    if (last.failed) tally = `${last.failed} failed`;
    else if (failed) tally = 'Failed';
    else if (last.of) tally = `${last.done} of ${last.of}`;
    const value = last.of ? last.done : failed ? 0 : 1;
    return `<span class="jb-res${failed ? ' bad' : ''}"${last.problem ? ` data-tip="${esc(last.problem)}"` : ''}>${bar(value, last.of || 1, failed ? ' bad' : '')}`
      + `<span class="ell">${esc(`${pastWords(last.finished || last.started)} · ${tally}`)}</span></span>`;
  };

  // --- The list ---

  const tick = (j) => `<label class="tk"><input type="checkbox" data-jb-tick="${esc(j.id)}" aria-label="Select ${esc(j.name)}"${picked.has(j.id) ? ' checked' : ''}></label>`;
  const grid = R.grid({
    el: $('jb-table'), key: 'jobs', sort: { key: 'next', dir: 1 }, group: { on: true, keys: ['kind'] },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-jb-tick-all aria-label="Select all"></label>', cell: tick },
    cols: [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (j) => j.name,
        cell: (j) => `<div class="who"><span class="pic">${svg(KINDS[j.steps[0]?.kind]?.icon || 'history')}</span><b class="ell">${esc(j.name)}</b></div>` },
      { key: 'kind', label: 'First step', w: 150, get: (j) => KINDS[j.steps[0]?.kind]?.group || '' },
      { key: 'steps', label: 'Steps', w: 220, on: true, get: (j) => stepsWords(j), cell: (j) => `<span class="ell">${esc(stepsWords(j))}</span>` },
      { key: 'where', label: 'Runs on', w: 160, on: true, get: (j) => whereWords(j) },
      { key: 'when', label: 'When', w: 190, on: true, get: (j) => whenWords(j), cell: (j) => `<span class="ell">${esc(whenWords(j))}</span>` },
      { key: 'repeats', label: 'Repeats', w: 140, get: (j) => REPEATS[j.when] || '' },
      { key: 'next', label: 'Next run', w: 150, on: true, get: (j) => (j.on && j.next ? new Date(j.next).getTime() : Number.MAX_SAFE_INTEGER), text: nextText,
        cell: (j) => (j.on && j.next ? `<span class="ell">${esc(nextWords(j.next))}</span>` : `<span class="muted">${esc(nextText(j))}</span>`) },
      { key: 'last', label: 'Last run', w: 220, on: true, get: (j) => (j.last ? new Date(j.last.started).getTime() : 0), text: (j) => (j.last ? pastWords(j.last.started) : 'Never run'), cell: runCell },
      { key: 'result', label: 'Result', w: 110, get: resultOf },
      { key: 'status', label: 'Status', w: 110, on: true, get: (j) => statusOf(j)[0], cell: (j) => badge(...statusOf(j)) },
      { key: 'alert', label: 'Failure alert', w: 170, get: (j) => (j.alert ? 'Sends an alert' : 'No alert') },
      { key: 'by', label: 'Changed by', w: 130, get: (j) => j.by || '' },
    ],
    row: (j) => ` data-jb-row="${esc(j.id)}" tabindex="0"`,
    rowClass: (j) => `${picked.has(j.id) ? 'picked' : ''}${panel.shows('job', j.id) ? ' dw-on' : ''}${j.on ? '' : ' off'}`,
    empty: () => (!data ? 'Could not load the list.' : data.jobs.length ? 'No jobs match.' : may() ? 'No jobs yet. Select New job to make one.' : 'No jobs yet.'),
    loading: () => !data, redraw: () => draw(),
  });
  // Which tab shows: Run history when asked for (#jobs/history), or for someone who may see what ran but not the jobs themselves.
  const seesJobs = () => has('jobs.view') || has('jobs.manage');
  const history = () => R.devices.home.history;
  const tabNow = () => (R.where()[2]?.[0] === 'history' || !seesJobs() ? 'history' : 'scheduled');
  const shownGrid = () => (tabNow() === 'history' ? history().grid() : grid);
  const filter = R.filter.bar({ el: $('jb-fbar'), store: 'rabbidlab.jobs', key: () => tabNow(), grid: shownGrid, noun: () => (tabNow() === 'history' ? 'runs' : 'jobs'),
    rows: () => (tabNow() === 'history' ? history().rows() : data?.jobs || []), redraw: () => draw() });

  const drawHero = () => {
    if (!data) return;
    const jobs = data.jobs;
    const failed = jobs.filter((j) => j.on && j.last?.state === 'failed').length;
    const soonest = jobs.filter((j) => j.on && j.next).sort((a, b) => new Date(a.next) - new Date(b.next))[0];
    let state = 'No jobs yet.';
    if (failed) state = `${count(failed, 'job')} failed ${failed === 1 ? 'its' : 'their'} last run.`;
    else if (soonest) state = `Next: ${soonest.name}, ${nextWords(soonest.next).toLowerCase()}.`;
    else if (jobs.length) state = 'Nothing is due.';
    $('jb-state').textContent = state;
    $('jb-n-all').textContent = jobs.length;
    $('jb-n-running').textContent = jobs.filter((j) => j.going && statusOf(j)[0] === 'Running').length;
    $('jb-n-failed').textContent = failed;
    $('jb-n-off').textContent = jobs.filter((j) => !j.on).length;
    $('rail-jobs').textContent = jobs.length || '';
  };
  const drawTicks = () => {
    R.grid.ticks($('jb-table'), 'jbTick', picked);
    $('jb-act').disabled = !picked.size;
    $('jb-act').dataset.tip = picked.size ? '' : 'Select jobs first';
    $('jb-act').querySelector('.cnt').hidden = !picked.size;
    $('jb-act').querySelector('.cnt').textContent = picked.size;
    grid.recount();
  };
  const drawTabs = () => {
    const tab = tabNow();
    $('jb-tabs').querySelectorAll('[data-jb-tab]').forEach((a) => (a.dataset.jbTab === tab ? a.setAttribute('aria-current', 'true') : a.removeAttribute('aria-current')));
    $('jb-t-scheduled').textContent = data ? data.jobs.length : '';
    $('jb-t-history').textContent = history()?.rows().length || '';
    $('jb-scheduled').hidden = tab !== 'scheduled';
    $('jb-history').hidden = tab !== 'history';
    // Someone who sees only what ran has no jobs to count in the banner.
    $('jb-hero').querySelector('.hero-row').hidden = !seesJobs();
    if (!seesJobs()) $('jb-state').textContent = 'What ran on computers, by hand, by a workflow or by a job.';
  };
  const draw = () => {
    drawHero();
    if (!onPage() || editing) return;
    drawTabs();
    filter.draw();
    if (tabNow() === 'history') {
      history().grid().tools($('jb-htools'), $('jb-hrows'));
      history().grid().draw(history().rows().filter(filter.test()));
      R.devices.mark?.();
      return;
    }
    [...picked].forEach((id) => { if (!jobOf(id)) picked.delete(id); });
    $('jb-new').hidden = !may();
    $('jb-act').hidden = !may();
    grid.tools($('jb-tools'), $('jb-rows'));
    grid.draw((data?.jobs || []).filter(filter.test()));
    drawTicks();
    if (panel.is('job')) {
      const j = jobOf(panel.key);
      if (j) openJob(j, true);
      else panel.close();
    }
  };

  // --- Reading ---

  // The jobs (when this person may see them), the open job's runs, and Run history when it shows. Run history is kept in devices.js, so what it was is kept here to see a change.
  let historySeen = '';
  const read = async () => {
    const d = seesJobs() ? await get('/api/jobs') : { jobs: [], canManage: false, seesDevices: true };
    const open = panel.is('job') ? panel.key : '';
    const runs = open && d.jobs.some((j) => j.id === open) ? await get(`/api/jobs/${open}/runs`) : null;
    if (tabNow() === 'history' && history().can()) await history().load();
    return { d, runs: { job: open, runs }, history: tabNow() === 'history' ? JSON.stringify(history().rows()) : historySeen };
  };
  const take = (got) => {
    data = got.d;
    runsOf = got.runs;
    historySeen = got.history;
    R.say('jb-problem', '');
    draw();
    document.dispatchEvent(new CustomEvent('rabbidlab:jobs')); // Network lists the scan jobs: it reads them again
    const saved = openNext && jobOf(openNext);
    if (saved && onPage() && !editing) {
      openNext = '';
      showJob(saved);
    }
  };
  const load = async () => {
    try {
      take(await read());
    } catch (e) {
      R.say('jb-problem', e.message);
      if (!data) { data = { jobs: [], canManage: false, seesDevices: false }; draw(); }
    }
  };
  // While the list is open: often while something runs, so its progress shows; less often when nothing does.
  const busy = () => (tabNow() === 'history' ? history().running() > 0 : !!data?.jobs.some((j) => j.going));
  R.live({ page: () => onPage() && !editing, every: () => (busy() ? 4000 : 15000), read, now: () => ({ d: data, runs: runsOf, history: historySeen }), draw: take,
    areas: () => [$('jb-table'), $('dv-jobs')] });
  // devices.js read Run history again (a run started, a job was cancelled).
  document.addEventListener('rabbidlab:devlist', (e) => { if (e.detail === 'history' && onPage() && !editing) draw(); });
  $('jb-tabs').addEventListener('click', (e) => {
    const a = e.target.closest('[data-jb-tab]');
    if (a) location.hash = a.dataset.jbTab === 'history' ? '#jobs/history' : '#jobs';
  });

  // --- The side panel ---

  const stepLine = (s) => `<li>${svg(KINDS[s.kind]?.icon || 'history')}<span>${esc(s.title)}</span></li>`;
  const STEP_STATE = { done: ['online', 'Done'], failed: ['bad', 'Failed'], running: ['run', 'Running'], waiting: ['offline', 'Not started'], skipped: ['offline', 'Not run'] };
  const runOf = (r, i) => {
    const b = r.brief;
    const who = b.by === 'Schedule' ? 'by the schedule' : b.by === 'Try again' ? `tried again (try ${b.try + 1})` : `by ${b.by}`;
    const tally = b.state === 'running' ? 'Running' : b.state === 'skipped' ? 'Skipped' : b.of ? `${b.done} of ${b.of}${b.failed ? `, ${b.failed} failed` : ''}${b.off ? `, ${b.off} off` : ''}` : b.state === 'failed' ? 'Failed' : 'Done';
    const tone = b.state === 'failed' ? ' bad' : b.state === 'running' ? ' run' : '';
    const steps = r.steps.map((s) => {
      const [cls, word] = STEP_STATE[s.state] || STEP_STATE.waiting;
      return `<li><span class="state ${cls}">${esc(word)}</span><span class="two"><b>${esc(s.title)}</b>${s.note ? `<small>${esc(s.note)}</small>` : ''}</span>`
        + `${s.device && data.seesDevices ? `<button type="button" class="small" data-jb-device="${esc(s.device)}">Each computer</button>` : ''}</li>`;
    }).join('');
    return `<details class="jb-run" data-jb-runid="${esc(b.id)}"${runShown.get(b.id) ?? i === 0 ? ' open' : ''}><summary><b>${esc(pastWords(b.started))}</b>`
      + `${bar(b.of ? b.done : b.state === 'done' ? 1 : 0, b.of || 1, tone)}<span>${esc(tally)}</span><small>${esc(who)}</small></summary>`
      + `${b.problem && b.state !== 'skipped' ? `<p class="jb-why">${svg('alert')}${esc(b.problem)}</p>` : b.state === 'skipped' ? `<p class="dw-how">${esc(b.problem || '')}</p>` : ''}`
      + `${b.again ? `<p class="dw-how">It is tried again ${esc(nextWords(b.again).toLowerCase())}.</p>` : ''}<ol class="jb-rsteps">${steps}</ol></details>`;
  };
  const openJob = (j, again = false) => {
    const scroll = panel.body.scrollTop;
    const [status, tone] = statusOf(j);
    const runs = runsOf.job === j.id ? runsOf.runs : null;
    const acts = !may() ? ''
      : `<div class="dw-bar">${R.editButton('data-jb-edit', j.canChange ? '' : 'Your roles cannot do every step of this job on every computer it runs on.')}`
        + (j.canChange ? qa('data-jb-runnow', 'play', 'Run now') + qa('data-jb-on', 'power', j.on ? 'Turn off' : 'Turn on') : '') + '</div>';
    const reimage = reimageOf(j);
    const wrong = [
      reimage && ['User files', reimage.set?.files ? `Copied to ${reimage.set.files[0]} first` : 'Erased'],
      reimage && ['If someone is signed in', wordOf(SIGNED, reimage.set?.signedin?.[0] || 'warn')],
      repeats(j.when) && ['If it is still running when it is due again', wordOf(BUSY, j.busy)],
      !reimage && ['If a run fails', wordOf(RETRY, j.retry)],
      j.computers !== null && ['If a step fails on a computer', wordOf(FAILS, j.fails)],
      j.computers !== null && ['If a computer is off', wordOf(OFFLINE, j.offline)],
      ['When a run fails', wordOf(ALERT, j.alert ? 'yes' : 'no')],
    ].filter(Boolean);
    panel.body.innerHTML = head(KINDS[j.steps[0]?.kind]?.icon || 'history', j.name, whenWords(j)) + acts
      + (j.about ? `<p class="dw-how">${esc(j.about)}</p>` : '')
      + strip([['Runs on', esc(whereWords(j))], ['When', esc(whenWords(j))], ['Next run', esc(nextText(j))], ['Status', badge(status, tone)]])
      + section('Steps', `<ol class="jb-plist">${j.steps.map(stepLine).join('')}</ol>`)
      + section(`Runs <small>${runs ? runs.length : ''}</small>`, runs === null ? '<div data-jb-skel></div>'
        : runs.length ? `<div class="jb-runs">${runs.map(runOf).join('')}</div><p class="dw-how">The newest 100 runs are kept, for up to 90 days.</p>` : none('Not run yet.'))
      + section('Settings', `<dl class="jb-dl">${wrong.map(([k, v]) => `<dt>${esc(k)}</dt><dd>${esc(v)}</dd>`).join('')}</dl>`)
      + `<p class="dw-how">${esc(`Saved by ${j.by || 'someone'} ${R.when(j.changed)}. It runs with what their roles allowed then.`)}</p>`;
    if (runs === null) R.skeleton(panel.body.querySelector('[data-jb-skel]'), 'rows', 3);
    if (again) panel.body.scrollTop = scroll;
    else panel.open('job', j.id);
    document.querySelectorAll('#jb-table [data-jb-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('job', el.dataset.jbRow)));
  };
  const showJob = async (j) => {
    if (runsOf.job !== j.id) runsOf = { job: j.id, runs: null };
    openJob(j);
    try {
      runsOf = { job: j.id, runs: await get(`/api/jobs/${j.id}/runs`) };
      if (panel.shows('job', j.id)) openJob(j, true);
    } catch (e) {
      oops(e);
    }
  };
  panel.body.addEventListener('toggle', (e) => {
    const run = e.target.closest?.('[data-jb-runid]');
    if (!run) return;
    runShown.set(run.dataset.jbRunid, run.open);
  }, true);
  panel.body.addEventListener('click', (e) => {
    if (!panel.is('job')) return;
    const j = jobOf(panel.key);
    if (!j) return;
    if (e.target.closest('[data-jb-edit]')) edit(j);
    else if (e.target.closest('[data-jb-runnow]')) runNow([j]);
    else if (e.target.closest('[data-jb-on]')) turnOn([j], !j.on);
    else if (e.target.closest('[data-jb-device]')) R.devices.openJob(e.target.closest('[data-jb-device]').dataset.jbDevice);
  });

  // --- Doing things to jobs ---

  // Jobs that reimage say what they erase before they go on; more than a few computers take typing how many.
  const askErase = (jobs, title, button, go) => {
    const erasing = jobs.filter((j) => j.erases);
    if (!erasing.length) { go(); return; }
    const n = erasing.reduce((sum, j) => sum + j.erases, 0);
    const lead = erasing.length === 1 ? `It reimages ${erasing[0].groups.length ? `${count(n, 'computer')}: ${erasing[0].where}` : erasing[0].where}. ${erasedWords(reimageOf(erasing[0]))}`
      : `${listed(erasing.map((j) => j.name))} reimage ${count(n, 'computer')}, and erase their disks.`;
    sure(title, lead, button, go, { type: n > BRAKE ? String(n) : '' });
  };
  const namesOf = (jobs) => (jobs.length === 1 ? jobs[0].name : count(jobs.length, 'job'));
  const runNow = (jobs) => askErase(jobs, `Run ${namesOf(jobs)} now?`, 'Run now', async () => {
    for (const j of jobs) {
      try {
        const r = await send(`/api/jobs/${j.id}/run`, { count: j.erases });
        if (r.state === 'failed') toast(`${j.name} did not run.`, r.problem || '', { tone: 'warn' });
        else toast(`${j.name} started.`, `${stepsWords(j)}, on ${whereWords(j)}.`);
      } catch (e) {
        oops(e);
      }
    }
    await load();
  });
  const turnOn = (jobs, on) => askErase(on ? jobs : [], `Turn on ${namesOf(jobs)}?`, 'Turn on', async () => {
    try {
      for (const j of jobs) await send(`/api/jobs/${j.id}/on`, { on, count: j.erases });
      toast(`${namesOf(jobs)} turned ${on ? 'on' : 'off'}.`, on ? 'It runs on its schedule again.' : 'It keeps its settings and does not run.');
    } catch (e) {
      oops(e);
    }
    await load();
  });
  // A copy starts turned off, so it runs only once someone turns it on.
  const copy = async (jobs) => {
    try {
      for (const j of jobs) {
        let name = `${j.name} (copy)`;
        for (let n = 2; data.jobs.some((x) => x.name.toLowerCase() === name.toLowerCase()); n++) name = `${j.name} (copy ${n})`;
        await send('/api/jobs', { ...formOf(j), id: null, name: name.slice(0, 80), on: false });
      }
      toast(jobs.length === 1 ? `${jobs[0].name} copied.` : `${count(jobs.length, 'job')} copied.`, 'The copy is turned off until you turn it on.');
    } catch (e) {
      oops(e);
    }
    picked.clear();
    await load();
  };
  const remove = (jobs) => {
    const who = jobs.length === 1 ? jobs[0].name : count(jobs.length, 'job');
    sure(`Delete ${who}?`, 'A run under way finishes. Their runs stay in the activity log and in Devices, Run history.', 'Delete', async () => {
      try {
        await send('/api/jobs/delete', { ids: jobs.map((j) => j.id) });
        if (jobs.some((j) => panel.shows('job', j.id))) panel.close();
        toast(`${who} deleted.`, 'Their runs stay in the activity log.');
      } catch (e) {
        oops(e);
      }
      picked.clear();
      await load();
    });
  };

  // Edit: a job that only scans the network opens its own window, wherever it was asked for; any other opens the job's page.
  const edit = (j) => {
    if (onlyScans(j)) R.netjob.open({ job: j, after: load });
    else location.hash = `#jobs/${j.id}`;
  };
  // A job's side panel from another page (Network's scan jobs): the list is read first if this page hasn't been.
  const show = async (id) => {
    if (!jobOf(id)) await load(); // made a moment ago, or this page hasn't read the list yet
    if (jobOf(id)) showJob(jobOf(id));
  };
  // For Network, which lists the jobs that scan it with these words and these actions.
  R.jobs = { whenWords, nextText, pastWords, statusOf, runCell, onlyScans, show, edit, runNow, turnOn, remove };

  $('jb-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('jb-table'), 'jbTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    if (e.target.closest('input, button, a')) return;
    const row = e.target.closest('[data-jb-row]');
    if (!row) return;
    if (panel.shows('job', row.dataset.jbRow)) panel.close();
    else if (jobOf(row.dataset.jbRow)) showJob(jobOf(row.dataset.jbRow));
  });
  $('jb-table').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-jb-row]')) e.target.click(); });
  $('jb-act').addEventListener('click', () => {
    const jobs = () => (data?.jobs || []).filter((j) => picked.has(j.id));
    const mine = jobs().filter((j) => j.canChange);
    R.actions.open($('jb-act'), {
      items: [{ act: 'run', label: 'Run now', hint: String(mine.length), disabled: !mine.length }, { act: 'edit', label: 'Edit', disabled: jobs().length !== 1 || !mine.length },
        { act: 'copy', label: 'Copy' }, { act: 'on', label: 'Turn on', disabled: !mine.some((j) => !j.on) }, { act: 'off', label: 'Turn off', disabled: !jobs().some((j) => j.on) },
        '-', { act: 'delete', label: 'Delete…', hint: String(jobs().length), danger: true }],
      pick: (act) => {
        if (act === 'run') runNow(mine);
        else if (act === 'edit') edit(jobs()[0]);
        else if (act === 'copy') copy(jobs());
        else if (act === 'on') turnOn(mine.filter((j) => !j.on), true);
        else if (act === 'off') turnOn(jobs().filter((j) => j.on), false);
        else remove(jobs());
      },
    });
  });
  $('jb-new').addEventListener('click', () => { location.hash = '#jobs/new'; });

  // --- A job's own page ---

  const today = () => new Date();
  const inDays = (n) => R.ymd(new Date(Date.now() + n * 86400000));
  // A job as the page sends it.
  const formOf = (j) => ({
    id: j.id || null, name: j.name, about: j.about || '', on: j.on, steps: j.steps.map((s) => ({ kind: s.kind, pick: s.pick ?? null, scan: s.scan ?? null, set: s.set ?? null })), all: j.all, groups: [...j.groups], clients: [...j.clients],
    when: j.when, at: j.at, date: j.date, day: j.day, monthDay: j.monthDay, ends: j.ends, until: j.until, times: j.times, busy: j.busy, retry: j.retry, offline: j.offline, fails: j.fails, alert: j.alert,
  });
  // A new job has no computers until someone adds them.
  const blank = () => ({ id: null, name: '', about: '', on: true, steps: [], all: false, groups: [], clients: [], when: 'day', at: '02:00', date: inDays(1), day: 0, monthDay: '1',
    ends: 'never', until: inDays(30), times: 10, busy: 'skip', retry: 0, offline: 'wait', fails: 'stop', alert: true });

  const scriptOf = (id) => catalog.scripts.find((x) => x.id === id);
  const setupOf = (id) => catalog.setups.find((x) => x.id === id);

  // What the steps are called, from what the catalogue says.
  const pickName = (s) => {
    if (s.kind === 'script') return scriptOf(s.pick) ? R.scriptOpts.title(scriptOf(s.pick), s.set) : '(deleted script)';
    if (s.kind === 'workflow') return `Workflow: ${catalog.workflows.find((x) => x.id === s.pick)?.name || '(deleted workflow)'}`;
    if (s.kind === 'install') return `Install ${appOf(s.pick)?.name || '(deleted app)'}`;
    if (s.kind === 'swgroup') return `Install ${groupOf(s.pick)?.name || '(deleted software group)'}`;
    if (s.kind === 'restart') return s.pick === 'always' ? 'Restart' : 'Restart if a restart is pending';
    if (s.kind === 'scan') return `Scan ${R.netjob.label(s.scan?.targets || [])}`;
    if (s.kind === 'reimage') return `Reimage with ${setupOf(s.pick)?.name || '(deleted setup)'}`;
    return KINDS[s.kind].name;
  };
  const autoName = (job) => (editing?.install ? installName(job) : editing?.run ? runName(job) : editing?.reimage ? reimageName(job)
    : job.steps.map((s, i) => (i ? pickName(s).charAt(0).toLowerCase() + pickName(s).slice(1) : pickName(s))).join(', then '));

  // --- Software, on Software's install page: a line per package or software group, and Add software ---
  const TYPE_SHORT = { winget: 'winget', msi: 'MSI', exe: 'EXE', script: 'Script' };
  const SHOW = 8; // packages Add software lists before "more"
  const appOf = (id) => catalog.apps.find((a) => a.id === id);
  const groupOf = (id) => catalog.swgroups.find((g) => g.id === id);
  const appIcon = (a) => (a?.type === 'script' ? 'code' : a?.type === 'winget' ? 'download' : 'box');
  // What installs, in order: each group's packages where the group is. A package on its own and in a group installs twice; the second time finds it there.
  const packagesOf = (job) => job.steps.flatMap((s) => (s.kind === 'swgroup' ? groupOf(s.pick)?.apps || [] : [s.pick])).map(appOf).filter(Boolean);
  const inGroupOnPage = (job, appId) => job.steps.map((s) => s.kind === 'swgroup' && groupOf(s.pick)).find((g) => g && g.apps.includes(appId));
  // Named after its software: a package already in a group on the page is the group's. A name another job has gets a number after it.
  const installName = (job) => {
    const names = job.steps.map((s) => (s.kind === 'swgroup' ? groupOf(s.pick)?.name : inGroupOnPage(job, s.pick) ? '' : appOf(s.pick)?.name)).filter(Boolean);
    return free(!names.length ? '' : names.length < 3 ? `Install ${listed(names)}` : `Install ${count(packagesOf(job).length, 'package')}`);
  };
  // Named after its first scripts and what they do.
  const runName = (job) => {
    const names = job.steps.map(pickName);
    const all = names.length < 3 ? names.map((n, i) => (i ? n.charAt(0).toLowerCase() + n.slice(1) : n)).join(' and ') : `${names[0]} and ${names.length - 1} more scripts`;
    const first = scriptOf(job.steps[0]?.pick)?.name;
    const short = first && names.length > 1 ? `${first} and ${names.length - 1} more script${names.length > 2 ? 's' : ''}` : first;
    return free(all.length > 74 && short ? short : all);
  };
  // Named after its computers.
  const reimageName = (job) => {
    const on = onOf(job).map((c) => c.computer);
    return free(!on.length ? '' : `Reimage ${on.length < 3 ? listed(on) : count(on.length, 'computer')}`);
  };
  // A name no other job has: a number goes after it when one does.
  const free = (base) => {
    const taken = new Set((data?.jobs || []).map((j) => j.name.toLowerCase()));
    let name = base.slice(0, 74);
    for (let n = 2; name && taken.has(name.toLowerCase()); n++) name = `${base.slice(0, 74)} (${n})`;
    return name;
  };
  // A line's picture, name and what it is: a group and its size, or a package's type and version, or the group on the page it is also in.
  const swLine = (s) => {
    if (s.kind === 'swgroup') {
      const g = groupOf(s.pick);
      return { icon: 'folder', name: g?.name || '(deleted software group)', what: g ? `Software group · ${count(g.apps.length, 'package')}` : '' };
    }
    const a = appOf(s.pick);
    const also = inGroupOnPage(editing.job, s.pick);
    return { icon: appIcon(a), name: a?.name || '(deleted app)', what: also ? `Also in ${also.name}` : [TYPE_SHORT[a?.type], a?.version || (a?.type === 'winget' ? 'Latest' : '')].filter(Boolean).join(' · ') };
  };
  // Add software: every software group, and the packages that match what is typed, by name first, then publisher. The whole library is never listed.
  const rank = (q, t) => { const x = String(t || '').toLowerCase(); return x.startsWith(q) ? 0 : x.split(/[\s.+-]+/).some((w) => w.startsWith(q)) ? 1 : x.includes(q) ? 2 : 9; };
  const swHits = (text) => {
    const q = text.trim().toLowerCase();
    const groups = catalog.swgroups.filter((g) => !q || rank(q, g.name) < 9);
    const apps = !q ? [] : catalog.apps.map((a) => ({ a, r: Math.min(rank(q, a.name), rank(q, a.publisher) + 3) })).filter((x) => x.r < 9)
      .sort((x, y) => x.r - y.r || x.a.name.localeCompare(y.a.name)).map((x) => x.a);
    return { q, groups, apps };
  };
  const inInstall = (kind, id) => editing.job.steps.some((s) => s.kind === kind && s.pick === id);
  const swOffer = (kind, id, icon, name, sub) => {
    const inJob = inInstall(kind, id);
    return `<button type="button" class="jb-ci${inJob ? ' in' : ''}" data-jb-sw="${esc(JSON.stringify({ kind, pick: id }))}">${svg(icon)}<span><b>${esc(name)}</b><small>${esc(sub)}</small></span>`
      + `${inJob ? svg('check', 'jb-cck') : '<i></i>'}</button>`;
  };
  const swList = (text) => {
    const { q, groups, apps } = swHits(text);
    const first = (g) => { const ns = g.apps.map((id) => appOf(id)?.name).filter(Boolean); return ns.length > 3 ? `${ns.slice(0, 2).join(', ')} and ${ns.length - 2} more` : listed(ns); };
    return (groups.length ? `<p class="jb-cg">Software groups<small>${groups.length}</small></p>${groups.map((g) => swOffer('swgroup', g.id, 'folder', g.name, `${count(g.apps.length, 'package')}: ${first(g)}`)).join('')}` : '')
      + `<p class="jb-cg">Packages<small>${q ? apps.length : catalog.apps.length}</small></p>`
      + (!q ? '<p class="jb-cnone">Type a name or publisher to find a package.</p>'
        : !apps.length ? `<p class="jb-cnone">No packages match “${esc(text.trim())}”.</p>`
          : apps.slice(0, SHOW).map((a) => swOffer('install', a.id, appIcon(a), a.name, [a.publisher, TYPE_SHORT[a.type], a.version].filter(Boolean).join(' · '))).join('')
            + (apps.length > SHOW ? `<p class="jb-cnone">${apps.length - SHOW} more. Keep typing to narrow the list.</p>` : ''));
  };
  // Adds a package or group at the end, or takes it out when it is already on the page.
  const swToggle = (step) => {
    const job = editing.job;
    const at = job.steps.findIndex((s) => s.kind === step.kind && s.pick === step.pick);
    if (at < 0 && job.steps.length >= 20) {
      toast('Install up to 20 packages and software groups at a time.', 'Remove one to add another.', { tone: 'warn' });
      return;
    }
    if (at >= 0) job.steps.splice(at, 1); else job.steps.push({ kind: step.kind, pick: step.pick, scan: null });
    editing.adding = false;
    named();
    fill();
  };

  // --- Scripts, on the Run scripts page: Add scripts is the library with tick boxes, someone's own scripts first and then the built-in ones by what they are about ---
  const TOPIC_ICONS = { Services: 'gear', Printing: 'printer', 'Disk and cleanup': 'disk', 'Windows Update': 'updates', Repair: 'wrench', Network: 'globe', Security: 'shield', Users: 'users', Domain: 'org',
    Software: 'box', 'Power and startup': 'power' };
  const scriptIcon = (s) => TOPIC_ICONS[s?.topic] || 'code';
  const runList = (text) => {
    const q = text.trim().toLowerCase();
    const topicOf = (s) => (s.builtIn ? s.topic : 'Your scripts');
    const html = ['Your scripts', ...catalog.topics].map((t) => {
      const mine = catalog.scripts.filter((s) => topicOf(s) === t && `${s.name} ${s.about || ''} ${t}`.toLowerCase().includes(q));
      return !mine.length ? '' : `<p class="jb-cg">${esc(t)}</p>${mine.map((s) => `<label class="sr-li"><input type="checkbox" data-jb-script="${esc(s.id)}"${editing.job.steps.some((x) => x.pick === s.id) ? ' checked' : ''}>`
        + `<span><b>${esc(s.name)}</b>${s.about ? `<small>${esc(s.about)}</small>` : ''}</span></label>`).join('')}`;
    }).join('');
    return html || `<p class="jb-cnone">${esc(catalog.scripts.length ? `No scripts match “${text.trim()}”.` : 'Your roles do not run any script in the library.')}</p>`;
  };

  // Everything Add a step offers this person, one line each: each script and workflow its own line. A scan's ranges are chosen in its own window once it is added.
  const offers = () => {
    const c = catalog;
    const lines = [];
    c.scripts.forEach((s) => lines.push({ group: 'Scripts', icon: 'code', name: s.name, about: s.about || 'A script from the library, on each computer.', step: { kind: 'script', pick: s.id } }));
    c.workflows.forEach((w) => lines.push({ group: 'Workflows', icon: 'org', name: w.name, about: w.steps.join(', then '), step: { kind: 'workflow', pick: w.id } }));
    if (c.scan) lines.push({ group: 'Network', icon: 'radar', name: KINDS.scan.name, about: KINDS.scan.about, step: { kind: 'scan', pick: null } });
    if (c.actions) ['updates', 'restart', 'shutdown', 'gpupdate', 'message', 'wake', 'bitlocker', 'power', 'apps'].forEach((k) => lines.push({ group: 'Devices', icon: KINDS[k].icon, name: KINDS[k].name, about: KINDS[k].about, step: { kind: k, pick: null } }));
    if (c.apps.length) lines.push({ group: 'Devices', icon: 'box', name: KINDS.install.name, about: KINDS.install.about, step: { kind: 'install', pick: null } });
    if (c.swgroups.length) lines.push({ group: 'Devices', icon: 'folder', name: KINDS.swgroup.name, about: KINDS.swgroup.about, step: { kind: 'swgroup', pick: null } });
    if (c.setups.length) lines.push({ group: 'Devices', icon: 'disk', name: KINDS.reimage.name, about: KINDS.reimage.about, step: { kind: 'reimage', pick: null } });
    return lines;
  };
  const ONE_EACH = ['script', 'workflow', 'scan', 'reimage']; // adding one that is in the job takes it out
  const sameStep = (a, b) => a.kind === b.kind && (['script', 'workflow', 'scan'].includes(a.kind) ? (a.pick ?? null) === (b.pick ?? null) : true);
  const offerList = (text) => {
    const t = text.trim().toLowerCase();
    const all = offers().filter((o) => `${o.name} ${o.about} ${o.group}`.toLowerCase().includes(t));
    const html = GROUPS.map((g) => {
      const mine = all.filter((o) => o.group === g);
      if (!mine.length) return '';
      return `<p class="jb-cg">${g}<small>${mine.length}</small></p>` + mine.map((o) => {
        const inJob = editing.job.steps.some((s) => sameStep(s, o.step));
        return `<button type="button" class="jb-ci${inJob ? ' in' : ''}" data-jb-add="${esc(JSON.stringify(o.step))}">${svg(o.icon)}<span><b>${esc(o.name)}</b><small>${esc(o.about)}</small></span>`
          + `${inJob ? svg('check', 'jb-cck') : '<i></i>'}</button>`;
      }).join('');
    }).join('');
    return html || `<p class="jb-cnone">${esc(offers().length ? 'Nothing matches. Try a script’s name, “restart” or “scan”.' : 'Your roles do not allow any step a job can do.')}</p>`;
  };

  const options = (list, now) => list.map(([k, label]) => `<option value="${esc(k)}"${String(k) === String(now) ? ' selected' : ''}>${esc(label)}</option>`).join('');
  // The setups a Reimage step can use: one with no image has no Windows to install.
  const setupPick = (field, now) => `<select data-jb-f="${field}" aria-label="Setup">${catalog.setups.map((s) => `<option value="${esc(s.id)}"${s.id === now ? ' selected' : ''}${s.image ? '' : ' disabled'}>${esc(`${s.name}${s.image ? '' : ' (no image)'}`)}</option>`).join('')}</select>`;
  const choice = (field, list, now, label) => `<select data-jb-f="${field}" aria-label="${esc(label)}">${options(list, now)}</select>`;

  // A step's row: its number, picture and name, what it works with, and Move up, Move down and Remove. On the install page, a package's or group's name and what it is.
  const stepRow = (s, i, all) => {
    const c = catalog;
    const script = s.kind === 'script' ? scriptOf(s.pick) : null;
    const opts = s.kind === 'script' ? asked[host().id].html(String(i)) : '';
    const sw = editing.install ? swLine(s) : null;
    let what = `<span class="muted ell">${esc(KINDS[s.kind].about || '')}</span>`;
    if (s.kind === 'script') what = choice(`pick.${i}`, c.scripts.map((x) => [x.id, x.name]), s.pick, 'Script');
    if (s.kind === 'workflow') what = choice(`pick.${i}`, c.workflows.map((x) => [x.id, x.name]), s.pick, 'Workflow');
    if (s.kind === 'install') what = choice(`pick.${i}`, c.apps.map((x) => [x.id, x.name]), s.pick, 'App');
    if (s.kind === 'swgroup') what = choice(`pick.${i}`, c.swgroups.map((x) => [x.id, x.name]), s.pick, 'Software group');
    if (sw) what = `<span class="muted ell">${esc(sw.what)}</span>`;
    if (s.kind === 'restart') what = choice(`pick.${i}`, [['pending', 'Only if a restart is pending'], ['always', 'Always']], s.pick || 'pending', 'Restart');
    if (s.kind === 'power') what = choice(`pick.${i}`, [['balanced', 'Balanced, never sleep on power'], ['high', 'High performance']], s.pick || 'balanced', 'Power plan');
    if (s.kind === 'apps') what = choice(`pick.${i}`, [['consumer', 'Games and consumer apps'], ['all', 'Everything but the Store and system apps']], s.pick || 'consumer', 'Apps');
    if (s.kind === 'reimage') what = setupPick(`pick.${i}`, s.pick);
    if (s.kind === 'bitlocker') what = '<span class="muted ell">Recovery key kept in Active Directory</span>';
    if (s.kind === 'scan') {
      const n = s.scan?.targets?.length || 0;
      what = `<button type="button" class="jb-scanpick" data-jb-scan="${i}"><span class="ell">${esc(n ? `${R.netjob.label(s.scan.targets)} · ${count(n, 'range')}` : 'No ranges yet')}</span><b>Choose ranges</b></button>`;
    }
    const body = editing.run ? `<div class="jb-sb one"><b data-jb-title="${i}">${esc(pickName(s))}</b><small>${esc(script?.about || '')}</small></div>`
      : `<div class="jb-sb"><b>${esc(sw ? sw.name : KINDS[s.kind].name)}</b>#WHAT#</div>`;
    if (s.kind === 'message') what = `<input data-jb-f="pick.${i}" value="${esc(s.pick || '')}" maxlength="250" placeholder="What everyone signed in sees" aria-label="Message">`;
    return `<li class="jb-step"><span class="jb-n">${i + 1}</span><span class="jb-sic">${svg(sw ? sw.icon : editing.run ? scriptIcon(script) : KINDS[s.kind].icon)}</span>${body.replace('#WHAT#', () => what)}`
      + `<span class="jb-mv"><button type="button" data-jb-up="${i}" aria-label="Move up" data-tip="Move up"${i ? '' : ' disabled'}>${svg('arrow-up')}</button>`
      + `<button type="button" data-jb-down="${i}" aria-label="Move down" data-tip="Move down"${i < all.length - 1 ? '' : ' disabled'}>${svg('arrow-down')}</button></span>`
      + `<button type="button" class="icon" data-jb-remove="${i}" aria-label="${esc(sw ? `Remove ${sw.name}` : editing.run ? `Remove ${script?.name || 'the script'}` : `Remove step ${i + 1}`)}" data-tip="Remove">${svg('x')}</button>${opts}</li>`;
  };

  // The computers a job runs on, each once: every computer, or the ones in its groups and the ones added to it.
  const onOf = (job) => catalog.computers.filter((c) => job.all || job.clients.includes(c.id) || c.chain.some((g) => job.groups.includes(g)));
  const erasedOn = (job) => (reimageOf(job) ? onOf(job).filter((c) => !c.never) : []);

  // The next times, worked out here the way the server does (JobSchedule.Next), from this browser's clock.
  const nextTimes = (job, n = 3) => {
    const [h, m] = (job.at || '00:00').split(':').map(Number);
    const out = [];
    const now = today();
    if (['m5', 'm15', 'hour'].includes(job.when)) {
      const every = { m5: 5, m15: 15, hour: 60 }[job.when];
      const start = new Date(now);
      start.setSeconds(0, 0);
      start.setMinutes(Math.floor((start.getHours() * 60 + start.getMinutes()) / every + 1) * every - start.getHours() * 60);
      for (let i = 0; i < n; i++) out.push(new Date(start.getTime() + i * every * 60000));
    } else if (job.when === 'once') {
      const at = new Date(`${job.date}T${job.at}`);
      if (at > now) out.push(at);
    } else if (TIMED.includes(job.when)) {
      for (let i = 0; out.length < n && i < 400; i++) {
        const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() + i, h, m);
        const last = new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate();
        const fits = job.when === 'day' || (job.when === 'weekdays' && d.getDay() > 0 && d.getDay() < 6) || (job.when === 'week' && d.getDay() === Number(job.day))
          || (job.when === 'month' && (job.monthDay === 'last' ? d.getDate() === last : job.monthDay === '2tue' ? d.getDay() === 2 && d.getDate() >= 8 && d.getDate() <= 14 : d.getDate() === Number(job.monthDay)));
        if (fits && d > now) out.push(d);
      }
    }
    if (job.ends === 'date' && repeats(job.when)) return out.filter((d) => R.ymd(d) <= job.until);
    if (job.ends === 'count' && repeats(job.when)) return out.slice(0, Math.max(0, Number(job.times) || 0));
    return out;
  };
  const shortTime = (d) => d.toLocaleString([], { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });

  // The schedule, as boxes inside a sentence: [Every week] on [Sunday] at [3:00 AM], and it ends [Never].
  const whenPart = (job) => {
    const time = `<input type="time" data-jb-f="at" value="${esc(job.at)}" aria-label="Time">`;
    const parts = [choice('when', editing?.install || editing?.reimage ? WHEN.filter(([k]) => k === 'now' || k === 'once') : WHEN, job.when, 'Schedule')];
    if (job.when === 'once') parts.push('on', `<input type="date" data-jb-f="date" value="${esc(job.date)}" min="${R.ymd(today())}" aria-label="Day">`, 'at', time);
    if (['day', 'weekdays'].includes(job.when)) parts.push('at', time);
    if (job.when === 'week') parts.push('on', choice('day', DAYS.map((d, i) => [String(i), d]), job.day, 'Day of the week'), 'at', time);
    if (job.when === 'month') parts.push('on', choice('monthDay', MONTH_DAYS, job.monthDay, 'Day of the month'), 'at', time);
    if (repeats(job.when)) {
      parts.push('and it ends', choice('ends', ENDS, job.ends, 'When it stops'));
      if (job.ends === 'date') parts.push(`<input type="date" data-jb-f="until" value="${esc(job.until)}" min="${R.ymd(today())}" aria-label="Last day">`);
      if (job.ends === 'count') parts.push(`<input type="number" data-jb-f="times" value="${esc(job.times)}" min="1" max="9999" class="jb-times" aria-label="Runs">`, 'runs');
    }
    const next = nextTimes(job);
    const runs = job.when === 'now' ? `<span>Runs</span><b>${editing?.install ? 'As soon as you select Install' : editing?.run ? 'As soon as you select Run' : editing?.reimage ? 'As soon as you select Reimage' : 'As soon as it is saved'}</b>` : job.when === 'hand' ? '<span>Runs</span><b>When someone selects Run now</b>'
      : next.length ? `<span>Next runs</span>${next.map((d) => `<b>${esc(shortTime(d))}</b>`).join('')}` : '<span>Runs</span><b>Not again: pick a time to come</b>';
    return `<div class="jb-sentence">${parts.map((p) => (p.startsWith('<') ? p : `<span>${p}</span>`)).join('')}</div><div class="jb-next">${runs}</div>`;
  };
  const wherePart = (job) => (!usesComputers(job) ? `<p class="jb-fixed">${svg('server')}${esc(`${catalog.server}, this server`)}</p>`
    : '<ol class="jb-steps" data-jb-slot="pcs"></ol>');
  // What can be added to a job, each with a key: every computer ('all'), a group and the groups inside it ('g:' and its id), or one computer ('p:' and its id).
  const aboutPc = (c) => [c.os || 'Windows', !c.online ? 'Off' : c.user ? `${c.user} is signed in` : 'Nobody signed in'].join(' · ');
  const aboutPcs = (list) => { const off = list.filter((c) => !c.online).length; return `${count(list.length, 'computer')}${off ? ` · ${off} off` : ''}`; };
  const everyPc = () => ({ key: 'all', icon: 'devices', name: 'All computers', about: aboutPcs(catalog.computers), up: [] });
  const groupPlace = (g) => ({ key: `g:${g.id}`, icon: 'folder', name: g.name, about: aboutPcs(catalog.computers.filter((c) => c.chain.includes(g.id))), up: g.parent ? [g.parent] : [] });
  const pcPlace = (c) => ({ key: `p:${c.id}`, icon: /server/i.test(c.os || '') ? 'server' : 'monitor', name: c.computer, about: aboutPc(c), up: c.chain, pc: c });
  const nameOfGroup = (id) => catalog.groups.find((g) => g.id === id)?.name;
  const hasPlace = (job, key) => (key === 'all' ? job.all : (key[0] === 'g' ? job.groups : job.clients).includes(key.slice(2)));
  // What already brings one along: All computers, or a group of the job that it is in.
  const broughtBy = (job, place) => (place.key === 'all' ? '' : job.all ? 'All computers' : nameOfGroup(place.up.find((g) => job.groups.includes(g))) || '');
  // The computers part: a line for each one added, groups first.
  const placesOf = (job) => [...(job.all ? [everyPc()] : []), ...job.groups.map((id) => catalog.groups.find((g) => g.id === id)).filter(Boolean).map(groupPlace),
    ...job.clients.map((id) => catalog.computers.find((c) => c.id === id)).filter(Boolean).map(pcPlace)];
  const pcLines = (job) => placesOf(job).map((p) => {
    const by = broughtBy(job, p);
    return `<li class="jb-step jb-pcl"><span class="jb-sic">${svg(p.icon)}</span><div class="jb-sb"><b>${esc(p.name)}</b>`
      + `<span class="muted ell">${esc(reimageOf(job) && p.pc?.never ? `${p.pc.never}, so it is not reimaged` : by ? `Already in ${by}` : p.about)}</span></div>`
      + `<button type="button" class="icon" data-jb-pcx="${esc(p.key)}" aria-label="Remove ${esc(p.name)}" data-tip="Remove">${svg('x')}</button></li>`;
  }).join('') || `<li class="jb-none">No computers yet. ${editing.reimage ? 'Select Add computers to find one by its name or who uses it.' : 'Select Add computers or groups.'}</li>`;
  // The list under Add: the groups, then the computers, found by name, by who is signed in or by group. Names that start with what is typed come first.
  // A job that reimages is not offered every computer or a server, and Reimage computers takes no groups.
  const PC_SHOW = 100; // computers the list holds before "more"
  const pcOffers = (text) => {
    const { job, reimage } = editing;
    const q = text.trim().toLowerCase();
    const found = (list, also = () => 9) => list.map((p) => ({ p, at: Math.min(rank(q, p.name), also(p)) })).filter((x) => x.at < 9).sort((a, b) => a.at - b.at).map((x) => x.p);
    const groups = reimage ? [] : found([...(reimageOf(job) ? [] : [everyPc()]), ...catalog.groups.map(groupPlace)]);
    const pcs = found(catalog.computers.filter((c) => !(reimageOf(job) && c.never)).map(pcPlace).sort((a, b) => a.name.localeCompare(b.name)),
      (p) => (`${p.pc.user || ''} ${p.up.map(nameOfGroup).join(' ')}`.toLowerCase().includes(q) ? 3 : 9));
    if (q && !groups.length && !pcs.length) return `<p class="jb-cnone">Nothing matches “${esc(text.trim())}”.</p>`;
    const offer = (p) => {
      const added = hasPlace(job, p.key);
      const by = added ? '' : broughtBy(job, p);
      return `<button type="button" class="jb-ci${added || by ? ' in' : ''}${!q && !p.pc && p.up.length ? ' jb-deep' : ''}" data-jb-place="${esc(p.key)}"${by ? ' disabled' : ''}>${svg(p.icon)}<span><b>${esc(p.name)}</b><small>${esc(by ? `In ${by}` : p.about)}</small></span>`
        + `${added || by ? svg('check', 'jb-cck') : '<i></i>'}</button>`;
    };
    const heading = (name, list) => (reimage || !list.length ? '' : `<p class="jb-cg">${name}<small>${list.length}</small></p>`);
    return heading('Groups', groups) + groups.map(offer).join('') + heading('Computers', pcs) + pcs.slice(0, PC_SHOW).map(offer).join('')
      + (pcs.length > PC_SHOW ? `<p class="jb-cnone">${pcs.length - PC_SHOW} more. Keep typing to narrow the list.</p>` : catalog.computers.length ? '' : '<p class="jb-cnone">No approved computers yet.</p>');
  };
  // Adds one to the job, or takes it out when it is there.
  const togglePlace = (key) => {
    const { job } = editing;
    if (key === 'all') job.all = !job.all;
    else {
      const list = key[0] === 'g' ? job.groups : job.clients;
      const at = list.indexOf(key.slice(2));
      if (at >= 0) list.splice(at, 1);
      else if (list.length < 500) list.push(key.slice(2));
      else { toast('You can add up to 500 computers one by one.', 'Add a group for more.', { tone: 'warn' }); return; }
    }
    named();
    fill('pcs');
    if (hasPlace(job, key)) R.arrive(host().querySelector(`[data-jb-pcx="${CSS.escape(key)}"]`)?.closest('li'));
  };
  // The setup, on the Reimage computers page: its Windows and its blocks.
  const setupPart = (job) => {
    const s = setupOf(job.steps[0].pick);
    if (!catalog.setups.some((x) => x.image)) return `<p class="jb-none">${catalog.setups.length ? 'No setup has an image. Select one on a setup’s page under Imaging first.' : 'Your roles do not run any setup, or there are none yet.'}</p>`;
    return `${setupPick('pick.0', job.steps[0].pick)}${s?.image ? `<div class="jb-next"><span>Windows</span><b>${esc(s.image.name)}</b><span>Blocks</span>${s.blocks.map((b) => `<b>${esc(b)}</b>`).join('')}</div>` : ''}`;
  };
  const wrongPart = (job) => {
    const row = (label, control) => `<div class="jb-wr"><span>${label}</span>${control}</div>`;
    const step = reimageOf(job);
    const reimage = !step ? '' : row('User files', choice('files', FILES, step.set.files ? 'copy' : 'erase', 'User files'))
      + (step.set.files ? `${row('Shared folder', `<input data-jb-f="share" value="${esc(step.set.files[0])}" maxlength="200" placeholder="\\\\FS01\\UserFiles" autocomplete="off" spellcheck="false" aria-label="Shared folder">`)}`
        + '<p class="jb-about jb-under">Each computer copies them with its own account, so give Domain Computers permission to change files there. AppData is not copied, and neither are files that are only in OneDrive.</p>' : '')
      + row('If someone is signed in', choice('signedin', SIGNED, step.set.signedin[0], 'Someone is signed in'));
    if (editing.reimage) return reimage + row('If a computer is off', choice('offline', OFFLINE, job.offline, 'A computer is off'));
    // A package is found by its detection rule and skipped; winget updates it when there is a newer version (DeviceApps.cs, PackageScripts.cs).
    return (editing?.install ? row('If the software is already installed', '<p class="jb-fixed">Skip it. winget packages are updated.</p>') : '')
      + reimage
      + (repeats(job.when) ? row('If it is still running when it is due again', choice('busy', BUSY, job.busy, 'Still running')) : '')
      + (step ? '' : row('If a run fails', choice('retry', RETRY, job.retry, 'A run fails')))
      + (usesComputers(job) && !editing?.install ? row(editing?.run ? 'If a script fails' : 'If a step fails on a computer', choice('fails', FAILS, job.fails, 'A step fails')) : '')
      + (usesComputers(job) ? row('If a computer is off', choice('offline', OFFLINE, job.offline, 'A computer is off')) : '')
      + row('When a run fails', choice('alert', ALERT, job.alert ? 'yes' : 'no', 'Alert'));
  };

  // At the side: the computers it runs on, who is signed in, and a run step by step with how long each step may take.
  const whoCard = (job) => {
    if (!usesComputers(job)) return `<p class="jb-wsum"><b>${esc(`${catalog.server}, this server`)}</b><span>Online</span></p>`;
    const step = reimageOf(job);
    const list = step ? erasedOn(job) : onOf(job);
    const left = step ? onOf(job).filter((c) => c.never) : [];
    const off = list.filter((c) => !c.online);
    const signedIn = list.filter((c) => c.online && c.user);
    const stops = job.steps.some((s) => s.kind === 'restart' || s.kind === 'shutdown');
    const rows = list.slice(0, 7).map((c) => `<div class="jb-pc"><i class="${c.online ? 'on' : 'off'}"></i><b class="ell">${esc(c.computer)}</b>`
      + `<span class="ell">${esc(!c.online ? 'Off' : c.user ? `${c.user} is signed in` : 'Online')}</span></div>`).join('');
    return `<p class="jb-wsum"><b>${esc(count(list.length, 'computer'))}</b><span>${list.length - off.length} online · ${off.length} off</span></p>`
      + (list.length ? `<div class="jb-pcs">${rows}</div>` : noComputers(job) ? '<p class="jb-more">Add computers to see them here.</p>'
        : left.length ? '' : `<p class="jb-note warn">${svg('alert')}<span>${job.all ? 'There are no approved computers yet.' : `No approved computers are in ${job.groups.length > 1 ? 'these groups' : 'this group'} yet.`}</span></p>`)
      + (list.length > 7 ? `<p class="jb-more">and ${list.length - 7} more</p>` : '')
      + (off.length ? `<p class="jb-note">${svg('info')}<span>${esc(`The ${off.length} that ${off.length === 1 ? 'is' : 'are'} off: ${wordOf(OFFLINE, job.offline).toLowerCase()}.`)}</span></p>` : '')
      + (left.length ? `<p class="jb-note">${svg('info')}<span>${esc(`${left.length < 3 ? listed(left.map((c) => c.never)) : `${left.length} are servers`}, and ${left.length === 1 ? 'is' : 'are'} not reimaged.`)}</span></p>` : '')
      + (step && list.length ? `<p class="jb-note warn">${svg('alert')}<span>${esc(erasedWords(step))}</span></p>` : '')
      + (step && list.length && !catalog.bootReady ? `<p class="jb-note warn">${svg('alert')}<span>The boot image has not been made for this version of Rabbid Lab. Download it under Imaging, Boot media, before this runs.</span></p>` : '')
      + (stops && signedIn.length ? `<p class="jb-note warn">${svg('alert')}<span>${esc(`${count(signedIn.length, 'person is', 'people are')} signed in now. Each gets 5 minutes’ warning before a restart or shut down.`)}</span></p>` : '');
  };
  // How long a step may run before it is stopped, in minutes; null when it runs until it is done (a scan), 0 when it is at once (a wake-up).
  const limitOf = (s) => {
    const c = catalog;
    if (s.kind === 'script') return R.scriptOpts.minutes(scriptOf(s.pick), s.set);
    if (s.kind === 'workflow') return c.workflows.find((x) => x.id === s.pick)?.minutes ?? null;
    if (s.kind === 'install') return appOf(s.pick)?.minutes ?? null;
    if (s.kind === 'swgroup') return groupOf(s.pick)?.apps.reduce((sum, id) => sum + (appOf(id)?.minutes || 0), 0) ?? null;
    if (s.kind === 'scan') return null;
    if (s.kind === 'wake') return 0;
    return c.limits[s.kind] ?? null;
  };
  // A Reimage step in the timeline: the files, the restart, Windows, then its setup's steps in the new Windows.
  const reimageLines = (s) => {
    const setup = setupOf(s.pick);
    const warned = s.set.signedin[0] === 'warn' ? '15 minutes after a warning if someone is signed in' : 'without a warning';
    return [...(s.set.files ? [{ name: 'Copy user files', limit: null, icon: 'save', here: true }] : []), { name: 'Restart into the imaging tool', limit: null, icon: 'restart', note: s.set.signedin[0] === 'skip' ? '' : warned },
      { name: `Install ${setup?.image?.name || 'Windows'}`, limit: null, icon: 'disk', note: 'erases the disk first' },
      ...(setup?.steps || []).map((x) => ({ name: x.title, limit: limitOf(x), icon: KINDS[x.kind]?.icon || 'history', here: true }))];
  };
  const howLong = (m) => (m === null ? 'until it finishes' : m === 0 ? 'at once' : m < 60 ? `up to ${count(m, 'minute')}` : `up to ${count(Math.round(m / 6) / 10, 'hour')}`);
  // On the install page a line is a package, each group's packages one by one. A long one shows its first lines, then how many more.
  const timelineCard = (job) => {
    if (!job.steps.length) return `<p class="jb-more">${editing?.install ? 'Add software to see a run.' : editing?.run ? 'Add a script to see a run.' : 'Add a step to see a run.'}</p>`;
    const timed = TIMED.includes(job.when);
    const start = timed ? timeOf(job.at) : 'Start';
    const lines = editing?.install ? packagesOf(job).map((a) => ({ name: `Install ${a.name}`, limit: a.minutes ?? null, icon: appIcon(a), here: true }))
      : job.steps.flatMap((s) => (s.kind === 'reimage' ? reimageLines(s) : [{ name: pickName(s), limit: limitOf(s), icon: editing?.run ? scriptIcon(scriptOf(s.pick)) : KINDS[s.kind].icon, here: onComputers(s.kind) }]));
    const known = lines.every((l) => l.limit !== null);
    const total = lines.reduce((sum, l) => sum + (l.limit || 0), 0);
    const [h, m] = (job.at || '00:00').split(':').map(Number);
    const end = !known ? 'When its last step finishes' : timed ? `Done by ${new Date(2000, 0, 1, h, m + total).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })} at the latest` : `Done within ${howLong(total).replace('up to ', '')}`;
    const shown = editing?.install ? lines.slice(0, 7) : reimageOf(job) ? lines.slice(0, 12) : lines;
    return `<ol class="jb-tl">${shown.map((l, i) => `<li><span class="jb-tt">${i ? 'then' : esc(start)}</span><b>${esc(l.name)}</b><small>${esc(l.note ?? `${howLong(l.limit)}${l.here ? '' : ', on this server'}`)}</small>${svg(l.icon)}</li>`).join('')}`
      + (lines.length > shown.length ? `<li class="jb-gap"><span class="jb-tt"></span><b>${esc(`and ${count(lines.length - shown.length, editing?.install ? 'more package' : 'more step')}`)}</b></li>` : '')
      + `<li class="end"><span class="jb-tt"></span><b>${esc(end)}</b></li></ol>`;
  };

  const part = (n, title, body, about = '', right = '') => `<section class="jb-part"><div class="jb-ph"><h3><i>${n}</i>${title}</h3>${right}</div>${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const drawEditor = () => {
    const job = editing.job;
    const sw = editing.install;
    const { run, reimage } = editing;
    const need = '<span class="so-need" data-jb-slot="need"></span>';
    const head = reimage
      ? `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-jb-leave>${svg('back')}Imaging</button><h1>Reimage computers</h1></div>`
        + `<div class="jb-ebtns">${need}<button type="button" data-jb-leave>Cancel</button><button type="button" class="primary" data-jb-save="reimage">Reimage</button></div></header>`
      : run
      ? `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-jb-leave>${svg('back')}Scripts</button><h1>Run scripts</h1></div>`
        + `<div class="jb-ebtns">${need}<button type="button" data-jb-leave>Cancel</button><button type="button" class="primary" data-jb-save="script">Run</button></div></header>`
      : sw
      ? `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-jb-leave>${svg('back')}Software</button><h1>Install software</h1></div>`
        + '<div class="jb-ebtns"><button type="button" data-jb-leave>Cancel</button><button type="button" class="primary" data-jb-save="install">Install</button></div></header>'
      : `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-jb-leave>${svg('back')}Jobs</button><h1>${esc(job.id ? `Edit ${editing.was}` : 'New job')}</h1></div>`
        + `<div class="jb-ebtns">${need}<label class="jb-on"><input type="checkbox" data-jb-f="on"${job.on ? ' checked' : ''} aria-label="Turned on">Turned on</label>`
        + '<button type="button" data-jb-leave>Cancel</button><button type="button" data-jb-save>Save</button><button type="button" class="primary" data-jb-save="run">Save and run</button></div></header>';
    host().innerHTML = head
      + '<div class="jb-epage"><div class="jb-emain">'
      + part(1, 'General', `<div class="jb-name"><input data-jb-f="name" value="${esc(job.name)}" maxlength="80" placeholder="${reimage ? 'Name (the computers if left empty)' : sw ? 'Name (the software names if left empty)' : run ? 'Name (the script names if left empty)' : 'Name (the step names if left empty)'}" autocomplete="off" spellcheck="false" aria-label="Name">`
        + `<textarea data-jb-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(job.about || '')}</textarea></div>`)
      + (reimage ? part(2, 'Computers', '<div data-jb-slot="where"></div>', 'Each keeps its name and its group in Devices. Servers are not offered.', '<div class="jb-addw" data-jb-slot="addpc"></div>')
          + part(3, 'Setup', '<div data-jb-slot="setup"></div>', 'Windows goes on first, then the setup runs its steps.')
        : sw ? part(2, 'Software', '<ol class="jb-steps" data-jb-slot="steps"></ol>', 'Packages install in this order, one at a time. If one fails, the packages after it do not install.', '<div class="jb-addw" data-jb-slot="add"></div>')
        : run ? part(2, 'Scripts', '<ol class="jb-steps" data-jb-slot="steps"></ol>', 'Scripts run in this order as Local System.', '<div class="jb-addw" data-jb-slot="add"></div>')
        : part(2, 'Steps', '<ol class="jb-steps" data-jb-slot="steps"></ol>', 'Steps run in order. What happens when one fails is under Settings.', '<div class="jb-addw" data-jb-slot="add"></div>'))
      + (reimage ? '' : part(3, 'Computers', '<div data-jb-slot="where"></div>', sw ? 'Packages install as Local System on each computer. Computers added to a group later are included.'
        : run ? 'Computers added to a group later are included.' : 'Steps that run on computers run as Local System. Computers added to a group later are included.', '<div class="jb-addw" data-jb-slot="addpc"></div>'))
      + part(4, 'Schedule', '<div data-jb-slot="when"></div>', 'Times use the server’s clock.')
      + part(5, 'Settings', '<div class="jb-wrongs" data-jb-slot="wrong"></div>')
      + '</div><aside class="jb-eside"><div class="jb-card"><p class="jb-ch">Runs on</p><div data-jb-slot="who"></div></div>'
      + '<div class="jb-card"><p class="jb-ch">Timeline</p><div data-jb-slot="timeline"></div></div></aside></div>';
    fill();
  };
  const noComputers = (job) => usesComputers(job) && !placesOf(job).length;
  // What is still missing before the job can be saved, in words. A list with nothing in it yet says so itself.
  const missing = (job) => {
    const texts = job.steps.map((s) => {
      const script = s.kind === 'script' ? scriptOf(s.pick) : null;
      const text = R.scriptOpts.missing(script, s.set);
      return text && job.steps.length > 1 ? `${script.name}: ${text.charAt(0).toLowerCase()}${text.slice(1)}` : text;
    });
    const step = reimageOf(job);
    if (step && !setupOf(step.pick)?.image) texts.push(setupOf(step.pick) ? `${setupOf(step.pick).name} has no image.` : 'Select a setup.');
    if (step?.set.files && !/^\\\\[^\\]+\\[^\\]+/.test(step.set.files[0].trim())) texts.push('Enter the shared folder for user files.');
    if (step && job.when === 'now' && !catalog.bootReady) texts.push('The boot image has not been made.');
    if (noComputers(job) && job.steps.length && !editing.reimage) texts.push('Add computers or groups.');
    return texts.find(Boolean) || '';
  };
  // Draws the parts that follow from what is picked: all of them, the steps and leaving Add scripts as it is ('steps'), the computers and groups and leaving their Add list as it is ('pcs'),
  // only the Add list ('add'), only When ('when'), or only the side and the buttons ('side').
  // Typing in the name or a message keeps its box.
  const fill = (only = '') => {
    const job = editing.job;
    const put = (slot, html) => { const el = host().querySelector(`[data-jb-slot="${slot}"]`); if (el) el.innerHTML = html; };
    const { install: sw, run, reimage } = editing;
    if ((!only || only === 'steps') && !reimage) {
      asked[host().id].keep(() => put('steps', job.steps.length ? job.steps.map(stepRow).join('')
        : `<li class="jb-none">${run ? 'No scripts yet. Select Add scripts, at the top right.' : sw ? 'No software yet. Add software, at the top right: a software group or a package.' : 'No steps yet. Add a step, at the top right: a script, a workflow, a scan, updates or a restart.'}</li>`));
    }
    if (!only || only === 'add') {
      const findPc = reimage ? 'Find a computer or a person' : 'Find a computer, a group or a person';
      put('addpc', !usesComputers(job) ? '' : `<button type="button" class="jb-add" data-jb-picking aria-expanded="${editing.picking}">${svg('plus')}${reimage ? 'Add computers' : 'Add computers or groups'}</button>`
        + (editing.picking ? `<div class="jb-menu"><label class="jb-find">${svg('search')}<input data-jb-findpc placeholder="${findPc}" autocomplete="off" spellcheck="false" aria-label="${findPc}"></label>`
          + `<div class="jb-clist" data-jb-slot="pcoffers">${pcOffers('')}</div></div>` : ''));
      if (editing.picking) host().querySelector('[data-jb-findpc]')?.focus({ preventScroll: true });
    }
    if ((!only || only === 'add') && !reimage) {
      const findWhat = run ? 'Find a script' : sw ? 'Find a software group or package' : 'Find a step';
      put('add', `<button type="button" class="jb-add" data-jb-adding aria-expanded="${editing.adding}">${svg('plus')}${run ? 'Add scripts' : sw ? 'Add software' : 'Add a step'}</button>`
        + (editing.adding ? `<div class="jb-menu${run ? ' sr-menu' : ''}"><label class="jb-find">${svg('search')}<input data-jb-find placeholder="${findWhat}" autocomplete="off" spellcheck="false" aria-label="${findWhat}"></label>`
          + `<div class="jb-clist" data-jb-slot="offers">${run ? runList('') : sw ? swList('') : offerList('')}</div></div>` : ''));
      if (editing.adding) host().querySelector('[data-jb-find]')?.focus({ preventScroll: true });
    }
    if (only === 'add') return;
    if (!only) {
      put('where', wherePart(job));
      put('wrong', wrongPart(job));
    }
    if (!only || only === 'pcs') put('pcs', pcLines(job));
    if (only === 'pcs' && editing.picking) put('pcoffers', pcOffers(host().querySelector('[data-jb-findpc]').value));
    if (reimage) put('setup', setupPart(job));
    if (!only || only === 'when') put('when', whenPart(job));
    put('who', whoCard(job));
    put('timeline', timelineCard(job));
    const unset = missing(job);
    put('need', esc(unset));
    if (run || reimage) host().querySelector('[data-jb-save]').textContent = job.when !== 'now' ? 'Save job' : run ? 'Run' : 'Reimage';
    const ready = !unset && job.steps.length > 0 && job.name.trim().length > 0 && !noComputers(job) && job.steps.every((s) => s.kind !== 'scan' || s.scan?.targets?.length);
    host().querySelectorAll('[data-jb-save]').forEach((b) => { b.disabled = !ready; });
  };
  const named = () => {
    if (editing.named) return;
    editing.job.name = autoName(editing.job).slice(0, 80);
    const box = host().querySelector('[data-jb-f="name"]');
    if (box) box.value = editing.job.name;
  };
  // A new step with what it works with picked: the first script, workflow, app, software group or setup in its list when it came without one. A scan starts with no ranges.
  // A Reimage step copies user files until someone says to erase them.
  const added = (step) => {
    const first = { workflow: catalog.workflows[0]?.id, install: catalog.apps[0]?.id, swgroup: catalog.swgroups[0]?.id, restart: 'pending', message: '', reimage: catalog.setups.find((s) => s.image)?.id }[step.kind];
    return { kind: step.kind, pick: step.pick ?? first ?? null, scan: step.kind === 'scan' ? R.netjob.blank() : null,
      set: step.kind === 'script' ? R.scriptOpts.start(scriptOf(step.pick)) : step.kind === 'reimage' ? { signedin: ['warn'], files: [''] } : null };
  };
  // A scan step's ranges and settings, chosen in the scan window; Done puts them in the step.
  const chooseRanges = (i) => R.netjob.step({ scan: editing.job.steps[i].scan, done: (scan) => { editing.job.steps[i].scan = scan; named(); fill(); } });

  // What the scripts on the page ask for. Setting one changes the script's title, the job's name and the side.
  const asked = Object.fromEntries(['jb-edit', 'si-edit', 'sp-edit'].map((id) => [id, R.scriptOpts.on($(id), {
    of: (key) => { const s = editing && host().id === id ? editing.job.steps[Number(key)] : null; return s?.kind === 'script' ? { script: scriptOf(s.pick), set: s.set } : null; },
    where: () => (editing.job.all ? {} : { groups: editing.job.groups, clients: editing.job.clients }),
    changed: (key) => {
      const title = host().querySelector(`[data-jb-title="${key}"]`);
      if (title) title.textContent = pickName(editing.job.steps[Number(key)]);
      named();
      fill('side');
    },
  })]));
  // The services a script lists are the ones on the job's computers: read again once the Add list closes or a line is removed, after the click that did it.
  const servicesAgain = () => setTimeout(() => { if (editing) asked[host().id]?.again(); });
  const closeLists = () => {
    if (editing.picking) servicesAgain();
    editing.adding = editing.picking = false;
    fill('add');
  };

  // The page's clicks, keys and typing, on Jobs' page, Software's install page, Run scripts and Reimage computers alike; only the page open listens.
  const onClick = (e) => {
    if (!editing || e.currentTarget !== host()) return;
    const job = editing.job;
    const t = e.target;
    if (t.closest('[data-jb-leave]')) { leave(); return; }
    const save = t.closest('[data-jb-save]:not(:disabled)');
    if (save) { saveJob(save.dataset.jbSave === 'run'); return; }
    if (t.closest('[data-jb-adding]')) { const open = !editing.adding; closeLists(); editing.adding = open; fill('add'); return; }
    if (t.closest('[data-jb-picking]')) { const open = !editing.picking; closeLists(); editing.picking = open; fill('add'); return; }
    const place = t.closest('[data-jb-place]');
    if (place) { togglePlace(place.dataset.jbPlace); return; }
    const gone = t.closest('[data-jb-pcx]');
    if (gone) {
      togglePlace(gone.dataset.jbPcx);
      servicesAgain();
      return;
    }
    const sw = t.closest('[data-jb-sw]');
    if (sw) { swToggle(JSON.parse(sw.dataset.jbSw)); return; }
    const add = t.closest('[data-jb-add]');
    if (add) {
      const step = JSON.parse(add.dataset.jbAdd);
      const at = job.steps.findIndex((s) => sameStep(s, step) && ONE_EACH.includes(s.kind));
      if (at >= 0) job.steps.splice(at, 1); else job.steps.push(added(step));
      // Groups and a schedule meant for other steps are not ones to erase computers by: they are selected again.
      if (at < 0 && step.kind === 'reimage') {
        job.all = false;
        job.groups = [];
        if (!job.id && repeats(job.when)) job.when = 'once';
      }
      editing.adding = false;
      named();
      fill();
      if (at < 0 && step.kind === 'scan') chooseRanges(job.steps.length - 1);
      return;
    }
    const scanPick = t.closest('[data-jb-scan]');
    if (scanPick) { chooseRanges(Number(scanPick.dataset.jbScan)); return; }
    if ((editing.adding || editing.picking) && !t.closest('.jb-addw')) closeLists();
    const move = (from, to) => { [job.steps[from], job.steps[to]] = [job.steps[to], job.steps[from]]; named(); fill(); };
    const up = t.closest('[data-jb-up]:not(:disabled)');
    const down = t.closest('[data-jb-down]:not(:disabled)');
    const out = t.closest('[data-jb-remove]');
    if (up) move(Number(up.dataset.jbUp), Number(up.dataset.jbUp) - 1);
    else if (down) move(Number(down.dataset.jbDown), Number(down.dataset.jbDown) + 1);
    else if (out) { job.steps.splice(Number(out.dataset.jbRemove), 1); named(); fill(); }
  };
  const onKey = (e) => {
    if (!editing || e.currentTarget !== host()) return;
    if (e.key === 'Escape' && (editing.adding || editing.picking) && !document.querySelector('select:open')) closeLists();
    // Enter in Add computers or groups' box adds the first match that is not in the job yet, and empties the box for the next.
    if (e.key === 'Enter' && e.target.matches('[data-jb-findpc]')) {
      e.preventDefault();
      const hit = e.target.value.trim() && host().querySelector('[data-jb-place]:not(.in)');
      if (hit) { e.target.value = ''; hit.click(); }
    }
    // Enter in Add software's box adds the first match that is not on the page yet.
    if (e.key === 'Enter' && editing.install && e.target.matches('[data-jb-find]')) {
      e.preventDefault();
      const { groups, apps } = swHits(e.target.value);
      const hit = [...groups.map((g) => ({ kind: 'swgroup', pick: g.id })), ...apps.slice(0, SHOW).map((a) => ({ kind: 'install', pick: a.id }))].find((x) => !inInstall(x.kind, x.pick));
      if (hit) swToggle(hit);
    }
  };
  const onInput = (e) => {
    if (!editing || e.currentTarget !== host()) return;
    const job = editing.job;
    const t = e.target;
    if (t.matches('[data-jb-find]')) { host().querySelector('[data-jb-slot="offers"]').innerHTML = editing.run ? runList(t.value) : editing.install ? swList(t.value) : offerList(t.value); return; }
    if (t.matches('[data-jb-findpc]')) { host().querySelector('[data-jb-slot="pcoffers"]').innerHTML = pcOffers(t.value); return; }
    const field = t.dataset.jbF;
    if (field === 'share') { reimageOf(job).set.files = [t.value]; fill('side'); }
    if (field === 'name') { job.name = t.value; editing.named = !!t.value.trim(); fill('side'); }
    if (field === 'about') job.about = t.value;
    if (field?.startsWith('pick.') && t.tagName === 'INPUT') job.steps[Number(field.slice(5))].pick = t.value;
    if (field === 'times') { job.times = Math.max(1, Number(t.value) || 1); fill('when'); }
  };
  const onChange = (e) => {
    if (!editing || e.currentTarget !== host()) return;
    const job = editing.job;
    const t = e.target;
    if (t.dataset.jbScript !== undefined) {
      const at = job.steps.findIndex((s) => s.pick === t.dataset.jbScript);
      if (at >= 0) job.steps.splice(at, 1);
      else if (job.steps.length < 20) job.steps.push(added({ kind: 'script', pick: t.dataset.jbScript }));
      else { t.checked = false; toast('Run up to 20 scripts at a time.', 'Remove one to add another.', { tone: 'warn' }); return; }
      named();
      fill('steps');
      return;
    }
    const field = t.dataset.jbF;
    if (!field || ['name', 'about', 'times', 'share'].includes(field)) return;
    if (field === 'on') { job.on = t.checked; return; }
    if (field.startsWith('pick.')) {
      const step = job.steps[Number(field.slice(5))];
      step.pick = t.value || null;
      if (step.kind === 'script') step.set = R.scriptOpts.start(scriptOf(step.pick));
      named();
      fill(step.kind === 'script' ? 'steps' : 'side');
      return;
    }
    if (field === 'retry') job.retry = Number(t.value);
    else if (field === 'alert') job.alert = t.value === 'yes';

    else if (field === 'signedin') reimageOf(job).set.signedin = [t.value];
    else if (field === 'files' && t.value === 'copy') reimageOf(job).set.files = [''];
    else if (field === 'files') delete reimageOf(job).set.files;
    else if (field === 'day') job.day = Number(t.value);
    else job[field] = t.value;
    fill(['at', 'date', 'day', 'monthDay', 'until', 'ends'].includes(field) ? 'when' : '');
    if (field === 'files') host().querySelector('[data-jb-f="share"]')?.focus();
  };
  for (const page of [$('jb-edit'), $('si-edit'), $('sp-edit'), $('im-reimage')]) {
    page.addEventListener('click', onClick);
    page.addEventListener('keydown', onKey);
    page.addEventListener('input', onInput);
    page.addEventListener('change', onChange);
  }

  // Saving a job that reimages, turned on, says first what it erases and when.
  const saveJob = (run) => {
    const { job } = editing;
    const step = reimageOf(job);
    const on = erasedOn(job);
    if (!step || !job.on || !on.length) { storeJob(run); return; }
    const now = run || job.when === 'now';
    sure(`Reimage ${on.length < 4 ? listed(on.map((c) => c.computer)) : count(on.length, 'computer')}?`, `${erasedWords(step)} ${now ? 'It starts right away.' : `It runs ${whenWords(job).charAt(0).toLowerCase()}${whenWords(job).slice(1)}.`}`,
      now ? 'Reimage' : 'Save job', () => storeJob(run, on.length), { type: on.length > BRAKE ? String(on.length) : '' });
  };
  const storeJob = async (run, erased) => {
    const { job } = editing;
    const buttons = host().querySelectorAll('[data-jb-save]');
    buttons.forEach((b) => { b.disabled = true; });
    try {
      // Install and Run run a job set to Once, now as it is saved; one for later waits for its time.
      const r = await send('/api/jobs', { ...formOf(job), name: job.name.trim(), run, count: erased });
      if (editing.install || editing.run || editing.reimage) { installed(job, r); return; }
      const saved = job.id ? `${job.name.trim()} changed.` : `${job.name.trim()} saved.`;
      if (r.run) toast(saved, `It started: ${autoName(job)}.`);
      else if (r.problem) toast(saved, `It did not run: ${r.problem}`, { tone: 'warn' });
      else toast(saved, `${whenWords(job)}.${job.on ? '' : ' It is turned off.'}`);
      openNext = r.id;
      leave();
    } catch (e) {
      oops(e);
      buttons.forEach((b) => { b.disabled = false; });
    }
  };
  const leave = () => {
    const back = editing?.back || '#jobs';
    editing = null;
    location.hash = back;
  };
  // After Install, Run or Reimage: one that started opens Run history; a reimage, and one for later, opens Jobs with its panel.
  const installed = (job, r) => {
    const name = job.name.trim();
    const where = job.all || job.groups.length ? `${r.where} (${onOf(job).length})` : r.where;
    const steps = r.run && !reimageOf(job);
    if (r.run) toast(`${name} started.`, steps ? `On ${where}. View progress under Run history.` : `On ${where}. Its progress is under Runs.`);
    else if (r.problem) toast(`${name} saved in Jobs.`, `It did not run: ${r.problem}`, { tone: 'warn' });
    else toast(`${name} saved in Jobs.`, `${whenWords(job)}, on ${where}.`);
    openNext = steps ? '' : r.id;
    editing = null;
    location.hash = steps ? '#jobs/history' : '#jobs';
  };

  // Draws New job's page in another page's element, once the catalogue is read: made() gives the job, and how the page works.
  const openOwn = async (el, made) => {
    if (panel.is('devices')) panel.close();
    el.hidden = false;
    el.innerHTML = '<div class="jb-eskel"></div>';
    try {
      [catalog] = await Promise.all([get('/api/jobs/catalog'), data ? null : load()]);
    } catch (e) {
      el.innerHTML = `<p class="hint problem">${esc(e.message)}</p>`;
      return;
    }
    if (el.hidden) return; // left while it read
    editing = { named: false, adding: false, picking: false, was: '', el, ...made() };
    named();
    drawEditor();
    window.scrollTo(0, 0);
  };

  // --- Software's install page (#seats/install): New job's page over the Devices page, as a package's and a group's pages are ---
  let given = null; // what Install on computers… was selected on, until the page opens
  const installPage = ({ apps = [], groups = [], back = '#seats/installs' }) => {
    given = { apps, groups, back };
    location.hash = '#seats/install';
  };
  // The console says the page is shown again when roles are read again: a page being filled in stays as it is.
  const openInstall = async () => {
    if (editing?.install && !given) return;
    const want = given || { apps: [], groups: [], back: '#seats/installs' };
    given = null;
    if (!has('jobs.manage')) { location.hash = want.back; return; }
    $('page-seats').classList.add('pk-open');
    await openOwn($('si-edit'), () => {
      const steps = [...want.groups.filter(groupOf).map((id) => ({ kind: 'swgroup', pick: id, scan: null })), ...want.apps.filter(appOf).map((id) => ({ kind: 'install', pick: id, scan: null }))];
      return { job: { ...blank(), when: 'now', steps }, install: true, back: want.back };
    });
  };
  const closeInstall = () => {
    if (editing?.install) editing = null;
    $('si-edit').hidden = true;
    $('si-edit').innerHTML = '';
    if (!$('page-seats').querySelector('.pk-edit:not([hidden])')) $('page-seats').classList.remove('pk-open');
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , rest] = e.detail;
    if (page === 'seats' && rest?.[0] === 'install') openInstall();
    else if (!$('si-edit').hidden) closeInstall();
  });
  R.jobs.install = installPage; // Install on computers… on Software (installs.js, swgroups.js)

  // --- Scripts' Run scripts page (#scripts/run): New job's page over the Scripts page, with the scripts selected there ---
  let givenScripts = null;
  R.jobs.runScripts = (ids = []) => { givenScripts = ids; location.hash = '#scripts/run'; };
  const openRunPage = async () => {
    if (editing?.run && !givenScripts) return;
    const want = givenScripts || [];
    givenScripts = null;
    if (!has('jobs.manage')) { location.hash = '#scripts'; return; }
    $('page-scripts').classList.add('sr-open');
    await openOwn($('sp-edit'), () => ({ job: { ...blank(), when: 'now', fails: 'goon', steps: want.filter(scriptOf).slice(0, 20).map((id) => added({ kind: 'script', pick: id })) }, adding: !want.length, run: true, back: '#scripts' }));
  };
  const closeRunPage = () => {
    if (editing?.run) editing = null;
    $('sp-edit').hidden = true;
    $('sp-edit').innerHTML = '';
    $('page-scripts').classList.remove('sr-open');
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , rest] = e.detail;
    if (page === 'scripts' && rest?.[0] === 'run') openRunPage();
    else if (!$('sp-edit').hidden) closeRunPage();
  });

  // --- Imaging's Reimage computers page (#imaging/reimage): New job's page over the Imaging page, with the setup it was opened from ---
  let givenSetup = null;
  R.jobs.reimage = (setup = '') => { givenSetup = setup; location.hash = '#imaging/reimage'; };
  const openReimage = async () => {
    if (editing?.reimage && givenSetup === null) return;
    const want = givenSetup;
    givenSetup = null;
    if (!has('jobs.manage')) { location.hash = '#imaging'; return; }
    if (panel.is('setup')) panel.close();
    $('page-imaging').classList.add('re-open');
    await openOwn($('im-reimage'), () => ({ job: { ...blank(), when: 'now', steps: [added({ kind: 'reimage', pick: setupOf(want) ? want : null })] }, reimage: true, back: '#imaging' }));
  };
  const closeReimage = () => {
    if (editing?.reimage) editing = null;
    $('im-reimage').hidden = true;
    $('im-reimage').innerHTML = '';
    $('page-imaging').classList.remove('re-open');
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , rest] = e.detail;
    if (page === 'imaging' && rest?.[0] === 'reimage') openReimage();
    else if (!$('im-reimage').hidden) closeReimage();
  });

  // Opens a job's own page: a new one, or one from the list. The console says the page is shown again when roles are read again; the page being edited stays as it is.
  const openEditor = async (id) => {
    $('jb-list-view').hidden = true;
    $('jb-edit').hidden = false;
    if (editing && !editing.back && (editing.job.id || 'new') === id) return;
    $('jb-edit').innerHTML = '<div class="jb-eskel"></div>';
    try {
      [catalog] = await Promise.all([get('/api/jobs/catalog'), data ? null : load()]);
    } catch (e) {
      $('jb-edit').innerHTML = `<p class="hint problem">${esc(e.message)}</p>`;
      return;
    }
    if (id !== 'new' && !jobOf(id)) {
      toast('That job no longer exists.', '', { tone: 'warn' });
      leave();
      return;
    }
    const was = id === 'new' ? null : jobOf(id);
    // A job that only scans is changed in its own window, over the list.
    if (was && onlyScans(was)) {
      leave();
      edit(was);
      return;
    }
    const job = was ? formOf(was) : blank();
    job.steps.forEach((s) => {
      if (s.kind === 'script') s.set = R.scriptOpts.start(scriptOf(s.pick), s.set);
      if (s.kind === 'reimage') s.set = { signedin: s.set?.signedin || ['warn'], ...(s.set?.files ? { files: [...s.set.files] } : {}) };
    });
    editing = { job, named: !!was, adding: false, picking: false, was: was?.name || '', el: $('jb-edit') };
    if (panel.is('job')) panel.close();
    drawEditor();
  };
  const showList = () => {
    editing = null;
    $('jb-edit').hidden = true;
    $('jb-edit').innerHTML = '';
    $('jb-list-view').hidden = false;
    if (!data) R.skeleton($('jb-table'), 'rows', 6);
    else draw();
    load();
  };

  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] !== 'jobs') return;
    const sub = e.detail[2]?.[0];
    if (sub && sub !== 'history') openEditor(sub);
    else showList();
  });
  // The count beside Jobs in the rail, once someone who can see jobs is signed in.
  document.addEventListener('rabbidlab:me', () => { if ((has('jobs.view') || has('jobs.manage')) && !data) load(); });
})();
