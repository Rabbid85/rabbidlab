// commands that put users, groups and computers in groups, take them out, and copy who is in what
(() => {
  const R = window.RabbidLab;
  const { count, sameText, toast } = R;
  const { pages, lists, more } = R.directory;
  const { requests, run, who, notIn } = R.directoryChanges;
  const { displayName, groupType } = R.directoryParts;

  const KINDS = { users: 'user', groups: 'group', computers: 'computer' };
  const GROUPS = ['group', 'groups'];
  const MEMBERS = ['member', 'members'];
  const PRIMARY = {
    users: ' The primary group (usually Domain Users) is not removed.',
    computers: ' The primary group (usually Domain Computers) is not removed.',
    groups: '',
  };

  const isAre = (rows) => (rows.length === 1 ? 'is' : 'are');
  const isInGroup = (row) => row.groups?.length > 0;
  const namesOf = (picked, nouns) => (picked.length === 1 ? picked[0].name : count(picked.length, ...nouns));
  const byName = (a, b) => a.name.localeCompare(b.name);
  const dnsOf = (rows) => rows.map((row) => row.dn);

  // --- what the picker lists ---
  function detail(page, row) {
    const main = { users: row.username, groups: groupType(row), computers: row.host };
    return [main[page], row.where].filter(Boolean).join(' · ');
  }

  async function rowsOf(page) {
    lists[page] ??= await pages[page].load();
    return lists[page].map((row) => ({ dn: row.dn, name: displayName(row), kind: KINDS[page], sub: detail(page, row), row }));
  }

  // what the window with the tree needs to know about them
  const aboutThem = { users: (row) => row.title || row.username, groups: groupType, computers: (row) => row.os || row.host };

  // there are the DNs of who can't be ticked, they're in it already
  async function readForTree(wantedPages, butNot, there) {
    const skip = new Set(butNot.map((dn) => dn.toLowerCase()));
    await Promise.all(wantedPages.map(rowsOf));
    const things = wantedPages.flatMap((page) => lists[page].map((row) => ({
      dn: row.dn,
      name: displayName(row),
      kind: KINDS[page],
      about: aboutThem[page](row),
      row,
    })));
    const cut = wantedPages.filter((page) => more[page]).map((page) => `${lists[page].length.toLocaleString()} ${page}`);
    return {
      things: things.filter((thing) => !skip.has(thing.dn.toLowerCase())),
      there,
      note: cut.length ? `Only the first ${R.listed(cut)} are listed.` : '',
    };
  }

  async function everythingIn(wantedPages, butNot) {
    const skip = new Set(butNot.map((dn) => dn.toLowerCase()));
    const found = await Promise.all(wantedPages.map(rowsOf));
    return found.flat().filter((item) => !skip.has(item.dn.toLowerCase())).sort(byName);
  }

  // --- groups ---
  function addToGroups(page, rows) {
    const name = who(page, rows);
    const isInAll = (group) => rows.every((row) => row.groups?.some((own) => sameText(own.dn, group.dn)));
    const already = (rows[0].groups || []).filter(isInAll);
    R.placePicker.openMany({
      title: `Add ${name} to groups`,
      lead: 'Tick an OU to select every group in it, then untick the ones you do not want.',
      kinds: ['group'],
      button: (number) => (number ? `Add to ${count(number, 'group')}` : 'Add to groups'),
      answer: readForTree(['groups'], dnsOf(rows), dnsOf(already)),
      pick: (groups) => run(page, rows, {
        doing: 'Adding to groups',
        done: `Added ${name} to ${namesOf(groups, GROUPS)}.`,
        request: (row) => requests.groups(page, row, { add: notIn(row, groups) }),
      }),
    });
  }

  function groupsOf(rows) {
    const all = rows.flatMap((row) => row.groups);
    return [...Map.groupBy(all, (group) => group.dn.toLowerCase()).values()].map((same) => ({
      dn: same[0].dn,
      name: same[0].name,
      kind: 'group',
      sub: rows.length > 1 ? `${same.length} of ${rows.length}` : '',
    })).sort(byName);
  }

  function removeFromGroups(page, picked) {
    const rows = picked.filter(isInGroup);
    const name = who(page, rows);
    R.objectPicker.open({
      title: 'Remove from groups',
      lead: `Select the groups to remove ${name} from.`,
      button: 'Remove from groups',
      nouns: GROUPS,
      rows: Promise.resolve(groupsOf(rows)),
      pick: (groups) => run(page, rows, {
        doing: 'Removing from groups',
        done: `Removed ${name} from ${namesOf(groups, GROUPS)}.`,
        request(row) {
          const isIn = (group) => row.groups.some((own) => sameText(own.dn, group.dn));
          return requests.groups(page, row, { remove: dnsOf(groups.filter(isIn)) });
        },
      }),
    });
  }

  function removeFromAll(page, picked) {
    const rows = picked.filter(isInGroup);
    const name = who(page, rows);
    const lead = `All group memberships are removed.${PRIMARY[page]}`;
    R.sure(`Remove ${name} from all groups?`, lead, 'Remove from all groups', () => run(page, rows, {
      doing: 'Removing from groups',
      done: `Removed ${name} from all groups.`,
      request: (row) => requests.groups(page, row, { remove: dnsOf(row.groups) }),
    }));
  }

  function sayNoGroups(row) {
    toast(`${displayName(row)} is not a member of any groups.`, '', { tone: 'warn' });
  }

  function copyGroups(page, from, rows) {
    run(page, rows, {
      doing: 'Copying membership',
      done: `Copied group membership from ${displayName(from)} to ${who(page, rows)}.`,
      request: (row) => requests.groups(page, row, { add: notIn(row, from.groups) }),
    });
  }

  function copyGroupsFrom(page, rows) {
    const { nouns } = pages[page];
    R.objectPicker.open({
      title: 'Copy membership',
      lead: `Select the ${nouns[0]} whose groups ${who(page, rows)} ${isAre(rows)} added to.`,
      button: 'Copy',
      isSingle: true,
      nouns,
      rows: everythingIn([page], dnsOf(rows)),
      pick([{ row: from }]) {
        if (isInGroup(from)) {
          copyGroups(page, from, rows);
        } else {
          sayNoGroups(from);
        }
      },
    });
  }

  function copyGroupsTo(page, [from]) {
    if (!isInGroup(from)) {
      sayNoGroups(from);
      return;
    }
    const { nouns } = pages[page];
    const groups = count(from.groups.length, 'group');
    R.objectPicker.open({
      title: 'Copy membership',
      lead: `Select the ${nouns[1]} to add to the ${groups} that ${displayName(from)} is a member of.`,
      button: 'Copy',
      nouns,
      rows: everythingIn([page], [from.dn]),
      pick: (picked) => copyGroups(page, from, picked.map((item) => item.row)),
    });
  }

  // --- members ---
  async function newMembers(groups) {
    // they can still be picked if this can't be read, AD says no to the ones already in
    const members = await Promise.all(groups.map((group) => R.directoryMembership.read(group).catch(() => [])));
    const [first, ...others] = members.map(dnsOf);
    const inAll = first.filter((dn) => others.every((dns) => dns.includes(dn)));
    return readForTree(['users', 'groups', 'computers'], dnsOf(groups), inAll);
  }

  function addMembers(page, groups) {
    const name = who(page, groups);
    R.placePicker.openMany({
      title: `Add members to ${name}`,
      lead: 'Tick an OU to select everything in it, then untick anybody you do not want.',
      kinds: Object.values(KINDS),
      button: (number) => (number ? `Add ${count(number, 'member')}` : 'Add members'),
      answer: newMembers(groups),
      pick: (members) => run(page, groups, {
        doing: 'Adding members',
        done: `Added ${namesOf(members, MEMBERS)} to ${name}.`,
        request: (group) => requests.members(group, { add: dnsOf(members) }),
      }),
    });
  }

  function removeMembers(page, groups) {
    const name = who(page, groups);
    const inside = new Map(); // a group's DN -> the members' DNs

    async function readAll() {
      const found = await Promise.all(groups.map(R.directoryMembership.read));
      found.forEach((members, index) => inside.set(groups[index].dn, new Set(dnsOf(members))));
      const sub = (same) => (groups.length > 1 ? `${same.length} of ${groups.length}` : same[0].sub);
      return [...Map.groupBy(found.flat(), (member) => member.dn).values()]
        .map((same) => ({ ...same[0], sub: sub(same) }))
        .sort(byName);
    }

    R.objectPicker.open({
      title: 'Remove members',
      lead: `Select the members to remove from ${name}.`,
      button: 'Remove members',
      nouns: MEMBERS,
      hasKinds: true,
      none: groups.length > 1 ? 'These groups have no members.' : `${name} has no members.`,
      rows: readAll(),
      pick(members) {
        const membersIn = (group) => dnsOf(members).filter((dn) => inside.get(group.dn).has(dn));
        run(page, groups.filter((group) => membersIn(group).length), {
          doing: 'Removing members',
          done: `Removed ${namesOf(members, MEMBERS)} from ${name}.`,
          request: (group) => requests.members(group, { remove: membersIn(group) }),
        });
      },
    });
  }

  async function copyMembers(page, from, groups) {
    let members = [];
    try {
      members = await R.directoryMembership.read(from);
    } catch (error) {
      toast(`Could not read the members of ${from.name}.`, error.message, { tone: 'warn' });
      return;
    }
    if (!members.length) {
      toast(`${from.name} has no members to copy.`, '', { tone: 'warn' });
      return;
    }

    run(page, groups, {
      doing: 'Copying members',
      done: `Copied the members of ${from.name} to ${who(page, groups)}.`,
      request: (group) => requests.members(group, { add: dnsOf(members).filter((dn) => !sameText(dn, group.dn)) }),
    });
  }

  function copyMembersFrom(page, groups) {
    R.objectPicker.open({
      title: 'Copy members',
      lead: `Select the group whose members are added to ${who(page, groups)}.`,
      button: 'Copy',
      isSingle: true,
      nouns: GROUPS,
      rows: everythingIn(['groups'], dnsOf(groups)),
      pick: ([from]) => copyMembers(page, from.row, groups),
    });
  }

  function copyMembersTo(page, [from]) {
    R.objectPicker.open({
      title: 'Copy members',
      lead: `Select the groups to add the members of ${from.name} to.`,
      button: 'Copy',
      nouns: GROUPS,
      rows: everythingIn(['groups'], [from.dn]),
      pick: (picked) => copyMembers(page, from, picked.map((item) => item.row)),
    });
  }

  R.directoryGroupCommands = {
    'groups-add': addToGroups,
    'groups-remove': removeFromGroups,
    'groups-remove-all': removeFromAll,
    'groups-copy': copyGroupsFrom,
    'groups-copy-to': copyGroupsTo,
    'members-add': addMembers,
    'members-remove': removeMembers,
    'members-copy': copyMembersFrom,
    'members-copy-to': copyMembersTo,
  };
})();
