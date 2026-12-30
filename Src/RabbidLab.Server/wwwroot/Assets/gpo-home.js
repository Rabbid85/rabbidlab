// Group Policy's parts on Overview
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { count, toMs } = R;
  const policy = R.groupPolicy;

  function gpoRow(gpo, places) {
    const links = places.flatMap((place) => place.links).filter((link) => link.gpo === gpo.id).length;
    return {
      id: gpo.id,
      tone: links ? '' : 'warn',
      name: gpo.name,
      v: [
        { text: links ? `Linked to ${policy.locations(links)}` : 'Not linked', n: links },
        policy.statusOf(gpo)[0],
        { at: gpo.changed },
      ],
    };
  }

  R.homePart('gpo', {
    group: 'Directory',
    title: 'Group Policy',
    icon: 'policy',
    about: 'The policies that changed last',
    can: () => R.has('gpo.view'),
    open: ['Group Policy', '#gpo'],
    cols: ['GPO', 'Linked to', 'Status', 'Modified'],
    none: 'No GPOs yet.',
    every: 60000,
    read: () => R.get('/api/gpo'),
    rows: ({ gpos, places }) => gpos
      .toSorted((a, b) => toMs(b.changed) - toMs(a.changed))
      .map((gpo) => gpoRow(gpo, places)),
    go: R.openGpo,
  });

  function readResults() {
    if (D.reading()) {
      return null;
    }
    return D.computers()
      .filter((computer) => computer.approved && !computer.server && computer.inventory?.gp)
      .map(({ id, computer, inventory }) => ({
        id,
        name: computer,
        errors: inventory.gp.errors || 0,
        who: inventory.gp.who,
        at: inventory.gp.refreshed,
      }));
  }

  R.homePart('gplocal', {
    group: 'Devices',
    page: 'Devices',
    title: 'Group Policy results',
    icon: 'list',
    about: 'Each computer, the ones with errors first',
    can: () => R.has('seats.view'),
    open: ['results', '#seats/gplocal'],
    cols: ['Computer', 'Status', 'Signed-in user', 'Last refresh'],
    none: 'No computer has reported its Group Policy yet.',
    on: ['computers'],
    now: readResults,
    rows: (results) => results
      .toSorted((a, b) => b.errors - a.errors || a.name.localeCompare(b.name))
      .map(({ id, name, errors, who, at }) => ({
        id,
        tone: errors ? 'bad' : '',
        icon: 'monitor',
        name,
        v: [{ text: errors ? count(errors, 'error') : 'No errors', n: errors }, who, { at }],
      })),
    go: (id) => D.open(id, 'gp'),
  });
})();
