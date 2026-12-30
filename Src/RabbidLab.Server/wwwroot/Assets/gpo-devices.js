// Devices: the Group Policy tab of a computer, and the list of what Group Policy did on each one
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, facts, section, none, badge, muted, count, since, nameCell, toMs } = R;
  const policy = R.groupPolicy;

  const FIRST_CLIENT = '1.1.211'; // older ones don't read it
  const WHY_NOT = {
    security: 'Denied by security filtering',
    wmi: 'Denied by WMI filter',
    disabled: 'Settings disabled in the GPO',
    link: 'Link disabled',
    empty: 'No settings',
  };

  // for the names of the GPOs
  function loadNames() {
    if (has('gpo.view') && !policy.data) {
      policy.load();
    }
  }

  // --- the tab ---
  const heading = (label, number) => `${label} <small>${number}</small>`;
  const isId = (name) => /^\{[0-9A-F-]+\}$/i.test(name);

  // one that was filtered out comes with its ID for a name
  function nameOf({ id, name }) {
    const known = policy.gpoOf(id)?.name;
    if (known) {
      return known;
    }
    return name && !isId(name) ? name : policy.nameOf(id);
  }

  function linkWords({ link }) {
    if (link === 'Local') {
      return 'Local Group Policy';
    }
    return link ? `Linked to ${link}` : '';
  }

  function linesHtml(gpos, wordsOf) {
    return policy.linesHtml(gpos.map((gpo) => {
      const canOpen = has('gpo.view') && policy.gpoOf(gpo.id);
      return {
        name: nameOf(gpo),
        detail: wordsOf(gpo),
        right: canOpen ? svg('right', 'acc-go') : '',
        attr: canOpen ? `data-gpo-open-pc="${esc(gpo.id)}"` : '',
      };
    }));
  }

  function refreshWords(computer) {
    if (!computer?.refreshed) {
      return 'Unknown';
    }
    const from = computer.dc ? ` from ${computer.dc.split('.')[0].toUpperCase()}` : '';
    return since(computer.refreshed) + from;
  }

  function refreshHtml({ computer, user, checked }, button) {
    return section('Last refresh', facts([
      ['When', esc(refreshWords(computer))],
      computer?.took && ['Duration', esc(`${computer.took} seconds${computer.slow ? ' (slow link)' : ''}`)],
      ['Computer', computer ? `${count(computer.applied.length, 'GPO')} applied` : 'Not available'],
      ['User', esc(user ? `${count(user.applied.length, 'GPO')} applied to ${user.who}` : 'No user signed in at last refresh')],
      computer?.som && ['OU', esc(computer.som)],
      ['Reported', esc(since(checked))],
    ]), button);
  }

  function errorHtml({ source, text, warning, when }) {
    return `
      <div class="mrow">
        <div class="two">
          <b>${esc(source)}${warning ? ' (warning)' : ''}</b>
          <small>${esc(text)}</small>
        </div>
        <span class="err-when">${esc(since(when))}</span>
      </div>`;
  }

  function errorsHtml(errors) {
    if (!errors.length) {
      return '';
    }
    return section(
      heading('Errors', errors.length),
      `<div class="dw-list seat-list err-list">${errors.map(errorHtml).join('')}</div>`,
    );
  }

  function appliedHtml(to, side) {
    if (!side) {
      return '';
    }
    const { applied } = side;
    return section(heading(`Applied to ${esc(to)}`, applied.length), applied.length ? linesHtml(applied, linkWords) : none('None.'));
  }

  function deniedHtml(denied) {
    const wordsOf = ({ why }) => WHY_NOT[why] || 'Not applied';
    return section(
      heading('Not applied', denied.length),
      denied.length ? linesHtml(denied, wordsOf) : none('All GPOs in scope were applied.'),
    );
  }

  // what the registry says in the end. What the client couldn't read isn't listed
  function localHtml(local) {
    const isRead = (value) => value !== null && value !== undefined;
    const onOff = (value) => (value ? 'Enabled' : 'Disabled');
    const orNever = (number, never, noun) => (number === 0 ? never : count(number, noun));
    const lockedFor = local.lockout && local.lockoutMinutes ? ` (locked out for ${local.lockoutMinutes} min)` : '';

    const rows = [
      ['Minimum password length', local.minLength, (number) => count(number, 'character')],
      ['Maximum password age', local.maxAge, (days) => orNever(days, 'Never expires', 'day')],
      ['Lockout threshold', local.lockout, (tries) => orNever(tries, 'Never', 'failed attempt') + lockedFor],
      ['Windows Firewall', local.firewall],
      ['Remote Desktop', local.rdp],
      ['User Account Control', local.uac, onOff],
      ['SMBv1', local.smb1, onOff],
      ['Audit logon', local.auditLogon],
    ];
    return section('Resultant local policy', facts(rows
      .filter(([, value]) => isRead(value) && value !== '')
      .map(([label, value, words = String]) => [label, esc(words(value))])));
  }

  function noResultsWords(computer) {
    if (computer.version && R.below(computer.version, FIRST_CLIENT)) {
      return `Requires client ${FIRST_CLIENT} or later. The client updates automatically within a few minutes.`;
    }
    return 'The client reports Group Policy results every two hours and after gpupdate. No results yet.';
  }

  function drawTab(computer, read) {
    if (!read) {
      return '<div data-seat-skel></div>';
    }
    if (read.error) {
      return `<p class="hint problem">${esc(read.error)}</p>`;
    }

    const button = has('seats.actions')
      ? `<button type="button" class="small" data-gp-update>${svg('refresh')}Run gpupdate</button>`
      : '';
    const results = read.inventory?.groupPolicy;
    if (!results) {
      return section('Group Policy', none(noResultsWords(computer)), button);
    }

    const denied = [...(results.computer?.denied || []), ...(results.user?.denied || [])];
    return refreshHtml(results, button)
      + errorsHtml(results.errors || [])
      + appliedHtml('computer', results.computer)
      + appliedHtml(results.user?.who, results.user)
      + deniedHtml(denied)
      + localHtml(results.local || {});
  }

  // to the computer and to whoever was signed in
  function countApplied(computer, read) {
    if (!read) {
      return null;
    }
    const results = read.inventory?.groupPolicy;
    return results ? (results.computer?.applied.length || 0) + (results.user?.applied.length || 0) : '–';
  }

  D.addTab({
    key: 'gp',
    label: 'Group Policy',
    can: (computer) => computer.approved && !computer.server,
    count: countApplied,
    draw: drawTab,
    opened: loadNames,
  });

  panel.el.addEventListener('click', ({ target }) => {
    if (!panel.is('seats')) {
      return;
    }
    const gpo = target.closest('[data-gpo-open-pc]');
    if (gpo) {
      policy.openGpo(gpo.dataset.gpoOpenPc);
    } else if (target.closest('[data-gp-update]')) {
      D.run('gpupdate', [D.computerInPanel()]);
    }
  });

  // --- the list ---
  const DASH = muted('-');
  const resultsOf = (computer) => computer.inventory?.gp;
  const computers = () => D.rows().filter((computer) => computer.approved && !computer.server);

  // words is for a number that needs its unit
  function column(key, label, w, options = {}) {
    const { words = String, ...rest } = options;
    return {
      key,
      label,
      w,
      get: (computer) => resultsOf(computer)?.[key] ?? '',
      cell: (computer) => {
        const value = resultsOf(computer)?.[key];
        return value === null || value === undefined ? DASH : esc(words(value));
      },
      ...rest,
    };
  }

  const textColumn = (key, label, w, options) => column(key, label, w, { cell: undefined, ...options });

  function refreshedCell(computer) {
    const results = resultsOf(computer);
    return results ? esc(since(results.refreshed) || 'Unknown') : muted('Not reported yet');
  }

  function errorsCell(computer) {
    const errors = resultsOf(computer)?.errors;
    return errors ? badge(count(errors, 'error'), 'red') : DASH;
  }

  const COLUMNS = [
    {
      key: 'computer',
      label: 'Computer',
      w: 165,
      fixed: true,
      get: (computer) => computer.computer,
      cell: (computer) => nameCell('monitor', computer.computer),
    },
    {
      key: 'refreshed',
      label: 'Last refresh',
      w: 120,
      on: true,
      get: (computer) => toMs(resultsOf(computer)?.refreshed),
      text: (computer) => resultsOf(computer)?.refreshed || '',
      cell: refreshedCell,
    },
    { ...column('computer', 'Computer GPOs', 120, { on: true }), key: 'cgpos' },
    { ...column('user', 'User GPOs', 100, { on: true }), key: 'ugpos' },
    textColumn('who', 'Signed-in user', 140, { on: true }),
    column('errors', 'Errors', 90, { on: true, get: (computer) => resultsOf(computer)?.errors ?? 0, cell: errorsCell }),
    textColumn('minLength', 'Min password length', 110, { on: true }),
    textColumn('firewall', 'Firewall', 120, { on: true }),
    textColumn('rdp', 'Remote Desktop', 130),
    column('took', 'Duration', 80, { words: (seconds) => `${seconds} s` }),
    textColumn('som', 'OU', 240),
  ];

  let grid = null;

  function listGrid() {
    grid ||= R.grid({
      el: $('dv-gplocal'),
      key: 'gp-local',
      sort: { key: 'computer', dir: 1 },
      rowClass: (computer) => (computer.online ? '' : 'off'),
      lead: () => (has('seats.actions') ? R.grid.tickColumn('gplTick') : null),
      cols: COLUMNS,
      row: (computer) => ` data-row="${esc(computer.id)}"`,
      empty: () => (D.failed() ? 'Could not load the list.' : 'No computers yet.'),
      loading: D.reading,
      redraw: () => D.draw(),
    });
    return grid;
  }

  const list = R.tickedList({
    table: $('dv-gplocal'),
    attr: 'gplTick',
    grid: listGrid,
    rows: computers,
    changed: () => D.drawPicked(),
    open: (id) => D.open(id, 'gp'),
  });

  function openActions(button) {
    const ticked = list.rows();
    R.actions.open(button, {
      items: [
        { act: 'gpupdate', label: 'Run gpupdate…', hint: String(ticked.length) },
        { act: 'clear', label: 'Clear selection' },
      ],
      pick: (act) => {
        if (act === 'gpupdate') {
          D.run('gpupdate', list.rows());
        } else {
          list.clear();
        }
      },
    });
  }

  D.lists.gplocal = ['Group Policy', 'policy', 'Group Policy results and errors for each computer.'];
  D.more.gplocal = {
    table: 'dv-gplocal',
    grid: listGrid,
    rows: computers,
    count: () => computers().filter(resultsOf).length || '',
    can: () => has('seats.view'),
    noun: 'computers',
    load: async () => loadNames(),
    empty: () => '',
    acts: {
      can: () => has('seats.actions'),
      count: () => list.rows().length,
      open: openActions,
    },
  };
  D.onDraw('gplocal', list.draw);
})();
