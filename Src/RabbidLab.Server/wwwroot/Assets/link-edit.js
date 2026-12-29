// The Edit link window: the icon, the plain fields, and the lists for group, people, figures and alerts
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, has } = R;
  const L = R.links;
  const F = L.form;

  const dialog = $('ledit-dialog');
  const fields = $('le-grid');
  const NO_ALERT = 'none';
  // alert type ids can't start with a space
  const NEW_TYPE = ' new';

  let link = null;
  let group = '';
  // null while the group is a list, or the name typed for a new one
  let newGroup = null;
  // { on, type }, or null if they can't change alerts
  let alert = null;
  // the alert is read again first, saving the old one could undo someone's change
  let alertRead = '';
  // figures on every big link, kept when they press Save
  let figures = [];
  // which one's list is open, or 'add'
  let openFigure = null;

  const isOpen = () => dialog.open && link !== null;

  // only when it changed, or an open list loses its button
  const drawn = new Map();
  function putHtml(element, html) {
    if (drawn.get(element) === html) {
      return false;
    }
    drawn.set(element, html);
    element.innerHTML = html;
    return true;
  }

  // --- the heading ---
  const STATE_WORDS = {
    none: () => 'Not checked',
    wait: () => 'Checking…',
    up: () => `Up, answered in ${L.states[link.id].ms} ms`,
    down: () => L.addressLine(link),
    late: () => L.addressLine(link),
  };

  L.drawEditState = () => {
    if (!isOpen()) {
      return;
    }
    const words = STATE_WORDS[L.status(link)]();
    if ($('le-state').textContent !== words) {
      $('le-state').textContent = words;
    }
    $('le-state').classList.toggle('bad', L.isDown(link));
  };

  function drawHeading() {
    const typed = $('le-name').value.trim();
    const url = $('le-url').value.trim();
    const name = typed || (url ? L.typedHost(url) : '') || 'Name';
    const face = F.iconKind() === 'none' ? '<span class="lic none"></span>' : L.face({ name, icon: F.icon }, 'lic');
    $('le-title').textContent = `Edit ${typed || 'link'}`;
    if (putHtml($('le-face'), `${face}<i>${svg('edit')}</i>`)) {
      R.paint($('le-face'));
    }
  }

  // --- the figures on big links ---
  function figureButton(key, index) {
    const { text, label, tone } = L.figure(key, link, key === 'who' ? whoWords() : undefined);
    return `
      <button type="button" class="lfig${tone ? ` ${tone}` : ''}" data-le-fig="${index}"
        aria-haspopup="listbox" aria-expanded="false" data-tip="Change or remove">
        <b>${esc(text)}</b>
        <small>${label}</small>
      </button>`;
  }

  function drawFigures() {
    const canAdd = figures.length < L.MOST_FIGURES;
    const addButton = canAdd ? `
      <button type="button" class="lfig ladd" data-le-fig="add" aria-haspopup="listbox" aria-expanded="false">
        ${svg('plus')}
        <small>Add a figure</small>
      </button>` : '';
    putHtml($('le-figs'), `
      <span class="lfigs" data-n="${figures.length + (canAdd ? 1 : 0)}">
        ${figures.map(figureButton).join('')}
        ${addButton}
      </span>`);
  }

  function figureChoices() {
    const isAdding = openFigure === 'add';
    const choices = L.FIGURES.map(([key, label]) => {
      const isUsed = isAdding && figures.includes(key);
      return {
        key,
        label,
        on: !isAdding && key === figures[openFigure],
        off: isUsed,
        tip: isUsed ? 'Already on the card' : '',
      };
    });
    return isAdding ? choices : [...choices, { key: 'remove', label: 'Remove' }];
  }

  function pickFigure(key) {
    const next = [...figures];
    const there = next.indexOf(key);
    if (key === 'remove') {
      next.splice(openFigure, 1);
    } else if (openFigure === 'add') {
      next.push(key);
    } else {
      // one that's already there swaps places
      if (there >= 0) {
        next[there] = next[openFigure];
      }
      next[openFigure] = key;
    }
    figures = next;
    draw();
  }

  // --- the group ---
  function groupHtml() {
    if (newGroup === null) {
      return `
        <span id="le-group-l">Group</span>
        <button type="button" class="le-pick" data-le="group" aria-labelledby="le-group-l le-group-v"
          aria-haspopup="listbox" aria-expanded="false">
          <b id="le-group-v"></b>
          ${svg('chevron-down')}
        </button>`;
    }
    return `
      <label for="le-group-new">New group</label>
      <div class="le-with">
        <input id="le-group-new" maxlength="40" placeholder="Group name" autocomplete="off">
        <button type="button" class="le-ib" data-le-back aria-label="Choose a group instead" data-tip="Choose a group instead">
          ${svg('x')}
        </button>
      </div>`;
  }

  function showGroupBox(isNew) {
    newGroup = isNew ? '' : null;
    $('le-group-at').innerHTML = groupHtml();
    draw();
    $('le-group-at').querySelector(isNew ? 'input' : 'button').focus();
  }

  function groupChoices() {
    const makeNew = has('links.edit') ? [{ key: L.NEW_GROUP, add: 'New group…' }] : [];
    const groups = L.groups.map((name) => ({ key: name, label: name, on: name === group }));
    return [...makeNew, { key: '', label: L.NO_GROUP, on: !group }, ...groups];
  }

  function pickGroup(name) {
    if (name === L.NEW_GROUP) {
      showGroupBox(true);
      return;
    }
    group = name;
    draw();
  }

  // --- who sees it ---
  const whoWords = () => ({ me: 'Only you', all: 'Everyone', roles: L.roleNames([...F.roles]) }[F.who]);

  function whoChoices() {
    const choice = (who, key, label) => ({ key, label, off: !F.canShowTo(who), tip: F.whyNot(who) });
    const roles = L.roles.map(({ id, name }) => ({
      ...choice('roles', `role:${id}`, name),
      tick: true,
      on: F.who === 'roles' && F.roles.has(id),
    }));
    return [
      { ...choice('all', 'all', 'Everyone'), on: F.who === 'all' },
      { ...choice('me', 'me', 'Only you'), on: F.who === 'me' },
      ...(roles.length ? [{ head: 'People with a role' }] : []),
      ...roles,
    ];
  }

  function pickRole(id) {
    const roles = new Set(F.who === 'roles' ? F.roles : []);
    if (!roles.delete(id)) {
      roles.add(id);
    }
    // the last one stays, Everyone or Only you turns it off
    if (roles.size) {
      F.who = 'roles';
      F.roles = roles;
    }
  }

  function pickWho(key) {
    if (key.startsWith('role:')) {
      pickRole(key.slice('role:'.length));
    } else {
      F.who = key;
    }
    draw();
  }

  // --- alerts ---
  // what's being typed in for a new alert type
  let newType = null;

  const typeName = (id) => R.watchLink.types().find((type) => type.id === id)?.name || '';
  const isWeb = () => R.watchLink.web($('le-url').value.trim());
  const canAlert = () => F.who !== 'me' && isWeb();
  const pickedType = () => (canAlert() && alert.on ? typeName(alert.type) : '');

  function alertHint() {
    if (F.who === 'me') {
      return 'A link only you see cannot have alerts, because alerts are shared.';
    }
    if (!isWeb()) {
      return 'Only web addresses (http:// or https://) can be checked.';
    }
    if (alertRead === 'no') {
      return 'The sensors could not be read. The alerts stay as they are.';
    }
    if (newType) {
      return 'Checked every minute, with the new alert type.';
    }
    return pickedType()
      ? `Checked every minute. ${R.watchLink.words(alert.type)}`
      : 'Nobody is told when it goes down. Links still shows whether it is up.';
  }

  function drawAlert() {
    $('le-said').hidden = !alert;
    if (!alert) {
      return;
    }
    if (alertRead === 'yes' && !isWeb()) {
      alert.on = false;
    }
    if (newType && !canAlert()) {
      closeNewType();
    }

    const type = pickedType();
    const words = type ? `On, ${type}` : 'Off';
    putChoice('type', newType ? 'New alert type' : words, !canAlert() || alertRead !== 'yes');
    $('le-said').textContent = alertHint();
  }

  function alertChoices() {
    const makeNew = has('sensors.alerts') ? [{ key: NEW_TYPE, add: 'New alert type…' }] : [];
    const isOff = !newType && !pickedType();
    const types = R.watchLink.types().map(({ id, name }) => ({
      key: id,
      label: `On, ${name}`,
      on: !newType && alert.on && alert.type === id,
    }));
    return [...makeNew, { key: NO_ALERT, label: 'Off', on: isOff }, ...types];
  }

  function pickAlert(id) {
    if (id === NEW_TYPE) {
      openNewType();
      return;
    }
    alert.on = id !== NO_ALERT;
    if (alert.on) {
      alert.type = id;
    }
    closeNewType();
    draw();
  }

  // --- a new alert type, beside the link ---
  const side = $('le-side');

  function listHtml(key, label, choices) {
    return `
      <label class="le-f">
        <span>${label}</span>
        <select data-make="${key}">${R.options(choices, Number(newType[key]))}</select>
      </label>`;
  }

  function newTypeHtml() {
    return `
      ${R.backLink('the link', 'data-le-unmake')}
      <h3>New alert type</h3>
      <label class="le-f">
        <span>Name</span>
        <input id="le-make-name" data-make="name" maxlength="40" placeholder="Such as Critical or Office hours"
          autocomplete="off" spellcheck="false" data-1p-ignore data-lpignore="true" data-bwignore>
      </label>
      ${listHtml('after', 'Alert after down for', R.builtInAlerts.DELAYS)}
      ${listHtml('again', 'Reminders', R.builtInAlerts.REMINDERS)}
      <div class="le-f">
        <span>Send to</span>
        <div class="np" id="le-make-to"></div>
      </div>
      ${listHtml('back', 'Recovery alert', [[1, 'Yes, when it is back up'], [0, 'No']])}
      <p class="le-said" id="le-make-said"></p>
      <p class="hint problem" id="le-make-problem" role="alert" hidden></p>`;
  }

  function drawNewTypeWords() {
    $('le-make-said').textContent = R.watchLink.says(newType);
  }

  function openNewType() {
    if (!newType) {
      const usual = R.watchLink.types().find(({ id }) => id === R.watchLink.start());
      newType = { name: '', after: 5, again: 0, back: true, to: [...(usual?.to || [])] };
      side.innerHTML = newTypeHtml();
      R.channels.picker($('le-make-to'), { picked: newType.to, changed: drawNewTypeWords });
      drawNewTypeWords();
      side.hidden = false;
      dialog.classList.add('le-making');
      draw();
    }
    $('le-make-name').focus();
  }

  function closeNewType() {
    newType = null;
    side.hidden = true;
    side.innerHTML = '';
    dialog.classList.remove('le-making');
  }

  function backToLink() {
    closeNewType();
    draw();
    fields.querySelector('[data-le="type"]').focus();
  }

  side.addEventListener('input', ({ target }) => {
    const key = target.dataset.make;
    if (key === 'name') {
      newType.name = target.value;
      say('le-make-problem', '');
    } else if (key) {
      newType[key] = key === 'back' ? target.value === '1' : Number(target.value);
    }
    drawNewTypeWords();
  });
  side.addEventListener('click', (e) => {
    if (e.target.closest('[data-le-unmake]')) {
      backToLink();
    }
  });

  // --- the window ---
  // the hint has the whole text when the box is too narrow for it
  function putChoice(key, words, isOff = false) {
    const button = fields.querySelector(`button[data-le="${key}"]`);
    if (button) {
      button.querySelector('b').textContent = words;
      button.disabled = isOff;
      button.dataset.tip = words;
    }
  }

  function draw() {
    drawHeading();
    putChoice('group', group || L.NO_GROUP);
    putChoice('who', whoWords());
    drawFigures();
    drawAlert();
  }

  const WINDOW = {
    url: 'le-url',
    name: 'le-name',
    about: 'le-about',
    file: 'le-icon-file',
    save: 'le-save',
    problem: 'le-problem',
    area: () => fields,
    draw,
    found: (isOk, text) => say('le-problem', isOk ? '' : text),
    group: () => newGroup ?? group,
  };

  async function readAlert(asked) {
    const read = await R.watchLink.read(asked);
    if (link !== asked || !dialog.open || !alert) {
      return;
    }
    alert = read || alert;
    alertRead = read ? 'yes' : 'no';
    draw();
  }

  L.edit = (picked) => {
    link = picked;
    F.begin(WINDOW, link);
    $('le-url').value = link.url;
    $('le-name').value = link.name;
    $('le-about').value = link.description || '';
    group = link.group || '';
    newGroup = null;
    alert = R.watchLink.known(link);
    alertRead = '';
    figures = [...L.figures];

    $('le-group-at').innerHTML = groupHtml();
    $('le-type-at').hidden = !alert;
    $('le-figs-at').hidden = L.view !== 'board' || L.sizeOf(link) !== 'b';
    $('le-delete').hidden = !(L.canChange(link) || link.owner);
    say('le-problem', '');
    draw();
    dialog.showModal();
    L.drawEditState();
    $('le-name').focus();
    readAlert(link);
  };

  // --- saving ---
  async function makeType() {
    say('le-make-problem', '');
    try {
      const type = await R.alertTypes.make(newType);
      Object.assign(alert, { on: true, type });
      return true;
    } catch (err) {
      say('le-make-problem', err.message);
      $('le-make-name').focus();
      return false;
    }
  }

  async function saveLink() {
    const hasNewType = newType !== null;
    if (hasNewType && !await makeType()) {
      return;
    }
    try {
      await F.save();
      L.keepFigures(figures);
      dialog.close();
      L.refresh();
    } catch (err) {
      say('le-problem', err.message);
      if (hasNewType) {
        // it's made by now, saving again would make a second one
        await R.watchLink.again().catch(() => {});
        closeNewType();
        draw();
      }
    }
  }

  async function save() {
    R.doing($('le-save'), 'Saving');
    await saveLink();
    R.doing($('le-save'));
  }

  function deleteWords({ owner, sensor }) {
    if (owner) {
      return 'Only you see this link, so nobody else loses it.';
    }
    return sensor ? 'The link and its sensor are deleted for all users.' : 'The link is deleted for all users.';
  }

  function askDelete() {
    const { id, name } = link;
    R.sure(`Delete ${name}?`, deleteWords(link), 'Delete', async () => {
      try {
        await R.send(`/api/links/${encodeURIComponent(id)}/delete`, {});
        dialog.close();
        L.refresh();
      } catch (err) {
        say('le-problem', err.message);
      }
    });
  }

  // --- clicks ---
  const iconChoices = () => [
    ['site', F.siteIcon ? 'Site icon' : 'Get the site icon'],
    ['letter', 'First letter'],
    ['upload', 'Upload an image'],
    ['none', 'No icon'],
  ].map(([key, label]) => ({ key, label, on: key === F.iconKind() }));

  const LISTS = {
    group: { items: groupChoices, pick: pickGroup },
    who: { items: whoChoices, pick: pickWho },
    type: { items: alertChoices, pick: pickAlert },
  };

  $('le-face').addEventListener('click', () => {
    R.picker.choose($('le-face'), { key: 'le-icon', items: iconChoices, pick: F.pickIcon });
  });
  fields.addEventListener('click', (e) => {
    const { le: list, leFig: figure, leBack } = e.target.closest('button')?.dataset || {};
    if (list) {
      R.picker.choose(e.target.closest('button'), { key: `le-${list}`, ...LISTS[list] });
    } else if (figure) {
      openFigure = figure === 'add' ? figure : Number(figure);
      R.picker.choose(e.target.closest('button'), { key: `le-fig-${figure}`, items: figureChoices, pick: pickFigure });
    } else if (leBack !== undefined) {
      showGroupBox(false);
    }
  });

  fields.addEventListener('input', ({ target }) => {
    if (target.id === 'le-group-new') {
      newGroup = target.value;
    } else if (target.id === 'le-url' || target.id === 'le-name') {
      draw();
    }
  });
  fields.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && e.target.id === 'le-group-new') {
      e.preventDefault();
      showGroupBox(false);
    }
  });

  $('le-url').addEventListener('change', () => {
    if (L.typedHost($('le-url').value) !== L.hostOf(link.url)) {
      // another computer now, so its IP is wrong
      F.ip = '';
      F.readSite(false);
    }
  });
  $('le-again').addEventListener('click', () => F.readSite(true));
  F.takeUploads($('le-icon-file'));

  $('le-save').addEventListener('click', save);
  $('le-delete').addEventListener('click', askDelete);
  $('le-cancel').addEventListener('click', () => dialog.close());
  dialog.addEventListener('cancel', (e) => {
    if (newType && e.target === dialog) {
      e.preventDefault();
      backToLink();
    }
  });
  dialog.addEventListener('close', () => {
    F.stopReading();
    R.picker.close();
    closeNewType();
  });
})();
