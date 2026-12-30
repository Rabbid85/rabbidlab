// Support info: facts about this Rabbid Lab to paste into a chat, only what this person may see and nothing secret.
(() => {
  const R = window.RabbidLab;
  const { $, count, get, has, howLong, when } = R;
  const UPDATE_WORDS = {
    current: 'Up to date',
    available: 'Update available',
    downloading: 'Downloading',
    installing: 'Installing',
    failed: 'Last update failed',
  };
  const ACCOUNT_WORDS = { ad: 'An Active Directory account', windows: 'A Windows account', local: 'A local account' };

  // what can't be read is left out
  function ask(path, isAllowed = true) {
    return isAllowed ? get(path).catch(() => null) : null;
  }

  function signInText({ domain, server }) {
    if (!domain) {
      return 'Local accounts only';
    }
    return `Active Directory, ${domain}${server ? ` (domain controller ${server})` : ''}`;
  }

  function accountText({ state }) {
    if (!state) {
      return 'Not configured';
    }
    const from = state.made ? 'created by Rabbid Lab' : 'an existing account';
    return `${state.account} in ${state.domain}, ${from}, scope ${state.scopeName}`;
  }

  function updateText({ status, available, checkedAt }) {
    const version = available ? ` (${available})` : '';
    return `${UPDATE_WORDS[status] || status}${version}, ${checkedAt ? `last checked ${when(checkedAt)}` : 'never checked'}`;
  }

  function userText({ source, roles }) {
    return `${ACCOUNT_WORDS[source]}, roles: ${roles.map((role) => role.name).join(', ') || 'none'}`;
  }

  async function facts() {
    const canUpdate = has('updates.install');
    // links, sensors and computers are often there already
    const [status, signIn, update, directory, links, sensors, computers] = await Promise.all([
      ask('/api/status'),
      ask('/api/signin'),
      ask('/api/update', canUpdate),
      ask('/api/ad', has('ad.view') || has('ad.connect')),
      R.linksNow() || ask('/api/links', has('links.view')),
      R.sensorsNow() || ask('/api/sensors', has('sensors.view')),
      R.devices.isRead() ? R.devices.computers() : ask('/api/clients', has('seats.view')),
    ]);
    const down = sensors?.sensors.filter((sensor) => sensor.status === 'down').length;

    return [
      status && ['Product', `${R.app()} ${status.version}${status.dev ? ' (dev build)' : ''}`],
      status && ['Machine', status.server],
      status && ['Installed as', status.platform],
      status && ['OS', status.os],
      status && ['.NET', status.dotNet],
      status && ['Running since', `${when(status.startedAt)} (${howLong(status.startedAt)})`],
      status && ['Data folder', status.dataFolder],
      signIn && ['Sign-in', signInText(signIn)],
      directory && ['Service account', accountText(directory)],
      update && ['Updates', updateText(update)],
      computers && ['Devices', `${count(computers.length, 'computer')}, ${computers.filter(({ online }) => online).length} online`],
      links && ['Links', `${count(links.links.length, 'link')} in ${count(links.groups.length, 'group')}`],
      sensors && ['Sensors', `${count(sensors.sensors.length, 'sensor')}, ${down} down`],
      ['Signed in as', userText(R.me())],
      ['Page', location.origin],
      ['Browser', navigator.userAgent.replace(/^Mozilla\/5\.0 /, '')],
      ['Copied', new Date().toString().replace(/ \(.*\)$/, '')],
    ].filter((fact) => fact?.[1]);
  }

  // a chat keeps the columns of a code block
  async function supportText() {
    const lines = (await facts()).map(([label, value]) => `${`${label}:`.padEnd(17)}${value}`);
    return ['```', ...lines, '```'].join('\n');
  }

  async function openWindow() {
    $('about-text').textContent = 'Loading…';
    $('about-dialog').showModal();
    $('about-text').textContent = await supportText();
  }

  $('about-open').addEventListener('click', openWindow);
  $('about-copy').addEventListener('click', () => R.copyFrom($('about-text'), $('about-copy')));
  $('about-close').addEventListener('click', () => $('about-dialog').close());
  $('sup-copy').addEventListener('click', () => R.copyFrom($('sup-text'), $('sup-copy')));
  document.addEventListener('rabbidlab:show', async ({ detail: [page, name] }) => {
    if (page === 'settings' && name === 'support') {
      $('sup-text').textContent = await supportText();
    }
  });
})();
