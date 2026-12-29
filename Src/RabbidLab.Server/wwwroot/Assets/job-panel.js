// Jobs: one job in the side panel, with its steps, its runs and its settings
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { esc, svg, has, panel, get, oops, head, section, strip, qa, none, badge } = R;

  const STEP_STATES = {
    done: { tone: 'online', text: 'Done' },
    failed: { tone: 'bad', text: 'Failed' },
    running: { tone: 'run', text: 'Running' },
    waiting: { tone: 'offline', text: 'Not started' },
    skipped: { tone: 'offline', text: 'Not run' },
  };

  const NO_ROLE = 'Your roles cannot do every step of this job on every computer it runs on.';

  // runs is null until they're read
  let read = { job: '', runs: null };
  // runs opened or closed by hand
  const openRuns = new Map();

  // --- a run ---
  function startedBy(run) {
    if (run.by === 'Schedule') {
      return 'by the schedule';
    }
    return run.by === 'Try again' ? `tried again (try ${run.try + 1})` : `by ${run.by}`;
  }

  function tally(run) {
    const words = { running: 'Running', skipped: 'Skipped' }[run.state];
    if (words) {
      return words;
    }
    if (!run.of) {
      return run.state === 'failed' ? 'Failed' : 'Done';
    }
    return [
      `${run.done} of ${run.of}`,
      run.failed && `${run.failed} failed`,
      run.off && `${run.off} off`,
    ].filter(Boolean).join(', ');
  }

  function runStep(step) {
    const { tone, text } = STEP_STATES[step.state] || STEP_STATES.waiting;
    const note = step.note ? `<small>${esc(step.note)}</small>` : '';
    const button = step.device && J.seesDevices()
      ? `<button type="button" class="small" data-jb-device="${esc(step.device)}">Each computer</button>`
      : '';
    return `
      <li>
        <span class="state ${tone}">${text}</span>
        <span class="two">
          <b>${esc(step.title)}</b>
          ${note}
        </span>
        ${button}
      </li>`;
  }

  function runProblem(run) {
    if (run.state === 'skipped') {
      return `<p class="dw-how">${esc(run.problem)}</p>`;
    }
    return run.problem ? `<p class="jb-why">${svg('alert')}${esc(run.problem)}</p>` : '';
  }

  function runLine({ brief: run, steps }, index) {
    const isOpen = openRuns.get(run.id) ?? index === 0;
    const tone = { failed: 'bad', running: 'run' }[run.state] || '';
    const done = run.of ? run.done : Number(run.state === 'done');
    const again = run.again ? `<p class="dw-how">It is tried again ${esc(J.nextWords(run.again).toLowerCase())}.</p>` : '';

    return `
      <details class="jb-run" data-jb-run="${esc(run.id)}"${isOpen ? ' open' : ''}>
        <summary>
          <b>${esc(J.pastWords(run.started))}</b>
          ${J.bar(done, run.of || 1, tone)}
          <span>${esc(tally(run))}</span>
          <small>${esc(startedBy(run))}</small>
        </summary>
        ${runProblem(run)}
        ${again}
        <ol class="jb-rsteps">${steps.map(runStep).join('')}</ol>
      </details>`;
  }

  function runsSection(runs) {
    if (!runs) {
      return section('Runs <small></small>', '<div data-jb-skel></div>');
    }
    const body = !runs.length ? none('Not run yet.') : `
      <div class="jb-runs">${runs.map(runLine).join('')}</div>
      <p class="dw-how">The newest 100 runs are kept, for up to 90 days.</p>`;
    return section(`Runs <small>${runs.length}</small>`, body);
  }

  // --- the other parts ---
  function buttons(job) {
    if (!J.canManage()) {
      return '';
    }
    const canRun = job.canChange && !J.hasNoComputers(job);
    return `
      <div class="dw-bar">
        ${R.editButton('data-jb-edit', job.canChange ? '' : NO_ROLE)}
        ${canRun ? qa('data-jb-runnow', 'play', 'Run now') : ''}
        ${job.canChange ? qa('data-jb-on', 'power', job.on ? 'Turn off' : 'Turn on') : ''}
      </div>`;
  }

  function stepsSection(job) {
    const steps = job.steps.map((step) => `
      <li>
        ${svg(J.icon(step.kind) || 'history')}
        <span>${esc(step.title)}</span>
      </li>`);
    return section('Steps', `<ol class="jb-plist">${steps.join('')}</ol>`);
  }

  function workflowsSection(job) {
    if (!job.workflows.length) {
      return '';
    }
    const canOpen = has('seats.workflows');
    const lines = job.workflows.map((workflow) => `
      <div class="mrow${canOpen ? ' acc-row' : ''}" data-jb-flow="${esc(workflow.id)}">
        <span class="pic small">${svg('org')}</span>
        <div class="two">
          <b>${esc(workflow.name)}</b>
          <small>${esc(R.workflows.whenText(workflow))}</small>
        </div>
        ${canOpen ? svg('right', 'acc-go') : ''}
      </div>`);
    const title = `Run by workflows <small>${job.workflows.length}</small>`;
    return section(title, `<div class="dw-list">${lines.join('')}</div>`);
  }

  function settingsOf(job) {
    const settings = [];
    const reimage = J.reimageStep(job);
    const onComputers = job.computers !== null;

    if (reimage) {
      const { files, signedin } = reimage.set || {};
      settings.push(
        ['User files', files ? `Copied to ${files[0]} first` : 'Erased'],
        ['If someone is signed in', J.choiceText('signedin', signedin?.[0] || 'warn')]);
    }
    if (J.repeats(job.when)) {
      settings.push(['If it is still running when it is due again', J.choiceText('busy', job.busy)]);
    }
    if (!reimage) {
      settings.push(['If a run fails', J.choiceText('retry', job.retry)]);
    }
    if (onComputers) {
      settings.push(
        ['If a step fails on a computer', J.choiceText('fails', job.fails)],
        ['If a computer is off', J.choiceText('offline', job.offline)]);
    }
    settings.push(['When a run fails', J.choiceText('alert', job.alert ? 'yes' : 'no')]);
    return settings;
  }

  function settingsSection(job) {
    const lines = settingsOf(job).map(([label, text]) => `<dt>${esc(label)}</dt><dd>${esc(text)}</dd>`);
    return section('Settings', `<dl class="jb-dl">${lines.join('')}</dl>`);
  }

  // --- the panel ---
  function draw(job) {
    const scroll = panel.body.scrollTop;
    const runs = read.job === job.id ? read.runs : null;
    const when = J.whenWords(job);
    const saved = `Saved by ${job.by || 'someone'} ${R.when(job.changed)}. It runs with what their roles allowed then.`;

    panel.body.innerHTML = [
      head(J.icon(job.steps[0]?.kind) || 'history', job.name, when),
      buttons(job),
      job.about ? `<p class="dw-how">${esc(job.about)}</p>` : '',
      strip([
        ['Runs on', esc(J.whereText(job))],
        ['When', esc(when)],
        ['Next run', esc(J.nextText(job))],
        ['Status', badge(...J.statusOf(job))],
      ]),
      stepsSection(job),
      workflowsSection(job),
      runsSection(runs),
      settingsSection(job),
      `<p class="dw-how">${esc(saved)}</p>`,
    ].join('');

    if (!runs) {
      R.skeleton(panel.body.querySelector('[data-jb-skel]'), 'rows', 3);
    }
    panel.body.scrollTop = scroll;
  }

  async function open(job) {
    if (read.job !== job.id) {
      read = { job: job.id, runs: null };
    }
    draw(job);
    panel.body.scrollTop = 0;
    panel.open('job', job.id);
    J.markOpenRow();

    try {
      const runs = await get(`/api/jobs/${job.id}/runs`);
      // slow answer, another job is open by now
      if (panel.shows('job', job.id)) {
        read = { job: job.id, runs };
        redraw();
      }
    } catch (error) {
      oops(error);
    }
  }

  function redraw() {
    if (!panel.is('job')) {
      return;
    }
    const job = J.find(panel.key);
    if (job) {
      draw(job);
    } else {
      panel.close();
    }
  }

  // toggle doesn't bubble
  panel.body.addEventListener('toggle', (event) => {
    const run = event.target.dataset?.jbRun;
    if (run) {
      openRuns.set(run, event.target.open);
    }
  }, true);

  panel.body.addEventListener('click', (event) => {
    const job = panel.is('job') && J.find(panel.key);
    if (!job) {
      return;
    }

    const clicked = (selector) => event.target.closest(selector);
    if (clicked('[data-jb-edit]')) {
      J.edit(job);
    } else if (clicked('[data-jb-runnow]')) {
      J.runNow([job]);
    } else if (clicked('[data-jb-on]')) {
      J.turnOn([job], !job.on);
    } else if (clicked('.acc-row[data-jb-flow]')) {
      R.workflows.show(clicked('[data-jb-flow]').dataset.jbFlow);
    } else if (clicked('[data-jb-device]')) {
      R.devices.openJob(clicked('[data-jb-device]').dataset.jbDevice);
    }
  });

  J.panel = {
    open,
    redraw,
    runs: () => read,
    setRuns: (runs) => {
      read = runs;
    },
  };
})();
