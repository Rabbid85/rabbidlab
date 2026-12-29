// A job's own page comes in four kinds: New job, Install software, Run scripts and Reimage computers
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { esc, svg, count, listed, formPart, software } = R;

  // room for a number after it
  const MAX_NAME = 74;

  const TOPIC_ICONS = {
    Services: 'gear',
    Printing: 'printer',
    'Disk and cleanup': 'disk',
    'Windows Update': 'updates',
    Repair: 'wrench',
    Network: 'globe',
    Security: 'shield',
    Users: 'users',
    Domain: 'org',
    Software: 'box',
    'Power and startup': 'power',
  };
  const OWN_SCRIPTS = 'Your scripts';

  const scriptIcon = (script) => TOPIC_ICONS[script?.topic] || 'code';

  // two jobs can't have the same name
  function freeName(name) {
    const base = name.slice(0, MAX_NAME);
    const taken = J.names();
    let free = base;
    for (let number = 2; base && taken.has(free.toLowerCase()); number += 1) {
      free = `${base} (${number})`;
    }
    return free;
  }

  // --- scripts ---
  function scriptsName(job) {
    const others = job.steps.length - 1;
    if (others < 0) {
      return '';
    }

    const full = others < 2 ? J.joinNames(job.steps, ' and ') : `${J.stepName(job.steps[0])} and ${others} more scripts`;
    const first = J.findScript(job.steps[0].pick)?.name;
    if (full.length <= MAX_NAME || !first) {
      return full;
    }
    return others ? `${first} and ${count(others, 'more script')}` : first;
  }

  function scriptRow(step, index) {
    const script = J.findScript(step.pick);
    return {
      icon: scriptIcon(script),
      name: script?.name || 'the script',
      body: `
        <div class="jb-sb one">
          <b data-jb-title="${index}">${esc(J.stepName(step))}</b>
          <small>${esc(script?.about || '')}</small>
        </div>`,
    };
  }

  function scriptOffer(script) {
    const isAdded = J.page.job.steps.some((step) => step.pick === script.id);
    return `
      <label class="sr-li">
        <input type="checkbox" data-jb-script="${esc(script.id)}"${isAdded ? ' checked' : ''}>
        <span>
          <b>${esc(script.name)}</b>
          ${script.about ? `<small>${esc(script.about)}</small>` : ''}
        </span>
      </label>`;
  }

  function scriptOffers(text) {
    const { scripts, topics } = J.catalog;
    const typed = text.trim().toLowerCase();
    const topicOf = (script) => (script.builtIn ? script.topic : OWN_SCRIPTS);
    const fits = (script) => `${script.name} ${script.about || ''} ${topicOf(script)}`.toLowerCase().includes(typed);
    const byTopic = Map.groupBy(scripts.filter(fits), topicOf);

    const html = [OWN_SCRIPTS, ...topics].filter((topic) => byTopic.has(topic)).map((topic) =>
      `<p class="jb-cg">${esc(topic)}</p>${byTopic.get(topic).map(scriptOffer).join('')}`);
    if (html.length) {
      return html.join('');
    }
    return J.noOffers(scripts.length
      ? `No scripts match “${text.trim()}”.`
      : 'Your roles do not run any script in the library.');
  }

  // --- reimage ---
  function reimageName(job) {
    const computers = J.places.on(job).map((computer) => computer.computer);
    if (!computers.length) {
      return '';
    }
    return `Reimage ${computers.length < 3 ? listed(computers) : count(computers.length, 'computer')}`;
  }

  function setupPicker(job) {
    const { setups } = J.catalog;
    if (!setups.some((setup) => setup.image)) {
      const why = setups.length
        ? 'No setup has an image. Select one on a setup’s page under Imaging first.'
        : 'Your roles do not run any setup, or there are none yet.';
      return `<p class="jb-none">${why}</p>`;
    }

    const { pick } = job.steps[0];
    const setup = J.findSetup(pick);
    const blocks = !setup?.image ? '' : `
      <div class="jb-next">
        <span>Windows</span>
        <b>${esc(setup.image.name)}</b>
        <span>Blocks</span>
        ${setup.blocks.map((block) => `<b>${esc(block)}</b>`).join('')}
      </div>`;
    return J.setupDropdown('pick.0', pick) + blocks;
  }

  // --- the parts between General and Schedule ---
  function stepsPart(number, form) {
    return formPart(
      number,
      form.steps.title,
      '<ol class="jb-steps" data-jb-slot="steps"></ol>',
      form.steps.about,
      '<div class="jb-addw" data-jb-slot="add"></div>');
  }

  function computersPart(number, form) {
    return formPart(
      number,
      'Computers',
      '<div data-jb-slot="where"></div>',
      form.computersAbout,
      '<div class="jb-addw" data-jb-slot="addpc"></div>');
  }

  const stepsThenComputers = (form) => stepsPart(2, form) + computersPart(3, form);

  // --- the buttons ---
  const saveButton = (label, isMain, run = '') =>
    `<button type="button"${isMain ? ' class="primary"' : ''} data-jb-save="${run}">${label}</button>`;

  function jobButtons({ job, flow }) {
    const save = flow ? saveButton('Save job', true) : saveButton('Save', false) + saveButton('Save and run', true, 'run');
    return {
      before: `
        <label class="jb-on">
          <input type="checkbox" data-jb-f="on"${job.on ? ' checked' : ''} aria-label="Turned on">Turned on
        </label>`,
      after: save,
    };
  }

  const oneButton = (label) => () => ({ before: '', after: saveButton(label, true) });

  J.forms = {
    job: {
      title: ({ job, was }) => (job.id ? `Edit ${was}` : 'New job'),
      backText: ({ flow }) => flow?.name || 'Jobs',
      buttons: jobButtons,
      namedAfter: 'the step names',
      autoName: (job) => J.joinNames(job.steps, ', then '),
      steps: {
        title: 'Steps',
        about: 'Steps run in order. What happens when one fails is under Settings.',
        add: 'Add a step',
        find: 'Find a step',
        empty: 'No steps yet. Add a step, at the top right: a script, a scan, updates or a restart.',
        noTimeline: 'Add a step to see a run.',
      },
      computersAbout: 'Steps that run on computers run as Local System. Computers added to a group later are included.',
      parts: stepsThenComputers,
      row: J.jobRow,
      offers: J.stepOffers,
      stepIcon: (step) => J.icon(step.kind),
      runsWhen: 'As soon as it is saved',
      failsLabel: 'If a step fails on a computer',
      showsNeed: true,
    },

    install: {
      title: () => 'Install software',
      backText: () => 'Software',
      buttons: oneButton('Install'),
      namedAfter: 'the software names',
      autoName: (job) => freeName(J.installName(job)),
      steps: {
        title: 'Software',
        about: 'Packages install in this order, one at a time. If one fails, the packages after it do not install.',
        add: 'Add software',
        find: 'Find a software group or package',
        empty: 'No software yet. Add software, at the top right: a software group or a package.',
        noTimeline: 'Add software to see a run.',
      },
      computersAbout: 'Packages install as Local System on each computer. Computers added to a group later are included.',
      parts: stepsThenComputers,
      row: J.softwareRow,
      offers: J.softwareOffers,
      timeline: (job) => J.packagesOf(job).map((item) => ({
        name: `Install ${item.name}`,
        limit: item.minutes ?? null,
        icon: software.icon(item.type),
        onComputer: true,
      })),
      timelineMax: 7,
      timelineMore: 'more package',
      runsWhen: 'As soon as you select Install',
      onlyOnce: true,
    },

    scripts: {
      title: () => 'Run scripts',
      backText: () => 'Scripts',
      buttons: oneButton('Run'),
      runLabel: 'Run',
      namedAfter: 'the script names',
      autoName: (job) => freeName(scriptsName(job)),
      steps: {
        title: 'Scripts',
        about: 'Scripts run in this order as Local System.',
        add: 'Add scripts',
        find: 'Find a script',
        empty: 'No scripts yet. Select Add scripts, at the top right.',
        noTimeline: 'Add a script to see a run.',
        menuClass: 'sr-menu',
      },
      computersAbout: 'Computers added to a group later are included.',
      parts: stepsThenComputers,
      row: scriptRow,
      offers: scriptOffers,
      stepIcon: (step) => scriptIcon(J.findScript(step.pick)),
      runsWhen: 'As soon as you select Run',
      failsLabel: 'If a script fails',
      showsNeed: true,
    },

    reimage: {
      title: () => 'Reimage computers',
      backText: () => 'Imaging',
      buttons: oneButton('Reimage'),
      runLabel: 'Reimage',
      namedAfter: 'the computers',
      autoName: (job) => freeName(reimageName(job)),
      computersAbout: 'Each keeps its name and its group in Devices. Servers are not offered.',
      parts: (form) => computersPart(2, form)
        + formPart(3, 'Setup', '<div data-jb-slot="setup"></div>', 'Windows goes on first, then the setup runs its steps.'),
      setupPicker,
      runsWhen: 'As soon as you select Reimage',
      onlyOnce: true,
      showsNeed: true,
    },
  };

  // --- Settings, a question and its answer on every row ---
  const questionRow = (label, control) => `<div class="jb-wr"><span>${label}</span>${control}</div>`;

  function reimageSettings({ set }) {
    const rows = [questionRow('User files', J.dropdown('files', J.CHOICES.files, set.files ? 'copy' : 'erase', 'User files'))];
    if (set.files) {
      const folder = `<input data-jb-f="share" value="${esc(set.files[0])}" maxlength="200" placeholder="\\\\FS01\\UserFiles" autocomplete="off" spellcheck="false" aria-label="Shared folder">`;
      rows.push(
        questionRow('Shared folder', folder),
        '<p class="jb-about jb-under">Each computer copies them with its own account, so give Domain Computers permission to change files there. AppData is not copied, and neither are files that are only in OneDrive.</p>');
    }
    rows.push(questionRow(
      'If someone is signed in',
      J.dropdown('signedin', J.CHOICES.signedin, set.signedin[0], 'Someone is signed in')));
    return rows.join('');
  }

  function settingsPart(job, form) {
    const reimage = J.reimageStep(job);
    const usesComputers = J.usesComputers(job);
    const row = (label, name, ariaLabel, value = job[name]) =>
      questionRow(label, J.dropdown(name, J.CHOICES[name], value, ariaLabel));

    const ifOff = usesComputers ? row('If a computer is off', 'offline', 'A computer is off') : '';
    if (form === J.forms.reimage) {
      return reimageSettings(reimage) + ifOff;
    }

    return [
      form === J.forms.install
        ? questionRow('If the software is already installed', '<p class="jb-fixed">Skip it. winget packages are updated.</p>')
        : '',
      reimage ? reimageSettings(reimage) : '',
      J.repeats(job.when) ? row('If it is still running when it is due again', 'busy', 'Still running') : '',
      reimage ? '' : row('If a run fails', 'retry', 'A run fails'),
      usesComputers && form.failsLabel ? row(form.failsLabel, 'fails', 'A step fails') : '',
      ifOff,
      row('When a run fails', 'alert', 'Alert', job.alert ? 'yes' : 'no'),
    ].join('');
  }

  // where it runs, a job that only scans has no computers to pick
  function wherePart({ job, hasCondition }) {
    if (!J.usesComputers(job)) {
      return `<p class="jb-fixed">${svg('server')}${esc(`${J.catalog.server}, this server`)}</p>`;
    }
    return `
      <ol class="jb-steps" data-jb-slot="computers"></ol>
      ${hasCondition ? J.places.condition(job) : ''}`;
  }

  Object.assign(J, { settingsPart, wherePart });
})();
