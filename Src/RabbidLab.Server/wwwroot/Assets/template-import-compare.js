// Settings, Company templates, Import: what's in the file next to what is here, and one thing of it in the side panel
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const I = R.templateImport;
  const { $, esc, get, panel, when, section, nameCell } = R;

  const page = $('ti-page');
  const STATES = {
    new: { text: 'New', look: 'new' },
    diff: { text: 'Different here', look: 'diff' },
    same: { text: 'Already here', look: 'same' },
    busy: { text: 'Importing', look: 'same' },
    done: { text: 'Imported', look: 'done' },
    failed: { text: 'Not imported', look: 'failed' },
  };

  let grid = null;
  let filter = null;
  let keysNow = new Map();

  // --- the list ---
  function noteOf(row) {
    const neededBy = keysNow.get(row.key);
    return neededBy && row.state === 'new' ? `Imported too: ${I.findRow(neededBy).name} needs it.` : row.what || '';
  }

  function stateCell(row) {
    const { text, look } = STATES[row.state];
    return `<span class="ti-st ${look}">${text}</span>`;
  }

  function makeGrid() {
    const ticks = R.grid.tickColumn('tiTick', (row) => row.name, (row) => row.key);
    return R.grid({
      el: () => $('ti-table'),
      key: 'template-import',
      sort: { key: 'state', dir: 1 },
      lead: { ...ticks, cell: (row) => (I.canPick(row) ? ticks.cell(row) : '') },
      cols: [
        {
          key: 'name',
          label: 'Name',
          w: 240,
          fixed: true,
          get: (row) => row.name,
          cell: (row) => nameCell(T.KINDS[row.kind].icon, row.name),
        },
        { key: 'kind', label: 'Type', w: 130, on: true, get: (row) => T.KINDS[row.kind].one },
        { key: 'state', label: 'Status', w: 130, on: true, get: I.orderOf, word: (row) => STATES[row.state].text, cell: stateCell },
        { key: 'what', label: 'What is different', w: 430, on: true, nofilter: true, get: noteOf, cell: (row) => R.ell(noteOf(row)) },
      ],
      row: (row) => ` data-ti-row="${esc(row.key)}" tabindex="0"`,
      empty: () => 'No matching items.',
      redraw: drawRows,
    });
  }

  // also while it runs and when they're on another page, then there's nothing to draw
  function drawRows() {
    if (!I.file() || !$('ti-table')) {
      return;
    }
    const { rows, running, problems } = I.file();
    keysNow = I.keysToImport();
    filter.draw();
    grid.tools($('ti-tools'), $('ti-rows'));
    grid.draw(rows.filter(filter.test()));
    R.grid.ticks($('ti-table'), 'tiTick', I.picks);

    const button = page.querySelector('[data-ti-go]');
    const isShown = !!button.querySelector('.btn-doing');
    if (running !== isShown) {
      R.doing(button, running ? 'Importing' : '');
    }
    button.disabled = running || !I.picks.size;
    const isDone = !I.picks.size && rows.some((row) => row.state === 'done');
    page.querySelector('.jb-ebtns [data-ti-leave]').textContent = isDone ? 'Close' : 'Cancel';
    R.say('ti-problem', running ? '' : problems.join(' '));
  }

  I.drawRows = drawRows;

  I.openCompare = () => {
    const { name, about, made } = I.file();
    const lead = [about, `Exported ${when(made)}. Only what is selected is imported.`, I.ARRIVES_OFF];
    const buttons = `
      <button type="button" data-ti-leave>Cancel</button>
      <button type="button" class="primary" data-ti-go>Import selected</button>`;
    page.innerHTML = `
      ${T.headHtml({
        title: `Import ${name}`,
        backTo: 'Company templates',
        backAttribute: 'data-ti-back',
        buttons,
        problemId: 'ti-problem',
      })}
      <p class="ti-lead">${esc(lead.filter(Boolean).join(' '))}</p>
      <div id="ti-fbar"></div>
      <div class="gcard ti-card">
        <div class="gbar"><div id="ti-tools"></div><span id="ti-rows"></span></div>
        <div class="table adt drows" id="ti-table"></div>
      </div>`;
    grid = makeGrid();
    filter = R.filter.bar({
      el: $('ti-fbar'),
      store: 'rabbidlab.templateimport',
      key: 'import',
      grid: () => grid,
      noun: 'items',
      rows: () => I.file()?.rows || [],
      redraw: drawRows,
    });
    drawRows();
  };

  // --- the side panel ---
  // the lines the other one doesn't have stand out
  function linesHtml(lines, other = null, look = '') {
    if (!lines.length) {
      return '<p class="jb-more">Nothing set.</p>';
    }
    const items = lines.map((line) => `<li${other && !other.includes(line) ? ' class="x"' : ''}>${esc(line)}</li>`);
    return `<ul class="ti-lines ${look}">${items.join('')}</ul>`;
  }

  const scriptHtml = (text) => (text ? `<pre class="ti-code">${esc(text)}</pre>` : '');

  function pickButton(row) {
    if (!I.canPick(row)) {
      return '';
    }
    const isPicked = I.picks.has(row.key);
    let label = isPicked ? 'Do not import' : 'Import';
    if (row.here) {
      label = isPicked ? 'Keep the one here' : 'Use the one in the file';
    }
    return `
      <div class="dw-bar">
        <button type="button" class="${isPicked ? '' : 'primary'}" data-ti-use="${esc(row.key)}">${label}</button>
      </div>`;
  }

  function resultHtml(row) {
    if (row.state === 'failed') {
      return section('Not imported', `<p class="hint problem">${esc(row.what)}</p>`);
    }
    return row.state === 'done' && row.what ? section('Left to do', `<p class="dw-how">${esc(row.what)}</p>`) : '';
  }

  function contentsHtml(row, { here, file, hereText, fileText }) {
    if (here && row.state !== 'same' && row.state !== 'done') {
      return section('Here now', linesHtml(here, file, 'was') + (hereText === fileText ? '' : scriptHtml(hereText)))
        + section('In the file', linesHtml(file, here, 'is') + scriptHtml(fileText));
    }
    return row.here
      ? section('Here now', linesHtml(here) + scriptHtml(hereText))
      : section('In the file', linesHtml(file) + scriptHtml(fileText));
  }

  async function openRow(key) {
    const { id } = I.file();
    let item = null;
    try {
      item = await get(I.urlOf(id, `/item?key=${encodeURIComponent(key)}`));
    } catch (error) {
      I.failed(error);
      return;
    }
    // they may have left while it was read
    if (!I.isFile(id) || !I.isOpen() || !$('ti-table')) {
      return;
    }

    const row = I.findRow(key);
    const { one, icon } = T.KINDS[row.kind];
    const needs = row.needs.map((need) => I.findRow(need)?.name).filter(Boolean);
    panel.body.innerHTML = `
      ${R.head(icon, row.name, one)}
      ${pickButton(row)}
      ${resultHtml(row)}
      ${contentsHtml(row, item)}
      ${needs.length ? section('Needs', linesHtml(needs)) : ''}`;
    panel.open('template-import', key);
  }

  // --- clicks ---
  page.addEventListener('click', (event) => {
    const table = $('ti-table');
    if (!table?.contains(event.target)) {
      return;
    }
    const ticked = R.grid.tick(event, table, 'tiTick', I.picks);
    if (ticked) {
      drawRows();
      if (panel.is('template-import')) {
        openRow(panel.key);
      }
    }

    const key = ticked === null && event.target.closest('[data-ti-row]')?.dataset.tiRow;
    if (key && panel.shows('template-import', key)) {
      panel.close();
    } else if (key) {
      openRow(key);
    }
  });

  page.addEventListener('keydown', ({ key, target }) => {
    if (key === 'Enter' && target.matches('[data-ti-row]')) {
      openRow(target.dataset.tiRow);
    }
  });

  panel.el.addEventListener('click', ({ target }) => {
    const key = panel.is('template-import') && target.closest('[data-ti-use]')?.dataset.tiUse;
    if (!key) {
      return;
    }
    if (!I.picks.delete(key)) {
      I.picks.add(key);
    }
    drawRows();
    openRow(key);
  });
})();
