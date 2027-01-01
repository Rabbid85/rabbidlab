// commands for groups: the windows that show, add and remove members, taking somebody out of everything, and copying who is in what
(() => {
  const R = window.RabbidLab;
  const { count, toast } = R;
  const { pages } = R.directory;
  const { requests, run, who } = R.directoryChanges;
  const { displayName } = R.directoryParts;
  const { KINDS, keyOf, named, readItems, read, readOthers, linkedTo, cutNote, titleOf, change } = R.members;

  const PRIMARY = {
    users: ' The primary group (usually Domain Users) is not removed.',
    computers: ' The primary group (usually Domain Computers) is not removed.',
    groups: '',
  };

  function removeFromAll(page, picked) {
    const rows = picked.filter((row) => row.groups?.length);
    const name = who(page, rows);
    const lead = `All group memberships are removed.${PRIMARY[page]}`;
    R.sure(`Remove ${name} from all groups?`, lead, 'Remove from all groups', () => run(page, rows, {
      doing: 'Removing from groups',
      done: `Removed ${name} from all groups.`,
      request: (row) => requests.groups(page, row, { remove: row.groups.map((group) => group.dn) }),
    }));
  }

  // --- copying. A subject is { page, rows, isMembers }, as in members-data.js ---
  const hasAny = (row, isMembers) => (isMembers ? row.members > 0 || row.moreMembers : row.groups?.length > 0);
  const nounOf = (isMembers) => (isMembers ? 'member' : 'group');

  // the ones to copy from or to
  async function readRows(page, isShown) {
    const items = await readItems([page]);
    return { things: items.filter((item) => isShown(item)), there: [], note: cutNote([page]) };
  }

  function copyNote(isMembers, privileged, foreign) {
    if (foreign) {
      return `${count(foreign, 'member')} from another domain cannot be copied here.`;
    }
    return !isMembers && privileged.length ? 'Privileged groups are not ticked.' : '';
  }

  // what comes along. Nobody gets into a privileged group unless somebody ticks that
  async function readCopy(subject, rows) {
    const { isMembers } = subject;
    const [{ items }, others] = await Promise.all([read({ ...subject, rows }), readOthers(subject)]);
    const own = new Set(subject.rows.map(keyOf));
    const there = new Set(others.there.map(keyOf));
    const things = items.filter((item) => item.kind !== 'other' && !own.has(keyOf(item)));
    const privileged = things.filter((item) => item.row.protected);
    const left = isMembers ? [] : privileged;
    return {
      things,
      there: things.filter((item) => there.has(keyOf(item))).map((item) => item.dn),
      on: things.filter((item) => !there.has(keyOf(item)) && !left.includes(item)).map((item) => item.dn),
      note: copyNote(isMembers, privileged, items.filter((item) => item.kind === 'other').length),
    };
  }

  // first whose, then what of it. verb is for the last button, pick gets the items
  function copyFrom(subject, { verb = 'Add', pick }) {
    const { page, rows, isMembers } = subject;
    const [one, many] = pages[page].nouns;
    const noun = nounOf(isMembers);
    const own = new Set(rows.map(keyOf));

    function pickSome(from) {
      const sources = from.map((item) => item.row);
      R.placePicker.openMany({
        title: titleOf({ page, rows: sources, isMembers }),
        lead: 'Untick what you do not want.',
        kinds: isMembers ? Object.values(KINDS) : ['group'],
        button: (number) => (number ? `${verb} ${count(number, noun)}` : `${verb} ${noun}s`),
        answer: readCopy(subject, sources),
        pick,
      });
    }

    R.placePicker.openMany({
      title: `Copy from another ${one}`,
      lead: `Tick the ${many} to copy the ${noun}s of. You see them before they are ${verb === 'Add' ? 'added' : 'selected'}.`,
      kinds: [KINDS[page]],
      button: () => 'Next',
      answer: readRows(page, (item) => !own.has(keyOf(item)) && hasAny(item.row, isMembers)),
      pick: pickSome,
    });
  }

  function copyHere(page, rows, isMembers) {
    const subject = { page, rows, isMembers };
    copyFrom(subject, { pick: (items) => change(subject, linkedTo(items, rows, isMembers), true) });
  }

  async function copyToOthers(page, from, isMembers) {
    const noun = nounOf(isMembers);
    const name = displayName(from);
    const [one, many] = pages[page].nouns;
    let items = [];
    try {
      ({ items } = await read({ page, rows: [from], isMembers }));
    } catch (error) {
      toast(`Could not read the ${noun}s of ${name}.`, error.message, { tone: 'warn' });
      return;
    }
    if (!items.length) {
      toast(`${name} has no ${noun}s to copy.`, '', { tone: 'warn' });
      return;
    }

    R.placePicker.openMany({
      title: `Copy the ${noun}s of ${name} to other ${many}`,
      lead: isMembers
        ? `${named(items, noun)} will be added to each group you tick. Nobody is removed.`
        : `Each ${one} you tick will be added to ${named(items, noun)}.`,
      kinds: [KINDS[page]],
      button: (number) => (number ? `Copy to ${count(number, one)}` : 'Copy'),
      answer: readRows(page, (item) => keyOf(item) !== keyOf(from)),
      pick(picked) {
        const rows = picked.map((item) => item.row);
        change({ page, rows, isMembers }, linkedTo(items, rows, isMembers), true);
      },
    });
  }

  R.members.copyFrom = copyFrom;

  R.directoryGroupCommands = {
    'groups-add': (page, rows) => R.members.openAdd(page, rows, false),
    'groups-remove': (page, rows) => R.members.openRemove(page, rows, false),
    'groups-remove-all': removeFromAll,
    'groups-copy': (page, rows) => copyHere(page, rows, false),
    'groups-copy-to': (page, [from]) => copyToOthers(page, from, false),
    'members-add': (page, rows) => R.members.openAdd(page, rows, true),
    'members-remove': (page, rows) => R.members.openRemove(page, rows, true),
    'members-copy': (page, rows) => copyHere(page, rows, true),
    'members-copy-to': (page, [from]) => copyToOthers(page, from, true),
  };
})();
