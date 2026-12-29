// A job's own page: the steps on it, what each is called, how long it may take, and the list that adds them
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { esc, svg, count, options, lowerFirst } = R;

  const GROUPS = ['Scripts', 'Network', 'Devices'];
  const ACTIONS = ['updates', 'restart', 'shutdown', 'gpupdate', 'message', 'wake', 'bitlocker', 'power', 'apps'];
  // these are in a job once, adding one again takes it out
  const ONLY_ONCE = ['script', 'scan', 'reimage'];

  const PICKS = {
    restart: { label: 'Restart', choices: [['pending', 'Only if a restart is pending'], ['always', 'Always']] },
    power: { label: 'Power plan', choices: [['balanced', 'Balanced, never sleep on power'], ['high', 'High performance']] },
    apps: {
      label: 'Apps',
      choices: [['consumer', 'Games and consumer apps'], ['all', 'Everything but the Store and system apps']],
    },
  };

  J.catalog = null;
  J.places = R.places(() => J.catalog);

  const findIn = (list) => (id) => J.catalog[list].find((one) => one.id === id);
  const findScript = findIn('scripts');
  const findPackage = findIn('apps');
  const findGroup = findIn('swgroups');
  const findSetup = findIn('setups');

  // --- in words ---
  function stepName(step) {
    switch (step.kind) {
      case 'script': {
        const script = findScript(step.pick);
        return script ? R.scriptOpts.title(script, step.set) : '(deleted script)';
      }
      case 'install':
        return `Install ${findPackage(step.pick)?.name || '(deleted app)'}`;
      case 'swgroup':
        return `Install ${findGroup(step.pick)?.name || '(deleted software group)'}`;
      case 'restart':
        return step.pick === 'always' ? 'Restart' : 'Restart if a restart is pending';
      case 'scan':
        return `Scan ${R.netjob.label(step.scan?.targets || [])}`;
      case 'reimage':
        return `Reimage with ${findSetup(step.pick)?.name || '(deleted setup)'}`;
      default:
        return J.KINDS[step.kind].name;
    }
  }

  // in minutes, null when it runs until it's done
  function limitOf(step) {
    switch (step.kind) {
      case 'script':
        return R.scriptOpts.minutes(findScript(step.pick), step.set);
      case 'install':
        return findPackage(step.pick)?.minutes ?? null;
      case 'swgroup': {
        const minutes = findGroup(step.pick)?.apps.map((id) => findPackage(id)?.minutes || 0);
        return minutes ? minutes.reduce((sum, one) => sum + one, 0) : null;
      }
      case 'scan':
        return null;
      case 'wake':
        return 0;
      default:
        return J.catalog.limits[step.kind] ?? null;
    }
  }

  // --- a new step ---
  function firstPick(kind) {
    return {
      install: J.catalog.apps[0]?.id,
      swgroup: J.catalog.swgroups[0]?.id,
      reimage: J.catalog.setups.find((setup) => setup.image)?.id,
      restart: 'pending',
      message: '',
    }[kind] ?? null;
  }

  function firstSettings({ kind, pick }) {
    if (kind === 'script') {
      return R.scriptOpts.start(findScript(pick));
    }
    // files are kept until someone says to erase them
    return kind === 'reimage' ? { signedin: ['warn'], files: [''] } : null;
  }

  function newStep({ kind, pick }) {
    return {
      kind,
      pick: pick ?? firstPick(kind),
      scan: kind === 'scan' ? R.netjob.blank() : null,
      set: firstSettings({ kind, pick }),
    };
  }

  // --- the list of steps to add ---
  function offerFor(kind, step = { kind, pick: null }) {
    const { group, icon, name, about } = J.KINDS[kind];
    return { group, icon, name, about, step };
  }

  // only what their roles let them do
  function allOffers() {
    const { scripts, scan, actions, apps, swgroups, setups } = J.catalog;
    return [
      ...scripts.map((script) => ({
        ...offerFor('script', { kind: 'script', pick: script.id }),
        name: script.name,
        about: script.about || 'A script from the library, on each computer.',
      })),
      ...(scan ? [offerFor('scan')] : []),
      ...(actions ? ACTIONS.map((kind) => offerFor(kind)) : []),
      ...(apps.length ? [offerFor('install')] : []),
      ...(swgroups.length ? [offerFor('swgroup')] : []),
      ...(setups.length ? [offerFor('reimage')] : []),
    ];
  }

  function isSame(one, other) {
    if (one.kind !== other.kind) {
      return false;
    }
    return one.kind !== 'script' || one.pick === other.pick;
  }

  // a line in any of the Add lists, with a check when it's on the page
  function offerLine({ attribute, icon, name, about, isAdded }) {
    return `
      <button type="button" class="jb-ci${isAdded ? ' in' : ''}" ${attribute}>
        ${svg(icon)}
        <span>
          <b>${esc(name)}</b>
          <small>${esc(about)}</small>
        </span>
        ${isAdded ? svg('check', 'jb-cck') : '<i></i>'}
      </button>`;
  }

  const offerHeading = (name, number) => `<p class="jb-cg">${name}<small>${number}</small></p>`;
  const noOffers = (text) => `<p class="jb-cnone">${esc(text)}</p>`;

  function stepOffers(text) {
    const typed = text.trim().toLowerCase();
    const all = allOffers();
    const found = all.filter(({ name, about, group }) => `${name} ${about} ${group}`.toLowerCase().includes(typed));
    if (!found.length) {
      return noOffers(all.length
        ? 'Nothing matches. Try a script’s name, “restart” or “scan”.'
        : 'Your roles do not allow any step a job can do.');
    }

    return GROUPS.map((group) => {
      const offers = found.filter((offer) => offer.group === group);
      const lines = offers.map((offer) => offerLine({
        ...offer,
        attribute: `data-jb-add="${esc(JSON.stringify(offer.step))}"`,
        isAdded: J.page.job.steps.some((step) => isSame(step, offer.step)),
      }));
      return lines.length ? offerHeading(group, lines.length) + lines.join('') : '';
    }).join('');
  }

  // --- a step on the page ---
  function dropdown(field, choices, selected, label) {
    return `<select data-jb-f="${field}" aria-label="${label}">${options(choices, selected)}</select>`;
  }

  // one with no image has no Windows to install
  function setupDropdown(field, selected) {
    const choices = J.catalog.setups.map(({ id, name, image }) => `
      <option value="${esc(id)}"${id === selected ? ' selected' : ''}${image ? '' : ' disabled'}>
        ${esc(image ? name : `${name} (no image)`)}
      </option>`);
    return `<select data-jb-f="${field}" aria-label="Setup">${choices.join('')}</select>`;
  }

  function scanButton(step, index) {
    const targets = step.scan?.targets || [];
    const text = targets.length
      ? `${R.netjob.label(targets)} · ${count(targets.length, 'range')}`
      : 'No ranges yet';
    return `
      <button type="button" class="jb-scanpick" data-jb-scan="${index}">
        <span class="ell">${esc(text)}</span>
        <b>Choose ranges</b>
      </button>`;
  }

  // what a step works with, at the right of its name
  function stepControl(step, index) {
    const field = `pick.${index}`;
    const fromCatalog = (list, label) => {
      const choices = J.catalog[list].map(({ id, name }) => [id, name]);
      return dropdown(field, choices, step.pick, label);
    };

    switch (step.kind) {
      case 'script':
        return fromCatalog('scripts', 'Script');
      case 'install':
        return fromCatalog('apps', 'App');
      case 'swgroup':
        return fromCatalog('swgroups', 'Software group');
      case 'reimage':
        return setupDropdown(field, step.pick);
      case 'scan':
        return scanButton(step, index);
      case 'message':
        return `<input data-jb-f="${field}" value="${esc(step.pick || '')}" maxlength="250" placeholder="What everyone signed in sees" aria-label="Message">`;
      case 'bitlocker':
        return '<span class="muted ell">Recovery key kept in Active Directory</span>';
      default:
        break;
    }

    const pick = PICKS[step.kind];
    return pick
      ? dropdown(field, pick.choices, step.pick || pick.choices[0][0], pick.label)
      : `<span class="muted ell">${esc(J.KINDS[step.kind].about)}</span>`;
  }

  function stepRow(step, index, steps) {
    const { icon, name, body } = J.page.form.row(step, index);
    const settings = step.kind === 'script' ? J.page.scriptOptions.html(String(index)) : '';
    const move = (direction, label, isOff) => `
      <button type="button" data-jb-${direction}="${index}" aria-label="${label}" data-tip="${label}"${isOff ? ' disabled' : ''}>
        ${svg(`arrow-${direction}`)}
      </button>`;

    return `
      <li class="jb-step">
        <span class="jb-n">${index + 1}</span>
        <span class="jb-sic">${svg(icon)}</span>
        ${body}
        <span class="jb-mv">
          ${move('up', 'Move up', index === 0)}
          ${move('down', 'Move down', index === steps.length - 1)}
        </span>
        <button type="button" class="icon" data-jb-remove="${index}" aria-label="Remove ${esc(name)}" data-tip="Remove">
          ${svg('x')}
        </button>
        ${settings}
      </li>`;
  }

  function jobRow(step, index) {
    const { icon, name } = J.KINDS[step.kind];
    return {
      icon,
      name: `step ${index + 1}`,
      body: `
        <div class="jb-sb">
          <b>${esc(name)}</b>
          ${stepControl(step, index)}
        </div>`,
    };
  }

  Object.assign(J, {
    findScript,
    findPackage,
    findGroup,
    findSetup,
    stepName,
    limitOf,
    newStep,
    stepOffers,
    offerLine,
    offerHeading,
    noOffers,
    dropdown,
    setupDropdown,
    stepRow,
    jobRow,
    isSameStep: isSame,
    onlyOnce: (step) => ONLY_ONCE.includes(step.kind),
    joinNames: (steps, joint) => steps
      .map((step, index) => (index ? lowerFirst(stepName(step)) : stepName(step)))
      .join(joint),
  });
})();
