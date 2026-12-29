// Settings, Alert rules: every alert in one list with its alert type, then grouping and quiet hours
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const T = R.alertTypes;
  const C = R.channels;
  const built = R.builtInAlerts;
  const { $, esc, svg, get, send, say, panel, toast, ell, muted, options } = R;

  const STATES = { on: 'Alerts', off: 'Logged only', none: 'Not detected' };
  const NEW_TYPE = '+new';

  const canSee = () => A.canSee();
  const isShown = () => R.where()[0] === 'settings' && R.where()[1] === 'alerts' && canSee();
  let show = 'all';

  // --- the rows ---
  // type is an alert type's id, or none (not sent), own (its own notifications), each (set per sensor or link) or null (can't be detected)
  function builtInRow(alert) {
    const settings = T.settings().now.rules[alert.key] || {};
    const row = {
      id: `built-in:${alert.key}`,
      alert,
      area: alert.area,
      name: alert.name,
      severity: alert.severity,
      trigger: built.trigger(alert.key, settings),
      state: 'on',
      type: 'each',
    };
    if (alert.each) {
      return row;
    }

    const to = settings.to || [];
    row.to = to;
    if (settings.on && T.find(settings.type)) {
      row.type = settings.type;
    } else if (settings.on && to.length) {
      row.type = 'own';
    } else {
      row.type = 'none';
      row.state = 'off';
    }
    return row;
  }

  function ruleRow(rule) {
    return {
      id: `rule:${rule.id}`,
      rule,
      area: A.areaOf(rule),
      name: A.nameOf(rule),
      severity: rule.severity,
      trigger: A.withLimits(rule),
      note: A.eventOf(rule.event)?.note,
      to: A.recipients(rule).map((channel) => channel.id),
      state: rule.on ? 'on' : 'off',
      type: rule.on ? 'own' : 'none',
    };
  }

  function eventRow(event) {
    return {
      id: `event:${event.id}`,
      event,
      area: event.area,
      name: event.name,
      severity: event.severity,
      trigger: event.notYet ? event.name : `${event.name}, each time`,
      note: event.notYet || event.note,
      state: event.notYet ? 'none' : 'off',
      type: event.notYet ? null : 'none',
    };
  }

  // one with conditions of its own leaves the plain one still worth listing
  function coversEvent(rule, event) {
    return rule.event === event.id && !rule.conditions.length && rule.times === event.times;
  }

  function allRows() {
    if (!T.settings()) {
      return [];
    }
    const rows = built.LIST.map(builtInRow);
    if (!A.data()) {
      return rows;
    }

    const rules = A.data().rules.filter((rule) => !rule.about);
    const events = A.data().events.filter((event) => (
      !built.SAME_EVENTS.includes(event.id) && !rules.some((rule) => coversEvent(rule, event))
    ));
    return [...rows, ...rules.map(ruleRow), ...events.map(eventRow)];
  }

  const findRow = (id) => allRows().find((row) => row.id === id);

  // one from the Alerts page has its own notifications, never an alert type
  const isFromAlertsPage = (row) => Boolean(row.rule || row.event);

  function typeWord(row) {
    if (row.type === null) {
      return 'Not available';
    }
    if (row.type === 'each') {
      return row.alert.each === 'link' ? 'Each link’s' : 'Each sensor’s';
    }
    return { none: 'Don’t alert', own: 'Its own notifications' }[row.type] || T.find(row.type).name;
  }

  const recipientIds = (row) => (row.type === 'own' ? row.to : T.find(row.type)?.to || []);

  function sendsTo(row) {
    if (row.type === null || row.type === 'each') {
      return '-';
    }
    return row.type === 'none' ? 'Not sent' : C.names(recipientIds(row)) || 'No notifications';
  }

  function picture(row, look = 'ar-ric') {
    return row.alert ? built.picture(row.alert, look) : A.areaPicture(row.area, `ric ev ${look}`);
  }

  function typeSelect(row) {
    if (row.type === null) {
      return `<span class="muted" data-tip="${esc(row.note)}">Not available</span>`;
    }
    if (row.type === 'each') {
      return muted(typeWord(row));
    }

    const choices = [['none', 'Don’t alert']];
    let makeNew = '';
    if (isFromAlertsPage(row)) {
      choices.push(['own', 'Its own notifications']);
    } else {
      makeNew = R.newChoice(NEW_TYPE, 'New alert type…');
      choices.push(...T.list().map((type) => [type.id, type.name]));
    }
    // from before alert types
    if (row.alert && row.type === 'own') {
      choices.push(['own', 'Its own notifications']);
    }
    return `
      <select class="ar-sel" data-ar-type="${esc(row.id)}" aria-label="${esc(`Alert type for ${row.name}`)}">
        ${makeNew}${options(choices, row.type)}
      </select>`;
  }

  // --- the list ---
  const order = (names, name) => Object.keys(names).indexOf(name);

  const COLUMNS = [
    {
      key: 'name',
      label: 'Alert',
      w: 300,
      fixed: true,
      get: (row) => row.name,
      cell: (row) => `<div class="who">${picture(row)}<b class="ell">${esc(row.name)}</b></div>`,
    },
    {
      key: 'area',
      label: 'Area',
      w: 150,
      on: true,
      get: (row) => order(A.AREA_ICONS, row.area),
      text: (row) => row.area,
      cell: (row) => ell(row.area),
    },
    {
      key: 'sev',
      label: 'Severity',
      w: 100,
      on: true,
      get: (row) => order(A.SEVERITIES, row.severity),
      text: (row) => A.severityWord(row.severity),
      cell: (row) => A.severityBadge(row.severity),
    },
    { key: 'type', label: 'Alert type', w: 190, on: true, get: typeWord, cell: typeSelect },
    {
      key: 'state',
      label: 'Today',
      w: 130,
      on: true,
      get: (row) => order(STATES, row.state),
      text: (row) => STATES[row.state],
      cell: (row) => `<span class="ar-st ${row.state}">${STATES[row.state]}</span>`,
    },
    {
      key: 'to',
      label: 'Sends to',
      w: 200,
      on: true,
      get: sendsTo,
      cell: (row) => ell(sendsTo(row), row.state === 'on' && row.type !== 'each' ? '' : 'muted'),
    },
    { key: 'when', label: 'Trigger', w: 360, get: (row) => row.trigger, cell: (row) => ell(row.trigger) },
  ];

  function shownRows() {
    const typed = $('ar-find').value.trim().toLowerCase();
    return allRows().filter((row) => {
      const words = `${row.name} ${row.trigger} ${row.area} ${typeWord(row)}`.toLowerCase();
      return (show === 'all' || row.state === show) && words.includes(typed);
    });
  }

  const grid = R.grid({
    el: $('ar-table'),
    key: 'alertlist',
    sort: { key: 'name', dir: 1 },
    group: { on: true, keys: ['area'] },
    lead: R.grid.tickColumn('arTick'),
    cols: COLUMNS,
    row: (row) => ` data-row="${esc(row.id)}"`,
    rowClass: (row) => (row.state === 'on' ? '' : 'off'),
    empty: () => 'No alerts match.',
    loading: () => !T.settings(),
    redraw: drawList,
    picked: () => list.rows().length,
  });

  const list = R.tickedList({
    table: $('ar-table'),
    attr: 'arTick',
    grid: () => grid,
    rows: shownRows,
    file: 'alert-rules',
    changed: () => R.grid.actions($('ar-act'), list.rows().length, 'Select alerts first'),
    open: (id) => {
      if (panel.shows('alert-row', id)) {
        panel.close();
      } else {
        openAlert(id);
      }
    },
  });

  function drawList() {
    grid.draw(shownRows());
    grid.tools($('ar-tools'), $('ar-rows'));
    list.draw();
  }

  function drawTypes(rows) {
    const typeButton = (id, name, to) => `
      <button type="button" class="ar-type${panel.shows('alert-type', id) ? ' on' : ''}" data-ar-tchip="${esc(id)}">
        <b>${esc(name)}</b>
        <small>${rows.filter((row) => row.type === id).length}</small>
        ${to}
      </button>`;
    const buttons = T.list().map((type) => typeButton(type.id, type.name, C.chips(type.to)));
    buttons.push(typeButton('none', 'Don’t alert', '<span class="np-chip none">Not sent</span>'));
    $('ar-types').innerHTML = buttons.join('');
    $('ar-types-n').textContent = T.list().length;
  }

  function drawFilter(rows) {
    const buttons = [['all', 'All'], ...Object.entries(STATES)].map(([state, name]) => {
      const matching = rows.filter((row) => state === 'all' || row.state === state);
      return `
        <button type="button" data-ar-show="${state}" aria-pressed="${show === state}">${name}<small>${matching.length}</small></button>`;
    });
    $('ar-show').innerHTML = buttons.join('');
  }

  function drawHours() {
    const { now: { quiet }, gather } = T.settings();
    $('ar-gather').checked = gather.on;
    R.press($('ar-secs'), 'secs', gather.secs);
    $('ar-quiet').checked = quiet.on;
    $('ar-from').value = quiet.from;
    $('ar-to').value = quiet.to;
    $('ar-down').checked = quiet.downStillGoes;
    $('ar-quiet-now').hidden = !quiet.now;
  }

  function draw() {
    if (!isShown() || !T.settings()) {
      return;
    }
    const rows = allRows();
    $('ar-all-n').textContent = rows.length;
    drawTypes(rows);
    drawFilter(rows);
    drawList();
    drawHours();
    drawPanel();
  }

  async function reload() {
    try {
      await Promise.all([T.load(), A.load(), C.load()]);
      say('ar-problem', '');
    } catch (error) {
      say('ar-problem', error.message);
      if (!T.settings()) {
        R.skeleton($('ar-types'), '');
        R.skeleton($('ar-table'), '');
      }
    }
    draw();
  }

  // --- changing them ---
  async function setType(row, type) {
    const on = type !== 'none';
    if (row.alert) {
      T.take(await send(`/api/alerts/rules/${row.alert.key}`, on ? { on, type } : { on }));
    } else if (row.rule) {
      await A.post(`rules/${row.rule.id}`, { on });
    } else if (on) {
      await A.add(row.event);
    }
  }

  function canHave(row, type) {
    if (row.type === null || row.type === 'each') {
      return false;
    }
    return type === 'none' || isFromAlertsPage(row) === (type === 'own');
  }

  async function assign(rows, type) {
    const able = rows.filter((row) => canHave(row, type));
    if (!able.length) {
      toast('Nothing changed.', 'An alert from the Alerts page is sent to its own notifications. Open it to change them.');
      return;
    }

    const { problem } = await R.sendEach(able, (row) => setType(row, type));
    draw();
    if (problem) {
      toast('The operation failed.', problem, { tone: 'warn' });
      return;
    }
    const word = typeWord({ type });
    toast('Saved.', able.length === 1 ? `${able[0].name}: ${word}.` : `${able.length} alerts set to ${word}.`);
  }

  function pickType({ target }) {
    if (!target.matches('[data-ar-type]')) {
      return;
    }
    const row = findRow(target.dataset.arType);
    if (target.value === NEW_TYPE) {
      // the old one stays until the new one is saved
      target.value = row.type;
      T.open('', (id) => assign([row], id));
    } else {
      assign([row], target.value);
    }
  }

  $('ar-table').addEventListener('change', pickType);
  $('ar-find').addEventListener('input', drawList);
  $('ar-show').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ar-show]');
    if (button) {
      show = button.dataset.arShow;
      drawFilter(allRows());
      drawList();
    }
  });
  $('ar-act').addEventListener('click', () => {
    list.openActions($('ar-act'), {
      first: [
        ...T.list().map((type) => ({ act: type.id, label: `Send with ${type.name}` })),
        { act: 'none', label: 'Don’t alert' },
      ],
      pick: assignTicked,
    });
  });

  function assignTicked(type, rows) {
    list.clear();
    assign(rows, type);
  }

  // --- the side panel: an alert ---
  function previewHtml(row) {
    const app = esc(R.app());
    return `
      <div class="ar-msg">
        <span class="ar-av" aria-hidden="true">RL</span>
        <div class="ar-mbody">
          <p class="ar-mwho"><b>${app}</b><i>App</i><time>${esc(R.clock(Date.now()))}</time></p>
          <div class="ar-mcard ${row.severity}">
            <p class="ar-mtag">${A.severityWord(row.severity)}</p>
            <p class="ar-mtitle">${esc(row.name)}</p>
            <p class="ar-mline">${esc(row.trigger)}</p>
            <p class="ar-mfoot">${app}</p>
          </div>
        </div>
      </div>
      <p class="hint ar-note">An example of how it arrives in Discord, Teams, Slack or ntfy.</p>`;
  }

  function alertButtons(row) {
    const isLink = row.alert?.each === 'link';
    const canEdit = row.rule || (row.alert && R.alertRuleWindow.canEdit(row.alert.key));
    return [
      canEdit && R.editButton('data-ar-edit', ''),
      row.type === 'each' && R.qa('data-ar-goto', isLink ? 'link' : 'activity', isLink ? 'Open Links' : 'Open Sensors'),
      row.rule?.on && R.qa('data-ar-test', 'bell', 'Send test'),
      row.state === 'on' && row.type !== 'each' && R.qa('data-ar-mute', 'x', 'Don’t alert'),
    ].filter(Boolean).join('');
  }

  function drawAlert(row) {
    const sensors = row.alert && T.settings().counts[row.alert.key];
    const buttons = alertButtons(row);
    const facts = [
      ['Severity', A.severityBadge(row.severity)],
      ['Alert type', esc(typeWord(row))],
      ['Today', STATES[row.state]],
    ];
    if (sensors) {
      facts.push(['Sensors', sensors.count]);
    }

    const note = row.note ? `<p class="hint ar-note">${esc(row.note)}</p>` : '';
    const sentTo = row.type === 'none' ? '<span class="np-chip none">Not sent</span>' : C.chips(recipientIds(row));
    const type = row.type === null || row.type === 'each' ? '' : R.section('Alert type', `
      <div class="ar-prow">
        ${typeSelect(row)}
        <span class="ar-to">${sentTo}</span>
      </div>`);

    panel.body.innerHTML = `
      ${R.pictureHead(picture(row, 'dw-pic'), row.name, row.area)}
      ${buttons ? `<div class="dw-bar">${buttons}</div>` : ''}
      ${R.strip(facts)}
      ${R.section('Trigger', `<p class="ar-p">${esc(row.trigger)}</p>${note}`)}
      ${type}
      ${R.section('Preview', previewHtml(row))}`;
  }

  function openAlert(id) {
    drawAlert(findRow(id));
    panel.open('alert-row', id);
    drawTypes(allRows());
  }

  // --- the side panel: an alert type ---
  function drawType(id) {
    const type = T.find(id);
    const rows = allRows().filter((row) => row.type === id);
    const facts = [['Alerts', rows.length]];
    if (type) {
      facts.push(['Sensors and links', esc(T.usedBy(id) || 'None')]);
      facts.push(['New sensors', id === T.settings().now.startType ? 'Start with it' : 'No']);
    }

    const picked = `<span class="ric dw-pic">${svg(type ? 'bell' : 'x')}</span>`;
    const about = type ? `Sends to ${C.names(type.to) || 'no notifications'}` : 'These alerts are not sent.';
    const alertRows = rows.map((row) => `
      <button type="button" class="mrow ar-pitem" data-ar-item="${esc(row.id)}">
        ${picture(row)}<b class="ell">${esc(row.name)}</b>${A.severityBadge(row.severity)}
      </button>`);

    panel.body.innerHTML = `
      ${R.pictureHead(picked, type ? type.name : 'Don’t alert', about)}
      ${type ? `<div class="dw-bar">${R.editButton('data-ar-tedit', '')}</div>` : ''}
      ${R.strip(facts)}
      ${type ? R.section('Recipients', `<div class="ar-to">${C.chips(type.to)}</div>`) : ''}
      ${R.section(`Alerts <small>${rows.length}</small>`, rows.length
        ? `<div class="dw-list">${alertRows.join('')}</div>`
        : R.none('None.'))}`;
  }

  function drawPanel() {
    if (panel.is('alert-row')) {
      const row = findRow(panel.key);
      if (row) {
        drawAlert(row);
      } else {
        panel.close();
      }
    } else if (panel.is('alert-type')) {
      if (panel.key === 'none' || T.find(panel.key)) {
        drawType(panel.key);
      } else {
        panel.close();
      }
    }
  }

  $('ar-types').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ar-tchip]');
    if (!button) {
      return;
    }
    const id = button.dataset.arTchip;
    if (panel.shows('alert-type', id)) {
      panel.close();
    } else {
      drawType(id);
      panel.open('alert-type', id);
    }
    drawTypes(allRows());
  });

  panel.el.addEventListener('close', () => {
    if (isShown() && T.settings()) {
      drawTypes(allRows());
    }
  });
  panel.el.addEventListener('change', (event) => {
    if (panel.is('alert-row')) {
      pickType(event);
    }
  });
  panel.el.addEventListener('click', ({ target }) => {
    if (panel.is('alert-type')) {
      const item = target.closest('[data-ar-item]');
      if (item) {
        openAlert(item.dataset.arItem);
      } else if (target.closest('[data-ar-tedit]')) {
        T.open(panel.key);
      }
      return;
    }

    const row = panel.is('alert-row') && findRow(panel.key);
    if (!row) {
      return;
    }
    if (target.closest('[data-ar-edit]')) {
      if (row.rule) {
        A.edit(row.rule.id);
      } else {
        R.alertRuleWindow.open(row.alert.key);
      }
    } else if (target.closest('[data-ar-goto]')) {
      location.hash = row.alert.each === 'link' ? '#links' : '#sensors';
    } else if (target.closest('[data-ar-mute]')) {
      assign([row], 'none');
    } else if (target.closest('[data-ar-test]')) {
      A.test(row.rule);
    }
  });

  // --- grouping and quiet hours ---
  const halfHours = options(R.halfHours, '');
  $('ar-from').innerHTML = halfHours;
  $('ar-to').innerHTML = halfHours;

  async function saveHours(change) {
    try {
      T.take(await send('/api/alerts/quiet', change));
      say('ar-problem', '');
    } catch (error) {
      say('ar-problem', error.message);
      draw();
    }
  }

  async function saveGrouping(change) {
    try {
      await send('/api/sensors/gather', { ...T.settings().gather, ...change });
      T.take(await get('/api/alerts'));
      say('ar-problem', '');
    } catch (error) {
      say('ar-problem', error.message);
      draw();
    }
  }

  $('ar-quiet').addEventListener('change', ({ target }) => saveHours({ on: target.checked }));
  $('ar-from').addEventListener('change', ({ target }) => saveHours({ from: target.value }));
  $('ar-to').addEventListener('change', ({ target }) => saveHours({ to: target.value }));
  $('ar-down').addEventListener('change', ({ target }) => saveHours({ downStillGoes: target.checked }));
  $('ar-gather').addEventListener('change', ({ target }) => saveGrouping({ on: target.checked }));
  $('ar-secs').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-secs]');
    if (button) {
      saveGrouping({ secs: Number(button.dataset.secs) });
    }
  });

  // --- showing it ---
  $('page-settings').addEventListener('click', ({ target }) => {
    if (target.closest('[data-type-add]')) {
      T.open();
    }
  });
  for (const change of ['rabbidlab:alerts', 'rabbidlab:alert-settings', 'rabbidlab:channels']) {
    document.addEventListener(change, draw);
  }
  document.addEventListener('rabbidlab:show', () => {
    if (isShown()) {
      reload();
    }
  });
  R.live({
    page: isShown,
    hold: () => Boolean(document.activeElement?.matches('[data-ar-type]')),
    every: 15000,
    read: async () => {
      await A.load();
      return get('/api/alerts');
    },
    now: T.settings,
    draw: T.take,
    areas: () => [$('ar-table')],
  });
})();
