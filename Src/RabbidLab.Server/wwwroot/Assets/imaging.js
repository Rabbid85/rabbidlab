// Imaging (#imaging): setups made of blocks of steps that setups share, run on computers that have Windows and the Rabbid Lab client (Imaging.cs, ImagingApi.cs). The list, a setup's
// side panel, Run on computers, and a setup's own page (#imaging/new, #imaging/<id>) on the job page's frame (jobs.css): General, the image it installs, then its blocks, each with its steps and
// settings, and at the side a computer set up with it, step by step. A setup's steps are job steps; changing a block changes every setup with it. New computers and Boot media are bootmedia.js,
// Images is images.js, and Reimage computers (#imaging/reimage) is a job, made in jobs.js.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, none, badge, BRAKE } = R;

  // What a step does in a setup: its group in Add a step, its picture, its name, and a sentence.
  const KINDS = {
    updates: { group: 'Windows', icon: 'updates', name: 'Install Windows updates', about: 'Every missing update, antivirus definitions too. It does not restart.' },
    restart: { group: 'Windows', icon: 'restart', name: 'Restart', about: 'The steps after it wait for the computer to start again.' },
    apps: { group: 'Windows', icon: 'trash', name: 'Remove built-in apps', about: 'Games and consumer apps, or everything but the Store and system apps.' },
    bitlocker: { group: 'Windows', icon: 'lock', name: 'Turn on BitLocker', about: 'Encrypts the system drive. The recovery key is kept in Active Directory.' },
    power: { group: 'Windows', icon: 'plug', name: 'Set the power plan', about: 'Balanced and never sleeping while plugged in, or High performance.' },
    gpupdate: { group: 'Windows', icon: 'policy', name: 'Refresh Group Policy', about: 'gpupdate /force for the computer.' },
    install: { group: 'Software', icon: 'box', name: 'Install software', about: 'Packages from Software, one after another.' },
    workflow: { group: 'Run something', icon: 'org', name: 'Run a workflow', about: 'A published workflow for computers.' },
    script: { group: 'Run something', icon: 'code', name: 'Run a script', about: 'A script from the library.' },
    message: { group: 'Run something', icon: 'message', name: 'Send a message', about: 'A message on the screen of everyone signed in.' },
  };
  const GROUPS = ['Windows', 'Software', 'Run something'];
  const ACTIONS = ['updates', 'restart', 'apps', 'bitlocker', 'power', 'gpupdate', 'message'];
  const may = () => has('jobs.manage');

  let data = null; // /api/imaging
  let catalog = null; // /api/jobs/catalog: the scripts, workflows and packages this person may use, time limits, groups and computers
  let ed = null; // the setup open on its page: { setup, blocks: [{ id, name, rows }], adding, was }
  const picked = new Set();
  const load = async () => { data = await get('/api/imaging'); };
  const loadCatalog = async () => { catalog = await get('/api/jobs/catalog'); };
  const blockOf = (id) => data?.blocks.find((b) => b.id === id);
  const setupOf = (id) => data?.setups.find((s) => s.id === id);
  const imageOf = (s) => data?.images.find((i) => i.id === s.image);
  const pastWords = (iso) => (iso ? R.when(iso) : '');

  // --- Steps: kept as job steps; on the page, installs one after another are one row of packages ---
  const rowsOf = (steps) => {
    const rows = [];
    for (const s of steps) {
      const last = rows[rows.length - 1];
      if (s.kind === 'install' && last?.kind === 'install') last.picks.push(s.pick);
      else rows.push(s.kind === 'install' ? { kind: 'install', picks: [s.pick] } : { kind: s.kind, pick: s.pick ?? null, set: s.kind === 'script' ? R.scriptOpts.start(scriptOf(s.pick), s.set) : null });
    }
    return rows;
  };
  const stepsOf = (rows) => rows.flatMap((r) => (r.kind === 'install' ? r.picks.map((pick) => ({ kind: 'install', pick })) : [{ kind: r.kind, pick: r.pick, set: r.set }]));
  const appName = (id) => catalog?.apps.find((a) => a.id === id)?.name || '(deleted package)';
  const rowName = (r) => (r.kind === 'install' ? `Install software (${r.picks.length})` : KINDS[r.kind]?.name || r.kind);
  // How long a step may run, in minutes, as the job page works it out.
  const limitOf = (s) => {
    const c = catalog;
    if (!c) return null;
    if (s.kind === 'script') return R.scriptOpts.minutes(scriptOf(s.pick), s.set);
    if (s.kind === 'workflow') return c.workflows.find((x) => x.id === s.pick)?.minutes ?? null;
    if (s.kind === 'install') return c.apps.find((x) => x.id === s.pick)?.minutes ?? null;
    return c.limits[s.kind] ?? null;
  };
  const minutes = (m) => (m === null ? '' : m < 60 ? `${m} min` : `${Math.round(m / 6) / 10} h`);

  // --- The list ---
  const tick = (s) => `<label class="tk"><input type="checkbox" data-im-tick="${esc(s.id)}" aria-label="Select ${esc(s.name)}"${picked.has(s.id) ? ' checked' : ''}></label>`;
  const blocksWords = (s) => s.blocks.map((id) => blockOf(id)?.name || '(deleted block)').join(', ');
  const lastWords = (s) => (s.going ? 'Running now' : s.last ? `${s.last.state === 'failed' ? 'Failed' : s.last.state === 'done' ? 'Done' : 'Skipped'} ${pastWords(s.last.started)}` : 'Never run');
  const grid = R.grid({
    el: $('im-table'), key: 'imaging', sort: { key: 'name', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-im-tick-all aria-label="Select all"></label>', cell: tick },
    cols: [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (s) => s.name, cell: (s) => `<div class="who"><span class="pic">${svg('disk')}</span><b class="ell">${esc(s.name)}</b></div>` },
      { key: 'image', label: 'Image', w: 180, on: true, get: (s) => imageOf(s)?.name || 'None', cell: (s) => `<span class="ell${imageOf(s) ? '' : ' muted'}">${esc(imageOf(s)?.name || 'None')}</span>` },
      { key: 'blocks', label: 'Blocks', w: 320, on: true, get: blocksWords, cell: (s) => `<span class="ell">${esc(blocksWords(s))}</span>` },
      { key: 'steps', label: 'Steps', w: 90, on: true, get: (s) => s.steps },
      { key: 'last', label: 'Last run', w: 200, on: true, get: (s) => (s.last ? new Date(s.last.started).getTime() : 0), text: lastWords,
        cell: (s) => `<span class="ell${s.last || s.going ? '' : ' muted'}">${esc(lastWords(s))}</span>` },
      { key: 'about', label: 'Description', w: 260, nofilter: true, get: (s) => s.about || '', cell: (s) => `<span class="ell muted">${esc(s.about || '')}</span>` },
      { key: 'by', label: 'Changed by', w: 130, get: (s) => s.by || '' },
      { key: 'changed', label: 'Modified', w: 150, nofilter: true, get: (s) => new Date(s.changed).getTime(), text: (s) => s.changed, cell: (s) => `<span class="muted">${esc(pastWords(s.changed))}</span>` },
    ],
    row: (s) => ` data-im-row="${esc(s.id)}" tabindex="0"`,
    rowClass: (s) => `${picked.has(s.id) ? 'picked' : ''}${panel.shows('setup', s.id) ? ' dw-on' : ''}`,
    empty: () => (!data ? 'Could not load the list.' : data.setups.length ? 'No setups match.' : may() ? 'No setups yet. Select New setup to make one.' : 'No setups yet.'),
    loading: () => !data, redraw: () => draw(),
  });
  const filter = R.filter.bar({ el: $('im-fbar'), store: 'rabbidlab.imaging', key: 'imaging', grid: () => grid, noun: 'setups', rows: () => data?.setups || [], redraw: () => draw() });
  const drawTicks = () => {
    R.grid.ticks($('im-table'), 'imTick', picked);
    $('im-act').disabled = !picked.size;
    $('im-act').dataset.tip = picked.size ? '' : 'Select setups first';
    $('im-act').querySelector('.cnt').hidden = !picked.size;
    $('im-act').querySelector('.cnt').textContent = picked.size;
    grid.recount();
  };
  const draw = () => {
    if (data) {
      const running = data.setups.filter((s) => s.going).length;
      $('im-state').textContent = running ? `${count(running, 'setup is', 'setups are')} running.` : data.setups.length ? `${count(data.setups.length, 'setup')}.` : 'No setups yet.';
      $('im-n-setups').textContent = data.setups.length;
      $('im-n-blocks').textContent = data.blocks.length;
      $('im-n-running').textContent = running;
      $('rail-imaging').textContent = data.setups.length || '';
      $('im-n-list').textContent = data.setups.length || '';
    }
    $('im-new').hidden = !may();
    filter.draw();
    grid.tools($('im-tools'), $('im-rows'));
    grid.draw((data?.setups || []).filter(filter.test()));
    drawTicks();
  };
  $('im-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('im-table'), 'imTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-im-row]');
    if (!row) return;
    if (panel.shows('setup', row.dataset.imRow)) panel.close();
    else if (setupOf(row.dataset.imRow)) openSetup(setupOf(row.dataset.imRow));
  });
  $('im-new').addEventListener('click', () => { location.hash = '#imaging/new'; });
  $('im-act').addEventListener('click', () => {
    const rows = (data?.setups || []).filter((s) => picked.has(s.id));
    R.actions.open($('im-act'), {
      items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(may() ? ['-', { act: 'delete', label: 'Delete…', hint: String(rows.length), danger: true }] : [])],
      pick: (act) => {
        if (act === 'clear') { picked.clear(); drawTicks(); } else if (act === 'export') grid.csv(grid.sorted(rows), 'setups-ticked');
        else if (act === 'delete') remove(rows);
      },
    });
  });

  // --- A setup in the side panel ---
  let shown = null;
  const openSetup = (s) => {
    shown = s;
    const steps = s.blocks.flatMap((id) => blockOf(id)?.steps || []);
    const run = s.going || s.last;
    panel.body.innerHTML = head('disk', s.name, s.about || `${count(s.blocks.length, 'block')}, ${count(steps.length, 'step')}`)
      + (may() ? `<div class="dw-bar">${R.editButton('data-im-edit', '')}${qa('data-im-re', 'disk', 'Reimage computers…')}${qa('data-im-run', 'play', 'Run on computers…')}${qa('data-im-del', 'trash', 'Delete')}</div>` : '')
      + strip([['Image', esc(imageOf(s)?.name || 'None')], ['Blocks', esc(String(s.blocks.length))], ['Steps', esc(String(steps.length))], ['Last run', run ? badge(...(s.going ? ['Running', 'warn'] : s.last.state === 'failed' ? ['Failed', 'bad'] : ['Done', 'ok'])) : esc('Never')]])
      + section('Blocks', s.blocks.map((id, i) => {
        const b = blockOf(id);
        return `<div class="im-pblock"><p><b>${esc(`${i + 1}. ${b?.name || '(deleted block)'}`)}</b>${b && b.used.length > 1 ? `<small>${esc(`also in ${b.used.filter((n) => n !== s.name).join(', ')}`)}</small>` : ''}</p>`
          + `<ol class="im-psteps">${(b?.steps || []).map((x) => `<li>${esc(x.title)}</li>`).join('')}</ol></div>`;
      }).join(''))
      + section('Last run', !run ? none('Not run yet.') : `<p class="dw-how">${esc(`${s.going ? 'Started' : s.last.state === 'failed' ? 'Failed' : 'Finished'} ${pastWords(run.started)}, by ${run.by}, on ${count(run.of, 'computer')}.`)}</p>`
        + `${run.problem ? `<p class="dw-how">${esc(run.problem)}</p>` : ''}<p class="dw-how"><a href="#jobs/history">See it under Run history</a></p>`)
      + `<p class="dw-how">${esc(`Saved by ${s.by || 'someone'} ${pastWords(s.changed)}. ${imageOf(s) ? 'A new or reimaged computer gets the image first, then the blocks.' : 'It has no image, so it only runs on computers that have Windows and the Rabbid Lab client.'}`)}</p>`;
    panel.open('setup', s.id);
    document.querySelectorAll('#im-table [data-im-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('setup', el.dataset.imRow)));
  };
  panel.el.addEventListener('click', (e) => {
    if (!panel.is('setup') || !shown) return;
    if (e.target.closest('[data-im-edit]')) location.hash = `#imaging/${encodeURIComponent(shown.id)}`;
    else if (e.target.closest('[data-im-re]')) R.jobs.reimage(shown.id);
    else if (e.target.closest('[data-im-run]')) openRun(shown);
    else if (e.target.closest('[data-im-del]')) remove([shown]);
  });
  const remove = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    sure(one ? `Delete ${list[0].name}?` : `Delete ${list.length} setups?`, `${one ? 'The setup is deleted' : 'The setups are deleted'}. Their blocks stay, for other setups. Nothing changes on any computer.`, 'Delete', async () => {
      let failed = '';
      for (const s of list) {
        try {
          await R.devices.confirmed(() => send(`/api/imaging/setups/${encodeURIComponent(s.id)}/delete`));
          picked.delete(s.id);
        } catch (e) {
          if (e.cancelled) break;
          failed ||= e.message;
        }
      }
      if (panel.is('setup')) panel.close();
      await load().catch(() => {});
      draw();
      if (failed) toast(one ? `Could not delete ${list[0].name}.` : 'Could not delete some setups.', failed, { tone: 'warn' });
      else toast(one ? 'Setup deleted.' : `${list.length} setups deleted.`, one ? list[0].name : '');
    });
  };

  // --- Run on computers ---
  let running = null; // the setup the Run window is for
  const runTargets = () => {
    const v = $('im-run-on').value;
    const all = catalog.computers;
    if (v === 'online') return all.filter((c) => c.online);
    if (v === 'all') return all;
    if (v.startsWith('g:')) return all.filter((c) => c.chain.includes(v.slice(2)));
    return all.filter((c) => `c:${c.id}` === v);
  };
  const drawRun = () => {
    const on = runTargets();
    const n = on.length;
    for (const id of ['im-run-count', 'im-run-count-label']) $(id).hidden = n <= BRAKE;
    $('im-run-count-label').textContent = `This affects ${n} computers. Type ${n} to confirm`;
    $('im-run-go').disabled = !n;
    const off = on.filter((c) => !c.online).length;
    $('im-run-note').textContent = 'Each computer runs the steps in order, as Local System. After a restart, the steps that follow wait for the computer to start again. Progress is under Run history.'
      + (off ? ` ${count(off, 'computer is', 'computers are')} off and ${off === 1 ? 'runs' : 'run'} it when back online, within a day.` : '');
  };
  const openRun = async (s) => {
    try {
      if (!catalog) await loadCatalog();
    } catch (e) {
      oops(e);
      return;
    }
    running = s;
    const all = catalog.computers;
    const depth = (g) => { let n = 0; for (let p = g.parent; p; p = catalog.groups.find((x) => x.id === p)?.parent) n++; return n; };
    $('im-run-title').textContent = `Run ${s.name}`;
    $('im-run-lead').textContent = s.blocks.map((id) => blockOf(id)?.name).filter(Boolean).join(', then ');
    $('im-run-on').innerHTML = '<option value="" disabled selected>Select computers</option>'
      + `<option value="online">All online computers (${all.filter((c) => c.online).length})</option><option value="all">All approved computers (${all.length})</option>`
      + (catalog.groups.length ? `<optgroup label="Group">${catalog.groups.map((g) => `<option value="g:${esc(g.id)}">${esc(`${'   '.repeat(depth(g))}${g.name} (${all.filter((c) => c.chain.includes(g.id)).length})`)}</option>`).join('')}</optgroup>` : '')
      + (all.length ? `<optgroup label="Single computer">${all.map((c) => `<option value="c:${esc(c.id)}">${esc(c.computer)}${c.online ? '' : ' (offline)'}</option>`).join('')}</optgroup>` : '');
    $('im-run-count').value = '';
    R.say('im-run-problem', '');
    drawRun();
    $('im-run-dialog').showModal();
  };
  $('im-run-on').addEventListener('change', drawRun);
  $('im-run-cancel').addEventListener('click', () => $('im-run-dialog').close());
  $('im-run-go').addEventListener('click', async () => {
    const on = runTargets();
    const body = { clients: on.map((c) => c.id) };
    if (on.length > BRAKE) body.count = Number($('im-run-count').value) || 0;
    R.doing($('im-run-go'), 'Starting');
    try {
      const r = await R.devices.confirmed(() => send(`/api/imaging/setups/${encodeURIComponent(running.id)}/run`, body));
      $('im-run-dialog').close();
      if (r.problem) toast(`${running.name} did not run.`, r.problem, { tone: 'warn' });
      else toast(`${running.name} started.`, `On ${R.names(on)}. Progress is under Run history.`);
      await load().catch(() => {});
      draw();
      if (panel.shows('setup', running.id) && setupOf(running.id)) openSetup(setupOf(running.id));
    } catch (e) {
      if (!e.cancelled) R.say('im-run-problem', e.message);
    }
    R.doing($('im-run-go'));
  });

  // --- A setup's own page ---
  const part = (n, title, body, about = '', right = '') => `<section class="jb-part"><div class="jb-ph"><h3><i>${n}</i>${title}</h3>${right}</div>${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const options = (list, now) => list.map(([k, label]) => `<option value="${esc(k)}"${String(k) === String(now) ? ' selected' : ''}>${esc(label)}</option>`).join('');
  const scriptOf = (id) => catalog.scripts.find((x) => x.id === id);
  // What a setup's scripts ask for, under each one.
  const setupOpts = R.scriptOpts.on($('im-edit'), {
    of: (key) => { const [b, i] = key.split('.').map(Number); const r = ed?.blocks[b]?.rows[i]; return r?.kind === 'script' ? { script: scriptOf(r.pick), set: r.set } : null; },
    where: () => ({}),
    changed: () => { $('im-edit').querySelector('[data-im-slot="tl"]').innerHTML = timeline(); },
  });
  // A row's settings: the script, workflow or packages it runs, or what it is set to.
  const settings = (r, b, i) => {
    const at = `${b}.${i}`;
    const choice = (list) => `<select data-im-pick="${at}" aria-label="${esc(KINDS[r.kind].name)}">${options(list, r.pick)}</select>`;
    if (r.kind === 'script') return choice(catalog.scripts.map((x) => [x.id, x.name])) + setupOpts.html(at);
    if (r.kind === 'workflow') return choice(catalog.workflows.map((x) => [x.id, x.name]));
    if (r.kind === 'restart') return choice([['pending', 'Only if a restart is pending'], ['always', 'Always']]);
    if (r.kind === 'power') return choice([['balanced', 'Balanced, never sleep on power'], ['high', 'High performance']]);
    if (r.kind === 'apps') return choice([['consumer', 'Games and consumer apps'], ['all', 'Everything but the Store and system apps']]);
    if (r.kind === 'bitlocker') return '<span class="muted">Recovery key kept in Active Directory</span>';
    if (r.kind === 'message') return `<input data-im-pick="${at}" value="${esc(r.pick || '')}" maxlength="250" placeholder="What everyone signed in sees" aria-label="Message">`;
    if (r.kind === 'install') {
      const left = catalog.apps.filter((a) => !r.picks.includes(a.id));
      return `<div class="im-chips">${r.picks.map((p, j) => `<span class="im-chip">${esc(appName(p))}<button type="button" data-im-unpick="${at}.${j}" aria-label="Remove ${esc(appName(p))}" data-tip="Remove">${svg('x')}</button></span>`).join('')}`
        + (left.length ? `<span class="jb-addw"><button type="button" class="jb-add" data-im-adding="pkg:${at}">${svg('plus')}Software…</button>${ed.adding === `pkg:${at}` ? `<div class="jb-menu"><div class="jb-clist">${left.map((a) => `<button type="button" class="jb-ci" data-im-pkg="${at}|${esc(a.id)}">${svg('box')}<span><b>${esc(a.name)}</b><small>${esc(`up to ${minutes(a.minutes)}`)}</small></span><i></i></button>`).join('')}</div></div>` : ''}</span>` : '')
        + '</div>';
    }
    return `<span class="muted">${esc(KINDS[r.kind]?.about || '')}</span>`;
  };
  const stepRow = (r, b, i, all) => `<li class="jb-step im-step"><span class="jb-n">${i + 1}</span><span class="jb-sic">${svg(KINDS[r.kind]?.icon || 'list')}</span><div class="im-sb"><b>${esc(KINDS[r.kind]?.name || r.kind)}</b>${settings(r, b, i)}</div>`
    + `<span class="jb-mv"><button type="button" data-im-mv="${b}.${i}.-1" aria-label="Move up" data-tip="Move up"${i ? '' : ' disabled'}>${svg('arrow-up')}</button>`
    + `<button type="button" data-im-mv="${b}.${i}.1" aria-label="Move down" data-tip="Move down"${i < all.length - 1 ? '' : ' disabled'}>${svg('arrow-down')}</button></span>`
    + `<button type="button" class="icon" data-im-rx="${b}.${i}" aria-label="Remove the step" data-tip="Remove">${svg('x')}</button></li>`;
  // Add a step: what this person may add, by group, in the job page's menu.
  const stepMenu = (b) => {
    const lines = [...(catalog.actions ? ACTIONS : []), ...(catalog.apps.length ? ['install'] : []), ...(catalog.workflows.length ? ['workflow'] : []), ...(catalog.scripts.length ? ['script'] : [])];
    const html = GROUPS.map((g) => {
      const mine = lines.filter((k) => KINDS[k].group === g);
      return mine.length ? `<p class="jb-cg">${g}<small>${mine.length}</small></p>${mine.map((k) => `<button type="button" class="jb-ci" data-im-addk="${b}|${k}">${svg(KINDS[k].icon)}<span><b>${esc(KINDS[k].name)}</b><small>${esc(KINDS[k].about)}</small></span><i></i></button>`).join('')}` : '';
    }).join('');
    return `<div class="jb-menu"><div class="jb-clist">${html || '<p class="jb-cnone">Your roles do not allow any step a setup can do.</p>'}</div></div>`;
  };
  const blockCard = (bl, b) => {
    const used = bl.id ? (blockOf(bl.id)?.used || []).filter((n) => n !== ed.was) : [];
    const steps = stepsOf(bl.rows).length;
    return `<div class="im-block"><div class="im-bh"><span class="jb-n">${b + 1}</span><input class="im-bname" data-im-bname="${b}" value="${esc(bl.name)}" maxlength="80" placeholder="Block name" aria-label="Block name">`
      + `<small>${esc(`${count(steps, 'step')}${used.length ? ` · also in ${used.join(', ')}` : bl.id ? ' · only in this setup' : ' · new'}`)}</small><span class="grow"></span>`
      + `<span class="jb-addw"><button type="button" class="jb-add" data-im-adding="step:${b}">${svg('plus')}Add a step</button>${ed.adding === `step:${b}` ? stepMenu(b) : ''}</span>`
      + `<span class="jb-mv"><button type="button" data-im-bmv="${b}.-1" aria-label="Move the block up" data-tip="Move up"${b ? '' : ' disabled'}>${svg('arrow-up')}</button>`
      + `<button type="button" data-im-bmv="${b}.1" aria-label="Move the block down" data-tip="Move down"${b < ed.blocks.length - 1 ? '' : ' disabled'}>${svg('arrow-down')}</button></span>`
      + `<button type="button" class="icon" data-im-bx="${b}" aria-label="Remove the block from this setup" data-tip="Remove">${svg('x')}</button></div>`
      + (bl.rows.length ? `<ol class="jb-steps">${bl.rows.map((r, i, all) => stepRow(r, b, i, all)).join('')}</ol>` : '<p class="jb-none">No steps yet. Add a step, at the top right of the block.</p>')
      + '</div>';
  };
  const blockMenu = () => {
    const left = data.blocks.filter((b) => !ed.blocks.some((x) => x.id === b.id));
    return `<div class="jb-menu"><div class="jb-clist">${left.map((b) => `<button type="button" class="jb-ci" data-im-bput="${esc(b.id)}">${svg('list')}<span><b>${esc(b.name)}</b><small>${esc(`${count(b.steps.length, 'step')}${b.used.length ? ` · in ${b.used.join(', ')}` : ''}`)}</small></span><i></i></button>`).join('')}`
      + `<button type="button" class="jb-ci" data-im-bnew>${svg('plus')}<span><b>New block</b><small>Steps of its own, that other setups can use later.</small></span><i></i></button></div></div>`;
  };
  // At the side: a computer set up with it, step by step, with how long each may take.
  const timeline = () => {
    const steps = ed.blocks.flatMap((b) => b.rows);
    if (!steps.length) return '<p class="jb-more">Add a block with steps to see a computer set up with it.</p>';
    const all = stepsOf(steps);
    const limits = all.map(limitOf);
    const total = limits.reduce((n, m) => n + (m || 0), 0);
    const restarts = all.filter((s) => s.kind === 'restart').length;
    const image = imageOf(ed.setup);
    return `<ol class="im-tl">${image ? `<li><b>${esc(`Install ${image.name}`)}</b><small>new or reimaged</small></li>` : ''}${steps.map((r) => {
      const m = (r.kind === 'install' ? r.picks.map((p) => limitOf({ kind: 'install', pick: p })) : [limitOf(r)]).reduce((n, x) => (x === null || n === null ? null : n + x), 0);
      return `<li><b>${esc(rowName(r))}</b><small>${esc(m === null ? '' : `up to ${minutes(m)}`)}</small></li>`;
    }).join('')}</ol><p class="im-done">${svg('check')}${esc(`Done within ${minutes(total + restarts * 8)} at the most`)}</p>`;
  };
  const imageWords = () => { const i = imageOf(ed.setup); return i ? `<span class="muted">${esc([i.os, `${(i.size / 1073741824).toFixed(1)} GB`].filter(Boolean).join(', '))}</span>` : ''; };
  const drawEditor = () => {
    $('im-edit').innerHTML = `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-im-leave>${svg('back')}Imaging</button><h1>${esc(ed.was || 'New setup')}</h1></div>`
      + '<div class="jb-ebtns"><button type="button" data-im-leave>Cancel</button><button type="button" class="primary" data-im-save>Save</button></div></header>'
      + '<p class="hint problem" id="im-edit-problem" role="alert" hidden></p>'
      + '<div class="jb-epage"><div class="jb-emain">'
      + part(1, 'General', `<div class="jb-name"><input data-im-f="name" value="${esc(ed.setup.name)}" maxlength="80" placeholder="Name" autocomplete="off" spellcheck="false" aria-label="Name">`
        + `<textarea data-im-f="about" rows="2" maxlength="200" placeholder="Description (optional)" aria-label="Description">${esc(ed.setup.about || '')}</textarea></div>`)
      + part(2, 'Image', `<div class="im-image"><select data-im-image aria-label="Image">${options([['', 'None'], ...data.images.map((i) => [i.id, i.name])], ed.setup.image || '')}</select>${imageWords()}</div>`,
        'The Windows a new or reimaged computer gets before the blocks run. Images are captured under Imaging, Images.')
      + part(3, 'Blocks', `<div class="im-blocks">${ed.blocks.map(blockCard).join('') || '<p class="jb-none">No blocks yet. Add a block, at the top right.</p>'}</div>`,
        'A block is steps that more than one setup can use. Change a block and every setup with it changes. Blocks run in order, top to bottom, and so do their steps.',
        `<span class="jb-addw"><button type="button" class="jb-add" data-im-adding="block">${svg('plus')}Add a block</button>${ed.adding === 'block' ? blockMenu() : ''}</span>`)
      + '</div><aside class="jb-eside"><div class="jb-card"><p class="jb-ch">Timeline</p><div data-im-slot="tl"></div></div>'
      + '<div class="jb-card"><p class="jb-ch">Requirements</p><p class="im-say">Run on computers needs Windows and the Rabbid Lab client on them. New computers and Reimage computers need an image here, and the boot media. Steps run as Local System.</p></div></aside></div>';
    $('im-edit').querySelector('[data-im-slot="tl"]').innerHTML = timeline();
  };
  const redraw = () => { const y = window.scrollY; setupOpts.keep(drawEditor); window.scrollTo(0, y); };
  const problem = (text) => { R.say('im-edit-problem', text); if (text) $('im-edit-problem').scrollIntoView({ block: 'center', behavior: 'smooth' }); };
  const at = (v) => v.split('.').map(Number);

  $('im-edit').addEventListener('click', (e) => {
    if (!ed) return;
    const on = (s) => e.target.closest(s);
    if (on('[data-im-leave]')) { leave(); return; }
    if (on('[data-im-save]')) { save(on('[data-im-save]')); return; }
    const adding = on('[data-im-adding]');
    if (adding) { ed.adding = ed.adding === adding.dataset.imAdding ? null : adding.dataset.imAdding; redraw(); return; }
    if (on('[data-im-bput]')) { const b = blockOf(on('[data-im-bput]').dataset.imBput); ed.blocks.push({ id: b.id, name: b.name, rows: rowsOf(b.steps) }); ed.adding = null; redraw(); return; }
    if (on('[data-im-bnew]')) { ed.blocks.push({ id: null, name: '', rows: [] }); ed.adding = null; redraw(); $('im-edit').querySelector(`[data-im-bname="${ed.blocks.length - 1}"]`)?.focus(); return; }
    if (on('[data-im-addk]')) {
      const [b, k] = on('[data-im-addk]').dataset.imAddk.split('|');
      const first = { script: catalog.scripts[0]?.id, workflow: catalog.workflows[0]?.id, restart: 'always', power: 'balanced', apps: 'consumer', bitlocker: 'ad', message: '' }[k] ?? null;
      ed.blocks[Number(b)].rows.push(k === 'install' ? { kind: 'install', picks: [catalog.apps[0].id] } : { kind: k, pick: first, set: k === 'script' ? R.scriptOpts.start(scriptOf(first)) : null });
      ed.adding = null;
      redraw();
      return;
    }
    if (on('[data-im-pkg]')) { const [p, id] = on('[data-im-pkg]').dataset.imPkg.split('|'); const [b, i] = at(p); ed.blocks[b].rows[i].picks.push(id); ed.adding = null; redraw(); return; }
    if (on('[data-im-unpick]')) {
      const [b, i, j] = at(on('[data-im-unpick]').dataset.imUnpick);
      const row = ed.blocks[b].rows[i];
      row.picks.splice(j, 1);
      if (!row.picks.length) ed.blocks[b].rows.splice(i, 1);
      redraw();
      return;
    }
    if (on('[data-im-mv]:not(:disabled)')) { const [b, i, d] = at(on('[data-im-mv]').dataset.imMv); const rows = ed.blocks[b].rows; [rows[i], rows[i + d]] = [rows[i + d], rows[i]]; redraw(); return; }
    if (on('[data-im-rx]')) { const [b, i] = at(on('[data-im-rx]').dataset.imRx); ed.blocks[b].rows.splice(i, 1); redraw(); return; }
    if (on('[data-im-bmv]:not(:disabled)')) { const [b, d] = at(on('[data-im-bmv]').dataset.imBmv); [ed.blocks[b], ed.blocks[b + d]] = [ed.blocks[b + d], ed.blocks[b]]; redraw(); return; }
    if (on('[data-im-bx]')) { ed.blocks.splice(Number(on('[data-im-bx]').dataset.imBx), 1); redraw(); return; }
    if (ed.adding && !on('.jb-addw')) { ed.adding = null; redraw(); }
  });
  $('im-edit').addEventListener('input', (e) => {
    if (!ed) return;
    const t = e.target;
    if (t.dataset.imF) ed.setup[t.dataset.imF] = t.value;
    if (t.dataset.imBname) ed.blocks[Number(t.dataset.imBname)].name = t.value;
    if (t.dataset.imPick && t.tagName === 'INPUT') { const [b, i] = at(t.dataset.imPick); ed.blocks[b].rows[i].pick = t.value; }
  });
  $('im-edit').addEventListener('change', (e) => {
    if (ed && e.target.dataset.imImage !== undefined) { ed.setup.image = e.target.value || null; redraw(); return; }
    if (!ed || e.target.tagName !== 'SELECT' || !e.target.dataset.imPick) return;
    const [b, i] = at(e.target.dataset.imPick);
    ed.blocks[b].rows[i].pick = e.target.value;
    if (ed.blocks[b].rows[i].kind === 'script') { ed.blocks[b].rows[i].set = R.scriptOpts.start(scriptOf(e.target.value)); redraw(); return; }
    $('im-edit').querySelector('[data-im-slot="tl"]').innerHTML = timeline();
  });
  $('im-edit').addEventListener('keydown', (e) => { if (e.key === 'Escape' && ed?.adding) { ed.adding = null; redraw(); } });

  const save = async (button) => {
    problem('');
    const body = { id: ed.setup.id, name: ed.setup.name.trim(), about: ed.setup.about || '', image: ed.setup.image, blocks: ed.blocks.map((b) => ({ id: b.id, name: b.name.trim(), steps: stepsOf(b.rows) })) };
    R.doing(button, 'Saving');
    try {
      const r = await R.devices.confirmed(() => send('/api/imaging/setups', body));
      const fresh = !ed.setup.id;
      ed = null;
      await load();
      location.hash = '#imaging';
      toast(fresh ? 'Setup added.' : 'Setup saved.', body.name);
      if (setupOf(r.id)) openSetup(setupOf(r.id));
    } catch (e) {
      if (!e.cancelled) problem(e.message);
    }
    R.doing(button);
  };
  const leave = () => { ed = null; location.hash = '#imaging'; };

  // #imaging/new or #imaging/<id> opens a setup's page; #imaging the list.
  const openEditor = async (id) => {
    $('im-list-view').hidden = true;
    $('im-edit').hidden = false;
    if (!may()) { leave(); return; }
    if (ed && (ed.setup.id || 'new') === id) return;
    $('im-edit').innerHTML = '<div class="jb-eskel"></div>';
    try {
      await Promise.all([loadCatalog(), load()]);
    } catch (e) {
      $('im-edit').innerHTML = `<p class="hint problem">${esc(e.message)}</p>`;
      return;
    }
    const s = id === 'new' ? null : setupOf(decodeURIComponent(id));
    if (id !== 'new' && !s) { toast('That setup no longer exists.', '', { tone: 'warn' }); leave(); return; }
    ed = { setup: { id: s?.id || null, name: s?.name || '', about: s?.about || '', image: s?.image || null }, was: s?.name || '', adding: null,
      blocks: (s?.blocks || []).map((bid) => blockOf(bid)).filter(Boolean).map((b) => ({ id: b.id, name: b.name, rows: rowsOf(b.steps) })) };
    if (panel.is('setup')) panel.close();
    drawEditor();
    window.scrollTo(0, 0);
  };
  const showList = async () => {
    ed = null;
    $('im-edit').hidden = true;
    $('im-edit').innerHTML = '';
    $('im-list-view').hidden = false;
    if (!data) R.skeleton($('im-table'), 'rows', 4);
    try {
      await load();
    } catch (e) {
      R.say('im-problem', e.message);
    }
    draw();
  };
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] !== 'imaging') return;
    const sub = e.detail[2]?.[0];
    if (sub === 'reimage') ed = null; // jobs.js draws it, over this page
    else if (sub && !['computers', 'images', 'boot'].includes(sub)) openEditor(sub);
    else showList();
  });
  document.addEventListener('rabbidlab:me', () => { if ((has('jobs.view') || has('jobs.manage')) && !data) load().then(draw).catch(() => {}); });
})();
