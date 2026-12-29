// Devices, Device policies (DevicePolicies.cs): the list, a policy in the side panel where each part is changed at once, the policy each group uses, and the New policy and Rename windows.
// A policy is what reaches the computers of the groups that use it: the workflows that run, watched programs, the alert for a computer that stops checking in, Ask IT for help with its pictures, and the uninstall lock.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, get, send, toast, sure, has, many, listed, head, section, say, doing, qa, strip, none, when, panel } = R;

  // Each part that is one choice: its name in the panel, its choices as [value, the words in the list, the words in the box and the table], and its name where there is less room (a column, a list of facts).
  const lockWords = (days) => (days ? `Released after ${days} days offline` : 'Never released');
  const PARTS = {
    watch: ['What the client does', () => [['end', 'Look for them, and end the ones set to end', 'Ended and reported'], ['report', 'Look for them, and only report', 'Reported only'], ['off', 'Do not look for them', 'Not looked for']], 'Watched programs'],
    offline: ['Alert when a computer stops checking in', () => [[0, 'No alert'], [5, 'After 5 minutes'], [15, 'After 15 minutes'], [30, 'After 30 minutes'], [60, 'After 1 hour']], 'Stops checking in'],
    help: ['Ask IT for help', () => [[true, 'Shown in the client'], [false, 'Not shown']], 'Ask IT for help'],
    pictures: ['Pictures of the screens, with a request', () => [['all', 'Every screen'], ['ask', 'Only if they tick it'], ['never', 'Never']], 'Pictures of the screens'],
    // The lock is released after 30 days or never; a policy set to another number of days keeps it until it is changed.
    unlock: ['Uninstall lock', (p) => [[30, lockWords(30)], [0, lockWords(0)], ...(p.unlock && p.unlock !== 30 ? [[p.unlock, lockWords(p.unlock)]] : [])], 'Uninstall lock'],
  };
  const choice = (k, p) => PARTS[k][1](p).find(([v]) => v === p[k]);
  const brief = (k, p) => { const c = choice(k, p); return c ? c[2] || c[1] : ''; };

  let data = null; // /api/devices/policies: { levels, canMake, alert: { on, to }, policies, groups, workflows }
  const all = () => data?.policies || [];
  const seen = () => all().filter((p) => p.mine > 0); // the rest are names only, for whoever sets a role's level
  const find = (id) => all().find((p) => p.id === id);
  const name = (id) => find(id)?.name || '';
  const level = (n) => data?.levels?.[n] || '';
  const groups = () => data?.groups || [];
  const group = (id) => groups().find((g) => g.id === id);
  const flows = () => data?.workflows || [];
  const load = async () => { data = await get('/api/devices/policies'); };
  const again = async () => {
    await load().catch(() => {});
    D.draw();
    if (panel.is('devices') && String(panel.key).startsWith('policy:')) {
      const p = find(String(panel.key).slice(7));
      if (p?.mine) openPolicy(p, true);
      else panel.close();
    }
    D.panelAgain(); // a computer's panel names its policy
    document.dispatchEvent(new CustomEvent('rabbidlab:policies')); // Roles and people names the policies too
  };
  // of(group): the policy a group's computers get, in words; '' until the policies are read.
  const of = (id) => { const g = group(id); return !g ? '' : g.gets ? name(g.gets) || 'A policy you cannot see' : 'By what each computer is'; };
  R.policies = { list: all, find, name, level, load, again, canMake: () => !!data?.canMake, of };

  const used = (p) => listed(p.groups.map((id) => group(id)?.name).filter(Boolean)) || 'No group';
  const runs = (p) => flows().filter((w) => !p.off.includes(w.id));
  const ran = (p) => (!flows().length ? 'None yet' : runs(p).length === flows().length ? `All ${flows().length}` : runs(p).length ? `${runs(p).length} of ${flows().length}` : 'None');
  // What a change means for its computers: their clients take it at the next check-in, or for what this server does itself (workflows, the alert), it counts from now.
  const gets = (p, here = false) => (!p.computers ? 'No computer uses it yet.' : here ? `It counts for ${many(p.computers)} from now.` : `${many(p.computers)} ${p.computers === 1 ? 'gets' : 'get'} it at the next check-in, within 5 minutes.`);
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);

  // --- The list -------------------------------------------------------------------------------------------------
  const picked = new Set(); // the ticked policies, by id
  const lead = { w: 18, head: '<label class="tk"><input type="checkbox" data-pol-tick-all aria-label="Select all"></label>',
    cell: (p) => `<label class="tk"><input type="checkbox" data-pol-tick="${esc(p.id)}" aria-label="Select ${esc(p.name)}"></label>` };
  const part = (k, w, on = false) => ({ key: k, label: PARTS[k][2], w, on, filter: on, get: (p) => brief(k, p), cell: (p) => `<span class="ell">${esc(brief(k, p))}</span>` });
  let G = null;
  const grid = () => (G ||= R.grid({
    el: $('dv-policies'), key: 'policies', sort: { key: 'name', dir: 1 }, lead: () => lead,
    cols: [
      { key: 'name', label: 'Policy', w: 210, fixed: true, get: (p) => p.name, cell: (p) => `<div class="who"><span class="pic">${svg('policy')}</span><b class="ell">${esc(p.name)}</b></div>` },
      { key: 'used', label: 'Used by', w: 230, on: true, get: used, cell: (p) => `<span class="ell${p.groups.length ? '' : ' muted'}">${esc(used(p))}</span>` },
      { key: 'computers', label: 'Computers', w: 110, on: true, nofilter: true, get: (p) => p.computers },
      { key: 'flows', label: 'Workflows', w: 120, on: true, nofilter: true, get: (p) => runs(p).length, text: ran, cell: (p) => `<span class="ell">${esc(ran(p))}</span>` },
      part('watch', 170, true), part('offline', 160), part('help', 160), part('pictures', 170), part('unlock', 220),
      { key: 'who', label: 'Changed by', w: 130, get: (p) => p.by || '' },
      { key: 'changed', label: 'Modified', w: 150, nofilter: true, get: (p) => ms(p.changed), text: (p) => p.changed || '', cell: (p) => `<span class="muted">${esc(p.changed ? when(p.changed) : '')}</span>` },
    ],
    row: (p) => ` data-row="policy:${esc(p.id)}"`,
    empty: () => D.more.policies.empty(), loading: () => !data && !D.failed(),
    redraw: () => D.draw(),
  }));
  const pickedRows = () => seen().filter((p) => picked.has(p.id));
  const canDelete = (p) => p.mine >= 3 && !p.groups.length;

  D.lists.policies = ['Device policies', 'policy', 'What reaches the computers of each group: the workflows that run, watched programs, alerts, and what the client shows.'];
  D.more.policies = {
    table: 'dv-policies', grid, rows: seen, count: () => (data ? seen().length : ''), can: () => has('seats.view'), noun: 'policies', load,
    empty: () => (!data ? 'Could not load the list.' : seen().length ? 'No matching policies.' : 'Your roles have no level for any device policy. A level is set on the role, in Roles and people.'),
    acts: { can: () => true, count: () => pickedRows().length, open: (button) => openActs(button) },
  };
  // New policy, from New at the top of the page (devices.js): a copy of the policy that is open, when one is.
  D.hooks.addPolicy = () => openWindow(null, panel.is('devices') && String(panel.key).startsWith('policy:') ? String(panel.key).slice(7) : '');

  const drawTicks = () => {
    R.grid.ticks($('dv-policies'), 'polTick', picked);
    D.drawPicked?.();
  };
  $('dv-policies').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('dv-policies'), 'polTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-row]');
    const p = row && find(row.dataset.row.slice(7));
    if (!p) return;
    if (panel.shows('devices', row.dataset.row)) panel.close();
    else openPolicy(p);
  });
  const remove = (rows) => {
    const can = rows.filter(canDelete);
    if (!can.length) {
      toast(rows.length === 1 ? `${rows[0].name} cannot be deleted.` : 'These policies cannot be deleted.',
        rows.some((p) => p.groups.length) ? 'A policy a group uses stays. Give the group another policy first.' : 'Deleting a policy takes View, edit and delete for it.', { tone: 'warn' });
      return;
    }
    const one = can.length === 1;
    sure(one ? `Delete the policy ${can[0].name}?` : `Delete ${can.length} policies?`, `${one ? 'No group uses it' : `${listed(can.map((p) => p.name))}. No group uses them`}, so nothing changes on any computer.`
      + `${can.length < rows.length ? ` ${rows.length - can.length} that a group uses or that your roles cannot delete ${rows.length - can.length === 1 ? 'is' : 'are'} left out.` : ''}`, 'Delete', async () => {
      let failed = '';
      for (const p of can) {
        try {
          await send(`/api/devices/policies/${encodeURIComponent(p.id)}/delete`);
          picked.delete(p.id);
        } catch (e) {
          failed ||= e.message;
        }
      }
      await again();
      if (failed) toast(one ? `Could not delete ${can[0].name}.` : 'Could not delete some policies.', failed, { tone: 'warn' });
      else toast(one ? `${can[0].name} was deleted.` : `${can.length} policies were deleted.`);
    });
  };
  const openActs = (button) => {
    const rows = pickedRows();
    R.actions.open(button, {
      items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, '-', { act: 'delete', label: 'Delete…', hint: String(rows.filter(canDelete).length), danger: true, disabled: !rows.some(canDelete) }],
      pick: (act) => {
        if (act === 'clear') {
          picked.clear();
          drawTicks();
        } else if (act === 'export') grid().csv(grid().sorted(pickedRows()), 'device-policies-ticked');
        else if (act === 'delete') remove(pickedRows());
      },
    });
  };

  // --- A policy in the side panel: every part is a line with its choice in a box, and a change is saved as it is made ---
  // A workflow in a sentence: when it starts, then its jobs.
  const flowSays = (w) => `${w.on ? '' : 'Disabled. '}${R.workflows.whenText(w)}. Runs ${w.jobs.join(', then ')}.`;
  // The groups of this policy where a workflow stays out whatever is ticked: their computers are not among its computers.
  const capped = (p, w) => (w.groups ? p.reach.filter((g) => !w.groups.includes(g)).map((g) => group(g)?.name).filter(Boolean) : []);
  const line = (label, small, right, kid = false) => `<div class="pp-gl${kid ? ' kid' : ''}"><span class="pp-two pp-wrap"><b>${esc(label)}</b>${small ? `<small>${esc(small)}</small>` : ''}</span>${right}</div>`;
  const box = (attr, text, no) => `<button type="button" class="pp-lv pp-glv" ${attr} aria-haspopup="menu" aria-expanded="false"${no ? ` disabled data-tip="${esc(no)}"` : ''}><span class="ell">${esc(text)}</span>${svg('chevron-down')}</button>`;
  // Why this person cannot change a part, or '' when they can.
  const cant = (p, k) => (p.mine < 2 ? 'Your roles can view this policy and cannot change it.' : k === 'watch' && !has('seats.watch') ? 'Takes Change watched programs.' : k === 'flows' && !has('seats.workflows') ? 'Takes Manage workflows.' : '');
  // What the group's box says, and what its computers get.
  const uses = (g) => (g.policy ? name(g.policy) || 'A policy you cannot see' : g.parent ? `Same as ${group(g.parent)?.name || ''}` : 'By what each computer is');
  const usesNote = (g) => `${many(g.computers)}${g.policy || g.parent ? '' : '. Each gets the policy of the group it would be in by itself'}`;
  const useCant = (g) => (g.gets && (find(g.gets)?.mine || 0) < 2 ? 'Your roles cannot change the policy it has now.' : '');

  let drawnAs = ''; // what the open policy's panel was drawn from
  function openPolicy(p, keep = false) {
    const y = keep ? panel.body.scrollTop : 0;
    const one = (k) => line(PARTS[k][0], '', box(`data-pol-set="${k}"`, brief(k, p), cant(p, k)));
    const alert = data.alert.on && data.alert.to.length ? `The alert is sent to ${listed(data.alert.to)}.` : `The alert itself is ${data.alert.on ? 'sent to nobody yet' : 'turned off'}: nothing is sent until that is set under Alerts.`;
    const flowLine = (w) => {
      const out = capped(p, w);
      return `<label class="pp-gl pol-flow"><span class="pp-two pp-wrap"><b>${esc(w.name)}</b><small>${esc(flowSays(w))}${out.length && !p.off.includes(w.id) ? ` ${esc(`It does not start in ${listed(out)}: those computers are not in the workflow.`)}` : ''}</small></span>`
        + `<input type="checkbox" data-pol-flow="${esc(w.id)}" aria-label="${esc(w.name)}"${p.off.includes(w.id) ? '' : ' checked'}${cant(p, 'flows') ? ` disabled data-tip="${esc(cant(p, 'flows'))}"` : ''}></label>`;
    };
    panel.body.innerHTML = head('policy', p.name, `Device policy · ${p.groups.length ? `used by ${used(p)}` : 'no group uses it'}`)
      + `<div class="dw-bar">${p.mine >= 2 ? qa('data-pol-rename', 'edit', 'Rename') : ''}${data.canMake ? qa('data-pol-copy', 'copy', 'Make a copy') : ''}${canDelete(p) ? qa('data-pol-delete', 'trash', 'Delete') : ''}</div>`
      + strip([['Computers', String(p.computers)], ['Used by', esc(used(p))], ...(p.changed ? [['Changed', esc(`${when(p.changed)}${p.by ? `, by ${p.by}` : ''}`)]] : [])])
      + `<p class="dw-how pol-how">${esc(p.mine >= 2 ? 'A change is saved as you make it, and reaches the computers at their next check-in, within 5 minutes.' : 'Your roles can view this policy and cannot change it.')}</p>`
      + section(`Workflows <small>${flows().length ? `${runs(p).length} of ${flows().length}` : ''}</small>`, flows().length ? `<div class="pp-access">${flows().map(flowLine).join('')}</div><p class="dw-how">A workflow made later is ticked in every policy until it is unticked.</p>`
        : none('No workflows yet. One made under Workflows runs on these computers until it is unticked here.'))
      + section('Watched programs', `<div class="pp-access">${one('watch')}</div><p class="dw-how">The programs themselves, and which of them are ended, are under Devices, Watched programs.</p>`)
      + section('Alerts', `<div class="pp-access">${one('offline')}</div><p class="dw-how${data.alert.on && data.alert.to.length ? '' : ' warn'}">${esc(alert)}</p>`)
      + section('The client', `<div class="pp-access">${one('help')}${one('pictures')}${one('unlock')}</div>`)
      + section('The policy each group uses', `<div class="pp-access">${groups().map((g) => line(g.name, usesNote(g), box(`data-pol-use="${esc(g.id)}"`, uses(g), useCant(g)), !!g.parent)).join('')}</div>`
        + '<p class="dw-how">A group inside another uses the same policy until it is given its own. To see what a computer gets, look at its group.</p>');
    R.paint(panel.body);
    panel.open('devices', `policy:${p.id}`);
    panel.body.scrollTop = y;
    drawnAs = JSON.stringify([p, data.groups, data.workflows, data.alert]);
    D.mark?.();
  }
  // Saves one part of a policy, then says what changed and how many computers follow. here: this server does it itself, so nothing waits for a check-in.
  const change = async (p, body, said, here = false) => {
    try {
      await D.confirmed(() => send(`/api/devices/policies/${encodeURIComponent(p.id)}`, body));
      await again();
      toast(`${p.name} was changed.`, `${said} ${gets(find(p.id) || p, here)}`);
    } catch (e) {
      if (!e.cancelled) toast(`Could not change ${p.name}.`, e.message, { tone: 'warn' });
      await again(); // the tick or box goes back to what is saved
    }
  };
  panel.el.addEventListener('click', (e) => {
    const p = panel.is('devices') && String(panel.key).startsWith('policy:') && find(String(panel.key).slice(7));
    if (!p) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    const set = on('data-pol-set');
    if (set && !set.disabled) {
      const k = set.dataset.polSet;
      R.actions.open(set, {
        items: PARTS[k][1](p).map(([v, words]) => ({ act: String(v), label: words, hint: v === p[k] ? 'Now' : '', disabled: v === p[k] })),
        pick: (act) => {
          const [v, words] = PARTS[k][1](p).find(([x]) => String(x) === act);
          change(p, { [k]: v }, `${k === 'watch' ? PARTS[k][2] : PARTS[k][0]}: ${words}.`, k === 'offline');
        },
      });
      return;
    }
    const use = on('data-pol-use');
    if (use && !use.disabled) {
      const g = group(use.dataset.polUse);
      const up = g.parent && group(g.parent);
      const none0 = up ? [{ act: '', label: `Same as ${up.name}`, hint: g.policy ? name(up.gets) : 'Now', disabled: !g.policy }]
        : g.id === 'servers' || g.id === 'workstations' ? [] : [{ act: '', label: 'By what each computer is', hint: g.policy ? '' : 'Now', disabled: !g.policy }];
      R.actions.open(use, {
        items: [...none0, ...(none0.length ? ['-'] : []), ...seen().map((x) => ({ act: x.id, label: x.name, hint: g.policy === x.id ? 'Now' : x.mine < 2 ? 'View only' : '', disabled: g.policy === x.id || x.mine < 2 }))],
        pick: async (act) => {
          try {
            await D.confirmed(() => send('/api/devices/policies/use', { group: g.id, policy: act || null }));
            await again();
            toast(act ? `${g.name} uses ${name(act)}.` : up ? `${g.name} uses the same as ${up.name} again.` : `${g.name} has no policy of its own.`,
              g.computers ? `${many(g.computers)} ${g.computers === 1 ? 'gets' : 'get'} it at the next check-in, within 5 minutes.` : 'It holds no computers yet.');
          } catch (err) {
            if (!err.cancelled) toast(`Could not change the policy of ${g.name}.`, err.message, { tone: 'warn' });
          }
        },
      });
      return;
    }
    if (on('data-pol-rename')) openWindow(p);
    else if (on('data-pol-copy')) openWindow(null, p.id);
    else if (on('data-pol-delete')) remove([p]);
  });
  panel.el.addEventListener('change', (e) => {
    const t = e.target.closest('[data-pol-flow]');
    const p = t && panel.is('devices') && String(panel.key).startsWith('policy:') && find(String(panel.key).slice(7));
    if (!p) return;
    const w = flows().find((x) => x.id === t.dataset.polFlow);
    change(p, { workflow: w.id, runs: t.checked }, `${w.name} ${t.checked ? 'runs' : 'no longer runs'} on its computers.`, true);
  });

  // --- The window: a new policy as a copy of one, or a new name for one ---
  let dlg = null;
  let editing = null; // the policy being renamed, or null for a new one
  const q = (id) => dlg.querySelector(`#poln-${id}`);
  const fit = () => {
    const typed = q('name').value.trim();
    const taken = all().some((p) => p.id !== editing?.id && p.name.toLowerCase() === typed.toLowerCase());
    q('go').disabled = !typed || taken || (!editing && !find(q('from').value));
    say('poln-problem', taken ? `A policy named ${typed} already exists.` : '');
    const src = !editing && find(q('from').value);
    q('facts').innerHTML = !src ? '' : [['Workflows', ran(src)], ...['watch', 'offline', 'help', 'pictures', 'unlock'].map((k) => [PARTS[k][2], brief(k, src)])]
      .map(([k, v]) => `<li><b>${esc(k)}</b><span>${esc(v)}</span></li>`).join('');
  };
  const build = () => {
    dlg = document.createElement('dialog');
    dlg.className = 'dialog pol-dialog';
    dlg.setAttribute('aria-labelledby', 'poln-title');
    dlg.innerHTML = '<h2 id="poln-title"></h2><p class="dialog-lead" id="poln-lead"></p><div class="form">'
      + '<label for="poln-name">Name</label><input id="poln-name" maxlength="40" autocomplete="off" placeholder="Kiosks, Lab benches, Night shift">'
      + '<label for="poln-from" id="poln-from-label">A copy of</label><select id="poln-from"></select></div>'
      + '<ul class="does wide pol-facts" id="poln-facts"></ul><p class="hint problem" id="poln-problem" role="alert" hidden></p>'
      + '<div class="dialog-foot"><button type="button" id="poln-cancel">Cancel</button><button type="button" class="primary" id="poln-go"></button></div>';
    document.body.append(dlg);
    dlg.addEventListener('input', fit);
    q('from').addEventListener('change', fit);
    q('cancel').addEventListener('click', () => dlg.close());
    q('name').addEventListener('keydown', (e) => { if (e.key === 'Enter' && !q('go').disabled) q('go').click(); });
    q('go').addEventListener('click', async () => {
      doing(q('go'), 'Saving');
      try {
        const typed = q('name').value.trim();
        const made = editing ? (await send(`/api/devices/policies/${encodeURIComponent(editing.id)}`, { name: typed }), null) : await send('/api/devices/policies', { name: typed, from: q('from').value });
        dlg.close();
        toast(editing ? `${editing.name} is now ${typed}.` : `${typed} was made.`, editing ? '' : 'No computer uses it yet. Give it to a group under The policy each group uses.');
        await again();
        if (made) show(made.id);
      } catch (err) {
        say('poln-problem', err.message);
      }
      doing(q('go'));
    });
  };
  async function openWindow(p, from = '') {
    if (!data) {
      try {
        await load();
      } catch (e) {
        R.oops(e);
        return;
      }
    }
    if (!p && !data.canMake) {
      toast('Your roles cannot make device policies.', 'That takes View and edit for new policies, set on the role in Roles and people.', { tone: 'warn' });
      return;
    }
    if (!dlg) build();
    editing = p;
    q('title').textContent = p ? `Rename ${p.name}` : 'New policy';
    q('lead').textContent = p ? 'Only its name changes. What it sets and the groups that use it stay as they are.' : 'It starts as a copy. No group uses it until you give it to one.';
    q('name').value = p?.name || '';
    q('from').innerHTML = seen().map((x) => `<option value="${esc(x.id)}"${x.id === from ? ' selected' : ''}>${esc(x.name)}</option>`).join('');
    q('from').hidden = !!p;
    q('from-label').hidden = !!p;
    q('go').textContent = p ? 'Save' : 'Create policy';
    fit();
    dlg.showModal();
    q('name').focus();
  }

  // --- A computer's panel says which policy it gets, on its Group card (groups.js draws the card) ---
  D.hooks.groupNote = (c) => {
    const p = find(c.policy);
    return p?.mine ? `<p class="dw-how">Its device policy is <a href="#seats/policies" data-pol-open="${esc(p.id)}">${esc(p.name)}</a>, from its group.</p>` : '';
  };
  // Opens a policy from elsewhere: its list first, then its panel once the page has turned to it (turning to another list closes the panel).
  function show(id) {
    const open = () => { const p = find(id); if (p?.mine) openPolicy(p); };
    if (R.where()[0] === 'seats' && D.at() === 'policies') {
      open();
      return;
    }
    document.addEventListener('rabbidlab:show', () => setTimeout(open, 0), { once: true });
    location.hash = '#seats/policies';
  }
  document.addEventListener('click', (e) => {
    const b = e.target.closest('[data-pol-open]');
    if (!b) return;
    e.preventDefault();
    show(b.dataset.polOpen);
  });

  // Read when Devices, its settings or Roles and people open: each names the policies. The list's count shows before it is opened.
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, sub] = e.detail;
    if ((has('seats.view') || has('access.view')) && (page === 'seats' || (page === 'settings' && (sub === 'seats' || sub === 'people')))) again();
  });
  const drawn0 = D.hooks.drawn;
  D.hooks.drawn = () => {
    drawn0?.();
    if (D.at() !== 'policies') return;
    drawTicks();
    // The open policy follows the list as it is read again: what someone else changed shows in its panel.
    const p = panel.is('devices') && String(panel.key).startsWith('policy:') && find(String(panel.key).slice(7));
    if (p?.mine && JSON.stringify([p, data.groups, data.workflows, data.alert]) !== drawnAs) openPolicy(p, true);
  };

  // On Overview (home-pages.js).
  R.homePart('devpol', {
    group: 'Devices', page: 'Devices', title: 'Device policies', icon: 'policy', about: 'Each policy and the computers that get it', can: () => has('seats.view'), open: ['Device policies', '#seats/policies'],
    cols: ['Policy', 'Computers', 'Used by', 'Changed'], none: 'No device policies yet.', every: 60000,
    read: async () => { await load(); return seen().map((p) => ({ id: p.id, name: p.name, computers: p.computers, used: used(p), changed: p.changed })); },
    rows: (got) => got.toSorted((a, b) => b.computers - a.computers || a.name.localeCompare(b.name)).map((p) => ({ id: p.id, name: p.name, v: [{ text: many(p.computers), n: p.computers }, p.used, { at: p.changed }] })),
    go: (id) => R.after('#seats/policies', () => D.at() === 'policies' && find(id), () => openPolicy(find(id))),
  });
})();
