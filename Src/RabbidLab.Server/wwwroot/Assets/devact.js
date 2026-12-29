// the Activity tab on a computer, what happened on it with the newest first
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, get, none, panel, picker } = R;

  const DAYS_KEPT = 180;
  const USUAL = picker.days(7);
  const KINDS = [
    { key: 'task', label: 'Tasks' },
    { key: 'update', label: 'Updates' },
    { key: 'link', label: 'Connection' },
    { key: 'help', label: 'Help requests' },
    { key: 'watch', label: 'Watched programs' },
  ];
  const ICONS = { task: 'code', help: 'message', watch: 'shield' };

  const filter = { ...USUAL, kinds: new Set(), text: '' };
  let shown = null; // the computer it's drawn for
  let loaded = null; // { path, entries, problem }

  const find = (selector) => panel.body.querySelector(selector);

  // --- reading ---
  function pathNow() {
    const query = new URLSearchParams({ since: filter.since.toISOString() });
    if (filter.until) {
      query.set('until', filter.until.toISOString());
    }
    return `/api/clients/${encodeURIComponent(shown.id)}/activity?${query}`;
  }

  const current = () => (loaded?.path === pathNow() ? loaded : null);

  async function read() {
    const path = pathNow();
    let answer;
    try {
      const { entries } = await get(path);
      answer = { path, entries, problem: '' };
    } catch (error) {
      // what we have beats an error
      answer = current()?.entries ? loaded : { path, entries: null, problem: error.message };
    }

    // other dates or another computer by now
    if (shown && path !== pathNow()) {
      return read();
    }
    return answer;
  }

  const live = R.live({
    page: () => !!shown && D.computerInPanel()?.id === shown.id,
    every: 30000,
    read,
    now: () => loaded,
    draw: (answer) => {
      loaded = answer;
      drawList();
    },
  });

  // --- the list ---
  function iconOf(entry) {
    if (entry.kind === 'link') {
      return entry.tone === 'bad' ? 'alert' : 'check';
    }
    if (entry.kind in ICONS) {
      return ICONS[entry.kind];
    }
    return /^(Software|Inventory)/.test(entry.title) ? 'box' : 'download';
  }

  function dayName(date) {
    const today = new Date();
    const yesterday = new Date();
    yesterday.setDate(today.getDate() - 1);

    if (date.toDateString() === today.toDateString()) {
      return 'Today';
    }
    if (date.toDateString() === yesterday.toDateString()) {
      return 'Yesterday';
    }

    const format = { weekday: 'long', month: 'long', day: 'numeric' };
    if (date.getFullYear() !== today.getFullYear()) {
      format.year = 'numeric';
    }
    return date.toLocaleDateString([], format);
  }

  function entryHtml(entry) {
    const time = new Date(entry.at).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
    return `
      <li class="${entry.tone === 'bad' ? 'bad' : ''}">
        <span>${svg(iconOf(entry))}</span>
        <div>
          <b>${esc(entry.title)}</b>
          ${entry.detail ? `<p>${esc(entry.detail)}</p>` : ''}
        </div>
        <small>
          <b>${esc(time)}</b>
          ${esc(entry.by || '')}
        </small>
      </li>`;
  }

  function daysHtml(entries) {
    const days = Map.groupBy(entries, (entry) => dayName(new Date(entry.at)));
    return [...days].map(([day, ofDay]) => `
      <h4 class="da-day">${esc(day)}</h4>
      <ol class="da-list">${ofDay.map(entryHtml).join('')}</ol>`).join('');
  }

  function isWanted(entry) {
    if (filter.kinds.size && !filter.kinds.has(entry.kind)) {
      return false;
    }
    const words = `${entry.title} ${entry.detail || ''} ${entry.by || ''}`;
    return words.toLowerCase().includes(filter.text.toLowerCase());
  }

  function listHtml() {
    const answer = current();
    if (!answer) {
      return '<div data-seat-skel></div>';
    }
    if (!answer.entries) {
      return none(`Could not load the activity. ${answer.problem}`);
    }

    const wanted = answer.entries.filter(isWanted);
    if (wanted.length) {
      return daysHtml(wanted);
    }
    return none(answer.entries.length ? 'No activity matches this filter.' : 'No activity in this time.');
  }

  function chip(name, label, value) {
    return `
      <button type="button" class="fchip${value ? ' set' : ''}" data-da="${name}">
        <span>${label}</span>
        ${value ? `<b>${esc(value)}</b>` : ''}
        ${svg('chevron-down', 'chev')}
      </button>`;
  }

  function chipsHtml() {
    const kinds = KINDS.filter((kind) => filter.kinds.has(kind.key)).map((kind) => kind.label);
    const isFiltered = filter.label !== USUAL.label || kinds.length || filter.text;
    return `
      ${chip('date', 'Date', filter.label)}
      ${chip('kind', 'Kind', kinds.join(', '))}
      ${isFiltered ? '<button type="button" class="tlink" data-da="clear">Clear</button>' : ''}`;
  }

  // leaves the box alone, someone may be typing in it
  function drawList() {
    const list = shown && find('[data-da-list]');
    if (!list) {
      return;
    }

    find('[data-da-chips]').innerHTML = chipsHtml();
    list.innerHTML = listHtml();
    const waiting = list.querySelector('[data-seat-skel]');
    if (waiting) {
      R.skeleton(waiting, 'rows', 3);
    }
  }

  function draw(computer) {
    const isOther = shown?.id !== computer.id;
    shown = computer;
    if (isOther) {
      queueMicrotask(live.now);
    }

    return `
      <div class="fbar da-bar">
        <span class="fcombo">
          <input type="search" data-da="find" autocomplete="off" spellcheck="false" placeholder="Filter activity" aria-label="Filter activity" value="${esc(filter.text)}">
        </span>
        <span class="fchips" data-da-chips>${chipsHtml()}</span>
      </div>
      <div class="da-time" data-da-list>${listHtml()}</div>
      <p class="da-kept">Activity is kept for ${DAYS_KEPT} days.</p>`;
  }

  // --- the filter ---
  function setDates(dates) {
    Object.assign(filter, dates);
    drawList();
    live.now();
  }

  function clearFilter() {
    filter.kinds.clear();
    filter.text = '';
    find('[data-da="find"]').value = '';
    setDates(USUAL);
  }

  panel.body.addEventListener('input', (event) => {
    if (event.target.matches('[data-da="find"]')) {
      filter.text = event.target.value.trim();
      drawList();
    }
  });

  panel.body.addEventListener('click', (event) => {
    const button = event.target.closest('button[data-da]');
    if (!button) {
      return;
    }

    if (button.dataset.da === 'date') {
      picker.range(button, {
        key: 'devact.date',
        now: filter.label,
        most: DAYS_KEPT,
        pick: setDates,
      });
    } else if (button.dataset.da === 'kind') {
      picker.open(button, {
        key: 'devact.kind',
        stars: false,
        items: KINDS,
        picked: filter.kinds,
        change: drawList,
      });
    } else {
      clearFilter();
    }
  });

  D.addTab({
    key: 'activity',
    label: 'Activity',
    can: (computer) => !computer.server,
    draw,
    opened: () => live.now(),
    left: () => {
      shown = null;
    },
  });
})();
