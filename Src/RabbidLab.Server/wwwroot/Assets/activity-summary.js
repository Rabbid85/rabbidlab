// Settings, Activity log: the Summary above the log, by user and by area
(() => {
  const R = window.RabbidLab;
  const A = R.activity;
  const { $, esc, panel, get, count, qa } = R;

  const RANGES = { 1: 'today', 7: 'in the last 7 days', 30: 'in the last 30 days', 0: 'in total' };

  // the log's own filters, from activity-log.js
  let filters = null;
  let totals = null;
  let users = [];
  let areas = [];
  let problem = '';
  let loadedFor = '';
  let request = 0;

  const isUser = (row) => row.id.startsWith('user:');
  const find = (id) => [...users, ...areas].find((row) => row.id === id);
  const percent = (entries) => Math.round((entries / totals.total) * 100);

  // --- the two lists ---
  function shareCell({ entries }) {
    const share = percent(entries);
    return `
      <span class="rp-share">
        <progress max="100" value="${share}" aria-label="${share}% of entries"></progress>
        <small>${share}%</small>
      </span>`;
  }

  function problemsCell({ problems }) {
    return problems ? `<b class="rp-red">${A.number(problems)}</b>` : R.muted('0');
  }

  function numberColumn(key, label) {
    return { key, label, w: 80, on: true, get: (row) => row[key], cell: (row) => A.numberCell(row[key]) };
  }

  const nameCell = (picture, row) => `<div class="who">${picture}<b class="ell">${esc(row.name)}</b></div>`;

  const ENTRIES = numberColumn('entries', 'Entries');
  const PROBLEMS = { ...numberColumn('problems', 'Problems'), cell: problemsCell, text: (row) => row.problems };
  const SHARE = {
    key: 'share',
    label: 'Share of entries',
    w: 160,
    on: true,
    get: (row) => row.entries,
    cell: shareCell,
    text: (row) => `${percent(row.entries)}%`,
  };

  const USER_COLUMNS = [
    {
      key: 'name',
      label: 'User',
      w: 200,
      fixed: true,
      get: (user) => user.name,
      cell: (user) => nameCell(A.personPicture(user.name, 'small'), user),
    },
    ENTRIES,
    numberColumn('signIns', 'Sign-ins'),
    numberColumn('changes', 'Changes'),
    PROBLEMS,
    SHARE,
  ];

  const AREA_COLUMNS = [
    {
      key: 'name',
      label: 'Area',
      w: 200,
      fixed: true,
      get: (area) => area.name,
      cell: (area) => nameCell(A.kindPicture(area.kind), area),
    },
    ENTRIES,
    PROBLEMS,
    SHARE,
  ];

  function summaryList({ table, button, counter, key, columns, rows, file, noun }) {
    const grid = R.grid({
      el: table,
      store: 'rabbidlab.activity',
      key,
      sort: { key: 'entries', dir: -1 },
      lead: R.grid.tickColumn('rpTick'),
      cols: columns,
      row: (row) => ` data-row="${esc(row.id)}" tabindex="0"`,
      empty: () => problem || 'No entries.',
      loading: () => !totals && !problem,
      redraw: draw,
    });

    const list = R.tickedList({
      table,
      attr: 'rpTick',
      grid: () => grid,
      rows,
      file,
      open: toggleRow,
      changed: () => {
        R.grid.actions(button, list.rows().length, `Select ${noun}s first`);
        counter.textContent = totals ? A.selectedWords(list.rows().length, rows().length) : '';
      },
    });

    button.addEventListener('click', () => {
      const ticked = list.rows();
      const isOne = ticked.length === 1;
      const isReportable = isOne || noun === 'area';

      list.openActions(button, {
        first: [
          ...(isOne ? [{ act: 'only', label: `Show only this ${noun}` }] : []),
          ...(isReportable ? [{ act: 'report', label: isOne ? `Report on this ${noun}` : `Report on these ${noun}s` }] : []),
        ],
        pick: (act) => (act === 'only' ? showOnly(ticked[0]) : openReport(ticked)),
      });
    });

    return {
      draw: () => {
        grid.draw(rows());
        list.draw();
      },
    };
  }

  const userList = summaryList({
    table: $('al-users'),
    button: $('al-u-act'),
    counter: $('al-u-count'),
    key: 'users',
    columns: USER_COLUMNS,
    rows: () => users,
    file: 'activity-by-user',
    noun: 'user',
  });

  const areaList = summaryList({
    table: $('al-areas'),
    button: $('al-a-act'),
    counter: $('al-a-count'),
    key: 'areas',
    columns: AREA_COLUMNS,
    rows: () => areas,
    file: 'activity-by-area',
    noun: 'area',
  });

  // --- the sentence above them ---
  function sentence() {
    const scope = [
      RANGES[filters.days],
      filters.by && `by ${filters.by}`,
      filters.kind && `in ${A.kindName(filters.kind)}`,
      filters.q && `matching "${filters.q}"`,
    ].filter(Boolean).join(' ');

    if (!totals.total) {
      return `No ${filters.problems ? 'problems' : 'entries'} ${scope}.`;
    }

    const parts = [count(totals.signIns, 'sign-in'), count(totals.changes, 'change')];
    if (filters.problems) {
      return `${count(totals.total, 'problem')} ${scope}: ${parts.join(', ')}.`;
    }
    parts.push(count(totals.problems, 'problem'));
    return `${count(totals.total, 'entry', 'entries')} ${scope}: ${parts.join(', ')}.`;
  }

  function markOpenRow() {
    for (const row of $('al-sum').querySelectorAll('[data-row]')) {
      row.classList.toggle('dw-on', panel.shows('activity-sum', row.dataset.row));
    }
  }

  function draw() {
    if (totals) {
      $('al-sum-lead').textContent = sentence();
    } else if (problem) {
      $('al-sum-lead').textContent = problem;
    }

    userList.draw();
    areaList.draw();
    R.paint($('al-areas'));
    markOpenRow();
  }

  // --- reading it ---
  function take(summary) {
    totals = summary;
    users = summary.users.map((user) => ({ ...user, id: `user:${user.name}` }));
    areas = summary.areas.map((area) => ({ ...area, id: `area:${area.kind}` }));
    problem = '';
  }

  async function load(detail) {
    filters = detail;

    // the log draws again every few seconds, usually with nothing new
    const { kind, by, q, days, problems, page } = detail;
    const wanted = JSON.stringify([kind, by, q, days, problems, page.total, page.problems, page.entries[0]?.at]);
    if (wanted === loadedFor) {
      return;
    }
    loadedFor = wanted;

    request += 1;
    const thisRequest = request;
    try {
      const summary = await get(`/api/activity/summary?${detail.query}`);
      if (thisRequest !== request) {
        return;
      }
      take(summary);
    } catch (error) {
      if (thisRequest !== request) {
        return;
      }
      problem = error.message;
      loadedFor = '';
    }

    draw();
    if (panel.is('activity-sum')) {
      redrawPanel();
    }
  }

  // --- the side panel ---
  function entryRow(entry, withUser) {
    const about = [R.dayAndTime(entry.at), withUser && entry.by, entry.detail].filter(Boolean).join(' · ');
    return `
      <div class="mrow">
        ${A.kindPicture(R.activityKind(entry.area))}
        <div class="two">
          <b>${esc(entry.title)}</b>
          <small>${esc(about)}</small>
        </div>
        ${entry.result === 'ok' ? '' : A.resultBadge(entry.result)}
      </div>`;
  }

  function panelNumbers(row) {
    if (isUser(row)) {
      return [
        ['Entries', A.number(row.entries)],
        ['Sign-ins', A.number(row.signIns)],
        ['Changes', A.number(row.changes)],
        ['Problems', A.number(row.problems)],
      ];
    }
    return [
      ['Entries', A.number(row.entries)],
      ['Problems', A.number(row.problems)],
      ['Share of entries', `${percent(row.entries)}%`],
    ];
  }

  function drawPanel(row) {
    const picture = isUser(row) ? A.personPicture(row.name, 'dw-pic') : A.kindPicture(row.kind, 'pic dw-pic rp-kind');
    panel.body.innerHTML = `
      ${R.pictureHead(picture, row.name, `Activity ${RANGES[filters.days]}`)}
      <div class="dw-bar">
        ${qa('data-rp-only', 'filter', `Show only this ${isUser(row) ? 'user' : 'area'}`)}
        ${qa('data-rp-report', 'printer', 'Report')}
      </div>
      ${R.strip(panelNumbers(row))}
      ${R.section('Latest entries', '<div class="dw-list" id="rp-latest"></div>')}`;
    R.paint(panel.body);
    R.skeleton($('rp-latest'), 'rows', 3);
    loadLatest(row);
  }

  async function loadLatest(row) {
    const query = new URLSearchParams(filters.query);
    if (isUser(row)) {
      query.set('by', row.name);
    } else {
      query.set('kind', row.kind);
    }
    query.set('count', '10');

    const box = $('rp-latest');
    try {
      const page = await get(`/api/activity/find?${query}`);
      box.innerHTML = page.entries.map((entry) => entryRow(entry, !isUser(row))).join('') || R.none('No entries.');
    } catch (error) {
      box.innerHTML = R.none(error.message);
    }
    R.paint(box);
  }

  function toggleRow(id) {
    if (panel.shows('activity-sum', id)) {
      panel.close();
      return;
    }
    drawPanel(find(id));
    panel.open('activity-sum', id);
    markOpenRow();
  }

  function redrawPanel() {
    const row = find(panel.key);
    if (row) {
      drawPanel(row);
    } else {
      panel.close();
    }
  }

  // --- what you can do with a row ---
  function showOnly(row) {
    panel.close();
    if (!isUser(row)) {
      location.hash = `#settings/activity/${row.kind}`;
      return;
    }

    const box = $('al-who');
    if (![...box.options].some((option) => option.value === row.name)) {
      box.add(new Option(row.name, row.name));
    }
    box.value = row.name;
    box.dispatchEvent(new Event('change'));
  }

  // starts with the log's filters, with the rows picked here on top
  function openReport(rows = []) {
    const user = rows.find(isUser);
    const kinds = rows.filter((row) => !isUser(row)).map((row) => row.kind);
    const logKinds = filters?.kind ? [filters.kind] : [];

    panel.close();
    R.activity.openReport({
      days: filters?.days ?? 7,
      user: user ? user.name : filters?.by || '',
      kinds: kinds.length ? kinds : logKinds,
      onlyProblems: !!filters?.problems,
    });
  }

  panel.body.addEventListener('click', ({ target }) => {
    if (!panel.is('activity-sum')) {
      return;
    }
    if (target.closest('[data-rp-only]')) {
      showOnly(find(panel.key));
    } else if (target.closest('[data-rp-report]')) {
      openReport([find(panel.key)]);
    }
  });
  panel.el.addEventListener('close', markOpenRow);
  $('al-report').addEventListener('click', () => openReport());
  document.addEventListener('rabbidlab:activity', (event) => load(event.detail));

  draw();
})();
