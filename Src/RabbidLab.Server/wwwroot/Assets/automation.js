// Automation's Scripts page (its list is devices.js's, D.home) and Workflows page, one list of what runs on computers (devices.js) and for people (people-flows.js).
// Jobs is jobs.js's and the Queue queue.js's. Each page redraws when devices.js or people-flows.js says a list changed (rabbidlab:devlist).
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, count, panel, toast, sure, oops } = R;
  const D = () => R.devices.home;
  const on = (page) => R.where()[0] === page;

  // A list of devices.js's on a page: its filter bar, the grid's tools (Group by and the count) and the grid, drawn from what was read last.
  const lists = {};
  const listOn = (key, ids) => (lists[key] ||= {
    bar: R.filter.bar({ el: $(ids.fbar), store: 'rabbidlab.automation', key, grid: () => D()[key].grid(), noun: D()[key].noun, rows: () => D()[key].rows(), redraw: () => drawList(key, ids) }),
  });
  const drawList = (key, ids) => {
    const { bar } = listOn(key, ids);
    const grid = D()[key].grid();
    bar.draw();
    grid.tools($(ids.tools), $(ids.rows));
    // shown: the rows as the grid has them, when a list shows one thing in several places (a script in two categories).
    grid.draw((D()[key].shown || D()[key].rows)().filter(bar.test()));
    R.devices.mark?.();
  };
  const read = async (key, problem) => {
    try {
      await D()[key].load();
      R.say(problem, '');
    } catch (e) {
      R.say(problem, e.message);
    }
  };

  // --- Scripts ---
  const SCRIPTS = { fbar: 'sp-fbar', tools: 'sp-tools', rows: 'sp-rows' };
  const drawScripts = () => {
    const all = D().scripts.rows();
    const builtIn = all.filter((s) => s.builtIn).length;
    $('rail-scripts').textContent = all.length || '';
    if (!on('scripts')) return;
    $('sp-state').textContent = !all.length ? 'No scripts yet.' : `${count(all.length, 'script is', 'scripts are')} in the library.`;
    $('sp-n-all').textContent = all.length;
    $('sp-n-mine').textContent = all.length - builtIn;
    $('sp-n-built').textContent = builtIn;
    $('sp-n-used').textContent = all.filter((s) => s.workflows.length).length;
    $('sp-new').hidden = !D().scripts.adds();
    $('sp-run').hidden = !all.some(D().scripts.runs);
    drawList('scripts', SCRIPTS);
    [...D().scripts.picked].forEach((id) => { if (!all.some((s) => s.id === id)) D().scripts.picked.delete(id); });
    drawScriptTicks();
  };
  const drawScriptTicks = () => {
    const { picked } = D().scripts;
    R.grid.ticks($('dv-scripts'), 'scTick', picked);
    $('sp-act').disabled = !picked.size;
    $('sp-act').dataset.tip = picked.size ? '' : 'Select scripts first';
    $('sp-act').querySelector('.cnt').hidden = !picked.size;
    $('sp-act').querySelector('.cnt').textContent = picked.size;
    D().scripts.grid().recount();
  };
  // The ones ticked, in the order of the list.
  const pickedScripts = () => D().scripts.rows().filter((s) => D().scripts.picked.has(s.id));
  $('dv-scripts').addEventListener('click', (e) => { if (R.grid.tick(e, $('dv-scripts'), 'scTick', D().scripts.picked)) drawScriptTicks(); });
  $('sp-new').addEventListener('click', () => D().scripts.add());
  $('sp-run').addEventListener('click', () => D().scripts.run(pickedScripts().filter(D().scripts.runs).map((s) => s.id)));
  $('sp-act').addEventListener('click', () => {
    const all = pickedScripts();
    const mine = all.filter(D().scripts.runs);
    R.actions.open($('sp-act'), {
      items: [{ act: 'run', label: 'Run…', hint: String(mine.length), disabled: !mine.length }, { act: 'copy', label: 'Duplicate', disabled: all.length !== 1 || !D().scripts.copies(all[0].id) }],
      pick: (act) => (act === 'run' ? D().scripts.run(mine.map((s) => s.id)) : D().scripts.copy(all[0].id)),
    });
  });

  // --- Workflows ---
  // Each kind gives its rows in the same shape (listed) and does what is asked of them by id: open, edit, run, turn, del. A workflow's category is what it runs on.
  const KINDS = {
    Computers: { icon: 'monitor', can: () => has('seats.workflows'), changes: () => has('seats.workflows'), of: () => D().flows },
    People: { icon: 'users', can: () => has('ad.view'), changes: () => has('ad.workflows'), of: () => R.flows },
  };
  const seenKinds = () => Object.values(KINDS).filter((k) => k.can());
  const workflows = () => Object.entries(KINDS).filter(([, k]) => k.can())
    .flatMap(([category, k]) => (k.of().listed() || []).map((w) => ({ ...w, category, key: `${category}:${w.id}` })));
  const kindOf = (w) => KINDS[w.category];
  const pickedFlows = new Set();
  const stateOf = (w) => (w.unpublished ? 'Not published' : w.on ? 'Enabled' : 'Disabled');
  const flows = R.grid({
    el: $('wf-table'), key: 'flows', sort: { key: 'name', dir: 1 }, picked: () => pickedFlows.size,
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-wf-tick-all aria-label="Select all"></label>',
      cell: (w) => `<label class="tk"><input type="checkbox" data-wf-tick="${esc(w.key)}" aria-label="Select ${esc(w.name)}"${pickedFlows.has(w.key) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (w) => w.name, cell: (w) => `<div class="who"><span class="pic">${svg(kindOf(w).icon)}</span><b class="ell">${esc(w.name)}</b></div>` },
      { key: 'category', label: 'Category', w: 110, on: true, filter: true, get: (w) => w.category },
      { key: 'trigger', label: 'Trigger', w: 200, on: true, get: (w) => w.trigger, cell: (w) => `<span class="ell">${esc(w.trigger)}</span>` },
      { key: 'where', label: 'Runs on', w: 180, on: true, get: (w) => w.where, cell: (w) => `<span class="ell">${esc(w.where)}</span>` },
      { key: 'steps', label: 'Steps', w: 220, on: true, get: (w) => w.steps.join(', '), cell: (w) => `<span class="ell">${esc(w.steps.join(', '))}</span>` },
      { key: 'state', label: 'State', w: 160, on: true, filter: true, get: stateOf, word: stateOf,
        cell: (w) => `<span class="wf-st"><span class="ubadge ${w.on && !w.unpublished ? 'green' : 'grey'}">${stateOf(w)}</span>${w.draft ? `<small class="muted ell">${esc(w.draft)}</small>` : ''}</span>` },
      { key: 'last', label: 'Last run', w: 110, on: true, get: (w) => (w.last ? new Date(w.last).getTime() : 0), text: (w) => (w.last ? R.when(w.last) : 'Never'),
        cell: (w) => `<span class="muted">${esc(w.last ? R.when(w.last) : 'Never')}</span>` },
    ],
    row: (w) => ` data-wf-row="${esc(w.key)}" tabindex="0"`,
    rowClass: (w) => `${pickedFlows.has(w.key) ? 'picked' : ''}${kindOf(w).of().shows(w.id) ? ' dw-on' : ''}`,
    empty: () => (workflows().length ? 'No workflows match.' : $('wf-new').hidden ? 'No workflows yet.' : 'No workflows yet. Select New workflow to make one.'),
    loading: () => seenKinds().some((k) => !k.of().listed()), redraw: () => drawWorkflows(),
  });
  const flowBar = R.filter.bar({ el: $('wf-fbar'), store: 'rabbidlab.automation', key: 'flows', grid: () => flows, noun: 'workflows', rows: workflows, redraw: () => drawWorkflows() });
  const drawWorkflows = () => {
    const all = workflows();
    $('rail-workflows').textContent = all.length || '';
    if (!on('workflows')) return;
    const enabled = all.filter((w) => stateOf(w) === 'Enabled').length;
    $('wf-state').textContent = all.length ? `${count(enabled, 'workflow is', 'workflows are')} enabled.` : 'No workflows yet.';
    $('wf-n-computers').textContent = all.filter((w) => w.category === 'Computers').length;
    $('wf-n-people').textContent = all.filter((w) => w.category === 'People').length;
    $('wf-n-on').textContent = enabled;
    flowBar.draw();
    [...pickedFlows].forEach((key) => { if (!all.some((w) => w.key === key)) pickedFlows.delete(key); });
    flows.tools($('wf-tools'), $('wf-rows'));
    flows.draw(all.filter(flowBar.test()));
    drawFlowTicks();
    R.say('wf-problem', seenKinds().map((k) => k.of().problem()).filter(Boolean).join(' '));
  };
  const drawFlowTicks = () => {
    R.grid.ticks($('wf-table'), 'wfTick', pickedFlows);
    $('wf-act').disabled = !pickedFlows.size;
    $('wf-act').dataset.tip = pickedFlows.size ? '' : 'Select workflows first';
    $('wf-act').querySelector('.cnt').hidden = !pickedFlows.size;
    $('wf-act').querySelector('.cnt').textContent = pickedFlows.size;
    flows.recount();
  };
  const markFlow = () => $('wf-table').querySelectorAll('[data-wf-row]').forEach((el) => {
    const [category, id] = el.dataset.wfRow.split(/:(.*)/s);
    el.classList.toggle('dw-on', KINDS[category].of().shows(id));
  });
  panel.el.addEventListener('close', markFlow);
  // Asks each kind for its share of the workflows ticked, then says what was done.
  const each = async (list, act, said) => {
    try {
      for (const [category, k] of Object.entries(KINDS)) {
        const ids = list.filter((w) => w.category === category).map((w) => w.id);
        if (ids.length) await act(k.of(), ids);
      }
      pickedFlows.clear();
      toast(said, list.map((w) => w.name).join(', '));
    } catch (e) {
      oops(e);
    }
    drawWorkflows();
  };
  const turnFlows = (list, to) => {
    const go = () => each(list, (k, ids) => k.turn(ids, to), list.length === 1 ? `Workflow ${to ? 'enabled' : 'disabled'}.` : `${list.length} workflows ${to ? 'enabled' : 'disabled'}.`);
    const erase = to ? list.filter((w) => w.reimages) : [];
    if (erase.length) sure(erase.length === 1 ? `Enable ${erase[0].name}?` : `Enable ${erase.length} workflows that reimage computers?`, 'Computers are reimaged and their disks erased each time it starts.', 'Enable', go);
    else go();
  };
  const deleteFlows = (list) => sure(list.length === 1 ? `Delete ${list[0].name}?` : `Delete ${list.length} workflows?`,
    list.some((w) => w.category === 'People') ? 'The steps and run history of workflows for people are deleted too. Changes they made stay.' : 'Computers no longer run them. What they ran stays in the Queue.', 'Delete',
    () => each(list, (k, ids) => k.del(ids), list.length === 1 ? 'Workflow deleted.' : `${list.length} workflows deleted.`));
  $('wf-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('wf-table'), 'wfTick', pickedFlows);
    if (ticked !== null) {
      if (ticked) drawFlowTicks();
      return;
    }
    const w = workflows().find((x) => x.key === e.target.closest('[data-wf-row]')?.dataset.wfRow);
    if (!w) return;
    if (kindOf(w).of().shows(w.id)) panel.close();
    else kindOf(w).of().open(w.id);
    markFlow();
  });
  $('wf-table').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-wf-row]')) e.target.click(); });
  $('wf-act').addEventListener('click', () => {
    const all = workflows().filter((w) => pickedFlows.has(w.key));
    const mine = all.filter((w) => kindOf(w).changes());
    const one = all.length === 1 ? all[0] : null;
    R.actions.open($('wf-act'), {
      items: [{ act: 'run', label: 'Run…', disabled: !one || stateOf(one) === 'Not published' || (one.category === 'People' && !one.on) }, { act: 'edit', label: 'Edit', disabled: !one || !mine.length },
        { act: 'on', label: 'Enable', disabled: !mine.some((w) => !w.on) }, { act: 'off', label: 'Disable', disabled: !mine.some((w) => w.on) },
        '-', { act: 'delete', label: 'Delete…', hint: String(mine.length), disabled: !mine.length, danger: true }],
      pick: (act) => {
        if (act === 'run' || act === 'edit') kindOf(one).of()[act](one.id);
        else if (act === 'delete') deleteFlows(mine);
        else turnFlows(mine.filter((w) => w.on !== (act === 'on')), act === 'on');
      },
    });
  });
  // The two kinds are still made in windows of their own.
  $('wf-new').addEventListener('click', () => {
    const make = Object.entries(KINDS).filter(([, k]) => k.can() && k.changes());
    if (make.length === 1) make[0][1].of().add();
    else R.actions.open($('wf-new'), { items: make.map(([category, k]) => ({ act: category, label: `For ${category.toLowerCase()}`, icon: k.icon })), pick: (category) => KINDS[category].of().add() });
  });

  // --- When they show, and while they are open ---
  const readWorkflows = () => Promise.all(seenKinds().map((k) => k.of().load().catch(() => {})));
  document.addEventListener('rabbidlab:devlist', (e) => {
    if (e.detail === 'scripts') drawScripts();
    if (e.detail === 'flows' || e.detail === 'people') drawWorkflows();
  });
  document.addEventListener('rabbidlab:show', async (e) => {
    if (e.detail[0] === 'scripts' && e.detail[2]?.[0] !== 'run') {
      drawScripts();
      await read('scripts', 'sp-problem');
      drawScripts();
    } else if (e.detail[0] === 'workflows') {
      drawWorkflows();
      await readWorkflows();
      drawWorkflows();
    }
  });
  // Every 30 seconds while open: the list is read again, and drawn when it changed since it was last drawn.
  let seen = '';
  R.live({
    page: () => (on('scripts') && D().scripts.can()) || on('workflows'),
    every: 30000,
    read: async () => {
      if (on('workflows')) { await readWorkflows(); return JSON.stringify(workflows()); }
      await D().scripts.load();
      return JSON.stringify(D().scripts.rows());
    },
    now: () => seen,
    draw: (got) => { seen = got; if (on('scripts')) drawScripts(); else drawWorkflows(); },
    areas: () => [$('dv-scripts'), $('wf-table')],
  });
  // The counts in the sidebar, once someone who may see them is signed in.
  document.addEventListener('rabbidlab:me', () => {
    if (!D()?.scripts.can() || D().scripts.rows().length) return;
    // Reading the workflows reads the scripts with them.
    if (has('seats.workflows')) D().flows.load().then(() => { drawScripts(); drawWorkflows(); }).catch(() => {});
    else D().scripts.load().then(drawScripts).catch(() => {});
  });
})();
