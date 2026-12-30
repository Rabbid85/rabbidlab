// the alerts that are always there: sensors, links, computers and Rabbid Lab itself. Each one follows an alert type
(() => {
  const R = window.RabbidLab;
  const { mins, svg } = R;

  const SENSORS = 'Sensors and links';
  const LIST = [
    { key: 'sensor.down', area: SENSORS, look: 'down', icon: 'activity', name: 'Sensor down', severity: 'critical', each: 'sensor' },
    { key: 'link.down', area: SENSORS, look: 'link', icon: 'link', name: 'Link down', severity: 'warning', each: 'link' },
    { key: 'sensor.cert', area: SENSORS, look: 'cert', icon: 'certificate', name: 'Certificate expiring soon', severity: 'warning' },
    { key: 'sensor.space', area: SENSORS, look: 'space', icon: 'disk', name: 'Low free space on a pool or drive', severity: 'warning' },
    {
      key: 'sensor.hardware',
      area: SENSORS,
      look: 'hw',
      icon: 'server',
      name: 'Hardware fault (fan, power supply or disk) or memory almost full',
      severity: 'critical',
    },
    { key: 'seat.offline', area: 'Devices', look: 'seat', icon: 'monitor', name: 'Computer stopped checking in', severity: 'warning' },
    { key: 'update.ready', area: 'Rabbid Lab', look: 'upd', icon: 'refresh', name: 'Update available', severity: 'info' },
    { key: 'update.failed', area: 'Rabbid Lab', look: 'upd', icon: 'refresh', name: 'Update failed', severity: 'critical' },
    { key: 'signin.failing', area: 'Rabbid Lab', look: 'lock', icon: 'lock', name: 'Repeated failed sign-ins', severity: 'warning' },
  ];
  const EVERY = { 60: 'every hour', 360: 'every 6 hours', 1440: 'every day', 10080: 'every week' };

  // what the Alerts page lists that one of these already covers
  const SAME_EVENTS = ['dev.offline', 'rl.update', 'signin.fail', 'lab.down', 'lab.cert'];

  const find = (key) => LIST.find((alert) => alert.key === key);

  function picture(alert, look) {
    return `<span class="ric ${alert.look} ${look}">${svg(alert.icon)}</span>`;
  }

  const TRIGGERS = {
    'sensor.down': () => 'Set by each sensor’s alert type: how long it is down first, reminders and the recovery alert.',
    'link.down': () => 'Set by each link’s alert type.',
    'sensor.cert': ({ limit, again }) => `${limit} days before expiry${again ? `, then ${EVERY[again]}` : ''}`,
    'sensor.space': ({ limit, again }) => `Below ${limit}% free${again ? `, repeated ${EVERY[again]} while low` : ''}`,
    'sensor.hardware': ({ again }) => `Immediately${again ? `, repeated ${EVERY[again]} while the fault persists` : ''}`,
    'seat.offline': ({ back }) => 'No client check-in for as long as the computer\'s device policy sets'
      + `${back ? ', with a recovery alert when it checks in again' : ''}`,
    'update.ready': () => 'Once for each new version',
    'update.failed': () => 'Immediately',
    'signin.failing': ({ limit }) => `${limit} failed sign-ins for one account within 10 minutes`,
  };

  const trigger = (key, settings) => TRIGGERS[key](settings);

  // for the lists in the windows
  const REMINDERS = [
    [0, 'Alert once'],
    [60, 'Repeat every hour'],
    [360, 'Repeat every 6 hours'],
    [1440, 'Repeat every day'],
  ];
  const DELAYS = [[0, 'Immediately'], ...[1, 5, 10, 30, 60].map((minutes) => [minutes, mins(minutes)])];

  R.builtInAlerts = { LIST, SAME_EVENTS, REMINDERS, DELAYS, find, picture, trigger };
})();
