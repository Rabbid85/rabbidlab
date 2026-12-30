// alerts nobody has acknowledged, domain checks that failed and new network devices: what each list has, and one on the screen
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const { esc, svg, count, toast, oops, ell, clock, daysFromToday, shortDate } = R;

  function whenWords(iso) {
    const days = daysFromToday(iso);
    if (days === 0) {
      return clock(iso);
    }
    return `${days === -1 ? 'Yesterday' : shortDate(iso)}, ${clock(iso)}`;
  }

  function nameCell(row) {
    return `<span class="wt-name"><i class="${row.tone}">${svg(row.icon)}</i><b class="ell">${esc(row.name)}</b></span>`;
  }

  const whenColumn = {
    key: 'when',
    label: 'When',
    w: 136,
    on: true,
    nofilter: true,
    get: (row) => R.toMs(row.at),
    text: (row) => whenWords(row.at),
    cell: (row) => ell(whenWords(row.at), 'muted'),
  };

  // --- alerts ---
  const newDevices = () => (R.networkNow()?.devices || []).filter((device) => device.isNew);
  const ALERT_TONES = { critical: 'bad', warning: 'warn' };

  function whereOf(alert, computer) {
    const nameInTitle = /^(.+?) \(/.exec(alert.title)?.[1];
    return computer?.computer || alert.subjectName || alert.subject || nameInTitle || alert.title;
  }

  function alertRow(alert) {
    const computer = O.computerOf(alert);
    return {
      id: alert.id,
      alert,
      computer,
      at: alert.at,
      name: alert.kind.name,
      icon: alert.kind.icon,
      tone: ALERT_TONES[alert.severity] || '',
      where: whereOf(alert, computer),
      group: computer ? R.groups.name(computer.group) || 'No group' : alert.kind.area,
    };
  }

  function todoButton(label, attribute = '') {
    return `<button type="button" class="wt-do" ${attribute}>${esc(label)}</button>`;
  }

  function todoCell({ alert, computer }) {
    if (alert.approval === 'waiting') {
      return todoButton('Approve or dismiss');
    }
    if (alert.kind.id === 'net.new' && newDevices().length) {
      return todoButton('See the device', 'data-wt-go="network"');
    }

    const issue = alert.kind.fix;
    const fix = computer && issue ? O.fixOf(issue, O.stillWith(issue, [computer.id])) : null;
    if (fix?.progress) {
      return `<span class="wt-doing">${fix.isRunning ? O.spinner : ''}${esc(fix.progress)}</span>`;
    }
    return fix ? todoButton(fix.label.replace('…', ''), `data-wt-fix="${issue}"`) : todoButton('See details');
  }

  const alerts = {
    noun: 'alerts',
    name: 'Alerts not acknowledged',
    title: (number) => count(number, 'alert'),
    about: 'Nobody has acknowledged them yet.',
    page: ['Open Alerts', () => R.alerts.goToTab('fired')],
    hasTicks: () => true,
    sort: { key: 'when', dir: -1 },
    rows: () => (R.alerts.waiting() || []).map(alertRow),
    columns: [
      { key: 'name', label: 'Alert', w: 216, fixed: true, filter: true, get: (row) => row.name, cell: nameCell },
      { key: 'where', label: 'Where', w: 218, on: true, nofilter: true, get: (row) => row.where, cell: (row) => ell(row.where) },
      { key: 'group', label: 'Group', w: 120, on: true, filter: true, get: (row) => row.group, cell: (row) => ell(row.group) },
      {
        key: 'what',
        label: 'What happened',
        w: 340,
        nofilter: true,
        get: (row) => row.alert.title,
        cell: (row) => ell(row.alert.title, 'muted'),
      },
      whenColumn,
      {
        key: 'todo',
        label: 'What to do',
        w: 146,
        on: true,
        nofilter: true,
        nosort: true,
        nogroup: true,
        get: () => '',
        cell: todoCell,
      },
    ],
    buttonLabel: (ticked) => `Acknowledge ${ticked || 'all'}`,
    run: (rows) => R.alerts.acknowledge(rows.map((row) => row.id)),
    openRow: (row) => R.alerts.openFired(row.id),
  };

  // --- domain checks ---
  async function runChecksAgain(rows, button, redraw) {
    R.doing(button, 'Running');
    try {
      const checks = await R.domainChecks.read();
      const failed = checks.filter((check) => check.tone === 'bad').length;
      if (failed) {
        toast(`${count(failed, 'check')} still ${failed === 1 ? 'fails' : 'fail'}.`, '', { tone: 'warn' });
      } else {
        toast('Every check passes now.');
      }
    } catch (error) {
      oops(error);
    }
    R.doing(button);
    redraw();
  }

  function checkColumn(key, label, width, valueOf, className = '') {
    return {
      key,
      label,
      w: width,
      on: true,
      nofilter: true,
      get: (row) => valueOf(row.check) || '',
      cell: (row) => ell(valueOf(row.check) || '-', className),
    };
  }

  const domain = {
    noun: 'checks',
    name: 'Domain checks failed',
    title: (number) => `${count(number, 'check')} failed`,
    about: 'Settings that leave the domain open to attack.',
    page: ['Open Domain health', () => { location.hash = '#ad/domain'; }],
    hasTicks: () => false,
    sort: { key: 'name', dir: 1 },
    rows: () => (R.domainChecks.failed() || []).map((check) => ({
      id: check.key,
      check,
      name: check.name,
      icon: 'shield',
      tone: 'bad',
    })),
    columns: [
      { key: 'name', label: 'Check', w: 250, fixed: true, nofilter: true, get: (row) => row.name, cell: nameCell },
      checkColumn('now', 'Now', 150, (check) => check.now),
      checkColumn('best', 'Recommended', 170, (check) => check.recommended),
      checkColumn('about', 'What it means', 330, (check) => check.about, 'muted'),
    ],
    buttonLabel: () => 'Run again',
    run: runChecksAgain,
    isElsewhere: true, // its details are on another page
    openRow: (row) => R.adOpen('domain', row.id),
  };

  // --- network devices ---
  const typeOf = (row) => R.networkParts.kind(row.device)[0];
  const vendorOf = (row) => row.device.vendor || 'Unknown';

  const network = {
    noun: 'devices',
    name: 'New devices on your network',
    title: (number) => count(number, 'new device'),
    about: 'On your network for the first time.',
    page: ['Open Network', () => { location.hash = '#network'; }],
    hasTicks: () => R.networkParts.may(),
    sort: { key: 'when', dir: -1 },
    rows: () => newDevices().map((device) => ({
      id: device.id,
      device,
      at: device.first,
      name: R.networkParts.name(device),
      icon: R.networkParts.kind(device)[1],
      tone: 'warn',
    })),
    columns: [
      { key: 'name', label: 'Device', w: 250, fixed: true, nofilter: true, get: (row) => row.name, cell: nameCell },
      {
        key: 'ip',
        label: 'IP address',
        w: 130,
        on: true,
        nofilter: true,
        get: (row) => row.device.ip,
        cell: (row) => ell(row.device.ip),
      },
      { key: 'kind', label: 'Type', w: 150, on: true, filter: true, get: typeOf, cell: (row) => ell(typeOf(row)) },
      {
        key: 'vendor',
        label: 'Vendor',
        w: 160,
        on: true,
        filter: true,
        get: vendorOf,
        cell: (row) => ell(vendorOf(row), row.device.vendor ? '' : 'muted'),
      },
      { ...whenColumn, label: 'First seen' },
    ],
    buttonLabel: (ticked) => (ticked ? `Mark ${ticked} as known` : 'Mark all as known'),
    run: (rows) => R.networkParts.known(rows.map((row) => row.device)),
    openRow: (row) => R.networkParts.open(row.device),
  };

  const lists = { alerts, domain, network };

  // --- one of them on the screen, in the window or in the middle of Overview ---
  // options: its elements table, filterBar, tools, count and button (for the ticked rows, or for all)
  // store, which() of the lists ('' is none), ticked(), columns(columns, hasTicks) when they're not as they are
  // openOther(id), openRow(row), emptied() when nothing is left in it
  function makeList(options) {
    const { table, button, store, which, ticked } = options;
    let rows = [];
    let drawn = ''; // the rows as they were last drawn
    const list = () => lists[which()];
    const matchingRows = () => rows.filter(filter.test());
    const tickedRows = () => matchingRows().filter((row) => ticked().has(row.id));

    const columns = () => {
      const all = list().columns;
      return options.columns ? options.columns(all, list().hasTicks()) : all;
    };
    const tickLabel = (row) => (row.where ? `${row.name}, ${row.where}` : row.name);

    const grid = R.grid({
      el: table,
      store,
      key: () => `wait-${which()}`,
      sort: () => list().sort,
      picked: () => (which() ? tickedRows().length : 0),
      lead: () => (list().hasTicks() ? R.grid.tickColumn('wtTick', tickLabel) : null),
      cols: columns,
      row: (row) => ` data-wt-row="${esc(row.id)}" tabindex="0"`,
      empty: () => `No ${list().noun} match.`,
      redraw: fill,
    });
    const filter = R.filter.bar({
      el: options.filterBar,
      store,
      key: which,
      grid: () => grid,
      noun: () => list().noun,
      rows: () => rows,
      redraw: fill,
    });

    // the heading's box and the button are for every page of what the filter shows
    function drawTicks() {
      const shownCount = matchingRows().length;
      const tickedCount = tickedRows().length;
      button.hidden = which() === 'network' && !list().hasTicks();
      button.textContent = list().buttonLabel(tickedCount);
      button.disabled = !shownCount;

      const all = table.querySelector('[data-wt-tick-all]');
      if (all) {
        R.grid.ticks(table, 'wtTick', ticked());
        all.checked = tickedCount > 0 && tickedCount === shownCount;
        all.indeterminate = tickedCount > 0 && tickedCount < shownCount;
      }
    }

    function fill() {
      if (!which()) {
        return;
      }
      filter.draw();
      grid.tools(options.tools, options.count);
      grid.draw(matchingRows());
      drawTicks();
    }

    // false when nothing is left in it
    function draw(isForced = false) {
      if (!which() || button.querySelector('.btn-doing')) {
        return true;
      }
      rows = list().rows();
      if (!rows.length) {
        return false;
      }
      for (const id of ticked()) {
        if (!rows.some((row) => row.id === id)) {
          ticked().delete(id);
        }
      }

      const next = JSON.stringify([which(), rows.map((row) => [row.id, ...list().columns.map((column) => column.cell(row))])]);
      if (isForced || next !== drawn) {
        drawn = next;
        fill();
      }
      return true;
    }

    function tickAll(isTicked) {
      for (const { id } of matchingRows()) {
        if (isTicked) {
          ticked().add(id);
        } else {
          ticked().delete(id);
        }
      }
    }

    const rowOf = (event) => rows.find((row) => row.id === event.target.closest('[data-wt-row]')?.dataset.wtRow);

    table.addEventListener('click', (event) => {
      if (R.grid.tick(event, table, 'wtTick', ticked())) {
        if (event.target.matches('[data-wt-tick-all]')) {
          tickAll(event.target.checked);
        }
        drawTicks();
        grid.recount();
        return;
      }

      const row = rowOf(event);
      if (!row || event.target.closest('.tk')) {
        return;
      }
      const { wtGo, wtFix } = event.target.closest('.wt-do')?.dataset || {};
      if (wtGo) {
        options.openOther(wtGo);
      } else if (wtFix) {
        O.fixComputers(wtFix, [row.computer.id]);
      } else {
        options.openRow(row);
      }
    });
    table.addEventListener('keydown', (event) => {
      if (event.key === 'Enter' && event.target.matches('[data-wt-row]')) {
        options.openRow(rowOf(event));
      }
    });
    button.addEventListener('click', () => {
      const chosen = tickedRows().length ? tickedRows() : matchingRows();
      list().run(chosen, button, () => {
        if (!draw(true)) {
          options.emptied();
        }
      });
    });

    return {
      draw,
      fill,
      size: () => rows.length,
      // for another list, or the same one opened again
      reset() {
        rows = list().rows();
        filter.clear();
        grid.turn(0);
      },
    };
  }

  R.waiting = { lists, makeList };
})();
