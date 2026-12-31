// A job's own page, for New job and Edit, and the same page over Software, Scripts and Imaging
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, listed, lowerFirst, formPart, BRAKE } = R;

  const MAX_NAME = 80;
  const MAX_ADDED = 20;
  const SHARED_FOLDER = /^\\\\[^\\]+\\[^\\]+/;
  const LOADING = '<div class="jb-eskel"></div>';

  // the page that's open: its form, its job and what's open on it
  J.page = null;

  // --- a job ---
  function inDays(days) {
    const date = new Date();
    date.setDate(date.getDate() + days);
    return R.ymd(date);
  }

  function newJob(changes) {
    return {
      id: null,
      name: '',
      about: '',
      on: true,
      steps: [],
      all: false,
      groups: [],
      clients: [],
      if: 'always',
      ifText: '',
      when: 'day',
      at: '02:00',
      date: inDays(1),
      day: 0,
      monthDay: '1',
      ends: 'never',
      until: inDays(30),
      times: 10,
      busy: 'skip',
      retry: 0,
      offline: 'wait',
      fails: 'stop',
      alert: true,
      ...changes,
    };
  }

  // only what the server takes, and a copy so nothing changes in the list
  function formOf(job) {
    return {
      id: job.id || null,
      name: job.name,
      about: job.about || '',
      on: job.on,
      steps: job.steps.map(({ kind, pick, scan, set }) => ({
        kind,
        pick: pick ?? null,
        scan: scan ?? null,
        set: set ?? null,
      })),
      all: job.all,
      groups: [...job.groups],
      clients: [...job.clients],
      if: job.if,
      ifText: job.ifText,
      when: job.when,
      at: job.at,
      date: job.date,
      day: job.day,
      monthDay: job.monthDay,
      ends: job.ends,
      until: job.until,
      times: job.times,
      busy: job.busy,
      retry: job.retry,
      offline: job.offline,
      fails: job.fails,
      alert: job.alert,
    };
  }

  // --- what's still missing ---
  function scriptProblem(step, job) {
    const script = step.kind === 'script' ? J.findScript(step.pick) : null;
    const problem = R.scriptOpts.missing(script, step.set);
    return problem && job.steps.length > 1 ? `${script.name}: ${lowerFirst(problem)}` : problem;
  }

  function reimageProblem(step, job) {
    const setup = J.findSetup(step.pick);
    if (!setup) {
      return 'Select a setup.';
    }
    if (!setup.image) {
      return `${setup.name} has no image.`;
    }
    if (step.set.files && !SHARED_FOLDER.test(step.set.files[0].trim())) {
      return 'Enter the shared folder for user files.';
    }
    return job.when === 'now' && !J.catalog.bootReady ? 'The boot image has not been made.' : '';
  }

  // one with no schedule can go without, a workflow runs it then
  const needsComputers = (job) => J.isMissingComputers(job) && job.when !== 'hand';

  // an empty list already says so itself, so nothing here about that
  function missingText({ job, form }) {
    const reimage = J.reimageStep(job);
    const problems = [
      ...job.steps.map((step) => scriptProblem(step, job)),
      reimage && reimageProblem(reimage, job),
      J.places.unmet(job),
      needsComputers(job) && job.steps.length && form !== J.forms.reimage && 'Add computers or groups.',
    ];
    return problems.find(Boolean) || '';
  }

  function canSave({ job }) {
    const hasRanges = job.steps.every((step) => step.kind !== 'scan' || step.scan?.targets?.length);
    return job.steps.length > 0 && job.name.trim() !== '' && hasRanges && !needsComputers(job);
  }

  // --- drawing ---
  const findSlot = (name) => J.page.el.querySelector(`[data-jb-slot="${name}"]`);

  function fillSlot(name, html) {
    const slot = findSlot(name);
    if (slot) {
      slot.innerHTML = html;
    }
  }

  function drawSteps() {
    const { form, job, scriptOptions } = J.page;
    if (form.steps) {
      const rows = job.steps.map(J.stepRow).join('');
      scriptOptions.keep(() => fillSlot('steps', rows || `<li class="jb-none">${form.steps.empty}</li>`));
    }
  }

  function addStepsHtml({ form, isAdding }) {
    const { add, find, menuClass = '' } = form.steps;
    const menu = !isAdding ? '' : `
      <div class="jb-menu ${menuClass}">
        <label class="jb-find">
          ${svg('search')}
          <input data-jb-find placeholder="${find}" autocomplete="off" spellcheck="false" aria-label="${find}">
        </label>
        <div class="jb-clist" data-jb-slot="offers">${form.offers('')}</div>
      </div>`;
    return `
      <button type="button" class="jb-add" data-jb-adding aria-expanded="${isAdding}">
        ${svg('plus')}${add}
      </button>
      ${menu}`;
  }

  // a job that reimages isn't offered servers, and its own page no groups either
  const placeRules = ({ form, job }) => ({ only: form === J.forms.reimage, erases: !!J.reimageStep(job) });

  function drawAddLists() {
    const { page } = J;
    const { job, form, isPicking, isAdding } = page;

    fillSlot('addpc', J.usesComputers(job) ? J.places.button(job, isPicking, placeRules(page)) : '');
    if (form.steps) {
      fillSlot('add', addStepsHtml(page));
    }

    const find = (isPicking && '[data-pl-find]') || (isAdding && '[data-jb-find]');
    if (find) {
      page.el.querySelector(find)?.focus({ preventScroll: true });
    }
  }

  function noComputersText({ form, job }) {
    if (form === J.forms.reimage) {
      return 'Select Add computers to find one by its name or who uses it.';
    }
    return job.when === 'hand'
      ? 'Select Add computers or groups, or leave them out and a workflow can run this job on the computer that starts it.'
      : '';
  }

  function drawComputers() {
    const { page } = J;
    fillSlot('computers', J.places.lines(page.job, { ...placeRules(page), empty: noComputersText(page) }));
  }

  function drawPlaceOffers(text) {
    const { page } = J;
    page.el.querySelector('[data-pl-list]').innerHTML = J.places.offers(page.job, text, placeRules(page));
  }

  function drawSchedule() {
    fillSlot('when', J.schedulePart(J.page.job, J.page.form));
  }

  function drawSetup() {
    const { form, job } = J.page;
    if (form.setupPicker) {
      fillSlot('setup', form.setupPicker(job));
    }
  }

  function drawSide() {
    const { page } = J;
    const { form, job, el } = page;
    const missing = missingText(page);
    const isReady = !missing && canSave(page);

    fillSlot('who', J.computersCard(job));
    fillSlot('timeline', J.timelineCard(job, form));
    fillSlot('need', esc(missing));
    el.querySelectorAll('[data-jb-save]').forEach((button) => {
      const isRun = button.dataset.jbSave === 'run';
      button.disabled = !isReady || (isRun && J.isMissingComputers(job));
      if (form.runLabel) {
        button.textContent = job.when === 'now' ? form.runLabel : 'Save job';
      }
    });
  }

  function drawParts() {
    const { page } = J;
    const { form, job } = page;
    drawSteps();
    drawAddLists();
    fillSlot('where', J.wherePart(page));
    drawComputers();
    drawSetup();
    fillSlot('settings', J.settingsPart(job, form));
    drawSchedule();
    drawSide();
  }

  function headerHtml(page) {
    const { form } = page;
    const { before, after } = form.buttons(page);
    return `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${R.backLink(form.backText(page), 'data-jb-leave')}
          <h1>${esc(form.title(page))}</h1>
        </div>
        <div class="jb-ebtns">
          ${form.showsNeed ? '<span class="so-need" data-jb-slot="need"></span>' : ''}
          ${before}
          <button type="button" data-jb-leave>Cancel</button>
          ${after}
        </div>
      </header>`;
  }

  function generalPart({ job, form }) {
    const hint = `Name (${form.namedAfter} if left empty)`;
    return formPart(1, 'General', `
      <div class="jb-name">
        <input data-jb-f="name" value="${esc(job.name)}" maxlength="${MAX_NAME}" placeholder="${hint}" autocomplete="off" spellcheck="false" aria-label="Name">
        <textarea data-jb-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(job.about)}</textarea>
      </div>`);
  }

  const sideCard = (title, slot) => `
    <div class="jb-card">
      <p class="jb-ch">${title}</p>
      <div data-jb-slot="${slot}"></div>
    </div>`;

  function drawPage() {
    const { page } = J;
    page.el.innerHTML = `
      ${headerHtml(page)}
      <div class="jb-epage">
        <div class="jb-emain">
          ${generalPart(page)}
          ${page.form.parts(page.form)}
          ${formPart(4, 'Schedule', '<div data-jb-slot="when"></div>', 'Times use the server’s clock.')}
          ${formPart(5, 'Settings', '<div class="jb-wrongs" data-jb-slot="settings"></div>')}
        </div>
        <aside class="jb-eside">
          ${sideCard('Runs on', 'who')}
          ${sideCard('Timeline', 'timeline')}
        </aside>
      </div>`;
    drawParts();
  }

  // --- changing it ---
  // until they type a name of their own
  function rename() {
    const { page } = J;
    if (page.isNamed) {
      return;
    }
    page.job.name = page.form.autoName(page.job).slice(0, MAX_NAME);
    const box = page.el.querySelector('[data-jb-f="name"]');
    if (box) {
      box.value = page.job.name;
    }
  }

  function redrawAll() {
    rename();
    drawParts();
  }

  // the services a script lists come from the job's computers, after the click that changed them
  function readServices() {
    setTimeout(() => J.page?.scriptOptions?.again());
  }

  function closeLists() {
    const { page } = J;
    if (page.isPicking) {
      readServices();
    }
    page.isAdding = false;
    page.isPicking = false;
    drawAddLists();
  }

  function toggleList(name) {
    const open = !J.page[name];
    closeLists();
    J.page[name] = open;
    drawAddLists();
  }

  function togglePlace(key) {
    const { page } = J;
    if (!J.places.toggle(page.job, key)) {
      return;
    }

    rename();
    drawComputers();
    if (page.isPicking) {
      drawPlaceOffers(page.el.querySelector('[data-pl-find]').value);
    }
    drawSide();
    if (J.places.has(page.job, key)) {
      const button = page.el.querySelector(`[data-pl-x="${CSS.escape(key)}"]`);
      R.arrive(button?.closest('li'));
    }
  }

  function chooseRanges(index) {
    const step = J.page.job.steps[index];
    R.netjob.step({
      scan: step.scan,
      done: (scan) => {
        step.scan = scan;
        redrawAll();
      },
    });
  }

  // what was picked for other steps isn't what they'd want to erase
  function clearForReimage(job) {
    job.all = false;
    job.groups = [];
    if (!job.id && J.repeats(job.when)) {
      job.when = 'once';
    }
  }

  function toggleStep(step) {
    const { job } = J.page;
    const index = J.onlyOnce(step) ? job.steps.findIndex((one) => J.isSameStep(one, step)) : -1;
    const isNew = index < 0;

    if (isNew) {
      job.steps.push(J.newStep(step));
    } else {
      job.steps.splice(index, 1);
    }
    if (isNew && step.kind === 'reimage') {
      clearForReimage(job);
    }

    J.page.isAdding = false;
    redrawAll();
    if (isNew && step.kind === 'scan') {
      chooseRanges(job.steps.length - 1);
    }
  }

  function toggleSoftware(step) {
    const { steps } = J.page.job;
    const index = steps.findIndex((one) => one.kind === step.kind && one.pick === step.pick);
    if (index >= 0) {
      steps.splice(index, 1);
    } else if (steps.length < MAX_ADDED) {
      steps.push(J.newStep(step));
    } else {
      const text = `Install up to ${MAX_ADDED} packages and software groups at a time.`;
      toast(text, 'Remove one to add another.', { tone: 'warn' });
      return;
    }

    J.page.isAdding = false;
    redrawAll();
  }

  function toggleScript(box) {
    const { steps } = J.page.job;
    const id = box.dataset.jbScript;
    const index = steps.findIndex((step) => step.pick === id);
    if (index >= 0) {
      steps.splice(index, 1);
    } else if (steps.length < MAX_ADDED) {
      steps.push(J.newStep({ kind: 'script', pick: id }));
    } else {
      box.checked = false;
      toast(`Run up to ${MAX_ADDED} scripts at a time.`, 'Remove one to add another.', { tone: 'warn' });
      return;
    }

    rename();
    drawSteps();
    drawSide();
  }

  function moveStep(from, to) {
    const { steps } = J.page.job;
    const [step] = steps.splice(from, 1);
    steps.splice(to, 0, step);
    redrawAll();
  }

  function removeStep(index) {
    J.page.job.steps.splice(index, 1);
    redrawAll();
  }

  // --- saving ---
  function leave() {
    const back = J.page?.back || '#jobs';
    J.page = null;
    location.hash = back;
  }

  function save(run) {
    const { job } = J.page;
    const reimage = J.reimageStep(job);
    const computers = reimage && job.on ? J.erasedBy(job) : [];
    if (!computers.length) {
      store(run);
      return;
    }

    const number = computers.length;
    const names = number < 4 ? listed(computers.map((one) => one.computer)) : count(number, 'computer');
    const isNow = run || job.when === 'now';
    const when = isNow ? 'It starts right away.' : `It runs ${lowerFirst(J.whenWords(job))}.`;
    sure(
      `Reimage ${names}?`,
      `${J.erasedText(reimage)} ${when}`,
      isNow ? 'Reimage' : 'Save job',
      () => store(run, number),
      { type: number > BRAKE ? String(number) : '' });
  }

  async function store(run, erased) {
    const { page } = J;
    const { job, form } = page;
    page.el.querySelectorAll('[data-jb-save]').forEach((button) => {
      button.disabled = true;
    });

    let answer;
    try {
      answer = await send('/api/jobs', { ...formOf(job), name: job.name.trim(), run, count: erased });
    } catch (error) {
      oops(error);
      if (J.page === page) {
        drawSide();
      }
      return;
    }

    if (form !== J.forms.job) {
      afterStart(page, answer);
    } else if (page.flow) {
      toast(`Job ${job.id ? 'changed' : 'saved'}.`, job.name.trim());
      page.flow.saved(answer.id);
      leave();
    } else {
      afterSave(page, answer);
    }
  }

  function afterSave({ job, form }, answer) {
    const saved = `${job.name.trim()} ${job.id ? 'changed' : 'saved'}.`;
    if (answer.run) {
      toast(saved, `It started: ${form.autoName(job)}.`);
    } else if (answer.problem) {
      toast(saved, `It did not run: ${answer.problem}`, { tone: 'warn' });
    } else {
      toast(saved, `${J.whenWords(job)}.${job.on ? '' : ' It is turned off.'}`);
    }
    J.page = null;
    J.open(answer.id);
  }

  // one that started opens in Activity, one for later in Jobs
  function afterStart({ job }, answer) {
    const name = job.name.trim();
    const hasGroups = job.all || job.groups.length;
    const where = hasGroups ? `${answer.where} (${J.places.on(job).length})` : answer.where;

    J.page = null;
    if (answer.run) {
      toast(`${name} started.`, `On ${where}.`);
      R.queue.open(`run:${answer.run}`);
      return;
    }
    if (answer.problem) {
      toast(`${name} saved in Jobs.`, `It did not run: ${answer.problem}`, { tone: 'warn' });
    } else {
      toast(`${name} saved in Jobs.`, `${J.whenWords(job)}, on ${where}.`);
    }
    J.open(answer.id);
  }

  // --- clicks and typing ---
  const CLICKS = {
    '[data-jb-leave]': leave,
    '[data-jb-save]': ({ jbSave }) => save(jbSave === 'run'),
    '[data-jb-adding]': () => toggleList('isAdding'),
    '[data-pl-open]': () => toggleList('isPicking'),
    '[data-pl-add]': ({ plAdd }) => togglePlace(plAdd),
    '[data-pl-x]': ({ plX }) => {
      togglePlace(plX);
      readServices();
    },
    '[data-jb-software]': ({ jbSoftware }) => toggleSoftware(JSON.parse(jbSoftware)),
    '[data-jb-add]': ({ jbAdd }) => toggleStep(JSON.parse(jbAdd)),
    '[data-jb-scan]': ({ jbScan }) => chooseRanges(Number(jbScan)),
    '[data-jb-up]': ({ jbUp }) => moveStep(Number(jbUp), Number(jbUp) - 1),
    '[data-jb-down]': ({ jbDown }) => moveStep(Number(jbDown), Number(jbDown) + 1),
    '[data-jb-remove]': ({ jbRemove }) => removeStep(Number(jbRemove)),
  };

  const isListOpen = () => J.page.isAdding || J.page.isPicking;

  function onClick(event) {
    // taking a computer off leaves the list open
    if (isListOpen() && !event.target.closest('.jb-addw, [data-pl-x]')) {
      closeLists();
    }
    for (const [selector, run] of Object.entries(CLICKS)) {
      const button = event.target.closest(selector);
      if (button) {
        run(button.dataset);
        return;
      }
    }
  }

  // Enter adds the first match, and the next name can be typed right away
  function addFirstPlace(box) {
    const first = box.value.trim() && J.page.el.querySelector('[data-pl-add]:not(.in)');
    if (first) {
      box.value = '';
      first.click();
    }
  }

  function onKey(event) {
    const { key, target } = event;
    if (key === 'Escape' && isListOpen() && !document.querySelector('select:open')) {
      closeLists();
    }
    if (key !== 'Enter') {
      return;
    }

    if (target.matches('[data-pl-find]')) {
      event.preventDefault();
      addFirstPlace(target);
    } else if (J.page.form === J.forms.install && target.matches('[data-jb-find]')) {
      event.preventDefault();
      const first = J.firstOffer(target.value);
      if (first) {
        toggleSoftware(first);
      }
    }
  }

  function typeInField(field, box) {
    const { page } = J;
    const { job } = page;
    if (field === 'about') {
      job.about = box.value;
    } else if (field === 'times') {
      job.times = Math.max(1, Number(box.value) || 1);
      drawSchedule();
      drawSide();
    } else if (field === 'name') {
      job.name = box.value;
      page.isNamed = box.value.trim() !== '';
      drawSide();
    } else if (field === 'share') {
      J.reimageStep(job).set.files = [box.value];
      drawSide();
    } else if (field.startsWith('pick.') && box.tagName === 'INPUT') {
      job.steps[Number(field.slice(5))].pick = box.value;
    }
  }

  function onInput({ target }) {
    const { job, form } = J.page;
    if (target.matches('[data-jb-find]')) {
      fillSlot('offers', form.offers(target.value));
    } else if (target.matches('[data-pl-find]')) {
      drawPlaceOffers(target.value);
    } else if (target.matches('[data-pl-text]')) {
      job.ifText = target.value;
      drawSide();
    } else if (target.dataset.jbF) {
      typeInField(target.dataset.jbF, target);
    }
  }

  function changePick(step, value) {
    step.pick = value || null;
    if (step.kind === 'script') {
      step.set = R.scriptOpts.start(J.findScript(step.pick));
      drawSteps();
    }
    rename();
    drawSetup();
    drawSide();
  }

  function changeFiles(value) {
    const { set } = J.reimageStep(J.page.job);
    if (value === 'copy') {
      set.files = [''];
    } else {
      delete set.files;
    }
    drawParts();
    J.page.el.querySelector('[data-jb-f="share"]')?.focus();
  }

  function changeField(field, box) {
    const { job } = J.page;
    const { value } = box;
    if (field.startsWith('pick.')) {
      changePick(job.steps[Number(field.slice(5))], value);
      return;
    }

    switch (field) {
      case 'on':
        job.on = box.checked;
        return;
      case 'files':
        changeFiles(value);
        return;
      case 'signedin':
        J.reimageStep(job).set.signedin = [value];
        break;
      case 'alert':
        job.alert = value === 'yes';
        break;
      case 'start':
        J.changeStart(job, value);
        break;
      case 'retry':
      case 'day':
        job[field] = Number(value);
        break;
      default:
        job[field] = value;
    }

    if (['at', 'date', 'day', 'monthDay', 'until', 'ends'].includes(field)) {
      drawSchedule();
      drawSide();
    } else {
      drawParts();
    }
    if (field === 'start' && value === 'pick') {
      // the list has to be closed first, or it takes the calendar with it
      setTimeout(() => R.openDate(J.page.el.querySelector('[data-jb-f="date"]')), 60);
    }
  }

  const TYPED_FIELDS = ['name', 'about', 'times', 'share'];

  function onChange({ target }) {
    const field = target.dataset.jbF;
    if (target.dataset.jbScript) {
      toggleScript(target);
    } else if (target.matches('[data-pl-if]')) {
      J.page.job.if = target.value;
      drawParts();
      J.page.el.querySelector('[data-pl-text]')?.focus();
    } else if (field && !TYPED_FIELDS.includes(field)) {
      changeField(field, target);
    }
  }

  function scriptOptionsOn(element) {
    const stepOf = (key) => (J.page?.el === element ? J.page.job.steps[Number(key)] : null);
    return R.scriptOpts.on(element, {
      of: (key) => {
        const step = stepOf(key);
        return step?.kind === 'script' ? { script: J.findScript(step.pick), set: step.set } : null;
      },
      where: () => {
        const { all, groups, clients } = J.page.job;
        return all ? {} : { groups, clients };
      },
      changed: (key) => {
        const title = element.querySelector(`[data-jb-title="${key}"]`);
        if (title) {
          title.textContent = J.stepName(stepOf(key));
        }
        rename();
        drawSide();
      },
    });
  }

  const scriptOptions = new Map();
  for (const id of ['jb-edit', 'si-edit', 'sp-edit', 'im-reimage']) {
    const element = $(id);
    // a person's job uses the same element, those clicks aren't for us
    const listen = (name, run) => element.addEventListener(name, (event) => {
      if (J.page?.el === element) {
        run(event);
      }
    });
    listen('click', onClick);
    listen('keydown', onKey);
    listen('input', onInput);
    listen('change', onChange);
    scriptOptions.set(element, scriptOptionsOn(element));
  }

  // --- opening it ---
  async function loadCatalog(element) {
    element.innerHTML = LOADING;
    try {
      [J.catalog] = await Promise.all([get('/api/jobs/catalog'), J.loaded() ? null : J.load()]);
      return true;
    } catch (error) {
      element.innerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
      return false;
    }
  }

  function openPage(page) {
    J.page = {
      isNamed: false,
      isAdding: false,
      isPicking: false,
      hasCondition: false,
      was: '',
      scriptOptions: scriptOptions.get(page.el),
      ...page,
    };
    rename();
    drawPage();
  }

  // the page over another one, start() makes the steps once the catalog is read
  function addOverlay({ form, element, cover, address, home, start }) {
    let wanted = null;
    const [pageId, coverClass] = cover;

    async function open() {
      // the console shows the page again when roles are read, keep what's typed
      if (J.page?.form === form && !wanted) {
        return;
      }
      const want = wanted || {};
      const back = want.back || home;
      wanted = null;

      if (!has('jobs.manage')) {
        location.hash = back;
        return;
      }
      if (panel.is('devices') || panel.is('setup')) {
        panel.close();
      }

      $(pageId).classList.add(coverClass);
      element.hidden = false;
      const isRead = await loadCatalog(element);
      // they left while it was loading
      if (!isRead || element.hidden) {
        return;
      }

      const { isAdding = false, ...changes } = start(want);
      openPage({ form, el: element, back, isAdding, job: newJob({ when: 'now', ...changes }) });
      window.scrollTo(0, 0);
    }

    function hide() {
      if (J.page?.form === form) {
        J.page = null;
      }
      element.hidden = true;
      element.innerHTML = '';
      // a package can already be open over the same page
      if (!$(pageId).querySelector('.pk-edit:not([hidden])')) {
        $(pageId).classList.remove(coverClass);
      }
    }

    document.addEventListener('rabbidlab:show', ({ detail: [page, , rest] }) => {
      if (`#${page}/${rest?.[0]}` === address) {
        open();
      } else if (!element.hidden) {
        hide();
      }
    });

    return (want = {}) => {
      wanted = want;
      location.hash = address;
    };
  }

  const install = addOverlay({
    form: J.forms.install,
    element: $('si-edit'),
    cover: ['page-seats', 'pk-open'],
    address: '#seats/install',
    home: '#seats/installs',
    start: ({ groups = [], apps = [] }) => ({
      steps: [
        ...groups.filter(J.findGroup).map((pick) => J.newStep({ kind: 'swgroup', pick })),
        ...apps.filter(J.findPackage).map((pick) => J.newStep({ kind: 'install', pick })),
      ],
    }),
  });

  const runScripts = addOverlay({
    form: J.forms.scripts,
    element: $('sp-edit'),
    cover: ['page-scripts', 'sr-open'],
    address: '#scripts/run',
    home: '#scripts',
    start: ({ ids = [] }) => ({
      isAdding: !ids.length,
      fails: 'goon',
      steps: ids.filter(J.findScript).slice(0, MAX_ADDED).map((pick) => J.newStep({ kind: 'script', pick })),
    }),
  });

  const reimage = addOverlay({
    form: J.forms.reimage,
    element: $('im-reimage'),
    cover: ['page-imaging', 're-open'],
    address: '#imaging/reimage',
    home: '#imaging',
    start: ({ setup }) => ({
      steps: [J.newStep({ kind: 'reimage', pick: J.findSetup(setup) ? setup : null })],
    }),
  });

  // --- #jobs/new and #jobs/<id> ---
  let wantedFlow = null;

  function showEditor() {
    $('jb-list-view').hidden = true;
    $('jb-edit').hidden = false;
  }

  // settings a saved step doesn't have yet
  function fillSettings(step) {
    if (step.kind === 'script') {
      step.set = R.scriptOpts.start(J.findScript(step.pick), step.set);
    }
    if (step.kind === 'reimage') {
      const { signedin = ['warn'], files } = step.set || {};
      step.set = files ? { signedin, files: [...files] } : { signedin };
    }
  }

  async function openEditor(id) {
    const element = $('jb-edit');
    showEditor();
    R.personJobs.closePage();
    if (J.page?.el === element && !wantedFlow && (J.page.job.id || 'new') === id) {
      return;
    }

    const flow = wantedFlow;
    wantedFlow = null;
    J.page = null;
    const isRead = await loadCatalog(element);
    // they left while it was loading
    const [page, , rest] = R.where();
    if (!isRead || page !== 'jobs' || rest?.[0] !== id) {
      return;
    }

    const saved = J.find(id);
    if (id !== 'new' && !saved) {
      toast('That job no longer exists.', '', { tone: 'warn' });
      leave();
      return;
    }
    // those have a window of their own
    if (saved && J.onlyScans(saved)) {
      leave();
      J.edit(saved);
      return;
    }

    const job = saved ? formOf(saved) : newJob(flow ? { when: 'hand' } : {});
    job.steps.forEach(fillSettings);
    if (panel.is('job')) {
      panel.close();
    }
    openPage({
      form: J.forms.job,
      el: element,
      job,
      flow,
      back: flow?.back,
      was: saved?.name || '',
      isNamed: !!saved,
      hasCondition: job.if !== 'always',
    });
  }

  function closeEditor() {
    J.page = null;
    R.personJobs.closePage();
    $('jb-edit').hidden = true;
    $('jb-edit').innerHTML = '';
  }

  document.addEventListener('rabbidlab:show', ({ detail: [page, , rest] }) => {
    if (page !== 'jobs') {
      return;
    }
    const [id, personId] = rest || [];
    if (id === 'person') {
      J.page = null;
      showEditor();
      R.personJobs.openPage(personId || 'new');
    } else if (id) {
      openEditor(id);
    } else {
      closeEditor();
      J.showList();
    }
  });

  Object.assign(J, {
    formOf,
    isEditing: () => !!J.page,
    install,
    runScripts: (ids) => runScripts({ ids }),
    reimage: (setup) => reimage({ setup }),
    // flow is { name, back, saved(id) }, saving or leaving goes back to it
    forWorkflow: (id, flow) => {
      wantedFlow = flow;
      location.hash = `#jobs/${id || 'new'}`;
    },
  });
})();
