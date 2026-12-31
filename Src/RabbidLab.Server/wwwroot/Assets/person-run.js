// The window that runs a job or a workflow on people: Offboard, New user and Run
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { $, esc, count, listed, toast, send } = R;
  const { days, runSteps: S } = P;

  const MOST_USERS = 50;
  const DAY_LABELS = { first: 'Start date', last: 'Last day', hand: 'When' };
  const RUN_LABELS = { first: 'Create user', last: 'Offboard now', hand: 'Run' };
  // something still has to be filled in, the grey button says enough
  const UNFINISHED = ' ';
  const BUSY_TEXT = { first: 'Creating the user', last: 'Offboarding', hand: 'Running' };

  const dialog = $('prun-dialog');
  const body = $('prun-body');
  const runButton = $('prun-go');

  const jobs = () => R.personJobs.listed() || [];

  // --- the rows above the steps ---
  function row(label, control) {
    return `
      <div class="prun-row">
        <span>${esc(label)}</span>
        ${control}
      </div>`;
  }

  function sourceOptions(kind, items) {
    const { source } = P.run;
    return items.map(({ id, name }) => `
      <option value="${kind}:${esc(id)}"${source[kind] === id ? ' selected' : ''}>${esc(name)}</option>`).join('');
  }

  // which job or workflow, when there's a choice
  function sourceRow() {
    const { canPick, kind, source } = P.run;
    if (!canPick) {
      return '';
    }

    const workflows = R.flows.all().filter((workflow) => workflow.on && workflow.when === kind);
    if (kind !== 'hand') {
      const list = `<select data-prun-what aria-label="What to run">${sourceOptions('flow', workflows)}</select>`;
      return workflows.length > 1 ? row('Workflow', list) : '';
    }

    const runnable = jobs().filter((job) => !job.makes);
    return row('Run', `
      <select data-prun-what aria-label="What to run">
        ${source.flow || source.job ? '' : '<option value="">Select a job or workflow</option>'}
        ${workflows.length ? `<optgroup label="Workflows">${sourceOptions('flow', workflows)}</optgroup>` : ''}
        ${runnable.length ? `<optgroup label="Jobs">${sourceOptions('job', runnable)}</optgroup>` : ''}
      </select>`);
  }

  function peopleRow() {
    const { users, isGiven, about } = P.run;
    if (S.createsUser() || (isGiven && !S.hasSeveral())) {
      return '';
    }
    if (isGiven) {
      return row('Users', `<span class="prun-names">${esc(listed(about.people.map((person) => person.name)))}</span>`);
    }
    const chips = users.map((username) => P.chip(S.userName(username), `data-prun-unuser="${esc(username)}"`));
    const box = R.findadd.box('data-prun-user', users.length ? 'Add another user' : 'Find a user by name');
    return row(S.hasSeveral() ? 'Users' : 'User', `<span class="prun-chips">${chips.join('')}${box}</span>`);
  }

  const serverNow = () => days.parse(P.run.about.now);
  const dayChoices = () => R.runTimes.choices(P.run.kind, serverNow());

  // the day and the time, for one they pick themselves
  function pickedBoxes() {
    const { day, date, about } = P.run;
    if (day !== 'pick') {
      return '';
    }

    const [today, now] = about.now.split('T');
    const [pickedDay, pickedTime] = days.boxText(date).split('T');
    const isOff = S.hasStarted();
    const dayBox = R.dateBox({ attributes: 'data-prun-day', value: pickedDay, label: 'Date', min: today, today, isOff });
    const over = pickedDay === today ? now : '';
    return dayBox + R.timeBox({ attributes: 'data-prun-time', value: pickedTime, label: 'Time', over, isOff });
  }

  function dayRow() {
    const { kind, day, about } = P.run;
    const list = dayChoices().map(({ key, label }) => [key, label]);
    const label = DAY_LABELS[kind];
    const control = `
      <span class="prun-when">
        <select data-prun-quick aria-label="${label}"${S.hasStarted() ? ' disabled' : ''}>${S.choices(list, day)}</select>
        <span data-prun="picked">${pickedBoxes()}</span>
      </span>`;
    return `${row(label, control)}
      <p class="prun-zone" data-prun="zone"${day === 'now' ? ' hidden' : ''}>${esc(`Server time, ${about.zone}`)}</p>`;
  }

  function fieldControl(field, index) {
    const { label, kind } = field;
    const value = P.run.values[label] || '';
    const attributes = `data-prun-ask="${esc(label)}" aria-label="${esc(label)}"`;
    if (kind === 'choice') {
      const list = [['', ''], ...field.choices.map((choice) => [choice, choice])];
      return `<select ${attributes}>${S.choices(list, value)}</select>`;
    }
    if (kind === 'ou') {
      return P.ouPicker({
        id: `prun-ask-${index}`,
        lead: `${label}.`,
        attributes,
        choices: S.choices([['', ''], ...S.ouChoices()], value),
      });
    }
    if (kind === 'user') {
      return value
        ? `<span class="prun-chips">${P.chip(S.userName(value), `data-prun-unask="${esc(label)}"`)}</span>`
        : R.findadd.box(`data-prun-user-of="${esc(label)}"`, 'Find a user by name');
    }
    if (kind === 'date') {
      return R.dateBox({ attributes, value, label, today: P.run.about.now.slice(0, 10), canClear: !field.required });
    }
    return `<input ${attributes} value="${esc(value)}" maxlength="400" autocomplete="off">`;
  }

  function fieldRow(field, index) {
    return row(field.required ? field.label : `${field.label} (optional)`, fieldControl(field, index));
  }

  // --- why it can't run yet ---
  // the day can be long gone when an old one is edited, that's fine as long as it stays the same
  function isTooLate() {
    const { date, plan } = P.run;
    if (S.hasStarted() || S.runsNow() || date > serverNow()) {
      return false;
    }
    return !plan || days.boxText(date) !== plan.dayLocal;
  }

  function problemText() {
    const { stages, users, values, about } = P.run;
    if (!stages.length || (!S.createsUser() && !users.length)) {
      return UNFINISHED;
    }
    if (isTooLate()) {
      return 'Pick a time later than now.';
    }
    if (about.fields.some((field) => field.required && !(values[field.label] || '').trim())) {
      return UNFINISHED;
    }

    const ticked = S.openSteps(S.knownValues()).filter(({ isOn }) => isOn);
    if (!ticked.length) {
      return 'Select at least one step.';
    }
    const valuesOf = (kind) => ticked.filter(({ step }) => step.kind === kind).map(({ step, address }) => S.valueOf(step, address));
    if (valuesOf('move').includes('')) {
      return 'Select the OU to move to.';
    }
    return valuesOf('archive').every((share) => share.startsWith('\\\\')) ? '' : 'Enter the archive share, such as \\\\FS01\\Archive$.';
  }

  function drawButton() {
    const { kind, plan } = P.run;
    const problem = problemText();
    const now = S.runsNow();
    R.say('prun-problem', problem.trim());
    runButton.disabled = !!problem;
    runButton.className = kind === 'last' && now && !plan ? 'danger solid' : 'primary';
    if (plan) {
      runButton.textContent = 'Save changes';
    } else {
      runButton.textContent = now ? RUN_LABELS[kind] : 'Schedule';
    }
  }

  // --- drawing ---
  function offboardTitle(person) {
    if (person) {
      return `Offboard ${person.name}`;
    }
    return P.run.isGiven ? `Offboard ${count(P.run.users.length, 'user')}` : 'Offboard a user';
  }

  function titleText() {
    const { kind, plan, source, isGiven } = P.run;
    if (plan) {
      return kind === 'last'
        ? `Edit the offboarding of ${plan.name}`
        : `Edit ${plan.flowName || plan.stages[0].name} for ${plan.name}`;
    }
    if (kind === 'first') {
      return 'New user';
    }

    const person = isGiven && P.run.about ? S.onlyPerson() : null;
    if (kind === 'last') {
      return offboardTitle(person);
    }
    const running = source.flow ? R.flows.get(source.flow) : R.personJobs.get(source.job);
    return person ? `Run a job or workflow on ${person.name}` : `Run ${running?.name || 'a job or workflow'}`;
  }

  function drawSteps() {
    const known = S.knownValues();
    const stages = P.run.stages.map((stage, index) => S.stageBlock(stage, index, known));
    body.querySelector('[data-prun="steps"]').innerHTML = stages.join('');
    drawButton();
  }

  function draw() {
    const { about, stages } = P.run;
    const scroll = body.scrollTop;
    // whoever is typing in a box stays in it
    const { prunUser, prunAsk } = document.activeElement?.dataset || {};

    $('prun-title').textContent = titleText();
    body.innerHTML = [
      sourceRow(),
      peopleRow(),
      stages.length ? dayRow() : '',
      ...about.fields.map(fieldRow),
      '<div data-prun="steps"></div>',
    ].join('');
    drawSteps();

    body.scrollTop = scroll;
    if (prunUser !== undefined) {
      body.querySelector('[data-prun-user]')?.focus();
    } else if (prunAsk) {
      body.querySelector(`[data-prun-ask="${CSS.escape(prunAsk)}"]`)?.focus();
    }
  }

  function showProblem(error) {
    R.skeleton(body, '');
    body.innerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
    runButton.disabled = true;
  }

  // --- reading ---
  const copyStages = (stages) => stages.map((stage) => ({ ...stage }));

  function takePlan(plan, isNew) {
    const { run } = P;
    run.plan = plan;
    run.kind = plan.when;
    run.stages = copyStages(plan.stages);
    run.users = plan.username ? [plan.username] : [];
    if (isNew) {
      run.day = 'pick';
      run.date = days.parse(plan.dayLocal);
    }
  }

  // what was ticked and typed stays when only the people change
  async function read(isNew = false) {
    const { run } = P;
    const { source, users } = run;
    run.reading = (run.reading || 0) + 1;
    const turn = run.reading;
    runButton.disabled = true;

    if (!source.flow && !source.job && !source.plan) {
      run.about = { people: users.map((username) => ({ username, name: S.userName(username) })), fields: [] };
      draw();
      return;
    }

    const about = await send('/api/people/look', { ...source, users });
    if (P.run !== run || run.reading !== turn) {
      return;
    }
    run.about = about;
    if (about.plan) {
      takePlan(about.plan, isNew);
    } else if (isNew) {
      run.stages = copyStages(about.stages);
      run.off.clear();
      run.set.clear();
    }
    draw();
  }

  async function readOrSay(isNew) {
    try {
      await read(isNew);
    } catch (error) {
      showProblem(error);
    }
  }

  // --- opening ---
  // an empty list only means less to pick from
  async function readList(path) {
    try {
      return await R.keep(path, 60000);
    } catch {
      return null;
    }
  }

  async function readLists() {
    const [places, people] = await Promise.all([
      readList('/api/ad/places'),
      readList('/api/ad/users'),
      R.flows.listed() ? null : R.flows.load(),
    ]);
    const nameOf = (user) => user.name || user.username;
    return {
      places: (places || []).filter((place) => !place.fixed),
      users: (people?.users || []).filter((user) => !user.service).sort((a, b) => nameOf(a).localeCompare(nameOf(b))),
    };
  }

  function kindOf({ flow, job }) {
    if (flow) {
      return R.flows.get(flow)?.when;
    }
    return R.personJobs.get(job)?.makes ? 'first' : 'hand';
  }

  // source is { flow }, { job } or { plan }. users are logon names, when a page sent them along
  async function open({ users = [], kind = '', canPick = false, ...source }) {
    const run = {
      source,
      kind,
      canPick,
      users,
      isGiven: users.length > 0 || !!source.plan,
      about: null,
      plan: null,
      stages: [],
      values: {},
      day: 'now',
      date: null,
      // what was ticked off or set by hand, by "job.step"
      off: new Map(),
      set: new Map(),
    };
    P.run = run;

    $('prun-title').textContent = 'Run';
    R.say('prun-problem', '');
    runButton.disabled = true;
    R.skeleton(body, 'form', 5);
    if (!dialog.open) {
      dialog.showModal();
    }

    try {
      const lists = await readLists();
      if (P.run !== run) {
        return;
      }
      P.runLists = lists;
      run.kind ||= kindOf(source);
      $('prun-title').textContent = source.plan ? 'Edit' : titleText();
      await read(true);
    } catch (error) {
      if (P.run === run) {
        showProblem(error);
      }
    }
  }

  async function offboard(usernames) {
    if (!R.flows.listed()) {
      await R.flows.load();
    }
    const workflow = R.flows.all().find((known) => known.on && known.when === 'last');
    if (!workflow) {
      const openWorkflows = {
        label: 'Workflows',
        run: () => {
          location.hash = '#workflows';
        },
      };
      toast(
        'No offboarding workflow is enabled.',
        'Enable one on the Workflows page, or make one.',
        { tone: 'warn', action: openWorkflows },
      );
      return;
    }
    open({ flow: workflow.id, kind: 'last', users: usernames, canPick: true });
  }

  // --- running it ---
  function formOf() {
    const { plan, source, users, values, date, stages } = P.run;
    const changes = S.openSteps(S.knownValues()).map(({ step, stage, index, address, isOn }) => {
      const value = S.canSet(step) ? S.valueOf(step, address) : '';
      const isChanged = S.canSet(step) && value !== S.savedValue(step);
      return { stage, step: index, off: !isOn, value: isChanged ? value : null };
    });
    return {
      ...(plan ? {} : { flow: source.flow, job: source.job, users, values }),
      when: S.runsNow() ? 'now' : days.boxText(date),
      days: stages.map((stage) => stage.days),
      changes,
    };
  }

  function busyText() {
    if (P.run.plan) {
      return 'Saving';
    }
    return S.runsNow() ? BUSY_TEXT[P.run.kind] : 'Scheduling';
  }

  function sayScheduled(plans) {
    const [plan] = plans;
    const [stage] = plan.stages;
    const who = plans.length > 1 ? count(plans.length, 'user') : plan.name;
    toast(`${plan.flowName || stage.name} scheduled.`, `For ${who}, ${stage.shown}.`, { action: R.offboard.openInActivity(plan, stage) });
  }

  function sayStarted(plans) {
    const ran = plans.filter((plan) => plan.stages[0].ran);
    const failed = ran.find((plan) => plan.stages[0].state === 'failed');
    if (failed || ran.length === 1) {
      const plan = failed || ran[0];
      R.offboard.sayRan(plan, plan.stages[0]);
    } else if (ran.length) {
      toast(`${ran[0].stages[0].name} completed.`, `For ${count(ran.length, 'user')}.`);
    } else {
      sayScheduled(plans);
    }
    return ran.length > 0;
  }

  async function submit() {
    const { plan, users } = P.run;
    const who = S.onlyPerson()?.name || (S.hasSeveral() ? count(users.length, 'user') : '');
    const form = formOf();
    R.busy(dialog, busyText(), who);
    try {
      const { plans } = await send(plan ? `/api/people/plans/${plan.id}` : '/api/people/run', form);
      dialog.close();
      let hasRun = false;
      if (plan) {
        toast('Changes saved.', `${plans[0].name}: ${plans[0].status}.`);
      } else {
        hasRun = sayStarted(plans);
      }
      R.offboard.changed(plans.map(({ username }) => username).filter(Boolean), hasRun);
    } catch (error) {
      if (!error.cancelled) {
        R.say('prun-problem', error.message);
      }
    } finally {
      R.busy(dialog, '');
    }
  }

  // --- events ---
  function removeUser(username) {
    P.run.users = P.run.users.filter((other) => other !== username);
    readOrSay();
  }

  function tickStep(address, isOn) {
    P.run.off.set(address, !isOn);
    drawSteps();
    body.querySelector(`[data-prun-on="${address}"]`)?.focus();
  }

  function keepGroups(address) {
    const kept = [...body.querySelectorAll(`[data-prun-keep="${address}"]:not(:checked)`)].map((box) => box.value);
    P.run.set.set(address, kept.join('\n'));
    drawButton();
  }

  function answer(label, value) {
    P.run.values[label] = value;
    drawSteps();
  }

  // the jobs after it move along, never before it
  function changeDays(index, value) {
    const { stages } = P.run;
    stages[index].days = value;
    for (const stage of stages.slice(index + 1)) {
      stage.days = Math.max(stage.days, value);
    }
    drawSteps();
  }

  function drawDay() {
    body.querySelector('[data-prun="picked"]').innerHTML = pickedBoxes();
    body.querySelector('[data-prun="zone"]').hidden = P.run.day === 'now';
    drawSteps();
  }

  function pickDay(key) {
    const { run } = P;
    const choices = dayChoices();
    run.day = key;
    if (key === 'pick') {
      run.date = R.runTimes.halfHour(run.date || choices.find(({ date }) => date).date);
    } else {
      run.date = choices.find((choice) => choice.key === key).date;
    }
    drawDay();
    if (key === 'pick') {
      // the list has to be closed first, or it takes the calendar with it
      setTimeout(() => R.openDate(body.querySelector('[data-prun-day]')), 60);
    }
  }

  function changeDay() {
    const picked = days.parse(`${body.querySelector('[data-prun-day]').value}T${body.querySelector('[data-prun-time]').value}`);
    const now = serverNow();
    // today, and that time is over
    P.run.date = picked > now ? picked : R.runTimes.halfHour(new Date(now.getTime() + 60000));
    drawDay();
  }

  function pickSource(value) {
    const [kind, id] = value.split(':');
    P.run.source = { [kind]: id };
    readOrSay(true);
  }

  dialog.addEventListener('click', ({ target }) => {
    if (target.closest('#prun-cancel')) {
      dialog.close();
      return;
    }
    if (!P.run?.about) {
      return;
    }
    const user = target.closest('[data-prun-unuser]');
    const field = target.closest('[data-prun-unask]');
    if (target.closest('#prun-go')) {
      submit();
    } else if (user) {
      removeUser(user.dataset.prunUnuser);
    } else if (field) {
      P.run.values[field.dataset.prunUnask] = '';
      draw();
    }
  });

  dialog.addEventListener('close', () => {
    P.run = null;
  });

  const CHANGES = {
    '[data-prun-on]': ({ checked, dataset }) => tickStep(dataset.prunOn, checked),
    '[data-prun-keep]': ({ dataset }) => keepGroups(dataset.prunKeep),
    '[data-prun-set]': ({ value, dataset }) => {
      P.run.set.set(dataset.prunSet, value.trim());
      drawButton();
    },
    // typed ones are read as they're typed. redrawing on leaving the box loses the click that left it
    'select[data-prun-ask]': ({ value, dataset }) => answer(dataset.prunAsk, value),
    '[data-prun-days]': ({ value, dataset }) => changeDays(Number(dataset.prunDays), Number(value)),
    '[data-prun-quick]': ({ value }) => pickDay(value),
    '[data-prun-day]': () => {
      changeDay();
      body.querySelector('[data-date-open]').focus();
    },
    '[data-prun-time]': changeDay,
    '[data-prun-what]': ({ value }) => pickSource(value),
  };

  const TYPING = {
    'input[data-prun-ask]': ({ value, dataset }) => answer(dataset.prunAsk, value),
    'input[data-prun-set]': ({ value, dataset }) => {
      P.run.set.set(dataset.prunSet, value);
      drawButton();
    },
  };

  function handle(handlers, box) {
    const selector = P.run?.about && Object.keys(handlers).find((known) => box.matches(known));
    if (selector) {
      handlers[selector](box);
    }
  }

  dialog.addEventListener('change', ({ target }) => handle(CHANGES, target));
  dialog.addEventListener('input', ({ target }) => handle(TYPING, target));

  // --- find a user ---
  function userItems(offText = () => '') {
    return P.runLists.users.map(({ username, name }) => ({
      id: username,
      icon: 'user',
      name: name || username,
      sub: username,
      also: username,
      off: offText(username),
    }));
  }

  const noUser = (text) => `No user matches “${text}”.`;

  R.findadd.on(body, '[data-prun-user]', {
    items: () => userItems((username) => (P.run.users.includes(username) ? 'Added' : '')),
    pick: ({ id }) => {
      if (P.run.users.length >= MOST_USERS) {
        toast(`Select up to ${MOST_USERS} users.`, '', { tone: 'warn' });
        return;
      }
      P.run.users = [...P.run.users, id];
      readOrSay();
    },
    none: noUser,
  });

  R.findadd.on(body, '[data-prun-user-of]', {
    items: () => userItems(),
    pick: ({ id }) => {
      P.run.values[document.activeElement.dataset.prunUserOf] = id;
      draw();
    },
    none: noUser,
  });

  R.personRun = {
    open,
    offboard,
    runFor: ({ username }) => open({ kind: 'hand', users: [username], canPick: true }),
  };
})();
