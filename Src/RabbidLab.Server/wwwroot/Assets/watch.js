// Watched programs on Devices, a tab next to Computers (Watching.cs): the list, a program's side panel with each sighting, and the add/edit dialog. Where a sighting goes is set on the Alerts page.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, get, send, say, when, head, section, strip, facts, none, many, below, oops } = R;

  const can = () => has('seats.view');
  const canEdit = () => has('seats.watch');
  // An example for each way to match, shown under the list in the dialog. None may be a text the preset list searches for: the installer carries this file and must not contain one (WatchingTests).
  const EG = { name: 'mimikatz*.exe', inside: 'mimikatz*', publisher: 'AnyDesk Software GmbH', text: 'kerberos::golden', hash: '64 characters, 0 to 9 and A to F', cmd: 'privilege::debug', product: 'AnyDesk*' };
  const ABOUT = {
    name: 'The name of the file on the computer, with * and ?. A copy under another name does not match.',
    inside: 'The original name, internal name or product name in the file\'s properties, with * and ?. A renamed copy still matches.',
    publisher: 'Who signed the file, or the company in its properties, with * and ?.',
    text: 'Text anywhere inside a program file (.exe, .dll, .sys), 6 characters or more. A renamed copy with its properties removed still matches.',
    hash: 'The SHA-256 of one exact file. Any change to the file gives another hash.',
    cmd: 'Text in the command line the program is started with, whatever the file is called.',
    product: 'Its name under Installed apps, with * and ?. Seen when it is installed.',
  };
  const HOW = { started: 'Started', running: 'Already running', installed: 'Installed', arrived: 'File arrived' };
  const SIREN = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M7 18v-5a5 5 0 0 1 10 0v5M4 21h16M12 3v2M4.4 6.4l1.4 1.4M19.6 6.4l-1.4 1.4"/></svg>';

  let got = null; // /api/devices/watch
  const list = () => got?.programs || [];
  const by = (k) => got?.by?.[k] || k;
  const programOf = (id) => list().find((p) => p.id === id);
  const load = async () => { got = await get('/api/devices/watch'); };
  const where = (p) => (p.group == null ? 'All computers' : R.groups?.name(p.group) || 'A deleted group');
  const does = (p) => [p.end && 'End the program', p.block && 'Block network'].filter(Boolean).join(', ') || 'Nothing';
  const whenSeen = (p) => [p.start && 'it starts', p.install && 'it is installed', p.arrive && 'its file arrives'].filter(Boolean);
  const either = (xs) => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} or ${xs[xs.length - 1]}`);
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);
  const sent = (p) => (!p.sendTo.length ? '<span class="muted">Nobody</span>' : `<span class="ell wp-sent${p.loud ? ' loud' : ''}">${p.loud ? SIREN : ''}${esc(p.sendTo.join(', '))}</span>`);
  // The approved computers whose client is older than the first one that looks for programs.
  const older = () => D.computers().filter((c) => c.approved && below(c.version, got?.needs || '0'));

  // --- The list -------------------------------------------------------------------------------------------------
  const picked = new Set(); // the ticked programs, by id
  const lead = { w: 18, head: '<label class="tk"><input type="checkbox" data-wp-tick-all aria-label="Select all"></label>',
    cell: (p) => `<label class="tk"><input type="checkbox" data-wp-tick="${esc(p.id)}" aria-label="Select ${esc(p.name)}"></label>` };
  let G = null;
  const grid = () => (G ||= R.grid({
    el: $('dv-watch'), key: 'watch', sort: { key: 'name', dir: 1 }, lead: () => lead,
    rowClass: (p) => (p.on ? '' : 'off'),
    cols: [
      { key: 'name', label: 'Program', w: 190, fixed: true, get: (p) => p.name, cell: (p) => `<div class="who"><span class="pic">${svg('shield')}</span><b class="ell">${esc(p.name)}</b></div>` },
      { key: 'state', label: 'State', w: 95, on: true, filter: true, get: (p) => (p.on ? 0 : 1), text: (p) => (p.on ? 'Watching' : 'Off'),
        cell: (p) => (p.on ? '<span class="state online">Watching</span>' : '<span class="state offline">Off</span>') },
      { key: 'by', label: 'Matched by', w: 200, on: true, filter: true, get: (p) => by(p.matches[0].by), text: (p) => p.matches.map((m) => by(m.by)).join(', '),
        cell: (p) => `<span class="ell">${esc(by(p.matches[0].by))}${p.matches.length > 1 ? ` <small class="muted">+${p.matches.length - 1} more</small>` : ''}</span>` },
      { key: 'value', label: 'Value', w: 170, on: true, nofilter: true, get: (p) => p.matches[0].value, text: (p) => p.matches.map((m) => m.value).join(', '), cell: (p) => `<span class="ell">${esc(p.matches[0].value)}</span>` },
      { key: 'group', label: 'Computers', w: 140, on: true, filter: true, get: where, cell: (p) => `<span class="ell">${esc(where(p))}</span>` },
      { key: 'does', label: 'On the computer', w: 140, on: true, filter: true, get: does, cell: (p) => `<span class="ell${p.end || p.block ? '' : ' muted'}">${does(p)}</span>` },
      { key: 'to', label: 'Send to', w: 210, on: true, nofilter: true, get: (p) => p.sendTo.join(', '), cell: sent },
      { key: 'seen', label: 'Seen', w: 70, on: true, nofilter: true, get: (p) => p.seen, cell: (p) => (p.seen ? `<span class="num wp-hot">${p.seen.toLocaleString()}</span>` : '<span class="muted">0</span>') },
      { key: 'last', label: 'Last seen', w: 150, on: true, nofilter: true, get: (p) => ms(p.last), text: (p) => p.last || '', cell: (p) => (p.last ? `<span class="ell">${esc(when(p.last))}</span>` : '<span class="muted">Never</span>') },
      { key: 'lastOn', label: 'Last seen on', w: 140, get: (p) => p.lastOn || '' },
      { key: 'who', label: 'Changed by', w: 130, get: (p) => p.by || '' },
      { key: 'changed', label: 'Modified', w: 150, nofilter: true, get: (p) => ms(p.changed), text: (p) => p.changed || '', cell: (p) => `<span class="muted">${esc(when(p.changed))}</span>` },
    ],
    row: (p) => ` data-row="watch:${esc(p.id)}"`,
    empty: () => D.more.watch.empty(), loading: () => !got && !D.failed(),
    redraw: () => D.draw(),
  }));
  const fld = (key, label, type, value) => ({ key, label, type, get: value });
  const FIELDS = [['Program', [fld('name', 'Name', 'text', (p) => p.name), fld('state', 'State', 'choice', (p) => (p.on ? 'Watching' : 'Off')), fld('group', 'Computers', 'choice', where),
    fld('does', 'On the computer', 'choice', does), fld('seen', 'Seen (times)', 'number', (p) => p.seen), fld('last', 'Last seen', 'days', (p) => p.last)]]];
  const pickedRows = () => list().filter((p) => picked.has(p.id));

  D.lists.watch = ['Watched programs', 'shield', 'Programs every client looks for as they start, are installed or arrive.'];
  D.more.watch = {
    // A tab beside Computers, as Local admins is.
    under: 'computers',
    tabs: (make) => make('#seats/watch', D.at() === 'watch', 'shield', 'Watched programs', got ? list().length : ''),
    table: 'dv-watch', grid, rows: list, count: () => (got ? list().length : ''), can, noun: 'programs', fields: () => FIELDS, load,
    empty: () => (!got ? 'Could not load the list.' : list().length ? 'No matching programs.' : `No watched programs. ${canEdit() ? 'Click New program to add one.' : ''}`),
    acts: { can: canEdit, count: () => pickedRows().length, open: (button) => openActs(button) },
  };
  D.hooks.addWatch = () => openEdit(null); // New program, from New in the banner's bar (devices.js)

  const drawTicks = () => {
    R.grid.ticks($('dv-watch'), 'wpTick', picked);
    D.drawPicked?.();
  };
  $('dv-watch').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('dv-watch'), 'wpTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-row]');
    if (!row) return;
    const key = row.dataset.row;
    if (panel.shows('devices', key)) panel.close();
    else if (programOf(key.slice(6))) openProgram(programOf(key.slice(6)));
  });

  // Start or stop watching for some, one request each; the list is read again once.
  const setOn = async (rows, on) => {
    let failed = '';
    for (const p of rows) {
      try {
        await send(`/api/devices/watch/${encodeURIComponent(p.id)}/on`, { on });
      } catch (e) {
        failed ||= e.message;
      }
    }
    await load().catch(() => {});
    D.draw();
    if (shown && programOf(shown.id) && panel.shows('devices', `watch:${shown.id}`)) openProgram(programOf(shown.id));
    const one = rows.length === 1;
    if (failed) toast(one ? `Could not change ${rows[0].name}.` : 'Could not change some programs.', failed, { tone: 'warn' });
    else toast(on ? (one ? `${rows[0].name} is watched.` : `${rows.length} programs are watched.`) : (one ? `${rows[0].name} is no longer watched.` : `${rows.length} programs are no longer watched.`),
      'Each computer follows at its next check-in, within 5 minutes.');
  };
  const remove = (rows) => {
    if (!rows.length) return;
    const one = rows.length === 1;
    sure(one ? `Delete ${rows[0].name}?` : `Delete ${rows.length} programs?`, `${one ? 'Clients stop looking for it' : `${rows.map((p) => p.name).join(', ')}. Clients stop looking for them`} at their next check-in. What was seen stays in each computer's activity and on the Alerts page.`, 'Delete', async () => {
      let failed = '';
      for (const p of rows) {
        try {
          await D.confirmed(() => send(`/api/devices/watch/${encodeURIComponent(p.id)}/delete`));
          picked.delete(p.id);
        } catch (e) {
          if (e.cancelled) break;
          failed ||= e.message;
        }
      }
      if (panel.is('devices') && String(panel.key).startsWith('watch:')) panel.close();
      await load().catch(() => {});
      D.draw();
      if (failed) toast(one ? `Could not delete ${rows[0].name}.` : 'Could not delete some programs.', failed, { tone: 'warn' });
      else toast(one ? 'Program deleted.' : `${rows.length} programs deleted.`, one ? rows[0].name : '');
    });
  };
  // What Actions does with the ticked programs (actions.js).
  const openActs = (button) => {
    const rows = pickedRows();
    const [off, on] = [rows.filter((p) => !p.on), rows.filter((p) => p.on)];
    R.actions.open(button, {
      items: [...(off.length ? [{ act: 'on', label: 'Start watching', hint: String(off.length) }] : []), ...(on.length ? [{ act: 'off', label: 'Stop watching', hint: String(on.length) }] : []),
        { act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, '-', { act: 'delete', label: 'Delete…', hint: String(rows.length), danger: true }],
      pick: (act) => {
        const now = pickedRows();
        if (act === 'clear') {
          picked.clear();
          drawTicks();
        } else if (act === 'export') grid().csv(grid().sorted(now), 'watched-programs-ticked');
        else if (act === 'on') setOn(now.filter((p) => !p.on), true);
        else if (act === 'off') setOn(now.filter((p) => p.on), false);
        else if (act === 'delete') remove(now);
      },
    });
  };

  // --- A program in the side panel: what it matches, what is done, and every time it was seen -------------------
  let shown = null; // the program that's open
  const done = (s) => [s.ended ? 'Ended' : s.endProblem ? 'Could not be ended' : s.blocked ? '' : 'Reported', s.blocked && 'Network blocked'].filter(Boolean).join(', ');
  const hit = (s) => `<div class="wp-hit" data-wp-pc="${esc(s.client)}"><b class="ell">${esc(s.computer)}</b><span class="ell">${esc(s.user || '')}</span><span class="ell">${esc(when(s.last))}</span>`
    + `<span class="ell">${HOW[s.how] || esc(s.how)}${s.times > 1 ? `, ${s.times} times` : ''}</span><span class="ell${s.ended ? '' : s.endProblem ? ' wp-hot' : ''}">${done(s)}</span>`
    + `<small class="ell">${esc([s.path, s.source && `from ${s.source}`, s.by && `matched by ${by(s.by).toLowerCase()} ${s.value}`, s.endProblem].filter(Boolean).join(' · '))}</small></div>`;
  const openProgram = (p) => {
    shown = p;
    const seen = (got?.seen || []).filter((s) => s.program === p.id);
    const old = older();
    const words = whenSeen(p);
    const cant = canEdit() ? '' : 'Your role cannot change watched programs.';
    panel.body.innerHTML = head('shield', p.name, `Watched program · ${where(p)}${p.on ? '' : ' · Off'}`)
      + `<div class="dw-bar">${R.editButton('data-wp-edit', cant)}${got.canAlerts ? '<button type="button" class="small" data-wp-alert>' + svg('bell') + 'Its alert</button>' : ''}`
      + `${canEdit() ? `<button type="button" class="small dw-acts" data-wp-acts aria-haspopup="menu">${svg('menu')}Actions${svg('chevron-down', 'chev')}</button>` : ''}</div>`
      + strip([['Matched', p.matches.length === 1 ? esc(by(p.matches[0].by)) : `${p.matches.length} ways`], ['Computers', esc(where(p))], ['On the computer', does(p)], ['Send to', esc(p.sendTo.join(', ') || 'Nobody')],
        ['Seen', p.seen === 1 ? '1 time' : `${p.seen.toLocaleString()} times`]])
      + section('What it matches', `<p class="dw-how">A program or file matches when any one of these does.</p>${facts(p.matches.map((m) => [by(m.by), `<span class="wp-val">${esc(m.value)}</span>`]))}`)
      + section('When it is seen', `<p class="dw-how">When ${esc(either(words))} on a computer. ${p.end ? 'The client ends it as it starts, then reports it.' : p.block ? 'The client reports it.' : 'The client reports it and does nothing else.'}`
        + `${p.block ? ` When it starts or is running, the client blocks the computer's network at once; it is unblocked under Devices, Blocked. A domain controller and the ${esc(R.app())} server are never blocked this way.` : ''}</p>`
        + (old.length ? `<p class="dw-how">${many(old.length)} ${old.length === 1 ? 'has' : 'have'} a client older than ${esc(got.needs)} and ${old.length === 1 ? 'does' : 'do'} not look for programs until the client updates.</p>` : ''))
      + section(`Seen <small>${seen.length}</small>`, seen.length ? `<div class="wp-hits"><div><span>Computer</span><span>Signed in</span><span>When</span><span>What</span><span>What was done</span></div>${seen.map(hit).join('')}</div>` : none('Not seen on any computer.'))
      + section('Modified', facts([['When', esc(when(p.changed))], p.by ? ['By', esc(p.by)] : null]));
    panel.open('devices', `watch:${p.id}`);
    D.mark?.();
  };
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('devices') || !String(panel.key).startsWith('watch:') || !shown) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (on('data-wp-edit')) openEdit(shown);
    else if (on('data-wp-alert')) openAlert(shown.alert);
    else if (on('data-wp-pc')) D.open(on('data-wp-pc').dataset.wpPc, 'activity');
    else if (on('data-wp-acts')) R.actions.open(on('data-wp-acts'), {
      items: [{ act: 'on', label: shown.on ? 'Stop watching' : 'Start watching' }, '-', { act: 'delete', label: 'Delete…', danger: true }],
      pick: (act) => (act === 'on' ? setOn([shown], !shown.on) : remove([shown])),
    });
  });
  // The alert a program's sightings go through, opened in its own window; with none, the Alerts page.
  const openAlert = (id) => {
    if (id && R.alerts?.edit) R.alerts.edit(id);
    else location.hash = '#alerts';
  };

  // --- New program, or change one: what to look for, where, when, and what the client does ----------------------
  let editing = null; // its id, or null for a new one
  let ways = []; // [{ by, value }] as the window has them
  const drawWays = (focus = -1) => {
    $('wp-ways').innerHTML = ways.map((w, i) => `<div class="wp-way"><select data-wp-by="${i}" aria-label="Match by">${Object.keys(EG).map((k) => `<option value="${k}"${k === w.by ? ' selected' : ''}>${esc(by(k))}</option>`).join('')}</select>`
      + `<input data-wp-val="${i}" value="${esc(w.value)}" maxlength="200" autocomplete="off" spellcheck="false" placeholder="${esc(EG[w.by])}" aria-label="Value">`
      + `<button type="button" class="icon" data-wp-x="${i}" data-tip="Remove" aria-label="Remove this match"${ways.length === 1 ? ' disabled' : ''}>${svg('x')}</button></div>`).join('');
    $('wp-add-way').hidden = ways.length >= 12;
    about(Math.max(0, focus));
    if (focus >= 0) $('wp-ways').querySelector(`[data-wp-val="${focus}"]`)?.focus();
  };
  // Under the list: what the way being worked on catches.
  const about = (i) => { $('wp-about').textContent = ABOUT[ways[i]?.by] || ''; };
  const openEdit = async (p) => {
    if (!got) {
      try {
        await load();
      } catch (e) {
        oops(e);
        return;
      }
    }
    editing = p?.id || null;
    ways = p ? p.matches.map((m) => ({ by: m.by, value: m.value })) : [{ by: 'inside', value: '' }];
    $('wp-title').textContent = p ? `Edit ${p.name}` : 'New program';
    $('wp-name').value = p?.name || '';
    // Every computer, or the ones in one group and the groups inside it.
    $('wp-group').innerHTML = `<option value="">All computers</option>${(R.groups?.list() || []).map((g) => `<option value="${esc(g.id)}">${g.parent ? '\u00a0\u00a0\u00a0' : ''}${esc(g.name)}</option>`).join('')}`;
    $('wp-group').value = p?.group || '';
    for (const [id, value] of [['wp-start', p ? p.start : true], ['wp-install', p ? p.install : true], ['wp-arrive', p ? p.arrive : true], ['wp-end', p ? p.end : false], ['wp-block', p ? p.block : false]]) $(id).checked = value;
    const to = (p ? p.sendTo : got.sendTo) || [];
    $('wp-alert-note').textContent = p ? `Its alert is sent to ${to.join(', ') || 'nobody'}. To change that, open its alert from its panel.`
      : `Its alert goes where the alert for watched programs is sent: ${to.join(', ') || 'nobody yet'}. To send this one somewhere else, give it an alert of its own on the Alerts page.`;
    $('wp-save').textContent = p ? 'Save' : 'Add';
    say('wp-problem', '');
    drawWays();
    $('wp-dialog').showModal();
    $('wp-name').focus();
  };
  $('wp-ways').addEventListener('input', (e) => {
    const box = e.target.closest('[data-wp-val]');
    if (box) ways[Number(box.dataset.wpVal)].value = box.value;
    say('wp-problem', '');
  });
  $('wp-name').addEventListener('input', () => say('wp-problem', ''));
  $('wp-ways').addEventListener('change', (e) => {
    const sel = e.target.closest('[data-wp-by]');
    if (!sel) return;
    const i = Number(sel.dataset.wpBy);
    ways[i].by = sel.value;
    drawWays(i);
  });
  $('wp-ways').addEventListener('focusin', (e) => {
    const el = e.target.closest('[data-wp-val], [data-wp-by]');
    if (el) about(Number(el.dataset.wpVal ?? el.dataset.wpBy));
  });
  $('wp-ways').addEventListener('click', (e) => {
    const x = e.target.closest('[data-wp-x]');
    if (!x || ways.length === 1) return;
    ways.splice(Number(x.dataset.wpX), 1);
    drawWays();
  });
  $('wp-add-way').addEventListener('click', () => {
    // The next way nobody has used yet here, so two lines are never the same to start with.
    const next = Object.keys(EG).find((k) => !ways.some((w) => w.by === k)) || 'name';
    ways.push({ by: next, value: '' });
    drawWays(ways.length - 1);
  });
  $('wp-cancel').addEventListener('click', () => $('wp-dialog').close());
  $('wp-save').addEventListener('click', async () => {
    const form = { id: editing, name: $('wp-name').value.trim(), matches: ways.map((w) => ({ by: w.by, value: w.value.trim() })), group: $('wp-group').value || null,
      start: $('wp-start').checked, install: $('wp-install').checked, arrive: $('wp-arrive').checked, end: $('wp-end').checked, block: $('wp-block').checked };
    R.doing($('wp-save'), 'Saving');
    try {
      const made = await D.confirmed(() => send('/api/devices/watch', form));
      $('wp-dialog').close();
      await load();
      D.draw();
      const p = programOf(made.id);
      toast(editing ? 'Program saved.' : `${form.name} is watched.`, `${form.group ? `Every computer in ${R.groups?.name(form.group) || 'that group'}` : 'Every computer'} looks for it from its next check-in, within 5 minutes.`);
      if (p && panel.is('devices') && String(panel.key).startsWith('watch:')) openProgram(p);
    } catch (e) {
      if (!e.cancelled) say('wp-problem', e.message);
    }
    R.doing($('wp-save'));
  });

  // The tab's count shows before the tab is opened: the list is read once when Devices first shows.
  let asked = false;
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] !== 'seats' || asked || !can()) return;
    asked = true;
    if (!got) load().then(() => D.draw()).catch(() => { asked = false; });
  });
  const H = D.hooks;
  const drawn0 = H.drawn;
  H.drawn = () => {
    drawn0?.();
    if (D.at() !== 'watch') return;
    drawTicks();
    // The open program follows the list as it is read again: a sighting shows in its panel as it comes.
    if (shown && panel.shows('devices', `watch:${shown.id}`) && programOf(shown.id) && JSON.stringify(programOf(shown.id)) !== JSON.stringify(shown)) openProgram(programOf(shown.id));
  };
})();
