// Settings, Reports: the activity report by email, and every one that was sent
(() => {
  const R = window.RabbidLab;
  const A = R.activity;
  const { $, esc, has, get, send, say, toast, panel, listed } = R;

  const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
  const USUAL_PERIOD = { daily: 1, weekly: 7, monthly: 30 };
  const TYPES = { scheduled: 'Scheduled', test: 'Test', again: 'Sent again' };
  const OUTCOMES = {
    sent: ['Sent', 'green'],
    partial: ['Partially sent', 'amber'],
    failed: ['Failed', 'red'],
  };

  let reports = null;
  let sendTo = [];

  const isShown = () => R.where()[0] === 'settings' && R.where()[1] === 'reports' && has('activity.view');
  const canChange = () => has('sensors.alerts') && has('activity.view');
  const sentReports = () => reports?.sent || [];
  const find = (id) => sentReports().find((report) => report.id === id);
  const outcomeWord = (report) => OUTCOMES[report.outcome][0];
  const outcomeBadge = (report) => R.badge(...OUTCOMES[report.outcome]);

  // --- the sent reports ---
  const COLUMNS = [
    {
      key: 'at',
      label: 'Sent',
      w: 140,
      fixed: true,
      get: (r) => r.at,
      text: (r) => R.when(r.at), // Today means nothing in an exported file
      cell: (r) => R.ell(R.dayAndTime(r.at)),
    },
    { key: 'period', label: 'Period', w: 160, on: true, get: (r) => r.from, text: (r) => r.period, cell: (r) => R.ell(r.period) },
    { key: 'to', label: 'Sent to', w: 110, on: true, get: (r) => r.to.join(', ') },
    { key: 'entries', label: 'Entries', w: 70, on: true, get: (r) => r.entries, cell: (r) => A.numberCell(r.entries) },
    { key: 'type', label: 'Type', w: 90, on: true, get: (r) => TYPES[r.type] },
    { key: 'outcome', label: 'Result', w: 120, on: true, get: (r) => r.outcome, word: outcomeWord, cell: outcomeBadge },
  ];

  const grid = R.grid({
    el: $('rp-sent'),
    store: 'rabbidlab.reports',
    key: 'sent',
    sort: { key: 'at', dir: -1 },
    lead: R.grid.tickColumn('rpTick', (report) => `the report from ${R.dayAndTime(report.at)}`),
    cols: COLUMNS,
    row: (report) => ` data-row="${esc(report.id)}" tabindex="0"`,
    empty: 'No reports have been sent yet.',
    loading: () => !reports,
    redraw: drawSent,
  });

  const list = R.tickedList({
    table: $('rp-sent'),
    attr: 'rpTick',
    grid: () => grid,
    rows: sentReports,
    file: 'activity-reports-sent',
    open: toggleReport,
    changed: () => {
      const ticked = list.rows().length;
      R.grid.actions($('rp-act'), ticked, 'Select reports first');
      $('rp-count').textContent = reports ? A.selectedWords(ticked, sentReports().length) : '';
    },
  });

  function markOpenRow() {
    for (const row of $('rp-sent').querySelectorAll('[data-row]')) {
      row.classList.toggle('dw-on', panel.shows('reports', row.dataset.row));
    }
  }

  function drawSent() {
    grid.draw(sentReports());
    list.draw();
    markOpenRow();
  }

  // --- the schedule ---
  function ordinal(day) {
    const isTeen = day >= 11 && day <= 13;
    return `${day}${(!isTeen && { 1: 'st', 2: 'nd', 3: 'rd' }[day % 10]) || 'th'}`;
  }

  function hourChoices() {
    return Array.from({ length: 24 }, (_, hour) => [hour, R.clock(new Date(2000, 0, 1, hour))]);
  }

  function dayChoices(every) {
    if (every === 'monthly') {
      return Array.from({ length: 28 }, (_, index) => [index + 1, `The ${ordinal(index + 1)}`]);
    }
    return DAYS.map((name, index) => [index + 1, name]);
  }

  function drawDay({ every, day }) {
    const isMonthly = every === 'monthly';
    $('rp-day-row').hidden = every === 'daily';
    $('rp-day-help').textContent = isMonthly
      ? 'The day of the month. Days after the 28th are not listed, so that the report is sent every month.'
      : 'The day of the week.';

    // drawing it again would shut the list while it's open
    const box = $('rp-day');
    if (box.dataset.every !== every) {
      box.dataset.every = every;
      box.innerHTML = R.options(dayChoices(every), day);
    }
    box.value = String(day);
  }

  function channelChip(id) {
    const channel = reports.emails.find((email) => email.id === id);
    return `
      <span class="np-chip">
        <span class="chan-ic email">${R.channels.logo('email')}</span>${esc(channel ? channel.name : 'Deleted notification')}
      </span>`;
  }

  function drawSendTo({ on, to }) {
    const box = $('rp-to');
    box.classList.toggle('off', !on);
    sendTo = [...to];

    if (canChange() && on && R.channels.list()) {
      R.channels.picker(box, { picked: sendTo, changed: () => save({ to: sendTo }), only: 'email' });
    } else {
      box.innerHTML = `<span class="np-btn">${sendTo.map(channelChip).join('') || '<span class="np-none">None selected</span>'}</span>`;
    }
  }

  function nextHelp({ on, to, words }) {
    if (!on) {
      return 'Turn on Email the report to schedule it.';
    }
    return to.length ? `${words}, using the server's time zone.` : 'Select an email notification under Send to.';
  }

  function draw() {
    const schedule = reports.activity;
    $('rp-on').checked = schedule.on;
    $('rp-on').disabled = !canChange();
    $('rp-every').value = schedule.every;
    $('rp-hour').value = String(schedule.hour);
    $('rp-covers').value = String(schedule.covers);
    drawDay(schedule);
    drawSendTo(schedule);

    for (const id of ['rp-every', 'rp-day', 'rp-hour', 'rp-covers']) {
      $(id).disabled = !canChange() || !schedule.on;
    }

    $('rp-next').textContent = schedule.next || 'Not scheduled';
    $('rp-next-help').textContent = nextHelp(schedule);
    $('rp-test').disabled = !canChange() || !sendTo.length;
    $('rp-cant').hidden = canChange();

    drawSent();
    if (panel.is('reports')) {
      redrawPanel();
    }
  }

  async function load() {
    const needsChannels = canChange() && !R.channels.list();
    try {
      [reports] = await Promise.all([get('/api/reports'), needsChannels && R.channels.load()]);
      say('rp-problem', '');
    } catch (error) {
      say('rp-problem', error.message);
    }
    if (reports) {
      draw();
    }
  }

  async function save(change) {
    const { on, every, day, hour, covers } = reports.activity;
    const schedule = {
      on,
      every,
      day,
      hour,
      covers,
      to: sendTo,
      ...change,
    };

    try {
      reports = await send('/api/reports/activity', schedule);
      say('rp-problem', '');
    } catch (error) {
      say('rp-problem', error.message);
    }
    draw();
  }

  function saveEvery() {
    const every = $('rp-every').value;
    const { day } = reports.activity;
    save({ every, day: every === 'weekly' && day > 7 ? 1 : day, covers: USUAL_PERIOD[every] });
  }

  // --- sending ---
  // a failed one is still in the list, so the answer has the new list too
  async function sendReport(path, values) {
    try {
      const answer = await send(path, values);
      reports = answer.now;
      return answer.sent;
    } catch (error) {
      reports = error.answer?.now || reports;
      throw error;
    }
  }

  async function sendTest() {
    R.doing($('rp-test'), 'Sending');
    toast('Sending a test report…', '', { stay: true });

    try {
      const sent = await sendReport('/api/reports/activity/test', { to: sendTo, covers: reports.activity.covers });
      if (sent.outcome === 'partial') {
        toast('Test report partially sent.', sent.why, { tone: 'warn' });
      } else {
        toast('Test report sent.', `Sent to ${listed(sent.to)}. Check the junk folder too.`);
      }
    } catch (error) {
      toast('Could not send the test report.', error.message, { tone: 'warn' });
    }

    R.doing($('rp-test'));
    draw();
  }

  async function sendAgain(rows) {
    const isOne = rows.length === 1;
    toast(isOne ? 'Sending the report again…' : `Sending ${rows.length} reports again…`, '', { stay: true });

    const problems = [];
    for (const report of rows) {
      try {
        const sent = await sendReport(`/api/reports/sent/${encodeURIComponent(report.id)}/again`, {});
        if (sent.outcome !== 'sent') {
          problems.push(sent.why);
        }
      } catch (error) {
        problems.push(error.message);
      }
    }

    if (problems.length) {
      const what = isOne ? 'the report again' : `${problems.length} of ${rows.length} reports again`;
      toast(`Could not send ${what}.`, problems[0], { tone: 'warn' });
    } else if (isOne) {
      toast('Report sent again.', `Sent to ${listed(rows[0].to)}.`);
    } else {
      toast(`${rows.length} reports sent again.`);
    }
    draw();
  }

  // --- the side panel ---
  function channelRow(name) {
    return `
      <div class="mrow">
        <span class="chan-ic email">${R.channels.logo('email')}</span>
        <div class="two"><b>${esc(name)}</b></div>
      </div>`;
  }

  function drawPanel(report) {
    panel.body.innerHTML = `
      ${R.head('message', 'Activity report', report.period)}
      ${canChange() ? `<div class="dw-bar">${R.qa('data-rp-again', 'refresh', 'Send again')}</div>` : ''}
      ${R.strip([
        ['Sent', esc(R.dayAndTime(report.at))],
        ['Entries', A.number(report.entries)],
        ['Type', TYPES[report.type]],
        ['Result', outcomeBadge(report)],
      ])}
      ${R.section(`Sent to <small>${report.to.length}</small>`, `<div class="dw-list">${report.to.map(channelRow).join('')}</div>`)}
      ${report.why ? R.section('Error', `<p class="rp-why">${esc(report.why)}</p>`) : ''}
      ${R.section('Sent by', `<p class="rp-by">${esc(R.personName(report.by))}</p>`)}`;
  }

  function redrawPanel() {
    const report = find(panel.key);
    if (report) {
      drawPanel(report);
    } else {
      panel.close();
    }
  }

  function openPanel(id) {
    drawPanel(find(id));
    panel.open('reports', id);
    markOpenRow();
  }

  function toggleReport(id) {
    if (panel.shows('reports', id)) {
      panel.close();
    } else {
      openPanel(id);
    }
  }

  panel.body.addEventListener('click', ({ target }) => {
    if (panel.is('reports') && target.closest('[data-rp-again]')) {
      sendAgain([find(panel.key)]);
    }
  });
  panel.el.addEventListener('close', markOpenRow);

  $('rp-act').addEventListener('click', () => {
    const ticked = list.rows();
    const label = ticked.length === 1 ? 'Send again' : `Send ${ticked.length} again`;
    list.openActions($('rp-act'), {
      first: canChange() ? [{ act: 'again', label }] : [],
      pick: () => sendAgain(ticked),
    });
  });

  $('rp-hour').innerHTML = R.options(hourChoices());
  // empty until the schedule is here
  for (const id of ['rp-every', 'rp-hour', 'rp-covers']) {
    $(id).selectedIndex = -1;
  }

  $('rp-on').addEventListener('change', () => save({ on: $('rp-on').checked }));
  $('rp-every').addEventListener('change', saveEvery);
  $('rp-day').addEventListener('change', () => save({ day: Number($('rp-day').value) }));
  $('rp-hour').addEventListener('change', () => save({ hour: Number($('rp-hour').value) }));
  $('rp-covers').addEventListener('change', () => save({ covers: Number($('rp-covers').value) }));
  $('rp-test').addEventListener('click', sendTest);

  document.addEventListener('rabbidlab:show', () => {
    if (isShown()) {
      load();
    }
  });

  R.live({
    page: isShown,
    every: 30000,
    read: () => get('/api/reports'),
    now: () => reports,
    draw: (latest) => {
      reports = latest;
      draw();
    },
    areas: () => [$('rp-sent')],
  });

  // --- Overview ---
  R.homePart('reports', {
    group: 'Settings',
    title: 'Reports',
    icon: 'csv',
    about: 'The last reports, and who got them',
    can: () => has('activity.view'),
    open: ['Reports', '#settings/reports'],
    cols: ['Period', 'Result', 'Sent to', 'Sent'],
    none: 'No reports have been sent yet.',
    every: 60000,
    read: () => get('/api/reports'),
    rows: ({ sent }) => sent.toSorted((a, b) => R.toMs(b.at) - R.toMs(a.at)).map((report) => ({
      id: report.id,
      tone: { failed: 'bad', partial: 'warn' }[report.outcome] || '',
      name: report.period,
      v: [outcomeWord(report), listed(report.to), { at: report.at }],
    })),
    go: (id) => R.after('#settings/reports', () => find(id), () => openPanel(id)),
  });

  drawSent();
})();
