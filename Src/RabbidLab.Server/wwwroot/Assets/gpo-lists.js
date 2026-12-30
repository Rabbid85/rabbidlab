// the four Group Policy lists: GPOs, where they're linked, WMI filters and backups, with their columns and what New makes in each
(() => {
  const R = window.RabbidLab;
  const { esc, has, badge, count, day, ell, muted, nameCell, since, stamp, toMs } = R;
  const policy = R.groupPolicy;
  const { gpoOf, linksOf, usedBy } = policy;

  const WEEK = 7 * 86400000;

  const isLinked = (gpo) => linksOf(gpo.id).length > 0;
  const grey = (text) => ell(text, 'muted');
  const mono = (text) => ell(text, 'mono muted');

  // on the left, under Group Policy Objects
  const VIEWS = [
    { key: 'all', label: 'All GPOs', test: () => true },
    { key: 'linked', label: 'Linked', test: isLinked },
    { key: 'unlinked', label: 'Not linked', test: (gpo) => !isLinked(gpo), tone: 'amber' },
    { key: 'off', label: 'Settings disabled', test: (gpo) => gpo.status !== 0 },
    { key: 'recent', label: 'Modified this week', test: (gpo) => Date.now() - toMs(gpo.changed) < WEEK },
  ];

  const viewOf = (key) => VIEWS.find((view) => view.key === key) || VIEWS[0];

  function dateColumn(key, label, w, words, options = {}) {
    return {
      key,
      label,
      w,
      get: (row) => toMs(row[key]),
      text: (row) => row[key] || '',
      cell: (row) => esc(words(row[key])),
      ...options,
    };
  }

  function statusInDomain(backup) {
    return gpoOf(backup.gpo) ? 'In the domain' : 'Deleted';
  }

  const GPO_COLUMNS = [
    { key: 'name', label: 'GPO', w: 240, fixed: true, get: (gpo) => gpo.name, cell: (gpo) => nameCell('policy', gpo.name) },
    { key: 'status', label: 'Status', w: 175, on: true, get: (gpo) => policy.statusOf(gpo)[0], cell: policy.statusBadge },
    {
      key: 'links',
      label: 'Linked to',
      w: 110,
      on: true,
      get: (gpo) => linksOf(gpo.id).length,
      text: (gpo) => linksOf(gpo.id).map((link) => link.place.path).join('; '),
      cell: policy.linkedCell,
    },
    {
      key: 'wmi',
      label: 'WMI filter',
      w: 150,
      on: true,
      get: (gpo) => policy.filterOf(gpo.wmi)?.name || '',
      cell: (gpo) => (gpo.wmi ? `<span class="ell">${policy.filterCell(gpo)}</span>` : muted('None')),
    },
    dateColumn('changed', 'Modified', 120, since, { on: true }),
    dateColumn('created', 'Created', 120, day),
    { key: 'cv', label: 'Computer version', w: 130, get: (gpo) => gpo.computerVersion },
    { key: 'uv', label: 'User version', w: 110, get: (gpo) => gpo.userVersion },
    { key: 'id', label: 'Unique ID', w: 310, get: (gpo) => gpo.id, cell: (gpo) => mono(gpo.id) },
  ];

  const PLACE_COLUMNS = [
    {
      key: 'name',
      label: 'Domain or OU',
      w: 220,
      fixed: true,
      get: (place) => place.name,
      cell: (place) => nameCell(place.domain ? 'globe' : 'folder', place.name),
    },
    { key: 'path', label: 'Path', w: 260, on: true, get: (place) => place.path, cell: (place) => grey(place.path) },
    { key: 'count', label: 'GPOs linked', w: 110, on: true, get: (place) => place.links.length },
    {
      key: 'blocked',
      label: 'Inheritance',
      w: 130,
      on: true,
      get: (place) => (place.blocked ? 'Blocked' : 'Inherits'),
      cell: (place) => (place.blocked ? badge('Blocked', 'amber') : muted('Inherits')),
    },
    { key: 'dn', label: 'Distinguished name', w: 320, get: (place) => place.dn, cell: (place) => mono(place.dn) },
  ];

  const FILTER_COLUMNS = [
    { key: 'name', label: 'Filter', w: 200, fixed: true, get: (filter) => filter.name, cell: (filter) => nameCell('filter', filter.name) },
    { key: 'query', label: 'Query', w: 420, on: true, get: (filter) => filter.query, cell: (filter) => mono(filter.query) },
    {
      key: 'used',
      label: 'Used by',
      w: 100,
      on: true,
      get: (filter) => usedBy(filter).length,
      text: (filter) => usedBy(filter).map((gpo) => gpo.name).join('; '),
      cell: (filter) => esc(count(usedBy(filter).length, 'GPO')),
    },
    dateColumn('changed', 'Modified', 120, day, { on: true }),
    { key: 'space', label: 'Namespace', w: 130, get: (filter) => filter.space },
    { key: 'author', label: 'Author', w: 160, get: (filter) => filter.author || '' },
  ];

  const BACKUP_COLUMNS = [
    { key: 'name', label: 'GPO', w: 230, fixed: true, get: (backup) => backup.name, cell: (backup) => nameCell('policy', backup.name) },
    dateColumn('at', 'Backed up', 170, stamp, { on: true }),
    { key: 'by', label: 'By', w: 120, on: true, get: (backup) => R.personName(backup.by) },
    { key: 'comment', label: 'Comment', w: 280, on: true, get: (backup) => backup.comment || '' },
    {
      key: 'now',
      label: 'GPO status',
      w: 130,
      on: true,
      get: statusInDomain,
      cell: (backup) => (gpoOf(backup.gpo) ? muted(statusInDomain(backup)) : badge(statusInDomain(backup), 'amber')),
    },
    { key: 'id', label: 'Backup ID', w: 310, get: (backup) => backup.id, cell: (backup) => mono(backup.id) },
  ];

  const BY_NAME = { key: 'name', dir: 1 };
  const canTickGpos = () => ['gpo.change', 'gpo.link', 'gpo.delete', 'seats.actions'].some((permission) => has(permission));

  const LISTS = {
    gpos: {
      name: 'Group Policy Objects',
      icon: 'policy',
      noun: 'GPOs',
      cols: GPO_COLUMNS,
      sort: BY_NAME,
      key: (gpo) => gpo.id,
      rows: () => (policy.data?.gpos || []).filter(viewOf(policy.view).test),
      canTick: canTickGpos,
      make: { label: 'New GPO', can: () => has('gpo.change'), run: () => policy.windows.newGpo() },
    },
    linked: {
      name: 'Where linked',
      icon: 'tree',
      noun: 'places',
      cols: PLACE_COLUMNS,
      sort: null, // the domain first, then as the OUs go
      key: (place) => place.dn,
      rows: () => policy.data?.places || [],
      canTick: () => has('gpo.link'),
      make: { label: 'Link a GPO', can: () => has('gpo.link'), run: () => policy.windows.link({}) },
    },
    wmi: {
      name: 'WMI filters',
      icon: 'filter',
      noun: 'filters',
      cols: FILTER_COLUMNS,
      sort: BY_NAME,
      key: (filter) => filter.id,
      rows: () => policy.data?.filters || [],
      canTick: () => has('gpo.change'),
      make: { label: 'New WMI filter', can: () => has('gpo.change'), run: () => policy.windows.editFilter() },
    },
    backups: {
      name: 'Backups',
      icon: 'history',
      noun: 'backups',
      cols: BACKUP_COLUMNS,
      sort: { key: 'at', dir: -1 },
      key: (backup) => backup.id,
      rows: () => policy.data?.backups || [],
      canTick: () => true,
      make: { label: 'Back up all GPOs', can: () => has('gpo.change'), run: () => policy.windows.backupAll() },
    },
  };

  Object.assign(policy, {
    VIEWS,
    LISTS,
    list: 'gpos', // the one that's open
    view: 'all',
  });
})();
