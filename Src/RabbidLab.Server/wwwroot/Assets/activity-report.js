// the activity log as printed pages, at #report
(() => {
  const R = window.RabbidLab;
  const A = R.activity;
  const { $, esc, svg, has, get, count, ymd } = R;

  const ALL_KINDS = Object.keys(A.KINDS);
  const MAX_ENTRIES = 5000;

  // days is 1, 7, 30, 0 for everything, 'month', or 'custom' with from and until
  const picks = {
    days: 7,
    from: '',
    until: '',
    user: '',
    kinds: new Set(ALL_KINDS),
    onlyProblems: false,
  };
  let summary = null;
  let page = null;
  let problem = '';
  let request = 0;

  const isShown = () => R.where()[0] === 'report' && has('activity.view');

  function dayText(date, withYear = true) {
    return new Date(date).toLocaleDateString([], { month: 'short', day: 'numeric', year: withYear ? 'numeric' : undefined });
  }

  function daysText(first, last) {
    if (first.toDateString() === last.toDateString()) {
      return dayText(last);
    }
    return `${dayText(first, first.getFullYear() !== last.getFullYear())} to ${dayText(last)}`;
  }

  function customPeriod() {
    const [first, last] = [picks.from, picks.until].sort().map((date) => new Date(`${date}T00:00`));
    const until = new Date(last);
    until.setDate(until.getDate() + 1);
    return { since: first, until, words: daysText(first, last) };
  }

  function period() {
    const now = new Date();
    if (picks.days === 'custom') {
      return customPeriod();
    }
    if (picks.days === 0) {
      return { words: `All entries up to ${dayText(now)}` };
    }

    const since = new Date(now);
    if (picks.days === 'month') {
      since.setDate(1);
      since.setHours(0, 0, 0, 0);
    } else if (picks.days === 1) {
      since.setHours(0, 0, 0, 0);
    } else {
      since.setDate(since.getDate() - picks.days);
    }
    return { since, words: daysText(since, now) };
  }

  const pickedKinds = () => ALL_KINDS.filter((kind) => picks.kinds.has(kind));

  function query() {
    const { since, until } = period();
    const values = new URLSearchParams();
    if (picks.kinds.size < ALL_KINDS.length) {
      values.set('kind', pickedKinds().join(','));
    }
    if (picks.user) {
      values.set('by', picks.user);
    }
    if (since) {
      values.set('since', since.toISOString());
    }
    if (until) {
      values.set('until', until.toISOString());
    }
    if (picks.onlyProblems) {
      values.set('problems', 'true');
    }
    return values;
  }

  // --- the settings above the pages ---
  function areaButton(kind) {
    const isOn = picks.kinds.has(kind);
    return `
      <button type="button" class="fchip${isOn ? ' set' : ''}" data-rp-area="${kind}" aria-pressed="${isOn}">
        ${svg(isOn ? 'check' : 'plus')}${esc(A.KINDS[kind].name)}
      </button>`;
  }

  function drawDates() {
    const box = (day, label) => R.dateBox({ attributes: `data-rp-day="${day}"`, value: picks[day], label, max: ymd(new Date()) });
    $('rp-dates').innerHTML = `${box('from', 'From')}<span>to</span>${box('until', 'To')}`;
  }

  function drawPicks() {
    R.press($('rp-range'), 'r', picks.days);
    $('rp-dates').hidden = picks.days !== 'custom';

    const people = new Set(page?.people);
    if (picks.user) {
      people.add(picks.user);
    }
    const choices = [...people].map((name) => [name, R.personName(name)]);
    $('rp-who').innerHTML = R.options([['', 'All users'], ...choices], picks.user);

    $('rp-areas').innerHTML = ALL_KINDS.map(areaButton).join('');
    $('rp-probs').checked = picks.onlyProblems;
  }

  // --- tables ---
  const USER_COLUMNS = [
    ['User', 'w-name'],
    ['Entries', 'w-n'],
    ['Sign-ins', 'w-n'],
    ['Changes', 'w-n'],
    ['Problems', 'w-n'],
  ];
  const AREA_COLUMNS = [
    ['Area', 'w-name'],
    ['Entries', 'w-n'],
    ['Problems', 'w-n'],
  ];
  const ENTRY_COLUMNS = [
    ['When', 'w-when'],
    ['User', 'w-user'],
    ['Area', 'w-area'],
    ['Activity', 'w-act'],
    ['Details', 'w-det'],
    ['Result', 'w-res'],
  ];

  // report.css turns the last cell of a bad row red
  function rowHtml(values, isBad) {
    return `<tr${isBad ? ' class="bad"' : ''}>${values.map((value) => `<td>${esc(value)}</td>`).join('')}</tr>`;
  }

  function userRow(user) {
    const numbers = [user.entries, user.signIns, user.changes, user.problems];
    return rowHtml([R.personName(user.name), ...numbers.map(A.number)], user.problems);
  }

  function areaRow(area) {
    return rowHtml([area.name, A.number(area.entries), A.number(area.problems)], area.problems);
  }

  function entryRow(entry) {
    const values = [
      `${dayText(entry.at, false)}, ${R.clock(entry.at)}`,
      R.personName(entry.by),
      A.KINDS[A.kindOf(entry.area)].name,
      entry.title,
      entry.detail || '',
      A.resultWord(entry.result),
    ];
    return rowHtml(values, entry.result !== 'ok');
  }

  function tableHtml(columns, rows) {
    return `
      <table class="rp-tbl">
        <colgroup>${columns.map(([, width]) => `<col class="${width}">`).join('')}</colgroup>
        <thead>
          <tr>${columns.map(([label]) => `<th>${label}</th>`).join('')}</tr>
        </thead>
        <tbody>${rows.join('')}</tbody>
      </table>`;
  }

  function totalsHtml() {
    return `
      <table class="rp-sum">
        <tr>
          <th>Entries</th>
          <th>Sign-ins</th>
          <th>Changes</th>
          <th>Problems</th>
        </tr>
        <tr>
          <td>${A.number(summary.total)}</td>
          <td>${A.number(summary.signIns)}</td>
          <td>${A.number(summary.changes)}</td>
          <td class="${summary.problems ? 'bad' : ''}">${A.number(summary.problems)}</td>
        </tr>
      </table>`;
  }

  // --- splitting it into pages ---
  // counted in table rows, a letter page holds 41
  const PAGE_ROWS = 41;
  const FIRST_HEADER = 7;
  const HEADER = 2;

  function makePages() {
    const pages = [''];
    let room = PAGE_ROWS - FIRST_HEADER;

    function need(height) {
      if (room < height) {
        pages.push('');
        room = PAGE_ROWS - HEADER;
      }
    }

    function add(html, height) {
      pages[pages.length - 1] += html;
      room -= height;
    }

    function addTable(title, columns, rows, empty) {
      need(3);
      add(`<h2 class="rp-h">${title}</h2>`, 1.7);
      if (!rows.length) {
        add(`<p class="rp-none">${empty}</p>`, 1.2);
        return;
      }

      let done = 0;
      while (done < rows.length) {
        need(2);
        const part = rows.slice(done, done + Math.floor(room - 1));
        add(tableHtml(columns, part), part.length + 1);
        done += part.length;
      }
    }

    add(totalsHtml(), 3);
    addTable('By user', USER_COLUMNS, summary.users.map(userRow), 'No entries.');
    addTable('By area', AREA_COLUMNS, summary.areas.map(areaRow), 'No entries.');
    addTable('Entries', ENTRY_COLUMNS, page.entries.map(entryRow), 'No entries match these settings.');

    if (page.total > page.entries.length) {
      const shown = `The newest ${A.number(page.entries.length)} of ${A.number(page.total)} entries are shown.`;
      need(2);
      add(`<p class="rp-none">${shown} Export on the Activity page has all of them.</p>`, 2);
    }
    return pages;
  }

  function brandPicture() {
    const image = $('brand-img');
    if (!image.hidden && image.src) {
      return `<img class="rp-mark" src="${esc(image.src)}" alt="">`;
    }
    return document.querySelector('.brand svg.mark').outerHTML.replace('class="mark"', 'class="rp-mark"');
  }

  function firstHeader(company) {
    const me = R.me();
    const made = `Generated ${dayText(new Date())}, ${R.clock(new Date())} by ${me.name || R.personName(me.username)}`;
    const areas = picks.kinds.size === ALL_KINDS.length ? 'All areas' : pickedKinds().map((kind) => A.KINDS[kind].name).join(', ');

    return `
      <header class="rp-ph">
        ${brandPicture()}
        <div>
          <b>${esc(company)}</b>
          ${me.domain ? `<span>${esc(me.domain)}</span>` : ''}
        </div>
        <span class="grow"></span>
        <span class="rp-made">${esc(made)}</span>
      </header>
      <h1>Activity report</h1>
      <table class="rp-meta">
        <tr>
          <th>Period</th>
          <td>${esc(period().words)}</td>
          <th>User</th>
          <td>${esc(R.personName(picks.user) || 'All users')}</td>
        </tr>
        <tr>
          <th>Areas</th>
          <td>${esc(areas)}</td>
          <th>Results</th>
          <td>${picks.onlyProblems ? 'Warnings and failures' : 'All'}</td>
        </tr>
      </table>`;
  }

  function smallHeader() {
    return `
      <header class="rp-ph small">
        <b>Activity report</b>
        <span>${esc(period().words)}</span>
      </header>`;
  }

  function drawPages() {
    if (problem) {
      $('rp-stage').innerHTML = `<p class="rp-problem">${esc(problem)}</p>`;
      $('rp-pages').textContent = '';
      return;
    }

    const company = $('brand-name').textContent.trim();
    const pages = makePages();
    const papers = pages.map((html, index) => `
      <article class="rp-paper">
        ${index ? smallHeader() : firstHeader(company)}
        <div class="rp-body">${html}</div>
        <footer class="rp-pf">
          <span>${esc(company)} · Activity report</span>
          <span>Page ${index + 1} of ${pages.length}</span>
        </footer>
      </article>`);

    $('rp-stage').innerHTML = papers.join('');
    $('rp-pages').textContent = `${count(page.total, 'entry', 'entries')} · ${count(pages.length, 'page')}`;
  }

  async function load() {
    request += 1;
    const thisRequest = request;
    drawPicks();

    if (!picks.kinds.size) {
      problem = 'Select at least one area.';
      drawPages();
      return;
    }
    if (!page) {
      $('rp-pages').textContent = '';
      R.skeleton($('rp-stage'), 'rows', 6);
    }

    try {
      const wanted = query();
      const answers = await Promise.all([
        get(`/api/activity/summary?${wanted}`),
        get(`/api/activity/find?${wanted}&count=${MAX_ENTRIES}`),
      ]);
      if (thisRequest !== request) {
        return;
      }
      [summary, page] = answers;
      problem = '';
    } catch (error) {
      if (thisRequest !== request) {
        return;
      }
      problem = error.message;
    }

    drawPicks();
    drawPages();
  }

  // no kinds means all of them
  function openReport({ days, user, kinds, onlyProblems }) {
    Object.assign(picks, { days, user, onlyProblems });
    picks.kinds = new Set(kinds.length ? kinds : ALL_KINDS);
    summary = null;
    page = null;
    location.hash = '#report';
  }

  // --- clicks ---
  $('rp-range').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-r]');
    if (!button) {
      return;
    }

    const { r } = button.dataset;
    picks.days = r === 'month' || r === 'custom' ? r : Number(r);
    if (r === 'custom' && !picks.from) {
      const weekAgo = new Date();
      weekAgo.setDate(weekAgo.getDate() - 7);
      picks.from = ymd(weekAgo);
      picks.until = ymd(new Date());
    }
    if (r === 'custom') {
      drawDates();
    }
    load();
  });

  $('rp-dates').addEventListener('change', ({ target }) => {
    picks[target.dataset.rpDay] = target.value;
    load();
  });

  $('rp-who').addEventListener('change', () => {
    picks.user = $('rp-who').value;
    load();
  });

  $('rp-probs').addEventListener('change', () => {
    picks.onlyProblems = $('rp-probs').checked;
    load();
  });

  $('rp-areas').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-rp-area]');
    if (!button) {
      return;
    }

    const kind = button.dataset.rpArea;
    if (!picks.kinds.delete(kind)) {
      picks.kinds.add(kind);
    }
    load();
  });

  // --- printing ---
  $('rp-print').addEventListener('click', () => window.print());

  // copied out of the app so report.css can hide the rest
  addEventListener('beforeprint', () => {
    if (!isShown() || !$('rp-stage').querySelector('.rp-paper')) {
      return;
    }
    $('rp-sheets').innerHTML = $('rp-stage').innerHTML;
    document.documentElement.classList.add('rp-printing');
  });

  addEventListener('afterprint', () => {
    document.documentElement.classList.remove('rp-printing');
    $('rp-sheets').replaceChildren();
  });

  document.addEventListener('rabbidlab:show', () => {
    if (isShown()) {
      load();
    }
  });

  R.live({
    page: isShown,
    every: 30000,
    hold: () => !page || !picks.kinds.size,
    read: () => get(`/api/activity/summary?${query()}`),
    now: () => summary,
    draw: load,
  });

  R.activity.openReport = openReport;
})();
