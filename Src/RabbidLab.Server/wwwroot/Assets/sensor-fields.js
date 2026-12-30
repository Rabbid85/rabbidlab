// The fields of each kind of sensor, in Add a sensor and Edit
(() => {
  const R = window.RabbidLab;
  const { esc, count, options, settingRow } = R;
  const S = R.sensors;

  // no saved login has an id with a space in it
  const NEW_LOGIN = ' new';

  // the sensor in the form. values has everything they typed, also for the kinds they left
  const F = {
    editing: null,
    kind: 'ping',
    values: {},
    // what the login in values was picked for
    loginFor: '',
    logins: [],
    computers: [],
  };
  S.form = F;

  // --- what it starts with ---
  // the certificate it trusts belongs to one address
  F.pinKey = () => [F.kind, F.values.product, F.values.target].join('|');

  const newValues = () => ({
    target: '',
    port: '',
    server: '',
    address: '',
    expect: '',
    text: '',
    warnDays: S.limits.cert,
    warnFree: S.limits.space,
    value: 'uptime',
    oid: '',
    interface: '',
    product: 'truenas',
    seat: '',
    service: '',
    drive: '',
    login: '',
    snmpVersion: '',
    certDays: 14,
    invert: false,
    timeout: null,
    tags: [],
    rule: S.startType,
    dependsOn: '',
    partOf: '',
    watch: {},
    pins: {},
    ...noLogin(),
  });

  // none of it stays around once the window closes
  const noLogin = () => ({
    loginName: '',
    username: '',
    password: '',
    auth: 'SHA-256',
    privacy: 'AES-128',
    privacyPassword: '',
  });
  F.forgetLogin = () => Object.assign(F.values, noLogin());

  // the server leaves these out when they are what it uses anyway
  const LEFT_OUT = { warnDays: 21, warnFree: 10, certDays: 0 };

  F.start = (sensor) => {
    F.editing = sensor;
    F.values = newValues();
    F.loginFor = '';
    if (!sensor) {
      return;
    }

    const saved = Object.keys(F.values).filter((key) => (sensor[key] ?? null) !== null);
    Object.assign(F.values, LEFT_OUT, Object.fromEntries(saved.map((key) => [key, sensor[key]])), {
      rule: sensor.type,
      tags: [...sensor.tags],
      watch: { [sensor.kind]: sensor.watch },
    });
    F.kind = sensor.kind;
    F.values.pins = { [F.pinKey()]: sensor.pin };
    if (F.logins.find(({ id }) => id === sensor.login)?.kind === 'snmpv3') {
      F.values.snmpVersion = 'v3';
    }
    F.loginFor = loginUse();
  };

  // --- one field ---
  const wide = (isWide) => (isWide ? ' class="wide"' : '');

  function field(key, label, { isWide, type = 'text', isNumber, max = 300, hint = '' } = {}) {
    return `
      <div${wide(isWide)}>
        <label for="sd-f-${key}">${label}</label>
        <input id="sd-f-${key}" data-f="${key}" type="${type}"${isNumber ? ' inputmode="numeric"' : ''} maxlength="${max}"
          placeholder="${esc(hint)}" value="${esc(F.values[key])}" autocomplete="off" spellcheck="false">
      </div>`;
  }

  const choice = (key, label, choices, isWide = false) => `
    <div${wide(isWide)}>
      <label for="sd-f-${key}">${label}</label>
      <select id="sd-f-${key}" data-f="${key}">${options(choices, F.values[key])}</select>
    </div>`;

  function buttons(key, label, choices) {
    const all = choices.map(([value, text]) => `
      <button type="button" data-f="${key}" data-v="${value}" aria-pressed="${F.values[key] === value}">${text}</button>`);
    return `
      <div class="wide">
        <label>${label}</label>
        <div class="seg sn-seg">${all.join('')}</div>
      </div>`;
  }

  const freeSpace = (label) => choice('warnFree', label, [[5, '5 %'], [10, '10 %'], [20, '20 %']]);
  const secret = (key, label, isWide = false) => field(key, label, { type: 'password', isWide, max: 500 });

  // --- signing in ---
  F.loginKind = () => {
    if (F.kind === 'unifi') {
      return 'key';
    }
    if (F.kind === 'nas') {
      return F.values.product === 'synology' ? 'user' : 'key';
    }
    if (F.kind === 'snmp') {
      return F.values.snmpVersion === 'v3' ? 'snmpv3' : 'community';
    }
    return 'user';
  };

  const NEW_LOGINS = {
    user: 'New credentials…',
    key: 'New API key…',
    community: 'New community…',
    snmpv3: 'New SNMPv3 user…',
  };
  const NAME_HINTS = { hw: 'iDRAC read-only', nas: 'DSM monitor', vmware: 'vSphere read-only' };

  const usableLogins = () => F.logins.filter(({ kind }) => kind === F.loginKind());

  const loginUse = () => `${F.kind} ${F.loginKind()}`;

  // one this kind of device uses already, or the password of an iDRAC goes to a NAS
  function pickLogin() {
    const known = usableLogins().find(({ id }) => S.all.some(({ kind, login }) => kind === F.kind && login === id));
    F.values.login = known?.id || NEW_LOGIN;
    F.loginFor = loginUse();
  }

  function loginName({ name, username, used }) {
    const user = username && username !== name ? ` (${username})` : '';
    return `${name}${user} · ${count(used, 'sensor')}`;
  }

  const saveAs = (label, hint) => field('loginName', label, { isWide: true, max: 60, hint });

  const LOGIN_FIELDS = {
    user: () => field('username', 'Username', { max: 120, hint: 'rabbidlab-ro' })
      + secret('password', 'Password')
      + saveAs('Save them as', NAME_HINTS[F.kind]),
    key: () => secret('password', 'API key', true)
      + saveAs('Save it as', F.kind === 'unifi' ? 'UniFi API key' : 'TrueNAS API key'),
    community: () => secret('password', 'Community', true)
      + saveAs('Save it as', 'SNMP community'),
    snmpv3: () => field('username', 'Username', { max: 120, hint: 'rabbidlab' })
      + choice('auth', 'Authentication', [['SHA-256', 'SHA-256'], ['SHA-1', 'SHA-1']])
      + secret('password', 'Auth password')
      + choice('privacy', 'Privacy', [['AES-128', 'AES-128'], ['None', 'None']])
      + (F.values.privacy === 'None' ? '' : secret('privacyPassword', 'Privacy password', true))
      + saveAs('Save them as', 'SNMPv3 monitor'),
  };

  function signIn(role = '') {
    const kind = F.loginKind();
    const choices = [...usableLogins().map((login) => [login.id, loginName(login)]), [NEW_LOGIN, NEW_LOGINS[kind]]];
    const hint = [
      kind === 'community' && 'SNMP v2c sends the community in clear text. Use v3 where the device has it.',
      'Stored encrypted on this server and only sent to this address.',
      role,
    ].filter(Boolean).join(' ');
    return `
      <div class="sd-div wide"><b>Authentication</b><i></i></div>
      ${choice('login', 'Credentials', choices, true)}
      ${F.values.login === NEW_LOGIN ? LOGIN_FIELDS[kind]() : ''}
      <p class="hint">${hint}</p>`;
  }

  // --- a check on a computer ---
  const isListed = (id) => F.computers.some((computer) => computer.id === id);
  // their roles can hide it, or it was removed
  const isMissing = () => F.editing?.seat && !isListed(F.editing.seat);

  F.computerName = () => F.computers.find(({ id }) => id === F.values.seat)?.computer || F.editing?.target || '';

  function computerField() {
    const choices = F.computers.map(({ id, computer, connected }) => [
      id,
      `${computer}${connected ? '' : ' (client not connected)'}`,
    ]);
    if (isMissing()) {
      choices.unshift([F.editing.seat, `${F.editing.target} (not in your list)`]);
    }
    if (!choices.length) {
      return '<p class="hint">No computers in Devices yet. Add one under Devices, then select it here.</p>';
    }
    return choice('seat', 'Computer', choices, true);
  }

  const clientHint = () => `
    <p class="hint">
      Checked by the ${esc(R.app())} client on that computer, which runs as SYSTEM. No credentials needed.
    </p>`;

  // --- SNMP ---
  const SNMP_VALUES = [
    ['uptime', 'Uptime (responds)'],
    ['ups', 'UPS battery and power'],
    ['iface', 'Interface up'],
    ['oid', 'Custom OID'],
  ];

  function snmpValue() {
    if (F.values.value === 'iface') {
      return `
        ${field('interface', 'Interface', { isWide: true, max: 100, hint: 'Port 5 or eth0' })}
        <p class="hint">Use the name the device reports. If the name is not found, Check now lists the available interface names.</p>`;
    }
    return F.values.value === 'oid' ? field('oid', 'OID', { isWide: true, hint: '1.3.6.1.2.1.1.3.0' }) : '';
  }

  // --- every kind ---
  const target = (label, hint, isWide = true) => field('target', label, { isWide, hint });
  const port = (hint) => field('port', 'Port', { isNumber: true, max: 5, hint });
  const EXPIRES = [[14, '14 days'], [21, '21 days'], [30, '30 days'], [60, '60 days']];

  const FIELDS = {
    ping: () => target('Address', '192.168.2.23 or nas.example.com'),
    port: () => target('Host', '192.168.2.23 or nas.example.com', false) + port('445, 636, 3389…'),
    web: () => target('Address', 'https://192.168.2.23')
      + buttons('expect', 'Up when', [['', 'Any response'], ['ok', 'Status 200 to 399'], ['text', 'Page contains text']])
      + (F.values.expect === 'text'
        ? field('text', 'Expected text', { isWide: true, max: 200, hint: 'Text the page shows when working' })
        : ''),
    dns: () => target('Name to look up', 'nas.example.com', false)
      + field('address', 'Expected address', { hint: 'Any address' })
      + field('server', 'DNS server', { isWide: true, max: 250, hint: 'Default' }),
    cert: () => target('Host', 'nas.example.com', false)
      + port('443')
      + choice('warnDays', 'Warn when expiring within', EXPIRES),
    hw: () => target('iDRAC, iLO or BMC address', '192.168.2.7')
      + signIn('An iDRAC or iLO user with the Read Only role is enough.'),
    nas: () => {
      const isSynology = F.values.product === 'synology';
      const role = isSynology
        ? 'DSM returns storage details only to members of the administrators group. Disable 2-step verification for this account.'
        : 'Create one in TrueNAS under Credentials > API Keys.';
      return buttons('product', 'Product', [['truenas', 'TrueNAS'], ['synology', 'Synology']])
        + target('Address', isSynology ? 'backup.example.com (port 5001 by default)' : 'truenas.example.com')
        + signIn(role)
        + freeSpace('Warn when free space is below');
    },
    vmware: () => target('ESXi or vCenter address', 'vcenter.example.com')
      + signIn('A vSphere user with the Read-only role is enough.')
      + freeSpace('Warn when datastore free space is below'),
    unifi: () => target('UniFi console address', '192.168.1.1 or unifi.example.com')
      + signIn('Create one in UniFi under Settings > Control Plane > Integrations.'),
    snmp: () => target('Address', '192.168.2.30 or ups.example.com')
      + choice('value', 'Value to monitor', SNMP_VALUES, true)
      + snmpValue()
      + buttons('snmpVersion', 'Version', [['', 'v2c'], ['v3', 'v3']])
      + signIn(),
    svc: () => computerField()
      + field('service', 'Service', { isWide: true, max: 256, hint: 'Spooler or Print Spooler' })
      + clientHint(),
    disk: () => computerField()
      + field('drive', 'Drive', { max: 3, hint: 'C' })
      + freeSpace('Warn when free space is below')
      + clientHint(),
  };

  F.fields = () => {
    const { values } = F;
    const isUsable = values.login === NEW_LOGIN || usableLogins().some(({ id }) => id === values.login);
    if (F.loginFor !== loginUse() || !isUsable) {
      pickLogin();
    }
    const isKept = isMissing() && values.seat === F.editing.seat;
    if (!isKept && !isListed(values.seat)) {
      values.seat = F.computers[0]?.id || '';
    }
    return FIELDS[F.kind]();
  };

  // --- more options ---
  const DEFAULT_WAIT = { web: 10, ping: 5, port: 5, dns: 5 };

  F.moreOptions = () => {
    const { values, kind } = F;
    const wait = values.timeout || DEFAULT_WAIT[kind];
    const rows = [];
    if (kind === 'web') {
      const days = options([[7, '7 days'], [14, '14 days'], [30, '30 days'], [0, 'Never']], values.certDays);
      rows.push(settingRow(
        'Warn before the certificate expires',
        'For an HTTPS address, warn this many days before the certificate expires.',
        `<select id="sd-cert" aria-label="Warn before the certificate expires">${days}</select>`,
      ));
    }
    if (kind !== 'dns') {
      const name = 'Invert: alert when it responds';
      rows.push(settingRow(
        name,
        'For hosts that should be offline, such as a test server or guest network.',
        `<input type="checkbox" class="switch" id="sd-invert" role="switch" aria-label="${name}"${values.invert ? ' checked' : ''}>`,
      ));
    }
    const waits = [5, 10, 30].map((seconds) => `
      <button type="button" data-wait="${seconds}" aria-pressed="${seconds === wait}">${seconds} s</button>`);
    rows.push(settingRow('Timeout', 'How long each check waits for a response.', `<div class="seg">${waits.join('')}</div>`));
    return rows.join('');
  };

  // --- what is sent ---
  const readNumber = (text) => (String(text).trim() ? Number(text) : null);

  // the server only reads what belongs to the kind
  F.body = () => {
    const { kind, values } = F;
    const { signsIn } = S.KINDS[kind];
    const isNewLogin = values.login === NEW_LOGIN;
    return {
      kind,
      target: S.isOnComputer(kind) ? F.computerName() : values.target,
      port: readNumber(values.port),
      server: values.server,
      address: values.address,
      expect: values.expect,
      text: values.text,
      warnDays: Number(values.warnDays),
      warnFree: Number(values.warnFree),
      value: values.value,
      oid: values.oid,
      interface: values.interface,
      product: values.product,
      seat: S.isOnComputer(kind) ? values.seat : null,
      service: values.service,
      drive: values.drive,
      certDays: values.certDays,
      invert: values.invert,
      timeout: values.timeout,
      watch: values.watch[kind],
      pin: values.pins[F.pinKey()],
      login: signsIn && !isNewLogin ? values.login : null,
      newLogin: signsIn && isNewLogin ? newLogin() : null,
      tags: values.tags,
      rule: values.rule,
      dependsOn: values.dependsOn,
      partOf: values.partOf || null,
    };
  };

  function newLogin() {
    const { loginName: name, username, password, auth, privacy, privacyPassword } = F.values;
    return { name, username, password, kind: F.loginKind(), auth, privacy, privacyPassword };
  }
})();
