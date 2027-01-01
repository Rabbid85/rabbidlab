// the window that adds members to groups, or somebody to groups. You tick in the tree at the left, the right lists who is ticked
(() => {
  const R = window.RabbidLab;
  const { $, count, say } = R;
  const { who } = R.directoryChanges;
  const { makeState, makeTree } = R.placePicker;
  const { keyOf, readOthers, makeList, factsOf, change } = R.members;

  const dialog = $('addm-dialog');
  const find = $('addm-find');

  const WORDS = {
    members: {
      title: (name) => `Add members to ${name}`,
      left: 'Not members',
      right: 'Will be added',
      button: (number) => (number ? `Add ${count(number, 'member')}` : 'Add members'),
      find: 'Find a user, group, computer or OU',
      empty: 'Tick somebody at the left.',
    },
    groups: {
      title: (name) => `Add ${name} to groups`,
      left: 'Not a member of',
      right: 'Will be added to',
      button: (number) => (number ? `Add to ${count(number, 'group')}` : 'Add to groups'),
      find: 'Find a group or OU',
      empty: 'Tick a group at the left.',
    },
  };

  const NOBODY = new Set();
  let subject = null; // { page, rows, isMembers }
  let words = null;
  let state = null; // null while it's being read
  let there = []; // who is in all of them already

  const picked = () => state?.picked || NOBODY;

  function draw() {
    const number = picked().size;
    $('addm-total').textContent = state ? state.total.toLocaleString() : '';
    $('addm-number').textContent = number ? number.toLocaleString() : '';
    $('addm-clear').hidden = !number;
    $('addm-more').disabled = !state;
    $('addm-use').disabled = !number;
    $('addm-use').textContent = words.button(number);
    list.draw();
  }

  function redraw() {
    tree.draw();
    draw();
  }

  function add() {
    if (picked().size) {
      change(subject, state.pickedThings(), true, { started: () => dialog.close() });
    }
  }

  const tree = makeTree($('addm-tree'), find, { clickTicks: true, ticked: draw, use: add });

  const list = makeList($('addm-table'), {
    part: 'picked',
    subject: () => subject,
    items: () => state?.pickedThings() || [],
    picked,
    empty: () => words.empty,
    loading: () => false,
    changed: redraw,
  });

  // from a pasted list, or from another group
  function tickAll(items) {
    for (const thing of items.map((item) => state.thingOf(keyOf(item))).filter(Boolean)) {
      state.picked.add(keyOf(thing));
      state.unfold(R.directory.parentOf(thing.dn));
    }
    redraw();
  }

  async function open(page, rows, isMembers) {
    const wanted = { page, rows, isMembers };
    subject = wanted;
    words = isMembers ? WORDS.members : WORDS.groups;
    state = null;
    find.value = '';
    find.placeholder = words.find;
    find.setAttribute('aria-label', words.find);
    $('addm-title').textContent = words.title(who(page, rows));
    $('addm-lead').textContent = factsOf(wanted);
    $('addm-left').textContent = words.left;
    $('addm-right').textContent = words.right;
    $('addm-note').hidden = true;
    say('addm-problem', '');
    dialog.showModal();
    R.skeleton($('addm-tree'), 'rows', 7);
    draw();
    find.focus();

    let answer = { things: [], there: [], note: '' };
    try {
      answer = await readOthers(wanted);
    } catch (error) {
      say('addm-problem', error.message);
    }
    // closed, or opened for something else while this was read
    if (!dialog.open || subject !== wanted) {
      return;
    }
    there = answer.there;
    state = Object.assign(makeState({ things: answer.things }), { total: answer.things.length });
    R.skeleton($('addm-tree'), '');
    tree.open(state);
    $('addm-note').textContent = answer.note;
    $('addm-note').hidden = !answer.note;
    draw();
  }

  $('addm-more').addEventListener('click', () => {
    const { nouns } = R.directory.pages[subject.page];
    const ways = {
      paste: () => R.members.paste({ things: state.things(), there, isMembers: subject.isMembers, pick: tickAll }),
      copy: () => R.members.copyFrom(subject, { verb: 'Select', pick: tickAll }),
    };
    R.actions.open($('addm-more'), {
      items: [
        { act: 'paste', label: 'Paste a list…' },
        { act: 'copy', label: `Copy from another ${nouns[0]}…` },
      ],
      pick: (way) => ways[way](),
    });
  });

  $('addm-clear').addEventListener('click', () => {
    state.picked.clear();
    redraw();
  });

  $('addm-cancel').addEventListener('click', () => dialog.close());
  $('addm-use').addEventListener('click', add);

  R.members.openAdd = open;
})();
