// Automation's Workflows page: one list of what runs on computers (workflows.js) and for people (person-jobs.js)
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, panel, toast, sure, oops, nameCell } = R;
  const on = (page) => R.where()[0] === page && !(page === 'workflows' && R.where()[2]?.[0]); // a workflow's own page is workflows.js's

  // --- Workflows ---
  // Each kind gives its rows in the same shape (listed) and does what is asked of them by id: open, edit, run, turn, del. A workflow's category is what it runs on.
  const KINDS = {
    Computers: { icon: 'monitor', can: () => has('seats.workflows'), changes: () => has('seats.workflows'), of: () => R.workflows },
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
      { key: 'name', label: 'Name', w: 220, fixed: true, get: (w) => w.name, cell: (w) => nameCell(kindOf(w).icon, w.name) },
      { key: 'category', label: 'Category', w: 110, on: true, filter: true, get: (w) => w.category },
      { key: 'trigger', label: 'Trigger', w: 200, on: true, get: (w) => w.trigger, cell: (w) => `<span class="ell">${esc(w.trigger)}</span>` },
      { key: 'where', label: 'Runs on', w: 180, on: true, get: (w) => w.where, cell: (w) => `<span class="ell">${esc(w.where)}</span>` },
      { key: 'runs', label: 'What it runs', w: 330, on: true, get: (w) => w.runs.join(', '), cell: (w) => `<span class="ell">${esc(w.runs.join(', '))}</span>` },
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
    `They no longer run. Their jobs stay in Jobs, and what they ran stays in the Queue.${list.some((w) => w.category === 'People') ? ' What is already scheduled for people still runs.' : ''}`, 'Delete',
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
  $('wf-new').addEventListener('click', () => { location.hash = '#workflows/new'; });

  // --- When they show, and while they are open ---
  const readWorkflows = () => Promise.all(seenKinds().map((k) => k.of().load().catch(() => {})));
  document.addEventListener('rabbidlab:devlist', (e) => {
    if (e.detail === 'flows' || e.detail === 'people') drawWorkflows();
  });
  document.addEventListener('rabbidlab:show', async (e) => {
    if (on('workflows')) {
      drawWorkflows();
      await readWorkflows();
      drawWorkflows();
    }
  });
  // Every 30 seconds while open: the list is read again, and drawn when it changed since it was last drawn.
  let seen = '';
  R.live({
    page: () => on('workflows'),
    every: 30000,
    read: async () => {
      await readWorkflows();
      return JSON.stringify(workflows());
    },
    now: () => seen,
    draw: (got) => {
      seen = got;
      drawWorkflows();
    },
    areas: () => [$('wf-table')],
  });
  // The counts in the sidebar, once someone who may see them is signed in.
  document.addEventListener('rabbidlab:me', () => {
    if (has('seats.workflows')) R.workflows.load().then(drawWorkflows).catch(() => {});
  });

  // On Overview (home-pages.js).
  R.homePart('flows', {
    group: 'Automation', title: 'Workflows', icon: 'org', about: 'What starts each one, and when it last ran', can: () => seenKinds().length > 0, open: ['Workflows', '#workflows'],
    cols: ['Workflow', 'Starts', 'State', 'Last run'], none: 'No workflows yet.', every: 60000,
    read: async () => { await readWorkflows(); return workflows().map((w) => ({ id: w.key, name: w.name, icon: kindOf(w).icon, trigger: w.trigger, state: stateOf(w), last: w.last })); },
    rows: (got) => got.toSorted((a, b) => Date.parse(b.last || 0) - Date.parse(a.last || 0)).map((w) => ({ id: w.id, icon: w.icon, name: w.name, v: [w.trigger, w.state, w.last ? { at: w.last } : 'Never run'] })),
    go: (key) => { const [category, id] = [key.slice(0, key.indexOf(':')), key.slice(key.indexOf(':') + 1)]; KINDS[category].of().show(id); },
  });
})();
