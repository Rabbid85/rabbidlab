// Tools, Event log: the newest events, by log, level and time
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, badge, count, clock, when } = R;

  const ID = 'events';
  const LOGS = ['System', 'Application', 'Security'];
  const LEVELS = [
    ['1', 'Critical', 'red'],
    ['2', 'Error', 'red'],
    ['3', 'Warning', 'amber'],
    ['4', 'Information', 'grey'],
  ];
  const HOURS = [
    [1, 'Last hour'],
    [24, 'Last 24 hours'],
    [168, 'Last 7 days'],
  ];
  const LEVEL_NAMES = {
    '1,2,3,4': 'All',
    '1,2,3': 'Warning and above',
    '1,2': 'Error and above',
  };

  const blankFilter = () => ({ logs: new Set(), levels: new Set(['1', '2', '3']), hours: 24, find: '' });
  const blank = () => ({ events: null, open: null, note: '', problem: '' });

  let filter = blankFilter();
  let state = blank();

  const levelsText = () => [...filter.levels].sort().join(',');
  const isFiltered = () => !!filter.find || filter.logs.size > 0 || levelsText() !== '1,2,3' || filter.hours !== 24;

  const reader = T.poll({
    tool: ID,
    every: 20000,
    path: () => {
      const logs = encodeURIComponent([...filter.logs].join(','));
      // none ticked means all of them
      return `events?logs=${logs}&levels=${levelsText() || '1,2,3,4'}&hours=${filter.hours}`;
    },
    onAnswer: ({ events, more, warning }) => {
      const notes = [
        more && 'These are the newest only: narrow the level or the time to see the rest.',
        warning,
      ];
      const { open } = state;
      state = {
        events,
        open: open && events.find((event) => isSame(event, open)),
        note: notes.filter(Boolean).join(' '),
        problem: '',
      };
      draw();
    },
    onProblem: (problem) => {
      state = { ...blank(), problem };
      draw();
    },
  });

  const isSame = (a, b) => a.at === b.at && a.id === b.id && a.log === b.log && a.source === b.source;

  // --- drawing ---
  function levelChoice() {
    return LEVEL_NAMES[levelsText()] || LEVELS.filter(([level]) => filter.levels.has(level)).map(([, name]) => name).join(', ');
  }

  function chip(which, name, value) {
    return `
      <button type="button" class="fchip${value ? ' set' : ''}" data-event-chip="${which}" aria-haspopup="menu">
        <span>${name}</span>${value ? `<b>${esc(value)}</b>` : ''}${svg('chevron-down', 'chev')}
      </button>`;
  }

  function chipsHtml() {
    return [
      chip('logs', 'Log', LOGS.filter((log) => filter.logs.has(log)).join(', ')),
      chip('levels', 'Level', levelChoice()),
      chip('hours', 'Time', HOURS.find(([hours]) => hours === filter.hours)[1]),
      isFiltered() ? '<button type="button" class="tlink" id="tools-event-clear">Clear</button>' : '',
    ].join('');
  }

  // today's by the time alone
  function loggedAt(iso) {
    const date = new Date(iso);
    const yesterday = new Date();
    yesterday.setDate(yesterday.getDate() - 1);

    if (date.toDateString() === new Date().toDateString()) {
      return clock(iso);
    }
    if (date.toDateString() === yesterday.toDateString()) {
      return `Yesterday, ${clock(iso)}`;
    }
    return `${date.toLocaleDateString([], { month: 'short', day: 'numeric' })}, ${clock(iso)}`;
  }

  function messageHtml(event) {
    return `
      <div class="tools-ev-more">
        <p>${esc(event.text || 'This event has no message.')}</p>
        <dl>
          <dt>Log</dt><dd>${esc(event.log)}</dd>
          <dt>Event ID</dt><dd>${event.id}</dd>
          <dt>Source</dt><dd>${esc(event.source)}</dd>
          <dt>Logged</dt><dd>${esc(when(event.at))}</dd>
        </dl>
        <div class="tools-ev-acts">
          <button type="button" class="small" data-event-copy>${svg('copy')}Copy</button>
          <button type="button" class="small" data-event-only="${event.id}">${svg('filter')}Only event ${event.id}</button>
        </div>
      </div>`;
  }

  function eventHtml(event) {
    const isOpen = event === state.open;
    const [, , tone] = LEVELS.find(([, name]) => name === event.level) || LEVELS[3];

    return `
      <div class="tools-ev${isOpen ? ' on' : ''}" data-event="${state.events.indexOf(event)}"
        role="button" tabindex="0" aria-expanded="${isOpen}">
        ${badge(event.level, tone)}
        <span>${esc(loggedAt(event.at))}</span>
        <span>${esc(event.source)}</span>
        <span class="tools-ev-id">${event.id}</span>
        <span>${esc(event.text)}</span>
      </div>
      ${isOpen ? messageHtml(event) : ''}`;
  }

  function matching() {
    const typed = filter.find.trim().toLowerCase();
    return state.events.filter((event) => `${event.source} ${event.id} ${event.text}`.toLowerCase().includes(typed));
  }

  function listHtml() {
    const shown = matching();
    const none = state.events.length ? 'No events match this filter.' : 'No events of these levels in this time.';

    return `
      <div class="tools-count">
        <span>${count(shown.length, 'event')}, newest first. ${esc(state.note)}</span>
        <span class="tools-live">Live</span>
      </div>
      <div class="tools-evs">
        <div class="tools-ev tools-ev-th">
          <span>Level</span>
          <span>Logged</span>
          <span>Source</span>
          <span>ID</span>
          <span>Event</span>
        </div>
        ${shown.map(eventHtml).join('') || `<p class="tools-ev-none">${none}</p>`}
      </div>`;
  }

  function draw() {
    if (!T.isShown(ID)) {
      return;
    }

    $('tools-chips').innerHTML = chipsHtml();
    if (state.events) {
      $('tools-list').innerHTML = listHtml();
    } else {
      T.waitOrProblem(state.problem);
    }
  }

  function mount(pane) {
    pane.innerHTML = `
      <div class="fbar tools-bar">
        <span class="fcombo">
          <input type="search" id="tools-events-find" autocomplete="off" spellcheck="false" placeholder="Filter events" aria-label="Filter events">
        </span>
        <span class="fchips" id="tools-chips"></span>
      </div>
      ${T.LIST_BOX}`;

    $('tools-events-find').value = filter.find;
    $('tools-events-find').addEventListener('input', (event) => findText(event.target.value));
    pane.addEventListener('click', clicked);
    pane.addEventListener('keydown', (event) => {
      const row = event.target.closest('[data-event]');
      if (row && (event.key === 'Enter' || event.key === ' ')) {
        event.preventDefault();
        toggle(row);
      }
    });

    draw();
    reader.read();
  }

  // --- clicks ---
  function findText(text) {
    filter.find = text;
    $('tools-events-find').value = text;
    state.open = null;
    draw();
  }

  // the computer has to be asked again, but wait in case they tick another one
  function refilter() {
    state = blank();
    draw();
    reader.later(350);
  }

  function toggle(row) {
    const number = row.dataset.event;
    const event = state.events[number];
    state.open = state.open === event ? null : event;
    draw();
    document.querySelector(`[data-event="${number}"]`).focus();
  }

  function openChip(button) {
    const which = button.dataset.eventChip;
    if (which === 'hours') {
      const choices = HOURS.map(([hours, label]) => ({
        label,
        on: hours === filter.hours,
        run: () => {
          filter.hours = hours;
          refilter();
        },
      }));
      R.picker.menu(button, choices, { key: 'tools.hours' });
      return;
    }

    const items = which === 'logs'
      ? LOGS.map((log) => ({ key: log, label: log }))
      : LEVELS.map(([level, label]) => ({ key: level, label }));
    R.picker.open(button, { key: `tools.${which}`, stars: false, items, picked: filter[which], change: refilter });
  }

  function clicked(event) {
    const on = (selector) => event.target.closest(selector);

    if (on('[data-event-chip]')) {
      openChip(on('[data-event-chip]'));
    } else if (on('#tools-event-clear')) {
      filter = blankFilter();
      $('tools-events-find').value = '';
      refilter();
    } else if (on('[data-event-copy]')) {
      const { level, log, source, id, at, text } = state.open;
      R.copyText(`${level}, ${log}, ${source}, event ${id}, ${when(at)}\n${text}`, 'the event');
    } else if (on('[data-event-only]')) {
      findText(on('[data-event-only]').dataset.eventOnly);
    } else if (on('[data-event]')) {
      toggle(on('[data-event]'));
    }
  }

  function reset() {
    filter = blankFilter();
    state = blank();
  }

  T.add({ id: ID, name: 'Event log', icon: 'history', permission: 'seats.events', mount, reset, stop: reader.stop });
})();
