// Settings, Activity log: found on the server, newest first, by day, with repeats folded into one row.
(() => {
  const R = window.RabbidLab;
  const { $, clock, daysFromToday, esc, get, has, live, paint, panel, svg, when, where } = R;
  const KINDS = {
    signins: ['Sign-ins', 'user', '#6FA8FF'],
    accounts: ['People and accounts', 'users', '#B07CE8'],
    lab: ['Links and sensors', 'link', '#3CC7C7'],
    seats: ['Devices', 'monitor', '#F2BE6B'],
    admin: ['Updates and settings', 'updates', '#FF8A3D'],
  };
  const KIND_OF_AREA = {
    'sign-in': 'signins',
    access: 'accounts',
    users: 'accounts',
    links: 'lab',
    sensors: 'lab',
    clients: 'seats',
    admin: 'admin',
  };
  const RANGES = { 1: 'today', 7: 'in the last 7 days', 30: 'in the last 30 days', 0: 'in total' };
  const PAGE = 50;
  const REPEAT = 600000; // the same thing by the same person within ten minutes

  const filter = { search: '', person: '', days: 7, onlyProblems: false, count: PAGE };
  const ticked = new Set();
  const unfolded = new Set();
  let answer = null;
  let groups = [];
  let newestRead = 0;

  function kindOf(area) {
    return KIND_OF_AREA[area] || 'admin';
  }

  function entryKey(entry) {
    return entry.change || `${entry.at}|${entry.title}|${entry.by}`;
  }

  // whether a change can still be undone, null when it was no change or is too old
  function changeOf(entry) {
    return (entry.change && answer?.changes?.[entry.change]) || null;
  }

  function isOpen() {
    const [page, name] = where();
    return page === 'settings' && name === 'activity' && has('activity.view');
  }

  // the kind is in the address: #settings/activity/signins
  function kindShown() {
    const kind = isOpen() ? where()[2][0] : '';
    return KINDS[kind] ? kind : '';
  }

  function since() {
    const date = new Date();
    if (filter.days === 1) {
      date.setHours(0, 0, 0, 0);
    } else {
      date.setDate(date.getDate() - filter.days);
    }
    return date.toISOString();
  }

  function query(count = 0) {
    const wanted = {
      kind: kindShown(),
      by: filter.person,
      q: filter.search,
      since: filter.days ? since() : '',
      problems: filter.onlyProblems ? 'true' : '',
      count: count || '',
    };
    return new URLSearchParams(Object.entries(wanted).filter(([, value]) => value)).toString();
  }

  function isRepeat(entry, group) {
    const last = group?.items.at(-1);
    return !!last && last.title === entry.title && last.by === entry.by && new Date(last.at) - new Date(entry.at) < REPEAT;
  }

  function foldRepeats(entries) {
    const folded = [];
    for (const entry of entries) {
      if (isRepeat(entry, folded.at(-1))) {
        folded.at(-1).items.push(entry);
      } else {
        folded.push({ entry, items: [entry] });
      }
    }
    return folded;
  }

  function dayTitle(iso) {
    const days = daysFromToday(iso);
    if (days === 0 || days === -1) {
      return days ? 'Yesterday' : 'Today';
    }

    const date = new Date(iso);
    const isThisYear = date.getFullYear() === new Date().getFullYear();
    const written = { weekday: 'long', month: 'short', day: 'numeric', year: isThisYear ? undefined : 'numeric' };
    return date.toLocaleDateString([], written);
  }

  function foldKey(entry) {
    return `${entry.at}|${entry.title}`;
  }

  function resultMark(result) {
    return result === 'ok' ? '' : `<span class="al-bad">${result === 'warning' ? 'Warning' : 'Failed'}</span>`;
  }

  function repeatButton(entry, times) {
    if (times === 1) {
      return '';
    }

    const key = foldKey(entry);
    return `
      <button type="button" class="al-x" data-al-open="${esc(key)}" aria-expanded="${unfolded.has(key)}" title="Repeated ${times} times">
        ×${times}
      </button>`;
  }

  // place is the group's number, or 3:1 for the second one inside the fourth group
  function entryRow({ entry, items }, place, look = '') {
    const [label, icon, color] = KINDS[kindOf(entry.area)];
    const from = entry.area === 'sign-in' && entry.from ? `from ${entry.from}` : label;
    const about = [entry.by, from, entry.detail].filter(Boolean).join(' · ');
    const isTicked = items.every((each) => ticked.has(entryKey(each)));
    const isInPanel = panel.shows('activity', entryKey(entry));
    return `
      <div class="al-row${look}${isInPanel ? ' dw-on' : ''}" data-al-at="${place}">
        <label class="tk">
          <input type="checkbox" data-al-tick${isTicked ? ' checked' : ''} aria-label="Select ${esc(entry.title)}">
        </label>
        <span class="al-ic" data-color="${color}">${svg(icon)}</span>
        <span class="al-t">
          <b>${esc(entry.title)}</b>
          <span>${esc(about)}</span>
        </span>
        <span class="al-r">
          ${resultMark(entry.result)}
          ${changeOf(entry)?.undone ? '<span class="ubadge amber">Undone</span>' : ''}
          ${repeatButton(entry, items.length)}
          <span title="${esc(when(entry.at))}">${clock(entry.at)}</span>
        </span>
      </div>`;
  }

  function groupRows(group, index) {
    const isUnfolded = group.items.length > 1 && unfolded.has(foldKey(group.entry));
    const inside = isUnfolded
      ? group.items.map((entry, inner) => entryRow({ entry, items: [entry] }, `${index}:${inner}`, ' kid'))
      : [];
    return entryRow(group, index) + inside.join('');
  }

  function listHtml() {
    if (!groups.length) {
      return '<p class="ds-empty">No matching events.</p>';
    }

    let day = '';
    const rows = groups.map((group, index) => {
      const title = dayTitle(group.entry.at);
      const isNewDay = title !== day;
      day = title;
      return (isNewDay ? `<p class="al-day">${esc(title)}</p>` : '') + groupRows(group, index);
    });

    const isAllTicked = ticked.size === new Set(answer.entries.map(entryKey)).size;
    return `
      <div class="al-row al-head">
        <label class="tk"><input type="checkbox" data-al-all${isAllTicked ? ' checked' : ''} aria-label="Select all"></label>
        <span>Select all</span>
      </div>
      ${rows.join('')}`;
  }

  function countHtml() {
    const { total, problems } = answer;
    const kind = kindShown();
    return [
      `<b>${total}</b> ${RANGES[filter.days]}`,
      kind && KINDS[kind][0],
      problems && `<b>${problems}</b> ${problems === 1 ? 'problem' : 'problems'}`,
    ].filter(Boolean).join(' · ');
  }

  function pressIn(bar, isPressed) {
    for (const button of $(bar).children) {
      button.setAttribute('aria-pressed', String(isPressed(button)));
    }
  }

  function tickedEntries() {
    return (answer?.entries || []).filter((entry) => ticked.has(entryKey(entry)));
  }

  function undoableIn(entries) {
    return entries.map(changeOf).filter((change) => change?.undo).map((change) => change.id);
  }

  function drawActions() {
    const count = tickedEntries().length;
    const button = $('al-act');
    const number = button.querySelector('.cnt');
    button.disabled = !count;
    button.dataset.tip = count ? `${count} selected` : 'Select entries first';
    number.hidden = !count;
    number.textContent = count.toLocaleString();
  }

  function draw() {
    if (!answer) {
      return;
    }

    groups = foldRepeats(answer.entries);
    const listed = new Set(answer.entries.map(entryKey));
    for (const key of [...ticked]) {
      if (!listed.has(key)) {
        ticked.delete(key);
      }
    }

    $('al-count').innerHTML = countHtml();
    $('activity-list').innerHTML = listHtml();
    paint($('activity-list'));
    drawActions();

    const older = answer.total - answer.entries.length;
    $('al-more').innerHTML = older > 0
      ? `<button type="button" class="ds-btn" data-al-more>Show 50 more</button><span>${older} older</span>`
      : '';
    pressIn('al-range', (button) => Number(button.dataset.days) === filter.days);
    pressIn('al-res', (button) => !!button.dataset.problems === filter.onlyProblems);
  }

  // drawn again only when somebody new did something, the box may be open
  let peopleDrawn = '';

  function drawPeople() {
    const people = answer.people.map((name) => (
      `<option${name === filter.person ? ' selected' : ''}>${esc(name)}</option>`
    )).join('');
    if (people !== peopleDrawn) {
      peopleDrawn = people;
      $('al-who').innerHTML = `<option value="">All users</option>${people}`;
    }
  }

  function take(page) {
    answer = page;
    drawPeople();
    $('al-export').href = `/api/activity/export?${query()}`;
    draw();

    // the summary over the list and the open entry follow
    const detail = {
      kind: kindShown(),
      by: filter.person,
      q: filter.search,
      days: filter.days,
      problems: filter.onlyProblems,
      query: query(),
      page,
    };
    document.dispatchEvent(new CustomEvent('rabbidlab:activity', { detail }));
  }

  function find() {
    return get(`/api/activity/find?${query(filter.count)}`);
  }

  async function read() {
    newestRead += 1;
    const mine = newestRead;
    let page;
    try {
      page = await find();
    } catch (error) {
      if (mine === newestRead) {
        answer = null;
        $('activity-list').innerHTML = `<p class="ds-empty">${esc(error.message)}</p>`;
      }
      return;
    }

    // filtered by something else since
    if (mine === newestRead) {
      take(page);
    }
  }

  const following = live({
    page: isOpen,
    every: 10000,
    now: () => answer,
    draw: take,
    read: async () => {
      const newest = newestRead;
      const page = await find();
      return newest === newestRead ? page : answer;
    },
  });

  function changeFilter(change) {
    Object.assign(filter, { count: PAGE }, change);
    read();
  }

  // the group or the one entry a row stands for
  function entriesAt(row) {
    const [group, inner] = row.dataset.alAt.split(':');
    const { items } = groups[group];
    return inner === undefined ? items : [items[inner]];
  }

  function unfold(key) {
    if (!unfolded.delete(key)) {
      unfolded.add(key);
    }
    draw();
  }

  function tick(box) {
    const entries = box.matches('[data-al-all]') ? answer.entries : entriesAt(box.closest('.al-row'));
    for (const key of entries.map(entryKey)) {
      if (box.checked) {
        ticked.add(key);
      } else {
        ticked.delete(key);
      }
    }
    draw();
  }

  function clickList(event) {
    const repeats = event.target.closest('[data-al-open]');
    if (repeats) {
      unfold(repeats.dataset.alOpen);
      return;
    }
    if (event.target.matches('input')) {
      tick(event.target);
      return;
    }

    const row = !event.target.closest('label') && event.target.closest('[data-al-at]');
    if (row) {
      R.activityLog.openEntry(entriesAt(row)[0]);
    }
  }

  function clearTicks() {
    ticked.clear();
    draw();
  }

  function menuItem(act, icon, label, hint = '', isOff = false) {
    return `
      <button type="button" role="menuitem" class="am-link" data-al-do="${act}"${isOff ? ' disabled' : ''}>
        ${svg(icon)}<span>${esc(label)}</span>${hint ? `<small>${esc(hint)}</small>` : ''}
      </button>`;
  }

  function openMenu() {
    const all = tickedEntries().length;
    const undoable = undoableIn(tickedEntries()).length;
    const label = undoable ? `Undo (${undoable})` : 'Undo';
    const hint = undoable < all ? `${undoable} of ${all}` : '';
    $('al-menu').innerHTML = `
      <div class="am-links">
        ${menuItem('undo', 'history', label, hint, !undoable)}
      </div>
      <div class="am-links">
        ${menuItem('export', 'csv', 'Export selected')}
        ${menuItem('clear', 'x', 'Clear selection')}
      </div>`;

    // it's the last thing in the bar, so the menu ends where the button does
    const button = $('al-act').getBoundingClientRect();
    Object.assign($('al-menu').style, {
      position: 'fixed',
      inset: 'auto',
      width: '250px',
      margin: '0',
      left: `${Math.max(8, button.right - 250)}px`,
      top: `${button.bottom + 6}px`,
    });
    $('al-menu').showPopover();
  }

  function exportTicked() {
    const headings = ['Time (UTC)', 'User', 'From', 'Area', 'Action', 'Result', 'Details'];
    const lines = tickedEntries().map((entry) => [
      new Date(entry.at).toISOString().replace('T', ' ').slice(0, 19),
      entry.by,
      entry.from,
      entry.area,
      entry.title,
      entry.result,
      entry.detail,
    ]);
    R.saveCsv('rabbidlab-activity-selected', [headings, ...lines]);
  }

  async function undoTicked() {
    const result = await R.undo(undoableIn(tickedEntries()), { host: $('activity-list') });
    if (result) {
      clearTicks();
    }
  }

  function clickMenu(event) {
    const item = event.target.closest('[data-al-do]');
    if (!item) {
      return;
    }

    $('al-menu').hidePopover();
    ({ undo: undoTicked, export: exportTicked, clear: clearTicks })[item.dataset.alDo]();
  }

  let typing = null;
  $('al-q').addEventListener('input', () => {
    clearTimeout(typing);
    typing = setTimeout(() => changeFilter({ search: $('al-q').value.trim() }), 250);
  });
  $('al-who').addEventListener('change', () => changeFilter({ person: $('al-who').value }));
  $('al-range').addEventListener('click', (event) => {
    const button = event.target.closest('[data-days]');
    if (button) {
      changeFilter({ days: Number(button.dataset.days) });
    }
  });
  $('al-res').addEventListener('click', (event) => {
    const button = event.target.closest('[data-problems]');
    if (button) {
      changeFilter({ onlyProblems: !!button.dataset.problems });
    }
  });
  $('al-more').addEventListener('click', (event) => {
    if (event.target.closest('[data-al-more]')) {
      changeFilter({ count: filter.count + PAGE });
    }
  });
  $('activity-list').addEventListener('click', clickList);
  $('al-act').addEventListener('click', openMenu);
  $('al-menu').addEventListener('click', clickMenu);

  document.addEventListener('rabbidlab:undone', following.now);
  document.addEventListener('rabbidlab:me', () => {
    if (isOpen()) {
      read();
    } else if (has('activity.view')) {
      R.ahead(read);
    }
  });
  document.addEventListener('DOMContentLoaded', () => {
    addEventListener('hashchange', () => {
      if (isOpen()) {
        read();
      }
    });
  });

  Object.assign(R, {
    activityKinds: KINDS,
    activityKind: kindOf,
    activityLog: {
      changeOf,
      entriesAt,
      entryKey,
      readAgain: following.now,
    },
  });
})();
