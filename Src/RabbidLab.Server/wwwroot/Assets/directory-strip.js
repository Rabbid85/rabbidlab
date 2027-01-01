// the strip under the Users, Groups and Computers lists: the ticked users and computers go in the ticked groups, or out of them
(() => {
  const R = window.RabbidLab;
  const { $, count, sameText } = R;
  const { directory } = R;
  const { lists, open, ticked, keyOf } = directory;
  const { requests, run } = R.directoryChanges;
  const { displayName } = R.directoryParts;

  const PAGES = ['users', 'groups', 'computers'];
  const MOST_NAMED = 8;
  const pickedGroups = new Set(); // groups to put in another group, picked in the strip itself
  let isReading = false;

  const rowsIn = (page, keys) => (lists[page] || []).filter((row) => keys.has(keyOf(page, row)));
  const members = () => [...rowsIn('users', ticked.users), ...rowsIn('computers', ticked.computers), ...rowsIn('groups', pickedGroups)];
  const groups = () => rowsIn('groups', ticked.groups);

  const isIn = (member, group) => (member.groups || []).some((one) => sameText(one.dn, group.dn));
  const isOther = (member, group) => !sameText(member.dn, group.dn);

  function canUse() {
    return R.where()[0] === 'ad' && PAGES.includes(open.page) && R.has('ad.groups') && !directory.info?.state?.readOnly;
  }

  // --- drawing ---
  function drawBox(box, rows, hint) {
    const names = rows.slice(0, MOST_NAMED).map(displayName).join(', ');
    const number = box.querySelector('b');
    box.classList.toggle('blank', !rows.length);
    box.querySelector('span').textContent = names || hint;
    number.hidden = rows.length < 2;
    number.textContent = rows.length.toLocaleString();
  }

  function drawEffect(memberRows, groupRows) {
    const pairs = groupRows.flatMap((group) => memberRows.filter((member) => isOther(member, group)).map((member) => [member, group]));
    const there = pairs.filter(([member, group]) => isIn(member, group)).length;

    let words = '';
    if (pairs.length && !there) {
      words = 'Not there yet';
    } else if (pairs.length) {
      words = there === pairs.length ? 'Already there' : `${there.toLocaleString()} of ${pairs.length.toLocaleString()} already there`;
    }
    $('strip-effect').textContent = words;
    $('strip-add').disabled = there === pairs.length;
    $('strip-remove').disabled = !there;
  }

  function drawRail() {
    for (const page of PAGES) {
      const number = $('dir-rail').querySelector(`[data-ticked="${page}"]`);
      number.hidden = !ticked[page].size;
      number.textContent = `${ticked[page].size.toLocaleString()} ticked`;
    }
  }

  // a list that's gone stale is read again, its ticks need the names
  async function readMissing() {
    const missing = PAGES.filter((page) => ticked[page].size && !lists[page]);
    if (isReading || !missing.length) {
      return;
    }
    isReading = true;
    await Promise.allSettled(missing.map(directory.read));
    isReading = false;
    if (missing.every((page) => lists[page])) {
      draw();
    }
  }

  function draw() {
    drawRail();
    const isUsed = PAGES.some((page) => ticked[page].size) || pickedGroups.size > 0;
    $('dir-strip').hidden = !isUsed || !canUse();
    if ($('dir-strip').hidden) {
      return;
    }

    const memberRows = members();
    const groupRows = groups();
    drawBox($('strip-members'), memberRows, 'Select members');
    drawBox($('strip-groups'), groupRows, 'Select groups');
    drawEffect(memberRows, groupRows);
    readMissing();
  }

  // --- the two lists ---
  const KIND_WORDS = { groups: 'group', computers: 'computer' };

  // the key says which list it's from: users|anthony
  function itemsOf(page) {
    return lists[page].filter((row) => !row.system).map((row) => ({
      key: `${page}|${keyOf(page, row)}`,
      label: `${displayName(row)} (${KIND_WORDS[page] || row.username})`,
    }));
  }

  async function pickFrom(button, sets) {
    const pages = Object.keys(sets);
    try {
      await Promise.all(pages.filter((page) => !lists[page]).map(directory.read));
    } catch (error) {
      R.oops(error);
      return;
    }

    const picked = new Set(pages.flatMap((page) => [...sets[page]].map((key) => `${page}|${key}`)));
    R.picker.open(button, {
      key: button.id,
      stars: false,
      items: pages.flatMap(itemsOf),
      picked,
      change() {
        for (const page of pages) {
          const start = `${page}|`;
          sets[page].clear();
          [...picked].filter((key) => key.startsWith(start)).forEach((key) => sets[page].add(key.slice(start.length)));
        }
        directory.drawTicks();
      },
    });
  }

  $('strip-members').addEventListener('click', () => {
    pickFrom($('strip-members'), { users: ticked.users, groups: pickedGroups, computers: ticked.computers });
  });
  $('strip-groups').addEventListener('click', () => pickFrom($('strip-groups'), { groups: ticked.groups }));

  // --- Add, Remove and Clear ---
  function clear() {
    PAGES.forEach((page) => ticked[page].clear());
    pickedGroups.clear();
    directory.drawTicks();
  }

  const namesOf = (rows, one) => (rows.length === 1 ? displayName(rows[0]) : count(rows.length, one));

  async function change(isAdding) {
    const memberRows = members();
    const dnsFor = (group) => memberRows
      .filter((member) => isOther(member, group) && isIn(member, group) !== isAdding)
      .map((member) => member.dn);
    const changed = groups().filter((group) => dnsFor(group).length);
    const who = namesOf(memberRows, 'member');
    const where = namesOf(changed, 'group');

    const answers = await run('groups', changed, {
      doing: isAdding ? 'Adding members' : 'Removing members',
      done: isAdding ? `Added ${who} to ${where}.` : `Removed ${who} from ${where}.`,
      request: (group) => requests.members(group, { [isAdding ? 'add' : 'remove']: dnsFor(group) }),
    });
    if (!answers.length) {
      return;
    }

    clear();
    // who is in what changed on the other lists too
    for (const page of PAGES.filter((one) => one !== open.page)) {
      delete lists[page];
    }
    if (open.page !== 'groups') {
      directory.reload();
    }
  }

  $('strip-add').addEventListener('click', () => change(true));
  $('strip-remove').addEventListener('click', () => change(false));
  $('strip-clear').addEventListener('click', clear);

  R.directoryStrip = { draw };
})();
