// A workflow's own page, New workflow and Edit. What is drawn on it is in workflow-parts.js
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, get, send, oops, listed, backLink, formPart } = R;

  const W = R.workflowPage;
  const LOADING = '<div class="jb-eskel"></div>';

  const element = $('wf-edit');
  // the page as they left it to open one of its jobs
  let kept = null;

  // --- drawing ---
  const findSlot = (name) => element.querySelector(`[data-wp-slot="${name}"]`);

  function fillSlot(name, html) {
    findSlot(name).innerHTML = html;
  }

  function addJobHtml({ isAdding }) {
    const menu = !isAdding ? '' : `
      <div class="jb-menu">
        <label class="jb-find">
          ${svg('search')}
          <input data-wp-find placeholder="Find a job" autocomplete="off" spellcheck="false" aria-label="Find a job">
        </label>
        <div class="jb-clist" data-wp-slot="offers">${W.jobOffers('')}</div>
      </div>`;
    return `
      <button type="button" class="jb-add" data-wp-adding aria-expanded="${isAdding}">${svg('plus')}Add a job</button>
      ${menu}`;
  }

  function drawAddLists() {
    if (!W.isForPeople()) {
      fillSlot('addpc', W.places.button(W.page.workflow, W.page.isPicking));
    }
    fillSlot('add', addJobHtml(W.page));
    element.querySelector('[data-pl-find], [data-wp-find]')?.focus({ preventScroll: true });
  }

  function drawPlaceOffers(text) {
    element.querySelector('[data-pl-list]').innerHTML = W.places.offers(W.page.workflow, text);
  }

  function drawSide() {
    const { workflow } = W.page;
    const missing = W.missingText();
    const isReady = !missing && workflow.jobs.length > 0 && workflow.name.trim() !== '';

    fillSlot('who', W.whoCard(workflow));
    fillSlot('timeline', W.timelineCard(workflow));
    fillSlot('need', esc(missing));
    element.querySelectorAll('[data-wp-save]').forEach((button) => {
      button.disabled = !isReady;
    });
  }

  // --- the page ---
  function drawParts() {
    // the first job or a new trigger can turn it into the other kind
    if (W.page.isDrawnForPeople !== W.isForPeople()) {
      drawPage();
      return;
    }

    const { workflow } = W.page;
    fillSlot('when', W.startPart(workflow));
    if (W.isForPeople()) {
      fillSlot('asks', W.asksPart(workflow));
    } else {
      fillSlot('computers', W.places.lines(workflow));
      fillSlot('if', W.places.condition(workflow));
    }
    fillSlot('jobs', workflow.jobs.map(W.jobRow).join('') || '<li class="jb-none">No jobs yet. Add a job, at the top right.</li>');
    drawSide();
  }

  function saveButtons() {
    if (W.isForPeople()) {
      return '<button type="button" class="primary" data-wp-save="publish">Save</button>';
    }
    return `
      <button type="button" data-wp-save="draft">Save draft</button>
      <button type="button" class="primary" data-wp-save="publish">Publish</button>`;
  }

  function headerHtml({ workflow, was }) {
    return `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${backLink('Workflows', 'data-wp-leave')}
          <h1>${esc(workflow.id ? `Edit ${was}` : 'New workflow')}</h1>
        </div>
        <div class="jb-ebtns">
          <span class="so-need" data-wp-slot="need"></span>
          <label class="jb-on"><input type="checkbox" data-wp-f="on"${workflow.on ? ' checked' : ''}>Enabled</label>
          <button type="button" data-wp-leave>Cancel</button>
          ${saveButtons()}
        </div>
      </header>`;
  }

  function generalPart({ name, about }) {
    return formPart(1, 'General', `
      <div class="jb-name">
        <input data-wp-f="name" value="${esc(name)}" maxlength="80" placeholder="Name (the job names if left empty)" autocomplete="off" spellcheck="false" aria-label="Name">
        <textarea data-wp-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(about)}</textarea>
      </div>`);
  }

  function subjectPart() {
    if (W.isForPeople()) {
      return formPart(3, 'Asks for', '<div data-wp-slot="asks"></div>', 'Filled in when it starts. Each field is set in its job.');
    }
    return formPart(
      3,
      'Computers',
      '<ol class="jb-steps" data-wp-slot="computers"></ol><div data-wp-slot="if"></div>',
      'Only these computers can start it. It runs on the computer that started it, not on the others.',
      '<div class="jb-addw" data-wp-slot="addpc"></div>');
  }

  function jobsPart() {
    const about = W.isForPeople()
      ? 'Each job runs on its day, at the same time. If one fails, the ones after it wait until you retry it or mark it as resolved.'
      : 'Jobs run in order on that computer. If one fails, the ones after it do not run. The computers and schedule set in a job are not used here.';
    return formPart(
      4,
      'Jobs',
      '<ol class="jb-steps" data-wp-slot="jobs"></ol>',
      about,
      '<div class="jb-addw" data-wp-slot="add"></div>');
  }

  function drawPage() {
    const { workflow } = W.page;
    const forPeople = W.isForPeople();
    W.page.isDrawnForPeople = forPeople;
    element.innerHTML = `
      ${headerHtml(W.page)}
      <div class="jb-epage">
        <div class="jb-emain">
          ${generalPart(workflow)}
          ${formPart(2, 'Starts when', '<div data-wp-slot="when"></div>')}
          ${subjectPart()}
          ${jobsPart()}
        </div>
        <aside class="jb-eside">
          <div class="jb-card">
            <p class="jb-ch">${forPeople ? 'Runs on' : 'Can start it'}</p>
            <div class="wp-who" data-wp-slot="who"></div>
          </div>
          <div class="jb-card">
            <p class="jb-ch">${forPeople ? 'If it starts today' : 'Timeline'}</p>
            <div data-wp-slot="timeline"></div>
          </div>
        </aside>
      </div>`;
    drawAddLists();
    drawParts();
  }

  // --- changing it ---
  // until they type a name of their own
  function rename() {
    if (W.page.isNamed) {
      return;
    }
    const { workflow } = W.page;
    const others = [...R.workflows.all(), ...R.flows.all()].filter(({ id }) => id !== workflow.id);
    const taken = new Set(others.map(({ name }) => name.toLowerCase()));
    // leaves room for the number, 80 is the most a name can have
    const base = listed(W.knownJobs().map(({ name }) => name)).slice(0, 74);

    workflow.name = base;
    for (let number = 2; base && taken.has(workflow.name.toLowerCase()); number += 1) {
      workflow.name = `${base} (${number})`;
    }
    element.querySelector('[data-wp-f="name"]').value = workflow.name;
  }

  function redrawJobs() {
    rename();
    drawParts();
  }

  const isListOpen = () => W.page.isAdding || W.page.isPicking;

  function closeLists() {
    W.page.isAdding = false;
    W.page.isPicking = false;
    drawAddLists();
  }

  function toggleList(name) {
    const open = !W.page[name];
    closeLists();
    W.page[name] = open;
    drawAddLists();
  }

  function togglePlace(key) {
    const { workflow } = W.page;
    if (!W.places.toggle(workflow, key)) {
      return;
    }

    drawParts();
    if (W.page.isPicking) {
      drawPlaceOffers(element.querySelector('[data-pl-find]').value);
    }
    if (W.places.has(workflow, key)) {
      R.arrive(element.querySelector(`[data-pl-x="${CSS.escape(key)}"]`)?.closest('li'));
    }
  }

  // the first job decides who it's for, and one that makes the user goes first
  function addJob(job) {
    const { workflow } = W.page;
    if (job.makes) {
      workflow.when = 'first';
      workflow.jobs.unshift({ id: job.id, days: 0 });
      return;
    }

    const isPersonal = job.kind === 'people';
    if (!workflow.jobs.length && (isPersonal !== W.isForPeople() || workflow.when === 'first')) {
      workflow.when = isPersonal ? 'hand' : 'approved';
    }
    workflow.jobs.push({ id: job.id, days: workflow.jobs.at(-1)?.days || 0 });
  }

  function toggleJob(id) {
    const { workflow } = W.page;
    if (W.hasJob(id)) {
      workflow.jobs = workflow.jobs.filter((job) => job.id !== id);
    } else {
      addJob(W.findJob(id));
    }

    W.page.isAdding = false;
    redrawJobs();
    drawAddLists();
    const index = workflow.jobs.findIndex((job) => job.id === id);
    if (index >= 0) {
      R.arrive(element.querySelectorAll('.wp-job')[index]);
    }
  }

  function moveJob(from, to) {
    const { jobs } = W.page.workflow;
    const [job] = jobs.splice(from, 1);
    jobs.splice(to, 0, job);
    redrawJobs();
  }

  function removeJob(index) {
    W.page.workflow.jobs.splice(index, 1);
    redrawJobs();
  }

  function changeDay(index, days) {
    const { jobs } = W.page.workflow;
    jobs[index].days = days;
    jobs.sort((a, b) => a.days - b.days);
    redrawJobs();
  }

  // off to a job's page and back, nothing typed here gets lost
  function openJob(id, kind) {
    const { workflow } = W.page;
    closeLists();
    kept = W.page;
    const source = kind === 'people' ? R.personJobs : R.jobs;
    source.forWorkflow(id, {
      name: workflow.name.trim() || 'New workflow',
      back: `#workflows/${workflow.id || 'new'}`,
      saved: (jobId) => {
        if (!workflow.jobs.some((job) => job.id === jobId)) {
          kept.newJobId = jobId;
        }
      },
    });
  }

  // --- saving ---
  function leave() {
    W.page = null;
    location.hash = '#workflows';
  }

  async function saveForPeople({ id, name, about, on, when, jobs }) {
    const savedId = await R.flows.save({
      id,
      name: name.trim(),
      about,
      on,
      when,
      jobs: jobs.map((job) => ({ job: job.id, days: job.days })),
    });

    const scheduledNote = id ? 'What is already scheduled keeps the steps it was scheduled with.' : '';
    toast('Workflow saved.', on ? scheduledNote : R.workflows.publishedNote(false));
    W.page = null;
    await R.flows.show(savedId);
  }

  async function saveForComputers(workflow, publish) {
    const saved = R.workflows.get(workflow.id);
    const isLive = saved && !saved.unpublished;
    const { id } = await send('/api/devices/workflows', {
      ...workflow,
      name: workflow.name.trim(),
      jobs: workflow.jobs.map((job) => job.id),
      publish,
    });

    if (publish) {
      toast('Workflow published.', R.workflows.publishedNote(workflow.on));
    } else {
      toast('Draft saved.', isLive ? 'Computers keep running what is published until you publish it.' : 'It does not run until you publish it.');
    }
    W.page = null;
    await R.workflows.show(id);
  }

  async function store(button, publish) {
    const { workflow } = W.page;
    const forPeople = W.isForPeople();
    R.doing(button, publish && !forPeople ? 'Publishing' : 'Saving');
    try {
      await (forPeople ? saveForPeople(workflow) : saveForComputers(workflow, publish));
    } catch (error) {
      oops(error);
      R.doing(button);
    }
  }

  function save({ wpSave }, button) {
    const { workflow } = W.page;
    const publish = wpSave === 'publish';
    const isErasing = publish && workflow.on && W.erasingJobs().length > 0;
    R.workflows.askErase(isErasing, `Publish ${workflow.name.trim()}?`, 'Publish', () => store(button, publish));
  }

  // --- clicks and typing ---
  const CLICKS = {
    '[data-wp-leave]': leave,
    '[data-wp-save]': save,
    '[data-wp-adding]': () => toggleList('isAdding'),
    '[data-pl-open]': () => toggleList('isPicking'),
    '[data-pl-add]': ({ plAdd }) => togglePlace(plAdd),
    '[data-pl-x]': ({ plX }) => togglePlace(plX),
    '[data-wp-new]': ({ wpNew }) => openJob(null, wpNew),
    '[data-wp-open]': ({ wpOpen }) => openJob(wpOpen, W.isForPeople() ? 'people' : 'computers'),
    '[data-wp-add]': ({ wpAdd }) => toggleJob(wpAdd),
    '[data-wp-up]': ({ wpUp }) => moveJob(Number(wpUp), Number(wpUp) - 1),
    '[data-wp-down]': ({ wpDown }) => moveJob(Number(wpDown), Number(wpDown) + 1),
    '[data-wp-x]': ({ wpX }) => removeJob(Number(wpX)),
  };

  function onClick(event) {
    // taking a computer off leaves the list open
    if (isListOpen() && !event.target.closest('.jb-addw, [data-pl-x]')) {
      closeLists();
    }
    for (const [selector, act] of Object.entries(CLICKS)) {
      const button = event.target.closest(selector);
      if (button) {
        act(button.dataset, button);
        return;
      }
    }
  }

  // Enter adds the first match, and the next name can be typed right away
  function onKey(event) {
    const { key, target } = event;
    if (key === 'Escape' && isListOpen() && !document.querySelector('select:open')) {
      closeLists();
    }
    if (key !== 'Enter' || !target.matches('[data-pl-find], [data-wp-find]')) {
      return;
    }

    event.preventDefault();
    const first = target.value.trim() && element.querySelector('[data-pl-add]:not(.in), [data-wp-add]:not(.in)');
    if (first) {
      target.value = '';
      first.click();
    }
  }

  function typeInField(field, value) {
    const { workflow } = W.page;
    if (field === 'about') {
      workflow.about = value;
    } else if (field === 'name') {
      workflow.name = value;
      W.page.isNamed = value.trim() !== '';
      drawSide();
    } else if (field === 'below') {
      workflow.below = Math.min(90, Math.max(1, Number(value) || 10));
      drawSide();
    }
  }

  function onInput({ target }) {
    const { value } = target;
    if (target.matches('[data-wp-find]')) {
      fillSlot('offers', W.jobOffers(value));
    } else if (target.matches('[data-pl-find]')) {
      drawPlaceOffers(value);
    } else if (target.matches('[data-pl-text]')) {
      W.page.workflow.ifText = value;
      drawSide();
    } else {
      typeInField(target.dataset.wpF, value);
    }
  }

  function onChange({ target }) {
    const { workflow } = W.page;
    const { wpF, wpDay } = target.dataset;
    if (wpF === 'on') {
      workflow.on = target.checked;
    } else if (wpF === 'when') {
      workflow.when = target.value;
      drawParts();
    } else if (wpDay) {
      changeDay(Number(wpDay), Number(target.value));
    } else if (target.matches('[data-pl-if]')) {
      workflow.if = target.value;
      drawParts();
      element.querySelector('[data-pl-text]')?.focus();
    }
  }

  const LISTENERS = { click: onClick, keydown: onKey, input: onInput, change: onChange };
  for (const [name, listener] of Object.entries(LISTENERS)) {
    element.addEventListener(name, (event) => {
      if (W.page) {
        listener(event);
      }
    });
  }

  // --- opening it ---
  function newWorkflow() {
    return {
      id: null,
      name: '',
      about: '',
      on: true,
      when: has('seats.workflows') ? 'approved' : 'hand',
      below: 10,
      jobs: [],
      all: true,
      groups: [],
      clients: [],
      if: 'always',
      ifText: '',
    };
  }

  function computersForm(saved) {
    const form = R.workflows.formOf(saved);
    return { ...form, jobs: form.jobs.map((id) => ({ id, days: 0 })) };
  }

  function peopleForm({ id, name, about, on, when, jobs }) {
    return {
      ...newWorkflow(),
      id,
      name,
      about: about || '',
      on,
      when,
      jobs: jobs.map((job) => ({ id: job.id, days: job.days })),
    };
  }

  async function loadCatalog(id) {
    const seesComputers = has('seats.workflows');
    const needsList = seesComputers && !(id === 'new' && R.workflows.listed());
    element.innerHTML = LOADING;
    try {
      [W.catalog] = await Promise.all([
        seesComputers ? get('/api/devices/workflows/catalog') : null,
        needsList ? R.workflows.load() : null,
        has('ad.workflows') ? R.flows.load() : null,
      ]);
      return true;
    } catch (error) {
      element.innerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
      return false;
    }
  }

  function savedPage(id) {
    const forComputers = R.workflows.get(id);
    const forPeople = !forComputers && has('ad.workflows') ? R.flows.get(id) : null;
    const saved = forComputers || forPeople;
    return saved && {
      workflow: forComputers ? computersForm(saved) : peopleForm(saved),
      was: saved.name,
      isNamed: true,
      isAdding: false,
      isPicking: false,
    };
  }

  // the job they just made for it
  function addNewJob() {
    const id = W.page.newJobId;
    if (!id) {
      return;
    }
    delete W.page.newJobId;
    const job = W.findJob(id);
    if (job) {
      addJob(job);
    } else {
      toast('The job was not added.', 'It only scans the network from this server, so a workflow for computers cannot run it.', { tone: 'warn' });
    }
  }

  function comeBack(left) {
    W.page = left;
    addNewJob();
    drawPage();
    redrawJobs();
    findSlot('jobs').scrollIntoView({ block: 'nearest' });
  }

  async function open(id) {
    $('wf-list-view').hidden = true;
    element.hidden = false;
    const left = kept && (kept.workflow.id || 'new') === id ? kept : null;
    kept = null;
    // the console shows the page again when roles are read, keep what's typed
    if (W.page && !left && (W.page.workflow.id || 'new') === id) {
      return;
    }

    W.page = null;
    if (panel.is('workflow') || panel.is('pflow')) {
      panel.close();
    }
    if (!has('seats.workflows') && !has('ad.workflows')) {
      leave();
      return;
    }

    const isRead = await loadCatalog(id);
    // they left while it was loading
    if (!isRead || element.hidden || R.where()[2]?.[0] !== id) {
      return;
    }
    if (left) {
      comeBack(left);
      return;
    }

    W.page = id === 'new'
      ? { workflow: newWorkflow(), was: '', isNamed: false, isAdding: false, isPicking: false }
      : savedPage(id);
    if (!W.page) {
      toast('That workflow no longer exists.', '', { tone: 'warn' });
      leave();
      return;
    }
    drawPage();
    window.scrollTo(0, 0);
  }

  function close() {
    W.page = null;
    element.hidden = true;
    element.innerHTML = '';
    $('wf-list-view').hidden = false;
  }

  document.addEventListener('rabbidlab:show', ({ detail: [shown, , rest] }) => {
    const id = rest?.[0];
    if (shown === 'workflows' && id) {
      open(id);
      return;
    }
    // still on one of its jobs, so keep it
    if (shown !== 'jobs' || !id) {
      kept = null;
    }
    if (!element.hidden) {
      close();
    }
  });
})();
