// Devices: Registry in a computer's Tools tab (tools.js). The keys as a tree beside the open key's values, as regedit has
// them, read as SYSTEM in the 64-bit registry (the client's Hives.cs). The person signed in is under HKEY_USERS by name,
// and HKCU typed in the path goes to them. A value opens in a window made for its type. Every change asks who you are
// first, is recorded with the old value, and has Undo in its toast. HKEY_LOCAL_MACHINE\SAM and \SECURITY hold password
// hashes and are never opened.
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, send, get, toast, sure, panel, none } = R;
  const ID = 'registry';
  const HIVES = { HKLM: 'HKEY_LOCAL_MACHINE', HKCR: 'HKEY_CLASSES_ROOT', HKU: 'HKEY_USERS', HKCC: 'HKEY_CURRENT_CONFIG' };
  const NEW = [['key', 'Key'], ['REG_SZ', 'String value'], ['REG_EXPAND_SZ', 'Expandable string value'], ['REG_DWORD', 'DWORD (32-bit) value'], ['REG_QWORD', 'QWORD (64-bit) value'],
    ['REG_MULTI_SZ', 'Multi-string value'], ['REG_BINARY', 'Binary value']];
  const KIND = { REG_SZ: 'String', REG_EXPAND_SZ: 'Expandable string', REG_DWORD: 'DWORD (32-bit)', REG_QWORD: 'QWORD (64-bit)', REG_MULTI_SZ: 'Multi-string', REG_BINARY: 'Binary' };
  const NUMBERS = ['REG_DWORD', 'REG_QWORD'];
  const fresh = () => ({ path: '', got: new Map(), open: new Set(), picked: new Set(), error: '', typing: false, flash: '' });
  let st = fresh();
  const pc = () => T.computer()?.computer || 'the computer';
  const shown = () => T.shows(ID);
  const join = (key, name) => (key ? `${key}\\${name}` : name);
  const up = (p) => (p.includes('\\') ? p.slice(0, p.lastIndexOf('\\')) : '');
  const nameOf = (v) => (v ? v : '(Default)');
  const values = () => {
    const got = st.got.get(st.path);
    if (!got || !st.path) return [];
    const list = got.values.map((v) => ({ ...v, key: v.name }));
    return list.some((v) => v.name === '') ? list : [{ name: '', key: '', type: 'REG_SZ', data: null }, ...list];
  };
  // A value as regedit shows it: numbers in hex and decimal, the lines of a multi-string side by side.
  const shownData = (v) => {
    if (v.data === null) return '(value not set)';
    if (NUMBERS.includes(v.type)) {
      const n = BigInt(v.data || '0');
      return `0x${n.toString(16).padStart(v.type === 'REG_DWORD' ? 8 : 16, '0')} (${n})`;
    }
    return v.type === 'REG_MULTI_SZ' ? v.data.split('\n').join(' ') : v.data;
  };

  // --- Reading ---------------------------------------------------------------------------------------------------------
  const load = async (path) => {
    const id = T.id();
    try {
      const got = await get(T.url(`registry?path=${encodeURIComponent(path)}`));
      if (T.id() !== id) return null;
      st.got.set(path === '' ? '' : got.path, got);
      if (path === st.path) st.error = '';
      return got;
    } catch (e) {
      if (T.id() === id && path === st.path) st.error = e.message;
      return null;
    } finally {
      if (T.id() === id && shown()) draw();
    }
  };
  const go = async (path) => {
    st.picked.clear();
    st.error = '';
    let p = path;
    while (p) { st.open.add(p); p = up(p); }
    st.path = path;
    draw();
    // The keys on the way down are read too, so the tree opens to it.
    const above = [];
    for (let q = up(path); q; q = up(q)) if (!st.got.has(q)) above.push(q);
    const [got] = await Promise.all([load(path), ...above.map(load)]);
    if (got && path && got.path && got.path !== path) {
      st.got.set(got.path, got);
      st.path = got.path;
      draw();
    }
  };
  // What was typed, as a key: HKLM and the like spelled out, Computer\ dropped, and HKCU the signed-in person's own.
  const typed = async (text) => {
    let parts = text.trim().replace(/\//g, '\\').split('\\').filter(Boolean);
    if (/^computer$/i.test(parts[0] || '')) parts = parts.slice(1);
    if (!parts.length) return '';
    const first = parts[0].toUpperCase();
    if (first === 'HKCU' || first === 'HKEY_CURRENT_USER') {
      if (!st.got.has('HKEY_USERS')) await load('HKEY_USERS');
      const user = (T.computer()?.user || '').split(',')[0].trim().toLowerCase();
      const sid = st.got.get('HKEY_USERS')?.keys.find((k) => k.who && k.who.toLowerCase() === user && !k.name.endsWith('_Classes'));
      if (!sid) {
        toast(`Nobody is signed in to ${pc()}, so there is no HKEY_CURRENT_USER to open.`, '', { tone: 'warn' });
        return null;
      }
      return ['HKEY_USERS', sid.name, ...parts.slice(1)].join('\\');
    }
    return [HIVES[first] || parts[0], ...parts.slice(1)].join('\\');
  };

  // --- Drawing -----------------------------------------------------------------------------------------------------------
  const kids = (key) => {
    const got = st.got.get(key);
    if (!got) return null;
    return got.keys.map((k) => ({
      key: join(key, k.name), label: k.who || k.name, tip: k.who ? k.name : '', icon: k.secret ? 'lock' : k.who ? 'user' : 'folder', dim: k.secret, more: !k.secret && k.keys !== 0,
    }));
  };
  const mark = (t) => `<span class="reg-ic${NUMBERS.includes(t) || t === 'REG_BINARY' ? ' n' : ''}" aria-hidden="true">${NUMBERS.includes(t) || t === 'REG_BINARY' ? '01' : 'ab'}</span>`;
  const grid = (el) => R.grid({
    el, key: 'tools-registry', headButton: true, sort: { key: 'name', dir: 1 }, redraw: draw, empty: 'This key has no values.',
    lead: () => ({ w: 18, head: '<label class="tk"><input type="checkbox" data-reg-pick-all aria-label="Select all"></label>',
      cell: (v) => (v.data === null ? '' : `<label class="tk"><input type="checkbox" data-reg-pick="${esc(v.key)}" aria-label="Select ${esc(nameOf(v.name))}"></label>`) }),
    tail: () => ({ w: 34, cell: (v) => `<button type="button" class="tools-more" data-reg-more="${esc(v.key)}" data-tip="Actions" aria-label="Actions for ${esc(nameOf(v.name))}" aria-haspopup="menu">${svg('dots')}</button>` }),
    row: (v) => ` data-reg-row="${esc(v.key)}"${st.flash === v.key ? ' data-flash' : ''}`,
    cols: [
      { key: 'name', label: 'Name', w: 180, fixed: true, get: (v) => (v.name ? `1${v.name.toLowerCase()}` : '0'), text: (v) => nameOf(v.name),
        cell: (v) => `<button type="button" class="reg-name" data-reg-edit="${esc(v.key)}">${mark(v.type)}<b class="ell">${esc(nameOf(v.name))}</b></button>` },
      { key: 'type', label: 'Type', w: 110, on: true, get: (v) => v.type, cell: (v) => `<span class="reg-type">${esc(v.type)}</span>` },
      { key: 'data', label: 'Data', w: 230, on: true, get: (v) => shownData(v), cell: (v) => `<span class="reg-data${v.data === null ? ' unset' : ''} ell">${esc(shownData(v))}</span>` },
    ],
  }).draw(values());
  const drawPicked = () => {
    const el = $('reg-grid');
    if (el) R.grid.ticks(el, 'regPick', st.picked);
    const acts = $('reg-acts');
    if (!acts) return;
    const n = st.picked.size;
    acts.disabled = !n;
    acts.dataset.tip = n ? `${n.toLocaleString()} selected` : 'Select values first';
    acts.querySelector('.cnt').hidden = !n;
    acts.querySelector('.cnt').textContent = n.toLocaleString();
  };
  const canNew = (p) => p.includes('\\') || ['HKEY_CLASSES_ROOT', 'HKEY_CURRENT_CONFIG'].includes(p);
  function draw() {
    if (!shown() || !$('reg-tree')) return;
    $('reg-tree').innerHTML = T.tree({ root: { key: '', label: 'Computer', icon: 'monitor' }, kids, open: st.open, on: st.path, p: 'reg', menu: true });
    if (!st.typing) $('reg-path').value = st.path || 'Computer';
    $('reg-up').disabled = !st.path;
    $('reg-new').disabled = !canNew(st.path);
    const list = $('reg-list');
    const got = st.got.get(st.path);
    if (!st.path) list.innerHTML = `<p class="dw-how reg-pick">Choose a key in the tree, or type its path above, such as HKLM\\SOFTWARE.</p>`;
    else if (got) {
      if (!$('reg-grid')) list.innerHTML = '<div class="table" id="reg-grid"></div>';
      grid($('reg-grid'));
    } else list.innerHTML = st.error ? none(st.error) : '<div id="reg-wait"></div>';
    const wait = $('reg-wait');
    if (wait && !wait.firstChild) R.skeleton(wait, 'rows', 5);
    drawPicked();
    $('reg-foot').textContent = got && st.path ? `${got.keys.length.toLocaleString()} keys, ${got.values.length.toLocaleString()} values${got.more ? ' (the first 2,000)' : ''}. Read as SYSTEM. Every change is recorded in the activity log with the old value.`
      : 'Read as SYSTEM. Every change is recorded in the activity log with the old value.';
  }
  const mount = (pane) => {
    pane.innerHTML = '<div class="fbar tools-bar reg-bar">'
      + `<button type="button" class="icon tools-up" id="reg-up" data-tip="Up one key" aria-label="Up one key">${svg('arrow-up')}</button>`
      + '<form class="fcombo tools-path" id="reg-go"><input id="reg-path" autocomplete="off" spellcheck="false" aria-label="Key"></form>'
      + `<button type="button" class="small" id="reg-new" aria-haspopup="menu">${svg('plus')}New${svg('chevron-down', 'chev')}</button>`
      + `<button type="button" class="small tools-acts" id="reg-acts" aria-haspopup="menu" disabled data-tip="Select values first">Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}</button></div>`
      + '<div class="tools-split"><nav class="tools-tree" id="reg-tree" aria-label="Keys"></nav><div class="reg-list" id="reg-list"></div></div><p class="tools-foot" id="reg-foot"></p>';
    draw();
    if (!st.got.has('')) load('').then(() => { if (!st.path) go('HKEY_LOCAL_MACHINE\\SOFTWARE'); });
    else if (st.path) load(st.path);
  };

  // --- The window for a value: its data by its type --------------------------------------------------------------------
  // fields: { title, lead, type, data, name (a box for the name, for a new value), button }. Answers { name, data } or null.
  const valueWindow = ({ title, lead, type, data, name = null, button = 'Save' }) => new Promise((done) => {
    const d = document.createElement('dialog');
    d.className = 'dialog tools-named reg-win';
    const number = NUMBERS.includes(type);
    const field = number
      ? `<div class="reg-num"><input class="ds-input" id="reg-data" autocomplete="off" spellcheck="false"><div class="seg" role="group" aria-label="Base"><button type="button" data-reg-base="16" aria-pressed="true">Hexadecimal</button><button type="button" data-reg-base="10" aria-pressed="false">Decimal</button></div></div>`
      : type === 'REG_MULTI_SZ' || type === 'REG_BINARY' ? `<textarea class="ds-input reg-area" id="reg-data" rows="${type === 'REG_BINARY' ? 4 : 6}" spellcheck="false"></textarea>`
        : '<input class="ds-input" id="reg-data" autocomplete="off" spellcheck="false">';
    d.innerHTML = `<h2>${esc(title)}</h2><p class="dialog-lead">${esc(lead)}</p>`
      + (name === null ? '' : '<div class="form-in"><label for="reg-name">Name</label><input class="ds-input" id="reg-name" autocomplete="off" spellcheck="false" maxlength="255"></div>')
      + `<div class="form-in"><label for="reg-data">${type === 'REG_MULTI_SZ' ? 'Value data, one per line' : type === 'REG_BINARY' ? 'Value data, in hexadecimal bytes' : 'Value data'}</label>${field}</div>`
      + `<p class="reg-keep">${svg('history')}The old value is kept in the activity log, and Undo in the toast puts it back.</p><p class="reg-err" hidden></p>`
      + `<div class="dialog-foot"><button type="button" data-reg-win="no">Cancel</button><button type="button" class="primary" data-reg-win="yes">${esc(button)}</button></div>`;
    document.body.append(d);
    const box = d.querySelector('#reg-data');
    const nameBox = d.querySelector('#reg-name');
    const err = d.querySelector('.reg-err');
    let base = 16;
    box.value = number ? BigInt(data || '0').toString(16) : data || '';
    if (nameBox) nameBox.value = name;
    let answer = null;
    const most = type === 'REG_DWORD' ? 0xFFFFFFFFn : 0xFFFFFFFFFFFFFFFFn;
    const read = () => {
      const raw = box.value.trim();
      if (number) {
        const t = raw.replace(/^0x/i, '');
        if (!(base === 16 ? /^[0-9a-f]{1,16}$/i : /^\d{1,20}$/).test(t)) return { bad: `Type a whole number in ${base === 16 ? 'hexadecimal' : 'decimal'}.` };
        const n = BigInt(base === 16 ? `0x${t}` : t);
        return n > most ? { bad: `The largest ${type === 'REG_DWORD' ? 'DWORD' : 'QWORD'} is ${most.toString()}.` } : { data: n.toString() };
      }
      if (type === 'REG_BINARY' && !/^([0-9a-f]{2}[\s,]*)*$/i.test(raw)) return { bad: 'Type bytes in hexadecimal, such as 0a 1f 00.' };
      return { data: type === 'REG_BINARY' ? raw.toLowerCase().split(/[\s,]+/).filter(Boolean).join(' ') : box.value };
    };
    const close = (yes) => {
      if (yes) {
        const r = read();
        const n = nameBox ? nameBox.value.trim() : null;
        if (nameBox && !n) r.bad = 'Type a name.';
        if (r.bad) { err.textContent = r.bad; err.hidden = false; return; }
        answer = { name: n, data: r.data };
      }
      d.close();
    };
    d.addEventListener('click', (e) => {
      const b = e.target.closest('[data-reg-win]');
      if (b) { close(b.dataset.regWin === 'yes'); return; }
      const to = e.target.closest('[data-reg-base]');
      if (!to || Number(to.dataset.regBase) === base) return;
      const r = read();
      base = Number(to.dataset.regBase);
      if (r.data !== undefined) box.value = BigInt(r.data).toString(base);
      d.querySelectorAll('[data-reg-base]').forEach((x) => x.setAttribute('aria-pressed', String(x === to)));
    });
    d.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.tagName === 'INPUT') { e.preventDefault(); close(true); } });
    d.addEventListener('close', () => { d.remove(); done(answer); });
    d.showModal();
    (nameBox || box).focus();
    (nameBox || box).select?.();
  });

  // --- Changes, each with Undo in its toast ------------------------------------------------------------------------------
  const glow = (key) => {
    st.flash = key;
    setTimeout(() => { if (st.flash === key) st.flash = ''; }, 1800);
  };
  const said = (bold, line, undo) => toast(bold, line, undo ? { action: { label: 'Undo', run: undo } } : {});
  const after = async (path) => { await load(path); };
  const setValue = async (path, name, type, data, fresh = false) => send(T.url('registry/set'), { path, name, type, data, fresh });
  const regDo = async (what, path, name, to = '') => send(T.url('registry/do'), { what, path, name, to });
  // Undo: the value as it was, or gone again when it was new.
  const putBack = (path, name, was) => async () => {
    try {
      if (was) await setValue(path, name, was.type, was.data);
      else await regDo('deletevalue', path, name);
      toast('The change was undone.', `${nameOf(name)} on ${pc()} is as it was. The activity log has both.`);
    } catch (e) {
      T.failed('Could not undo the change.', e);
    }
    after(path);
  };
  const edit = async (key) => {
    const v = values().find((x) => x.key === key);
    if (!v) return;
    const path = st.path;
    const got = await valueWindow({ title: `Edit ${nameOf(v.name)}`, lead: `${KIND[v.type] || v.type} (${v.type}) in ${path} on ${pc()}.`, type: KIND[v.type] ? v.type : 'REG_SZ', data: v.data ?? '' });
    if (!got) return;
    try {
      const r = await setValue(path, v.name, KIND[v.type] ? v.type : 'REG_SZ', got.data);
      glow(v.key);
      said(`${nameOf(v.name)} was changed`, `on ${pc()}.`, putBack(path, v.name, r.was));
    } catch (e) {
      T.failed(`Could not change ${nameOf(v.name)} on ${pc()}.`, e);
    }
    after(path);
  };
  const make = async (what) => {
    const path = st.path;
    if (what === 'key') {
      const name = await T.named('New key', `In ${path} on ${pc()}.`, 'New Key #1', 'Create');
      if (!name) return;
      try {
        await regDo('newkey', path, name);
        st.open.add(path);
        said(`${name} was created`, `in ${path}.`, async () => {
          try { await regDo('deletekey', path, name); toast('The change was undone.', `${name} is gone again.`); } catch (e) { T.failed('Could not undo the change.', e); }
          after(path);
        });
      } catch (e) {
        T.failed(`Could not create ${name} on ${pc()}.`, e);
      }
      after(path);
      return;
    }
    const got = await valueWindow({ title: `New ${KIND[what].toLowerCase()} value`, lead: `${what} in ${path} on ${pc()}.`, type: what, data: NUMBERS.includes(what) ? '0' : '', name: 'New Value #1', button: 'Create' });
    if (!got) return;
    try {
      await setValue(path, got.name, what, got.data, true);
      glow(got.name);
      said(`${got.name} was created`, `in ${path}.`, putBack(path, got.name, null));
    } catch (e) {
      T.failed(`Could not create ${got.name} on ${pc()}.`, e);
    }
    after(path);
  };
  const renameValue = async (key) => {
    const v = values().find((x) => x.key === key);
    const path = st.path;
    const to = v && v.name ? await T.named(`Rename ${v.name}`, `In ${path} on ${pc()}.`, v.name, 'Rename') : null;
    if (!to || to === v.name) return;
    try {
      await regDo('renamevalue', path, v.name, to);
      glow(to);
      said(`${v.name} was renamed`, `to ${to}.`, async () => {
        try { await regDo('renamevalue', path, to, v.name); toast('The change was undone.', `${to} is ${v.name} again.`); } catch (e) { T.failed('Could not undo the change.', e); }
        after(path);
      });
    } catch (e) {
      T.failed(`Could not rename ${v.name} on ${pc()}.`, e);
    }
    after(path);
  };
  const removeValues = (keys) => {
    const list = values().filter((v) => keys.includes(v.key) && v.data !== null);
    if (!list.length) return;
    const path = st.path;
    const one = list.length === 1;
    sure(one ? `Delete ${nameOf(list[0].name)}?` : `Delete ${list.length} values?`, `${one ? 'It is' : `${list.map((v) => nameOf(v.name)).join(', ')}. They are`} deleted from ${path} on ${pc()}. What is deleted is kept in the activity log, and Undo in the toast puts it back.`, 'Delete', async () => {
      const gone = [];
      for (const v of list) {
        try {
          const r = await regDo('deletevalue', path, v.name);
          gone.push([v.name, r.was]);
        } catch (e) {
          T.failed(`Could not delete ${nameOf(v.name)} on ${pc()}.`, e);
          if (e.cancelled) break;
        }
      }
      st.picked.clear();
      if (gone.length) {
        said(gone.length === 1 ? `${nameOf(gone[0][0])} was deleted` : `${gone.length} values were deleted`, `from ${path} on ${pc()}.`, async () => {
          try {
            for (const [name, was] of gone) await setValue(path, name, was.type, was.data);
            toast('The change was undone.', 'What was deleted is back.');
          } catch (e) {
            T.failed('Could not undo the change.', e);
          }
          after(path);
        });
      }
      after(path);
    });
  };
  const renameKey = async (key) => {
    const [path, name] = [up(key), key.split('\\').pop()];
    const to = await T.named(`Rename ${name}`, `In ${path} on ${pc()}.`, name, 'Rename');
    if (!to || to === name) return;
    try {
      await regDo('renamekey', path, name, to);
      const was = st.path;
      if (was === key || was.startsWith(`${key}\\`)) st.path = join(path, to) + was.slice(key.length);
      st.open.add(join(path, to));
      said(`${name} was renamed`, `to ${to}.`, async () => {
        try { await regDo('renamekey', path, to, name); toast('The change was undone.', `${to} is ${name} again.`); } catch (e) { T.failed('Could not undo the change.', e); }
        after(path);
      });
    } catch (e) {
      T.failed(`Could not rename ${name} on ${pc()}.`, e);
    }
    after(path);
    if (st.path !== path) after(st.path);
  };
  const removeKey = (key) => {
    const [path, name] = [up(key), key.split('\\').pop()];
    sure(`Delete ${name}?`, `The key, its subkeys and their values are deleted from ${pc()}. A copy is kept, and Undo in the toast puts it back.`, 'Delete', async () => {
      try {
        const r = await regDo('deletekey', path, name);
        if (st.path === key || st.path.startsWith(`${key}\\`)) st.path = path;
        said(`${name} was deleted`, `from ${path} on ${pc()}.`, r.kept ? async () => {
          try { await send(T.url('registry/import'), { text: r.kept }); toast('The change was undone.', `${name} is back, with everything in it.`); } catch (e) { T.failed('Could not undo the change.', e); }
          after(path);
        } : null);
      } catch (e) {
        T.failed(`Could not delete ${name} on ${pc()}.`, e);
      }
      after(path);
    });
  };
  const exportKey = async (key) => {
    try {
      const res = await fetch(T.url(`registry/export?path=${encodeURIComponent(key)}`));
      if (!res.ok) {
        const j = await res.json().catch(() => ({}));
        throw new Error(j.error || res.statusText);
      }
      const href = URL.createObjectURL(await res.blob());
      const a = document.createElement('a');
      a.href = href;
      a.download = `${key.split('\\').pop()}.reg`;
      document.body.append(a);
      a.click();
      a.remove();
      setTimeout(() => URL.revokeObjectURL(href), 60000);
      toast(`${key.split('\\').pop()}.reg was downloaded`, `from ${pc()}.`);
    } catch (e) {
      T.failed(`Could not export ${key.split('\\').pop()}.`, e);
    }
  };
  const copyText = async (text, what) => {
    try {
      await navigator.clipboard.writeText(text);
      toast(`Copied ${what}.`);
    } catch {
      toast(`Your browser did not let the page copy ${what}.`, text, { tone: 'warn' });
    }
  };
  const keyMenu = (button, key) => {
    const hive = !key.includes('\\');
    const secret = /^HKEY_LOCAL_MACHINE\\(SAM|SECURITY)(\\|$)/i.test(key);
    R.actions.open(button, {
      items: secret ? [{ act: 'copy', label: 'Copy path' }] : [{ act: 'open', label: 'Open' }, { act: 'new', label: 'New key…', disabled: !canNew(key) }, { act: 'rename', label: 'Rename…', disabled: hive },
        { act: 'export', label: 'Export', disabled: hive }, { act: 'copy', label: 'Copy path' }, { act: 'delete', label: 'Delete…', danger: true, disabled: hive }],
      pick: async (act) => {
        if (act === 'open') go(key);
        else if (act === 'new') { await go(key); make('key'); }
        else if (act === 'rename') renameKey(key);
        else if (act === 'export') exportKey(key);
        else if (act === 'copy') copyText(key, 'the path');
        else removeKey(key);
      },
    });
  };
  const valueMenu = (button, keys) => {
    const list = values().filter((v) => keys.includes(v.key));
    const one = list.length === 1 ? list[0] : null;
    R.actions.open(button, {
      items: [...(one ? [{ act: 'edit', label: 'Edit…' }, { act: 'rename', label: 'Rename…', disabled: !one.name }] : []), { act: 'copy', label: one ? 'Copy data' : 'Copy names and data', disabled: list.every((v) => v.data === null) },
        { act: 'delete', label: one ? 'Delete…' : `Delete ${list.length} values…`, danger: true, disabled: list.every((v) => v.data === null) }],
      pick: (act) => {
        if (act === 'edit') edit(one.key);
        else if (act === 'rename') renameValue(one.key);
        else if (act === 'copy') copyText(one ? shownData(one) : list.map((v) => `${nameOf(v.name)} = ${shownData(v)}`).join('\n'), one ? 'the data' : 'the values');
        else removeValues(list.map((v) => v.key));
      },
    });
  };

  // --- Clicks and typing ---------------------------------------------------------------------------------------------
  panel.el.addEventListener('click', async (e) => {
    if (!shown()) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    const twist = on('data-reg-twist');
    if (twist) {
      const key = twist.dataset.regTwist;
      if (st.open.has(key)) st.open.delete(key);
      else {
        st.open.add(key);
        if (!st.got.has(key)) await load(key);
      }
      draw();
      return;
    }
    const kmore = on('data-reg-kmore');
    if (kmore) { keyMenu(kmore, kmore.dataset.regKmore); return; }
    const to = on('data-reg-go');
    if (to) {
      const key = to.dataset.regGo;
      if (/^HKEY_LOCAL_MACHINE\\(SAM|SECURITY)$/i.test(key)) { toast(`${key.split('\\').pop()} is not opened.`, `It holds the password hashes of the accounts on ${pc()}.`, { tone: 'warn' }); return; }
      go(key);
      return;
    }
    const editing = on('data-reg-edit');
    if (editing) { edit(editing.dataset.regEdit); return; }
    const grid = $('reg-grid');
    if (grid?.contains(e.target)) {
      const ticked = R.grid.tick(e, grid, 'regPick', st.picked);
      if (ticked !== null) { if (ticked) drawPicked(); return; }
      const more = on('data-reg-more');
      if (more) { valueMenu(more, [more.dataset.regMore]); return; }
      const row = on('data-reg-row');
      if (row && !e.target.closest('button, a, input')) {
        const k = row.dataset.regRow;
        if (!values().find((v) => v.key === k && v.data !== null)) return;
        if (st.picked.has(k)) st.picked.delete(k);
        else st.picked.add(k);
        drawPicked();
      }
      return;
    }
    if (e.target.closest('#reg-acts')) { valueMenu($('reg-acts'), [...st.picked]); return; }
    if (e.target.closest('#reg-up')) { go(up(st.path)); return; }
    if (e.target.closest('#reg-new')) R.actions.open($('reg-new'), { items: NEW.map(([act, label]) => ({ act, label: `${label}…` })), pick: (what) => make(what) });
  });
  panel.el.addEventListener('focusin', (e) => { if (e.target.id === 'reg-path') st.typing = true; });
  panel.el.addEventListener('focusout', (e) => { if (e.target.id === 'reg-path') st.typing = false; });
  panel.el.addEventListener('submit', async (e) => {
    if (e.target.id !== 'reg-go') return;
    e.preventDefault();
    const key = await typed($('reg-path').value);
    $('reg-path').blur();
    if (key === null) return;
    if (/^HKEY_LOCAL_MACHINE\\(SAM|SECURITY)(\\|$)/i.test(key)) { toast(`${key.split('\\')[1]} is not opened.`, `It holds the password hashes of the accounts on ${pc()}.`, { tone: 'warn' }); return; }
    go(key);
  });

  T.add({ id: ID, name: 'Registry', icon: 'key', perm: 'seats.registry', before: 'events', mount, reset: () => { st = fresh(); } });
})();
