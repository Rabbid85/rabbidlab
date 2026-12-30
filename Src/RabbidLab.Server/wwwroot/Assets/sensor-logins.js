// Settings, Sensors: the credentials sensors sign in with
(() => {
  const R = window.RabbidLab;
  const { $, esc, say, has, count } = R;

  const KINDS = {
    user: 'Username and password',
    key: 'API key',
    community: 'SNMP v2c community',
    snmpv3: 'SNMPv3 user',
  };

  function loginRow({ name, kind, username, used }) {
    const about = [KINDS[kind], username].filter(Boolean).join(' · ');
    return R.settingRow(esc(name), esc(about), `<span class="ds-v">${count(used, 'sensor')}</span>`);
  }

  async function drawLogins() {
    try {
      const logins = await R.get('/api/sensors/logins');
      $('sn-creds').innerHTML = logins.map(loginRow).join('')
        || '<p class="ds-empty">No saved credentials. Credentials are saved when you add a sensor that signs in.</p>';
      say('sn-set-problem', '');
    } catch (err) {
      say('sn-set-problem', err.message);
      R.skeleton($('sn-creds'), '');
    }
  }

  document.addEventListener('rabbidlab:show', ({ detail }) => {
    if (detail[0] === 'settings' && detail[1] === 'sensors' && has('sensors.edit')) {
      drawLogins();
    }
  });
})();
