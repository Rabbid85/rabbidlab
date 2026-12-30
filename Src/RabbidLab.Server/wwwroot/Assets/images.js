// Imaging, Images: the list with the captures under way, an image in the side panel, and where images are saved
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, esc, panel, toast, sure, get, send, say, when, oops, head, section, strip, qa, nameCell, ell, muted, toMs } = R;

  const CAPTURING = { preparing: 'Running Sysprep', capturing: 'Capturing', uploading: 'Saving' };
  const LIST_URL = '/api/imaging/images';

  const table = $('im-img-table');
  let data = null;
  let editing = null;

  const rows = () => (data ? [...data.captures, ...data.images] : []);
  const find = (id) => rows().find((image) => image.id === id);

  // --- in words ---
  // only a capture has a state
  const isCapture = (image) => Boolean(image.state);
  const isRunning = (image) => image.state in CAPTURING;
  const dateOf = (image) => image.captured || image.started;
  const softwareText = (image) => image.software.join(', ');

  function stateOf(image) {
    if (!isCapture(image)) {
      return ['online', 'Ready'];
    }
    if (image.state === 'failed') {
      return ['bad', 'Failed'];
    }
    const done = image.state === 'preparing' ? '' : `, ${image.percent}%`;
    return ['run', CAPTURING[image.state] + done];
  }

  // --- the list ---
  const COLUMNS = [
    { key: 'name', label: 'Image', w: 180, fixed: true, get: (image) => image.name, cell: (image) => nameCell('disk', image.name) },
    {
      key: 'state',
      label: 'State',
      w: 150,
      on: true,
      get: (image) => stateOf(image)[1],
      cell: (image) => I.stateMark(stateOf(image)),
    },
    { key: 'os', label: 'Windows', w: 150, on: true, get: (image) => image.os || '' },
    {
      key: 'size',
      label: 'Size',
      w: 80,
      on: true,
      nofilter: true,
      get: (image) => image.size || 0,
      text: (image) => (image.size ? I.sizeText(image.size) : ''),
      cell: (image) => (image.size ? I.sizeText(image.size) : ''),
    },
    { key: 'from', label: 'Captured from', w: 140, on: true, get: (image) => image.from },
    { key: 'software', label: 'Software', w: 190, on: true, get: softwareText, cell: (image) => ell(softwareText(image), 'muted') },
    {
      key: 'when',
      label: 'Captured',
      w: 170,
      on: true,
      nofilter: true,
      get: (image) => toMs(dateOf(image)),
      text: dateOf,
      cell: (image) => muted(when(dateOf(image))),
    },
  ];

  const grid = R.grid({
    el: table,
    key: 'imaging-images',
    sort: { key: 'when', dir: -1 },
    lead: R.grid.tickColumn('imgTick'),
    cols: COLUMNS,
    row: (image) => ` data-row="${esc(image.id)}" tabindex="0"`,
    rowClass: I.rowClass('image'),
    empty: () => 'No images. Select Capture an image to make one from a reference computer.',
    loading: () => !data,
    picked: () => list.rows().length,
    redraw: draw,
  });

  const list = R.tickedList({
    table,
    attr: 'imgTick',
    grid: () => grid,
    rows,
    file: 'images-ticked',
    open: I.toggle('image', find, openPanel),
    changed: () => {
      R.grid.actions($('im-img-act'), list.rows().length, 'Select images first');
      grid.recount();
    },
  });

  function draw() {
    if (data) {
      $('im-n-img').textContent = data.images.length || '';
      $('im-img-where').textContent = `New images are saved in ${data.folder}.`;
      $('im-img-new').hidden = !I.canManage();
      $('im-img-folder').hidden = !I.canManage();
    }
    if (I.list !== 'images') {
      return;
    }

    grid.tools($('im-img-tools'), $('im-img-rows'));
    grid.draw(rows());
    list.draw();
    if (data && panel.is('image')) {
      const open = find(panel.key);
      if (open) {
        I.redrawPanel(panelHtml(open));
      } else {
        panel.close();
      }
    }
  }

  async function load() {
    data = await get(LIST_URL);
    draw();
  }

  $('im-img-act').addEventListener('click', () => {
    const picked = list.rows();
    list.openActions($('im-img-act'), {
      last: I.canManage() ? [{ act: 'delete', label: 'Delete…', hint: String(picked.length), danger: true }] : [],
      pick: () => deleteImages(picked),
    });
  });

  // --- the side panel ---
  function factsOf(image) {
    const about = [['Captured from', image.from], ['Windows', image.os || 'Unknown']];
    const facts = isCapture(image)
      ? [...about, ['Started by', R.personName(image.by)], ['Last response', when(image.heard)]]
      : [...about, ['Size', I.sizeText(image.size)], ['File', image.file], ['Captured by', R.personName(image.by)]];
    return facts.filter(([, value]) => value);
  }

  function panelHtml(image) {
    const actions = `
      <div class="dw-bar">
        ${isCapture(image) ? '' : R.editButton('data-img-edit')}
        ${qa('data-img-delete', 'trash', isCapture(image) ? 'Remove from list' : 'Delete')}
      </div>`;
    const software = image.software.map((name) => `<li>${esc(name)}</li>`).join('');

    return [
      head('disk', image.name, image.about || image.os || ''),
      I.canManage() ? actions : '',
      strip([
        ['State', I.stateMark(stateOf(image))],
        [isCapture(image) ? 'Started' : 'Captured', esc(when(dateOf(image)))],
      ]),
      image.problem ? `<p class="hint problem">${esc(image.problem)}</p>` : '',
      section('Details', I.factList(factsOf(image))),
      section('Software', software
        ? `<ul class="im-psteps">${software}</ul>`
        : '<p class="im-say">Its software was not known when it was captured.</p>'),
    ].join('');
  }

  function openPanel(image) {
    I.openPanel(table, 'image', image.id, panelHtml(image));
  }

  panel.el.addEventListener('click', ({ target }) => {
    const image = panel.is('image') && find(panel.key);
    if (!image) {
      return;
    }

    if (target.closest('[data-img-delete]')) {
      deleteImages([image]);
    } else if (target.closest('[data-img-edit]')) {
      openEdit(image);
    }
  });

  // --- deleting ---
  function deleteText(images) {
    const isOne = images.length === 1;
    const what = isOne && isCapture(images[0])
      ? 'What was saved of it is deleted.'
      : `The ${isOne ? 'file is' : 'files are'} deleted from the image folder. This cannot be undone.`;
    const stopped = images.some(isRunning)
      ? ' A capture under way is stopped, and the reference computer still has to be set up again.'
      : '';
    return what + stopped;
  }

  function deleteImages(images) {
    const only = images.length === 1 ? images[0] : null;
    const verb = only && isCapture(only) ? 'Remove' : 'Delete';

    sure(`${verb} ${only ? only.name : `${images.length} images`}?`, deleteText(images), verb, async () => {
      const { done, problem } = await R.sendEach(images, (image) => send(`${LIST_URL}/${encodeURIComponent(image.id)}/delete`));
      if (!done && !problem) {
        return;
      }

      if (panel.is('image')) {
        panel.close();
      }
      await load().catch(() => {});
      if (problem) {
        toast('Could not delete every image.', problem, { tone: 'warn' });
      } else {
        toast(only ? `${only.name} was deleted.` : `${done} images were deleted.`);
      }
    });
  }

  // --- the name and the description ---
  function openEdit(image) {
    editing = image.id;
    $('im-ie-name').value = image.name;
    $('im-ie-about').value = image.about || '';
    say('im-ie-problem', '');
    $('im-ie-dialog').showModal();
  }

  $('im-ie-cancel').addEventListener('click', () => $('im-ie-dialog').close());

  $('im-ie-go').addEventListener('click', async () => {
    try {
      await send(`${LIST_URL}/${encodeURIComponent(editing)}`, {
        name: $('im-ie-name').value,
        about: $('im-ie-about').value,
      });
      $('im-ie-dialog').close();
      await load();
      toast('Image saved.', find(editing)?.name || '');
    } catch (error) {
      say('im-ie-problem', error.message);
    }
  });

  // --- where images are saved ---
  $('im-img-folder').addEventListener('click', () => {
    $('im-if-path').value = data.folder;
    say('im-if-problem', '');
    $('im-if-dialog').showModal();
  });

  $('im-if-cancel').addEventListener('click', () => $('im-if-dialog').close());

  $('im-if-go').addEventListener('click', async () => {
    try {
      await send(`${LIST_URL}/folder`, { folder: $('im-if-path').value });
      $('im-if-dialog').close();
      await load();
      toast('Image folder saved.', data.folder);
    } catch (error) {
      if (!error.cancelled) {
        say('im-if-problem', error.message);
      }
    }
  });

  // --- keeping it current ---
  R.live({
    page: () => I.list === 'images',
    every: () => (data?.captures.some(isRunning) ? 3000 : 15000),
    areas: () => [$('im-images')],
    read: () => get(LIST_URL),
    now: () => data,
    draw: (now) => {
      data = now;
      draw();
    },
  });

  document.addEventListener('rabbidlab:show', ({ detail: [page] }) => {
    if (page !== 'imaging') {
      return;
    }

    const isOpen = I.list === 'images';
    if (!isOpen && panel.is('image')) {
      panel.close();
    }
    if (isOpen) {
      draw();
    }
    // the number in the menu shows on every list
    load().catch((error) => {
      if (I.list === 'images') {
        oops(error);
      }
    });
  });

  Object.assign(I, { images: () => data, loadImages: load });
})();
