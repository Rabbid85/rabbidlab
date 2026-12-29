// The page of a job for a person: what each step is set to, what the job asks for, and what is still missing
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { esc, svg, options } = R;
  const { isDn, token, lines, nameOfDn, shown, chip } = P;

  // One user, One address or A set date in a list
  const OTHER = '1';
  const DRIVES = ['', 'H:', 'U:', 'Z:', 'P:'];

  // the page that is open, and what its lists offer
  P.page = null;
  P.lists = { places: [], groups: [], users: [] };

  const job = () => P.page.job;
  const createsUser = () => job().steps[0]?.kind === 'create';
  const labels = () => job().fields.map((field) => field.label.trim()).filter(Boolean);
  const labelOf = (step) => R.personJobs.labelOf(step.kind);

  function groupName(dn) {
    const group = P.lists.groups.find((known) => R.sameText(known.dn, dn));
    return group ? group.name : nameOfDn(dn);
  }

  function userName(id) {
    const user = P.lists.users.find((known) => R.sameText(known.username, id) || R.sameText(known.dn, id));
    return user ? user.name || user.username : shown(id);
  }

  // --- what the lists offer ---
  function askedFor(kind) {
    return job().fields
      .filter((field) => field.kind === kind && field.label.trim())
      .map((field) => [token(field.label.trim()), `${field.label.trim()}, asked for`]);
  }

  function ouChoices(value, first) {
    const { places } = P.lists;
    const isGone = isDn(value) && !places.some((place) => place.dn === value);
    return [
      first,
      ...askedFor('ou'),
      ...places.map((place) => [place.dn, place.path || place.name]),
      ...(isGone ? [[value, nameOfDn(value)]] : []),
    ];
  }

  function userChoices({ nobody = '', other = 'One user…' }) {
    const asksForManager = labels().some((label) => R.sameText(label, 'Manager'));
    return [
      nobody && ['', nobody],
      !asksForManager && !createsUser() && ['{Manager}', 'Their manager'],
      ...askedFor('user'),
      [OTHER, other],
    ].filter(Boolean);
  }

  const dateChoices = () => [
    [token('Last day'), 'The last day'],
    [token('Start date'), 'The start date'],
    ...askedFor('date'),
    [OTHER, 'A set date…'],
  ];

  const TO_NOBODY = { nobody: 'Nobody' };
  const TO_ADDRESS = { other: 'One address…' };

  // --- the boxes a step is set with ---
  function select(attributes, choices, value, label) {
    return `<select ${attributes} aria-label="${esc(label)}">${options(choices, value)}</select>`;
  }

  // picked by hand, so it isn't in the list
  const isOther = (step, key, choices) => step.isOther || !choices.some(([value]) => value === (step.values[key] || ''));

  function choicePicker(step, index, key, choices, label) {
    const value = isOther(step, key, choices) ? OTHER : step.values[key] || '';
    return select(`data-pj-who="${index}.${key}"`, choices, value, label);
  }

  function ouPicker(step, index, first, lead) {
    const value = step.values.ou || '';
    return P.ouPicker({
      id: `pj-ou-${index}`,
      lead,
      attributes: `data-pj-v="${index}.ou" aria-label="OU"`,
      choices: options(ouChoices(value, first), value),
    });
  }

  function textBox({ step, index, key, label, example, isWide = false }) {
    return `
      <label class="so-o${isWide ? ' wide' : ''}">
        <span>${esc(label)}</span>
        <input data-pj-v="${index}.${key}" value="${esc(step.values[key] || '')}" placeholder="${esc(example)}"
          maxlength="400" autocomplete="off" spellcheck="false">
      </label>`;
  }

  const findBox = (index, key, text) => R.findadd.box(`data-pj-find="${index}.${key}"`, text);
  const removable = (index, key, value, name) => chip(name, `data-pj-off="${esc(`${index}.${key}.${value}`)}"`);

  function chipsRow(label, chips) {
    return `
      <div class="so-o wide">
        <span>${esc(label)}</span>
        <div class="pj-chips">${chips}</div>
      </div>`;
  }

  function userBox(step, index, key, label) {
    const value = step.values[key] || '';
    const isPicked = value && !value.startsWith('{');
    return chipsRow(label, isPicked ? removable(index, key, value, userName(value)) : findBox(index, key, 'Find a user by name'));
  }

  function groupBox(step, index, key, label, text) {
    const groups = lines(step.values[key]).map((dn) => removable(index, key, dn, groupName(dn)));
    return chipsRow(label, groups.join('') + findBox(index, key, text));
  }

  // each goes in where the cursor is
  function fieldButtons(index) {
    const day = createsUser() ? 'Start date' : 'Last day';
    const names = new Set([...labels(), 'Name', 'Logon name', 'Manager', day, 'Started by']);
    const buttons = [...names].map((name) => `
      <button type="button" class="pj-tok" data-pj-ins="${index}.${esc(name)}">${esc(name)}</button>`);
    return `
      <p class="so-o wide pj-ins">
        <span>Insert a field</span>
        <span>${buttons.join('')}</span>
      </p>`;
  }

  // --- each kind of step: one choice beside its name, anything more goes under it ---
  const EMPTY = '<i></i>';
  const note = (text) => ({ right: `<span class="muted ell">${esc(text)}</span>` });

  function createSettings(step, index) {
    return {
      right: ouPicker(step, index, ['', 'Where new users go'], 'Select the OU for the new user.'),
      under: [
        textBox({ step, index, key: 'name', label: 'Name', example: '{First name} {Last name}' }),
        textBox({ step, index, key: 'logon', label: 'Logon name', example: '{First name}.{Last name}' }),
        fieldButtons(index),
        userBox(step, index, 'template', 'Copy groups, title and department from (optional)'),
      ].join(''),
    };
  }

  function passwordSettings(step, index) {
    const choices = [['', 'Changed at next sign-in'], ['no', 'Not changed at next sign-in']];
    return { right: select(`data-pj-v="${index}.change"`, choices, step.values.change || '', 'Next sign-in') };
  }

  function expireSettings(step, index) {
    const choices = dateChoices();
    const { date = '' } = step.values;
    const box = `
      <label class="so-o">
        <span>Date</span>
        <input type="date" data-pj-v="${index}.date" value="${esc(date.startsWith('{') ? '' : date)}">
      </label>`;
    return {
      right: choicePicker(step, index, 'date', choices, 'Date'),
      under: isOther(step, 'date', choices) ? box : '',
    };
  }

  function propertySettings(step, index) {
    const boxes = P.PROPERTIES.map(([key, label]) => textBox({ step, index, key, label, example: 'Not changed' }));
    return { right: EMPTY, under: boxes.join('') + fieldButtons(index) };
  }

  function userSettings(step, index, key, label) {
    const choices = userChoices(TO_NOBODY);
    return {
      right: choicePicker(step, index, key, choices, label),
      under: isOther(step, key, choices) ? userBox(step, index, key, label) : '',
    };
  }

  function homeSettings(step, index) {
    const drives = DRIVES.map((drive) => [drive, drive || 'None']);
    return {
      right: EMPTY,
      under: `
        ${textBox({ step, index, key: 'path', label: 'Folder', example: '\\\\FS01\\Home$\\{Logon name}' })}
        <label class="so-o">
          <span>Drive</span>
          ${select(`data-pj-v="${index}.drive"`, drives, step.values.drive || '', 'Drive')}
        </label>
        ${fieldButtons(index)}`,
    };
  }

  function archiveSettings(step, index) {
    return {
      right: `
        <input data-pj-v="${index}.to" value="${esc(step.values.to || '')}" placeholder="\\\\FS01\\Archive$"
          maxlength="200" autocomplete="off" spellcheck="false" aria-label="Archive share">`,
    };
  }

  function messageBoxes(step, index) {
    return `
      ${textBox({ step, index, key: 'subject', label: 'Subject', example: 'Sign-in details for {Name}', isWide: true })}
      <label class="so-o wide">
        <span>Message</span>
        <textarea data-pj-v="${index}.text" rows="3" maxlength="4000">${esc(step.values.text || '')}</textarea>
      </label>
      ${fieldButtons(index)}`;
  }

  function emailSettings(step, index) {
    const choices = userChoices(TO_ADDRESS);
    const about = step.values.about || '';
    const address = isOther(step, 'to', choices)
      ? textBox({ step, index, key: 'to', label: 'Email address or logon name', example: 'it@contoso.com' })
      : EMPTY;
    return {
      right: select(`data-pj-v="${index}.about"`, [['', 'A message'], ['done', 'What the job did']], about, 'What to send'),
      under: `
        <div class="so-o">
          <span>To</span>
          ${choicePicker(step, index, 'to', choices, 'To')}
        </div>
        ${address}
        ${about === 'done' ? '' : messageBoxes(step, index)}`,
    };
  }

  const SETTINGS = {
    create: createSettings,
    password: passwordSettings,
    expire: expireSettings,
    props: propertySettings,
    manager: (step, index) => userSettings(step, index, 'manager', 'Manager'),
    reports: (step, index) => userSettings(step, index, 'to', 'Direct reports move to'),
    note: (step, index) => ({
      right: EMPTY,
      under: textBox({ step, index, key: 'text', label: 'Note', example: 'Entered when it runs', isWide: true }) + fieldButtons(index),
    }),
    move: (step, index) => ({
      right: ouPicker(step, index, ['', 'Select when it runs'], 'Select the OU to move the user to.'),
    }),
    groups: (step, index) => ({
      right: EMPTY,
      under: groupBox(step, index, 'groups', 'Groups', 'Find a group by name'),
    }),
    ungroup: (step, index) => ({
      ...note(step.values.keep ? 'Every group but the ones kept' : 'Every group except the primary group'),
      under: groupBox(step, index, 'keep', 'Groups kept', 'Find a group to keep'),
    }),
    home: homeSettings,
    archive: archiveSettings,
    email: emailSettings,
    delete: () => note('It can be restored from the Recycle Bin'),
    purge: () => note('Only one moved by an earlier job'),
    computers: () => note('The ones that have them as Managed by'),
    hide: () => note('Needs Exchange attributes'),
  };

  // --- the rows ---
  function moveButton(direction, address, canMove) {
    const isOff = canMove ? '' : ' disabled';
    return `
      <button type="button" data-pj-mv="${address}" aria-label="Move ${direction}" data-tip="Move ${direction}"${isOff}>
        ${svg(`arrow-${direction}`)}
      </button>`;
  }

  function stepRow(step, index, steps) {
    const { right, under = '' } = SETTINGS[step.kind] ? SETTINGS[step.kind](step, index) : { right: EMPTY };
    const label = esc(labelOf(step));
    // creating the user always stays first
    const canSwap = (other) => !!other && step.kind !== 'create' && other.kind !== 'create';
    return `
      <li class="jb-step">
        <span class="jb-n">${index + 1}</span>
        <span class="jb-sic">${svg(P.ICONS[step.kind] || 'history')}</span>
        <div class="jb-sb">
          <b>${label}</b>
          ${right}
        </div>
        <span class="jb-mv">
          ${moveButton('up', `${index}.-1`, canSwap(steps[index - 1]))}
          ${moveButton('down', `${index}.1`, canSwap(steps[index + 1]))}
        </span>
        <button type="button" class="icon" data-pj-x="${index}" aria-label="Remove ${label}" data-tip="Remove">${svg('x')}</button>
        ${under ? `<div class="so-opts">${under}</div>` : ''}
      </li>`;
  }

  function fieldRow(field, index) {
    const choices = field.kind !== 'choice' ? '' : `
      <input class="pj-choices" data-pj-choices="${index}" value="${esc((field.choices || []).join(', '))}"
        placeholder="Choices, separated by commas" autocomplete="off" aria-label="Choices">`;
    return `
      <li class="pj-ask">
        <input data-pj-label="${index}" value="${esc(field.label)}" maxlength="40" placeholder="Field name"
          autocomplete="off" spellcheck="false" aria-label="Field name">
        ${select(`data-pj-kind="${index}"`, Object.entries(P.FIELDS), field.kind, 'Type')}
        <label class="pj-req">
          <input type="checkbox" data-pj-req="${index}"${field.required ? ' checked' : ''}>Required
        </label>
        <button type="button" class="icon" data-pj-unask="${index}" data-tip="Remove"
          aria-label="Remove ${esc(field.label || 'the field')}">
          ${svg('x')}
        </button>
        ${choices}
      </li>`;
  }

  function stepOffer({ key, label }) {
    const isAdded = job().steps.some((step) => step.kind === key);
    const isOff = isAdded && key === 'create';
    return `
      <button type="button" class="jb-ci${isAdded ? ' in' : ''}" data-pj-add="${key}"${isOff ? ' disabled' : ''}>
        ${svg(P.ICONS[key] || 'history')}
        <span><b>${esc(label)}</b></span>
        ${isAdded ? svg('check', 'jb-cck') : EMPTY}
      </button>`;
  }

  function stepOffers(typed) {
    const text = typed.trim();
    const matches = ({ label, group }) => `${label} ${group}`.toLowerCase().includes(text.toLowerCase());
    const kinds = R.personJobs.kinds().filter(matches);
    if (!kinds.length) {
      return `<p class="jb-cnone">No step matches “${esc(text)}”.</p>`;
    }
    const groups = [...new Set(kinds.map((kind) => kind.group))];
    return groups.map((group) => `
      <p class="jb-cg">${esc(group)}</p>
      ${kinds.filter((kind) => kind.group === group).map(stepOffer).join('')}`).join('');
  }

  // --- what is still missing ---
  const MISSING = {
    create: ({ values }) => (!values.name || !values.logon) && 'Create user needs a name and a logon name.',
    expire: ({ values }) => !values.date && 'Set the date the account expires.',
    home: ({ values }) => !values.path && 'Enter the home folder.',
    groups: ({ values }) => !values.groups && 'Add groups to the Add to groups step.',
    email: ({ values }) => (!values.to && 'Select who gets the email.')
      || (values.about !== 'done' && !values.subject && 'Enter the subject of the email.'),
    archive: ({ values }) => values.to && !values.to.startsWith('\\\\') && 'Enter the archive share, such as \\\\FS01\\Archive$.',
    manager: (step) => step.isOther && !step.values.manager && `Select the user for ${labelOf(step)}.`,
    reports: (step) => step.isOther && !step.values.to && `Select the user for ${labelOf(step)}.`,
  };

  function missingField(fields) {
    const names = fields.map((field) => field.label.trim().toLowerCase());
    if (names.includes('')) {
      return 'Name every field.';
    }
    if (new Set(names).size < names.length) {
      return 'Give each field its own name.';
    }
    const empty = fields.find((field) => field.kind === 'choice' && !field.choices?.length);
    return empty ? `Add choices for ${empty.label.trim()}.` : '';
  }

  function unknownField(steps) {
    const known = [...labels(), ...R.personJobs.knownFields()];
    const texts = steps.flatMap((step) => Object.values(step.values));
    const used = texts.flatMap((text) => [...text.matchAll(/\{([^{}]{1,64})\}/g)].map((match) => match[1]));
    const unknown = used.find((name) => !known.some((label) => R.sameText(label, name)));
    return unknown ? `{${unknown}} is not a field of this job.` : '';
  }

  function missingText() {
    const { fields, steps } = job();
    const stepProblem = () => steps.map((step) => MISSING[step.kind]?.(step)).find(Boolean);
    return missingField(fields) || stepProblem() || unknownField(steps);
  }

  // --- what a step starts with ---
  function firstUser(choices) {
    const [value] = choices[0];
    return value === OTHER ? '' : value;
  }

  const START_VALUES = {
    create: () => ({ name: '{First name} {Last name}', logon: '{First name}.{Last name}' }),
    expire: () => ({ date: '{Last day}' }),
    home: () => ({ path: '' }),
    reports: () => ({ to: firstUser(userChoices({})) }),
    email: () => ({ to: firstUser(userChoices({})) }),
  };

  function newStep(kind) {
    return { kind, values: START_VALUES[kind]?.() || {} };
  }

  Object.assign(P, {
    OTHER,
    createsUser,
    select,
    stepRow,
    fieldRow,
    stepOffers,
    missingText,
    newStep,
  });
})();
