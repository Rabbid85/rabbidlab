// Devices: Drives in a computer's Tools tab (tools.js). A table of its drives: kind, file system, BitLocker, free and
// size, then the drives each signed-in person has mapped (the client's Drives.cs). Ticks and Actions as in the other
// tools. Free up space, Check for errors and Eject run on the computer as jobs, so their output is in Jobs; Disconnect
// runs as the person whose drive it is. Each asks who you are first and is in the activity log (DrivesApi.cs).
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, send, get, toast, sure, panel, none } = R;
  const ID = 'drives';
  const KIND = { nvme: 'NVMe SSD', ssd: 'SSD', hdd: 'Hard disk', usb: 'USB drive', cd: 'CD or DVD drive', disk: 'Local disk', net: 'Mapped' };
  const PARTS = [['updates', 'Windows Update downloads'], ['recycle', 'Recycle Bin, every user'], ['temp', 'Temporary files'], ['delivery', 'Delivery Optimization files']];
  const fresh = () => ({ rows: null, error: '', picked: new Set(), busy: {}, timer: 0 });
  let st = fresh();
  const pc = () => T.computer()?.computer || 'the computer';
  const shown = () => T.shows(ID);
  const key = (d) => (d.kind === 'net' ? `${d.drive}|${d.user}` : d.drive);
  const label = (d) => `${d.label || KIND[d.kind] || 'Drive'} (${d.drive})`;

  const read = async () => {
    const id = T.id();
    clearTimeout(st.timer);
    try {
      const got = await get(T.url('drives'));
      if (T.id() !== id) return;
      st.rows = got.drives || [];
      st.error = '';
      const there = new Set(st.rows.map(key));
      [...st.picked].filter((k) => !there.has(k)).forEach((k) => st.picked.delete(k));
    } catch (e) {
      if (T.id() !== id) return;
      st.error = e.message;
    }
    if (shown()) draw();
    // Read again while it shows, slowly: drives change seldom.
    st.timer = setTimeout(() => { if (shown() && document.visibilityState === 'visible') read(); }, 30000);
  };

  const grid = (el) => R.grid({
    el, key: 'tools-drives', headButton: true, sort: { key: 'drive', dir: 1 }, redraw: draw, empty: 'No drives.',
    lead: () => ({ w: 18, head: '<label class="tk"><input type="checkbox" data-drv-pick-all aria-label="Select all"></label>',
      cell: (d) => `<label class="tk"><input type="checkbox" data-drv-pick="${esc(key(d))}" aria-label="Select ${esc(label(d))}"></label>` }),
    tail: () => ({ w: 34, cell: (d) => `<button type="button" class="tools-more" data-drv-more="${esc(key(d))}" data-tip="Actions" aria-label="Actions for ${esc(label(d))}" aria-haspopup="menu">${svg('dots')}</button>` }),
    row: (d) => ` data-drv-row="${esc(key(d))}"`,
    cols: [
      { key: 'drive', label: 'Drive', w: 175, fixed: true, get: (d) => `${d.kind === 'net' ? 1 : 0}${d.drive}`, text: label,
        cell: (d) => `<span class="drv-name">${svg(d.kind === 'net' ? 'server' : 'disk')}<span><b class="ell">${esc(label(d))}</b>${d.kind === 'net' ? `<small class="ell">${esc(d.path)}</small>` : d.disk ? `<small class="ell">${esc(d.disk)}</small>` : ''}</span></span>` },
      { key: 'kind', label: 'Kind', w: 105, on: true, get: (d) => (d.kind === 'net' ? `Mapped for ${d.user}` : KIND[d.kind] || d.kind),
        cell: (d) => `<span class="muted ell">${esc(d.kind === 'net' ? `Mapped for ${d.user.split('\\').pop()}` : KIND[d.kind] || d.kind)}${d.health && d.health !== 'healthy' ? ` <span class="state waiting">${d.health === 'warning' ? 'Warning' : 'Unhealthy'}</span>` : ''}</span>` },
      { key: 'fs', label: 'File system', w: 75, on: true, get: (d) => d.fs || '', cell: (d) => `<span class="muted">${esc(d.fs || '–')}</span>` },
      { key: 'bitlocker', label: 'BitLocker', w: 75, on: true, get: (d) => d.bitlocker || '',
        cell: (d) => (d.bitlocker === 'on' ? '<span class="state online">On</span>' : d.bitlocker === 'off' ? '<span class="state waiting">Off</span>' : '<span class="muted">–</span>') },
      { key: 'free', label: 'Free', w: 120, on: true, get: (d) => d.free ?? -1, text: (d) => (d.free == null ? '' : T.size(d.free)),
        cell: (d) => (st.busy[key(d)] ? `<span class="state waiting">${esc(st.busy[key(d)])}</span>`
          : d.free == null ? '<span class="muted">–</span>' : `<span class="drv-free"><i class="${d.size && d.free / d.size < 0.1 ? 'low' : ''}" data-drv-used="${d.size ? Math.round(100 - (d.free * 100) / d.size) : 0}"><b></b></i><span class="tools-num">${T.size(d.free)}</span></span>`) },
      { key: 'size', label: 'Size', w: 75, on: true, get: (d) => d.size ?? -1, text: (d) => (d.size == null ? '' : T.size(d.size)), cell: (d) => `<span class="tools-num">${d.size == null ? '–' : T.size(d.size)}</span>` },
    ],
  }).draw(st.rows || []);
  // How full each drive is: its bar, set once it is drawn (no style attributes).
  const bars = () => panel.body.querySelectorAll('[data-drv-used] b').forEach((b) => b.style.setProperty('--p', `${b.parentElement.dataset.drvUsed}%`));
  const drawPicked = () => {
    const el = $('drv-grid');
    if (el) R.grid.ticks(el, 'drvPick', st.picked);
    const acts = $('drv-acts');
    if (!acts) return;
    const n = st.picked.size;
    acts.disabled = !n;
    acts.dataset.tip = n ? `${n.toLocaleString()} selected` : 'Select drives first';
    acts.querySelector('.cnt').hidden = !n;
    acts.querySelector('.cnt').textContent = n.toLocaleString();
  };
  function draw() {
    const list = $('drv-list');
    if (!list || !shown()) return;
    if (st.rows) {
      if (!$('drv-grid')) list.innerHTML = '<div class="table" id="drv-grid"></div>';
      grid($('drv-grid'));
      bars();
    } else list.innerHTML = st.error ? none(st.error) : '<div id="drv-wait"></div>';
    const wait = $('drv-wait');
    if (wait && !wait.firstChild) R.skeleton(wait, 'rows', 4);
    $('drv-acts').hidden = !st.rows;
    drawPicked();
  }
  const mount = (pane) => {
    pane.innerHTML = `<div class="fbar tools-bar"><span class="tools-as">Drives, disks and BitLocker, read as SYSTEM.</span><button type="button" class="small tools-acts" id="drv-acts" aria-haspopup="menu" disabled data-tip="Select drives first">Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}</button>`
      + '<span class="tools-live"><i></i>Live</span></div><div id="drv-list"></div><p class="tools-foot">Free up space, Check for errors and Eject run as jobs, so their output is in the Jobs tab. Every change is recorded in the activity log.</p>';
    draw();
    read();
  };

  // --- What can be done ----------------------------------------------------------------------------------------------
  const job = async (d, what, body, started) => {
    const k = key(d);
    st.busy[k] = 'Starting';
    draw();
    try {
      await send(T.url('drives/do'), { what, drive: d.drive, ...body });
      toast(started, 'It runs as a job. Its result is in the Jobs tab.');
    } catch (e) {
      T.failed(`Could not start that on ${d.drive}.`, e);
    }
    delete st.busy[k];
    read();
  };
  const clean = (d) => {
    const windows = d.drive === 'C:';
    const parts = PARTS.filter(([k]) => windows || k === 'recycle');
    const dlg = document.createElement('dialog');
    dlg.className = 'dialog tools-named';
    dlg.innerHTML = `<h2>Free up space on ${esc(d.drive)}</h2><p class="dialog-lead">${esc(`${label(d)} on ${pc()} has ${T.size(d.free)} free of ${T.size(d.size)}. Choose what to clear. Nobody's own files are touched.`)}</p>`
      + `<div class="drv-parts">${parts.map(([k, l]) => `<label><input type="checkbox" data-drv-part="${k}" checked><span>${esc(l)}</span></label>`).join('')}</div>`
      + '<p class="tools-foot">It runs as a job. When it ends, the Jobs tab says how much was freed.</p>'
      + '<div class="dialog-foot"><button type="button" data-drv-win="no">Cancel</button><button type="button" class="primary" data-drv-win="yes">Free up space</button></div>';
    document.body.append(dlg);
    dlg.addEventListener('click', (e) => {
      const b = e.target.closest('[data-drv-win]');
      if (!b) return;
      const chosen = [...dlg.querySelectorAll('[data-drv-part]:checked')].map((x) => x.dataset.drvPart);
      dlg.close();
      if (b.dataset.drvWin === 'yes' && chosen.length) job(d, 'clean', { parts: chosen }, `Freeing up space on ${d.drive}`);
    });
    dlg.addEventListener('close', () => dlg.remove());
    dlg.showModal();
  };
  const check = (d) => job(d, 'check', {}, `Checking ${d.drive} for errors`);
  const eject = (d) => sure(`Eject ${label(d)}?`, `Anything still copying to it stops. It can be taken out of ${pc()} once it is ejected.`, 'Eject', () => job(d, 'eject', {}, `Ejecting ${d.drive}`), { safe: true });
  const unmap = (d) => sure(`Disconnect ${d.drive} for ${d.user.split('\\').pop()}?`, `${d.path} goes from their This PC. It comes back at their next sign-in if Group Policy or a sign-in script maps it.`, 'Disconnect', async () => {
    const k = key(d);
    st.busy[k] = 'Disconnecting';
    draw();
    try {
      await send(T.url('drives/do'), { what: 'unmap', drive: d.drive, user: d.user, path: d.path });
      toast(`${d.drive} was disconnected for ${d.user.split('\\').pop()}.`, `${d.path} on ${pc()}.`);
    } catch (e) {
      T.failed(`Could not disconnect ${d.drive}.`, e);
    }
    delete st.busy[k];
    read();
  });
  const copy = async (d) => {
    try {
      await navigator.clipboard.writeText(d.path);
      toast('Copied the path.', d.path);
    } catch {
      toast('Your browser did not let the page copy the path.', d.path, { tone: 'warn' });
    }
  };
  const menu = (button, keys) => {
    const list = (st.rows || []).filter((d) => keys.includes(key(d)));
    const one = list.length === 1 ? list[0] : null;
    const local = list.filter((d) => d.kind !== 'net');
    if (one?.kind === 'net') {
      R.actions.open(button, { items: [{ act: 'copy', label: 'Copy path' }, { act: 'unmap', label: `Disconnect for ${one.user.split('\\').pop()}…`, danger: true }], pick: (act) => (act === 'copy' ? copy(one) : unmap(one)) });
      return;
    }
    R.actions.open(button, {
      items: [...(one ? [{ act: 'clean', label: 'Free up space…', disabled: one.kind === 'cd' || !!st.busy[key(one)] }] : []),
        { act: 'check', label: local.length > 1 ? `Check ${local.length} drives for errors` : 'Check for errors', disabled: !local.some((d) => d.kind !== 'cd') },
        ...(one?.kind === 'usb' ? [{ act: 'eject', label: 'Eject…' }] : [])],
      pick: (act) => {
        if (act === 'clean') clean(one);
        else if (act === 'eject') eject(one);
        else local.filter((d) => d.kind !== 'cd').forEach(check);
        st.picked.clear();
        drawPicked();
      },
    });
  };

  panel.el.addEventListener('click', (e) => {
    if (!shown()) return;
    const grid = $('drv-grid');
    if (grid?.contains(e.target)) {
      const ticked = R.grid.tick(e, grid, 'drvPick', st.picked);
      if (ticked !== null) { if (ticked) drawPicked(); return; }
      const more = e.target.closest('[data-drv-more]');
      if (more) { menu(more, [more.dataset.drvMore]); return; }
      const row = e.target.closest('[data-drv-row]');
      if (row && !e.target.closest('button, a, input')) {
        const k = row.dataset.drvRow;
        if (st.picked.has(k)) st.picked.delete(k);
        else st.picked.add(k);
        drawPicked();
      }
      return;
    }
    if (e.target.closest('#drv-acts')) menu($('drv-acts'), [...st.picked]);
  });

  T.add({ id: ID, name: 'Drives', icon: 'disk', perm: 'seats.drives', mount, stop: () => clearTimeout(st.timer), reset: () => { clearTimeout(st.timer); st = fresh(); } });
})();
