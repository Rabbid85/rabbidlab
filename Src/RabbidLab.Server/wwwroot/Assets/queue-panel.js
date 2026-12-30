// a job from Activity in the side panel, with its steps, its computers and what they wrote
(() => {
  const R = window.RabbidLab;
  const Q = R.queue;
  const { esc, svg, has, panel, get, oops, head, section, strip, qa } = R;

  const STEP_STATES = {
    done: 'Done',
    running: 'Running',
    failed: 'Failed',
    skipped: 'Not run',
    queued: 'Queued',
    waiting: 'Not started',
  };

  const COMPUTER_STATES = {
    waiting: 'Queued',
    running: 'Running',
    done: 'Completed',
    failed: 'Failed',
    refused: 'Rejected',
    noanswer: 'No response',
    cancelled: 'Cancelled',
    expired: 'Was off',
  };

  const TIME_LABELS = { running: 'Started', queued: 'Queued', scheduled: 'Runs' };
  const FEW = 3;

  let shown = null;
  // what each computer wrote, by device job and computer
  const outputs = new Map();
  // the ones someone opened or closed by hand
  const flipped = new Set();

  const hasFailed = (computer) => ['failed', 'refused', 'noanswer'].includes(computer.state);
  const outputKey = (device, computer) => `${device}:${computer.client}`;

  // --- the steps ---
  function stepState(step) {
    // its first step says running while the whole job still waits
    return shown.row.state === 'queued' && step.state === 'running' ? 'queued' : step.state;
  }

  function stepText(step) {
    const state = stepState(step);
    const started = step.done > 0 || !['waiting', 'queued', 'skipped'].includes(state);
    if (step.of > 1 && started) {
      return `${step.done} of ${step.of}`;
    }
    if (state === 'waiting' && shown.row.state === 'scheduled') {
      return '';
    }
    return STEP_STATES[state] || '';
  }

  function stepLine(step) {
    const state = stepState(step);
    const mark = Q.states[state]?.mark;
    const note = step.note ? `<small>${esc(step.note)}</small>` : '';
    const script = !step.text ? '' : `
      <details class="qu-what">
        <summary>${esc(step.limits)}</summary>
        <pre class="code-box">${esc(step.text)}</pre>
      </details>`;

    return `
      <li class="${esc(state)}">
        <i>${mark ? svg(mark) : ''}</i>
        <span class="two">
          <b>${esc(step.name)}</b>
          ${note}
          ${script}
        </span>
        <small>${esc(stepText(step))}</small>
      </li>`;
  }

  function stepsSection() {
    const { steps, why } = shown;
    const alreadySaid = steps.some((step) => step.note?.includes(why));
    const problem = why && !alreadySaid ? `<p class="jb-why">${svg('alert')}${esc(why)}</p>` : '';
    return section('Steps', `<ol class="qu-steps">${steps.map(stepLine).join('')}</ol>${problem}`);
  }

  // --- the computers ---
  function computerText(computer) {
    const device = R.devices.computers()?.find((known) => known.id === computer.client);
    if (computer.state === 'waiting' && device && R.devices.stateOf(device) === 'offline') {
      return 'Offline. It runs when the computer is back online';
    }
    return computer.problem || COMPUTER_STATES[computer.state] || computer.state;
  }

  // open by itself when there are only a few, or for the first ones that failed
  function isOpen(computer, index) {
    if (!computer.steps.length) {
      return false;
    }
    const byItself = shown.computers.length <= FEW || (hasFailed(computer) && index < FEW);
    return byItself !== flipped.has(`${shown.row.id}:${computer.client}`);
  }

  function outputOf(computer, step) {
    const output = outputs.get(outputKey(step.device, computer));
    const exit = step.timedOut ? 'timed out' : `exit code ${step.exit ?? 'unknown'}`;
    const text = output ? `<pre class="code-box">${esc(output[step.i]?.trim() || 'No output.')}</pre>` : '';
    return `
      <p class="job-step">
        <b>${esc(step.title)}</b>
        <small>${exit} · ${R.duration(step.seconds)}</small>
      </p>
      ${text}`;
  }

  function computerLine(computer, index) {
    const open = isOpen(computer, index);
    const button = !computer.steps.length ? '' : `
      <button type="button" class="small" data-qu-out="${esc(computer.client)}">
        ${open ? 'Hide output' : 'Show output'}
      </button>`;
    const output = open ? `<div>${computer.steps.map((step) => outputOf(computer, step)).join('')}</div>` : '';

    return `
      <div class="qu-pc${hasFailed(computer) ? ' bad' : ''}">
        <b>${esc(computer.name)}</b>
        <span>${esc(computerText(computer))}</span>
        ${button}
        ${output}
      </div>`;
  }

  function computersSection() {
    const { computers } = shown;
    return computers.length ? section('Computers', `<div class="qu-pcs">${computers.map(computerLine).join('')}</div>`) : '';
  }

  async function readOutput(device, computer) {
    const key = outputKey(device, computer);
    const { id } = shown.row;
    // null while it's on its way
    outputs.set(key, null);

    try {
      const answer = await get(`/api/devices/jobs/${device}/output/${encodeURIComponent(computer.client)}`);
      outputs.set(key, answer.output);
    } catch {
      // the next redraw asks again
      outputs.delete(key);
      return;
    }

    if (panel.shows('queue', id)) {
      draw();
    }
  }

  function readOutputs() {
    shown.computers.filter(isOpen).forEach((computer) => {
      const devices = new Set(computer.steps.map((step) => step.device));
      [...devices]
        .filter((device) => !outputs.has(outputKey(device, computer)))
        .forEach((device) => readOutput(device, computer));
    });
  }

  // --- the panel ---
  function buttons(row) {
    const seesJobs = row.person || has('jobs.view') || has('jobs.manage');
    const seesWorkflows = row.person || has('seats.workflows');
    const actions = row.can.map((action) => {
      const { icon, label } = Q.actions[action];
      return qa(`data-qu-do="${action}"`, icon, label);
    });

    return [
      ...actions,
      row.job && seesJobs ? qa('data-qu-job', 'history', 'Open job') : '',
      row.workflow && seesWorkflows ? qa('data-qu-workflow', 'org', 'Open workflow') : '',
      row.person && row.user ? qa('data-qu-user', 'user', 'Open user') : '',
    ].join('');
  }

  function draw() {
    const { row, about } = shown;
    const scroll = panel.body.scrollTop;

    panel.body.innerHTML = [
      head(Q.icon(row), row.name, Q.statusText(row)),
      `<div class="dw-bar">${buttons(row)}</div>`,
      strip([
        [row.person ? 'User' : 'Runs on', esc(row.on)],
        ['Started by', esc(Q.startedBy(row))],
        [TIME_LABELS[row.state] || 'Finished', esc(Q.timeText(row.at))],
      ]),
      about ? `<p class="dw-how">${esc(about)}</p>` : '',
      stepsSection(),
      computersSection(),
      R.activity.relatedHtml({ job: row.name, by: Q.startedBy(row) }),
    ].join('');

    panel.body.scrollTop = scroll;
    readOutputs();
  }

  function update(id, detail) {
    shown = detail;
    draw();
  }

  async function toggle(id) {
    if (panel.shows('queue', id)) {
      panel.close();
      return;
    }

    try {
      update(id, await Q.readDetail(id));
      panel.body.scrollTop = 0;
      panel.open('queue', id);
      R.activity.markOpenRow();
    } catch (error) {
      oops(error);
    }
  }

  function flip(client) {
    const key = `${shown.row.id}:${client}`;
    if (!flipped.delete(key)) {
      flipped.add(key);
    }
    draw();
  }

  panel.body.addEventListener('click', (event) => {
    if (!panel.is('queue')) {
      return;
    }

    const { row } = shown;
    const clicked = (selector) => event.target.closest(selector);
    const action = clicked('[data-qu-do]');
    const output = clicked('[data-qu-out]');

    if (action) {
      Q.act([row], action.dataset.quDo);
    } else if (output) {
      flip(output.dataset.quOut);
    } else if (clicked('[data-qu-job]')) {
      R.jobs.open(row.job);
    } else if (clicked('[data-qu-workflow]')) {
      const pages = row.person ? R.flows : R.workflows;
      pages.show(row.workflow);
    } else if (clicked('[data-qu-user]')) {
      R.adOpenUser(row.user);
    }
  });

  Q.panel = { toggle, update, detail: () => shown };
})();
