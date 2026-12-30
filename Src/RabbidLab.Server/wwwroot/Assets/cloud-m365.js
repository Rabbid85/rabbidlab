// the Microsoft 365 page: licences and who has them
(() => {
  const R = window.RabbidLab;
  const { esc, badge } = R;
  const { byName, column, textColumn, nameColumn, monoColumn, userColumns, isUnlicensed } = R.cloud.parts;

  const PORTAL = 'https://admin.microsoft.com/#';
  const LOW = 0.9; // of the licences are assigned

  const nameOf = (licence) => licence.name || licence.part || '';
  const freeOf = (licence) => licence.total - licence.used;

  function stateBadge({ state }) {
    return state === 'Enabled' ? badge('Active', 'green') : badge(state || 'Unknown', 'amber');
  }

  const licences = {
    name: 'Licences',
    one: 'Licence',
    noun: 'licences',
    icon: 'license',
    path: '/api/cloud/m365/licenses',
    sort: byName,
    views: [
      { key: 'all', label: 'All licences' },
      {
        key: 'low',
        label: 'Running out',
        tone: 'amber',
        where: (licence) => licence.total > 0 && licence.used >= licence.total * LOW,
      },
      { key: 'unused', label: 'None assigned', where: (licence) => !licence.used },
    ],
    cols: [
      nameColumn('Licence', 280, 'license', nameOf),
      column('used', 'Assigned', 100, (licence) => licence.used, { on: true }),
      column('total', 'Total', 90, (licence) => licence.total, { on: true }),
      column('free', 'Available', 110, freeOf, {
        on: true,
        cell: (licence) => (freeOf(licence) <= 0 ? badge('None', 'amber') : esc(freeOf(licence).toLocaleString())),
      }),
      textColumn('state', 'Status', 120, { on: true, cell: stateBadge }),
      monoColumn('part', 'Product ID', 230),
    ],
    link: () => `${PORTAL}/licenses`,
  };

  const users = {
    name: 'Users and licences',
    one: 'User',
    noun: 'users',
    icon: 'user',
    path: '/api/cloud/entra/users',
    sort: byName,
    views: [
      { key: 'all', label: 'All users' },
      { key: 'licensed', label: 'Licensed', where: (user) => user.licenses > 0 },
      { key: 'unlicensed', label: 'No licence', tone: 'amber', where: isUnlicensed },
      { key: 'disabled', label: 'Disabled with a licence', tone: 'amber', where: (user) => !user.enabled && user.licenses > 0 },
    ],
    cols: userColumns,
    link: (user) => `${PORTAL}/users/:/UserDetails/${user.id}/LicensesAndApps`,
  };

  R.cloud.services.m365 = {
    name: 'Microsoft 365',
    icon: 'license',
    portal: 'the Microsoft 365 admin center',
    lists: { licences, users },
  };
})();
