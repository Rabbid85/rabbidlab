// the window that removes members from groups, or somebody from groups. The left has everybody in it, the right who will go
(() => {
  const R = window.RabbidLab;
  const { $, count, say } = R;
  const { who } = R.directoryChanges;
  const { keyOf, read, makeList, matches, factsOf, change } = R.members;

  const dialog = $('remm-dialog');
  const find = $('remm-find');

  const WORDS = {
    members: {
      title: (name) => `Remove members from ${name}`,
      left: 'Members',
      right: 'Will be removed',
      button: (number) => (number ? `Remove ${count(number, 'member')}` : 'Remove members'),
      find: 'Find a member',
      none: 'No members.',
      empty: 'Tick somebody at the left.',
    },
    groups: {
      title: (name) => `Remove ${name} from groups`,
      left: 'Member of',
      right: 'Will be removed from',
      button: (number) => (number ? `Remove from ${count(number, 'group')}` : 'Remove from groups'),
      find: 'Find a group',
      none: 'Not a member of any groups.',
      empty: 'Tick a group at the left.',
    },
  };

  let subject = null; // { page, rows, isMembers }
  let words = null;
  let items = null; // null while they're being read
  let picked = new Set();

  const pickedItems = () => (items || []).filter((item) => picked.has(keyOf(item)));
  const shared = { subject: () => subject, picked: () => picked, changed: draw };

  const everybody = makeList($('remm-table'), {
    ...shared,
    part: 'remove',
    items: () => (items || []).filter(matches(find.value)),
    empty: () => (items?.length ? 'Nothing matches.' : words.none),
    loading: () => !items,
  });

  const removed = makeList($('remm-picked'), {
    ...shared,
    part: 'picked',
    items: pickedItems,
    empty: () => words.empty,
    loading: () => false,
  });

  function draw() {
    const number = picked.size;
    $('remm-total').textContent = items ? items.length.toLocaleString() : '';
    $('remm-number').textContent = number ? number.toLocaleString() : '';
    $('remm-clear').hidden = !number;
    $('remm-paste').disabled = !items?.length;
    $('remm-use').disabled = !number;
    $('remm-use').textContent = words.button(number);
    everybody.draw();
    removed.draw();
  }

  // ticked are the keys that start with a tick
  async function open(page, rows, isMembers, ticked = []) {
    const wanted = { page, rows, isMembers };
    subject = wanted;
    words = isMembers ? WORDS.members : WORDS.groups;
    items = null;
    picked = new Set();
    find.value = '';
    find.placeholder = words.find;
    find.setAttribute('aria-label', words.find);
    $('remm-title').textContent = words.title(who(page, rows));
    $('remm-lead').textContent = factsOf(wanted);
    $('remm-left').textContent = words.left;
    $('remm-right').textContent = words.right;
    $('remm-note').hidden = true;
    say('remm-problem', '');
    dialog.showModal();
    draw();
    find.focus();

    let answer = { items: [], isCut: false };
    try {
      answer = await read(wanted);
    } catch (error) {
      say('remm-problem', error.message);
    }
    // closed, or opened for something else while this was read
    if (!dialog.open || subject !== wanted) {
      return;
    }
    ({ items } = answer);
    const all = new Set(items.map(keyOf));
    picked = new Set([...ticked].filter((key) => all.has(key)));
    $('remm-note').hidden = !answer.isCut;
    draw();
  }

  find.addEventListener('input', draw);

  $('remm-paste').addEventListener('click', () => R.members.paste({
    things: items,
    there: [],
    isMembers: subject.isMembers,
    pick(found) {
      found.forEach((item) => picked.add(keyOf(item)));
      draw();
    },
  }));

  $('remm-clear').addEventListener('click', () => {
    picked.clear();
    draw();
  });

  $('remm-cancel').addEventListener('click', () => dialog.close());
  $('remm-use').addEventListener('click', () => {
    change(subject, pickedItems(), false, { started: () => dialog.close() });
  });

  R.members.openRemove = open;
})();
