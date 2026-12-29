// The page of a job for a person, at #jobs/person/new and #jobs/person/<id>
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { $, esc, svg, panel, toast, send, oops, formPart, lowerFirst } = R;
  const { OTHER, token, lines } = P;

  const element = $('jb-edit');
  const NEW_JOB = { id: null, name: '', about: '', goon: false, fields: [], steps: [] };

  // the workflow that sent them here, until the page opens
  let wantedFlow = null;
  // the id being opened, null once it's there or they left
  let opening = null;
  let renaming = null;

  // --- drawing ---
  function put(slot, html) {
    element.querySelector(`[data-pj-slot="${slot}"]`).innerHTML = html;
  }

  function saveButtons(flow) {
    return flow
      ? '<button type="button" class="primary" data-pj-save>Save job</button>'
      : `<button type="button" data-pj-save>Save</button>
        <button type="button" class="primary" data-pj-save="run">Save and run…</button>`;
  }

  function generalPart({ name, about }) {
    return formPart(1, 'General', `
      <div class="jb-name">
        <input data-pj-name value="${esc(name)}" maxlength="80" placeholder="Name (the step names if left empty)"
          autocomplete="off" spellcheck="false" aria-label="Name">
        <textarea data-pj-about rows="2" maxlength="200" placeholder="Description (optional)"
          aria-label="Description">${esc(about)}</textarea>
      </div>`);
  }

  function asksPart() {
    const about = 'Filled in each time the job runs. A step uses a field by its name in braces, such as {Department}.';
    const button = `<button type="button" class="jb-add" data-pj-ask>${svg('plus')}Add a field</button>`;
    return formPart(2, 'Asks for', '<ol class="pj-asks" data-pj-slot="asks"></ol>', about, button);
  }

  function settingsPart({ goon }) {
    const choices = [['stop', 'Stop there'], ['goon', 'Run the rest']];
    return formPart(4, 'Settings', `
      <div class="jb-wrongs">
        <div class="jb-wr">
          <span>If a step fails</span>
          ${P.select('data-pj-goon', choices, goon ? 'goon' : 'stop', 'A step fails')}
        </div>
      </div>`);
  }

  function drawPage() {
    const { job, flow, oldName } = P.page;
    const steps = formPart(
      3,
      'Steps',
      '<ol class="jb-steps" data-pj-slot="steps"></ol>',
      'Steps run in order.',
      '<div class="jb-addw" data-pj-slot="add"></div>',
    );

    element.innerHTML = `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${R.backLink(flow ? flow.name : 'Jobs', 'data-pj-leave')}
          <h1>${esc(job.id ? `Edit ${oldName}` : 'New job for a person')}</h1>
        </div>
        <div class="jb-ebtns">
          <span class="so-need" data-pj-slot="need"></span>
          <button type="button" data-pj-leave>Cancel</button>
          ${saveButtons(flow)}
        </div>
      </header>
      <div class="jb-epage">
        <div class="jb-emain">
          ${generalPart(job)}
          ${asksPart()}
          ${steps}
          ${settingsPart(job)}
        </div>
        <aside class="jb-eside">
          <div class="jb-card">
            <p class="jb-ch">Runs on</p>
            <p class="jb-more" data-pj-slot="on"></p>
          </div>
          <div class="jb-card">
            <p class="jb-ch">Runs as</p>
            <p class="jb-more">The service account, within the roles of whoever runs or schedules it.</p>
          </div>
        </aside>
      </div>`;
    draw();
  }

  function drawFields() {
    const rows = P.page.job.fields.map(P.fieldRow);
    put('asks', rows.join('') || '<li class="jb-none">Nothing but the user.</li>');
  }

  function drawSteps() {
    const rows = P.page.job.steps.map(P.stepRow);
    put('steps', rows.join('') || '<li class="jb-none">No steps yet. Add a step, at the top right.</li>');
  }

  function drawAddList() {
    const { isAdding } = P.page;
    const list = !isAdding ? '' : `
      <div class="jb-menu">
        <label class="jb-find">
          ${svg('search')}
          <input data-pj-q placeholder="Find a step" autocomplete="off" spellcheck="false" aria-label="Find a step">
        </label>
        <div class="jb-clist" data-pj-slot="offers">${P.stepOffers('')}</div>
      </div>`;
    put('add', `
      <button type="button" class="jb-add" data-pj-adding aria-expanded="${isAdding}">${svg('plus')}Add a step</button>
      ${list}`);
    element.querySelector('[data-pj-q]')?.focus({ preventScroll: true });
  }

  function drawSide() {
    const { job } = P.page;
    const missing = P.missingText();
    put('on', P.createsUser() ? 'A new user, made by the first step.' : 'A user, selected when it runs.');
    put('need', esc(missing));
    for (const button of element.querySelectorAll('[data-pj-save]')) {
      button.disabled = !!missing || !job.steps.length || !job.name.trim();
    }
  }

  // called after its steps until they type a name
  function rename() {
    const { job, isNamed } = P.page;
    if (isNamed) {
      return;
    }

    const steps = job.steps.map((step) => R.personJobs.labelOf(step.kind));
    const short = steps.map((label, index) => (index ? lowerFirst(label) : label)).join(' and ');
    // leaves room for the number, 80 is the most a name can have
    const base = (steps.length < 3 ? short : `${steps[0]} and ${steps.length - 1} more steps`).slice(0, 74);
    const others = R.personJobs.listed().filter(({ id }) => id !== job.id);
    const isTaken = (name) => others.some((other) => R.sameText(other.name, name));

    job.name = base;
    for (let number = 2; base && isTaken(job.name); number += 1) {
      job.name = `${base} (${number})`;
    }
    element.querySelector('[data-pj-name]').value = job.name;
  }

  function redrawSteps() {
    drawSteps();
    drawSide();
  }

  function draw() {
    drawFields();
    drawSteps();
    drawAddList();
    rename();
    drawSide();
  }

  // --- leaving and saving ---
  function leave() {
    const back = P.page?.flow?.back || '#jobs';
    P.page = null;
    location.hash = back;
  }

  async function save(action, button) {
    const { job, flow } = P.page;
    const name = job.name.trim();
    R.doing(button, 'Saving');
    try {
      const { id } = await send('/api/people/jobs', {
        ...job,
        name,
        steps: job.steps.map(({ kind, values }) => ({ kind, values })),
      });
      await R.personJobs.load();
      toast(job.id ? 'Job changed.' : 'Job saved.', name);
      flow?.saved(id);
      leave();
      if (flow) {
        return;
      }
      R.jobs.open(id);
      if (action === 'run') {
        R.personRun.open({ job: id });
      }
    } catch (error) {
      oops(error);
      R.doing(button);
    }
  }

  // --- fields ---
  function addField() {
    const { fields } = P.page.job;
    fields.push({ label: '', kind: 'text', required: false, choices: [] });
    drawFields();
    drawSide();
    element.querySelector(`[data-pj-label="${fields.length - 1}"]`).focus();
  }

  function removeField(index) {
    P.page.job.fields.splice(index, 1);
    draw();
  }

  // "Manager email" is "Manager" for a moment while it's typed, so rename from what the steps said before
  function beforeRenaming(index) {
    const { fields, steps } = P.page.job;
    const name = fields[index].label.trim();
    const isShared = fields.some((field, other) => other !== index && R.sameText(field.label.trim(), name));
    return {
      name: isShared ? '' : name,
      values: steps.map((step) => ({ ...step.values })),
    };
  }

  function renameField(index, text) {
    const { fields, steps } = P.page.job;
    renaming ||= beforeRenaming(index);
    fields[index].label = text.replace(/[{}]/g, '');
    const name = fields[index].label.trim() || renaming.name;
    if (renaming.name) {
      steps.forEach((step, number) => {
        for (const [key, value] of Object.entries(renaming.values[number])) {
          step.values[key] = value.replaceAll(token(renaming.name), token(name));
        }
      });
    }
    drawSteps();
  }

  function changeFieldKind(index, kind) {
    P.page.job.fields[index].kind = kind;
    drawFields();
    drawSteps();
  }

  // --- steps ---
  function toggleAddList() {
    P.page.isAdding = !P.page.isAdding;
    drawAddList();
  }

  // creating the user is always the first step, and it needs a name to work with
  function addCreateStep(step) {
    const { fields, steps } = P.page.job;
    for (const label of ['Last name', 'First name']) {
      if (!fields.some((field) => R.sameText(field.label.trim(), label))) {
        fields.unshift({ label, kind: 'text', required: true, choices: [] });
      }
    }
    steps.unshift(step);
  }

  function addStep(kind) {
    const { steps } = P.page.job;
    const step = P.newStep(kind);
    if (kind === 'create') {
      addCreateStep(step);
    } else {
      steps.push(step);
    }

    P.page.isAdding = false;
    draw();
    R.arrive(element.querySelectorAll('.jb-step')[steps.indexOf(step)]);
  }

  function removeStep(index) {
    P.page.job.steps.splice(index, 1);
    draw();
  }

  function moveStep(value) {
    const { steps } = P.page.job;
    const [index, by] = value.split('.').map(Number);
    const [step] = steps.splice(index, 1);
    steps.splice(index + by, 0, step);
    draw();
  }

  // "3.keep.CN=a.b" is step 3, its keep, and what's left
  function partsOf(address) {
    const [index, key, ...rest] = address.split('.');
    return { step: P.page.job.steps[index], index, key, value: rest.join('.') };
  }

  const isList = (key) => key === 'groups' || key === 'keep';

  function removeChip(address) {
    const { step, key, value } = partsOf(address);
    step.values[key] = lines(step.values[key]).filter((line) => line !== value).join('\n');
    if (!isList(key) && key !== 'template') {
      step.isOther = true;
    }
    redrawSteps();
  }

  function insertField(address, button) {
    const [index] = address.split('.');
    const label = address.slice(index.length + 1);
    const { lastBox } = P.page;
    const isHere = lastBox?.isConnected && lastBox.dataset.pjV.startsWith(`${index}.`);
    const box = isHere ? lastBox : button.closest('.jb-step').querySelector('.so-opts :is(input, textarea)[data-pj-v]');

    box.setRangeText(token(label), box.selectionStart, box.selectionEnd, 'end');
    box.dispatchEvent(new Event('input', { bubbles: true }));
    box.focus();
  }

  function changeChoice(address, value) {
    const { step, index, key } = partsOf(address);
    step.isOther = value === OTHER;
    step.values[key] = step.isOther ? '' : value;
    drawSteps();
    element.querySelector(`[data-pj-find="${index}.${key}"], input[data-pj-v="${index}.${key}"]`)?.focus();
  }

  function changeSelect(address, value) {
    const { step, key } = partsOf(address);
    step.values[key] = value;
    if (key === 'about') {
      drawSteps();
    }
  }

  // --- events ---
  const CLICKS = {
    leave,
    save,
    adding: toggleAddList,
    add: addStep,
    ask: addField,
    unask: (index) => removeField(Number(index)),
    x: (index) => removeStep(Number(index)),
    mv: moveStep,
    off: removeChip,
    ins: insertField,
  };

  element.addEventListener('click', (event) => {
    if (!P.page) {
      return;
    }
    if (P.page.isAdding && !event.target.closest('.jb-addw')) {
      toggleAddList();
    }
    for (const [name, act] of Object.entries(CLICKS)) {
      const button = event.target.closest(`[data-pj-${name}]:not(:disabled)`);
      if (button) {
        act(button.getAttribute(`data-pj-${name}`), button);
        return;
      }
    }
  });

  element.addEventListener('keydown', (event) => {
    if (!P.page) {
      return;
    }
    if (event.key === 'Escape' && P.page.isAdding) {
      toggleAddList();
    }
    if (event.key === 'Enter' && event.target.matches('[data-pj-q]')) {
      event.preventDefault();
      if (event.target.value.trim()) {
        element.querySelector('[data-pj-add]:not(:disabled)')?.click();
      }
    }
  });

  element.addEventListener('focusin', ({ target }) => {
    if (!P.page) {
      return;
    }
    if (target.matches('input[data-pj-v], textarea[data-pj-v]')) {
      P.page.lastBox = target;
    } else if (target.dataset.pjLabel) {
      renaming = null;
    }
  });

  const TYPING = {
    '[data-pj-name]': ({ value }) => {
      P.page.job.name = value;
      P.page.isNamed = !!value.trim();
    },
    '[data-pj-about]': ({ value }) => {
      P.page.job.about = value;
    },
    '[data-pj-choices]': ({ value, dataset }) => {
      P.page.job.fields[dataset.pjChoices].choices = value.split(',').map((choice) => choice.trim()).filter(Boolean);
    },
    '[data-pj-label]': ({ value, dataset }) => renameField(Number(dataset.pjLabel), value),
    'input[data-pj-v], textarea[data-pj-v]': ({ value, dataset }) => {
      const { step, key } = partsOf(dataset.pjV);
      step.values[key] = value;
    },
  };

  const CHANGES = {
    '[data-pj-goon]': ({ value }) => {
      P.page.job.goon = value === 'goon';
    },
    '[data-pj-req]': ({ checked, dataset }) => {
      P.page.job.fields[dataset.pjReq].required = checked;
    },
    '[data-pj-kind]': ({ value, dataset }) => changeFieldKind(dataset.pjKind, value),
    '[data-pj-who]': ({ value, dataset }) => changeChoice(dataset.pjWho, value),
    'select[data-pj-v]': ({ value, dataset }) => changeSelect(dataset.pjV, value),
  };

  function handle(handlers, box) {
    const selector = P.page && Object.keys(handlers).find((known) => box.matches(known));
    if (selector) {
      handlers[selector](box);
      drawSide();
    }
  }

  element.addEventListener('input', ({ target }) => {
    if (P.page && target.matches('[data-pj-q]')) {
      put('offers', P.stepOffers(target.value));
    } else {
      handle(TYPING, target);
    }
  });
  element.addEventListener('change', ({ target }) => handle(CHANGES, target));

  // --- find a group or a user ---
  const boxNow = () => partsOf(document.activeElement?.dataset.pjFind || '0.');

  function groupItems(step, key) {
    const added = lines(step.values[key]);
    return P.lists.groups.map((group) => ({
      id: group.dn,
      icon: 'users',
      name: group.name,
      sub: group.description || '',
      off: added.some((dn) => R.sameText(dn, group.dn)) ? 'Added' : '',
    }));
  }

  function userItems() {
    return P.lists.users.map(({ username, name }) => ({
      id: username,
      icon: 'user',
      name: name || username,
      sub: username,
      also: username,
    }));
  }

  R.findadd.on(element, '[data-pj-find]', {
    items: () => {
      const { step, key } = boxNow();
      return isList(key) ? groupItems(step, key) : userItems();
    },
    pick: ({ id }) => {
      const { step, index, key } = boxNow();
      step.values[key] = isList(key) ? [...lines(step.values[key]), id].join('\n') : id;
      redrawSteps();
      setTimeout(() => element.querySelector(`[data-pj-find="${index}.${key}"]`)?.focus());
    },
    none: (text) => `No ${isList(boxNow().key) ? 'group' : 'user'} matches “${text}”.`,
  });

  // --- opening ---
  // the page still works when one of these can't be read, its box just finds nothing
  async function readList(path) {
    try {
      return await R.keep(path, 60000);
    } catch {
      return null;
    }
  }

  async function readLists() {
    const [places, groups, users] = await Promise.all([
      readList('/api/ad/places'),
      readList('/api/ad/groups'),
      readList('/api/ad/users'),
      R.personJobs.load(),
    ]);
    P.lists = {
      places: (places || []).filter((place) => !place.fixed),
      groups: groups || [],
      users: (users?.users || []).filter((user) => !user.service),
    };
  }

  // jobs.js calls this every time the page shows, a page being filled in stays as it is
  async function openPage(id) {
    const isOpen = P.page && (P.page.job.id || 'new') === id;
    if (!wantedFlow && (isOpen || opening?.id === id)) {
      return;
    }

    const mine = { id };
    opening = mine;
    const flow = wantedFlow;
    wantedFlow = null;
    P.page = null;
    element.innerHTML = '<div class="jb-eskel"></div>';
    if (panel.is('pjob')) {
      panel.close();
    }
    if (!R.personJobs.canManage()) {
      leave();
      return;
    }

    await readLists();
    // they left while it was reading
    if (opening !== mine) {
      return;
    }
    opening = null;
    if (R.where()[2]?.[1] !== id) {
      return;
    }

    const saved = id === 'new' ? null : R.personJobs.get(id);
    const problem = R.personJobs.problem();
    if (!saved && (id !== 'new' || problem)) {
      toast(problem ? 'The job could not be opened.' : 'That job no longer exists.', problem, { tone: 'warn' });
      leave();
      return;
    }

    P.page = {
      job: saved ? R.personJobs.formOf(saved) : structuredClone(NEW_JOB),
      oldName: saved?.name || '',
      isNamed: !!saved,
      isAdding: false,
      flow,
    };
    drawPage();
    window.scrollTo(0, 0);
  }

  function closePage() {
    P.page = null;
    opening = null;
  }

  Object.assign(R.personJobs, {
    openPage,
    closePage,
    editing: () => !!P.page,
    // from a workflow's page: its name, the way back, and what to do once the job is saved
    forWorkflow: (id, flow) => {
      wantedFlow = flow;
      location.hash = `#jobs/person/${id || 'new'}`;
    },
  });
})();
