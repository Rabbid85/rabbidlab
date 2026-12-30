// Active Directory's parts on Overview
(() => {
  const R = window.RabbidLab;
  const { directory, toMs } = R;
  const { KIND_ICONS, KIND_PAGES, CHANGE_WORDS, kindWord } = directory;

  const RESULTS = { bad: 'Failed', warn: 'Warning', info: 'Info', unknown: 'Unknown', good: 'Passed' };
  const RESULT_ORDER = Object.keys(RESULTS);
  const MINUTE = 60000;

  const canView = () => R.has('ad.view');
  const seesWholeDomain = () => canView() && !R.me()?.adScoped;
  const readNewest = () => R.keep('/api/ad/audit/newest', 20000);

  // --- Find in Active Directory ---
  // what its list knows the row by
  function keyOf(object) {
    const keys = { user: object.username, group: object.dn, computer: object.name };
    return `${KIND_PAGES[object.kind]}|${keys[object.kind]}`;
  }

  async function find(text) {
    const found = await R.get(`/api/ad/find?q=${encodeURIComponent(text)}`);
    return found
      .filter((object) => KIND_PAGES[object.kind])
      .map((object) => ({ id: keyOf(object), kind: object.kind, name: object.name, where: object.where }));
  }

  R.homePart('dirfind', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'Find in Active Directory',
    icon: 'users',
    about: 'Search users, groups and computers',
    can: canView,
    open: ['Users', '#ad/users'],
    cols: ['Name', 'Type', 'OU'],
    find: 'Find a user, group or computer',
    none: 'What you open in Active Directory is listed here.',
    now: () => R.recent('ad').list(),
    search: find,
    rows: (objects) => objects.map((object) => ({
      id: object.id,
      icon: KIND_ICONS[object.kind],
      name: object.name,
      v: [kindWord(object.kind), object.where],
    })),
    side: (row) => [row.v.filter(Boolean).join(', ')],
    go(id) {
      const [page, ...key] = id.split('|');
      R.adOpen(page, key.join('|'));
    },
  });

  // --- Groups ---
  function membersWords(word, names) {
    if (!names.length) {
      return '';
    }
    return `${word} ${names.length > 2 ? R.count(names.length, 'member') : R.listed(names)}`;
  }

  function changeWords(change) {
    const before = change.old || [];
    const after = change.new || [];
    const added = membersWords('Added', after.filter((name) => !before.includes(name)));
    const removed = membersWords('Removed', before.filter((name) => !after.includes(name)));
    return [added, removed].filter(Boolean).join(', ') || 'Members changed';
  }

  R.homePart('adgroups', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'Groups',
    icon: 'users',
    about: 'The groups whose members changed last',
    can: seesWholeDomain,
    open: ['Groups', '#ad/groups'],
    cols: ['Group', 'Change', 'By', 'When'],
    none: 'No group has changed lately.',
    every: MINUTE,
    read: async () => (await readNewest()).groups,
    rows: (changes) => changes.map((change) => ({
      id: change.id,
      key: change.dn,
      name: change.name,
      v: [changeWords(change), R.personName(change.by) || 'Unknown', { at: change.at }],
    })),
    go: (id, row) => R.adOpen('groups', row.key),
  });

  // --- AD audit ---
  function auditWords(change) {
    if (change.what === 'changed') {
      return `${change.label} changed`;
    }
    const word = CHANGE_WORDS[change.what] || change.what;
    return `${kindWord(change.kind)} ${word.toLowerCase()}`;
  }

  R.homePart('audit', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'AD audit',
    icon: 'history',
    about: 'What changed in the directory, and by whom',
    can: seesWholeDomain,
    open: ['AD audit', '#ad/audit'],
    cols: ['Object', 'Change', 'By', 'When'],
    none: 'Nothing has changed lately.',
    every: MINUTE,
    read: async () => (await readNewest()).changes,
    rows: (changes) => changes.map((change) => ({
      id: change.id,
      tone: change.what === 'deleted' ? 'warn' : '',
      icon: KIND_ICONS[change.kind],
      name: change.name,
      v: [auditWords(change), R.personName(change.by) || 'Unknown', { at: change.at }],
    })),
    go: (id) => R.adOpen('audit', id),
  });

  // --- Unused computers ---
  async function readUnused() {
    const { computers } = await R.get('/api/ad/computers');
    return computers
      .filter((computer) => computer.enabled && directory.isInactive(computer.lastSignIn))
      .map((computer) => ({ name: computer.name, where: computer.where, last: computer.lastSignIn }));
  }

  R.homePart('stale', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'Unused computers',
    icon: 'monitor',
    about: 'Not signed in for 90 days',
    can: canView,
    open: ['Computers', '#ad/computers'],
    cols: ['Computer', 'OU', 'Last sign-in'],
    none: 'Every computer signed in within the last 90 days.',
    every: 10 * MINUTE,
    read: readUnused,
    rows: (computers) => computers.toSorted((a, b) => toMs(a.last) - toMs(b.last)).map((computer) => ({
      id: computer.name,
      tone: 'warn',
      name: computer.name,
      v: [computer.where, computer.last ? { at: computer.last } : 'Never'],
    })),
    go: (id) => R.adOpen('computers', id),
  });

  // --- Recycle Bin ---
  function emptyBinWords(bin) {
    if (bin.problem) {
      return bin.problem;
    }
    return bin.on ? 'The Recycle Bin is empty.' : 'The Recycle Bin is turned off.';
  }

  R.homePart('recycle', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'Recycle Bin',
    icon: 'trash',
    about: 'Deleted objects you can restore',
    can: seesWholeDomain,
    open: ['Recycle Bin', '#ad/recycle'],
    cols: ['Object', 'Type', 'Deleted from', 'When'],
    none: emptyBinWords,
    every: 5 * MINUTE,
    read: () => R.get('/api/ad/recycle'),
    rows: (bin) => bin.items.toSorted((a, b) => toMs(b.deleted) - toMs(a.deleted)).map((object) => ({
      id: object.dn,
      icon: KIND_ICONS[object.kind],
      name: object.name,
      v: [kindWord(object.kind), object.wasIn, { at: object.deleted }],
    })),
    go: (id) => R.adOpen('recycle', id),
  });

  // --- Domain health ---
  function worstFirst(a, b) {
    return RESULT_ORDER.indexOf(a.tone) - RESULT_ORDER.indexOf(b.tone) || a.name.localeCompare(b.name);
  }

  function checksNow() {
    const { all, failed } = R.domainChecks;
    if (failed() === null) {
      return { problem: 'The domain could not be checked.' };
    }
    return all();
  }

  R.homePart('domain', {
    group: 'Directory',
    title: 'Domain health',
    icon: 'shield',
    about: 'Every check, the failed ones first',
    can: seesWholeDomain,
    open: ['Domain health', '#ad/domain'],
    cols: ['Check', 'Result', 'Now', 'Recommended'],
    none: 'No checks yet.',
    on: ['domain'],
    now: checksNow,
    rows: (checks) => checks.toSorted(worstFirst).map((check) => ({
      id: check.key,
      tone: ['bad', 'warn'].includes(check.tone) ? check.tone : '',
      name: check.name,
      v: [RESULTS[check.tone], check.now, check.recommended],
    })),
    side: (row) => [row.v[1] || '-', row.v[0]],
    go: (id) => R.adOpen('domain', id),
  });
})();
