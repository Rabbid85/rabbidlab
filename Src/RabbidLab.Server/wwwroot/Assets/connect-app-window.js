// Connected apps: the window that connects an app, or changes its connection
(() => {
  const R = window.RabbidLab;
  const A = R.connectedApps;
  const { $, esc, send, toast } = R;

  const dialog = $('ap-connect');
  const body = $('ap-connect-body');

  // what's in the boxes, also the ones of a kind that isn't picked right now
  let draft = null;
  const kindOf = () => A.data().kinds.find((kind) => kind.kind === draft.kind);

  function fieldHtml(field) {
    let hint = field.hint;
    if (draft.id && field.secret) {
      hint = field.long ? 'Saved. Paste a new one to replace it.' : 'Saved. Enter a new one to replace it.';
    }
    const value = esc(draft.settings[field.key] || '');
    const shared = `data-ap-f="${esc(field.key)}" spellcheck="false" placeholder="${esc(hint)}"`;
    const input = field.long
      ? `<textarea ${shared} rows="4">${value}</textarea>`
      : `<input ${shared} type="${field.secret ? 'password' : 'text'}" value="${value}" autocomplete="off">`;
    return `
      <label class="ap-v">
        <span>${esc(field.label)}</span>
        ${input}
      </label>`;
  }

  function kindsHtml() {
    const cards = A.data().kinds.map((kind) => `
      <button type="button" class="dset-card" data-ap-kind="${esc(kind.kind)}" aria-pressed="${kind.kind === draft.kind}">
        <span><b>${esc(kind.name)}</b><span>${esc(kind.about)}</span></span>
      </button>`);
    return `<div class="ap-kinds">${cards.join('')}</div>`;
  }

  function settingsHtml(kind) {
    return `
      <label class="ap-v">
        <span>Name</span>
        <input data-ap-name value="${esc(draft.name)}" maxlength="60" placeholder="What people call the app" autocomplete="off">
      </label>
      ${kind.fields.map(fieldHtml).join('')}
      <div class="ap-when">
        <span>Match accounts by</span>
        ${A.choiceButtons('data-ap-m', 'Match accounts by', A.MATCH_WAYS, draft.match)}
      </div>`;
  }

  function draw() {
    const kind = kindOf();
    body.innerHTML = (draft.id ? '' : kindsHtml()) + (kind ? settingsHtml(kind) : '');
    $('ap-connect-go').disabled = !kind;
  }

  // drawing again empties the boxes
  function keepTyped() {
    const name = body.querySelector('[data-ap-name]');
    if (name) {
      draft.name = name.value;
    }
    for (const box of body.querySelectorAll('[data-ap-f]')) {
      draft.settings[box.dataset.apF] = box.value;
    }
  }

  A.openConnect = (app = null) => {
    draft = app
      ? { id: app.id, kind: app.kind, name: app.name, match: app.match, settings: { ...app.settings } }
      : { id: '', kind: '', name: '', match: 'email', settings: {} };
    $('ap-connect-title').textContent = app ? `Edit ${app.name}` : 'Connect an app';
    $('ap-connect-lead').textContent = app
      ? 'The app is read once with these settings before they are saved. Leave a secret empty to keep the one saved.'
      : `${R.app()} reads the accounts, groups and roles in the app and matches each account to an Active Directory user.`
        + ' Nothing changes in the app until you give access with a rule.';
    $('ap-connect-go').textContent = app ? 'Save' : 'Connect';
    R.say('ap-connect-problem', '');
    draw();
    dialog.showModal();
  };

  async function save() {
    keepTyped();
    const kind = kindOf();
    const secretField = kind.fields.find((field) => field.secret);
    const settings = kind.fields
      .filter((field) => !field.secret)
      .map((field) => [field.key, draft.settings[field.key] || '']);

    R.say('ap-connect-problem', '');
    R.busy(dialog, draft.id ? 'Saving' : `Connecting ${draft.name || kind.name}`, 'Reading accounts, groups and roles…');
    try {
      const { id } = await send('/api/apps', {
        id: draft.id || null,
        kind: draft.kind,
        name: draft.name,
        settings: Object.fromEntries(settings),
        secret: (secretField && draft.settings[secretField.key]) || null,
        match: draft.match,
      });
      dialog.close();
      await A.load();
      sayConnected(A.findApp(id), !draft.id);
    } catch (error) {
      if (!error.cancelled) {
        R.say('ap-connect-problem', error.message);
      }
    } finally {
      R.busy(dialog, '');
    }
  }

  function sayConnected(app, isNew) {
    const found = app ? `${app.name}: ${A.accountCount(app, app.accounts.length)} and ${A.groupCount(app, app.groups.length)} read.` : '';
    toast(isNew ? 'App connected.' : 'Connection saved.', found);
    if (app && isNew) {
      A.openApp(app, 'accounts');
    }
  }

  dialog.addEventListener('click', ({ target }) => {
    const kind = target.closest('[data-ap-kind]')?.dataset.apKind;
    const match = target.closest('[data-ap-m]')?.dataset.apM;
    if (kind || match) {
      keepTyped();
      draft.kind = kind || draft.kind;
      draft.match = match || draft.match;
      draw();
    }
  });
  $('ap-connect-cancel').addEventListener('click', () => dialog.close());
  $('ap-connect-go').addEventListener('click', save);
})();
