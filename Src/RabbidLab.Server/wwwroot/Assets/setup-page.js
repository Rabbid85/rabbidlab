// Imaging, a setup's own page: its name, its image and its blocks
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, esc, panel, toast, send, say, formPart, options } = R;
  const { findScript, rowsOf, stepsOf, newRow, timeline } = I.steps;
  const { act } = I.blocks;

  const editor = $('im-edit');

  // the setup on the page and which menu is open, kept until they leave it
  let page = null;

  const scriptOptions = R.scriptOpts.on(editor, {
    of: (place) => {
      const row = page && rowAt(place);
      return row?.kind === 'script' ? { script: findScript(row.pick), set: row.set } : null;
    },
    where: () => ({}),
    changed: drawTimeline,
  });

  const numbersIn = (place) => String(place).split('.').map(Number);

  function rowAt(place) {
    const [block, row] = numbersIn(place);
    return page.blocks[block]?.rows[row];
  }

  // --- drawing ---
  function generalPart({ setup }) {
    return formPart(1, 'General', `
      <div class="jb-name">
        <input data-im-field="name" value="${esc(setup.name)}" maxlength="80"
          placeholder="Name" autocomplete="off" spellcheck="false" aria-label="Name">
        <textarea data-im-field="about" rows="2" maxlength="200"
          placeholder="Description (optional)" aria-label="Description">${esc(setup.about)}</textarea>
      </div>`);
  }

  function imagePart({ setup }) {
    const image = I.imageOf(setup);
    const details = image ? [image.os, I.sizeText(image.size)].filter(Boolean).join(', ') : '';
    const choices = [['', 'None'], ...I.data.images.map(({ id, name }) => [id, name])];
    return formPart(
      2,
      'Image',
      `<div class="im-image">
        <select data-im-image aria-label="Image">${options(choices, setup.image || '')}</select>
        ${details ? `<span class="muted">${esc(details)}</span>` : ''}
      </div>`,
      'The Windows a new or reimaged computer gets before the blocks run. Images are captured under Imaging, Images.',
    );
  }

  function blocksPart() {
    const cards = I.blocks.cards(page) || '<p class="jb-none">No blocks yet. Add a block, at the top right.</p>';
    return formPart(
      3,
      'Blocks',
      `<div class="im-blocks">${cards}</div>`,
      'A block is steps that more than one setup can use. Change a block and every setup with it changes. '
        + 'Blocks run in order, top to bottom, and so do their steps.',
      I.blocks.addButton(page),
    );
  }

  function draw() {
    editor.innerHTML = `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${R.backLink('Imaging', act('leave'))}
          <h1>${esc(page.savedName || 'New setup')}</h1>
        </div>
        <div class="jb-ebtns">
          <button type="button" ${act('leave')}>Cancel</button>
          <button type="button" class="primary" id="im-save" ${act('save')}>Save</button>
        </div>
      </header>
      <p class="hint problem" id="im-edit-problem" role="alert" hidden></p>
      <div class="jb-epage">
        <div class="jb-emain">
          ${generalPart(page)}
          ${imagePart(page)}
          ${blocksPart()}
        </div>
        <aside class="jb-eside">
          <div class="jb-card">
            <p class="jb-ch">Timeline</p>
            <div id="im-timeline"></div>
          </div>
          <div class="jb-card">
            <p class="jb-ch">Requirements</p>
            <p class="im-say">Run on computers needs Windows and the Rabbid Lab client on them. New computers and Reimage computers need an image here, and the boot media. Steps run as Local System.</p>
          </div>
        </aside>
      </div>`;
    drawTimeline();
  }

  function drawTimeline() {
    $('im-timeline').innerHTML = timeline(page);
  }

  function redraw() {
    const scroll = window.scrollY;
    scriptOptions.keep(draw);
    window.scrollTo(0, scroll);
  }

  function showProblem(text) {
    say('im-edit-problem', text);
    if (text) {
      $('im-edit-problem').scrollIntoView({ block: 'center', behavior: 'smooth' });
    }
  }

  // --- what a click does ---
  function swap(items, index, step) {
    const [item] = items.splice(index, 1);
    items.splice(index + step, 0, item);
  }

  const CHANGES = {
    openMenu: (name, value, wasOpen) => {
      page.adding = wasOpen === name ? null : name;
    },
    useBlock: (place, id) => {
      const { name, steps } = I.findBlock(id);
      page.blocks.push({ id, name, rows: rowsOf(steps) });
    },
    newBlock: () => {
      page.blocks.push({ id: null, name: '', rows: [] });
    },
    moveBlock: (place) => swap(page.blocks, ...numbersIn(place)),
    removeBlock: (place) => {
      page.blocks.splice(Number(place), 1);
    },
    addStep: (place, kind) => {
      page.blocks[Number(place)].rows.push(newRow(kind));
    },
    moveStep: (place) => {
      const [block, row, step] = numbersIn(place);
      swap(page.blocks[block].rows, row, step);
    },
    removeStep: (place) => {
      const [block, row] = numbersIn(place);
      page.blocks[block].rows.splice(row, 1);
    },
    addPackage: (place, id) => {
      rowAt(place).packages.push(id);
    },
    removePackage: (place) => {
      const [block, row, index] = numbersIn(place);
      const { packages } = page.blocks[block].rows[row];
      packages.splice(index, 1);
      if (!packages.length) {
        page.blocks[block].rows.splice(row, 1);
      }
    },
  };

  function change(action, place, value) {
    const wasOpen = page.adding;
    page.adding = null;
    CHANGES[action]?.(place, value, wasOpen);
    redraw();
    if (action === 'newBlock') {
      editor.querySelector(`[data-im-block="${page.blocks.length - 1}"]`).focus();
    }
  }

  editor.addEventListener('click', ({ target }) => {
    if (!page) {
      return;
    }

    const button = target.closest('[data-im-do]');
    if (!button) {
      if (page.adding && !target.closest('.jb-addw')) {
        change();
      }
      return;
    }

    const { imDo: action, imAt: place, imValue: value } = button.dataset;
    if (action === 'leave') {
      leave();
    } else if (action === 'save') {
      save();
    } else {
      change(action, place, value);
    }
  });

  editor.addEventListener('keydown', ({ key }) => {
    if (key === 'Escape' && page?.adding) {
      change();
    }
  });

  editor.addEventListener('input', ({ target }) => {
    if (!page) {
      return;
    }

    const { imField: field, imBlock: block, imPick: place } = target.dataset;
    if (field) {
      page.setup[field] = target.value;
    } else if (block) {
      page.blocks[Number(block)].name = target.value;
    } else if (place && target.tagName === 'INPUT') {
      rowAt(place).pick = target.value;
    }
  });

  editor.addEventListener('change', ({ target }) => {
    if (!page || target.tagName !== 'SELECT') {
      return;
    }

    const { imImage, imPick: place } = target.dataset;
    if (imImage !== undefined) {
      page.setup.image = target.value || null;
      redraw();
      return;
    }
    if (!place) {
      return;
    }

    const row = rowAt(place);
    row.pick = target.value;
    if (row.kind === 'script') {
      row.set = R.scriptOpts.start(findScript(row.pick));
      redraw();
    } else {
      drawTimeline();
    }
  });

  // --- saving and leaving ---
  const isHere = (id) => R.where()[0] === 'imaging' && R.where()[2][0] === id;

  function leave() {
    page = null;
    location.hash = '#imaging';
  }

  async function save() {
    const { setup, blocks } = page;
    const openAt = setup.id || 'new';
    const button = $('im-save');
    showProblem('');
    R.doing(button, 'Saving');

    try {
      const { id } = await send('/api/imaging/setups', {
        id: setup.id,
        name: setup.name.trim(),
        about: setup.about,
        image: setup.image,
        blocks: blocks.map((block) => ({ id: block.id, name: block.name.trim(), steps: stepsOf(block.rows) })),
      });
      toast(setup.id ? 'Setup saved.' : 'Setup added.', setup.name.trim());
      await I.load().catch(R.oops);

      // they may be somewhere else by now
      if (isHere(openAt)) {
        leave();
        const saved = I.findSetup(id);
        if (saved) {
          I.openSetup(saved);
        }
      }
    } catch (error) {
      if (!error.cancelled && isHere(openAt)) {
        showProblem(error.message);
      }
    }
    R.doing(button);
  }

  // --- opening ---
  function pageFor(setup) {
    const blocks = setup?.blocks.map(I.findBlock).filter(Boolean) || [];
    return {
      setup: {
        id: setup?.id || null,
        name: setup?.name || '',
        about: setup?.about || '',
        image: setup?.image || null,
      },
      savedName: setup?.name || '',
      blocks: blocks.map(({ id, name, steps }) => ({ id, name, rows: rowsOf(steps) })),
      adding: null,
      scriptOptions,
    };
  }

  async function open(id) {
    $('im-list-view').hidden = true;
    editor.hidden = false;
    if (!I.canManage()) {
      leave();
      return;
    }
    // back from another page, with what they changed
    if (page && (page.setup.id || 'new') === id) {
      return;
    }

    page = null;
    editor.innerHTML = '<div class="jb-eskel"></div>';
    try {
      await Promise.all([I.loadCatalog(), I.load()]);
    } catch (error) {
      if (isHere(id)) {
        editor.innerHTML = `<p class="hint problem">${esc(error.message)}</p>`;
      }
      return;
    }
    if (!isHere(id)) {
      return;
    }

    const setup = I.findSetup(id);
    if (!setup && id !== 'new') {
      toast('That setup no longer exists.', '', { tone: 'warn' });
      leave();
      return;
    }

    page = pageFor(setup);
    if (panel.is('setup')) {
      panel.close();
    }
    draw();
    window.scrollTo(0, 0);
  }

  function close() {
    page = null;
    editor.hidden = true;
    editor.innerHTML = '';
    $('im-list-view').hidden = false;
  }

  document.addEventListener('rabbidlab:show', ({ detail: [name, , rest] }) => {
    if (name !== 'imaging') {
      return;
    }

    const id = rest?.[0];
    if (I.list) {
      close();
    } else if (id === 'reimage') {
      // jobs.js draws that one over this page
      page = null;
    } else {
      open(id);
    }
  });
})();
