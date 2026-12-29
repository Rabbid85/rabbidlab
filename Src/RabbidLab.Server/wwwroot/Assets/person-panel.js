// Jobs and workflows for people in the side panel, with their newest runs
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { esc, svg, panel, toast, sure, get, send, oops, when } = R;
  const { head, section, strip, facts, qa, none, badge } = R;

  const RUN_LABELS = { first: 'New user…', last: 'Offboard…', hand: 'Run…' };

  // runs is null until they're read
  let read = { key: '', runs: null };

  // --- what both show ---
  const ifCanManage = (buttons) => (R.personJobs.canManage() ? buttons : '');
  const copyAndDelete = () => qa('data-pj-copy', 'copy', 'Copy') + qa('data-pj-del', 'trash', 'Delete');

  const aboutText = ({ about }) => (about ? `<p class="dw-how">${esc(about)}</p>` : '');

  function fieldText({ kind, required, choices }) {
    const type = `${P.FIELDS[kind] || kind}${required ? ', required' : ''}`;
    return choices?.length ? `${type}: ${choices.join(', ')}` : type;
  }

  function asksSection(fields) {
    const rows = fields.map((field) => [field.label, esc(fieldText(field))]);
    return section('Asks for', rows.length ? facts(rows, 'wide') : none('Nothing but the user.'));
  }

  // two jobs asking for the same thing only ask once
  function fieldsOf(workflow) {
    const fields = new Map();
    for (const { id } of workflow.jobs) {
      for (const field of R.personJobs.get(id)?.fields || []) {
        const key = field.label.toLowerCase();
        fields.set(key, { ...field, required: field.required || !!fields.get(key)?.required });
      }
    }
    return [...fields.values()];
  }

  function runLine(plan, index) {
    const [word, tone] = P.RUN_STATES[plan.state] || P.RUN_STATES.done;
    const ran = plan.stages.find((stage) => stage.ran)?.ran || plan.day;
    const canUndo = plan.canChange && plan.stages.some((stage) => stage.created || stage.changes.length);
    const undo = canUndo
      ? `<button type="button" class="dw-link" data-pj-undo="${esc(plan.id)}">${svg('restart')}Undo run</button>`
      : '';
    return `
      <details class="jb-run pj-run"${index ? '' : ' open'} data-pj-plan="${esc(plan.id)}">
        <summary>
          <b>${esc(plan.name)}</b>
          <small>${esc(when(ran))}</small>
          ${badge(word, tone)}
        </summary>
        <div>
          ${P.timeline(plan)}
          <p class="pj-by">
            <span>${esc(`Started by ${plan.by}`)}</span>
            ${undo}
          </p>
        </div>
      </details>`;
  }

  function runsSection() {
    if (!read.runs) {
      return section('Recent runs', '<div data-pj-skel></div>');
    }
    const body = read.runs.length ? `<div class="jb-runs">${read.runs.map(runLine).join('')}</div>` : none('Not run yet.');
    return section('Recent runs', body);
  }

  const modified = ({ changed, by }) => (by ? R.modified(changed, by) : '');

  function linkRow({ attribute, icon, name, note, canOpen }) {
    return `
      <div class="mrow${canOpen ? ' acc-row' : ''}" ${attribute}>
        <span class="pic small">${svg(icon)}</span>
        <div class="two">
          <b>${esc(name)}</b>
          <small>${esc(note)}</small>
        </div>
        ${canOpen ? svg('right', 'acc-go') : ''}
      </div>`;
  }

  // --- a workflow ---
  function workflowJob(job, start) {
    return linkRow({
      attribute: `data-pj-job="${esc(job.id)}"`,
      icon: 'history',
      name: job.name || '(deleted job)',
      note: `${P.dayWords(job.days, start)}: ${job.steps.join(' → ')}`,
      canOpen: !!job.name,
    });
  }

  function drawWorkflow(workflow) {
    const { name, jobs, on, when: start } = workflow;
    const { text, on: runsOn } = P.STARTS[start];
    const rows = jobs.map((job) => workflowJob(job, start));
    return [
      head('org', name, text),
      `<div class="dw-bar">
        ${ifCanManage(R.editButton('data-pj-edit'))}
        ${on ? qa('data-pj-run', 'play', RUN_LABELS[start]) : ''}
        ${ifCanManage(qa('data-pj-on', 'power', on ? 'Disable' : 'Enable') + copyAndDelete())}
      </div>`,
      aboutText(workflow),
      strip([
        ['Starts when', esc(text)],
        ['Runs on', runsOn],
        ['Status', on ? badge('Enabled', 'green') : badge('Disabled', 'grey')],
      ]),
      section(`Jobs <small>${jobs.length}</small>`, `<div class="dw-list wf-jobs">${rows.join('')}</div>`),
      asksSection(fieldsOf(workflow)),
      runsSection(),
      modified(workflow),
    ];
  }

  // --- a job ---
  // {Field} stands out from the rest of the sentence
  const markFields = (text) => esc(text).replace(/\{([^{}]+)\}/g, '<span class="pj-tok">$1</span>');

  function jobStep({ kind, sentence }) {
    return `
      <li>
        ${svg(P.ICONS[kind] || 'history')}
        <span>${markFields(sentence)}</span>
      </li>`;
  }

  function workflowsSection({ workflows }) {
    const rows = workflows.map((workflow) => linkRow({
      attribute: `data-pj-flow="${esc(workflow.id)}"`,
      icon: 'org',
      name: workflow.name,
      note: P.STARTS[workflow.when].text,
      canOpen: true,
    }));
    const body = rows.length ? `<div class="dw-list">${rows.join('')}</div>` : none('None.');
    return section(`Run by workflows <small>${rows.length || ''}</small>`, body);
  }

  function drawJob(job) {
    const { name, steps, fields, makes, goon } = job;
    return [
      head(P.ICONS[steps[0]?.kind] || 'history', name, makes ? 'Runs on a new user' : 'Runs on a user'),
      `<div class="dw-bar">
        ${ifCanManage(R.editButton('data-pj-edit'))}
        ${qa('data-pj-run', 'play', 'Run…')}
        ${ifCanManage(copyAndDelete())}
      </div>`,
      aboutText(job),
      section(`Steps <small>${steps.length}</small>`, `<ol class="jb-plist">${steps.map(jobStep).join('')}</ol>`),
      asksSection(fields),
      workflowsSection(job),
      runsSection(),
      section('Settings', `
        <dl class="jb-dl">
          <dt>If a step fails</dt>
          <dd>${goon ? 'Run the rest' : 'Stop there'}</dd>
        </dl>`),
      modified(job),
    ];
  }

  // --- opening ---
  const KINDS = {
    pflow: { path: 'flows', find: (id) => R.flows.get(id), draw: drawWorkflow },
    pjob: { path: 'jobs', find: (id) => R.personJobs.get(id), draw: drawJob },
  };

  const keyOf = (kind, id) => `${KINDS[kind].path}/${id}`;
  const openKind = () => Object.keys(KINDS).find((kind) => panel.is(kind));

  function draw(kind, item) {
    panel.body.innerHTML = KINDS[kind].draw(item).join('');
    const loading = panel.body.querySelector('[data-pj-skel]');
    if (loading) {
      R.skeleton(loading, 'rows', 2);
    }
  }

  function redraw() {
    const kind = openKind();
    if (!kind) {
      return;
    }
    const item = KINDS[kind].find(panel.key);
    if (!item) {
      panel.close();
      return;
    }

    const runs = () => [...panel.body.querySelectorAll('[data-pj-plan]')];
    const isOpen = new Map(runs().map((run) => [run.dataset.pjPlan, run.open]));
    const scroll = panel.body.scrollTop;
    draw(kind, item);
    for (const run of runs()) {
      run.open = isOpen.get(run.dataset.pjPlan) ?? run.open;
    }
    panel.body.scrollTop = scroll;
  }

  async function readRuns() {
    if (!openKind()) {
      return;
    }

    const { key } = read;
    try {
      const runs = await get(`/api/people/${key}/runs`);
      // another one was opened in the meantime
      if (read.key !== key || JSON.stringify(runs) === JSON.stringify(read.runs)) {
        return;
      }
      read.runs = runs;
    } catch (error) {
      if (read.key !== key || read.runs) {
        return;
      }
      read.runs = [];
      oops(error);
    }
    redraw();
  }

  function open(kind, item) {
    const key = keyOf(kind, item.id);
    if (read.key !== key) {
      read = { key, runs: null };
    }
    draw(kind, item);
    panel.open(kind, item.id);
    readRuns();
  }

  // --- the buttons ---
  async function deleteAccount(plan) {
    try {
      await send(`/api/ad/users/${encodeURIComponent(plan.username)}/delete`);
      // its later jobs would only fail without the account
      if (P.nextStage(plan)) {
        await send(`/api/people/plans/${plan.id}/cancel`);
      }
      toast('Run undone.', `${plan.name} was deleted.`);
      R.forget();
      document.dispatchEvent(new CustomEvent('rabbidlab:undone'));
    } catch (error) {
      oops(error);
    }
  }

  function undoRun(plan) {
    if (!plan.stages.some((stage) => stage.created)) {
      R.undo(plan.stages.flatMap((stage) => stage.changes).reverse(), { host: panel.body });
      return;
    }
    const lead = 'This run created the account, so undoing it deletes the account. '
      + 'It can be restored from the Recycle Bin if that is turned on.';
    sure(`Delete ${plan.name}?`, lead, 'Delete account', () => deleteAccount(plan));
  }

  async function toggle({ id, name, on }) {
    try {
      await R.flows.turn([id], !on);
      toast(on ? 'Workflow disabled.' : 'Workflow enabled.', name);
    } catch (error) {
      oops(error);
    }
  }

  function askDelete({ id, name }, isWorkflow) {
    const pages = isWorkflow ? R.flows : R.personJobs;
    const stays = isWorkflow
      ? 'The workflow no longer runs. Its jobs stay in Jobs, and what is already scheduled still runs.'
      : 'What is already scheduled still runs.';
    sure(`Delete ${name}?`, stays, 'Delete', async () => {
      try {
        await pages.del([id]);
        toast(isWorkflow ? 'Workflow deleted.' : 'Job deleted.', name);
      } catch (error) {
        oops(error);
      }
    });
  }

  function edit({ id }, isWorkflow) {
    location.hash = isWorkflow ? `#workflows/${id}` : `#jobs/person/${id}`;
  }

  function copy(item, isWorkflow) {
    if (isWorkflow) {
      R.flows.copy(item);
    } else {
      R.personJobs.copy([item]);
    }
  }

  const CLICKS = {
    '[data-pj-undo]': (item, isWorkflow, { pjUndo }) => undoRun(read.runs.find((plan) => plan.id === pjUndo)),
    '[data-pj-edit]': edit,
    '[data-pj-run]': ({ id }, isWorkflow) => R.personRun.open(isWorkflow ? { flow: id } : { job: id }),
    '[data-pj-copy]': copy,
    '.acc-row[data-pj-job]': (item, isWorkflow, { pjJob }) => R.jobs.open(pjJob),
    '[data-pj-flow]': (item, isWorkflow, { pjFlow }) => R.flows.show(pjFlow),
    '[data-pj-on]': toggle,
    '[data-pj-del]': askDelete,
  };

  panel.body.addEventListener('click', (event) => {
    const kind = openKind();
    const item = kind && KINDS[kind].find(panel.key);
    if (!item) {
      return;
    }
    for (const [selector, act] of Object.entries(CLICKS)) {
      const button = event.target.closest(selector);
      if (button) {
        act(item, kind === 'pflow', button.dataset);
        return;
      }
    }
  });

  P.panel = { open, redraw, readRuns };
})();
