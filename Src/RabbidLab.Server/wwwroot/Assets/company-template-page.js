// Settings, Company templates: which of the list, the edit page and the export shows. the import has its own
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const { $, get, toast } = R;

  const page = $('ct-edit');

  function closePages() {
    T.closeEdit();
    T.closeExport();
    page.hidden = true;
    page.innerHTML = '';
  }

  function showList() {
    closePages();
    $('ct-list').hidden = false;
    T.drawList();
  }

  function showPage(id, action) {
    const isNew = id === 'new';
    const template = isNew ? null : T.find(decodeURIComponent(id));
    if (!template && !isNew) {
      toast('That template no longer exists.', '', { tone: 'warn' });
      T.go();
      return;
    }

    closePages();
    page.hidden = false;
    if (template && action === 'export') {
      T.openExport(template);
    } else {
      T.openEdit(template);
    }
    window.scrollTo(0, 0);
  }

  document.addEventListener('rabbidlab:show', async () => {
    if (!T.isOpen()) {
      if (!page.hidden) {
        showList();
      }
      T.closePanel();
      return;
    }

    const [id, action] = T.route();
    if (id) {
      closePages();
      T.closePanel();
      $('ct-list').hidden = true;
    } else {
      showList();
    }
    if (id === 'import') {
      return;
    }

    if (id) {
      page.hidden = false;
      R.skeleton(page, 'rows', 6);
    }
    try {
      await T.load();
    } catch (error) {
      if (id) {
        R.oops(error);
      } else {
        R.say('ct-problem', error.message);
      }
      return;
    }

    // they may have gone on while it was read
    if (!T.isOpen() || T.route()[0] !== id) {
      return;
    }
    if (id) {
      showPage(id, action);
    } else {
      T.drawList();
    }
  });

  page.addEventListener('click', ({ target }) => {
    if (target.closest('[data-ct-leave]')) {
      T.go();
    }
  });

  R.live({
    page: () => T.isOpen() && !T.isExporting() && T.route()[0] !== 'import',
    every: 15000,
    read: () => get('/api/templates'),
    now: T.data,
    areas: () => [T.isEditing() ? $('ct-things') : $('ct-table')],
    draw: (answer) => {
      T.take(answer);
      if (T.isEditing()) {
        T.drawThings();
      } else {
        T.drawList();
        T.drawPanelAgain();
      }
    },
  });
})();
