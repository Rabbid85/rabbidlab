// Devices, the Computers list: its views, its columns, what the filters can ask for, and letting a computer in or turning it away.
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, howLong, panel, send, shortAgo, sure, svg, toast, toMs } = R;
  const D = R.devices;
  const COLUMNS = 'rabbidlab.grid.cols.computers';
  const DASH = '<span class="muted">-</span>';

  const isState = (state) => (computer) => D.stateOf(computer) === state;

  // key, name, which computers, and the color of its number. null is a line between them
  const VIEWS = [
    ['all', 'All computers', () => true],
    ['online', 'Online', isState('online')],
    ['offline', 'Offline', isState('offline')],
    ['waiting', 'Pending approval', isState('waiting'), 'amber'],
    ['rejected', 'Rejected', isState('rejected')],
    null,
    ['updates', 'Needs updates', (computer) => computer.inventory?.missing > 0, 'amber'],
    ['restart', 'Needs restart', (computer) => !!computer.inventory?.restartNeeded, 'amber'],
    ['disk', 'Low disk space', (computer) => computer.inventory?.disk != null && computer.inventory.disk < 15, 'red'],
    ['errors', 'Has errors', (computer) => computer.problems?.length > 0, 'red'],
    ['behind', 'Client out of date', (computer) => computer.behind],
  ];

  let view = VIEWS[0];

  function showView(key) {
    view = VIEWS.find((each) => each?.[0] === key) || VIEWS[0];
  }

  function rows() {
    return D.rows().filter(view[2]);
  }

  function gigabytes(bytes) {
    return `${Math.round(bytes / 1073741824).toLocaleString()} GB`;
  }

  function field(key, label, type, get) {
    return { key, label, type, get };
  }

  function wholeGigabytes(computer) {
    const memory = computer.inventory?.memory;
    return memory ? Math.round(memory / 1073741824) : undefined;
  }

  const FIELDS = [
    ['Computer', [
      field('computer', 'Name', 'text', (computer) => computer.computer),
      field('state', 'State', 'choice', (computer) => D.STATES[D.stateOf(computer)]),
      field('os', 'Operating system', 'choice', (computer) => computer.os),
      field('user', 'Signed in', 'choice', (computer) => computer.user),
      field('version', 'Client version', 'choice', (computer) => computer.version),
      field('address', 'Address', 'text', (computer) => D.addressText(computer.address)),
      field('lastSeen', 'Last seen', 'days', (computer) => computer.lastSeen),
    ]],
    ['Health', [
      field('missing', 'Missing updates', 'number', (computer) => computer.inventory?.missing),
      field('restart', 'Restart required', 'yes', (computer) => !!computer.inventory?.restartNeeded),
      field('disk', 'Free on C: (%)', 'number', (computer) => computer.inventory?.disk),
      field('started', 'Running since', 'days', (computer) => computer.inventory?.started),
    ]],
    ['Hardware', [
      field('manufacturer', 'Manufacturer', 'choice', (computer) => computer.inventory?.manufacturer),
      field('model', 'Model', 'choice', (computer) => computer.inventory?.model),
      field('serial', 'Serial number', 'text', (computer) => computer.inventory?.serial),
      field('processor', 'Processor', 'choice', (computer) => computer.inventory?.processor),
      field('memory', 'Memory (GB)', 'number', wholeGigabytes),
    ]],
  ];

  function nameCell(computer) {
    const isHere = computer.server || computer.thisServer;
    const icon = isHere || /server/i.test(computer.os || '') ? 'server' : 'laptop';
    return `
      <div class="who">
        <span class="pic"${isHere ? ' data-tip="This server"' : ''}>${svg(icon)}</span>
        <b class="ell">${esc(computer.computer)}</b>
      </div>`;
  }

  function stateCell(computer) {
    if (computer.uninstalling) {
      return '<span class="state waiting">Uninstalling</span>';
    }
    if (computer.removalUntil) {
      return `<span class="state waiting" data-tip="Uninstall allowed until ${esc(R.clock(computer.removalUntil))}">Unlocked</span>`;
    }
    return D.stateHtml(computer);
  }

  function errorsCell({ problems }) {
    return problems?.length ? `<span class="state bad">${R.count(problems.length, 'error')}</span>` : DASH;
  }

  function updatesCell({ inventory, server }) {
    if (server) {
      return DASH;
    }
    if (inventory?.missing == null) {
      return '<span class="muted">Not checked</span>';
    }
    return inventory.missing
      ? `<span class="state waiting">${inventory.missing} missing</span>`
      : '<span class="state online">Up to date</span>';
  }

  function restartText({ inventory }) {
    if (!inventory) {
      return '';
    }
    return inventory.restartNeeded ? 'Required' : 'No';
  }

  function restartCell(computer) {
    const text = restartText(computer);
    return text === 'Required' ? `<span class="state waiting">${text}</span>` : `<span class="muted">${text || '-'}</span>`;
  }

  function diskCell({ inventory }) {
    if (inventory?.disk == null) {
      return DASH;
    }
    return inventory.disk < 15 ? `<span class="old">${inventory.disk}%</span>` : `<span>${inventory.disk}%</span>`;
  }

  function versionCell(computer) {
    if (computer.server) {
      return '<span class="muted">Not installed</span>';
    }
    if (!computer.behind) {
      return `<span>${esc(computer.version || '?')}</span>`;
    }
    const hint = computer.update === 'back' ? 'Rolled back' : 'Out of date';
    return `<span class="old" data-tip="${hint}">${esc(computer.version || '?')}</span>`;
  }

  function monoCell(text) {
    return `<span class="mono muted ell">${esc(text)}</span>`;
  }

  function upFor({ inventory }) {
    return inventory?.started ? howLong(inventory.started) : '';
  }

  function columns() {
    return [
      {
        key: 'computer',
        label: 'Computer',
        w: 165,
        fixed: true,
        get: (computer) => computer.computer,
        cell: nameCell,
      },
      {
        key: 'state',
        label: 'State',
        w: 80,
        on: true,
        filter: true,
        get: (computer) => ({ waiting: 0, online: 1, offline: 2 })[D.stateOf(computer)],
        text: (computer) => D.STATES[D.stateOf(computer)],
        cell: stateCell,
      },
      {
        key: 'os',
        label: 'Operating system',
        w: 135,
        on: true,
        get: (computer) => computer.os,
        cell: (computer) => R.ell(computer.os || ''),
      },
      {
        key: 'user',
        label: 'Signed in',
        w: 110,
        on: true,
        get: (computer) => computer.user,
        cell: (computer) => (computer.user ? R.ell(computer.user) : '<span class="nobody">None</span>'),
      },
      {
        key: 'group',
        label: 'Group',
        w: 150,
        on: true,
        filter: true,
        get: (computer) => (computer.server ? '' : D.groupName(computer)),
        cell: (computer) => (computer.server ? DASH : D.hooks.groupCell(computer)),
      },
      {
        key: 'problems',
        label: 'Errors',
        w: 80,
        on: true,
        get: (computer) => computer.problems?.length || 0,
        text: (computer) => computer.problems?.length || '',
        cell: errorsCell,
      },
      {
        key: 'missing',
        label: 'Updates',
        w: 90,
        on: true,
        get: (computer) => computer.inventory?.missing ?? -1,
        text: (computer) => computer.inventory?.missing ?? '',
        cell: updatesCell,
      },
      {
        key: 'restart',
        label: 'Restart',
        w: 70,
        get: (computer) => (computer.inventory?.restartNeeded ? 1 : 0),
        text: restartText,
        cell: restartCell,
      },
      {
        key: 'disk',
        label: 'Free on C:',
        w: 75,
        on: true,
        get: (computer) => computer.inventory?.disk ?? -1,
        text: (computer) => (computer.inventory?.disk == null ? '' : `${computer.inventory.disk}%`),
        cell: diskCell,
      },
      {
        key: 'uptime',
        label: 'Uptime',
        w: 80,
        get: (computer) => toMs(computer.inventory?.started),
        text: upFor,
        cell: (computer) => `<span class="muted">${esc(upFor(computer) || '-')}</span>`,
      },
      {
        key: 'lastSeen',
        label: 'Last seen',
        w: 80,
        get: (computer) => toMs(computer.lastSeen),
        text: (computer) => computer.lastSeen || '',
        cell: (computer) => `<span class="muted">${esc(shortAgo(computer.lastSeen))}</span>`,
      },
      {
        key: 'version',
        label: 'Client',
        w: 95,
        on: true,
        get: (computer) => (computer.server ? '' : computer.version),
        text: (computer) => (computer.server ? 'Not installed' : computer.version || ''),
        cell: versionCell,
      },
      {
        key: 'address',
        label: 'Address',
        w: 105,
        get: (computer) => D.addressText(computer.address),
        cell: (computer) => monoCell(D.addressText(computer.address)),
      },
      {
        key: 'mac',
        label: 'MAC address',
        w: 135,
        get: (computer) => computer.inventory?.mac || '',
        cell: (computer) => monoCell(computer.inventory?.mac || '-'),
      },
      {
        key: 'model',
        label: 'Model',
        w: 180,
        get: (computer) => [computer.inventory?.manufacturer, computer.inventory?.model].filter(Boolean).join(' '),
      },
      {
        key: 'serial',
        label: 'Serial number',
        w: 140,
        get: (computer) => computer.inventory?.serial || '',
      },
      {
        key: 'processor',
        label: 'Processor',
        w: 220,
        get: (computer) => computer.inventory?.processor || '',
      },
      {
        key: 'memory',
        label: 'Memory',
        w: 80,
        get: (computer) => computer.inventory?.memory || 0,
        text: (computer) => (computer.inventory?.memory ? gigabytes(computer.inventory.memory) : ''),
        cell: (computer) => (computer.inventory?.memory ? gigabytes(computer.inventory.memory) : ''),
      },
      ...D.hooks.fieldCols(),
    ];
  }

  // Approve and Reject stand on the row, the rest is in the side panel
  function rowButtons(computer) {
    const state = D.stateOf(computer);
    const canReject = has('seats.reject');
    if (state === 'waiting') {
      return (has('seats.approve') ? '<button type="button" class="small primary" data-approve>Approve</button>' : '')
        + (canReject ? '<button type="button" class="small" data-reject>Reject</button>' : '');
    }
    return state === 'rejected' && canReject ? '<button type="button" class="small" data-unreject>Allow again</button>' : '';
  }

  // room for the buttons only while some row has them
  function buttonColumn() {
    const buttons = D.computers().map(rowButtons).join('');
    if (!buttons) {
      return null;
    }

    let width = 84;
    if (buttons.includes('data-approve') && buttons.includes('data-reject')) {
      width = 158;
    } else if (buttons.includes('data-unreject')) {
      width = 104;
    }
    return { w: width, cell: (computer) => `<span class="acts">${rowButtons(computer)}</span>` };
  }

  function emptyText() {
    if (D.computers().length) {
      return 'No computers match this view.';
    }
    return D.isRead()
      ? `No computers yet. Click Add computers to install the ${R.app()} client.`
      : 'Could not load the computer list.';
  }

  // a column that came later shows once for somebody who had already picked their own
  function addColumnOnce(mark, change) {
    if (R.stored(`${COLUMNS}.${mark}`)) {
      return;
    }

    const chosen = R.saved(COLUMNS);
    if (Array.isArray(chosen)) {
      R.save(COLUMNS, [...new Set(change(chosen))]);
    }
    R.store(`${COLUMNS}.${mark}`, '1');
  }

  let made = null;

  function makeGrid() {
    addColumnOnce('client', (chosen) => [...chosen, 'version']);
    addColumnOnce('errors', (chosen) => [...chosen, 'problems']);
    addColumnOnce('group', (chosen) => [...chosen.filter((key) => key !== 'tier'), 'group']);

    return R.grid({
      el: $('seats-table'),
      key: 'computers',
      cols: columns,
      sort: { key: 'computer', dir: 1 },
      lead: () => D.hooks.lead(),
      tail: buttonColumn,
      picked: () => D.shown().filter((computer) => D.picked.has(computer.id)).length,
      clear: () => D.clearTicks(),
      row: (computer) => ` data-client="${esc(computer.id)}"`,
      rowClass: (computer) => (computer.rejected || (computer.approved && !computer.online) ? 'off' : ''),
      empty: emptyText,
      loading: D.reading,
      redraw: () => D.draw(),
    });
  }

  function grid() {
    made ||= makeGrid();
    return made;
  }

  function viewLink(each) {
    if (!each) {
      return '<i></i>';
    }

    const [key, name, test, tone] = each;
    const count = D.isRead() ? D.rows().filter(test).length : '';
    const current = each === view ? ' aria-current="page"' : '';
    return `
      <a href="#seats/computers/${key}"${current}>
        <span class="nm">${esc(name)}</span>
        <small class="${count && tone ? `tone ${tone}` : ''}">${count}</small>
      </a>`;
  }

  function tabCount() {
    if (!D.isRead()) {
      return '';
    }
    return D.at() === 'computers' ? D.shown().length : rows().length;
  }

  function tabHtml(tab) {
    if (!has('seats.view')) {
      return '';
    }
    const address = view === VIEWS[0] ? '#seats' : `#seats/computers/${view[0]}`;
    return tab(address, D.at() === 'computers', 'monitor', 'Computers', tabCount());
  }

  D.lists.computers = ['Computers', 'monitor'];
  D.more.computers = {
    table: 'seats-table',
    tabs: tabHtml,
    views: () => VIEWS.map(viewLink).join(''),
    grid,
    rows,
    count: () => D.rows().length,
    can: () => has('seats.view'),
    noun: 'computers',
    fields: () => FIELDS,
  };

  function sayFailed(computer, error) {
    if (!error.cancelled) {
      toast(`Could not complete the action on ${computer.computer}.`, error.message, { tone: 'warn' });
    }
  }

  // the server's answer, or null when it did not work
  async function change(computer, what, body) {
    try {
      const answer = await send(`/api/clients/${encodeURIComponent(computer.id)}/${what}`, body);
      D.sayProblem('');
      return answer;
    } catch (error) {
      D.sayProblem(error.cancelled ? '' : error.message);
      if (panel.is('seats')) {
        sayFailed(computer, error);
      }
      return null;
    }
  }

  async function approve(computer) {
    await change(computer, 'approve');
    D.reload();
  }

  async function sendAndSay(computer, what, title, text) {
    try {
      await send(`/api/clients/${encodeURIComponent(computer.id)}/${what}`);
      toast(title, text);
    } catch (error) {
      sayFailed(computer, error);
    }
    D.reload();
  }

  function askReject(computer) {
    const name = computer.computer;
    const lead = 'For a computer that should not be here. Its client is told no at its next try, within a minute, and then asks only '
      + 'once a day. The computer stays in the list as Rejected, so it cannot ask again unseen. Allow again undoes it.';
    sure(`Reject ${name}?`, lead, 'Reject', () => (
      sendAndSay(computer, 'reject', `${name} was rejected.`, 'Allow again puts it back to pending approval.')
    ));
  }

  function allowAgain(computer) {
    const text = 'Its client asks again within a day, or at once when Ask again now is selected on the computer.';
    return sendAndSay(computer, 'allow', `${computer.computer} is pending approval again.`, text);
  }

  $('seats-table').addEventListener('click', ({ target }) => {
    // the ticks and the group's button are other scripts'
    const row = target.closest('.tk, [data-grp-pick]') ? null : target.closest('[data-client]');
    const computer = row && D.rows().find((each) => each.id === row.dataset.client);
    if (!computer) {
      return;
    }

    if (target.matches('[data-approve]')) {
      approve(computer);
    } else if (target.matches('[data-reject]')) {
      askReject(computer);
    } else if (target.matches('[data-unreject]')) {
      allowAgain(computer);
    } else if (panel.shows('seats', computer.id)) {
      panel.close();
    } else {
      D.show(computer);
    }
  });

  Object.assign(D, {
    views: VIEWS,
    view: () => view[0],
    showView,
    gigabytes,
    change,
    approveOne: approve,
    askReject,
    allowAgain,
  });
})();
