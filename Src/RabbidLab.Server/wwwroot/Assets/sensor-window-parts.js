// The checks in the window of a device: what each one said, its settings and its history. And the Actions menu
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, count, listed, when } = R;
  const S = R.sensors;

  // --- its state, in words ---
  S.stateText = (sensor) => {
    const since = sensor.since ? S.longSince(sensor.since) : '';
    switch (sensor.status) {
      case 'down':
        return `Down for ${since || 'a moment'}`;
      case 'wait':
        return `Unreachable (${sensor.waits} is down)`;
      case 'up':
        return since ? `Up for ${since}` : 'Up';
      case 'warn':
        return 'Needs attention';
      case 'paused':
        return sensor.pausedUntil ? `Paused until ${S.clock(sensor.pausedUntil)}` : 'Paused';
      default:
        return 'Not checked yet';
    }
  };

  function alertText({ status, alert }, alertedAt) {
    if (status !== 'down') {
      return '';
    }
    if (alertedAt) {
      return `Alert sent ${when(alertedAt)}`;
    }
    if (alert.after < 0) {
      return 'Alerts are disabled';
    }
    return alert.after ? `Alerts after ${R.mins(alert.after)} down` : 'Alerts immediately';
  }

  function stateNote(sensor, alertedAt) {
    const { status, note, waits, checked } = sensor;
    if (status === 'paused') {
      return `Checks and alerts are paused.${sensor.pausedUntil ? ' Resumes automatically.' : ''}`;
    }
    if (status === 'wait') {
      return `${note || 'No response'}. No alert is sent while ${waits} is down. `
        + `If this check is still down when ${waits} is back up, an alert is sent then.`;
    }

    const sentences = [
      note,
      checked && `Last checked ${S.shortSince(checked)} ago`,
      alertText(sensor, alertedAt),
    ];
    return `${sentences.filter(Boolean).join('. ')}.`;
  }

  function dependencies(sensor) {
    const parent = S.find(sensor.dependsOn);
    const names = S.all.filter(({ dependsOn }) => dependsOn === sensor.id).map(({ name }) => name);
    const lines = [];
    if (parent) {
      lines.push(`Depends on <b>${esc(parent.name)}</b>. While it is down, this check shows as Unreachable and does not alert.`);
    }
    if (names.length === 1) {
      lines.push(`<b>${esc(names[0])}</b> depends on this check and does not alert while it is down.`);
    }
    if (names.length > 1) {
      lines.push(`<b>${esc(listed(names))}</b> depend on this check and do not alert while it is down.`);
    }
    return lines.map((line) => `<p>${line}</p>`).join('');
  }

  // --- its numbers ---
  function lastResponse(sensor) {
    if (!S.answers(sensor)) {
      return '-';
    }
    if (sensor.kind === 'cert') {
      return S.daysLeft(sensor.note);
    }
    return sensor.ms === null ? '-' : S.milliseconds(sensor.ms);
  }

  const number = (label, value) => `
    <div>
      <dt>${label}</dt>
      <dd>${esc(value)}</dd>
    </div>`;

  const responseChart = (sensor) => `
    <h4>Response time (last hour)</h4>
    <div class="sv-chart">${S.responseLine(sensor)}</div>`;

  // --- its settings ---
  const INTERVALS = {
    30: 'Every 30 seconds',
    60: 'Every minute',
    300: 'Every 5 minutes',
    3600: 'Every hour',
  };

  function alertFact({ type, alert }) {
    if (alert.after < 0) {
      return 'No alerts';
    }
    const wait = alert.after ? `after ${alert.after === 60 ? '1 hour' : `${alert.after} min`}` : 'immediately';
    return `${S.findType(type)?.name || 'Alert'}, ${wait}`;
  }

  function settingsOf(sensor) {
    const parent = S.find(sensor.dependsOn);
    return [
      { name: 'Name', value: sensor.name },
      { name: 'Check', value: S.checkName(sensor) },
      { name: 'Address', value: S.address(sensor) },
      { name: 'Checked', value: INTERVALS[sensor.every] || `Every ${sensor.every} seconds` },
      { name: 'Alerts', value: alertFact(sensor) },
      parent && { name: 'Depends on', value: parent.name },
      { name: 'Group', value: sensor.group || S.NO_GROUP },
      sensor.tags.length && { name: 'Tags', value: sensor.tags.join(', ') },
    ].filter(Boolean);
  }

  // --- what happened ---
  const EVENTS = {
    down: { name: 'Down', tone: 'bad' },
    up: { name: 'Up', tone: 'ok' },
    warn: { name: 'Warning', tone: 'warn' },
    email: { name: 'Alert sent' },
    problem: { name: 'Alert failed', tone: 'bad' },
    pause: { name: 'Paused' },
    resume: { name: 'Resumed' },
  };
  const MOST_EVENTS = 40;

  const HISTORY = [
    { name: 'Time', text: ({ at }) => when(at), isShort: true },
    { name: 'Event', text: ({ what }) => EVENTS[what].name, tone: ({ what }) => EVENTS[what].tone, isShort: true },
    { name: 'Details', text: ({ text }) => text },
  ];

  // --- all of it ---
  const titled = (title, html) => `<h4>${title}</h4>${html}`;

  function partRows(parts) {
    return parts.map(({ name, now, state }) => ({ name, value: now, state: state === 'ok' ? '' : state }));
  }

  S.checkPane = ({ sensor, up24, up7, events, alerted }) => `
    <div class="sv-now s-${sensor.status}">
      <b>${esc(S.stateText(sensor))}</b>
      <p>${esc(stateNote(sensor, alerted))}</p>
      ${dependencies(sensor)}
    </div>
    <dl class="sv-numbers">
      ${sensor.kind === 'cert' ? number('Certificate', lastResponse(sensor)) : ''}
      ${S.isTimed(sensor) ? number('Response time', lastResponse(sensor)) : ''}
      ${number('Uptime (24 hours)', S.percent(up24) || '-')}
      ${number('Uptime (7 days)', S.percent(up7) || '-')}
    </dl>
    ${S.isTimed(sensor) ? responseChart(sensor) : ''}
    ${sensor.parts?.length ? titled('What it reports', S.valueTable(partRows(sensor.parts))) : ''}
    ${titled('Settings', S.valueTable(settingsOf(sensor), 'settings'))}
    ${events.length ? titled('History', S.windowTable(HISTORY, events.slice(0, MOST_EVENTS))) : ''}`;

  // --- its Actions menu ---
  const menuItem = (action, icon, name, end = '') => `
    <button type="button" role="menuitem" data-sv-do="${action}">${svg(icon)}<span>${name}</span>${end}</button>`;

  // title says which check it is for, when it isn't for all of them
  S.actionsMenu = (sensors, title) => {
    const canEdit = has('sensors.edit');
    const paused = sensors.filter((sensor) => sensor.paused).length;
    const items = [
      canEdit && `${menuItem('edit', 'edit', 'Edit')}<hr>`,
      title && `<span class="sv-menu-h">${esc(title)}</span>`,
      canEdit && menuItem('check', 'refresh', 'Check now'),
      canEdit && paused < sensors.length && menuItem('pause', 'pause', 'Pause', svg('right', 'go')),
      canEdit && paused > 0 && menuItem('resume', 'play', 'Resume'),
      has('sensors.alerts') && menuItem('test', 'alert', 'Send a test alert'),
    ];
    return items.filter(Boolean).join('');
  };

  function dependentsOf(sensors) {
    const found = new Set(sensors.flatMap(({ id }) => S.dependents(id)));
    return [...found].filter((sensor) => sensor.status !== 'paused' && !sensors.some(({ id }) => id === sensor.id));
  }

  S.pauseMenu = (sensors, title) => {
    const now = Date.now();
    const morning = new Date(now);
    morning.setDate(morning.getDate() + 1);
    morning.setHours(8, 0, 0, 0);

    const choices = [
      { minutes: 15, name: 'For 15 minutes' },
      { minutes: 60, name: 'For 1 hour' },
      { minutes: 240, name: 'For 4 hours' },
      { minutes: Math.ceil((morning - now) / 60000), name: 'Until 8:00 AM tomorrow', end: morning },
      { minutes: 0, name: 'Until resumed' },
    ].map(({ minutes, name, end }) => `
      <button type="button" role="menuitem" data-mins="${minutes}">
        <span>${name}</span>
        ${minutes ? `<small>${esc(S.clock(end || now + minutes * 60000))}</small>` : ''}
      </button>`);

    const dependents = dependentsOf(sensors).length;
    const others = !dependents ? '' : `
      <label class="sv-menu-all">
        <input type="checkbox" id="sv-menu-deps" checked>
        Also pause ${dependents === 1 ? 'the dependent sensor' : count(dependents, 'dependent sensor')}
      </label>`;
    return `
      <span class="sv-menu-h">Pause ${esc(title)}</span>
      ${choices.join('')}
      ${others}`;
  };
})();
