// the Alerts page: what can happen, the alerts set up for it, what fired and where alerts go
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const C = R.channels;
  const { $, esc, svg, panel, toast, count, listed, ell, muted, options, nameCell, pictureCell } = R;

  const TABS = [
    { id: 'catalog', name: 'Everything that can happen', icon: 'list' },
    { id: 'rules', name: 'Rules', icon: 'bell' },
    { id: 'fired', name: 'Fired', icon: 'history' },
    { id: 'types', name: 'Where alerts go', icon: 'message' },
  ];
  // the areas down the left, grouped like the sidebar
  const SECTIONS = {
    Lab: ['Sensors and links', 'Devices', 'Network', 'Printers'],
    Directory: ['Domain sign-ins', 'Active Directory'],
    Apps: ['Connected apps'],
    'Rabbid Lab': ['Rabbid Lab'],
  };

  let tab = 'rules';
  let area = '';
  const isShown = () => R.where()[0] === 'alerts';
  const hasAreas = () => tab === 'catalog' || tab === 'rules';
  const canHappen = () => A.data().events.filter((event) => !event.notYet);

  // --- the lists ---
  const order = (names, name) => Object.keys(names).indexOf(name);
  const areaOrder = (name) => A.data().events.findIndex((event) => event.area === name);

  function moreButton(id, name) {
    return `
      <button type="button" class="at-more" data-ea-more="${esc(id)}" data-tip="Actions" aria-label="${esc(`Actions for ${name}`)}">
        ${svg('dots')}
      </button>`;
  }

  function onSwitch(attr, isOn, label) {
    return `<input type="checkbox" class="switch" ${attr}${isOn ? ' checked' : ''} aria-label="${esc(label)}">`;
  }

  function onWord(event) {
    if (event.notYet) {
      return 'Not available yet';
    }
    return A.mainRuleOf(event)?.on ? 'On' : 'Off';
  }

  function onCell(event) {
    if (event.notYet) {
      return `<span class="muted ea-notyet" data-tip="${esc(event.notYet)}">Not available yet</span>`;
    }
    return onSwitch(`data-ea-event="${esc(event.id)}"`, A.mainRuleOf(event)?.on, `Alert when ${event.name}`);
  }

  const eventSeverity = (event) => (A.mainRuleOf(event) || event).severity;

  const EVENT_COLUMNS = [
    {
      key: 'name',
      label: 'What can happen',
      w: 340,
      fixed: true,
      get: (event) => event.name,
      cell: (event) => pictureCell(A.areaPicture(event.area), event.name),
    },
    {
      key: 'area',
      label: 'Area',
      w: 150,
      on: true,
      get: (event) => A.data().events.indexOf(event),
      text: (event) => event.area,
      cell: (event) => ell(event.area),
    },
    {
      key: 'sev',
      label: 'Severity',
      w: 100,
      on: true,
      filter: true,
      get: (event) => order(A.SEVERITIES, eventSeverity(event)),
      text: (event) => A.severityWord(eventSeverity(event)),
      cell: (event) => (A.mainRuleOf(event) ? A.severityBadge(eventSeverity(event)) : muted(A.severityWord(event.severity))),
    },
    {
      key: 'to',
      label: 'Send to',
      w: 160,
      on: true,
      get: (event) => (A.mainRuleOf(event) ? A.sendsTo(A.mainRuleOf(event)) : ''),
      cell: (event) => (A.mainRuleOf(event) ? ell(A.sendsTo(A.mainRuleOf(event))) : muted('-')),
    },
    {
      key: 'on',
      label: 'On',
      w: 140,
      on: true,
      get: (event) => ['On', 'Off', 'Not available yet'].indexOf(onWord(event)),
      text: onWord,
      cell: onCell,
    },
  ];

  const RULE_COLUMNS = [
    {
      key: 'name',
      label: 'Alert',
      w: 230,
      fixed: true,
      get: A.nameOf,
      cell: (rule) => pictureCell(A.areaPicture(A.areaOf(rule)), A.nameOf(rule)),
    },
    {
      key: 'area',
      label: 'Area',
      w: 140,
      on: true,
      get: (rule) => areaOrder(A.areaOf(rule)) * 1000 + A.data().rules.indexOf(rule),
      text: A.areaOf,
      cell: (rule) => ell(A.areaOf(rule)),
    },
    {
      key: 'when',
      label: 'Only when',
      w: 210,
      on: true,
      get: (rule) => A.aboutAndLimits(rule) || 'Each time',
      cell: (rule) => ell(A.aboutAndLimits(rule) || 'Each time'),
    },
    {
      key: 'sev',
      label: 'Severity',
      w: 100,
      on: true,
      filter: true,
      get: (rule) => order(A.SEVERITIES, rule.severity),
      text: (rule) => A.severityWord(rule.severity),
      cell: (rule) => A.severityBadge(rule.severity),
    },
    {
      key: 'to',
      label: 'Send to',
      w: 140,
      on: true,
      filter: true,
      get: A.sendsTo,
      cell: (rule) => (A.recipients(rule).length ? ell(A.sendsTo(rule)) : ell('Nobody yet', 'muted')),
    },
    {
      key: 'fired',
      label: 'Last 7 days',
      w: 100,
      on: true,
      get: A.firedThisWeek,
      cell: (rule) => (A.firedThisWeek(rule) ? `<span class="num">${A.firedThisWeek(rule)}</span>` : muted('0')),
    },
    {
      key: 'on',
      label: 'On',
      w: 124,
      on: true,
      get: (rule) => (rule.on ? 0 : 1),
      text: (rule) => (rule.on ? 'On' : 'Off'),
      cell: (rule) => onSwitch(`data-ea-rule="${esc(rule.id)}"`, rule.on, 'On'),
    },
    { key: 'by', label: 'Added by', w: 120, get: (rule) => R.personName(rule.by) },
  ];

  const FIRED_STATES = [['Workflow waiting', 'amber'], ['New', 'amber'], ['Acknowledged', 'grey']];

  function firedState(fired) {
    if (fired.approval === 'waiting') {
      return 0;
    }
    return fired.state === 'new' ? 1 : 2;
  }

  function firedAlertName(fired) {
    const rule = A.ruleOf(fired.rule);
    return rule ? A.nameOf(rule) : A.eventName(fired.event);
  }

  const FIRED_COLUMNS = [
    {
      key: 'at',
      label: 'When',
      w: 140,
      fixed: true,
      get: (fired) => R.toMs(fired.at),
      text: (fired) => R.when(fired.at),
      cell: (fired) => ell(R.when(fired.at)),
    },
    {
      key: 'what',
      label: 'What happened',
      w: 360,
      on: true,
      get: (fired) => fired.title,
      cell: (fired) => pictureCell(A.severityPicture(fired.severity), fired.title),
    },
    { key: 'alert', label: 'Alert', w: 220, on: true, get: firedAlertName },
    {
      key: 'sent',
      label: 'Sent',
      w: 150,
      on: true,
      get: (fired) => A.SENT[fired.sent],
      cell: (fired) => ell(A.SENT[fired.sent], fired.sent === 'sent' ? '' : 'muted'),
    },
    {
      key: 'state',
      label: 'State',
      w: 160,
      on: true,
      filter: true,
      get: firedState,
      text: (fired) => FIRED_STATES[firedState(fired)][0],
      cell: (fired) => R.badge(...FIRED_STATES[firedState(fired)]),
    },
  ];

  const pickedFor = (channel) => A.data().rules.filter((rule) => rule.to.includes(channel.id)).length;

  const CHANNEL_COLUMNS = [
    {
      key: 'name',
      label: 'Notification channel',
      w: 300,
      fixed: true,
      get: (channel) => channel.name,
      cell: (channel) => pictureCell(C.picture(channel.kind), channel.name),
    },
    { key: 'kind', label: 'Type', w: 130, on: true, get: (channel) => C.KINDS[channel.kind] || channel.kind },
    {
      key: 'level',
      label: 'Gets by severity',
      w: 300,
      on: true,
      get: (channel) => C.LEVELS.indexOf(channel.level),
      text: (channel) => C.LEVEL_WORDS[channel.level],
      cell: (channel) => `
        <select class="ar-sel ea-level" data-ea-level="${esc(channel.id)}" aria-label="${esc(`Alerts ${channel.name} gets by severity`)}">
          ${options(Object.entries(C.LEVEL_WORDS), channel.level)}
        </select>`,
    },
    {
      key: 'used',
      label: 'Selected for',
      w: 150,
      on: true,
      get: pickedFor,
      text: (channel) => count(pickedFor(channel), 'alert'),
      cell: (channel) => (pickedFor(channel) ? count(pickedFor(channel), 'alert') : muted('No alerts')),
    },
  ];

  function waitWord(minutes) {
    if (!minutes) {
      return 'Immediately';
    }
    return minutes % 60 ? count(minutes, 'minute') : count(minutes / 60, 'hour');
  }

  function reminderWord(minutes) {
    const known = R.builtInAlerts.REMINDERS.find(([value]) => value === minutes);
    return known ? known[1] : `Repeat every ${waitWord(minutes)}`;
  }

  const TYPE_COLUMNS = [
    {
      key: 'name',
      label: 'Alert type',
      w: 300,
      fixed: true,
      get: (type) => type.name,
      cell: (type) => {
        const note = type.id === A.data().start ? '<span class="muted ea-start">New ones start with it</span>' : '';
        return nameCell('message', type.name, note);
      },
    },
    {
      key: 'after',
      label: 'Alert after',
      w: 130,
      on: true,
      get: (type) => type.after,
      text: (type) => waitWord(type.after),
      cell: (type) => waitWord(type.after),
    },
    {
      key: 'again',
      label: 'Reminders',
      w: 180,
      on: true,
      get: (type) => type.again,
      text: (type) => reminderWord(type.again),
      cell: (type) => reminderWord(type.again),
    },
    { key: 'back', label: 'Recovery alert', w: 130, on: true, get: (type) => (type.back ? 'Yes' : 'No') },
    {
      key: 'to',
      label: 'Send to',
      w: 220,
      on: true,
      get: (type) => listed(type.sendTo),
      cell: (type) => (type.sendTo.length ? ell(listed(type.sendTo)) : ell('Nobody yet', 'muted')),
    },
  ];

  const LISTS = {
    catalog: {
      key: 'ealist',
      sort: { key: 'area', dir: 1 },
      cols: EVENT_COLUMNS,
      row: (event) => ` data-row="${esc(event.id)}"${event.notYet ? ' data-ea-notyet' : ''}`,
      empty: () => (bar.any() ? 'Nothing matches the filter.' : 'Nothing to list.'),
    },
    rules: {
      key: 'earules2',
      sort: { key: 'area', dir: 1 },
      lead: R.grid.tickColumn('eaTick', A.nameOf),
      cols: RULE_COLUMNS,
      tail: { w: 30, cell: (rule) => moreButton(rule.id, A.nameOf(rule)) },
      empty: () => (bar.any()
        ? 'No alerts match the filter.'
        : 'No alerts yet. Select New alert, or turn one on in Everything that can happen.'),
    },
    fired: {
      key: 'eafired',
      sort: { key: 'at', dir: -1 },
      lead: R.grid.tickColumn('eaTick', (fired) => fired.title),
      cols: FIRED_COLUMNS,
      tail: { w: 30, cell: (fired) => moreButton(fired.id, fired.title) },
      empty: () => (bar.any() ? 'No alerts match the filter.' : 'Nothing has fired yet.'),
    },
    types: {
      key: 'eatypes2',
      sort: { key: 'name', dir: 1 },
      cols: TYPE_COLUMNS,
      empty: () => 'No alert types.',
    },
    channels: {
      el: $('ea-chans'),
      key: 'eachans',
      sort: { key: 'name', dir: 1 },
      cols: CHANNEL_COLUMNS,
      empty: () => 'No notification channels yet. Select Add a notification channel.',
    },
  };

  const grids = {};

  function gridOf(name) {
    grids[name] ||= R.grid({
      el: $('ea-list'),
      row: (row) => ` data-row="${esc(row.id)}"`,
      loading: () => !A.data(),
      redraw: draw,
      picked: () => (LISTS[name].lead ? list.rows().length : 0),
      clear: () => list.clear(),
      ...LISTS[name],
    });
    return grids[name];
  }

  function rowsOf(name) {
    if (!A.data()) {
      return [];
    }
    const { events, rules, fired, types } = A.data();
    return {
      catalog: () => events.filter((event) => event.area === area),
      rules: () => rules.filter((rule) => A.areaOf(rule) === area),
      fired: () => fired,
      types: () => types,
    }[name]();
  }

  const NOUNS = { catalog: 'things', types: 'alert types' };
  const bar = R.filter.bar({
    el: $('ea-fbar'),
    store: 'rabbidlab.alerts',
    key: () => tab,
    grid: () => gridOf(tab),
    noun: () => NOUNS[tab] || 'alerts',
    rows: () => rowsOf(tab),
    redraw: () => draw(),
  });
  const shownRows = () => rowsOf(tab).filter(bar.test());

  const list = R.tickedList({
    table: $('ea-list'),
    attr: 'eaTick',
    grid: () => gridOf(tab),
    rows: shownRows,
    file: 'alerts',
    open: openRow,
    button: $('ea-acts'),
    tip: 'Select alerts first',
    menu: (place, chosen) => (tab === 'fired' ? openFiredActions : openRuleActions)(place, chosen),
  });

  // --- the page ---
  // one added to the server later goes last
  function areaSections() {
    const known = Object.values(SECTIONS).flat();
    const areas = [...new Set(A.data().events.map((event) => event.area))];
    const sections = Object.entries(SECTIONS).map(([name, own]) => [name, own.filter((one) => areas.includes(one))]);
    sections.push(['Other', areas.filter((one) => !known.includes(one))]);
    return sections.filter(([, own]) => own.length);
  }

  function pickFirstArea(sections) {
    const areas = sections.flatMap(([, own]) => own);
    if (!areas.includes(area)) {
      area = areas.find((one) => A.data().rules.some((rule) => A.areaOf(rule) === one)) || areas[0];
    }
  }

  function drawAreas() {
    $('ea-areas').hidden = !hasAreas() || !A.data();
    if ($('ea-areas').hidden) {
      return;
    }

    const sections = areaSections();
    pickFirstArea(sections);
    const inArea = tab === 'rules'
      ? (name) => A.data().rules.filter((rule) => rule.on && A.areaOf(rule) === name)
      : (name) => canHappen().filter((event) => event.area === name);
    const areaButton = (name) => `
      <button type="button" data-ea-area="${esc(name)}" aria-current="${name === area}">
        ${svg(A.AREA_ICONS[name] || 'bell')}
        <span>${esc(name)}</span>
        <small>${inArea(name).length || ''}</small>
      </button>`;
    $('ea-areas').innerHTML = sections.map(([name, own]) => `<p>${esc(name)}</p>${own.map(areaButton).join('')}`).join('');
  }

  function drawTop() {
    if (!A.data()) {
      return;
    }
    const { rules, fired } = A.data();
    $('ea-n-on').textContent = rules.filter((rule) => rule.on).length;
    $('ea-n-fired').textContent = fired.filter(A.isThisWeek).length;
    $('ea-n-new').textContent = A.unacknowledged().length;
    $('ea-n-can').textContent = canHappen().length;
  }

  function drawTabs() {
    const waiting = A.unacknowledged().length;
    const numbers = A.data() && {
      catalog: canHappen().length,
      rules: A.data().rules.length,
      fired: waiting || A.data().fired.length,
      types: A.data().channels.length,
    };
    $('ea-tabs').innerHTML = TABS.map(({ id, name, icon }) => `
      <a role="tab" data-ea-tab="${id}"${tab === id ? ' aria-current="true"' : ''}>
        ${svg(icon)}${name}
        <small${id === 'fired' && waiting ? ' class="tone amber"' : ''}>${numbers ? numbers[id] : ''}</small>
      </a>`).join('');
  }

  // sign-in and directory alerts come out of the domain controllers' Security logs
  const needsAudit = (event) => event && (event.area === 'Domain sign-ins' || /AD audit/.test(event.note || ''));

  function auditStatus({ dcs }) {
    if (!dcs.length) {
      return `
        ${svg('alert')}
        <span>
          <b>The domain controllers' Security logs aren't read yet.</b>
          Sign-in and directory alerts need the AD audit: connect Active Directory with a service account that is in Event Log Readers.
        </span>`;
    }

    const read = dcs.filter((dc) => dc.state === 'read');
    const unread = dcs.filter((dc) => dc.state !== 'read');
    const names = listed(read.map((dc) => dc.name.split('.')[0].toUpperCase()));
    const last = read.map((dc) => dc.last).filter(Boolean).sort().pop();
    const details = [
      last && `The last event arrived ${R.when(last)}.`,
      ...unread.map((dc) => dc.problem || `${dc.name} can't be read.`),
    ].filter(Boolean).join(' ');
    return `
      ${svg(unread.length ? 'alert' : 'activity')}
      <span>
        <b>${read.length ? `Reading the Security logs on ${esc(names)}.` : 'No domain controller\'s Security log can be read.'}</b>
        ${esc(details)}
      </span>`;
  }

  function drawStatus() {
    const isNeeded = A.data()?.rules.some((rule) => rule.on && needsAudit(A.eventOf(rule.event)));
    $('ea-status').hidden = !isNeeded;
    if (isNeeded) {
      const { dcs } = A.data();
      $('ea-status').classList.toggle('bad', !dcs.length || dcs.some((dc) => dc.state !== 'read'));
      $('ea-status').innerHTML = auditStatus(A.data());
    }
  }

  function draw() {
    if (!isShown()) {
      return;
    }
    const isTypes = tab === 'types';
    drawTop();
    drawTabs();
    drawStatus();
    drawAreas();
    $('ea-bar').hidden = isTypes;
    $('ea-acts').hidden = !LISTS[tab].lead;
    $('ea-ackall').hidden = !A.unacknowledged().length;
    $('ea-where').hidden = !isTypes;
    $('ea-types-h').hidden = !isTypes;
    $('ea-fbar').hidden = isTypes;

    gridOf(tab).tools($('ea-tools'), $('ea-rows'));
    gridOf(tab).draw(shownRows());
    if (isTypes) {
      gridOf('channels').draw(A.data()?.channels || []);
    }
    bar.draw();
    list.draw();
  }

  function showTab(name, itsArea = area) {
    tab = name;
    area = itsArea;
    list.picked.clear();
    draw();
  }

  $('ea-tabs').addEventListener('click', ({ target }) => {
    const picked = target.closest('[data-ea-tab]');
    if (!picked || picked.dataset.eaTab === tab) {
      return;
    }
    if (panel.is('alert') || panel.is('fired-alert')) {
      panel.close();
    }
    showTab(picked.dataset.eaTab);
  });
  $('ea-areas').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ea-area]');
    if (button) {
      showTab(tab, button.dataset.eaArea);
    }
  });

  // --- a row ---
  function toggle(owner, id, open) {
    if (panel.shows(owner, id)) {
      panel.close();
    } else {
      open(id);
    }
  }

  async function turnOn(event) {
    try {
      const rule = await A.add(event);
      toast('Alert on.', A.sentence(rule));
      A.open(rule.id);
    } catch (error) {
      R.oops(error);
      draw();
    }
  }

  function openEvent(event) {
    const rule = A.mainRuleOf(event);
    if (event.notYet) {
      toast(`${event.name} can't be alerted on yet.`, event.notYet);
    } else if (rule) {
      A.open(rule.id);
    } else {
      turnOn(event);
    }
  }

  function openRow(id) {
    if (tab === 'rules') {
      toggle('alert', id, A.open);
    } else if (tab === 'fired') {
      toggle('fired-alert', id, A.openFired);
    } else if (tab === 'catalog') {
      openEvent(A.eventOf(id));
    } else {
      R.alertTypes.open(id);
    }
  }

  $('ea-list').addEventListener('change', ({ target }) => {
    const { eaEvent, eaRule } = target.dataset;
    const rule = eaRule ? A.ruleOf(eaRule) : eaEvent && A.mainRuleOf(A.eventOf(eaEvent));
    if (rule) {
      A.turn(rule, target.checked);
    } else if (eaEvent) {
      turnOn(A.eventOf(eaEvent));
    }
  });

  function openRuleMenu(button, rule) {
    const actions = {
      edit: () => A.edit(rule.id),
      open: () => A.open(rule.id),
      test: () => A.test(rule),
      turn: () => A.turn(rule, !rule.on),
      delete: () => A.remove([rule]),
    };
    R.actions.open(button, {
      items: [
        { act: 'edit', label: 'Edit…' },
        { act: 'open', label: 'Open in the side panel' },
        '-',
        { act: 'test', label: 'Send test' },
        { act: 'turn', label: rule.on ? 'Turn off' : 'Turn on' },
        '-',
        { act: 'delete', label: 'Delete…', danger: true },
      ],
      pick: (act) => actions[act](),
    });
  }

  function openFiredMenu(place, fired) {
    const items = [{ act: 'open', label: 'Open in the side panel' }];
    if (A.ruleOf(fired.rule)) {
      items.push({ act: 'edit', label: 'Edit the alert…' });
    }
    if (fired.state === 'new') {
      items.push('-', { act: 'acknowledge', label: 'Acknowledge' });
    }
    if (fired.approval === 'waiting') {
      items.push('-');
      if (A.workflowOf(fired)) {
        items.push({ act: 'approve', label: 'Approve and run the workflow' });
      }
      items.push({ act: 'dismiss', label: 'Dismiss the workflow' });
    }

    const actions = {
      open: () => A.openFired(fired.id),
      edit: () => A.edit(fired.rule),
      acknowledge: () => A.acknowledge([fired.id]),
      approve: () => {
        A.openFired(fired.id);
        A.approveWorkflow(fired);
      },
      dismiss: () => A.dismissWorkflow(fired),
    };
    R.actions.open(place, { items, pick: (act) => actions[act]() });
  }

  $('ea-list').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ea-more]');
    if (!button) {
      return;
    }
    const id = button.dataset.eaMore;
    if (tab === 'rules') {
      openRuleMenu(button, A.ruleOf(id));
    } else {
      openFiredMenu(button, A.firedOf(id));
    }
  });

  // --- the ticked ones ---
  function openRuleActions(place, chosen) {
    const isOne = chosen.length === 1;
    list.openActions(place, chosen, {
      first: [
        { act: 'edit', label: 'Edit…', disabled: !isOne },
        { act: 'test', label: 'Send test', disabled: !isOne },
        '-',
        { act: 'on', label: 'Turn on' },
        { act: 'off', label: 'Turn off' },
      ],
      last: [{ act: 'delete', label: 'Delete…', hint: String(chosen.length), danger: true }],
      pick: async (act) => {
        if (act === 'delete') {
          A.remove(chosen);
        } else if (act === 'edit') {
          A.edit(chosen[0].id);
        } else if (act === 'test') {
          A.test(chosen[0]);
        } else {
          await A.turnAll(chosen, act === 'on');
          list.untick(chosen);
        }
      },
    });
  }

  function openFiredActions(place, chosen) {
    if (chosen.length === 1) {
      openFiredMenu(place, chosen[0]);
      return;
    }
    list.openActions(place, chosen, {
      first: [{ act: 'acknowledge', label: 'Acknowledge' }],
      pick: async () => {
        await A.acknowledge(chosen.map((one) => one.id));
        list.untick(chosen);
      },
    });
  }

  $('ea-ackall').addEventListener('click', () => A.acknowledge());
  $('ea-new').addEventListener('click', A.addNew);

  // --- where alerts go ---
  $('ea-type-new').addEventListener('click', () => R.alertTypes.open());
  $('ea-chan-new').addEventListener('click', () => C.open());
  $('ea-chans').addEventListener('click', ({ target }) => {
    const row = !target.closest('select') && target.closest('[data-row]');
    if (row) {
      C.open(row.dataset.row);
    }
  });
  $('ea-chans').addEventListener('change', async ({ target }) => {
    if (target.matches('[data-ea-level]')) {
      const channel = A.data().channels.find((one) => one.id === target.dataset.eaLevel);
      await C.saveLevel(channel, target.value);
      draw();
    }
  });

  document.addEventListener('rabbidlab:alerts', draw);
  document.addEventListener('rabbidlab:show', () => {
    if (!isShown()) {
      return;
    }
    if (!A.data()) {
      R.skeleton($('ea-list'), 'grid', 6, { cols: 5 });
    }
    draw();
    A.load();
  });

  Object.assign(A, {
    showTab,
    shownArea: () => (hasAreas() ? area : ''),
    goToTab: (name) => {
      showTab(name);
      location.hash = '#alerts';
    },
  });
})();
