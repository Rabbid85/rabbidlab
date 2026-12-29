// The steps in the run window: in words, whether there's anything to do for these people, and what can be set for them
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { esc, listed, options, sameText } = R;
  const { fill, shown, lines, days } = P;

  const DONE = ['done', 'skipped'];
  // what can be set on a step here, by its kind
  const VALUE_KEYS = {
    reports: 'to',
    note: 'text',
    move: 'ou',
    ungroup: 'keep',
    archive: 'to',
  };

  // the window that is open, and the users and OUs it offers
  P.run = null;
  P.runLists = { users: [], places: [] };

  const onlyPerson = () => (P.run.about.people.length === 1 ? P.run.about.people[0] : null);
  const hasSeveral = () => P.run.users.length > 1;
  const createsUser = () => P.run.stages[0]?.steps[0]?.kind === 'create';
  // the first day can't move once its job ran
  const hasStarted = () => !!P.run.plan && P.run.plan.stages[0].state !== 'scheduled';
  const isLocked = (stage) => !!P.run.plan && !['scheduled', 'failed'].includes(stage.state);
  const runsNow = () => P.run.day === 'now' && !hasStarted();

  function startDate() {
    const { day, date, about } = P.run;
    if (day !== 'now') {
      return date;
    }
    return about.now ? days.parse(about.now) : null;
  }

  const findUser = (id) => P.runLists.users.find((user) => sameText(user.username, id) || sameText(user.dn, id));

  function userName(id) {
    const user = id && findUser(id);
    return user ? user.name || user.username : shown(id);
  }

  // --- what {Field} is here ---
  function answerText({ label, kind }) {
    const answer = P.run.values[label] || '';
    if (kind === 'user') {
      return userName(answer);
    }
    return kind === 'ou' ? P.nameOfDn(answer) : answer;
  }

  function personValues() {
    const person = onlyPerson();
    if (person) {
      return { Name: person.name, 'Logon name': person.username, Manager: person.manager || '' };
    }
    if (hasSeveral()) {
      return { Name: 'their name', 'Logon name': 'their logon name', Manager: 'their manager' };
    }
    return { Name: createsUser() ? 'the new user' : '', 'Logon name': '', Manager: '' };
  }

  function knownValues() {
    const { plan, about } = P.run;
    const date = startDate();
    const day = date ? days.longDay(date) : '';
    const saved = Object.entries(plan?.values || {}).map(([label, value]) => [label, userName(value)]);
    const asked = about.fields.map((field) => [field.label, answerText(field)]);
    return {
      ...personValues(),
      'Start date': day,
      'Last day': day,
      'Started by': about.startedBy,
      ...Object.fromEntries(saved),
      ...Object.fromEntries(asked),
    };
  }

  // --- a step as a sentence, the server has the same ones in PersonSteps.Sentence ---
  const names = (text) => lines(text).map(shown).join(', ');

  const SENTENCES = {
    create: ({ name, logon, ou, template }) => [
      `Create ${name} (${logon})`,
      ou && ` in ${shown(ou)}`,
      template && `, copying ${template}`,
    ].filter(Boolean).join(''),
    groups: ({ groups }) => `Add to ${names(groups) || 'groups'}`,
    ungroup: ({ keep }) => (keep ? `Remove from groups, keeping ${names(keep)}` : 'Remove from every group except the primary group'),
    manager: ({ manager }) => (manager ? `Set the manager to ${shown(manager)}` : 'Clear the manager'),
    reports: ({ to }) => (to ? `Clear the manager and move direct reports to ${shown(to)}` : 'Clear the manager'),
    props: (values) => {
      const set = P.PROPERTIES.filter(([key]) => values[key]).map(([key, label]) => `${label.toLowerCase()} to ${values[key]}`);
      return `Set ${set.join(', ') || 'properties'}`;
    },
    move: ({ ou }) => (ou ? `Move to ${shown(ou)}` : 'Move to the OU selected when it runs'),
    password: ({ change }) => `Reset the password to a random value${change === 'no' ? '' : ', changed at next sign-in'}`,
    expire: ({ date }) => `Set the account to expire on ${date}`,
    note: ({ text }) => (text ? `Add the note “${text}”` : 'Add the note entered when it runs'),
    home: ({ path, drive }) => `Create the home folder ${path}${drive ? ` as ${drive}` : ''}`,
    archive: ({ to }) => `Move the home folder to ${to || 'the share entered when it runs'}`,
    delete: () => 'Delete the account. It can be restored from the Recycle Bin.',
    email: ({ to, about, subject }) => `Email ${shown(to) || 'the manager'} ${about === 'done' ? 'what was done' : `“${subject}”`}`,
  };

  function sentence(step, known) {
    const write = SENTENCES[step.kind];
    if (!write) {
      return R.personJobs.labelOf(step.kind);
    }
    const values = Object.entries(step.values).map(([key, text]) => [key, fill(text, known)]);
    return write(Object.fromEntries(values));
  }

  // --- is there anything for a step to do ---
  const useful = (note = '') => ({ note, isUseful: true });
  const useless = (note) => ({ note, isUseful: false });

  // these don't need to know who
  const CHECKS = {
    props: ({ values }, known) => {
      const isEmpty = P.PROPERTIES.every(([key]) => !fill(values[key], known));
      return isEmpty && useless('Nothing is filled in.');
    },
    manager: ({ values }, known) => values.manager && !fill(values.manager, known) && useless('Nobody is selected.'),
    email: () => !P.run.about.mail && useless('No email notification is set up in Settings.'),
    create: () => {
      const { joins } = P.run.about;
      return joins?.length && useful(`Also added to ${listed(joins)}, as set in Settings.`);
    },
  };

  const allOf = (key) => P.run.about.people.flatMap((person) => person[key] || []);
  // what it says for one person, and for several
  const nothingFor = (one, several) => useless(onlyPerson() ? `${onlyPerson().name} ${one}` : several);
  const noHome = () => nothingFor('has no home folder.', 'None of them has a home folder.');

  const PEOPLE_CHECKS = {
    signout: () => {
      const computers = [...new Set(allOf('signedIn'))];
      return useful(computers.length ? `Signed in now to ${listed(computers)}.` : '');
    },
    hide: () => (P.run.about.exchange ? useful() : useless('This domain has no Exchange attributes.')),
    reports: () => {
      const reports = allOf('reports').map((report) => report.name);
      if (reports.length) {
        const to = onlyPerson() ? onlyPerson().name : 'them';
        return useful(`${listed(reports)} ${reports.length === 1 ? 'reports' : 'report'} to ${to}.`);
      }
      return P.run.about.people.some((person) => person.manager)
        ? useful()
        : nothingFor('has no manager and no direct reports.', 'None of them has a manager or direct reports.');
    },
    ungroup: () => (allOf('groups').length
      ? useful()
      : nothingFor('is only in the primary group.', 'They are only in the primary group.')),
    computers: () => {
      const computers = allOf('computers').map((computer) => computer.name);
      return computers.length ? useful(`${listed(computers)}.`) : useless('No computer has them as Managed by.');
    },
    archive: () => (allOf('home').length ? useful(`${listed(allOf('home'))}.`) : noHome()),
    // an earlier job may have moved it already
    purge: () => (allOf('home').length || P.run.plan ? useful() : noHome()),
    email: ({ values }, known) => (fill(values.to, known)
      ? useful()
      : nothingFor('has no manager.', 'There is nobody to email.')),
  };

  function check(step, known) {
    const answer = CHECKS[step.kind]?.(step, known);
    if (answer) {
      return answer;
    }
    const checkPeople = P.run.about.people.length && PEOPLE_CHECKS[step.kind];
    return checkPeople ? checkPeople(step, known) : useful();
  }

  // --- what is set on a step ---
  function usualOu() {
    const usual = P.runLists.places.find((place) => /disabled|former|leaver/i.test(place.name));
    return P.run.about.moveTo || usual?.dn || '';
  }

  function valueOf(step, address) {
    if (P.run.set.has(address)) {
      return P.run.set.get(address);
    }
    const value = step.values[VALUE_KEYS[step.kind]] || '';
    if (step.kind === 'move') {
      return value || usualOu();
    }
    return step.kind === 'archive' ? value || P.run.about.archiveTo || '' : value;
  }

  function isTicked(step, address, known) {
    if (step.kind === 'create') {
      return true;
    }
    if (P.run.off.has(address)) {
      return !P.run.off.get(address);
    }
    return P.run.plan ? !step.off : check(step, known).isUseful;
  }

  // every step that can still run: { step, stage, index, address, isOn }
  function openSteps(known) {
    return P.run.stages.flatMap((stage, stageIndex) => (isLocked(stage) ? [] : stage.steps.map((step, index) => {
      const address = `${stageIndex}.${index}`;
      return { step, stage: stageIndex, index, address, isOn: isTicked(step, address, known) };
    })));
  }

  // --- drawing a step ---
  function choices(list, value) {
    const picked = list.find(([known]) => sameText(known, value));
    return options(list, picked ? picked[0] : value);
  }

  const ouChoices = () => P.runLists.places.map((place) => [place.dn, place.path || place.name]);

  function reportsControl(step, row) {
    const { people } = P.run.about;
    if (people.length && !people.some((person) => person.reports.length)) {
      return { name: 'Clear the manager' };
    }

    // the job's own answer goes first, when it means someone here
    const { to = '' } = step.values;
    const own = to.startsWith('{') && fill(to, row.known);
    const users = P.runLists.users
      .filter((user) => user.enabled && !P.run.users.some((username) => sameText(username, user.username)))
      .map((user) => [user.dn, user.name || user.username]);
    const list = [
      ...(own ? [[to, own.charAt(0).toUpperCase() + own.slice(1)]] : []),
      ['', 'Nobody'],
      ...users,
    ];
    return {
      name: 'Clear the manager and move direct reports to',
      right: `
        <select ${row.attributes} aria-label="Direct reports move to">
          ${choices(list, findUser(row.value)?.dn || row.value)}
        </select>`,
    };
  }

  function noteControl(step, { address, value, known, attributes }) {
    const text = P.run.set.has(address) ? value : fill(value, known);
    return {
      name: 'Add a note',
      right: `<input ${attributes} value="${esc(text)}" maxlength="512" placeholder="Note" autocomplete="off" aria-label="Note">`,
    };
  }

  function moveControl(step, { address, value, known, attributes, isOff }) {
    const list = [
      ['', 'Select an OU'],
      ...(value.startsWith('{') ? [[value, fill(value, known)]] : []),
      ...ouChoices(),
    ];
    return {
      name: 'Move to',
      right: P.ouPicker({
        id: `prun-ou-${address.replace('.', '-')}`,
        lead: 'Select the OU to move the user to.',
        attributes: `${attributes} aria-label="Move to"`,
        choices: choices(list, value),
        isOff,
      }),
    };
  }

  function archiveControl(step, { value, attributes }) {
    return {
      name: 'Move the home folder to',
      right: `
        <input ${attributes} value="${esc(value)}" maxlength="200" placeholder="\\\\FS01\\Archive$"
          autocomplete="off" spellcheck="false" aria-label="Archive share">`,
    };
  }

  function groupsNow() {
    const groups = new Map(allOf('groups').map((group) => [group.dn.toLowerCase(), group]));
    return [...groups.values()].sort((a, b) => a.name.localeCompare(b.name));
  }

  function ungroupControl(step, { address, value, known, isOff }) {
    const groups = groupsNow();
    if (!groups.length) {
      return { name: sentence(step, known) };
    }
    const kept = lines(value);
    const boxes = groups.map((group) => {
      const isKept = kept.some((dn) => sameText(dn, group.dn));
      return `
        <label>
          <input type="checkbox" data-prun-keep="${address}" value="${esc(group.dn)}"${isKept ? '' : ' checked'}${isOff ? ' disabled' : ''}>
          <span>${esc(group.name)}</span>
        </label>`;
    });
    return { name: 'Remove from groups', under: `<div class="prun-groups">${boxes.join('')}</div>` };
  }

  const CONTROLS = {
    create: (step, { known }) => ({ name: fill(step.values.name, known) ? sentence(step, known) : 'Create the user' }),
    manager: (step, { known, isOn }) => ({ name: !isOn && step.values.manager ? 'Set the manager' : sentence(step, known) }),
    reports: reportsControl,
    note: noteControl,
    move: moveControl,
    archive: archiveControl,
    ungroup: ungroupControl,
  };

  function stepRow(step, address, known) {
    const isOn = isTicked(step, address, known);
    // its job failed at a later step, this one is done
    const hasRun = DONE.includes(step.state);
    const isOff = !isOn || hasRun;
    const row = {
      address,
      known,
      isOn,
      isOff,
      value: valueOf(step, address),
      attributes: `data-prun-set="${address}"${isOff ? ' disabled' : ''}`,
    };

    const control = CONTROLS[step.kind] || (() => ({ name: sentence(step, known) }));
    const { name, right = '', under = '' } = control(step, row);
    const { note } = check(step, known);
    const isFixed = step.kind === 'create' || hasRun;
    return `
      <li class="prun-step${isOn ? '' : ' off'}">
        <label>
          <input type="checkbox" data-prun-on="${address}"${isOn ? ' checked' : ''}${isFixed ? ' disabled' : ''}>
          <span>
            <b>${esc(name)}</b>
            ${note ? `<small>${esc(note)}</small>` : ''}
          </span>
        </label>
        ${right}
        ${under}
      </li>`;
  }

  // --- drawing a job with its day ---
  function stageTime(stage) {
    if (isLocked(stage)) {
      return P.RUN_STATES[stage.state][0];
    }
    if (!stage.days && runsNow()) {
      return 'Now';
    }
    const date = startDate();
    return date ? days.dayAndTime(days.plusDays(date, stage.days)) : '';
  }

  // never before the job above it
  function dayPicker(stage, index) {
    const least = P.run.stages[index - 1].days;
    const list = [...new Set([...P.DAYS, stage.days])]
      .filter((day) => day >= least)
      .sort((a, b) => a - b)
      .map((day) => [day, P.dayWords(day, P.run.kind)]);
    return `<select data-prun-days="${index}" aria-label="Day">${options(list, stage.days)}</select>`;
  }

  function stageBlock(stage, index, known) {
    const locked = isLocked(stage);
    const steps = stage.steps.map((step, number) => stepRow(step, `${index}.${number}`, known));
    return `
      <section class="prun-stage">
        <header>
          <span>
            <b>${esc(stage.name)}</b>
            <small>${esc(stageTime(stage))}</small>
          </span>
          ${index && !locked ? dayPicker(stage, index) : ''}
        </header>
        ${locked ? '' : `<ul>${steps.join('')}</ul>`}
      </section>`;
  }

  P.runSteps = {
    onlyPerson,
    hasSeveral,
    createsUser,
    hasStarted,
    runsNow,
    startDate,
    userName,
    knownValues,
    openSteps,
    valueOf,
    canSet: (step) => step.kind in VALUE_KEYS,
    savedValue: (step) => step.values[VALUE_KEYS[step.kind]] || '',
    choices,
    ouChoices,
    stageBlock,
  };
})();
