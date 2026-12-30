// the dashboards of Overview: which one is shown, new ones with a name, and in a preview the role's or the person's
(() => {
  const R = window.RabbidLab;
  const { $, get, send, toast } = R;

  const PATH = '/api/me/dashboard';

  const chooseButton = $('hm-which');
  const previewButton = $('hm-preview');
  const editButton = $('hm-edit');
  const copyButton = $('hm-copy');
  const nameForm = $('hm-name');
  const nameInput = $('hm-called');
  const openInput = $('hm-open');
  const deleteButton = $('hm-delete');
  const saveButton = $('hm-acts').querySelector('[data-bd-save]');

  const previewed = () => R.me()?.preview;
  const possessive = (name) => (name.endsWith('s') ? `${name}'` : `${name}'s`);

  function titleOf(dashboard) {
    if (dashboard.kind !== 'own') {
      return dashboard.name || 'New dashboard';
    }
    return previewed() ? `${possessive(previewed().name)} dashboard` : 'Your dashboard';
  }

  function whoseWords(dashboard) {
    if (dashboard.kind === 'role') {
      return 'For everyone with this role';
    }
    if (dashboard.kind === 'own' || (dashboard.edit && !dashboard.open)) {
      return previewed() ? 'Only for them' : 'Only for you';
    }
    return `By ${dashboard.edit && !previewed() ? 'you' : dashboard.by}, for everyone`;
  }

  // options: board(), onPage(), showNote(text)
  R.dashboards = (options) => {
    let dashboards = [];
    let shown = null; // { id, kind: own, role or named, name, edit, open, by, layout }
    let chosen = ''; // picked here, the server may not know yet
    let startedFrom = null; // where New dashboard started
    let answer = null; // the last one from the server
    let changes = 0; // an answer from before the latest one is old

    function draw() {
      const isEditing = options.board().isEditing();
      chooseButton.firstElementChild.textContent = titleOf(shown);
      chooseButton.hidden = isEditing;
      previewButton.hidden = isEditing || !(R.me().previews || previewed());
      editButton.hidden = isEditing || !shown.edit;
      copyButton.hidden = isEditing || (shown.edit && !previewed());
      copyButton.lastElementChild.textContent = previewed() ? 'Copy to your Overview' : 'Make a copy';
    }

    // gives back the layout to show, null is the one everyone starts with
    function take(next) {
      answer = next;
      dashboards = next.boards;
      const find = (id) => dashboards.find((dashboard) => dashboard.id === id);
      shown = find(chosen) || find(next.shown) || dashboards[0];
      draw();
      options.showNote(next.note);
      return shown.layout;
    }

    function remember(id) {
      chosen = id;
      // a preview leaves the other person on the one they chose
      if (!previewed()) {
        send(`${PATH}/shown`, { id }).catch(() => { /* chosen again next time */ });
      }
    }

    function choose(dashboard) {
      changes += 1;
      shown = dashboard;
      options.board().show(dashboard.layout);
      draw();
      remember(dashboard.id);
    }

    function startNew() {
      startedFrom = shown;
      shown = { id: 'new', kind: 'named', name: '', edit: true, open: false, layout: shown.layout };
      options.board().edit();
    }

    // --- editing ---
    function checkName() {
      saveButton.disabled = shown.kind === 'named' && !nameInput.value.trim();
    }

    function shelfTitle() {
      if (shown.kind === 'own' && !previewed()) {
        return 'Add to your dashboard';
      }
      if (shown.id === 'new') {
        return 'Add to this dashboard';
      }
      return shown.kind === 'role' ? `Add to the ${shown.name} dashboard` : `Add to ${titleOf(shown)}`;
    }

    function editing(isOn) {
      const hasName = isOn && shown.kind === 'named';
      nameForm.hidden = !hasName;
      nameForm.parentElement.querySelector('h1').hidden = hasName;
      deleteButton.hidden = !hasName || shown.id === 'new';
      $('hm-shelf').querySelector('h2').textContent = shelfTitle();

      if (hasName) {
        nameInput.value = shown.name;
        openInput.checked = !!shown.open;
        requestAnimationFrame(() => nameInput.focus());
      }
      if (isOn) {
        checkName();
      }
      draw();
    }

    function cancelled() {
      if (shown.id === 'new') {
        shown = startedFrom;
        draw();
      }
    }

    // --- saving ---
    async function putBack(id, layout) {
      try {
        await send(PATH, layout || {});
      } catch (error) {
        toast('The dashboard was not changed back.', error.message, { tone: 'warn' });
        return;
      }

      changes += 1;
      const dashboard = dashboards.find((other) => other.id === id);
      dashboard.layout = layout;
      if (shown === dashboard && !options.board().isEditing()) {
        options.board().show(layout);
      }
    }

    function tellSaved(dashboard, layoutBefore) {
      if (dashboard.kind === 'named') {
        toast(`${dashboard.name} was saved.`, dashboard.open ? 'Everyone can use it.' : '');
        return;
      }
      if (!previewed()) {
        toast('Dashboard saved.', 'Only yours changed.');
        return;
      }

      const undo = { action: { label: 'Undo', run: () => putBack(dashboard.id, layoutBefore) } };
      if (dashboard.kind === 'role') {
        toast(`The ${dashboard.name} dashboard was saved.`, 'People with this role see it, unless they arranged their own.', undo);
      } else {
        toast(`${titleOf(dashboard)} was saved.`, '', undo);
      }
    }

    async function save(layout) {
      const dashboard = shown;
      const layoutBefore = dashboard.layout;
      const isNew = dashboard.id === 'new';
      const named = dashboard.kind === 'named'
        ? { id: dashboard.id, name: nameInput.value.trim(), open: openInput.checked }
        : {};

      const { id } = await send(PATH, { ...layout, ...named });
      changes += 1;
      Object.assign(dashboard, named, { layout });
      if (isNew) {
        dashboard.id = id;
        dashboard.by = previewed()?.name || R.me().name;
        dashboards.push(dashboard);
        remember(id);
      }
      tellSaved(dashboard, layoutBefore);
    }

    async function copyToMine() {
      const putMineBack = (before) => send(`${PATH}/copy`, before)
        .catch((error) => toast('Your Overview was not changed back.', error.message, { tone: 'warn' }));

      R.doing(copyButton, 'Copying');
      try {
        const before = await send(`${PATH}/copy`, options.board().layout());
        toast('Copied to your Overview.', 'It is there when you stop the preview.', {
          action: { label: 'Undo', run: () => putMineBack(before) },
        });
      } catch (error) {
        toast('The dashboard was not copied.', error.message, { tone: 'warn' });
      } finally {
        R.doing(copyButton);
      }
    }

    async function deleteDashboard(dashboard) {
      try {
        await send(`${PATH}/${encodeURIComponent(dashboard.id)}/delete`);
      } catch (error) {
        toast('The dashboard was not deleted.', error.message, { tone: 'warn' });
        return;
      }
      dashboards = dashboards.filter((other) => other !== dashboard);
      options.board().cancel();
      choose(dashboards[0]);
      toast(`${dashboard.name} was deleted.`);
    }

    // --- the buttons ---
    chooseButton.addEventListener('click', () => {
      const isRole = shown.kind === 'role' && previewed()?.role;
      R.picker.find(chooseButton, {
        key: 'dashboards',
        what: 'dashboards',
        top: isRole ? [] : [{ key: '+', add: 'New dashboard…' }],
        items: dashboards.map((dashboard) => ({
          key: dashboard.id,
          name: titleOf(dashboard),
          sub: whoseWords(dashboard),
          on: dashboard === shown,
        })),
        pick(id) {
          if (id === '+') {
            startNew();
          } else if (id !== shown.id) {
            choose(dashboards.find((dashboard) => dashboard.id === id));
          }
        },
      });
    });

    previewButton.addEventListener('click', () => R.preview.choose(previewButton));
    nameInput.addEventListener('input', checkName);
    copyButton.addEventListener('click', () => {
      if (previewed()) {
        copyToMine();
      } else {
        startNew();
      }
    });
    deleteButton.addEventListener('click', () => {
      const dashboard = shown;
      const about = dashboard.open
        ? 'Everyone who uses it goes back to their own dashboard.'
        : 'You go back to your own dashboard.';
      R.sure(`Delete ${dashboard.name}?`, about, 'Delete', () => deleteDashboard(dashboard));
    });

    // changed by someone else, or in another browser
    R.live({
      page: () => options.onPage() && options.board().isBuilt() && !options.board().isEditing(),
      every: 30000,
      now: () => answer,
      async read() {
        const changesBefore = changes;
        const next = await get(PATH);
        return changes === changesBefore ? next : answer;
      },
      draw(next) {
        const layout = take(next);
        if (!options.board().isShowing(layout)) {
          options.board().show(layout);
        }
      },
    });

    return { take, editing, cancelled, save };
  };
})();
