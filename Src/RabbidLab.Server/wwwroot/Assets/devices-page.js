// The Devices page: its lists down the left, the numbers and tabs on top, and the open list under its filter bar.
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, listed, panel, stat, svg } = R;
  const D = R.devices;

  let at = 'computers';
  let shown = [];
  let bar = null;

  function openList() {
    return D.more[at];
  }

  function isOpen() {
    return !$('page-seats').hidden;
  }

  // the bar over the list: search, a chip per column and saved filters
  function filterBar() {
    bar ||= R.filter.bar({
      el: $('dv-fbar'),
      key: () => at,
      grid: () => openList().grid(),
      rows: () => openList().rows(),
      fields: () => openList().fields?.() || null,
      noun: () => openList().noun,
      redraw: () => draw(),
    });
    return bar;
  }

  function forgetRemoved() {
    for (const id of D.picked) {
      if (!D.computers().some((computer) => computer.id === id)) {
        D.picked.delete(id);
      }
    }
  }

  // a client update that went wrong on one computer isn't sent to the others
  function stoppedText() {
    const computers = D.computers();
    const back = computers.filter((computer) => computer.update === 'back');
    const missing = computers.filter((computer) => computer.update === 'missing');
    const { newest } = computers.find((computer) => computer.newest);
    const names = (back.length ? back : missing).map((computer) => computer.computer);
    const who = names.length > 3 ? `${names.length} computers` : listed(names) || 'A computer';
    const before = back.length + missing.length === 1 && back.length ? back[0].version : 'the client before it';
    const what = back.length ? `went back to ${before}` : 'did not check in again after the update';
    return `Client ${newest} is stopped: ${who} ${what}. No other computer gets it. `
      + 'To install it anyway, use Update client under Actions.';
  }

  function drawStopped() {
    const isStopped = at === 'computers' && D.computers().some(({ update }) => update === 'stopped' || update === 'back');
    $('dv-stopped').hidden = !isStopped;
    if (isStopped) {
      $('dv-stopped').lastElementChild.textContent = stoppedText();
    }
  }

  // a list that is a tab under another one keeps that one lit
  function mainList() {
    return openList().under || at;
  }

  function drawSidebar() {
    for (const link of document.querySelectorAll('#dv-rail a[data-dv]')) {
      if (link.dataset.dv === mainList()) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
    }

    $('dv-views').innerHTML = mainList() === 'computers' ? openList().views?.() || '' : '';
    for (const [key, list] of Object.entries(D.more)) {
      const count = $(`dv-n-${key}`);
      if (count) {
        count.textContent = list.count() || '';
      }
    }
  }

  // placeholders until the computers are read, a dash when that failed
  function numberOf(test) {
    if (D.isRead()) {
      return D.rows().filter(test).length;
    }
    return D.failed() ? '—' : null;
  }

  function drawNumbers() {
    if (!has('seats.view')) {
      $('dv-stats').innerHTML = '';
      return;
    }

    $('dv-stats').innerHTML = [
      stat(numberOf((computer) => D.stateOf(computer) === 'online'), 'Online'),
      stat(numberOf((computer) => D.stateOf(computer) === 'offline'), 'Offline'),
      stat(numberOf((computer) => D.stateOf(computer) === 'waiting'), 'Pending approval'),
      stat(numberOf((computer) => computer.inventory?.missing > 0), 'Missing updates'),
    ].join('');
  }

  function tab(href, isCurrent, icon, label, count, attributes = '') {
    const current = isCurrent ? ' aria-current="true"' : '';
    return `<a href="${href}"${attributes}${current}>${svg(icon)}${esc(label)} <small>${count}</small></a>`;
  }

  function drawTabs() {
    const main = mainList();
    const others = Object.values(D.more).filter((list) => list.under === main && list.can());
    if (others.length) {
      $('dv-tabs').innerHTML = (D.more[main].tabs?.(tab) || '') + others.map((list) => list.tabs(tab)).join('');
      return;
    }

    const [name, icon] = D.lists[at];
    const isWaiting = openList().grid().loading?.() || D.failed();
    $('dv-tabs').innerHTML = `
      <a aria-current="true">${svg(icon)}${esc(name)} <small>${isWaiting ? '' : shown.length}</small></a>`;
  }

  function showTable() {
    for (const [key, list] of Object.entries(D.more)) {
      for (const id of list.tables || [list.table]) {
        $(id).hidden = key !== at || id !== list.table;
      }
    }
  }

  function drawPage() {
    if (!openList().can()) {
      at = has('seats.view') ? 'computers' : 'sessions';
    }
    $('page-seats').dataset.at = at;
    forgetRemoved();

    // Deploy the client is a page of its own, with no list
    const grid = openList().grid();
    const hasList = typeof grid.cols === 'function';
    shown = hasList ? openList().rows().filter(filterBar().test()) : [];
    $('dv-fbar').hidden = !hasList;
    $('dv-card').hidden = !hasList;
    $('dv-side').hidden = !hasList;

    drawStopped();
    drawSidebar();
    drawNumbers();
    drawTabs();
    showTable();
    if (hasList) {
      filterBar().draw();
      grid.tools($('dv-tools'), $('dv-rows'));
    }
    grid.draw(shown);
    openList().drawn?.();
  }

  // the panel of a computer can be open over any page
  function draw({ isLive = false } = {}) {
    D.drawCount();
    if (isOpen()) {
      drawPage();
    }
    D.drawPanel(isLive);
    if (isOpen()) {
      D.hooks.drawn();
    }
  }

  // #seats/sessions, or a view of the computers: #seats/computers/waiting
  function openFromAddress([name, view] = []) {
    const list = Object.hasOwn(D.lists, name || '') ? name : 'computers';
    if (list !== at) {
      if (panel.is('seats') || panel.is('devices')) {
        panel.close();
      }
      // not the last one's error
      D.setProblem('');
    }

    at = list;
    D.showView(at === 'computers' ? view : 'all');
    draw();
  }

  function exportList() {
    const name = at === 'computers' ? `computers-${D.view()}` : at;
    openList().grid().csv(shown, `devices-${name}`);
  }

  $('dv-export').addEventListener('click', exportList);
  $('dv-refresh').addEventListener('click', () => R.refresh($('dv-refresh'), $('dv-lib'), 'Refreshing…', D.reload));

  // after every other script heard of the new address
  document.addEventListener('DOMContentLoaded', () => {
    document.addEventListener('rabbidlab:show', ({ detail: [page, , rest] }) => {
      if (page === 'seats') {
        openFromAddress(rest);
      }
    });
    addEventListener('hashchange', () => {
      if (R.where()[0] === 'seats' && (has('seats.view') || has('sessions.view'))) {
        D.reload();
      }
    });
  });

  Object.assign(D, {
    at: () => at,
    openList,
    isOpen,
    shown: () => shown,
    grid: () => openList().grid(),
    draw: () => draw(),
    drawAgain: () => draw({ isLive: true }),
  });
})();
