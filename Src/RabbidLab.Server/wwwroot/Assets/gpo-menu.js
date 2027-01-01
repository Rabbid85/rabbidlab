// what Actions has on the Group Policy page: for the rows of the open list, for the row in the side panel and for one link
(() => {
  const R = window.RabbidLab;
  const { has } = R;
  const policy = R.groupPolicy;
  const { commands, windows } = policy;

  const item = (label, run, more = {}) => ({ label, run, ...more });
  const remove = (label, run, hint = '') => item(label, run, { hint, danger: true });

  // --- one of them ---
  function gpoItems(gpo) {
    const { gpmc } = policy.data;
    const canChange = has('gpo.change');
    const needsGpmc = canChange && gpmc;
    const toggleWord = (isOn) => (isOn ? 'Disable' : 'Enable');

    return [
      has('gpo.link') && item('Link to an OU…', () => windows.link({ gpos: [gpo] })),
      '-',
      canChange && item('Rename…', () => windows.rename(gpo)),
      canChange && item('WMI filter…', () => windows.chooseFilter(gpo)),
      canChange && item('Settings', null, {
        sub: [
          item(`${toggleWord(policy.isComputerOn(gpo))} computer configuration settings…`, () => commands.toggleHalf(gpo, 'computer')),
          item(`${toggleWord(policy.isUserOn(gpo))} user configuration settings…`, () => commands.toggleHalf(gpo, 'user')),
        ],
      }),
      '-',
      needsGpmc && item('Copy…', () => windows.copy(gpo)),
      needsGpmc && item('Back up…', () => windows.backup(gpo)),
      needsGpmc && item('Restore from backup…', () => windows.restore(gpo)),
      '-',
      gpmc && item('Save settings report', () => commands.saveReport(gpo)),
      has('seats.actions') && item('Run gpupdate…', () => commands.runGpupdate([gpo])),
    ];
  }

  function placeItems(place) {
    return [
      item('Link an existing GPO…', () => windows.link({ place })),
      !place.domain && item(`${place.blocked ? 'Unblock' : 'Block'} inheritance`, () => commands.setBlocked([place], !place.blocked)),
    ];
  }

  const ONE = {
    gpos: gpoItems,
    linked: placeItems,
    wmi: (filter) => [item('Edit…', () => windows.editFilter(filter))],
    backups: (backup) => [has('gpo.change') && policy.data.gpmc && item('Restore…', () => commands.restore(backup))],
  };

  // --- several ---
  const SEVERAL = {
    gpos: (gpos) => [
      has('gpo.link') && item('Link to an OU…', () => windows.link({ gpos })),
      has('gpo.change') && policy.data.gpmc && item('Back up', () => commands.backupMany(gpos), { hint: String(gpos.length) }),
      has('seats.actions') && item('Run gpupdate on affected computers…', () => commands.runGpupdate(gpos)),
    ],
    linked: (places) => [
      item('Link an existing GPO…', () => windows.link({ places })),
      item('Block inheritance', () => commands.setBlocked(places, true)),
      item('Unblock inheritance', () => commands.setBlocked(places, false)),
    ],
    wmi: () => [],
    backups: () => [],
  };

  // --- what's red at the foot ---
  function removeItem(kind, rows) {
    const isOne = rows.length === 1;
    if (kind === 'gpos' && has('gpo.delete') && policy.data.gpmc) {
      return isOne
        ? remove('Delete GPO…', () => commands.deleteGpo(rows[0]))
        : remove('Delete GPOs…', () => commands.deleteMany(rows), String(rows.length));
    }
    if (kind === 'wmi') {
      return remove(isOne ? 'Delete…' : 'Delete filters…', () => commands.deleteFilters(rows), isOne ? '' : String(rows.length));
    }
    return null;
  }

  async function run(item) {
    try {
      await item.run();
    } catch (error) {
      R.oops(error);
    }
  }

  function open(place, items) {
    R.actions.open(place, { items: items.filter(Boolean), pick: (act, item) => run(item) });
  }

  policy.menu = {
    openRows(place, kind, rows) {
      const items = rows.length === 1 ? ONE[kind](rows[0]) : SEVERAL[kind](rows);
      open(place, [...items, '-', item('Export to CSV', () => policy.exportRows(rows)), '-', removeItem(kind, rows)]);
    },

    openInPanel(button, kind, row) {
      open(button, [...ONE[kind](row), '-', removeItem(kind, [row])]);
    },

    openLink(button, link) {
      const { order, enabled, enforced, place } = link;
      const change = (more, said) => () => commands.changeLink(link, more, said);
      const moveTo = (label, to) => item(label, change({ order: to }, `Link order changed to ${to}.`), { hint: `to ${to}` });

      open(button, [
        item(`${enabled ? 'Disable' : 'Enable'} link`, change({ enabled: !enabled }, `Link ${enabled ? 'disabled' : 'enabled'}.`)),
        item(
          enforced ? 'Remove enforcement' : 'Enforce',
          change({ enforced: !enforced }, enforced ? 'Link no longer enforced.' : 'Link enforced.'),
        ),
        order > 1 && moveTo('Move up', order - 1),
        order < place.links.length && moveTo('Move down', order + 1),
        '-',
        remove('Remove link…', () => commands.unlink(link)),
      ]);
    },
  };
})();
