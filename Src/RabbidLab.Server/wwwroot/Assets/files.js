// Devices: Files in a computer's Tools tab (tools.js). The folders as a tree beside the open folder's list, as File
// Explorer has them, read as SYSTEM (the client's Files.cs). Hidden and system files are listed, greyed. Downloads and
// uploads go a piece at a time and show their progress where the size goes; New folder, Rename and Delete ask who you
// are first. Every download, upload and change is in the activity log (FilesApi.cs).
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, send, get, toast, sure, panel, none, when } = R;
  const ID = 'files';
  const FILE = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 3.5h6.5L18 8v12a.5.5 0 0 1-.5.5h-10.5A.5.5 0 0 1 6.5 20V4a.5.5 0 0 1 .5-.5z M13.5 3.5V8H18" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/></svg>';
  // One computer's files: the open folder ('' is This PC), each folder read so far, the drives, the folders opened in the
  // tree, the ticked rows, and the files on their way (name -> per cent).
  const fresh = () => ({ path: '', got: new Map(), drives: null, open: new Set(), picked: new Set(), moving: {}, error: '', reading: false, typing: false });
  let st = fresh();
  const pc = () => T.computer()?.computer || 'the computer';
  const join = (dir, name) => (dir.endsWith('\\') ? dir + name : `${dir}\\${name}`);
  const up = (p) => {
    const t = p.replace(/\\+$/, '');
    const i = t.lastIndexOf('\\');
    return i < 0 ? '' : i === 2 ? t.slice(0, 3) : t.slice(0, i);
  };
  const items = () => (st.path ? st.got.get(st.path)?.items || [] : []);
  const shown = () => T.shows(ID);

  // --- Reading ---------------------------------------------------------------------------------------------------------
  const load = async (path) => {
    const id = T.id();
    st.reading = true;
    draw();
    try {
      const got = await get(T.url(`files?path=${encodeURIComponent(path)}`));
      if (T.id() !== id) return;
      if (!path) st.drives = got.drives;
      else st.got.set(got.path, got);
      if (path === st.path || !path) st.error = '';
      return got;
    } catch (e) {
      if (T.id() === id && path === st.path) st.error = e.message;
      return null;
    } finally {
      if (T.id() === id) {
        st.reading = false;
        if (shown()) draw();
      }
    }
  };
  // A folder opens: its list, and the tree open down to it.
  const go = async (path) => {
    st.picked.clear();
    st.error = '';
    let p = path;
    while (p) { st.open.add(p); p = up(p); }
    st.path = path;
    draw();
    // The folders on the way down are read too, so the tree opens to it.
    const above = [];
    for (let q = up(path); q; q = up(q)) if (!st.got.has(q)) above.push(q);
    const [got] = await Promise.all([load(path), ...above.map(load)]);
    if (got && path && got.path !== path) { // typed in another case, or with a slash at its end
      st.path = got.path;
      draw();
    }
  };

  // --- Drawing -----------------------------------------------------------------------------------------------------------
  const kids = (key) => {
    if (key === '') return (st.drives || []).map((d) => ({ key: `${d.name}\\`, label: `${d.label || (d.usb ? 'USB drive' : 'Local disk')} (${d.name})`, icon: 'disk' }));
    const got = st.got.get(key);
    return got ? got.items.filter((i) => i.dir).map((i) => ({ key: join(key, i.name), label: i.name, icon: 'folder', dim: i.hidden || i.system })) : null;
  };
  const moving = (name) => {
    const p = st.moving[name];
    return `<span class="tools-prog" data-files-moving="${esc(name)}"><i><b></b></i><em>${p}%</em></span>`;
  };
  const grid = (el) => R.grid({
    el, key: 'tools-files', headButton: true, sort: { key: 'name', dir: 1 }, redraw: draw, empty: 'This folder is empty.',
    lead: () => ({ w: 18, head: '<label class="tk"><input type="checkbox" data-files-pick-all aria-label="Select all"></label>',
      cell: (r) => `<label class="tk"><input type="checkbox" data-files-pick="${esc(r.name)}" aria-label="Select ${esc(r.name)}"></label>` }),
    tail: () => ({ w: 34, cell: (r) => `<button type="button" class="tools-more" data-files-more="${esc(r.name)}" data-tip="Actions" aria-label="Actions for ${esc(r.name)}" aria-haspopup="menu">${svg('dots')}</button>` }),
    row: (r) => ` data-files-row="${esc(r.name)}"${r.hidden || r.system ? ' data-dim' : ''}`,
    cols: [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (r) => `${r.dir ? 0 : 1}${r.name.toLowerCase()}`, text: (r) => r.name,
        cell: (r) => (r.dir ? `<button type="button" class="files-name" data-files-open="${esc(r.name)}">${svg('folder')}<b class="ell">${esc(r.name)}</b></button>`
          : `<span class="files-name">${FILE}<b class="ell">${esc(r.name)}</b></span>`) },
      { key: 'modified', label: 'Modified', w: 140, on: true, get: (r) => r.modified || '', cell: (r) => `<span class="muted">${r.modified ? esc(when(r.modified)) : ''}</span>` },
      { key: 'size', label: 'Size', w: 80, on: true, get: (r) => (r.dir ? -1 : r.size), text: (r) => (r.dir ? '' : T.size(r.size)),
        cell: (r) => (st.moving[r.name] != null ? moving(r.name) : `<span class="tools-num">${r.dir ? '' : T.size(r.size)}</span>`) },
    ],
  }).draw(items());
  const drawMoving = () => {
    panel.body.querySelectorAll('[data-files-moving]').forEach((el) => {
      const p = st.moving[el.dataset.filesMoving] ?? 0;
      el.querySelector('b').style.setProperty('--p', `${p}%`);
      el.querySelector('em').textContent = `${p}%`;
    });
  };
  const drawPicked = () => {
    const el = $('files-grid');
    if (el) R.grid.ticks(el, 'filesPick', st.picked);
    const acts = $('files-acts');
    if (!acts) return;
    const n = st.picked.size;
    acts.disabled = !n;
    acts.dataset.tip = n ? `${n.toLocaleString()} selected` : 'Select rows first';
    acts.querySelector('.cnt').hidden = !n;
    acts.querySelector('.cnt').textContent = n.toLocaleString();
  };
  function draw() {
    const pane = panel.body.querySelector('#tools-pane');
    if (!pane || !shown() || !$('files-tree')) return;
    $('files-tree').innerHTML = T.tree({ root: { key: '', label: 'This PC', icon: 'monitor' }, kids, open: st.open, on: st.path, p: 'files' });
    const box = $('files-path');
    if (!st.typing && box) box.value = st.path || 'This PC';
    $('files-up').disabled = !st.path;
    $('files-new').disabled = !st.path;
    $('files-upload').disabled = !st.path;
    const list = $('files-list');
    if (!st.path) {
      list.innerHTML = !st.drives ? (st.error ? none(st.error) : '<div id="files-wait"></div>')
        : `<div class="files-drives">${st.drives.map((d) => `<button type="button" class="files-drive" data-files-go="${esc(d.name)}\\">${svg('disk')}<span><b>${esc(`${d.label || (d.usb ? 'USB drive' : 'Local disk')} (${d.name})`)}</b>`
          + `<small>${esc(`${T.size(d.free)} free of ${T.size(d.size)}`)}</small></span></button>`).join('')}</div>`;
    } else if (st.got.has(st.path)) {
      if (!$('files-grid')) list.innerHTML = '<div class="table" id="files-grid"></div>';
      grid($('files-grid'));
      drawMoving();
    } else {
      list.innerHTML = st.error ? none(st.error) : '<div id="files-wait"></div>';
    }
    const wait = $('files-wait');
    if (wait && !wait.firstChild) R.skeleton(wait, 'rows', 6);
    drawPicked();
    const all = items();
    const f = all.filter((i) => !i.dir).length;
    $('files-foot').textContent = st.path && st.got.has(st.path)
      ? `${(all.length - f).toLocaleString()} folders, ${f.toLocaleString()} files${st.got.get(st.path).more ? ' (the first 5,000)' : ''}. Read as SYSTEM. Every download, upload and change is recorded in the activity log.`
      : 'Read as SYSTEM. Every download, upload and change is recorded in the activity log.';
  }
  const mount = (pane) => {
    pane.innerHTML = '<div class="fbar tools-bar files-bar">'
      + `<button type="button" class="icon tools-up" id="files-up" data-tip="Up one folder" aria-label="Up one folder">${svg('arrow-up')}</button>`
      + '<form class="fcombo tools-path" id="files-go"><input id="files-path" autocomplete="off" spellcheck="false" aria-label="Path"></form>'
      + `<button type="button" class="small" id="files-new">${svg('plus')}New folder</button><button type="button" class="small" id="files-upload">${svg('upload')}Upload</button>`
      + `<button type="button" class="small tools-acts" id="files-acts" aria-haspopup="menu" disabled data-tip="Select rows first">Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}</button>`
      + '<input type="file" id="files-file" multiple hidden></div>'
      + '<div class="tools-split"><nav class="tools-tree" id="files-tree" aria-label="Folders"></nav><div class="files-list" id="files-list"></div></div><p class="tools-foot" id="files-foot"></p>';
    draw();
    // The first time on this computer: its drives, then the folder last open (or C:\).
    if (!st.drives) load('').then((got) => { if (got && !st.path && got.drives?.length) go(`${got.drives[0].name}\\`); });
    else if (st.path) load(st.path);
  };

  // --- Download, upload and changes ----------------------------------------------------------------------------------
  const download = async (names) => {
    const dir = st.path;
    for (const name of names) {
      const r = items().find((i) => i.name === name);
      if (!r || r.dir) continue;
      st.moving[name] = 0;
      draw();
      try {
        const res = await fetch(T.url(`files/download?path=${encodeURIComponent(join(dir, name))}`));
        if (!res.ok) {
          const j = await res.json().catch(() => ({}));
          throw new Error(j.error || res.statusText || `Server returned HTTP ${res.status}.`);
        }
        const total = Number(res.headers.get('Content-Length')) || r.size;
        const reader = res.body.getReader();
        const parts = [];
        let got = 0;
        for (;;) {
          const { done, value } = await reader.read();
          if (done) break;
          parts.push(value);
          got += value.length;
          st.moving[name] = total ? Math.min(100, Math.floor((got * 100) / total)) : 0;
          drawMoving();
        }
        if (got !== total) throw new Error('The download stopped before the end.');
        const href = URL.createObjectURL(new Blob(parts));
        const a = document.createElement('a');
        a.href = href;
        a.download = name;
        document.body.append(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(href), 60000);
        toast(`${name} was downloaded from ${pc()}.`);
      } catch (e) {
        T.failed(`Could not download ${name} from ${pc()}.`, e);
      }
      delete st.moving[name];
      if (shown()) draw();
    }
  };
  // An upload goes with its progress; a change asks who you are first, as send() does.
  const put = (dir, file, replace) => new Promise((ok, no) => {
    const x = new XMLHttpRequest();
    x.open('POST', T.url(`files/upload?folder=${encodeURIComponent(dir)}&name=${encodeURIComponent(file.name)}${replace ? '&replace=true' : ''}`));
    x.setRequestHeader('X-Rabbid-Lab', '1');
    x.setRequestHeader('Content-Type', 'application/octet-stream');
    x.upload.onprogress = (e) => {
      if (!e.lengthComputable) return;
      st.moving[file.name] = Math.min(99, Math.floor((e.loaded * 100) / e.total));
      drawMoving();
    };
    x.onload = () => {
      let j = {};
      try { j = JSON.parse(x.responseText); } catch { /* not JSON */ }
      if (x.status >= 200 && x.status < 300) ok(j);
      else no(Object.assign(new Error(j.error || `Server returned HTTP ${x.status}.`), { answer: j, status: x.status }));
    };
    x.onerror = () => no(new Error('The upload did not reach the server.'));
    x.send(file);
  });
  const putConfirmed = async (dir, file, replace) => {
    try {
      return await put(dir, file, replace);
    } catch (e) {
      if (e.status !== 403 || !e.answer?.confirm) throw e;
      await R.askConfirm(e.answer.confirm);
      return put(dir, file, replace);
    }
  };
  const upload = async (file, replace = false) => {
    const dir = st.path;
    const there = items().some((i) => i.name.toLowerCase() === file.name.toLowerCase());
    if (there && !replace) {
      sure(`Replace ${file.name}?`, `It is already in ${dir} on ${pc()}. The file there is replaced.`, 'Replace', () => upload(file, true));
      return;
    }
    const folder = st.got.get(dir);
    if (folder && !there) folder.items.push({ name: file.name, dir: false, size: file.size, modified: '', hidden: false, system: false });
    st.moving[file.name] = 0;
    draw();
    try {
      await putConfirmed(dir, file, replace);
      toast(`${file.name} was uploaded to ${dir} on ${pc()}.`);
    } catch (e) {
      T.failed(`Could not upload ${file.name} to ${pc()}.`, e);
    }
    delete st.moving[file.name];
    await load(dir);
  };
  const change = async (what, path, name, said) => {
    try {
      await send(T.url('files/do'), { what, path, name });
      toast(said);
    } catch (e) {
      T.failed(`Could not change ${name || path.split('\\').pop()} on ${pc()}.`, e);
    }
    await load(st.path);
  };
  const remove = (names) => {
    const list = names.filter((n) => items().some((i) => i.name === n));
    if (!list.length) return;
    const one = list.length === 1;
    sure(one ? `Delete ${list[0]}?` : `Delete ${list.length} items?`, `${one ? (items().find((i) => i.name === list[0]).dir ? 'The folder and everything in it are' : 'It is') : `${list.slice(0, 6).join(', ')}${list.length > 6 ? ` and ${list.length - 6} more` : ''}. They are`} deleted from ${pc()} for good. Nothing goes to the Recycle Bin.`, 'Delete', async () => {
      const dir = st.path;
      let done = 0;
      for (const n of list) {
        try {
          await send(T.url('files/do'), { what: 'delete', path: join(dir, n) });
          done++;
        } catch (e) {
          T.failed(`Could not delete ${n} from ${pc()}.`, e);
          if (e.cancelled) break;
        }
      }
      st.picked.clear();
      if (done) toast(one ? `${list[0]} was deleted from ${pc()}.` : `${done} items were deleted from ${pc()}.`);
      await load(dir);
    });
  };
  const rename = async (name) => {
    const to = await T.named(`Rename ${name}`, `In ${st.path} on ${pc()}.`, name, 'Rename');
    if (!to || to === name) return;
    change('rename', join(st.path, name), to, `${name} was renamed to ${to}.`);
  };
  const menu = (button, names) => {
    const list = items().filter((i) => names.includes(i.name));
    const one = list.length === 1 ? list[0] : null;
    R.actions.open(button, {
      items: [...(one?.dir ? [{ act: 'open', label: 'Open' }] : []), { act: 'download', label: 'Download', disabled: !list.some((i) => !i.dir) },
        ...(one ? [{ act: 'rename', label: 'Rename…' }] : []), { act: 'delete', label: one ? 'Delete…' : `Delete ${list.length} items…`, danger: true }],
      pick: (act) => {
        if (act === 'open') go(join(st.path, one.name));
        else if (act === 'download') download(list.filter((i) => !i.dir).map((i) => i.name));
        else if (act === 'rename') rename(one.name);
        else remove(list.map((i) => i.name));
      },
    });
  };

  // --- Clicks and typing ---------------------------------------------------------------------------------------------
  panel.el.addEventListener('click', async (e) => {
    if (!shown()) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    const twist = on('data-files-twist');
    if (twist) {
      const key = twist.dataset.filesTwist;
      if (st.open.has(key)) st.open.delete(key);
      else {
        st.open.add(key);
        if (!st.got.has(key)) await load(key);
      }
      draw();
      return;
    }
    const to = on('data-files-go');
    if (to) { go(to.dataset.filesGo); return; }
    const open = on('data-files-open');
    if (open) { go(join(st.path, open.dataset.filesOpen)); return; }
    const grid = $('files-grid');
    if (grid?.contains(e.target)) {
      const ticked = R.grid.tick(e, grid, 'filesPick', st.picked);
      if (ticked !== null) { if (ticked) drawPicked(); return; }
      const more = on('data-files-more');
      if (more) { menu(more, [more.dataset.filesMore]); return; }
      const row = on('data-files-row');
      if (row && !e.target.closest('button, a, input')) {
        const k = row.dataset.filesRow;
        if (st.picked.has(k)) st.picked.delete(k);
        else st.picked.add(k);
        drawPicked();
      }
      return;
    }
    if (e.target.closest('#files-acts')) { menu($('files-acts'), [...st.picked]); return; }
    if (e.target.closest('#files-up')) { go(up(st.path)); return; }
    if (e.target.closest('#files-upload')) { $('files-file').click(); return; }
    if (e.target.closest('#files-new')) {
      const name = await T.named('New folder', `In ${st.path} on ${pc()}.`, 'New folder', 'Create');
      if (name) change('mkdir', st.path, name, `${name} was created in ${st.path}.`);
    }
  });
  panel.el.addEventListener('change', (e) => {
    if (e.target.id !== 'files-file' || !shown()) return;
    const files = [...e.target.files];
    e.target.value = '';
    (async () => { for (const f of files) await upload(f); })();
  });
  panel.el.addEventListener('focusin', (e) => { if (e.target.id === 'files-path') st.typing = true; });
  panel.el.addEventListener('focusout', (e) => { if (e.target.id === 'files-path') st.typing = false; });
  panel.el.addEventListener('submit', (e) => {
    if (e.target.id !== 'files-go') return;
    e.preventDefault();
    const typed = $('files-path').value.trim().replace(/\//g, '\\');
    $('files-path').blur();
    go(/^this pc$/i.test(typed) || !typed ? '' : /^[a-z]:$/i.test(typed) ? `${typed}\\` : typed);
  });

  T.add({ id: ID, name: 'Files', icon: 'folder', perm: 'seats.files', before: 'events', mount, reset: () => { st = fresh(); } });
})();
