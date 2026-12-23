// Imaging's Images (#imaging/images): Windows captured from a reference computer (Images.cs, ImagesApi.cs). The list with the captures under way, Capture an image, an image's side panel, and where images are saved.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, head, section, strip, qa, say } = R;
  const may = () => has('jobs.manage');
  const confirmed = (act) => R.devices.confirmed(act);
  const GOING = { preparing: 'Running Sysprep', capturing: 'Capturing', uploading: 'Saving' };

  let on = false;
  let data = null; // /api/imaging/images
  let rows = []; // the captures, then the images
  let from = []; // the computers an image can be captured from
  let editing = null;
  const picked = new Set();

  const size = (n) => (n >= 1e9 ? `${(n / 1073741824).toFixed(1)} GB` : `${Math.max(1, Math.round(n / 1048576))} MB`);
  const stateOf = (i) => (!i.state ? ['online', 'Ready'] : i.state === 'failed' ? ['bad', 'Failed'] : ['run', `${GOING[i.state]}${i.state === 'preparing' ? '' : `, ${i.percent}%`}`]);
  const grid = R.grid({
    el: $('im-img-table'), key: 'imaging-images', sort: { key: 'when', dir: -1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-img-tick-all aria-label="Select all"></label>',
      cell: (i) => `<label class="tk"><input type="checkbox" data-img-tick="${esc(i.id)}" aria-label="Select ${esc(i.name)}"${picked.has(i.id) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'name', label: 'Image', w: 180, fixed: true, get: (i) => i.name, cell: (i) => `<div class="who"><span class="pic">${svg('disk')}</span><b class="ell">${esc(i.name)}</b></div>` },
      { key: 'state', label: 'State', w: 150, on: true, get: (i) => stateOf(i)[1], cell: (i) => `<span class="state ${stateOf(i)[0]}">${esc(stateOf(i)[1])}</span>` },
      { key: 'os', label: 'Windows', w: 150, on: true, get: (i) => i.os || '' },
      { key: 'size', label: 'Size', w: 80, on: true, nofilter: true, get: (i) => i.size || 0, text: (i) => (i.size ? size(i.size) : ''), cell: (i) => (i.size ? size(i.size) : '') },
      { key: 'from', label: 'Captured from', w: 140, on: true, get: (i) => i.from },
      { key: 'software', label: 'Software', w: 190, on: true, get: (i) => (i.software || []).join(', '), cell: (i) => `<span class="ell muted">${esc((i.software || []).join(', '))}</span>` },
      { key: 'when', label: 'Captured', w: 170, on: true, nofilter: true, get: (i) => new Date(i.captured || i.started).getTime(), text: (i) => i.captured || i.started, cell: (i) => `<span class="muted">${esc(R.when(i.captured || i.started))}</span>` },
    ],
    row: (i) => ` data-img-row="${esc(i.id)}" tabindex="0"`,
    rowClass: (i) => `${picked.has(i.id) ? 'picked' : ''}${panel.shows('image', i.id) ? ' dw-on' : ''}`,
    empty: () => 'No images. Select Capture an image to make one from a reference computer.',
    loading: () => !data, redraw: () => draw(),
  });
  const drawTicks = () => {
    R.grid.ticks($('im-img-table'), 'imgTick', picked);
    const b = $('im-img-act');
    b.disabled = !picked.size;
    b.dataset.tip = picked.size ? '' : 'Select images first';
    b.querySelector('.cnt').hidden = !picked.size;
    b.querySelector('.cnt').textContent = picked.size;
    grid.recount();
  };
  const draw = () => {
    if (data) {
      rows = [...data.captures, ...data.images];
      $('im-n-img').textContent = data.images.length || '';
      $('im-img-where').textContent = `New images are saved in ${data.folder}.`;
      $('im-img-new').hidden = $('im-img-folder').hidden = !may();
      for (const id of picked) if (!rows.some((i) => i.id === id)) picked.delete(id);
    }
    if (!on) return;
    grid.tools($('im-img-tools'), $('im-img-rows'));
    grid.draw(rows);
    drawTicks();
  };
  const load = async () => { data = await get('/api/imaging/images'); draw(); };

  // --- The side panel ---
  const open = (i) => {
    const facts = i.state ? [['Captured from', i.from], ['Windows', i.os || 'Unknown'], ['Started by', i.by || ''], ['Last response', R.when(i.heard)]]
      : [['Captured from', i.from], ['Windows', i.os || 'Unknown'], ['Size', size(i.size)], ['File', i.file], ['Captured by', i.by || '']];
    panel.body.innerHTML = head('disk', i.name, i.about || i.os || '')
      + (may() ? `<div class="dw-bar">${i.state ? '' : `<button type="button" class="primary dw-edit" data-img-edit>${svg('edit')}<span>Edit</span></button>`}${qa('data-img-del', 'trash', i.state ? 'Remove from list' : 'Delete')}</div>` : '')
      + strip([['State', `<span class="state ${stateOf(i)[0]}">${esc(stateOf(i)[1])}</span>`], [i.state ? 'Started' : 'Captured', esc(R.when(i.captured || i.started))]])
      + (i.problem ? `<p class="hint problem">${esc(i.problem)}</p>` : '')
      + section('Details', `<dl class="im-facts">${facts.filter(([, v]) => v).map(([k, v]) => `<div><dt>${k}</dt><dd>${esc(v)}</dd></div>`).join('')}</dl>`)
      + section('Software', i.software.length ? `<ul class="im-psteps">${i.software.map((s) => `<li>${esc(s)}</li>`).join('')}</ul>` : '<p class="im-say">Its software was not known when it was captured.</p>');
    panel.open('image', i.id);
    document.querySelectorAll('#im-img-table [data-img-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('image', el.dataset.imgRow)));
  };
  const remove = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    const going = list.some((i) => i.state && i.state !== 'failed');
    sure(one ? `${list[0].state ? 'Remove' : 'Delete'} ${list[0].name}?` : `Delete ${list.length} images?`,
      `${one && list[0].state ? 'What was saved of it is deleted.' : `The ${one ? 'file is' : 'files are'} deleted from the image folder. This cannot be undone.`}${going ? ' A capture under way is stopped, and the reference computer still has to be set up again.' : ''}`,
      one && list[0].state ? 'Remove' : 'Delete', async () => {
        let failed = '';
        try {
          await confirmed(async () => {
            for (const i of list) {
              try {
                await send(`/api/imaging/images/${encodeURIComponent(i.id)}/delete`);
              } catch (e) {
                if (e.cancelled || e.answer?.confirm) throw e;
                failed ||= e.message;
              }
            }
          });
        } catch (e) {
          if (e.cancelled) return;
          failed ||= e.message;
        }
        if (panel.is('image')) panel.close();
        await load().catch(() => {});
        if (failed) toast('Could not delete every image.', failed, { tone: 'warn' });
        else toast(one ? `${list[0].name} was deleted.` : `${list.length} images were deleted.`);
      });
  };
  $('im-img-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('im-img-table'), 'imgTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-img-row]');
    const i = row && rows.find((x) => x.id === row.dataset.imgRow);
    if (!i) return;
    if (panel.shows('image', i.id)) panel.close();
    else open(i);
  });
  $('im-img-act').addEventListener('click', () => {
    const list = rows.filter((i) => picked.has(i.id));
    R.actions.open($('im-img-act'), {
      items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(may() ? ['-', { act: 'delete', label: 'Delete…', hint: String(list.length), danger: true }] : [])],
      pick: (act) => {
        if (act === 'clear') { picked.clear(); drawTicks(); } else if (act === 'export') grid.csv(grid.sorted(list), 'images-ticked');
        else if (act === 'delete') remove(list);
      },
    });
  });
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('image')) return;
    const i = rows.find((x) => panel.shows('image', x.id));
    if (!i) return;
    if (e.target.closest('[data-img-del]')) remove([i]);
    if (e.target.closest('[data-img-edit]')) {
      editing = i;
      $('im-ie-name').value = i.name;
      $('im-ie-about').value = i.about || '';
      say('im-ie-problem', '');
      $('im-ie-dialog').showModal();
    }
  });
  $('im-ie-cancel').addEventListener('click', () => $('im-ie-dialog').close());
  $('im-ie-go').addEventListener('click', async () => {
    try {
      await send(`/api/imaging/images/${encodeURIComponent(editing.id)}`, { name: $('im-ie-name').value, about: $('im-ie-about').value });
      $('im-ie-dialog').close();
      await load();
      const now = rows.find((x) => x.id === editing.id);
      if (now && panel.shows('image', now.id)) open(now);
      toast('Image saved.', now?.name || '');
    } catch (e) { say('im-ie-problem', e.message); }
  });

  // --- Capture an image ---
  const pc = () => from.find((c) => c.id === $('im-cap-pc').value);
  const ready = () => {
    const c = pc();
    const typed = !c || c.isVirtual || $('im-cap-type').value.trim().toLowerCase() === c.computer.toLowerCase();
    $('im-cap-sure').hidden = !c || c.isVirtual;
    $('im-cap-sure-label').textContent = c ? `Type ${c.computer} to confirm` : '';
    $('im-cap-go').disabled = !c || !typed || !$('im-cap-name').value.trim();
  };
  $('im-img-new').addEventListener('click', async () => {
    try {
      from = await get('/api/imaging/images/from');
    } catch (e) { R.oops(e); return; }
    $('im-cap-pc').innerHTML = from.length ? from.map((c) => `<option value="${esc(c.id)}">${esc(`${c.computer}${c.isVirtual ? ', a virtual machine' : c.model ? `, ${c.model}` : ''}`)}</option>`).join('') : '<option value="">No computers online</option>';
    if (from.length && !from[0].isVirtual) {
      $('im-cap-pc').insertAdjacentHTML('afterbegin', '<option value="">Select a computer</option>');
      $('im-cap-pc').value = '';
    }
    $('im-cap-name').value = $('im-cap-type').value = '';
    $('im-cap-lead').textContent = `The reference computer is generalized with Sysprep, then restarts into Rabbid Lab imaging, which captures its drive to ${data.folder}.`;
    say('im-cap-problem', data.ready ? '' : 'Capturing uses the boot image, which has not been made for this version yet. Download it once under Boot media, then capture.');
    ready();
    $('im-cap-dialog').showModal();
  });
  ['im-cap-pc', 'im-cap-name', 'im-cap-type'].forEach((id) => $(id).addEventListener('input', ready));
  $('im-cap-cancel').addEventListener('click', () => $('im-cap-dialog').close());
  $('im-cap-go').addEventListener('click', async () => {
    const c = pc();
    const name = $('im-cap-name').value.trim();
    $('im-cap-go').disabled = true;
    try {
      await confirmed(() => send('/api/imaging/images/capture', { client: c.id, name, confirm: $('im-cap-type').value }));
      $('im-cap-dialog').close();
      toast(`Capturing ${name} from ${c.computer}.`, 'Its progress is in the list.');
      await load();
    } catch (e) {
      if (!e.cancelled) say('im-cap-problem', e.message);
      ready();
    }
  });

  // --- Where images are saved ---
  $('im-img-folder').addEventListener('click', () => {
    $('im-if-path').value = data?.folder || '';
    say('im-if-problem', '');
    $('im-if-dialog').showModal();
  });
  $('im-if-cancel').addEventListener('click', () => $('im-if-dialog').close());
  $('im-if-go').addEventListener('click', async () => {
    try {
      await confirmed(() => send('/api/imaging/images/folder', { folder: $('im-if-path').value }));
      $('im-if-dialog').close();
      await load();
      toast('Image folder saved.', data.folder);
    } catch (e) { if (!e.cancelled) say('im-if-problem', e.message); }
  });

  R.live({ page: () => on && !$('page-imaging').hidden, every: () => (data?.captures.some((c) => c.state !== 'failed') ? 3000 : 15000), areas: () => [$('im-images')],
    read: () => get('/api/imaging/images'), now: () => data, draw: (got) => { data = got; draw(); } });
  document.addEventListener('rabbidlab:show', (e) => {
    on = e.detail[0] === 'imaging' && e.detail[2]?.[0] === 'images';
    if (e.detail[0] !== 'imaging') return;
    if (!on && panel.is('image')) panel.close();
    if (on) draw();
    load().catch((x) => { if (on) R.oops(x); });
  });
})();
