// Automation's pages that show lists devices.js keeps (D.home): Scripts, and Workflows with its two tabs, For computers (devices.js) and For people (people-flows.js).
// Jobs and its Run history tab are jobs.js's. Each page redraws when devices.js or people-flows.js says a list changed (rabbidlab:devlist).
(() => {
  const R = window.RabbidLab;
  const { $, has, count } = R;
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

  // --- Workflows: For computers and For people ---
  const FLOWS = { fbar: 'wf-fbar', tools: 'wf-tools', rows: 'wf-rows' };
  const TABS = { computers: () => has('seats.workflows'), people: () => has('ad.view') };
  // The tab in the address (#workflows/people), or the first this person may see.
  const tab = () => {
    const asked = R.where()[2]?.[0];
    if (TABS[asked]?.()) return asked;
    return Object.keys(TABS).find((k) => TABS[k]()) || 'people';
  };
  const drawWorkflows = () => {
    const computers = has('seats.workflows') ? D().flows.rows() : [];
    const people = R.flows?.all?.() || [];
    $('rail-workflows').textContent = computers.length + people.length || '';
    if (!on('workflows')) return;
    const enabled = computers.filter((w) => w.on).length + people.filter((f) => f.on).length;
    $('wf-state').textContent = computers.length + people.length ? `${count(enabled, 'workflow is', 'workflows are')} enabled.` : 'No workflows yet.';
    $('wf-n-computers').textContent = computers.length;
    $('wf-n-people').textContent = people.length;
    $('wf-n-on').textContent = enabled;
    $('wf-t-computers').textContent = computers.length;
    $('wf-t-people').textContent = people.length;
    const now = tab();
    $('wf-tabs').querySelectorAll('[data-wf-tab]').forEach((a) => (a.dataset.wfTab === now ? a.setAttribute('aria-current', 'true') : a.removeAttribute('aria-current')));
    $('wf-computers').hidden = now !== 'computers';
    $('wf-people').hidden = now !== 'people';
    if (now === 'computers') drawList('flows', FLOWS);
  };
  $('wf-tabs').addEventListener('click', (e) => {
    const a = e.target.closest('[data-wf-tab]');
    if (a) location.hash = `#workflows/${a.dataset.wfTab}`;
  });
  $('wf-new').addEventListener('click', () => D().flows.add());

  // --- When they show, and while they are open ---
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
      if (has('seats.workflows')) await read('flows', 'wf-problem');
      drawWorkflows();
    }
  });
  // Every 30 seconds while open: the list is read again, and drawn when it changed since it was last drawn.
  const KEEP = { scripts: 'scripts', workflows: 'flows' };
  let seen = '';
  R.live({
    page: () => (on('scripts') && D().scripts.can()) || (on('workflows') && tab() === 'computers'),
    every: 30000,
    read: async () => { await D()[KEEP[R.where()[0]]].load(); return JSON.stringify(D()[KEEP[R.where()[0]]].rows()); },
    now: () => seen,
    draw: (got) => { seen = got; if (on('scripts')) drawScripts(); else drawWorkflows(); },
    areas: () => [$('dv-scripts'), $('dv-workflows')],
  });
  // The counts in the sidebar, once someone who may see them is signed in.
  document.addEventListener('rabbidlab:me', () => {
    if (D()?.scripts.can() && !D().scripts.rows().length) D().scripts.load().then(drawScripts).catch(() => {});
  });
})();
