// What the window of one sensor shows on each of its tabs
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, count, listed, when, facts } = R;
  const S = R.sensors;

  // --- its state, in words ---
  function stateText(sensor) {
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
  }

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
        + `If this sensor is still down when ${waits} is back up, an alert is sent then.`;
    }

    const sentences = [
      note,
      checked && `Last checked ${S.shortSince(checked)} ago`,
      alertText(sensor, alertedAt),
    ];
    return `${sentences.filter(Boolean).join('. ')}.`;
  }

  function lastResponse(sensor) {
    if (!S.answers(sensor)) {
      return '-';
    }
    if (sensor.kind === 'cert') {
      return S.daysLeft(sensor.note);
    }
    return sensor.ms === null ? '-' : S.milliseconds(sensor.ms);
  }

  // --- Status ---
  function dependencies(sensor) {
    const parent = S.find(sensor.dependsOn);
    const names = S.all.filter(({ dependsOn }) => dependsOn === sensor.id).map(({ name }) => name);
    const lines = [];
    if (parent) {
      lines.push(`Depends on <b>${esc(parent.name)}</b>. While that sensor is down, this one shows as Unreachable and does not alert.`);
    }
    if (names.length === 1) {
      lines.push(`<b>${esc(names[0])}</b> depends on this sensor. While this sensor is down, that sensor does not alert.`);
    }
    if (names.length > 1) {
      lines.push(`<b>${esc(listed(names))}</b> depend on this sensor. While this sensor is down, those sensors do not alert.`);
    }
    if (!lines.length) {
      return '';
    }
    return `<div class="sv-deps">${lines.map((line) => `<p>${svg('link')}<span>${line}</span></p>`).join('')}</div>`;
  }

  const EVENTS = {
    down: { name: 'Down', look: 's-down' },
    up: { name: 'Up', look: 's-up' },
    warn: { name: 'Warning', look: 's-warn' },
    email: { name: 'Alert sent', look: 's-new' },
    problem: { name: 'Alert failed', look: 's-down' },
    pause: { name: 'Paused', look: 's-paused' },
    resume: { name: 'Resumed', look: 's-new' },
  };

  function eventRow({ at, what, text }) {
    const { name, look } = EVENTS[what];
    return `
      <div class="row still ${look}">
        <time>${esc(when(at))}</time>
        <span class="t">
          <b>${name}</b>
          <span>${esc(text)}</span>
        </span>
      </div>`;
  }

  function eventList(events) {
    if (!events.length) {
      return '';
    }
    return `<div class="rows sv-events">${events.slice(0, 40).map(eventRow).join('')}</div>`;
  }

  const stat = (value, label) => `<div><b>${esc(value)}</b><span>${label}</span></div>`;

  const statusTab = ({ sensor, up24, up7, events, alerted }) => `
    ${dependencies(sensor)}
    <div class="sv-now s-${sensor.status}">
      <span class="big-ic">${svg('activity')}</span>
      <div>
        <b>${esc(stateText(sensor))}</b>
        <span>${esc(stateNote(sensor, alerted))}</span>
      </div>
    </div>
    <div class="sv-stats">
      ${stat(lastResponse(sensor), 'Response time')}
      ${stat(S.percent(up24) || '-', 'Uptime (24 hours)')}
      ${stat(S.percent(up7) || '-', 'Uptime (7 days)')}
    </div>
    <div class="sv-chart">
      <h3>Response time (last hour)</h3>
      ${S.responseLine(sensor)}
    </div>
    ${eventList(events)}`;

  // --- About it ---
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

  function aboutTab({ sensor }) {
    const parent = S.find(sensor.dependsOn);
    return facts([
      ['Check', esc(S.checkName(sensor))],
      ['Address', esc(S.address(sensor))],
      ['Checked', INTERVALS[sensor.every] || `Every ${sensor.every} seconds`],
      ['Alerts', esc(alertFact(sensor))],
      parent && ['Depends on', esc(parent.name)],
      ['Group', esc(sensor.group || S.NO_GROUP)],
      sensor.tags.length && ['Tags', esc(sensor.tags.join(', '))],
      sensor.checked && ['Last checked', `${S.longSince(sensor.checked)} ago`],
    ], 'sv-does');
  }

  // --- What it reports ---
  function percentOf(text) {
    const free = S.freeSpace(text);
    if (free !== null) {
      return free;
    }
    const leading = /^(\d+(?:\.\d+)?) ?%/.exec(text);
    if (leading) {
      return Math.min(100, Number(leading[1]));
    }
    const some = /^(\d+) of (\d+)/.exec(text);
    return some && Number(some[2]) ? Math.round((100 * some[1]) / some[2]) : null;
  }

  function readingRow(part, button = '') {
    const now = part.now || '';
    const percent = percentOf(now);
    return `
      <div class="sv-row ${esc(part.state)}">
        <em>${esc(part.name)}</em>
        ${percent === null ? '<span></span>' : S.meter(percent)}
        <b data-tip="${esc(now)}">${esc(now)}</b>
        ${button}
      </div>`;
  }

  const readingsTab = ({ sensor }) => `
    <div class="sv-rows">${sensor.parts.map((part) => readingRow(part)).join('')}</div>`;

  // --- On its card ---
  const placeButton = ({ data, icon, name, isOff = false }) => `
    <button type="button" class="icon" ${data} aria-label="${name}" data-tip="${name}"${isOff ? ' disabled' : ''}>${svg(icon)}</button>`;

  function placeButtons(part, index, last) {
    const key = esc(part.key);
    return `
      <span class="sv-place-do">
        ${placeButton({ data: `data-sv-move="${key}" data-by="-1"`, icon: 'chevron-up', name: 'Move up', isOff: index === 0 })}
        ${placeButton({ data: `data-sv-move="${key}" data-by="1"`, icon: 'chevron-down', name: 'Move down', isOff: index === last })}
        ${placeButton({ data: `data-sv-off="${key}"`, icon: 'x', name: 'Take off its card' })}
      </span>`;
  }

  function place(sensor, parts, index) {
    const part = parts[index];
    if (!part) {
      return `<div class="sv-place free"><i>${index + 1}</i><em>Empty</em></div>`;
    }
    return `
      <div class="sv-place ${esc(part.state)}">
        <i>${index + 1}</i>
        <em>${esc(part.name)}</em>
        <b data-tip="${esc(part.now)}">${esc(S.shortReading(sensor, part))}</b>
        ${has('sensors.edit') ? placeButtons(part, index, parts.length - 1) : ''}
      </div>`;
  }

  function notOnCard(sensor, parts) {
    const others = sensor.parts.filter((part) => !parts.includes(part));
    if (!others.length) {
      return '<p class="hint">All of it is on its card.</p>';
    }

    const canEdit = has('sensors.edit');
    const isFull = parts.length >= S.CARD_HOLDS;
    const rows = others.map((part) => readingRow(part, !canEdit ? '' : `
      <button type="button" class="small" data-sv-on="${esc(part.key)}"${isFull ? ' disabled' : ''}>Put on its card</button>`));
    const full = canEdit && isFull
      ? `<p class="hint">A card shows ${S.CARD_HOLDS}. Take one off to put another on.</p>`
      : '';
    return rows.join('') + full;
  }

  function cardTab({ sensor }) {
    const parts = S.partsOnCard(sensor);
    const places = Array.from({ length: S.CARD_HOLDS }, (_, index) => place(sensor, parts, index));
    const hasSame = S.all.filter(({ kind }) => kind === sensor.kind).length > 1;
    const same = has('sensors.edit') && hasSame
      ? `<button type="button" class="small" data-sv-same>Same for every ${esc(S.kindName(sensor))} sensor</button>`
      : '';
    return `
      <div class="sv-cardpane">
        <div>
          <p class="sv-rule"><span>On its card, in this order</span></p>
          ${places.join('')}
          <p class="sv-rule"><span>Everything else it reports</span></p>
          ${notOnCard(sensor, parts)}
        </div>
        <div class="sv-cardside">
          <p class="sv-cap">Its card on the page</p>
          <div class="ltiles sn-tiles sv-prev" inert>${S.card(sensor)}</div>
          ${same}
        </div>
      </div>`;
  }

  // --- the tabs ---
  function readingsTone(parts) {
    if (parts.some(({ state }) => state === 'bad')) {
      return 'red';
    }
    return parts.some(({ state }) => state === 'warn') ? 'amber' : '';
  }

  S.windowTabs = (sensor) => {
    const status = { key: 'now', icon: 'history', name: 'Status', html: statusTab };
    const about = { key: 'about', icon: 'info', name: 'About it', html: aboutTab };
    if (!sensor.parts?.length) {
      return [status, about];
    }
    return [
      {
        key: 'reads',
        icon: 'activity',
        name: 'What it reports',
        note: sensor.parts.length,
        tone: readingsTone(sensor.parts),
        html: readingsTab,
      },
      status,
      about,
      {
        key: 'card',
        icon: 'view-tiles',
        name: 'On its card',
        note: `${S.partsOnCard(sensor).length} of ${S.CARD_HOLDS}`,
        html: cardTab,
      },
    ];
  };

  // --- its Actions menu ---
  const menuItem = (action, icon, name, end = '') => `
    <button type="button" role="menuitem" data-sv-do="${action}">${svg(icon)}<span>${name}</span>${end}</button>`;

  S.actionsMenu = (sensor) => {
    const canEdit = has('sensors.edit');
    const pause = sensor.paused
      ? menuItem('resume', 'play', 'Resume')
      : menuItem('pause', 'pause', 'Pause', svg('right', 'go'));
    return [
      canEdit && menuItem('check', 'refresh', 'Check now'),
      canEdit && pause,
      has('sensors.alerts') && menuItem('test', 'bell', 'Send a test alert'),
      canEdit && `<hr>${menuItem('edit', 'edit', 'Edit')}`,
    ].filter(Boolean).join('');
  };

  S.pauseMenu = (sensor) => {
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

    const dependents = S.dependents(sensor.id).filter(({ status }) => status !== 'paused').length;
    const others = !dependents ? '' : `
      <label class="sv-menu-all">
        <input type="checkbox" id="sv-menu-deps" checked>
        Also pause ${dependents === 1 ? 'the dependent sensor' : count(dependents, 'dependent sensor')}
      </label>`;
    return `
      <span class="sv-menu-h">Pause ${esc(sensor.name)}</span>
      ${choices.join('')}
      ${others}`;
  };
})();
