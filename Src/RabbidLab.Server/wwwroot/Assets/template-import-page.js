// Settings, Company templates, Import: which of its three pages shows. #settings/templates/import, /<file>, /<file>/settings
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const I = R.templateImport;
  const { $, get } = R;

  const page = $('ti-page');

  const isDone = () => !I.picks.size && I.file()?.rows.some((row) => row.state === 'done');
  const hasQuestions = () => I.questions().length > 0;

  function hidePage() {
    if (page.hidden) {
      return;
    }
    page.hidden = true;
    page.innerHTML = '';
    I.closePanel();
    // nobody needs the file any more once it's imported
    if (isDone()) {
      I.close();
    }
  }

  document.addEventListener('rabbidlab:show', async () => {
    if (!I.isOpen()) {
      hidePage();
      return;
    }

    const [, id, step] = T.route();
    page.hidden = false;
    window.scrollTo(0, 0);
    if (!id) {
      I.openChoose();
      return;
    }

    I.closePanel();
    if (!I.isFile(id)) {
      R.skeleton(page, 'rows', 6);
    }
    const isRead = await I.open(id);
    if (!isRead || !I.isOpen() || !I.isFile(id) || T.route()[1] !== id || T.route()[2] !== step) {
      return;
    }

    if (step === 'settings' && !I.file().running && hasQuestions()) {
      I.openAnswers();
    } else if (step) {
      T.go(`/import/${id}`);
    } else {
      I.openCompare();
      if (I.file().running) {
        I.follow(id);
      }
    }
  });

  function leave() {
    I.cancelUpload();
    I.closePanel();
    I.close();
    T.go();
  }

  page.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ti-leave], [data-ti-back], [data-ti-go], [data-ti-run]');
    if (!button) {
      return;
    }
    const { tiBack, tiGo, tiRun } = button.dataset;
    if (tiRun !== undefined) {
      I.run(button);
    } else if (tiGo !== undefined && hasQuestions()) {
      T.go(`/import/${I.file().id}/settings`);
    } else if (tiGo !== undefined) {
      I.run(button);
    } else if (tiBack !== undefined && T.route()[2]) {
      T.go(`/import/${I.file().id}`);
    } else {
      leave();
    }
  });

  // what's made or changed here in the meantime changes how it compares
  R.live({
    page: () => I.isOpen() && !!I.file() && !I.file().running && !T.route()[2],
    every: 20000,
    read: () => get(I.urlOf(I.file().id)),
    now: I.file,
    areas: () => [$('ti-table')],
    draw: (answer) => {
      if (I.isFile(answer.id)) {
        I.refresh(answer);
        I.drawRows();
      }
    },
  });
})();
