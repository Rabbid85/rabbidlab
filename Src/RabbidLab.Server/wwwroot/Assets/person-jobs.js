// Jobs and workflows for people: the lists, and changing what is in them. The ones for computers are in jobs.js and computer-workflows.js
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { has, panel, toast, get, send, count, oops } = R;

  const NOTHING = { jobs: [], flows: [], kinds: [], known: [] };

  let data = null;
  let problem = '';

  const jobs = () => data?.jobs || [];
  const workflows = () => data?.flows || [];
  const findJob = (id) => jobs().find((job) => job.id === id);
  const findWorkflow = (id) => workflows().find((workflow) => workflow.id === id);
  const canManage = () => has('ad.workflows');

  function labelOf(kind) {
    const known = data?.kinds.find(({ key }) => key === kind);
    return known ? known.label : kind;
  }

  // --- reading ---
  async function load() {
    const before = JSON.stringify(data);
    try {
      data = await get('/api/people');
      problem = '';
    } catch (error) {
      problem = error.message;
      data ||= NOTHING;
    }

    if (JSON.stringify(data) !== before) {
      document.dispatchEvent(new CustomEvent('rabbidlab:devlist', { detail: 'people' }));
      P.panel.redraw();
    }
  }

  // one run sends both of these, so wait a moment and read once
  let reading;
  function readAgain() {
    clearTimeout(reading);
    reading = setTimeout(async () => {
      if (data) {
        await load();
        P.panel.readRuns();
      }
    });
  }
  document.addEventListener('rabbidlab:queue', readAgain);
  document.addEventListener('rabbidlab:undone', readAgain);

  // --- changing them ---
  // reads the lists again even when one of them failed, the ones before it did change
  async function sendEach(ids, pathOf, body) {
    try {
      for (const id of ids) {
        await send(`/api/people/${pathOf(id)}`, body);
      }
    } finally {
      await load();
    }
  }

  const turn = (ids, on) => sendEach(ids, (id) => `flows/${id}/on`, { on });
  const deleteWorkflows = (ids) => sendEach(ids, (id) => `flows/${id}/delete`);
  const deleteJobs = (ids) => sendEach(ids, (id) => `jobs/${id}/delete`);

  async function saveWorkflow(workflow) {
    const { id } = await send('/api/people/flows', workflow);
    return id;
  }

  async function copyWorkflow(workflow) {
    try {
      const id = await saveWorkflow({
        name: R.copyName(workflow.name, workflows()),
        about: workflow.about || '',
        on: false,
        when: workflow.when,
        jobs: workflow.jobs.map((job) => ({ job: job.id, days: job.days })),
      });
      await load();
      P.panel.open('pflow', findWorkflow(id));
      toast(`${workflow.name} copied.`, 'The copy is disabled until you enable it.');
    } catch (error) {
      oops(error);
    }
  }

  // a copy of its own, the page changes it before it's saved
  function formOf(job) {
    return {
      id: job.id,
      name: job.name,
      about: job.about || '',
      goon: job.goon,
      fields: job.fields.map((field) => ({ ...field, choices: [...(field.choices || [])] })),
      steps: job.steps.map(({ kind, values }) => ({ kind, values: { ...values } })),
    };
  }

  async function copyJobs(copied) {
    try {
      for (const job of copied) {
        await send('/api/people/jobs', { ...formOf(job), id: null, name: R.copyName(job.name, jobs()) });
        // the next copy needs the new names
        await load();
      }
      toast(copied.length === 1 ? `${copied[0].name} copied.` : `${count(copied.length, 'job')} copied.`);
    } catch (error) {
      oops(error);
    }
  }

  const editWorkflow = (id) => {
    location.hash = `#workflows/${id}`;
  };

  // the Queue and a job's panel link here
  async function showWorkflow(id) {
    location.hash = '#workflows';
    await load();
    const workflow = findWorkflow(id);
    if (workflow) {
      P.panel.open('pflow', workflow);
    } else {
      toast('That workflow no longer exists.', '', { tone: 'warn' });
    }
  }

  function workflowRow(workflow) {
    const { text, on } = P.STARTS[workflow.when];
    return {
      id: workflow.id,
      name: workflow.name,
      trigger: text,
      where: on,
      runs: workflow.jobs.map((job) => job.name || '(deleted job)'),
      on: workflow.on,
      last: workflow.last?.at,
    };
  }

  R.personJobs = {
    listed: () => data?.jobs,
    problem: () => problem,
    kinds: () => data?.kinds || [],
    knownFields: () => data?.known || [],
    load,
    canManage,
    get: findJob,
    labelOf,
    icon: (kind) => P.ICONS[kind],
    formOf,
    open: (id) => P.panel.open('pjob', findJob(id)),
    copy: copyJobs,
    del: deleteJobs,
  };

  // the Workflows list asks this and R.workflows (computers) for the same things
  R.flows = {
    listed: () => data && workflows().map(workflowRow),
    problem: () => problem,
    load,
    all: workflows,
    get: findWorkflow,
    save: saveWorkflow,
    copy: copyWorkflow,
    shows: (id) => panel.shows('pflow', id),
    open: (id) => P.panel.open('pflow', findWorkflow(id)),
    edit: editWorkflow,
    run: (id) => R.personRun.open({ flow: id }),
    turn,
    del: deleteWorkflows,
    show: showWorkflow,
  };
})();
