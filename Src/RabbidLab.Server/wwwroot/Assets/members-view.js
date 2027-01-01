// the window that shows who is in a group, or which groups somebody is in. Adding and removing have windows of their own, that open over it
(() => {
  const R = window.RabbidLab;
  const { $, badge, count, esc, say, svg } = R;
  const { directory } = R;
  const { who, showIn, undoAction } = R.directoryChanges;
  const { keyOf, named, readItems, read, linkedTo, cutNote, makeList, matches, titleOf, factsOf, change, move } = R.members;

  const dialog = $('viewm-dialog');
  const find = $('viewm-find');
  const card = $('viewm-card');

  const WORDS = {
    members: { add: 'Add members', remove: 'Remove members', find: 'Find a member', none: 'No members.' },
    groups: { add: 'Add to groups', remove: 'Remove from groups', find: 'Find a group', none: 'Not a member of any groups.' },
  };

  let view = null; // { subject: { page, rows, isMembers }, from: the view it was opened from }
  let items = null; // null while they're being read
  let picked = new Set();

  const words = () => (view.subject.isMembers ? WORDS.members : WORDS.groups);
  const itemsOf = (keys) => items.filter((item) => keys.has(keyOf(item)));

  // --- the foot: what was done, with its Undo. When the window closes that goes on as a message of the page ---
  let said = null;

  function clear() {
    said = null;
    $('viewm-said').innerHTML = '';
  }

  function tell(title, text = '', { tone = '', action = null } = {}) {
    said = { title, text, tone, action };
    $('viewm-said').innerHTML = `
      <b>${esc(title)}</b>
      <span>${esc(text)}</span>
      ${action ? `<button type="button" class="word-link" data-viewm-undo>${esc(action.label)}</button>` : ''}`;
  }

  function closed() {
    showIn();
    if (said?.action) {
      const { title, text, tone, action } = said;
      R.toast(title, text, { tone, action: undoAction(action.changes, { host: $('dir-lib') }) });
    }
    clear();
  }

  // --- drawing ---
  const list = makeList($('viewm-table'), {
    part: 'view',
    subject: () => view.subject,
    items: () => (items || []).filter(matches(find.value)),
    picked: () => picked,
    empty: () => (items?.length ? 'Nothing matches.' : words().none),
    loading: () => !items,
    changed: draw,
    open: openItem,
  });

  function draw() {
    R.grid.actions($('viewm-act'), picked.size, `Select ${view.subject.isMembers ? 'members' : 'groups'} first`);
    $('viewm-remove').disabled = !items?.length;
    list.grid.tools($('viewm-tools'), $('viewm-rows'));
    list.draw();
  }

  function drawHead() {
    const { subject, from } = view;
    const [row] = subject.rows;
    const isPrivileged = subject.rows.length === 1 && row.protected;
    const canChange = R.has('ad.groups');
    $('viewm-back').hidden = !from;
    $('viewm-back').lastElementChild.textContent = from ? `Back to ${titleOf(from.subject)}` : '';
    $('viewm-title').innerHTML = esc(titleOf(subject)) + (isPrivileged ? badge('Privileged', 'amber') : '');
    $('viewm-lead').textContent = factsOf(subject);
    $('viewm-add').hidden = !canChange;
    $('viewm-remove').hidden = !canChange;
    $('viewm-add').innerHTML = svg('user-plus') + words().add;
    $('viewm-remove').innerHTML = svg('user-minus') + words().remove;
    find.placeholder = words().find;
    find.setAttribute('aria-label', words().find);
  }

  // --- reading ---
  async function load() {
    const wanted = view;
    const { page, rows, isMembers } = wanted.subject;
    const keys = new Set(rows.map(keyOf));
    let answer = null;
    let problem = '';
    try {
      // the list they're from can be a new one by now
      const now = (await readItems([page])).filter((item) => keys.has(keyOf(item))).map((item) => item.row);
      answer = { rows: now, ...await read({ rows: now, isMembers }) };
    } catch (error) {
      problem = error.message;
    }
    // closed, or showing something else while this was read
    if (!dialog.open || view !== wanted) {
      return;
    }

    say('viewm-problem', problem);
    if (answer && !answer.rows.length) {
      dialog.close();
      return;
    }
    if (answer) {
      wanted.subject.rows = answer.rows;
    }
    items = answer?.items || items || [];
    picked = picked.intersection(new Set(items.map(keyOf)));
    $('viewm-note').hidden = !answer?.isCut;
    draw();
  }

  // members come from AD every time, but somebody's groups come with the list that person is in
  async function readAgain() {
    const { page, isMembers } = view.subject;
    if (!isMembers && page === directory.open.page) {
      await directory.reload();
    } else if (!isMembers) {
      delete directory.lists[page];
    }
    await load();
  }

  function show(wanted) {
    view = wanted;
    items = null;
    picked = new Set();
    find.value = '';
    $('viewm-note').hidden = true;
    say('viewm-problem', '');
    clear();
    drawHead();
    draw();
    load();
    find.focus();
  }

  function open(page, rows, isMembers) {
    showIn({ host: card, tell, clear });
    dialog.showModal();
    show({ subject: { page, rows, isMembers }, from: null });
  }

  // a group shows who is in it, anybody else shows their groups
  const canOpen = (item) => Boolean(item.row.dn);

  function openItem(item) {
    if (canOpen(item)) {
      const isMembers = item.kind === 'group';
      show({ subject: { page: directory.KIND_PAGES[item.kind], rows: [item.row], isMembers }, from: view });
    }
  }

  // --- what its menu does ---
  async function otherGroups(but) {
    const out = new Set(but.map(keyOf));
    const groups = await readItems(['groups']);
    return { things: groups.filter((group) => !out.has(keyOf(group))), there: [], note: cutNote(['groups']) };
  }

  function pickGroups(some, { title, lead, button, pick }) {
    R.placePicker.openMany({
      title,
      lead,
      kinds: ['group'],
      button,
      answer: otherGroups([...view.subject.rows, ...some]),
      pick: (groups) => pick(groups.map((group) => group.row)),
    });
  }

  function addToOthers(some) {
    pickGroups(some, {
      title: `Add ${named(some, 'member')} to other groups`,
      lead: `They stay in ${who('groups', view.subject.rows)} too.`,
      button: (number) => (number ? `Add to ${count(number, 'group')}` : 'Add to groups'),
      pick: (rows) => change({ page: 'groups', rows, isMembers: true }, linkedTo(some, rows, true), true),
    });
  }

  function moveToOthers(some) {
    pickGroups(some, {
      title: `Move ${named(some, 'member')} to other groups`,
      lead: `They are added to the groups you tick and removed from ${who('groups', view.subject.rows)}.`,
      button: (number) => (number ? `Move to ${count(number, 'group')}` : 'Move'),
      pick: (rows) => move(view.subject, some, rows),
    });
  }

  const DO = {
    remove: (some) => change(view.subject, some, false),
    move: moveToOthers,
    into: addToOthers,
    members: (some) => R.members.openAdd('groups', some.map((item) => item.row), true),
    open: ([item]) => openItem(item),
    copy: (some) => R.copyText(some.map((item) => item.name).join('\r\n'), count(some.length, 'name'), '', tell),
    export: (some) => list.grid.csv(some, titleOf(view.subject)),
  };

  // Remove has a button of its own, so only a right-click has it in its menu
  function openMenu(place, keys) {
    const { page, rows, isMembers } = view.subject;
    const some = itemsOf(keys);
    const [first] = some;
    const canChange = R.has('ad.groups');
    const name = who(page, rows);
    const removeLabel = isMembers ? `Remove from ${name}` : `Remove ${name} from ${named(some, 'group')}`;
    const toOthers = isMembers
      ? [{ act: 'move', label: 'Move to other groups…' }, { act: 'into', label: 'Add to other groups…' }]
      : [{ act: 'members', label: 'Add other members…' }];
    R.actions.open(place, {
      items: [
        ...(canChange && place.row ? [{ act: 'remove', label: removeLabel }] : []),
        ...(canChange ? toOthers : []),
        '-',
        {
          act: 'open',
          label: first.kind === 'group' ? 'View members' : 'View groups',
          disabled: some.length > 1 || !canOpen(first),
        },
        { act: 'copy', label: 'Copy names' },
        { act: 'export', label: 'Export to CSV' },
      ],
      pick: (act) => DO[act](some),
    });
  }

  // --- the window's own controls ---
  $('viewm-add').addEventListener('click', () => {
    const { page, rows, isMembers } = view.subject;
    R.members.openAdd(page, rows, isMembers);
  });
  $('viewm-remove').addEventListener('click', () => {
    const { page, rows, isMembers } = view.subject;
    R.members.openRemove(page, rows, isMembers, picked);
  });
  $('viewm-act').addEventListener('click', () => openMenu($('viewm-act'), picked));
  R.grid.rightClick($('viewm-table'), 'member', () => picked, openMenu);

  $('viewm-refresh').addEventListener('click', () => R.refresh($('viewm-refresh'), card, 'Refreshing…', readAgain));
  $('viewm-export').addEventListener('click', () => DO.export(picked.size ? itemsOf(picked) : items || []));
  $('viewm-back').addEventListener('click', () => show(view.from));
  $('viewm-done').addEventListener('click', () => dialog.close());
  $('viewm-said').addEventListener('click', (event) => {
    if (event.target.closest('[data-viewm-undo]')) {
      said.action.run();
    }
  });
  find.addEventListener('input', draw);
  dialog.addEventListener('close', closed);

  // something was changed in a window over this one, or undone
  document.addEventListener('rabbidlab:members', () => {
    if (dialog.open) {
      load();
    }
  });
  document.addEventListener('rabbidlab:undone', () => {
    if (dialog.open) {
      readAgain();
    }
  });

  R.members.openView = open;
})();
