// Settings, Company templates: New template and Edit, a name and what goes in
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const { $, esc, svg, send, toast, when, formPart, nameCell, toMs } = R;

  const page = $('ct-edit');
  const KIND_ORDER = Object.keys(T.KINDS);

  // { id, oldName, name, about, picks, search }, null when it isn't open
  let draft = null;
  let keysInFile = new Set();
  let grid = null;

  // --- the list of things ---
  // whatever isn't ticked goes along for something that is
  function inFileText(thing) {
    if (draft.picks.has(thing.key)) {
      return 'Yes';
    }
    if (!keysInFile.has(thing.key)) {
      return 'No';
    }
    const user = T.data().things.find((other) => keysInFile.has(other.key) && other.uses.includes(thing.key));
    return `Yes, for ${user.name}`;
  }

  const contentsText = (thing) => thing.lines.join(', ');

  function emptyText() {
    return draft?.search
      ? `Nothing matches "${draft.search}".`
      : 'Nothing to put in a template yet. Make a job, a script or a software package first.';
  }

  // its table is drawn with the page, so every page makes a new one
  function makeGrid() {
    return R.grid({
      el: () => $('ct-things'),
      key: 'template-things',
      sort: { key: 'name', dir: 1 },
      group: { on: true, keys: ['kind'] },
      lead: R.grid.tickColumn('ctpTick', (thing) => thing.name, (thing) => thing.key),
      cols: [
        {
          key: 'name',
          label: 'Name',
          w: 270,
          fixed: true,
          get: (thing) => thing.name,
          cell: (thing) => nameCell(T.KINDS[thing.kind].icon, thing.name),
        },
        {
          key: 'kind',
          label: 'Type',
          w: 140,
          get: (thing) => T.KINDS[thing.kind].one,
          group: { rank: (thing) => KIND_ORDER.indexOf(thing.kind), head: ([first]) => R.ell(T.KINDS[first.kind].many) },
        },
        {
          key: 'in',
          label: 'In the file',
          w: 250,
          on: true,
          get: inFileText,
          cell: (thing) => R.ell(inFileText(thing), inFileText(thing) === 'No' ? 'muted' : ''),
        },
        { key: 'does', label: 'Contents', w: 320, nofilter: true, get: contentsText, cell: (thing) => R.ell(contentsText(thing), 'muted') },
        {
          key: 'changed',
          label: 'Changed',
          w: 150,
          nofilter: true,
          get: (thing) => toMs(thing.changed),
          cell: (thing) => R.muted(when(thing.changed)),
        },
      ],
      row: (thing) => ` data-ct-thing="${esc(thing.key)}"`,
      empty: emptyText,
      redraw: drawThings,
    });
  }

  function matches(thing) {
    const { one, many } = T.KINDS[thing.kind];
    const text = [thing.name, one, many, ...thing.lines].join(' ').toLowerCase();
    return text.includes(draft.search.toLowerCase());
  }

  // the list and the side, for what's ticked now
  function drawThings() {
    if (!draft) {
      return;
    }
    keysInFile = T.withNeeds(draft.picks);
    grid.tools($('ct-ptools'));
    grid.draw(T.data().things.filter(matches));
    R.grid.ticks($('ct-things'), 'ctpTick', draft.picks);
    $('ct-asks').innerHTML = T.questionsHtml(keysInFile);
    page.querySelector('[data-ct-save]').disabled = !draft.picks.size;
  }

  // --- the page ---
  function generalPart() {
    return formPart(1, 'General', `
      <div class="jb-name">
        <input data-ct-f="name" value="${esc(draft.name)}" maxlength="80" placeholder="Name" aria-label="Name"
          autocomplete="off" spellcheck="false">
        <textarea data-ct-f="about" rows="2" maxlength="200" placeholder="Description (optional)"
          aria-label="Description">${esc(draft.about)}</textarea>
      </div>`);
  }

  function thingsPart() {
    const list = `
      <div class="gcard ct-card">
        <div class="gbar">
          <div id="ct-ptools"></div>
          <span class="grow"></span>
          <label class="jb-find">
            ${svg('search')}
            <input type="search" data-ct-find placeholder="Search" aria-label="Search" autocomplete="off" spellcheck="false">
          </label>
        </div>
        <div class="table adt drows" id="ct-things"></div>
      </div>`;
    return formPart(2, 'What goes in', list, 'What something needs goes along with it, so a job never arrives without its script.');
  }

  T.openEdit = (template) => {
    draft = {
      id: template?.id || null,
      name: template?.name || '',
      about: template?.about || '',
      // everything to start with, taking a few out is quicker
      picks: new Set(template ? template.picks : T.data().things.map((thing) => thing.key)),
      search: '',
    };
    page.innerHTML = `
      ${T.headHtml({
        title: template ? `Edit ${template.name}` : 'New template',
        backTo: 'Company templates',
        backAttribute: 'data-ct-leave',
        buttons: '<button type="button" data-ct-leave>Cancel</button><button type="button" class="primary" data-ct-save>Save</button>',
        problemId: 'ct-e-problem',
      })}
      <div class="jb-epage">
        <div class="jb-emain">
          ${generalPart()}
          ${thingsPart()}
        </div>
        ${T.sideHtml('')}
      </div>`;
    grid = makeGrid();
    drawThings();
    if (!template) {
      page.querySelector('[data-ct-f="name"]').focus({ preventScroll: true });
    }
  };

  T.isEditing = () => !!draft;
  T.drawThings = drawThings;
  T.closeEdit = () => {
    draft = null;
  };

  // they can leave while it saves, then it only says how it went
  async function save(button) {
    const mine = draft;
    const name = mine.name.trim();
    R.say('ct-e-problem', '');
    R.doing(button, 'Saving');
    try {
      await send('/api/templates', { id: mine.id, name, about: mine.about.trim(), picks: [...mine.picks] });
    } catch (error) {
      if (draft === mine) {
        R.doing(button);
        T.sayProblem('ct-e-problem', error.message);
      } else {
        toast(`${name || 'The template'} was not saved.`, error.message, { tone: 'warn' });
      }
      return;
    }

    toast(`${name} was saved.`);
    await T.load().catch(() => {});
    if (draft === mine) {
      T.go();
    } else {
      T.drawList();
    }
  }

  // --- clicks ---
  page.addEventListener('input', ({ target }) => {
    if (target.dataset.ctF) {
      draft[target.dataset.ctF] = target.value;
    } else if (target.matches('[data-ct-find]')) {
      draft.search = target.value.trim();
      drawThings();
    }
  });

  function toggle(key) {
    if (!draft.picks.delete(key)) {
      draft.picks.add(key);
    }
    drawThings();
  }

  page.addEventListener('click', (event) => {
    const button = event.target.closest('[data-ct-save]');
    if (button) {
      save(button);
      return;
    }
    const table = $('ct-things');
    if (!table?.contains(event.target)) {
      return;
    }

    const ticked = R.grid.tick(event, table, 'ctpTick', draft.picks);
    if (ticked) {
      drawThings();
    }
    // anywhere on a row ticks it too, this page has nothing to open
    const row = ticked === null && !event.target.closest('button') && event.target.closest('[data-ct-thing]');
    if (row) {
      toggle(row.dataset.ctThing);
    }
  });
})();
