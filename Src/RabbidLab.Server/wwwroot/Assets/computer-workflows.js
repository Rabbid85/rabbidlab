// Workflows for computers: what starts one, where it runs, and its side panel. The ones for people are in person-jobs.js
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, panel, toast, sure, get, send, count, oops, listed, BRAKE } = R;
  const { head, section, strip, facts, qa, none, badge, when, modified } = R;

  const TRIGGERS = [
    ['approved', 'A new computer is approved'],
    ['online', 'A computer comes online'],
    ['updates', 'A computer is missing Windows updates'],
    ['restart', 'A computer has a restart pending'],
    ['disk', 'Low free space on C:'],
  ];

  let workflows = null;
  let problem = '';

  const find = (id) => workflows?.find((workflow) => workflow.id === id);
  const jobName = (job) => job.name || '(deleted job)';
  const changesText = (draft) => count(draft.changes, 'change');

  function triggerText({ when: trigger, below }) {
    if (trigger === 'disk') {
      return `Free space on C: below ${below}%`;
    }
    const known = TRIGGERS.find(([key]) => key === trigger);
    return known ? known[1] : trigger;
  }

  function publishedNote(on) {
    return on ? 'Computers run it from its next trigger.' : 'It is disabled and does not run until it is enabled.';
  }

  // --- reading ---
  async function load() {
    try {
      workflows = await get('/api/devices/workflows');
      problem = '';
    } catch (error) {
      problem = error.message;
      workflows ||= [];
      throw error;
    }
  }

  async function reload() {
    await load();
    document.dispatchEvent(new CustomEvent('rabbidlab:devlist', { detail: 'flows' }));
    redraw();
  }

  // --- the side panel ---
  function infoRow(label, text, icon) {
    return `
      <div class="mrow">
        <span class="pic small">${svg(icon)}</span>
        <div class="two">
          <small>${esc(label)}</small>
          <b>${esc(text)}</b>
        </div>
      </div>`;
  }

  function jobRow(job) {
    const canOpen = job.name && (has('jobs.view') || has('jobs.manage'));
    return `
      <div class="mrow${canOpen ? ' acc-row' : ''}" data-wp-job="${esc(job.id)}">
        <span class="pic small">${svg('history')}</span>
        <div class="two">
          <b>${esc(jobName(job))}</b>
          <small>${esc(job.steps.join(' → '))}</small>
        </div>
        ${canOpen ? svg('right', 'acc-go') : ''}
      </div>`;
  }

  const jobList = (jobs) => `<div class="dw-list wf-jobs">${jobs.map(jobRow).join('')}</div>`;

  function statusBadge({ on, unpublished }) {
    if (unpublished) {
      return badge('Not published', 'grey');
    }
    return on ? badge('Enabled', 'green') : badge('Disabled', 'grey');
  }

  function buttons({ on, unpublished }) {
    return `
      <div class="dw-bar">
        ${R.editButton('data-wp-edit')}
        ${qa('data-wp-toggle', 'power', on ? 'Disable' : 'Enable')}
        ${unpublished ? '' : qa('data-wp-run', 'play', 'Run now')}
        ${qa('data-wp-del', 'trash', 'Delete')}
      </div>`;
  }

  const publishButton = () => `<button type="button" class="small primary" data-wp-publish>${svg('upload')}Publish</button>`;

  function draftSection({ draft, unpublished }) {
    if (unpublished) {
      return section('Not published', `
        <p class="dw-how">It does not run until you publish it.</p>
        <div class="seat-acts">${publishButton()}</div>`);
    }
    if (!draft) {
      return '';
    }

    const saved = `Saved ${when(draft.changed)}${draft.by ? ` by ${draft.by}` : ''}.`;
    return section(`Draft: ${changesText(draft)}`, `
      <p class="dw-how">${esc(saved)} Computers run what is published until the draft is published.</p>
      <div class="dw-list fl-view">
        ${infoRow('Starts when', triggerText(draft), 'clock')}
        ${infoRow('Computers', draft.where, 'devices')}
      </div>
      ${jobList(draft.jobs)}
      <div class="seat-acts">
        ${publishButton()}
        <button type="button" class="small" data-wp-discard>${svg('x')}Discard the draft</button>
      </div>`);
  }

  function lastRunSection({ lastRun, lastJobRun }) {
    if (!lastRun) {
      return section('Last run', none('Not run yet.'));
    }
    const button = lastJobRun && `
      <div class="seat-acts">
        <button type="button" class="small" data-wp-last>${svg('list')}Open in Queue</button>
      </div>`;
    return section('Last run', facts([['When', esc(when(lastRun))]]) + (button || ''));
  }

  function open(workflow) {
    const { draft, about, jobs } = workflow;
    const trigger = triggerText(workflow);
    const jobsTitle = `${draft ? 'Published jobs' : 'Jobs'} <small>${jobs.length}</small>`;

    panel.body.innerHTML = [
      head('org', draft?.name || workflow.name, trigger),
      buttons(workflow),
      about ? `<p class="dw-how">${esc(about)}</p>` : '',
      strip([
        ['Starts when', esc(trigger)],
        ['Computers', esc(workflow.where)],
        ['Status', statusBadge(workflow)],
      ]),
      draftSection(workflow),
      section(jobsTitle, jobList(jobs)),
      lastRunSection(workflow),
      modified(workflow.changed, workflow.by),
    ].join('');
    panel.open('workflow', workflow.id);
  }

  function redraw() {
    if (!panel.is('workflow')) {
      return;
    }
    const workflow = find(panel.key);
    if (!workflow) {
      panel.close();
      return;
    }
    const scroll = panel.body.scrollTop;
    open(workflow);
    panel.body.scrollTop = scroll;
  }

  // the Queue and a job's panel link here
  async function show(id) {
    location.hash = '#workflows';
    try {
      await reload();
    } catch (error) {
      oops(error);
      return;
    }
    const workflow = find(id);
    if (workflow) {
      open(workflow);
    }
  }

  // --- doing things ---
  const edit = (id) => {
    location.hash = `#workflows/${id}`;
  };

  // from here on it erases disks by itself, so ask first
  function askErase(erases, title, button, go) {
    if (erases) {
      sure(title, 'It reimages the computers it runs on. Their disks are erased each time it starts.', button, go);
    } else {
      go();
    }
  }

  async function turn(ids, on) {
    for (const id of ids) {
      await send(`/api/devices/workflows/${id}/on`, { on });
    }
    await reload();
  }

  async function del(ids) {
    for (const id of ids) {
      await send(`/api/devices/workflows/${id}/delete`);
    }
    await reload();
  }

  // the draft if there is one, the way the server takes it
  function formOf(workflow) {
    const settings = workflow.draft || workflow;
    return {
      id: workflow.id,
      name: settings.name,
      about: settings.about || '',
      on: workflow.on,
      when: settings.when,
      below: settings.below,
      jobs: settings.jobs.map((job) => job.id),
      all: settings.all,
      groups: [...settings.groups],
      clients: [...settings.clients],
      if: settings.if,
      ifText: settings.ifText || '',
    };
  }

  function publish(workflow) {
    const { on } = workflow;
    const { name, reimages } = workflow.draft || workflow;
    askErase(on && reimages, `Publish ${name}?`, 'Publish', async () => {
      try {
        await send('/api/devices/workflows', { ...formOf(workflow), publish: true });
        await reload();
        toast('Workflow published.', publishedNote(on));
      } catch (error) {
        oops(error);
      }
    });
  }

  function runText({ jobs, where, reimages }, erased) {
    const computers = erased ? count(erased, 'computer is', 'computers are') : 'They are';
    return [
      `It runs ${listed(jobs.map(jobName))} on every computer that can start it: ${where}.`,
      reimages && `${computers} reimaged, and their disks erased.`,
      'Computers that are off run it when they are back online, within a day.',
    ].filter(Boolean).join(' ');
  }

  // the server says how many it would erase, then they have to type that number
  function run(workflow, erased = 0) {
    const type = erased > BRAKE ? String(erased) : '';
    sure(`Run ${workflow.name} now?`, runText(workflow, erased), 'Run now', async () => {
      try {
        const started = await send(`/api/devices/workflows/${workflow.id}/run`, { count: erased || null });
        const openQueue = { label: 'Queue', run: () => R.queue.open(`run:${started.id}`) };
        toast('Workflow started.', `On ${count(started.computers, 'computer')}.`, { action: openQueue });
        await reload();
      } catch (error) {
        if (error.answer?.count) {
          run(workflow, error.answer.count);
        } else {
          oops(error);
        }
      }
    }, { type });
  }

  function toggle(workflow) {
    const on = !workflow.on;
    askErase(on && workflow.reimages, `Enable ${workflow.name}?`, 'Enable', async () => {
      try {
        await turn([workflow.id], on);
        toast(on ? 'Workflow enabled.' : 'Workflow disabled.', workflow.name);
      } catch (error) {
        oops(error);
      }
    });
  }

  function discard({ id, name, draft }) {
    const lost = `Its ${changesText(draft)} ${draft.changes === 1 ? 'is' : 'are'} lost. Computers keep running what is published.`;
    sure(`Discard the draft of ${name}?`, lost, 'Discard', async () => {
      try {
        await send(`/api/devices/workflows/${id}/discard`);
        await reload();
        toast('Draft discarded.', name);
      } catch (error) {
        oops(error);
      }
    });
  }

  function askDelete({ id, name }) {
    const stays = 'The workflow no longer runs. Its jobs stay in Jobs, and what it ran stays in the Queue.';
    sure(`Delete ${name}?`, stays, 'Delete', async () => {
      try {
        await del([id]);
        toast('Workflow deleted.', name);
      } catch (error) {
        oops(error);
      }
    });
  }

  const CLICKS = {
    '[data-wp-edit]': ({ id }) => edit(id),
    '[data-wp-publish]': publish,
    '[data-wp-run]': (workflow) => run(workflow),
    '[data-wp-last]': ({ lastJobRun }) => R.queue.open(`run:${lastJobRun}`),
    '[data-wp-toggle]': toggle,
    '[data-wp-discard]': discard,
    '[data-wp-del]': askDelete,
    '.acc-row[data-wp-job]': (workflow, { wpJob }) => R.jobs.open(wpJob),
  };

  panel.body.addEventListener('click', (event) => {
    const workflow = panel.is('workflow') && find(panel.key);
    if (!workflow) {
      return;
    }
    for (const [selector, act] of Object.entries(CLICKS)) {
      const button = event.target.closest(selector);
      if (button) {
        act(workflow, button.dataset);
        return;
      }
    }
  });

  function listRow(workflow) {
    const { draft, unpublished } = workflow;
    return {
      id: workflow.id,
      name: workflow.name,
      trigger: triggerText(workflow),
      where: workflow.where,
      runs: workflow.jobs.map(jobName),
      on: workflow.on,
      unpublished,
      draft: draft && !unpublished ? `Draft: ${changesText(draft)}` : '',
      reimages: workflow.reimages,
      last: workflow.lastRun,
    };
  }

  // the list asks this and R.flows (people) for the same things
  R.workflows = {
    TRIGGERS,
    listed: () => workflows && workflows.map(listRow),
    all: () => workflows || [],
    get: find,
    problem: () => problem,
    load,
    shows: (id) => panel.shows('workflow', id),
    open: (id) => open(find(id)),
    run: (id) => run(find(id)),
    edit,
    turn,
    del,
    show,
    redraw,
    formOf,
    askErase,
    publishedNote,
    whenText: triggerText,
  };
})();
