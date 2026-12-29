// Tools, Registry: keys and values, and every change can be undone
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, toast, sure } = R;
  const { TYPES, isNumber, dataText, askValue } = T.registry;

  const RECORDED = 'Read as SYSTEM. Every change is recorded in the activity log with the old value.';
  const HIVES = {
    HKLM: 'HKEY_LOCAL_MACHINE',
    HKCR: 'HKEY_CLASSES_ROOT',
    HKU: 'HKEY_USERS',
    HKCC: 'HKEY_CURRENT_CONFIG',
  };
  const NEW_ITEMS = [
    { act: 'key', label: 'Key…' },
    { act: 'REG_SZ', label: 'String value…' },
    { act: 'REG_EXPAND_SZ', label: 'Expandable string value…' },
    { act: 'REG_DWORD', label: 'DWORD (32-bit) value…' },
    { act: 'REG_QWORD', label: 'QWORD (64-bit) value…' },
    { act: 'REG_MULTI_SZ', label: 'Multi-string value…' },
    { act: 'REG_BINARY', label: 'Binary value…' },
  ];

  // password hashes, the client won't read them either
  const LOCKED = /^HKEY_LOCAL_MACHINE\\(SAM|SECURITY)(\\|$)/i;

  let glowing = null;

  const joinKey = (key, name) => (key ? `${key}\\${name}` : name);
  const parentOf = (key) => key.slice(0, Math.max(key.lastIndexOf('\\'), 0));
  const nameOf = (key) => key.slice(key.lastIndexOf('\\') + 1);
  const isInside = (key, outer) => key === outer || key.startsWith(`${outer}\\`);

  // regedit doesn't let you put anything right under these either
  function canAddTo(key) {
    return key.includes('\\') || key === HIVES.HKCR || key === HIVES.HKCC;
  }

  // --- the list ---
  // (Default) is always there, set or not. the real name of a value is its id
  function valuesHere() {
    const answer = tree.answerFor(tree.path());
    if (!answer || !tree.path()) {
      return [];
    }

    const values = answer.values.map((value) => ({ ...value, id: value.name, name: value.name || '(Default)' }));
    if (!values.some((value) => value.id === '')) {
      values.unshift({ id: '', name: '(Default)', type: 'REG_SZ', data: null });
    }
    return values;
  }

  const isSet = (value) => value.data !== null;

  function nameCell(value) {
    const isText = !isNumber(value.type) && value.type !== 'REG_BINARY';
    return `
      <button type="button" class="reg-name" data-value="${esc(value.id)}">
        <span class="reg-ic${isText ? '' : ' n'}" aria-hidden="true">${isText ? 'ab' : '01'}</span>
        <b class="ell">${esc(value.name)}</b>
      </button>`;
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 180,
      fixed: true,
      // (Default) first
      get: (value) => (value.id ? `1${value.id.toLowerCase()}` : '0'),
      text: (value) => value.name,
      cell: nameCell,
    },
    {
      key: 'type',
      label: 'Type',
      w: 110,
      on: true,
      get: (value) => value.type,
      cell: (value) => `<span class="reg-type">${esc(value.type)}</span>`,
    },
    {
      key: 'data',
      label: 'Data',
      w: 230,
      on: true,
      get: dataText,
      cell: (value) => `<span class="reg-data${isSet(value) ? '' : ' unset'} ell">${esc(dataText(value))}</span>`,
    },
  ];

  const table = T.rowList({
    key: 'registry',
    noun: 'values',
    sort: { key: 'name', dir: 1 },
    columns: COLUMNS,
    empty: 'This key has no values.',
    rows: valuesHere,
    redraw: () => tree.draw(),
    openMenu: openValueMenu,
    canTick: isSet,
    attributes: (value) => (value.id === glowing ? ' data-flash' : ''),
  });

  // --- the tree ---
  function branchesOf(path, answer) {
    return answer.keys.map((key) => {
      const icon = key.who ? 'user' : 'folder';
      return {
        path: joinKey(path, key.name),
        // a SID says nothing, so it goes in the hint
        label: key.who || key.name,
        tip: key.who ? key.name : '',
        icon: key.secret ? 'lock' : icon,
        isDim: key.secret,
        isEmpty: key.secret || key.keys === 0,
      };
    });
  }

  function draw(path) {
    $('reg-new').disabled = !canAddTo(path);
    if (path) {
      table.draw(valuesHere());
    } else {
      $('tools-list').innerHTML = `
        <p class="dw-how reg-pick">Choose a key in the tree, or type its path above, such as HKLM\\SOFTWARE.</p>`;
    }
  }

  function foot(answer) {
    if (!answer) {
      return RECORDED;
    }
    const most = answer.more ? ' (the first 2,000)' : '';
    return `${R.count(answer.keys.length, 'key')}, ${R.count(answer.values.length, 'value')}${most}. ${RECORDED}`;
  }

  function isLocked(key) {
    if (!LOCKED.test(key)) {
      return false;
    }
    const lead = `It holds the password hashes of the accounts on ${T.computer().name}.`;
    toast(`${key.split('\\')[1]} is not opened.`, lead, { tone: 'warn' });
    return true;
  }

  // HKLM\..., Computer\HKEY_..., or HKCU for whoever is signed in. null when there's nothing to open
  async function pathFrom(typed) {
    const [first = '', ...rest] = typed.replace(/^\\*computer(\\|$)/i, '').split('\\').filter(Boolean);
    const short = first.toUpperCase();

    if (short === 'HKCU' || short === 'HKEY_CURRENT_USER') {
      const hive = await signedInHive();
      return hive && [hive, ...rest].join('\\');
    }

    const key = [HIVES[short] || first, ...rest].join('\\');
    return isLocked(key) ? null : key;
  }

  async function signedInHive() {
    const computer = T.computer();
    const answer = tree.answerFor(HIVES.HKU) || await tree.load(HIVES.HKU);
    const [user = ''] = computer.users();
    const hive = answer?.keys.find((key) => user && R.sameText(key.who, user) && !key.name.endsWith('_Classes'));
    if (!hive) {
      toast(`Nobody is signed in to ${computer.name}, so there is no HKEY_CURRENT_USER to open.`, '', { tone: 'warn' });
      return null;
    }
    return joinKey(HIVES.HKU, hive.name);
  }

  const tree = T.addTree({
    id: 'registry',
    name: 'Registry',
    icon: 'key',
    permission: 'seats.registry',
    root: 'Computer',
    upLabel: 'Up one key',
    pathLabel: 'Key',
    treeLabel: 'Keys',
    buttons: `
      <button type="button" class="small" id="reg-new" aria-haspopup="menu" disabled>
        ${svg('plus')}New${svg('chevron-down', 'chev')}
      </button>
      ${table.button}`,
    parentOf,
    branchesOf,
    pathFrom,
    isLocked,
    startAt: () => `${HIVES.HKLM}\\SOFTWARE`,
    foot,
    draw,
    openTreeMenu,
    opened: () => table.clear(),
    reset: () => {
      glowing = null;
    },
    mounted: (pane) => {
      table.mount(pane);
      pane.addEventListener('click', clicked);
    },
  });

  // --- changing something ---
  function setValue(computer, key, { name, type, data, fresh = false }) {
    return computer.send('registry/set', { path: key, name, type, data, fresh });
  }

  function changeKey(computer, what, key, name, to = '') {
    return computer.send('registry/do', { what, path: key, name, to });
  }

  // work does it and gives { title, line, undo, undone }. undo is left out when it can't be put back
  async function change(key, problem, work) {
    const computer = T.computer();
    try {
      const { title, line, undo, undone } = await work(computer);
      const action = { label: 'Undo', run: () => undoChange(computer, key, undo, undone) };
      toast(title, line, undo ? { action } : {});
    } catch (error) {
      T.failed(`${problem} on ${computer.name}.`, error);
    }
    tree.reload(computer, key);
  }

  async function undoChange(computer, key, undo, undone) {
    try {
      await undo();
      toast('The change was undone.', undone);
    } catch (error) {
      T.failed('Could not undo the change.', error);
    }
    tree.reload(computer, key);
  }

  function glow(name) {
    glowing = name;
    setTimeout(() => {
      glowing = glowing === name ? null : glowing;
    }, 1800);
  }

  // --- values ---
  async function editValue(value) {
    const key = tree.path();
    // a type we don't know is saved as a string, same as before
    const type = value.type in TYPES ? value.type : 'REG_SZ';
    const typed = await askValue({
      title: `Edit ${value.name}`,
      lead: `${TYPES[value.type] || value.type} (${value.type}) in ${key} on ${T.computer().name}.`,
      type,
      data: value.data || '',
      button: 'Save',
    });
    if (!typed) {
      return;
    }

    change(key, `Could not change ${value.name}`, async (computer) => {
      const { was } = await setValue(computer, key, { name: value.id, type, data: typed.data });
      glow(value.id);
      return {
        title: `${value.name} was changed`,
        line: `on ${computer.name}.`,
        undo: () => (was
          ? setValue(computer, key, { ...was, name: value.id })
          : changeKey(computer, 'deletevalue', key, value.id)),
        undone: `${value.name} on ${computer.name} is as it was. The activity log has both.`,
      };
    });
  }

  async function addValue(type) {
    const key = tree.path();
    const kind = isNumber(type) ? TYPES[type] : TYPES[type].toLowerCase();
    const typed = await askValue({
      title: `New ${kind} value`,
      lead: `${type} in ${key} on ${T.computer().name}.`,
      type,
      data: isNumber(type) ? '0' : '',
      name: 'New Value #1',
      button: 'Create',
    });
    if (!typed) {
      return;
    }

    change(key, `Could not create ${typed.name}`, async (computer) => {
      await setValue(computer, key, { ...typed, type, fresh: true });
      glow(typed.name);
      return {
        title: `${typed.name} was created`,
        line: `in ${key}.`,
        undo: () => changeKey(computer, 'deletevalue', key, typed.name),
        undone: `${typed.name} is gone again.`,
      };
    });
  }

  async function renameValue(value) {
    const key = tree.path();
    const name = await T.askName({
      title: `Rename ${value.name}`,
      lead: `In ${key} on ${T.computer().name}.`,
      name: value.name,
      button: 'Rename',
    });
    if (!name || name === value.name) {
      return;
    }

    change(key, `Could not rename ${value.name}`, async (computer) => {
      await changeKey(computer, 'renamevalue', key, value.name, name);
      glow(name);
      return {
        title: `${value.name} was renamed`,
        line: `to ${name}.`,
        undo: () => changeKey(computer, 'renamevalue', key, name, value.name),
        undone: `${name} is ${value.name} again.`,
      };
    });
  }

  function askDeleteValues(values) {
    const computer = T.computer();
    const key = tree.path();
    const only = values.length === 1 ? values[0].name : '';
    const title = `Delete ${only || `${values.length.toLocaleString()} values`}?`;
    const lead = `${only ? 'It is' : `${T.firstNames(values)}. They are`} deleted from ${key} on ${computer.name}. `
      + 'What is deleted is kept in the activity log, and Undo in the toast puts it back.';

    sure(title, lead, 'Delete', () => deleteValues(computer, key, values));
  }

  async function deleteValues(computer, key, values) {
    const deleted = [];
    const { problem } = await R.sendEach(values, async (value) => {
      const { was } = await changeKey(computer, 'deletevalue', key, value.id);
      deleted.push({ ...was, name: value.id, label: value.name });
    });

    async function putBack() {
      for (const value of deleted) {
        await setValue(computer, key, value);
      }
    }

    if (deleted.length) {
      const what = deleted.length === 1 ? `${deleted[0].label} was` : `${deleted.length.toLocaleString()} values were`;
      const run = () => undoChange(computer, key, putBack, 'What was deleted is back.');
      toast(`${what} deleted`, `from ${key} on ${computer.name}.`, { action: { label: 'Undo', run } });
    }
    if (problem) {
      const left = R.many(values.length - deleted.length, 'value');
      toast(`Could not delete ${values.length === 1 ? values[0].name : left} on ${computer.name}.`, problem, { tone: 'warn' });
    }

    if (computer.isOpen()) {
      table.clear();
    }
    tree.reload(computer, key);
  }

  // --- keys ---
  async function addKey(parent) {
    const name = await T.askName({
      title: 'New key',
      lead: `In ${parent} on ${T.computer().name}.`,
      name: 'New Key #1',
      button: 'Create',
    });
    if (!name) {
      return;
    }

    change(parent, `Could not create ${name}`, async (computer) => {
      await changeKey(computer, 'newkey', parent, name);
      return {
        title: `${name} was created`,
        line: `in ${parent}.`,
        undo: () => changeKey(computer, 'deletekey', parent, name),
        undone: `${name} is gone again.`,
      };
    });
  }

  async function renameKey(key) {
    const parent = parentOf(key);
    const old = nameOf(key);
    const name = await T.askName({
      title: `Rename ${old}`,
      lead: `In ${parent} on ${T.computer().name}.`,
      name: old,
      button: 'Rename',
    });
    if (!name || name === old) {
      return;
    }

    change(parent, `Could not rename ${old}`, async (computer) => {
      await changeKey(computer, 'renamekey', parent, old, name);
      moveAlong(computer, key, joinKey(parent, name));
      return {
        title: `${old} was renamed`,
        line: `to ${name}.`,
        undo: async () => {
          await changeKey(computer, 'renamekey', parent, name, old);
          moveAlong(computer, joinKey(parent, name), key);
        },
        undone: `${name} is ${old} again.`,
      };
    });
  }

  // the open key was in the one that got a new name
  function moveAlong(computer, from, to) {
    const open = tree.path();
    if (computer.isOpen() && isInside(open, from)) {
      tree.open(to + open.slice(from.length));
    }
  }

  function askDeleteKey(key) {
    const parent = parentOf(key);
    const name = nameOf(key);
    const lead = `The key, its subkeys and their values are deleted from ${T.computer().name}. `
      + 'A copy is kept, and Undo in the toast puts it back.';

    sure(`Delete ${name}?`, lead, 'Delete', () => change(parent, `Could not delete ${name}`, async (computer) => {
      const { kept } = await changeKey(computer, 'deletekey', parent, name);
      if (computer.isOpen() && isInside(tree.path(), key)) {
        tree.open(parent);
      }
      return {
        title: `${name} was deleted`,
        line: `from ${parent} on ${computer.name}.`,
        // too big to keep, then there's no way back
        undo: kept && (() => computer.send('registry/import', { text: kept })),
        undone: `${name} is back, with everything in it.`,
      };
    }));
  }

  async function exportKey(key) {
    const computer = T.computer();
    const file = `${nameOf(key)}.reg`;
    try {
      const response = await fetch(computer.url(`registry/export?path=${encodeURIComponent(key)}`), { headers: R.previewHeaders });
      if (!response.ok) {
        const answer = await response.json().catch(() => ({}));
        throw new Error(answer.error || `Server returned HTTP ${response.status}.`);
      }
      R.saveFile(file, [await response.blob()]);
      toast(`${file} was downloaded`, `from ${computer.name}.`);
    } catch (error) {
      T.failed(`Could not export ${nameOf(key)}.`, error);
    }
  }

  // --- menus and clicks ---
  function openTreeMenu(button, key) {
    const isHive = !key.includes('\\');
    R.actions.open(button, {
      items: [
        { act: 'open', label: 'Open' },
        { act: 'new', label: 'New key…', disabled: !canAddTo(key) },
        { act: 'rename', label: 'Rename…', disabled: isHive },
        { act: 'export', label: 'Export', disabled: isHive },
        { act: 'copy', label: 'Copy path' },
        { act: 'delete', label: 'Delete…', danger: true, disabled: isHive },
      ],
      pick: (act) => {
        if (act === 'open') {
          tree.open(key);
        } else if (act === 'new') {
          tree.open(key);
          addKey(key);
        } else if (act === 'rename') {
          renameKey(key);
        } else if (act === 'export') {
          exportKey(key);
        } else if (act === 'copy') {
          R.copyText(key, 'the path');
        } else {
          askDeleteKey(key);
        }
      },
    });
  }

  function openValueMenu(button, values) {
    const only = values.length === 1 ? values[0] : null;
    const isUnset = !values.some(isSet);
    const deleteLabel = only ? 'Delete…' : `Delete ${values.length.toLocaleString()} values…`;

    R.actions.open(button, {
      items: [
        ...(only ? [
          { act: 'edit', label: 'Edit…' },
          { act: 'rename', label: 'Rename…', disabled: !only.id },
        ] : []),
        { act: 'copy', label: only ? 'Copy data' : 'Copy names and data', disabled: isUnset },
        { act: 'delete', label: deleteLabel, danger: true, disabled: isUnset },
      ],
      pick: (act) => {
        if (act === 'edit') {
          editValue(only);
        } else if (act === 'rename') {
          renameValue(only);
        } else if (act === 'copy' && only) {
          R.copyText(dataText(only), 'the data');
        } else if (act === 'copy') {
          R.copyText(values.map((value) => `${value.name} = ${dataText(value)}`).join('\n'), 'the values');
        } else {
          askDeleteValues(values);
        }
      },
    });
  }

  function clicked(event) {
    const name = event.target.closest('[data-value]');
    if (name) {
      editValue(valuesHere().find((value) => value.id === name.dataset.value));
      return;
    }

    const button = event.target.closest('#reg-new');
    if (button) {
      R.actions.open(button, {
        items: NEW_ITEMS,
        pick: (type) => (type === 'key' ? addKey(tree.path()) : addValue(type)),
      });
    }
  }
})();
