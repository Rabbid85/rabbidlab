// A sensor's card, and which of its readings are on it
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has } = R;
  const S = R.sensors;

  S.CARD_HOLDS = 4;

  const SHORT_NAMES = {
    health: 'Health',
    power: 'PSU',
    fans: 'Fans',
    temps: 'Temp',
    disks: 'Disks',
    pools: 'Pool',
    space: 'Free',
    hosts: 'Hosts',
    alarms: 'Alarms',
    uptime: 'Uptime',
    battery: 'Battery',
    iface: 'Port',
  };
  const UPS_POWER = {
    'On line power': 'Line',
    'On battery': 'Battery',
    'On bypass': 'Bypass',
    'No output': 'Off',
  };

  // --- its readings ---
  S.shortName = (sensor, part) => {
    if (part.key === 'power' && sensor.kind === 'snmp') {
      return 'Power';
    }
    return SHORT_NAMES[part.key] || part.name;
  };

  function shortPools(text) {
    const pools = text.split(' · ');
    if (pools.length > 1) {
      return `${pools.length} pools`;
    }
    const state = pools[0].split(' ').pop();
    return state.charAt(0).toUpperCase() + state.slice(1).toLowerCase();
  }

  S.shortReading = (sensor, { key, now }) => {
    const text = now || '';
    const some = /^(\d+) of (\d+)/.exec(text);
    if (some) {
      return `${some[1]}/${some[2]}`;
    }

    switch (key) {
      case 'temps':
        return /\d+ °C/.exec(text)?.[0] || text;
      case 'space':
        return S.freeSpace(text) === null ? text : `${S.freeSpace(text)}%`;
      case 'pools':
        return shortPools(text);
      case 'power':
        return (sensor.kind === 'snmp' && UPS_POWER[text]) || text;
      case 'battery':
        return text.replace(' %', '%');
      case 'uptime':
        return text.replace(/^Up /, '');
      default:
        return text;
    }
  };

  S.partsOnCard = (sensor) => {
    const parts = sensor.parts || [];
    if (sensor.card) {
      const picked = sensor.card.map((key) => parts.find((part) => part.key === key)).filter(Boolean);
      // an empty card can be on purpose, picks it no longer reports are not
      if (picked.length || !sensor.card.length) {
        return picked;
      }
    }

    const readings = parts.length > 1 ? parts.filter((part) => part.key !== 'health') : parts;
    return readings.slice(0, S.CARD_HOLDS);
  };

  // --- pieces the other views use too ---
  S.quiet = (text) => `<span class="sn-quiet">${esc(text)}</span>`;

  S.meter = (percent) => `
    <span class="sn-meter"><i data-pct="${Math.max(2, Math.round(percent))}"></i></span>`;

  const isUps = (sensor) => sensor.kind === 'snmp' && (sensor.parts || []).some((part) => part.key === 'battery');

  // the icon of the link it watches, or the one of its kind
  S.picture = (sensor) => {
    const icon = S.linkIcons[sensor.id];
    return icon ? `<img src="${esc(icon)}" alt="">` : svg(isUps(sensor) ? 'power' : S.KINDS[sensor.kind].icon);
  };

  S.face = (sensor) => `
    <span class="sn-face${S.linkIcons[sensor.id] ? '' : ' glyph'}">
      ${S.picture(sensor)}
      <i class="sn-badge">${svg(S.STATUSES[sensor.status].icon)}</i>
    </span>`;

  S.title = (sensor) => `
    <span class="sn-title">
      <b>${esc(sensor.name)}</b>
      ${sensor.status === 'up' ? '' : `<em>${S.statusName(sensor)}</em>`}
    </span>`;

  // --- the card ---
  function readings(sensor) {
    const parts = S.partsOnCard(sensor);
    if (!parts.length) {
      return S.quiet('Nothing picked for its card');
    }

    const cells = parts.map((part) => `
      <span class="${esc(part.state)}" data-tip="${esc(`${part.name}: ${part.now}`)}">
        <small>${esc(S.shortName(sensor, part))}</small>
        <b>${esc(S.shortReading(sensor, part))}</b>
      </span>`);
    return `<span class="sn-cells">${cells.join('')}</span>`;
  }

  // days on a certificate or free space on a drive
  function percentLeft({ kind, note }) {
    if (kind !== 'cert') {
      return S.freeSpace(note);
    }
    const days = /(\d+) day/.exec(note || '');
    if (days) {
      return Math.min(100, (days[1] / 90) * 100);
    }
    return /today/.test(note || '') ? 0 : null;
  }

  function foot(sensor) {
    if (sensor.status === 'paused') {
      return S.quiet('No checks or alerts while paused');
    }
    if (sensor.status === 'wait') {
      return S.quiet(`Checks resume when ${sensor.waits} is up`);
    }
    if (sensor.status === 'new') {
      return S.quiet('First check in progress');
    }
    if (S.isTimed(sensor)) {
      return sensor.recent.length < 2 ? S.quiet('First checks in progress') : S.responseCurve(sensor.recent);
    }
    if (sensor.parts?.length) {
      return readings(sensor);
    }

    const left = percentLeft(sensor);
    if (sensor.status !== 'down' && left !== null) {
      return S.meter(left);
    }
    return S.quiet(S.isOnComputer(sensor.kind) ? `Checked by the client on ${sensor.target}` : S.address(sensor));
  }

  S.card = (sensor) => {
    const drag = has('sensors.edit') ? ` draggable="true" data-drag="${esc(sensor.id)}"` : '';
    const tip = `${sensor.name} · ${S.checkName(sensor)} · ${S.address(sensor)}`;
    return `
      <div class="ltile sn-card s-${sensor.status}" data-open="${esc(sensor.id)}"${drag}>
        <button type="button" class="lgo" aria-label="${esc(sensor.name)}" data-tip="${esc(tip)}">
          ${S.face(sensor)}
          <span class="sn-main">
            ${S.title(sensor)}
            <small>${esc(S.reading(sensor))}</small>
            <span class="sn-foot">${foot(sensor)}</span>
          </span>
        </button>
      </div>`;
  };
})();
