// Devices, Watched programs: what every client looks for, and each time one was seen. Where the alert goes is set under Alerts
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, get, send, when, toMs, oops } = R;
  const { head, section, strip, facts, none, many, below, nameCell, ell, muted } = R;

  const HOW_SEEN = {
    started: 'Started',
    running: 'Already running',
    installed: 'Installed',
    arrived: 'File arrived',
  };
  const SIREN = `
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"
      stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <path d="M7 18v-5a5 5 0 0 1 10 0v5M4 21h16M12 3v2M4.4 6.4l1.4 1.4M19.6 6.4l-1.4 1.4"/>
    </svg>`;

  let data = null;
  const programs = () => data?.programs || [];
  const find = (id) => programs().find((program) => program.id === id);
  const matchName = (way) => data?.by[way] || way;
  const canEdit = () => has('seats.watch');
  const encoded = (program) => encodeURIComponent(program.id);

  async function load() {
    data = await get('/api/devices/watch');
  }

  // --- in words ---
  const stateWord = (program) => (program.on ? 'Watching' : 'Off');

  function computersWord(program) {
    if (!program.group) {
      return 'All computers';
    }
    return R.groups.name(program.group) || 'A deleted group';
  }

  function actionWord(program) {
    const actions = [];
    if (program.end) {
      actions.push('Block the program');
    }
    if (program.block) {
      actions.push('Block network');
    }
    return actions.join(', ') || 'Nothing';
  }

  function whenWord(program) {
    const times = [
      program.start && 'it starts',
      program.install && 'it is installed',
      program.arrive && 'its file arrives',
    ].filter(Boolean);
    const last = times.pop();
    return times.length ? `${times.join(', ')} or ${last}` : last;
  }

  // --- the list ---
  function stateCell(program) {
    return `<span class="state ${program.on ? 'online' : 'offline'}">${stateWord(program)}</span>`;
  }

  function matchCell(program) {
    const others = program.matches.length - 1;
    const more = others ? ` <small class="muted">+${others} more</small>` : '';
    return `<span class="ell">${esc(matchName(program.matches[0].by))}${more}</span>`;
  }

  function sentToCell(program) {
    if (!program.sendTo.length) {
      return muted('Nobody');
    }
    const siren = program.loud ? SIREN : '';
    return `<span class="ell wp-sent${program.loud ? ' loud' : ''}">${siren}${esc(program.sendTo.join(', '))}</span>`;
  }

  function seenCell(program) {
    return program.seen ? `<span class="num wp-hot">${program.seen.toLocaleString()}</span>` : muted('0');
  }

  const COLUMNS = [
    { key: 'name', label: 'Program', w: 190, fixed: true, get: (p) => p.name, cell: (p) => nameCell('shield', p.name) },
    { key: 'state', label: 'State', w: 95, on: true, filter: true, get: (p) => (p.on ? 0 : 1), text: stateWord, cell: stateCell },
    {
      key: 'by',
      label: 'Matched by',
      w: 200,
      on: true,
      filter: true,
      get: (p) => matchName(p.matches[0].by),
      text: (p) => p.matches.map((match) => matchName(match.by)).join(', '),
      cell: matchCell,
    },
    {
      key: 'value',
      label: 'Value',
      w: 170,
      on: true,
      nofilter: true,
      get: (p) => p.matches[0].value,
      text: (p) => p.matches.map((match) => match.value).join(', '),
      cell: (p) => ell(p.matches[0].value),
    },
    { key: 'group', label: 'Computers', w: 140, on: true, filter: true, get: computersWord, cell: (p) => ell(computersWord(p)) },
    {
      key: 'does',
      label: 'On the computer',
      w: 140,
      on: true,
      filter: true,
      get: actionWord,
      cell: (p) => ell(actionWord(p), p.end || p.block ? '' : 'muted'),
    },
    { key: 'to', label: 'Send to', w: 210, on: true, nofilter: true, get: (p) => p.sendTo.join(', '), cell: sentToCell },
    { key: 'seen', label: 'Seen', w: 70, on: true, nofilter: true, get: (p) => p.seen, cell: seenCell },
    {
      key: 'last',
      label: 'Last seen',
      w: 150,
      on: true,
      nofilter: true,
      get: (p) => toMs(p.last),
      text: (p) => p.last || '',
      cell: (p) => (p.last ? ell(when(p.last)) : muted('Never')),
    },
    { key: 'lastOn', label: 'Last seen on', w: 140, get: (p) => p.lastOn || '' },
    { key: 'who', label: 'Changed by', w: 130, get: (p) => R.personName(p.by) },
    {
      key: 'changed',
      label: 'Modified',
      w: 150,
      nofilter: true,
      get: (p) => toMs(p.changed),
      text: (p) => p.changed || '',
      cell: (p) => muted(when(p.changed)),
    },
  ];

  const FILTERS = [
    { key: 'name', label: 'Name', type: 'text', get: (p) => p.name },
    { key: 'state', label: 'State', type: 'choice', get: stateWord },
    { key: 'group', label: 'Computers', type: 'choice', get: computersWord },
    { key: 'does', label: 'On the computer', type: 'choice', get: actionWord },
    { key: 'seen', label: 'Seen (times)', type: 'number', get: (p) => p.seen },
    { key: 'last', label: 'Last seen', type: 'days', get: (p) => p.last },
  ];

  let gridMade = null;

  function grid() {
    gridMade ||= R.grid({
      el: $('dv-watch'),
      key: 'watch',
      sort: { key: 'name', dir: 1 },
      lead: () => (canEdit() ? R.grid.tickColumn('wpTick') : null),
      picked: () => list.rows().length,
      clear: () => list.clear(),
      cols: COLUMNS,
      row: (program) => ` data-row="watch:${esc(program.id)}"`,
      rowClass: (program) => (program.on ? '' : 'off'),
      empty: emptyText,
      loading: () => !data && !D.failed(),
      redraw: () => D.draw(),
    });
    return gridMade;
  }

  const list = R.tickedList({
    table: $('dv-watch'),
    attr: 'wpTick',
    grid,
    rows: programs,
    file: 'watched-programs-ticked',
    changed: () => D.drawPicked(),
    menu: openActions,
    open: (row) => {
      if (panel.shows('devices', row)) {
        panel.close();
      } else {
        openProgram(find(row.slice('watch:'.length)));
      }
    },
  });

  function emptyText() {
    if (!data) {
      return 'Could not load the list.';
    }
    if (programs().length) {
      return 'No matching programs.';
    }
    return `No watched programs.${canEdit() ? ' Click New program to add one.' : ''}`;
  }

  const countText = () => (data ? programs().length : '');

  D.lists.watch = ['Watched programs', 'shield', 'Programs every client looks for as they start, are installed or arrive.'];
  D.more.watch = {
    under: 'computers', // it's a tab there, next to Local admins
    tabs: (tab) => tab('#seats/watch', D.at() === 'watch', 'shield', 'Watched programs', countText()),
    table: 'dv-watch',
    grid,
    rows: programs,
    count: countText,
    can: () => has('seats.view'),
    noun: 'programs',
    fields: () => [['Program', FILTERS]],
    load,
    empty: emptyText,
    acts: {
      can: canEdit,
      count: () => list.rows().length,
      open: list.openMenu,
    },
  };

  // --- changing them ---
  function openActions(place, ticked) {
    const watched = ticked.filter((program) => program.on);
    const off = ticked.filter((program) => !program.on);

    const first = [];
    if (off.length) {
      first.push({ act: 'on', label: 'Start watching', hint: String(off.length) });
    }
    if (watched.length) {
      first.push({ act: 'off', label: 'Stop watching', hint: String(watched.length) });
    }

    list.openActions(place, ticked, {
      first,
      last: [{ act: 'delete', label: 'Delete…', hint: String(ticked.length), danger: true }],
      pick: (act) => {
        if (act === 'on') {
          setWatching(off, true);
        } else if (act === 'off') {
          setWatching(watched, false);
        } else {
          deletePrograms(ticked);
        }
      },
    });
  }

  async function reload() {
    await load().catch(oops);
    D.draw();
  }

  async function setWatching(rows, on) {
    const { problem } = await R.sendEach(rows, (program) => send(`/api/devices/watch/${encoded(program)}/on`, { on }));
    await reload();

    const isOne = rows.length === 1;
    if (problem) {
      toast(isOne ? `Could not change ${rows[0].name}.` : 'Could not change some programs.', problem, { tone: 'warn' });
      return;
    }

    const who = isOne ? `${rows[0].name} is` : `${rows.length} programs are`;
    toast(`${who} ${on ? '' : 'no longer '}watched.`, 'Each computer follows at its next check-in, within 5 minutes.');
  }

  function deletePrograms(rows) {
    const what = rows.length === 1
      ? 'Clients stop looking for it'
      : `${rows.map((program) => program.name).join(', ')}. Clients stop looking for them`;

    R.deleteRows({
      rows,
      noun: 'program',
      lead: `${what} at their next check-in. What was seen stays in each computer's activity and on the Alerts page.`,
      sendOne: async (program) => {
        await send(`/api/devices/watch/${encoded(program)}/delete`);
        list.picked.delete(program.id);
      },
      after: async () => {
        if (shown && isShown()) {
          panel.close();
        }
        await reload();
      },
    });
  }

  // --- the panel ---
  let shown = null;
  const isShown = () => panel.shows('devices', `watch:${shown.id}`);

  function resultWord(sighting) {
    const results = [];
    if (sighting.ended) {
      results.push('Ended');
    } else if (sighting.gone) {
      results.push('No longer running');
    } else if (sighting.endProblem) {
      results.push('Could not be ended');
    } else if (!sighting.blocked && !sighting.fileBlocked) {
      results.push('Reported');
    }
    if (sighting.fileBlocked) {
      results.push('File blocked');
    }
    if (sighting.blocked) {
      results.push('Network blocked');
    }
    return results.join(', ');
  }

  function sightingHtml(sighting) {
    const how = HOW_SEEN[sighting.how] || sighting.how;
    const times = sighting.times > 1 ? `, ${sighting.times} times` : '';
    const isBad = !sighting.ended && sighting.endProblem;
    const details = [
      sighting.path,
      sighting.source && `from ${sighting.source}`,
      sighting.by && `matched by ${matchName(sighting.by).toLowerCase()} ${sighting.value}`,
      sighting.endProblem,
    ].filter(Boolean);

    return `
      <div class="wp-hit" data-wp-pc="${esc(sighting.client)}">
        <b class="ell">${esc(sighting.computer)}</b>
        ${ell(sighting.user || '')}
        ${ell(when(sighting.last))}
        ${ell(how + times)}
        ${ell(resultWord(sighting), isBad ? 'wp-hot' : '')}
        <small class="ell">${esc(details.join(' · '))}</small>
      </div>`;
  }

  function sightingsHtml(sightings) {
    if (!sightings.length) {
      return none('Not seen on any computer.');
    }
    return `
      <div class="wp-hits">
        <div><span>Computer</span><span>Signed in</span><span>When</span><span>What</span><span>What was done</span></div>
        ${sightings.map(sightingHtml).join('')}
      </div>`;
  }

  function oldClientsHtml() {
    const old = D.computers().filter((computer) => computer.approved && below(computer.version, data.needs)).length;
    if (!old) {
      return '';
    }

    const [have, look] = old === 1 ? ['has', 'does'] : ['have', 'do'];
    const text = `${many(old)} ${have} a client older than ${data.needs} and ${look} not look for programs until the client updates.`;
    return `<p class="dw-how">${esc(text)}</p>`;
  }

  function actionHtml(program) {
    let what = 'The client reports it and does nothing else.';
    if (program.end) {
      what = 'The client ends it, blocks its file so it cannot be started, and reports it. '
        + 'When only a command line matches, the client ends the program and blocks no file.';
    } else if (program.block) {
      what = 'The client reports it.';
    }

    if (program.block) {
      what += ' When it starts or is running, the client blocks the computer\'s network at once; it is unblocked under Devices, Blocked. '
        + `A domain controller and the ${R.app()} server are never blocked this way.`;
    }

    return `<p class="dw-how">${esc(`Looked for when ${whenWord(program)}. ${what}`)}</p>${oldClientsHtml()}`;
  }

  function matchesHtml(program) {
    const rules = program.matches.map((match) => [matchName(match.by), `<span class="wp-val">${esc(match.value)}</span>`]);
    return `<p class="dw-how">A program or file matches when any one of these does.</p>${facts(rules)}`;
  }

  // --- false alarms ---
  function allowedHtml(allowed) {
    const remove = `<button type="button" class="small" data-wp-disallow="${esc(allowed.id)}">Remove</button>`;
    return `
      <div class="mrow">
        <div class="two">
          <b class="ell">${esc(allowed.command || allowed.path)}</b>
          <small>${esc(`On ${allowed.computer || 'all computers'}, by ${R.personName(allowed.by)}, ${when(allowed.at)}`)}</small>
        </div>
        ${canEdit() ? remove : ''}
      </div>`;
  }

  function allowedSection({ allowed }) {
    if (!allowed.length) {
      return '';
    }
    return section(`Allowed <small>${allowed.length}</small>`, `
      <p class="dw-how">The client leaves these alone, and no alert is sent.</p>
      <div class="dw-list">${allowed.map(allowedHtml).join('')}</div>`);
  }

  async function disallow(id, button) {
    R.doing(button, 'Removing');
    try {
      await send(`/api/devices/watch/allowed/${encodeURIComponent(id)}/delete`);
      await reload();
      toast('No longer allowed.', 'Each computer follows at its next check-in, within 5 minutes.');
    } catch (error) {
      R.doing(button);
      if (!error.cancelled) {
        toast('Could not remove it.', error.message, { tone: 'warn' });
      }
    }
  }

  function buttonsHtml() {
    const problem = canEdit() ? '' : 'Your role cannot change watched programs.';
    const alert = `<button type="button" class="small" data-wp-alert>${svg('bell')}Its alert</button>`;
    const actions = `
      <button type="button" class="small dw-acts" data-wp-acts aria-haspopup="menu">
        ${svg('menu')}Actions${svg('chevron-down', 'chev')}
      </button>`;

    return `
      <div class="dw-bar">
        ${R.editButton('data-wp-edit', problem)}
        ${data.canAlerts ? alert : ''}
        ${canEdit() ? actions : ''}
      </div>`;
  }

  function openProgram(program) {
    shown = program;
    const { matches, seen } = program;
    const sightings = data.seen.filter((sighting) => sighting.program === program.id);

    panel.body.innerHTML = head('shield', program.name, `Watched program · ${computersWord(program)}${program.on ? '' : ' · Off'}`)
      + buttonsHtml()
      + strip([
        ['Matched', matches.length === 1 ? esc(matchName(matches[0].by)) : `${matches.length} ways`],
        ['Computers', esc(computersWord(program))],
        ['On the computer', actionWord(program)],
        ['Send to', esc(program.sendTo.join(', ') || 'Nobody')],
        ['Seen', seen === 1 ? '1 time' : `${seen.toLocaleString()} times`],
      ])
      + section('Match rules', matchesHtml(program))
      + section('Action', actionHtml(program))
      + allowedSection(program)
      + section(`Seen <small>${sightings.length}</small>`, sightingsHtml(sightings))
      + R.modified(program.changed, program.by);
    panel.open('devices', `watch:${program.id}`);
    D.mark();
  }

  function openPanelMenu(button) {
    R.actions.open(button, {
      items: [
        { act: 'switch', label: shown.on ? 'Stop watching' : 'Start watching' },
        '-',
        { act: 'delete', label: 'Delete…', danger: true },
      ],
      pick: (act) => {
        if (act === 'switch') {
          setWatching([shown], !shown.on);
        } else {
          deletePrograms([shown]);
        }
      },
    });
  }

  panel.el.addEventListener('click', (event) => {
    if (!shown || !isShown()) {
      return;
    }

    const button = event.target.closest('[data-wp-edit], [data-wp-alert], [data-wp-acts], [data-wp-pc], [data-wp-disallow]');
    if (!button) {
      return;
    }

    if ('wpEdit' in button.dataset) {
      D.watch.edit(shown);
    } else if ('wpDisallow' in button.dataset) {
      disallow(button.dataset.wpDisallow, button);
    } else if ('wpActs' in button.dataset) {
      openPanelMenu(button);
    } else if ('wpPc' in button.dataset) {
      D.open(button.dataset.wpPc, 'activity');
    } else if (shown.alert) {
      R.alerts.edit(shown.alert);
    } else {
      location.hash = '#alerts';
    }
  });

  // --- keeping it up to date ---
  // the tab shows its count before anyone opens it
  let isRead = false;
  document.addEventListener('rabbidlab:show', async (event) => {
    if (event.detail[0] !== 'seats' || isRead || !has('seats.view')) {
      return;
    }

    isRead = true;
    try {
      await load();
      D.draw();
    } catch {
      isRead = false;
    }
  });

  D.onDraw('watch', () => {
    list.draw();
    const now = shown && isShown() && find(shown.id);
    if (now && JSON.stringify(now) !== JSON.stringify(shown)) {
      openProgram(now);
    }
  });

  D.watch = {
    load,
    matchName,
    data: () => data,
    reopen(id) {
      if (shown && isShown()) {
        openProgram(find(id));
      }
    },
  };
})();
