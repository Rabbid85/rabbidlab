// Settings, Company templates, Import: what's different at every company, so the file can't have it
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const I = R.templateImport;
  const { $, esc, sameText } = R;

  const page = $('ti-page');
  // how each question is answered. the ones with needsDomain can't be without Active Directory
  const QUESTIONS = {
    newou: { kind: 'ou', needsDomain: true, lead: 'Select the OU for new users.' },
    leavers: { kind: 'ou', needsDomain: true, lead: 'Select the OU for offboarded users.' },
    moveou: { kind: 'ou', needsDomain: true, lead: 'Select the OU that jobs move users to.' },
    scope: { kind: 'ous', needsDomain: true, lead: 'Select an OU that the role works in.' },
    choices: { kind: 'ous and groups', needsDomain: true, lead: 'Select an OU to choose from in the job.' },
    member: { kind: 'groups', needsDomain: true },
    groups: { kind: 'groups', needsDomain: true },
    keep: { kind: 'groups', needsDomain: true },
    people: { kind: 'users', needsDomain: true, later: 'Where a job takes one person, it is the first.' },
    like: { kind: 'user', needsDomain: true },
    archive: { kind: 'text', needsDomain: true, example: '\\\\FS01\\Archive$' },
    home: { kind: 'text', example: '\\\\FS01\\Home$\\{Logon name}' },
    company: { kind: 'text', example: 'Company name' },
    ranges: { kind: 'ranges', example: '10.10.1.0/24, 10.10.2.0/24' },
    share: { kind: 'text', example: '\\\\FS01\\Software' },
    image: { kind: 'image', later: 'Select it later under Imaging.' },
    alerts: { kind: 'channels', later: 'Select them later under Alert rules.' },
  };

  let places = [];
  let groups = [];
  let users = [];

  // --- the answers ---
  function nameOf(value) {
    const group = groups.find(({ dn }) => sameText(dn, value));
    const place = places.find(({ dn }) => sameText(dn, value));
    const user = users.find(({ username }) => sameText(username, value));
    return group?.name || place?.path || user?.name || value;
  }

  const hasAnswer = (key, value) => I.answersTo(key).some((answer) => sameText(answer, value));

  function add(key, value) {
    if (!hasAnswer(key, value)) {
      I.setAnswer(key, [...I.answersTo(key), value]);
    }
  }

  // --- the controls ---
  function chipsHtml(key) {
    return I.answersTo(key)
      .map((value) => R.person.chip(nameOf(value), `data-ti-off="${key}" data-value="${esc(value)}"`))
      .join('');
  }

  function ouHtml({ key, label }, first, selected = '') {
    return R.person.ouPicker({
      id: `ti-ou-${key}`,
      lead: QUESTIONS[key].lead,
      attributes: `data-ti-ou="${key}" aria-label="${esc(label)}"`,
      choices: R.options([['', first], ...places.map((place) => [place.dn, place.path || place.name])], selected),
    });
  }

  const findHtml = (key, text) => R.findadd.box(`data-ti-find="${key}"`, text);
  const chipRow = (html) => `<div class="pj-chips">${html}</div>`;
  const noneYet = (text) => `<p class="jb-more">${text}</p>`;

  function ousHtml(question) {
    const chips = chipsHtml(question.key);
    return (chips ? chipRow(chips) : '') + ouHtml(question, 'Add an OU');
  }

  function imageHtml() {
    const { images } = I.file();
    if (!images.length) {
      return noneYet('There are no Windows images here yet.');
    }
    const choices = [['', 'Not set'], ...images.map(({ id, name }) => [id, name])];
    return `
      <select data-ti-image aria-label="Windows image to install">
        ${R.options(choices, I.answersTo('image')[0] || '')}
      </select>`;
  }

  function channelsHtml() {
    const { channels } = I.file();
    if (!channels.length) {
      return noneYet('There are no notifications here yet.');
    }
    const boxes = channels.map(({ id, name }) => `
      <label class="ti-tick">
        <input type="checkbox" data-ti-channel="${esc(id)}"${hasAnswer('alerts', id) ? ' checked' : ''}>
        <span>${esc(name)}</span>
      </label>`);
    return boxes.join('');
  }

  const textHtml = ({ key, label }) => `
    <input data-ti-text="${key}" value="${esc(I.answersTo(key).join(', '))}" placeholder="${esc(QUESTIONS[key].example)}"
      maxlength="400" autocomplete="off" spellcheck="false" aria-label="${esc(label)}">`;

  const CONTROLS = {
    ou: (question) => ouHtml(question, 'Not set', I.answersTo(question.key)[0]),
    ous: ousHtml,
    'ous and groups': (question) => ousHtml(question) + findHtml(question.key, 'Add a group by name'),
    groups: ({ key }) => chipRow(chipsHtml(key) + findHtml(key, 'Add a group by name')),
    users: ({ key }) => chipRow(chipsHtml(key) + findHtml(key, 'Add a user by name')),
    user: ({ key }) => chipRow(chipsHtml(key) || findHtml(key, 'Find a user by name')),
    image: imageHtml,
    channels: channelsHtml,
    text: textHtml,
    ranges: textHtml,
  };

  function controlHtml(question) {
    const { kind, needsDomain } = QUESTIONS[question.key];
    if (needsDomain && !I.file().ad) {
      return noneYet('Active Directory is not connected here.');
    }
    return CONTROLS[kind](question);
  }

  // --- the page ---
  function aboutText(question) {
    const namesOf = (keys) => R.listed(keys.map((key) => I.findRow(key).name));
    const { must } = question;
    const usedBy = `Used by ${namesOf(question.for)}.`;
    if (must.length) {
      return `${usedBy} Without it, ${namesOf(must)} ${must.length === 1 ? 'is' : 'are'} not imported.`;
    }
    const { later } = QUESTIONS[question.key];
    return later ? `${usedBy} ${later}` : usedBy;
  }

  const questionHtml = (question) => `
    <div class="ti-ask">
      <span>
        <b>${esc(question.label)}</b>
        <small>${esc(aboutText(question))}</small>
      </span>
      <div data-ti-ask="${question.key}">${controlHtml(question)}</div>
    </div>`;

  function draw() {
    const buttons = `
      <button type="button" data-ti-back>Back</button>
      <button type="button" class="primary" data-ti-run>Import</button>`;
    page.innerHTML = `
      ${T.headHtml({
        title: 'Settings for this company',
        backTo: `Import ${I.file().name}`,
        backAttribute: 'data-ti-back',
        buttons,
        problemId: 'ti-problem',
      })}
      <p class="ti-lead">
        These are different at every company, so the file does not have them.
        You can leave one empty and fill it in later, unless something needs it to be imported.
      </p>
      <section class="jb-part ti-asks">${I.questions().map(questionHtml).join('')}</section>`;
  }

  function drawAnswer(key) {
    const question = I.file().asks.find((one) => one.key === key);
    page.querySelector(`[data-ti-ask="${key}"]`).innerHTML = controlHtml(question);
  }

  async function readLists() {
    const read = (url) => R.keep(url, 60000).catch(() => null);
    const [allPlaces, allGroups, answer] = await Promise.all([read('/api/ad/places'), read('/api/ad/groups'), read('/api/ad/users')]);
    places = (allPlaces || []).filter((place) => !place.fixed);
    groups = allGroups || [];
    users = (answer?.users || []).filter((user) => !user.service);
  }

  const isShown = (id) => I.isOpen() && I.isFile(id) && T.route()[1] === id && T.route()[2] === 'settings';

  I.openAnswers = async () => {
    const { id, ad } = I.file();
    if (ad && I.questions().some(({ key }) => QUESTIONS[key].needsDomain)) {
      R.skeleton(page, 'rows', 4);
      await readLists();
    }
    if (isShown(id)) {
      draw();
    }
  };

  // --- filling it in ---
  page.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ti-off]');
    if (button) {
      const key = button.dataset.tiOff;
      I.setAnswer(key, I.answersTo(key).filter((value) => value !== button.dataset.value));
      drawAnswer(key);
    }
  });

  page.addEventListener('input', ({ target }) => {
    const key = target.dataset.tiText;
    if (key) {
      const parts = QUESTIONS[key].kind === 'ranges' ? target.value.split(/[,;\s]+/) : [target.value];
      I.setAnswer(key, parts.map((part) => part.trim()).filter(Boolean));
    }
  });

  page.addEventListener('change', ({ target }) => {
    const { value } = target;
    const key = target.dataset.tiOu;
    if (key && QUESTIONS[key].kind !== 'ou') {
      if (value) {
        add(key, value);
      }
      drawAnswer(key);
    } else if (key) {
      I.setAnswer(key, value ? [value] : []);
    } else if (target.matches('[data-ti-image]')) {
      I.setAnswer('image', value ? [value] : []);
    } else if (target.matches('[data-ti-channel]')) {
      I.setAnswer('alerts', [...page.querySelectorAll('[data-ti-channel]:checked')].map((box) => box.dataset.tiChannel));
    }
  });

  // --- finding a group or a user ---
  const findKey = () => document.activeElement?.dataset.tiFind || '';
  const findsUsers = () => ['users', 'user'].includes(QUESTIONS[findKey()]?.kind);

  function foundItems() {
    const key = findKey();
    const isAdded = (value) => (hasAnswer(key, value) ? 'Added' : '');
    if (findsUsers()) {
      return users.map(({ username, name }) => ({
        id: username,
        icon: 'user',
        name: name || username,
        sub: username,
        also: username,
        off: isAdded(username),
      }));
    }
    return groups.map(({ dn, name, description }) => ({ id: dn, icon: 'users', name, sub: description || '', off: isAdded(dn) }));
  }

  R.findadd.on(page, '[data-ti-find]', {
    items: foundItems,
    pick: ({ id }) => {
      const key = findKey();
      add(key, id);
      drawAnswer(key);
      // the box puts the cursor in the first one of the page, so after that
      setTimeout(() => page.querySelector(`[data-ti-find="${key}"]`)?.focus());
    },
    none: (text) => `No ${findsUsers() ? 'user' : 'group'} matches “${text}”.`,
  });
})();
