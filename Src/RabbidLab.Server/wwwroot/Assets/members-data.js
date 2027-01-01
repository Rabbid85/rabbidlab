// who is in which groups, for the windows about that: what they list, its columns, and carrying a change out
(() => {
  const R = window.RabbidLab;
  const { badge, count, sameText } = R;
  const { directory } = R;
  const { pages, lists, more, whereOf } = directory;
  const { requests, run, tell, who } = R.directoryChanges;
  const { NOTHING, column, displayName, groupType, membersCell, membersText, picture } = R.directoryParts;

  // a subject is { page, rows, isMembers }: the groups when it's about who is in them, or who it's about when it's about their groups
  const KINDS = { users: 'user', groups: 'group', computers: 'computer' };
  const PAGES = Object.keys(KINDS);
  const MOST_NAMED = 6;

  const keyOf = (item) => item.dn.toLowerCase();
  const named = (items, one) => (items.length === 1 ? items[0].name : count(items.length, one));
  const isIn = (member, group) => (member.groups || []).some((one) => sameText(one.dn, group.dn));

  // --- reading ---
  const aboutThem = { users: (row) => row.title || row.username, groups: groupType, computers: (row) => row.os || row.host };

  function toItem(page, row) {
    return {
      dn: row.dn,
      name: displayName(row),
      kind: KINDS[page],
      about: aboutThem[page](row),
      where: row.where,
      row,
    };
  }

  async function readItems(wanted) {
    await Promise.all(wanted.map(async (page) => {
      lists[page] ??= await pages[page].load();
    }));
    return wanted.flatMap((page) => lists[page].map((row) => toItem(page, row)));
  }

  const pagesFor = (isMembers) => (isMembers ? PAGES : ['groups']);

  // who is in the groups, or the groups they're in. in has the rows each of them goes with
  async function read({ rows, isMembers }) {
    const [known, found] = await Promise.all([
      readItems(pagesFor(isMembers)),
      Promise.all(rows.map((row) => (isMembers ? R.directoryMembership.read(row) : row.groups || []))),
    ]);
    const knownBy = new Map(known.map((item) => [keyOf(item), item]));
    const linked = new Map();
    found.forEach((items, index) => items.forEach((item) => {
      const key = keyOf(item);
      if (!linked.has(key)) {
        // from another domain, or past the first 1,000
        const unknown = { ...item, kind: item.kind || 'group', about: item.sub, row: { groups: [] } };
        linked.set(key, { ...(knownBy.get(key) || unknown), in: [] });
      }
      linked.get(key).in.push(rows[index]);
    }));
    return { items: [...linked.values()], isCut: found.some((items) => items.more) };
  }

  function cutNote(wanted) {
    const cut = wanted.filter((page) => more[page]).map((page) => `${lists[page].length.toLocaleString()} ${page}`);
    return cut.length ? `Only the first ${R.listed(cut)} are listed.` : '';
  }

  // who can still be added to them, and there are the ones that are in all of them already
  async function readOthers(subject) {
    const { rows, isMembers } = subject;
    const wanted = pagesFor(isMembers);
    const all = await readItems(wanted);
    // they can still be ticked when this can't be read, AD says no to who is in already
    const { items } = await read(subject).catch(() => ({ items: [] }));
    const inBy = new Map(items.map((item) => [keyOf(item), item.in]));
    const own = new Set(rows.map(keyOf));
    const others = all.filter((item) => !own.has(keyOf(item))).map((item) => {
      const within = inBy.get(keyOf(item)) || [];
      const note = within.length ? `In ${within.length} of ${rows.length}` : '';
      return { ...item, in: within, note };
    });
    return {
      things: others.filter((item) => item.in.length < rows.length),
      there: others.filter((item) => item.in.length === rows.length),
      note: cutNote(wanted),
    };
  }

  // --- the columns. opens is for a list where a click opens the row ---
  const known = (get) => (item) => (item.row.dn ? get(item.row) : '');
  const value = (key) => known((row) => row[key] || '');

  function inWords(item, rows) {
    return item.in.length === rows.length ? `All ${rows.length}` : item.in.map(displayName).join(', ');
  }

  function columns({ rows, isMembers }, { opens = false } = {}) {
    const name = column('name', isMembers ? 'Member' : 'Group', 200, (item) => item.name, {
      fixed: true,
      cell: (item) => R.pictureCell(picture(item.kind, item.name), item.name),
    });
    const which = column('in', isMembers ? 'In' : 'Member', 190, (item) => inWords(item, rows), { on: true });
    const where = column('where', 'Organizational unit', 170, whereOf, { on: true });
    const first = rows.length > 1 ? [name, which] : [name];
    const last = [column('description', 'Description', 220, value('description')), column('email', 'Email', 200, value('email'))];

    if (isMembers) {
      return [
        ...first,
        column('kind', 'Type', 100, (item) => directory.kindWord(item.kind), { on: true }),
        column('title', 'Job title', 160, value('title'), { on: true }),
        column('department', 'Department', 130, value('department'), { on: true }),
        where,
        column('username', 'Pre-Windows 2000 name', 165, value('username')),
        ...last,
      ];
    }
    return [
      ...first,
      column('type', 'Group type', 110, known(groupType), { on: true }),
      column('scope', 'Group scope', 120, value('scope'), { on: true }),
      column('privileged', 'Privileged', 105, known((group) => (group.protected ? 'Privileged' : '')), {
        on: true,
        cell: known((group) => (group.protected ? badge('Privileged', 'amber') : NOTHING)),
      }),
      column('members', 'Members', 95, known((group) => group.members), {
        on: true,
        cell: known(opens ? membersCell : membersText),
      }),
      where,
      ...last,
    ];
  }

  // --- words ---
  const titleOf = ({ page, rows, isMembers }) => `${isMembers ? 'Members' : 'Groups'} of ${who(page, rows)}`;

  function factsOf({ page, rows }) {
    if (rows.length > 1) {
      const names = rows.slice(0, MOST_NAMED).map(displayName).join(', ');
      return names + (rows.length > MOST_NAMED ? ` and ${(rows.length - MOST_NAMED).toLocaleString()} more` : '');
    }
    const [row] = rows;
    const { domain } = directory.info.state;
    const about = page === 'groups' ? `${row.scope} ${groupType(row).toLowerCase()} group` : aboutThem[page](row);
    return `${about || R.upperFirst(KINDS[page])} in ${[domain, row.where].filter(Boolean).join(' / ')}`;
  }

  // the same items with what other rows they go with
  function linkedTo(items, rows, isMembers) {
    const within = (item) => rows.filter((row) => (isMembers ? isIn(item.row, row) : isIn(row, item)));
    return items.map((item) => ({ ...item, in: within(item) }));
  }

  // --- changing it ---
  // the window that shows who is in it reads again
  const sayChanged = () => document.dispatchEvent(new CustomEvent('rabbidlab:members'));

  // never itself, and only who isn't in it yet, or who is in it now
  function dnsFor(row, items, isAdding) {
    return items.filter((item) => item.in.includes(row) !== isAdding && !sameText(item.dn, row.dn)).map((item) => item.dn);
  }

  // the answer is a promise that stays open when it's cancelled
  function askPrivileged(groups, what, button) {
    const [group] = groups;
    const about = group.description ? `: ${R.lowerFirst(group.description.replace(/\.$/, ''))}` : '';
    const lead = groups.length === 1
      ? `${group.name} is a privileged group${about}.`
      : `These are privileged groups: ${groups.map((one) => one.name).join(', ')}.`;
    return new Promise((resolve) => {
      R.sure(`${button} ${what} to ${named(groups, 'group')}?`, lead, button, resolve, { safe: true });
    });
  }

  // the lists that aren't read again know who is in what too, so nobody has to wait for that
  function noteGroup(member, group, isAdding) {
    if (member.groups) {
      const others = member.groups.filter((one) => !sameText(one.dn, group.dn));
      member.groups = isAdding ? [...others, { dn: group.dn, name: group.name }] : others;
    }
  }

  function keepInStep({ rows, isMembers }, items, isAdding) {
    for (const row of rows) {
      const dns = new Set(dnsFor(row, items, isAdding));
      for (const item of items.filter(({ dn }) => dns.has(dn))) {
        if (isMembers) {
          noteGroup(item.row, row, isAdding);
        } else {
          item.row.members += isAdding ? 1 : -1;
        }
      }
    }
    directory.draw();
  }

  function wordsFor({ page, isMembers }, rows, items, isAdding) {
    const name = who(page, rows);
    const what = named(items, isMembers ? 'member' : 'group');
    const [moved, where] = isMembers ? [what, name] : [name, what];
    if (isAdding) {
      return { doing: isMembers ? 'Adding members' : 'Adding to groups', done: `Added ${moved} to ${where}.` };
    }
    return { doing: isMembers ? 'Removing members' : 'Removing from groups', done: `Removed ${moved} from ${where}.` };
  }

  // items are added to the rows, or taken out of them. started is called once it's sure to go ahead
  async function change(subject, items, isAdding, { started = () => {} } = {}) {
    const { page, isMembers } = subject;
    const rows = subject.rows.filter((row) => dnsFor(row, items, isAdding).length);
    const groups = isMembers ? rows : items.map((item) => item.row);
    const privileged = isAdding ? groups.filter((group) => group.protected) : [];
    if (privileged.length) {
      await askPrivileged(privileged, isMembers ? named(items, 'member') : who(page, rows), 'Add');
    }

    started();
    if (!rows.length) {
      tell('No changes were needed.');
      return [];
    }
    const answers = await run(page, rows, {
      ...wordsFor(subject, rows, items, isAdding),
      request(row) {
        const dns = { [isAdding ? 'add' : 'remove']: dnsFor(row, items, isAdding) };
        return isMembers ? requests.members(row, dns) : requests.groups(page, row, dns);
      },
    });
    if (answers.length === rows.length && answers.every(([, answer]) => !answer.warning)) {
      keepInStep({ rows, isMembers }, items, isAdding);
    } else if (answers.length) {
      await directory.readAfterMembers(page);
    }
    sayChanged();
    return answers;
  }

  // out of the groups of the subject and into the targets. Nobody is taken out when adding them didn't work
  async function move({ rows }, items, targets) {
    const what = named(items, 'member');
    const privileged = targets.filter((group) => group.protected);
    if (privileged.length) {
      await askPrivileged(privileged, what, 'Move');
    }

    const added = linkedTo(items, targets, true);
    const answers = await run('groups', [...targets, ...rows], {
      doing: 'Moving members',
      done: `Moved ${what} to ${named(targets, 'group')}.`,
      isInOrder: true,
      request(group) {
        const isTarget = targets.includes(group);
        return requests.members(group, isTarget ? { add: dnsFor(group, added, true) } : { remove: dnsFor(group, items, false) });
      },
    });
    if (answers.length) {
      await directory.readAfterMembers('groups');
    }
    sayChanged();
  }

  R.members = {
    KINDS,
    keyOf,
    named,
    isIn,
    readItems,
    read,
    readOthers,
    linkedTo,
    cutNote,
    columns,
    titleOf,
    factsOf,
    change,
    move,
  };
})();
