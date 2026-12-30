// the Azure page: virtual machines and subscriptions
(() => {
  const R = window.RabbidLab;
  const { badge } = R;
  const { byName, textColumn, nameColumn, monoColumn } = R.cloud.parts;

  const BILLED = 'Stopped, still billed';
  const POWER_TONES = { Running: 'green', [BILLED]: 'amber' };

  const portalLink = (path, { tenantId }) => `https://portal.azure.com/#@${tenantId}/resource${path}/overview`;

  const machines = {
    name: 'Virtual machines',
    one: 'Virtual machine',
    noun: 'machines',
    icon: 'server',
    path: '/api/cloud/azure/machines',
    sort: byName,
    views: [
      { key: 'all', label: 'All machines' },
      { key: 'running', label: 'Running', where: (machine) => machine.power === 'Running' },
      { key: 'stopped', label: 'Stopped', tone: 'grey', where: (machine) => machine.power === 'Stopped' },
      { key: 'billed', label: BILLED, tone: 'amber', where: (machine) => machine.power === BILLED },
    ],
    cols: [
      nameColumn('Name', 200, 'server'),
      textColumn('power', 'Status', 170, {
        on: true,
        cell: (machine) => badge(machine.power, POWER_TONES[machine.power] || 'grey'),
      }),
      textColumn('size', 'Size', 150, { on: true }),
      textColumn('os', 'Operating system', 130, { on: true }),
      textColumn('group', 'Resource group', 170, { on: true }),
      textColumn('location', 'Location', 120, { on: true }),
      textColumn('subscription', 'Subscription', 200, { on: true }),
    ],
    link: (machine, connection) => portalLink(machine.id, connection),
  };

  const subscriptions = {
    name: 'Subscriptions',
    one: 'Subscription',
    noun: 'subscriptions',
    icon: 'key',
    path: '/api/cloud/azure/subscriptions',
    sort: byName,
    views: [],
    cols: [
      nameColumn('Subscription', 260, 'key'),
      textColumn('state', 'Status', 110, {
        on: true,
        cell: ({ state }) => badge(state || 'Unknown', state === 'Enabled' ? 'green' : 'amber'),
      }),
      monoColumn('id', 'Subscription ID', 290, { on: true }),
    ],
    link: (subscription, connection) => portalLink(`/subscriptions/${subscription.id}`, connection),
  };

  R.cloud.services.azure = {
    name: 'Azure',
    icon: 'cloud',
    portal: 'the Azure portal',
    note: (connection) => (connection.subscriptions ? '' : 'Rabbid Lab’s app has Reader on no Azure subscription, so these lists are empty. '
      + 'Give the app Reader on a subscription in the Azure portal, under Access control (IAM).'),
    lists: { machines, subscriptions },
  };
})();
