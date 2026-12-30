// Settings, Company templates: the list, and a template in the side panel
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const { $, esc, send, panel, toast, when, section, qa, nameCell, muted, toMs } = R;

  const templates = () => T.data()?.templates || [];
  const encoded = (template) => encodeURIComponent(template.id);

  // --- the list ---
  const grid = R.grid({
    el: $('ct-table'),
    key: 'company-templates',
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('ctTick'),
    cols: [
      {
        key: 'name',
        label: 'Name',
        w: 220,
        fixed: true,
        get: (template) => template.name,
        cell: (template) => nameCell('save', template.name),
      },
      {
        key: 'about',
        label: 'Description',
        w: 380,
        on: true,
        nofilter: true,
        get: (template) => template.about || '',
        cell: (template) => R.ell(template.about || ''),
      },
      {
        key: 'changed',
        label: 'Changed',
        w: 150,
        on: true,
        nofilter: true,
        get: (template) => toMs(template.changed),
        text: (template) => template.changed,
        cell: (template) => muted(when(template.changed)),
      },
      { key: 'by', label: 'By', w: 130, on: true, get: (template) => R.personName(template.by) },
    ],
    row: (template) => ` data-row="${esc(template.id)}" tabindex="0"`,
    empty: () => (templates().length ? 'No matching templates.' : 'No templates yet. Select New template to make one.'),
    loading: () => !T.data(),
    redraw: drawList,
  });

  const filter = R.filter.bar({
    el: $('ct-fbar'),
    store: 'rabbidlab.templates',
    key: 'templates',
    grid: () => grid,
    noun: 'templates',
    rows: templates,
    redraw: drawList,
  });

  const list = R.tickedList({
    table: $('ct-table'),
    attr: 'ctTick',
    grid: () => grid,
    rows: templates,
    changed: () => R.grid.actions($('ct-act'), list.rows().length, 'Select templates first'),
    open: (id) => {
      if (panel.shows('templates', id)) {
        panel.close();
      } else {
        openTemplate(T.find(id));
      }
    },
  });

  function drawList() {
    if (!T.data() || $('ct-list').hidden) {
      return;
    }
    filter.draw();
    grid.tools($('ct-tools'), $('ct-rows'));
    grid.draw(templates().filter(filter.test()));
    list.draw();
  }

  // --- the side panel ---
  function thingsHtml(template) {
    const keys = T.withNeeds(template.picks);
    const things = T.data().things.filter((thing) => keys.has(thing.key));
    const sections = Object.entries(T.KINDS).map(([kind, { many }]) => {
      const names = things.filter((thing) => thing.kind === kind).map((thing) => thing.name);
      return names.length ? section(many, T.listHtml(names)) : '';
    });
    return sections.join('') + section('Filled in at each company', T.questionsHtml(keys));
  }

  function openTemplate(template) {
    const changed = R.facts([
      ['When', esc(when(template.changed))],
      template.by && ['By', esc(R.personName(template.by))],
    ]);
    panel.body.innerHTML = `
      ${R.head('save', template.name, 'Company template')}
      <div class="dw-bar">
        ${R.editButton('data-ct-do="edit"')}
        ${qa('data-ct-do="export"', 'download', 'Export')}
        ${qa('data-ct-do="copy"', 'copy', 'Duplicate')}
        ${qa('data-ct-do="delete"', 'trash', 'Delete')}
      </div>
      ${template.about ? section('Description', `<p class="dw-how">${esc(template.about)}</p>`) : ''}
      ${thingsHtml(template)}
      ${section('Changed', changed)}`;
    panel.open('templates', template.id);
  }

  function closePanel() {
    if (panel.is('templates')) {
      panel.close();
    }
  }

  // --- what you can do with them ---
  async function duplicate(ticked) {
    let copy = null;
    const { done, problem } = await R.sendEach(ticked, async (template) => {
      copy = await send(T.urlOf(template, '/copy'));
    });
    list.clear();
    await T.load().catch(() => {});
    drawList();

    if (problem) {
      toast('Could not duplicate the template.', problem, { tone: 'warn' });
      return;
    }
    toast(ticked.length === 1 ? `${ticked[0].name} was duplicated.` : `${done} templates were duplicated.`);
    const made = ticked.length === 1 && T.find(copy.id);
    if (made) {
      openTemplate(made);
    }
  }

  function deleteTemplates(ticked) {
    const isOne = ticked.length === 1;
    const lead = isOne
      ? 'The template is deleted. The jobs, scripts and software in it stay here, and so do the files you exported.'
      : 'The templates are deleted. The jobs, scripts and software in them stay here, and so do the files you exported.';
    R.deleteRows({
      rows: ticked,
      noun: 'template',
      lead,
      sendOne: (template) => send(T.urlOf(template, '/delete')),
      after: async () => {
        list.clear();
        closePanel();
        await T.load().catch(() => {});
        drawList();
      },
    });
  }

  const ACTIONS = {
    edit: ([template]) => T.go(`/${encoded(template)}`),
    export: ([template]) => T.go(`/${encoded(template)}/export`),
    copy: duplicate,
    clear: () => list.clear(),
    delete: deleteTemplates,
  };

  $('ct-act').addEventListener('click', () => {
    const ticked = list.rows();
    const isOne = ticked.length === 1;
    R.actions.open($('ct-act'), {
      items: [
        { act: 'edit', label: 'Edit', disabled: !isOne },
        { act: 'export', label: 'Export', disabled: !isOne },
        { act: 'copy', label: 'Duplicate' },
        { act: 'clear', label: 'Clear selection' },
        '-',
        { act: 'delete', label: 'Delete…', hint: String(ticked.length), danger: true },
      ],
      note: isOne ? '' : 'Edit or export one template at a time.',
      pick: (action) => ACTIONS[action](ticked),
    });
  });

  panel.el.addEventListener('click', ({ target }) => {
    const action = target.closest('[data-ct-do]')?.dataset.ctDo;
    const template = action && panel.is('templates') && T.find(panel.key);
    if (template) {
      ACTIONS[action]([template]);
    }
  });

  $('ct-new').addEventListener('click', () => T.go('/new'));
  $('ct-import').addEventListener('click', () => T.go('/import'));

  T.drawList = drawList;
  T.closePanel = closePanel;

  // after somebody else changed something
  T.drawPanelAgain = () => {
    const template = panel.is('templates') && T.find(panel.key);
    if (template) {
      openTemplate(template);
    }
  };
})();
