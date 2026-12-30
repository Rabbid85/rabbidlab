// A job on computers, in the side panel: what it did on each one, and a computer's Run history tab
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, get, panel, when, has, oops, qa, head, section, none, below } = R;

  const FIRST_CLIENT = '1.1.168';
  const READ_EVERY = 3000;
  const STOP_READING_AFTER = 10 * 60000;
  const LANGUAGES = { powershell: 'PowerShell', cmd: 'Command' };

  const ICONS = {
    job: 'history',
    workflow: 'org',
    script: 'code',
    install: 'box',
    restart: 'restart',
    shutdown: 'power',
    lock: 'lock',
    signout: 'logout',
    message: 'message',
    updates: 'updates',
    check: 'refresh',
    client: 'download',
    gpupdate: 'policy',
    printer: 'printer',
  };

  const STATES = {
    waiting: ['waiting', 'Pending'],
    running: ['run', 'Running'],
    done: ['online', 'Completed'],
    failed: ['bad', 'Failed'],
    refused: ['bad', 'Rejected'],
    noanswer: ['bad', 'No response'],
    cancelled: ['offline', 'Cancelled'],
    expired: ['offline', 'Was off'],
  };

  const isOld = (computer) => below(computer.version, FIRST_CLIENT);
  const stateName = (state) => STATES[state]?.[1] || state;

  function stateMark(state) {
    const [tone, name] = STATES[state] || ['offline', state];
    return `<span class="state ${tone}">${esc(name)}</span>`;
  }

  function jobTitle(job) {
    if (job.kind === 'job') {
      return `Job: ${job.title}`;
    }
    if (job.kind === 'workflow') {
      return `Workflow: ${job.title}`;
    }
    if (job.kind !== 'script') {
      return job.title;
    }
    return job.title === 'A script typed in' ? 'Run an ad hoc script' : `Run script: ${job.title}`;
  }

  // --- the panel ---
  let job = null;
  let jobText = '';
  const outputs = new Map(); // job:computer, what each step wrote
  const asked = new Set();

  const isShown = (id) => panel.shows('devices', `job:${id}`);
  const outputKey = (target) => `${job.id}:${target.client}`;
  const isPending = (target) => target.state === 'waiting' || target.state === 'running';

  function whyWaiting(target) {
    if (target.problem || target.state !== 'waiting') {
      return target.problem || '';
    }

    const computer = D.computers().find((c) => c.id === target.client);
    if (computer && isOld(computer)) {
      return `The client is older than ${FIRST_CLIENT}. The job runs after the client updates.`;
    }
    if (computer && D.stateOf(computer) === 'offline') {
      return `Offline. The job runs when the computer is back online, until ${when(job.expires)}.`;
    }
    return 'The client starts the job within a few seconds.';
  }

  function stepHtml(step, index, output) {
    const title = job.steps[index]?.title || `Step ${index + 1}`;
    const ended = step.timedOut ? 'timed out' : `exit code ${step.exit ?? 'unknown'}`;

    return `
      <p class="job-step">
        <b>${esc(title)}</b>
        <small>${ended} · ${R.duration(step.seconds)}</small>
      </p>
      ${output ? `<pre class="code-box">${esc(output[index] || '(no output)')}</pre>` : ''}`;
  }

  function targetHtml(target) {
    const why = whyWaiting(target);
    const output = outputs.get(outputKey(target));
    const steps = target.steps.map((step, i) => stepHtml(step, i, output)).join('');
    const showOutput = target.steps.length && !output
      ? `<button type="button" class="small" data-job-out="${esc(target.client)}">${svg('eye')}Show output</button>`
      : '';

    const body = (why ? `<p class="dw-how">${esc(why)}</p>` : '') + steps + showOutput;
    return section(esc(target.computer), body, stateMark(target.state));
  }

  function cancelBar() {
    const waiting = job.targets.filter((target) => target.state === 'waiting').length;
    if (!waiting) {
      return '';
    }

    const howMany = waiting === job.targets.length ? '' : `${waiting} `;
    const label = `Cancel for the ${howMany}computer${waiting === 1 ? '' : 's'} still pending`;
    return `<div class="dw-bar">${qa('data-job-cancel', 'x', label)}</div>`;
  }

  function scriptHtml(step) {
    const language = LANGUAGES[step.language] || step.language;

    return `
      <details class="job-what">
        <summary>
          <b>${esc(step.title)}</b>
          <small>${esc(language)} · time limit ${step.minutes} min</small>
        </summary>
        <pre class="code-box">${esc(step.text)}</pre>
      </details>`;
  }

  function drawJob() {
    panel.body.innerHTML = head(ICONS[job.kind] || 'code', jobTitle(job), `${when(job.at)} · by ${R.personName(job.by)}`)
      + cancelBar()
      + job.targets.map(targetHtml).join('')
      + section('Steps', job.steps.map(scriptHtml).join(''));
  }

  async function readOutput(target) {
    const id = job.id;
    const key = outputKey(target);
    outputs.set(key, []);

    try {
      const { output } = await get(`/api/devices/jobs/${encodeURIComponent(id)}/output/${encodeURIComponent(target.client)}`);
      outputs.set(key, output);
      if (job.id === id && isShown(id)) {
        drawJob();
      }
    } catch {
      outputs.delete(key);
    }
  }

  // a few computers get theirs right away, with more than that you click for it
  function readOutputs() {
    const isSmall = job.targets.length <= 5;

    for (const target of job.targets) {
      const key = outputKey(target);
      if (target.steps.length && !outputs.has(key) && (isSmall || asked.has(key))) {
        asked.delete(key);
        readOutput(target);
      }
    }
  }

  // false when nothing changed since the last read
  async function readJob(id) {
    const answer = await get(`/api/devices/jobs/${encodeURIComponent(id)}`);
    const text = JSON.stringify(answer);
    if (job?.id === id && text === jobText) {
      return false;
    }

    job = answer;
    jobText = text;
    return true;
  }

  let timer = null;

  function keepReading() {
    const shouldRead = () => job && isShown(job.id) && job.targets.some(isPending) && !document.hidden;
    if (timer || !shouldRead()) {
      return;
    }

    const stopAt = Date.now() + STOP_READING_AFTER;
    timer = setInterval(async () => {
      if (!shouldRead() || Date.now() > stopAt) {
        clearInterval(timer);
        timer = null;
        return;
      }

      try {
        const changed = await readJob(job.id);
        if (changed && isShown(job.id)) {
          drawJob();
          readOutputs();
        }
      } catch {
        // next round tries again
      }
    }, READ_EVERY);
  }

  async function openJob(id) {
    if (!isShown(id)) {
      panel.body.innerHTML = `${head('code', 'Job', '')}<div data-job-skel></div>`;
      R.skeleton(panel.body.querySelector('[data-job-skel]'), 'rows', 4);
      panel.open('devices', `job:${id}`);
      D.mark();
    }

    try {
      jobText = '';
      await readJob(id);
    } catch (error) {
      const placeholder = isShown(id) && panel.body.querySelector('[data-job-skel]');
      if (placeholder) {
        placeholder.outerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
      } else {
        oops(error);
      }
      return;
    }

    if (isShown(id)) {
      drawJob();
      readOutputs();
      keepReading();
    }
  }

  async function cancelJob() {
    try {
      await send(`/api/devices/jobs/${encodeURIComponent(job.id)}/cancel`);
      await openJob(job.id);
    } catch (error) {
      oops(error);
    }
  }

  panel.el.addEventListener('click', (event) => {
    // the Run history tab is in a computer's own panel
    const row = event.target.closest('[data-job-open]');
    if (row) {
      openJob(row.dataset.jobOpen);
      return;
    }
    if (!job || !isShown(job.id)) {
      return;
    }

    const showOutput = event.target.closest('[data-job-out]');
    if (showOutput) {
      asked.add(`${job.id}:${showOutput.dataset.jobOut}`);
      readOutputs();
    } else if (event.target.closest('[data-job-cancel]')) {
      cancelJob();
    }
  });

  // --- a computer's Run history tab ---
  const PERMISSIONS = ['seats.scripts.run', 'seats.scripts.edit', 'seats.actions', 'seats.installs', 'seats.workflows'];
  const canSeeJobs = () => PERMISSIONS.some((permission) => has(permission));
  const history = {}; // computer id, { jobs } or { problem }

  function historyRow(item) {
    return `
      <div class="mrow job-row" data-job-open="${esc(item.id)}">
        <div class="two">
          <b>${esc(jobTitle(item))}</b>
          <small>${esc(`${when(item.at)} · ${R.personName(item.by)}`)}</small>
        </div>
        ${stateMark(item.state)}
      </div>`;
  }

  function historyCount(computer) {
    const { jobs, problem } = history[computer.id] || {};
    if (jobs) {
      return jobs.length;
    }
    return problem ? '–' : null;
  }

  function historyHtml(computer) {
    const { jobs, problem } = history[computer.id] || {};
    if (problem) {
      return section('Jobs', none(problem));
    }
    if (!jobs) {
      return section('Jobs', '<div data-seat-skel></div>');
    }

    const list = jobs.length ? `<div class="dw-list seat-list">${jobs.map(historyRow).join('')}</div>` : none('No jobs.');
    return section(`Jobs <small>${jobs.length}</small>`, list);
  }

  const canSeeHistory = (computer) => canSeeJobs() && !computer.server;

  async function readHistory(computer) {
    if (!canSeeHistory(computer)) {
      return;
    }

    try {
      const jobs = await get(`/api/devices/jobs?client=${encodeURIComponent(computer.id)}`);
      history[computer.id] = { jobs };
    } catch (error) {
      history[computer.id] = { problem: `Could not load jobs. ${error.message}` };
    }
    D.panelAgain();
  }

  D.addTab({
    key: 'jobs',
    label: 'Run history',
    can: canSeeHistory,
    count: historyCount,
    draw: historyHtml,
    opened: readHistory,
  });

  // what to add to a question when some computers get the job later
  function laterNote(computers, within) {
    const all = computers.length;
    const offline = computers.filter((computer) => D.stateOf(computer) === 'offline').length;
    const old = computers.filter(isOld).length;
    let note = '';

    if (offline && offline < all) {
      const areOffline = offline === 1 ? 'is offline and receives' : 'are offline and receive';
      note += ` ${offline} ${areOffline} the job when back online, ${within}.`;
    } else if (offline && all === 1) {
      note += ` The computer is offline. The job runs when it is back online, ${within}.`;
    } else if (offline) {
      note += ` The computers are offline. The job runs when they are back online, ${within}.`;
    }

    if (old && all === 1) {
      note += ` The client is older than ${FIRST_CLIENT}. The job runs after the client updates.`;
    } else if (old) {
      const haveOld = old === 1 ? 'has' : 'have';
      const getIt = old === 1 ? 'receives' : 'receive';
      note += ` ${old} ${haveOld} a client older than ${FIRST_CLIENT} and ${getIt} the job after updating.`;
    }

    return note;
  }

  D.openJob = openJob;
  D.keepReadingJob = keepReading;
  D.jobIcon = (kind) => ICONS[kind];
  D.jobStateName = stateName;
  D.later = laterNote;
  D.languages = LANGUAGES;
})();
