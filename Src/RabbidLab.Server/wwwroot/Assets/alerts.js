// what can happen, the alerts set up for it and what fired. The Alerts page, its windows and Alert rules all read it here
(() => {
  const R = window.RabbidLab;
  const C = R.channels;
  const { $, esc, svg, has, get, send, count, listed, toast, oops } = R;

  const SEVERITIES = {
    critical: ['Critical', 'red'],
    warning: ['Warning', 'amber'],
    info: ['Info', 'grey'],
  };
  const AREA_ICONS = {
    'Domain sign-ins': 'lock',
    'Active Directory': 'users',
    Devices: 'monitor',
    Network: 'radar',
    'Sensors and links': 'activity',
    Printers: 'printer',
    'Connected apps': 'plug',
    'Rabbid Lab': 'shield',
  };
  const SENT = {
    sent: 'Sent',
    partial: 'Partly sent',
    failed: 'Not sent',
    held: 'Held for quiet hours',
    nobody: 'No notifications',
  };
  const COMPUTERS = { '': 'Any computer', servers: 'Servers', workstations: 'Workstations' };
  const FIELDS = {
    account: 'Account',
    address: 'Address',
    computer: 'Computer',
    reason: 'Reason',
    group: 'Group',
    object: 'Object',
    kind: 'Kind of object',
    by: 'Changed by',
    hour: 'Hour',
    day: 'Day',
    program: 'Program',
    seen: 'Seen',
    session: 'Signed',
  };
  const COMPARISONS = {
    is: 'is',
    isnot: 'is not',
    oneof: 'is one of',
    noneof: 'is none of',
    contains: 'contains',
    starts: 'starts with',
    between: 'is between',
  };
  const COUNTED = {
    '': 'times',
    account: 'different accounts',
    address: 'different addresses',
    computer: 'different computers',
  };
  const PER = { account: 'account', address: 'address', computer: 'computer', group: 'group', all: 'of them together' };
  const WEEK = 7 * 86400000;

  let data = null;
  const canSee = () => has('sensors.alerts');
  const eventOf = (id) => data?.events.find((event) => event.id === id);
  const ruleOf = (id) => data?.rules.find((rule) => rule.id === id);
  const firedOf = (id) => data?.fired.find((fired) => fired.id === id);
  const unacknowledged = () => (data?.fired || []).filter((fired) => fired.state === 'new');
  const isThisWeek = (fired) => Date.now() - new Date(fired.at) < WEEK;
  const firedThisWeek = (rule) => data.fired.filter((fired) => fired.rule === rule.id && isThisWeek(fired)).length;

  // the usual alert for something, not one about a single user
  function mainRuleOf(event) {
    const rules = data.rules.filter((rule) => rule.event === event.id && !rule.about);
    return rules.find((rule) => rule.from !== 'builtin') || rules[0];
  }

  // --- in words ---
  const eventName = (id) => eventOf(id)?.name || id;
  const nameOf = (rule) => rule.name || eventName(rule.event);
  const areaOf = (rule) => eventOf(rule.event)?.area || '';
  const severityWord = (severity) => SEVERITIES[severity][0];
  const severityBadge = (severity) => R.badge(...SEVERITIES[severity]);

  function severityPicture(severity, look = 'pic') {
    return `<span class="${look} ea-sev ${SEVERITIES[severity][1]}">${svg(severity === 'info' ? 'info' : 'alert')}</span>`;
  }

  function areaPicture(area, look = 'pic') {
    return `<span class="${look}">${svg(AREA_ICONS[area] || 'bell')}</span>`;
  }

  function howOften(rule) {
    if (rule.times <= 1) {
      return '';
    }
    const each = rule.per === 'all' ? '' : `, for each ${PER[rule.per]}`;
    return `${rule.times} ${COUNTED[rule.distinct || '']} in ${rule.minutes} minutes${each}`;
  }

  function limits(rule) {
    const fixed = eventOf(rule.event)?.fixed || [];
    return [
      howOften(rule),
      ...rule.conditions.map(({ field, op, value }) => `${FIELDS[field] || field} ${COMPARISONS[op] || op} ${value}`),
      fixed.includes('computers') && rule.computers && COMPUTERS[rule.computers],
      fixed.includes('after') && `after ${rule.after} minutes`,
      fixed.includes('percent') && `${rule.percent}% full`,
    ].filter(Boolean);
  }

  const aboutAndLimits = (rule) => [rule.aboutName || rule.about, ...limits(rule)].filter(Boolean).join('; ');
  const withLimits = (rule, only = limits(rule).join('; ')) => `${eventName(rule.event)}${only ? ` (${only})` : ''}`;

  const channelOf = (id) => data.channels.find((channel) => channel.id === id);
  const getsSeverity = (severity) => data.channels.filter((channel) => C.getsEvery(channel, severity)).map((channel) => channel.id);

  function recipients(rule) {
    const ids = new Set([...rule.to, ...getsSeverity(rule.severity)]);
    return [...ids].map(channelOf).filter(Boolean);
  }

  const sendsTo = (rule) => listed(recipients(rule).map((channel) => channel.name)) || 'nobody yet';

  function sentence(rule) {
    const article = rule.severity === 'info' ? 'an' : 'a';
    const quiet = rule.quiet ? ', even in quiet hours' : '';
    return `When: ${withLimits(rule, aboutAndLimits(rule))}. `
      + `Then: ${article} ${severityWord(rule.severity)} alert to ${sendsTo(rule)}${quiet}.`;
  }

  // --- reading it ---
  function drawSidebar() {
    const waiting = unacknowledged().length;
    $('rail-alerts-n').textContent = waiting ? waiting.toLocaleString() : '';
    $('rail-alerts-n').classList.toggle('tone', waiting > 0);
  }

  const redraw = () => document.dispatchEvent(new CustomEvent('rabbidlab:alerts'));

  function show(answer) {
    data = answer;
    $('ea-programs').innerHTML = data.programs.map((program) => `<option>${esc(program)}</option>`).join('');
    drawSidebar();
    redraw();
  }

  async function load() {
    if (!canSee()) {
      return;
    }
    try {
      const answer = await get('/api/event-alerts');
      R.say('ea-problem', '');
      if (JSON.stringify(answer) !== JSON.stringify(data)) {
        show(answer);
      }
    } catch (error) {
      R.say('ea-problem', error.message);
    }
  }

  const needData = async () => data || load();

  // the count in the sidebar is on every page
  setInterval(() => {
    if (!document.hidden) {
      load();
    }
  }, 30000);
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) {
      load();
    }
  });
  document.addEventListener('rabbidlab:me', load);
  for (const change of ['rabbidlab:channels', 'rabbidlab:alert-settings']) {
    document.addEventListener(change, load);
  }

  // --- changing it ---
  async function post(path, body) {
    const answer = await send(`/api/event-alerts/${path}`, body);
    if (answer.now) {
      show(answer.now);
    }
    return answer;
  }

  async function save(rule, change, said = 'Saved.') {
    try {
      await post(`rules/${rule.id}`, change);
      toast(said, sentence(ruleOf(rule.id)));
      return true;
    } catch (error) {
      oops(error);
      redraw();
      return false;
    }
  }

  const turn = (rule, on) => save(rule, { on }, on ? 'Alert on.' : 'Alert off.');

  async function turnAll(rules, on) {
    const { problem } = await R.sendEach(rules, (rule) => post(`rules/${rule.id}`, { on }));
    if (problem) {
      toast('Could not change some alerts.', problem, { tone: 'warn' });
      return;
    }
    toast(on ? 'Alerts on.' : 'Alerts off.', count(rules.length, 'alert'));
  }

  // starts with its own severity and counting, and goes where new sensors go
  async function add(event, from = 'list') {
    const { id } = await post('rules', { event: event.id, to: data.startTo, from });
    return ruleOf(id);
  }

  async function test(rule) {
    try {
      await post(`rules/${rule.id}/test`);
      toast('Test sent.', `To ${sendsTo(rule)}.`);
    } catch (error) {
      oops(error);
    }
  }

  function remove(rules) {
    R.deleteRows({
      rows: rules.map((rule) => ({ id: rule.id, name: nameOf(rule) })),
      noun: 'alert',
      lead: `Nothing more is sent for ${rules.length === 1 ? 'it. What it' : 'them. What they'} already sent stays in Fired.`,
      sendOne: (rule) => post(`rules/${rule.id}/delete`),
      after: redraw,
    });
  }

  // no ids means all of them
  async function acknowledge(ids = null) {
    try {
      const { acknowledged } = await post('ack', { ids });
      toast(acknowledged === 1 ? 'Alert acknowledged.' : `${count(acknowledged, 'alert')} acknowledged.`);
    } catch (error) {
      oops(error);
    }
  }

  const workflowOf = (fired) => data.workflows.find((workflow) => workflow.id === ruleOf(fired.rule)?.workflow);

  async function dismissWorkflow(fired) {
    try {
      await post(`fired/${fired.id}/approval`, { state: 'dismissed' });
      toast('Workflow dismissed.', fired.title);
    } catch (error) {
      oops(error);
    }
  }

  // runs with the roles of whoever approves it
  async function runWorkflow(fired) {
    const workflow = workflowOf(fired);
    const user = fired.subject || fired.subjectName;
    const { plans: [run] } = await send('/api/people/run', { flow: workflow.id, users: [user], values: {}, when: 'now' });
    await post(`fired/${fired.id}/approval`, { state: 'approved', run: run.id });

    const failed = run.stages.flatMap((stage) => stage.steps).find((step) => step.state === 'failed');
    if (failed) {
      toast(`${workflow.name} failed at ${failed.label}.`, failed.detail, { tone: 'warn' });
    } else {
      toast(`${workflow.name} completed.`, `For ${run.name}.`);
    }
    document.dispatchEvent(new CustomEvent('rabbidlab:undone'));
  }

  async function approveWorkflow(fired) {
    const { body } = R.panel;
    R.busy(body, `Running ${workflowOf(fired).name}`, fired.subjectName || fired.subject);
    try {
      await runWorkflow(fired);
    } catch (error) {
      oops(error);
    } finally {
      R.busy(body, '');
    }
  }

  // --- on Overview ---
  // short name, icon, and which of Overview's problems fixes it
  const ON_OVERVIEW = {
    'dev.updates': ['Updates missing', 'download', 'updates'],
    'dev.disk': ['Disks almost full', 'disk', 'disk'],
    'dev.offline': ['Stopped checking in', 'power', 'down'],
    'net.new': ['New devices', 'radar'],
  };

  function kindOf(fired) {
    const area = eventOf(fired.event)?.area || '';
    const [name, icon, fix = ''] = ON_OVERVIEW[fired.event] || [eventName(fired.event), AREA_ICONS[area] || 'bell'];
    const ownName = ruleOf(fired.rule)?.name;
    return {
      id: ownName ? fired.rule : fired.event,
      name: ownName || name,
      icon,
      fix,
      area,
    };
  }

  // undefined until they're read
  const waiting = () => data && unacknowledged().map((fired) => ({ ...fired, kind: kindOf(fired) }));

  function overviewRows() {
    const rows = R.waiting.lists.alerts.rows().sort((a, b) => Date.parse(b.at) - Date.parse(a.at));
    return rows.map(({ id, tone, icon, name, where, group, at }) => ({ id, tone, icon, name, v: [where, group, { at }] }));
  }

  R.homePart('alerts', {
    group: 'Alerts',
    title: 'Alerts',
    icon: 'bell',
    about: 'The ones nobody has acknowledged',
    can: canSee,
    open: ['Alerts', '#alerts'],
    cols: ['Alert', 'Where', 'Group', 'When'],
    none: 'Every alert is acknowledged.',
    on: ['alerts', 'computers', 'groups'],
    now: () => data && overviewRows(),
    rows: (rows) => rows,
    go: (id) => R.alerts.openFired(id),
  });

  R.alerts = {
    SEVERITIES,
    AREA_ICONS,
    SENT,
    COMPUTERS,
    FIELDS,
    COMPARISONS,
    COUNTED,
    PER,
    data: () => data,
    canSee,
    load,
    needData,
    post,
    eventOf,
    ruleOf,
    firedOf,
    mainRuleOf,
    unacknowledged,
    isThisWeek,
    firedThisWeek,
    eventName,
    nameOf,
    areaOf,
    severityWord,
    severityBadge,
    severityPicture,
    areaPicture,
    aboutAndLimits,
    withLimits,
    getsSeverity,
    recipients,
    sendsTo,
    sentence,
    save,
    turn,
    turnAll,
    add,
    test,
    remove,
    acknowledge,
    workflowOf,
    approveWorkflow,
    dismissWorkflow,
    waiting,
  };
})();
