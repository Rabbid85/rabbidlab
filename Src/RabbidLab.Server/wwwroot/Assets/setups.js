// Imaging, Setups: the list, a setup in the side panel, and deleting them
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, esc, panel, get, send, say, when, count, oops, head, section, strip, qa, none, badge, nameCell, ell, muted, toMs } = R;

  const LAST_RUN = { done: 'Done', failed: 'Failed', skipped: 'Skipped' };
  const RUN_ENDED = { ...LAST_RUN, done: 'Finished' };
  const RUN_TONES = { done: 'ok', failed: 'bad', skipped: '' };

  const table = $('im-table');
  const setups = () => I.data?.setups || [];

  // --- the list ---
  const imageName = (setup) => I.imageOf(setup)?.name || 'None';
  const blockNames = (setup) => setup.blocks.map((id) => I.findBlock(id)?.name || '(deleted block)').join(', ');

  function lastRunText({ going, last }) {
    if (going) {
      return 'Running now';
    }
    return last ? `${LAST_RUN[last.state]} ${when(last.started)}` : 'Never run';
  }

  const COLUMNS = [
    { key: 'name', label: 'Name', w: 220, fixed: true, get: (setup) => setup.name, cell: (setup) => nameCell('disk', setup.name) },
    {
      key: 'image',
      label: 'Image',
      w: 180,
      on: true,
      get: imageName,
      cell: (setup) => ell(imageName(setup), I.imageOf(setup) ? '' : 'muted'),
    },
    { key: 'blocks', label: 'Blocks', w: 320, on: true, get: blockNames, cell: (setup) => ell(blockNames(setup)) },
    { key: 'steps', label: 'Steps', w: 90, on: true, get: (setup) => setup.steps },
    {
      key: 'last',
      label: 'Last run',
      w: 200,
      on: true,
      get: (setup) => toMs(setup.last?.started),
      text: lastRunText,
      cell: (setup) => ell(lastRunText(setup), setup.last || setup.going ? '' : 'muted'),
    },
    {
      key: 'about',
      label: 'Description',
      w: 260,
      nofilter: true,
      get: (setup) => setup.about || '',
      cell: (setup) => ell(setup.about || '', 'muted'),
    },
    { key: 'by', label: 'Changed by', w: 130, get: (setup) => R.personName(setup.by) },
    {
      key: 'changed',
      label: 'Modified',
      w: 150,
      nofilter: true,
      get: (setup) => toMs(setup.changed),
      text: (setup) => setup.changed,
      cell: (setup) => muted(when(setup.changed)),
    },
  ];

  function emptyText() {
    if (!I.data) {
      return 'Could not load the list.';
    }
    if (setups().length) {
      return 'No setups match.';
    }
    return I.canManage() ? 'No setups yet. Select New setup to make one.' : 'No setups yet.';
  }

  const grid = R.grid({
    el: table,
    key: 'imaging',
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('imTick'),
    cols: COLUMNS,
    row: (setup) => ` data-row="${esc(setup.id)}" tabindex="0"`,
    rowClass: I.rowClass('setup'),
    empty: emptyText,
    loading: () => !I.data,
    picked: () => list.rows().length,
    redraw: draw,
  });

  const filter = R.filter.bar({
    el: $('im-fbar'),
    store: 'rabbidlab.imaging',
    key: 'imaging',
    grid: () => grid,
    noun: 'setups',
    rows: setups,
    redraw: draw,
  });

  const list = R.tickedList({
    table,
    attr: 'imTick',
    grid: () => grid,
    rows: setups,
    file: 'setups-ticked',
    open: I.toggle('setup', I.findSetup, openSetup),
    changed: () => {
      R.grid.actions($('im-act'), list.rows().length, 'Select setups first');
      grid.recount();
    },
  });

  function drawNumbers() {
    const number = setups().length;
    $('im-n-setups').textContent = number;
    $('im-n-blocks').textContent = I.data.blocks.length;
    $('im-n-running').textContent = setups().filter((setup) => setup.going).length;
    $('rail-imaging').textContent = number || '';
    $('im-n-list').textContent = number || '';
  }

  function draw() {
    if (I.data) {
      drawNumbers();
    }
    $('im-new').hidden = !I.canManage();
    filter.draw();
    grid.tools($('im-tools'), $('im-rows'));
    grid.draw(setups().filter(filter.test()));
    list.draw();
  }

  $('im-new').addEventListener('click', () => {
    location.hash = '#imaging/new';
  });

  $('im-act').addEventListener('click', () => {
    const picked = list.rows();
    list.openActions($('im-act'), {
      last: I.canManage() ? [{ act: 'delete', label: 'Delete…', hint: String(picked.length), danger: true }] : [],
      pick: () => deleteSetups(picked),
    });
  });

  // --- the side panel ---
  function blockPart(setup) {
    return (id, index) => {
      const block = I.findBlock(id);
      const others = block?.used.filter((name) => name !== setup.name) || [];
      const alsoIn = others.length ? `<small>${esc(`also in ${others.join(', ')}`)}</small>` : '';
      const steps = (block?.steps || []).map((step) => `<li>${esc(step.title)}</li>`);
      return `
        <div class="im-pblock">
          <p>
            <b>${esc(`${index + 1}. ${block?.name || '(deleted block)'}`)}</b>
            ${alsoIn}
          </p>
          <ol class="im-psteps">${steps.join('')}</ol>
        </div>`;
    };
  }

  function lastRunMark({ going, last }) {
    if (going) {
      return badge('Running', 'warn');
    }
    return last ? badge(LAST_RUN[last.state], RUN_TONES[last.state]) : 'Never';
  }

  function lastRunPart({ going, last }) {
    const run = going || last;
    if (!run) {
      return none('Not run yet.');
    }

    const who = `by ${R.personName(run.by)}, on ${count(run.of, 'computer')}`;
    const started = `${going ? 'Started' : RUN_ENDED[last.state]} ${when(run.started)}, ${who}.`;
    const problem = run.problem ? `<p class="dw-how">${esc(run.problem)}</p>` : '';
    return `
      <p class="dw-how">${esc(started)}</p>
      ${problem}
      <p class="dw-how"><a href="#activity">See it in Activity</a></p>`;
  }

  function panelHtml(setup) {
    const steps = count(setup.steps, 'step');
    const actions = `
      <div class="dw-bar">
        ${R.editButton('data-im-edit')}
        ${qa('data-im-reimage', 'disk', 'Reimage computers…')}
        ${qa('data-im-run', 'play', 'Run on computers…')}
        ${qa('data-im-delete', 'trash', 'Delete')}
      </div>`;
    const how = I.imageOf(setup)
      ? 'A new or reimaged computer gets the image first, then the blocks.'
      : 'It has no image, so it only runs on computers that have Windows and the Rabbid Lab client.';

    return [
      head('disk', setup.name, setup.about || `${count(setup.blocks.length, 'block')}, ${steps}`),
      I.canManage() ? actions : '',
      strip([
        ['Image', esc(imageName(setup))],
        ['Blocks', String(setup.blocks.length)],
        ['Steps', String(setup.steps)],
        ['Last run', lastRunMark(setup)],
      ]),
      section('Blocks', setup.blocks.map(blockPart(setup)).join('')),
      section('Last run', lastRunPart(setup)),
      `<p class="dw-how">${esc(`Saved by ${R.personName(setup.by) || 'someone'} ${when(setup.changed)}. ${how}`)}</p>`,
    ].join('');
  }

  function openSetup(setup) {
    I.openPanel(table, 'setup', setup.id, panelHtml(setup));
  }

  function redrawOpenSetup() {
    if (!panel.is('setup')) {
      return;
    }
    const setup = I.findSetup(panel.key);
    if (setup) {
      I.redrawPanel(panelHtml(setup));
    } else {
      panel.close();
    }
  }

  panel.el.addEventListener('click', ({ target }) => {
    const setup = panel.is('setup') && I.findSetup(panel.key);
    if (!setup) {
      return;
    }

    if (target.closest('[data-im-edit]')) {
      location.hash = `#imaging/${encodeURIComponent(setup.id)}`;
    } else if (target.closest('[data-im-reimage]')) {
      R.jobs.reimage(setup.id);
    } else if (target.closest('[data-im-run]')) {
      I.openRun(setup);
    } else if (target.closest('[data-im-delete]')) {
      deleteSetups([setup]);
    }
  });

  function deleteSetups(picked) {
    const what = picked.length === 1 ? 'The setup is deleted' : 'The setups are deleted';

    R.deleteRows({
      rows: picked,
      noun: 'setup',
      lead: `${what}. Their blocks stay, for other setups. Nothing changes on any computer.`,
      sendOne: async (setup) => {
        await send(`/api/imaging/setups/${encodeURIComponent(setup.id)}/delete`);
        list.picked.delete(setup.id);
      },
      after: async () => {
        if (panel.is('setup')) {
          panel.close();
        }
        await I.load().catch(oops);
        draw();
      },
    });
  }

  // --- opening the page ---
  async function showSetups() {
    if (!I.data) {
      R.skeleton(table, 'rows', 4);
    }
    try {
      await I.load();
      say('im-problem', '');
    } catch (error) {
      say('im-problem', error.message);
    }
    draw();
  }

  document.addEventListener('rabbidlab:show', () => {
    if (I.list) {
      showSetups();
    }
  });

  R.live({
    page: () => I.list === 'setups',
    every: () => (setups().some((setup) => setup.going) ? 3000 : 15000),
    read: () => get('/api/imaging'),
    now: () => I.data,
    draw: (data) => {
      I.data = data;
      draw();
      redrawOpenSetup();
    },
    areas: () => [table],
  });

  // the number in the menu on the left
  document.addEventListener('rabbidlab:me', () => {
    if (I.canSee() && !I.data) {
      I.load().then(draw).catch(() => {});
    }
  });

  Object.assign(I, { drawSetups: draw, openSetup });
})();
