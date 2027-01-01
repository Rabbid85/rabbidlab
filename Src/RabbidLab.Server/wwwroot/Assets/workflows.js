// Automation, Workflows: one list for computers and people
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, panel, toast, sure, count, oops, nameCell, ell, muted, badge } = R;

  const KINDS = {
    Computers: {
      icon: 'monitor',
      canSee: () => has('seats.workflows'),
      canChange: () => has('seats.workflows'),
      source: () => R.workflows,
    },
    People: {
      icon: 'users',
      canSee: () => has('ad.view'),
      canChange: () => has('ad.workflows'),
      source: () => R.flows,
    },
  };

  const picked = new Set();
  const table = $('wf-table');

  const kindsSeen = () => Object.keys(KINDS).filter((category) => KINDS[category].canSee());
  const sourceOf = (workflow) => KINDS[workflow.category].source();
  const isReadOnly = (workflow) => !KINDS[workflow.category].canChange();

  // a workflow's own page is open over the list
  function onPage() {
    const [page, , rest] = R.where();
    return page === 'workflows' && !rest?.[0];
  }

  // both kinds could have the same id, so a row's id has the kind in front
  function rows() {
    return kindsSeen().flatMap((category) => {
      const workflows = KINDS[category].source().listed() || [];
      return workflows.map((workflow) => ({ ...workflow, category, id: `${category}:${workflow.id}`, workflowId: workflow.id }));
    });
  }

  function splitId(id) {
    const [category, workflowId] = id.split(/:(.*)/s);
    return { category, workflowId };
  }

  const isOpen = (id) => {
    const { category, workflowId } = splitId(id);
    return KINDS[category].source().shows(workflowId);
  };

  // --- the list ---
  function stateOf({ on, unpublished }) {
    if (unpublished) {
      return 'Not published';
    }
    return on ? 'Enabled' : 'Disabled';
  }

  function stateCell(workflow) {
    const state = stateOf(workflow);
    return `
      <span class="wf-st">
        ${badge(state, state === 'Enabled' ? 'green' : 'grey')}
        ${workflow.draft ? `<small class="muted ell">${esc(workflow.draft)}</small>` : ''}
      </span>`;
  }

  const lastRunText = ({ last }) => (last ? R.when(last) : 'Never');
  const runsText = ({ runs }) => runs.join(', ');

  function emptyText() {
    if (rows().length) {
      return 'No workflows match.';
    }
    return $('wf-new').hidden ? 'No workflows yet.' : 'No workflows yet. Select New workflow to make one.';
  }

  const grid = R.grid({
    el: table,
    key: 'flows',
    sort: { key: 'name', dir: 1 },
    picked: () => picked.size,
    clear() {
      picked.clear();
      drawTicks();
    },
    lead: R.grid.tickColumn('wfTick'),
    cols: [
      {
        key: 'name',
        label: 'Name',
        w: 220,
        fixed: true,
        get: (workflow) => workflow.name,
        cell: ({ category, name }) => nameCell(KINDS[category].icon, name),
      },
      { key: 'category', label: 'Category', w: 110, on: true, filter: true, get: ({ category }) => category },
      { key: 'trigger', label: 'Trigger', w: 200, on: true, get: ({ trigger }) => trigger, cell: ({ trigger }) => ell(trigger) },
      { key: 'where', label: 'Runs on', w: 180, on: true, get: ({ where }) => where, cell: ({ where }) => ell(where) },
      { key: 'runs', label: 'What it runs', w: 330, on: true, get: runsText, cell: (workflow) => ell(runsText(workflow)) },
      { key: 'state', label: 'State', w: 160, on: true, filter: true, get: stateOf, word: stateOf, cell: stateCell },
      {
        key: 'last',
        label: 'Last run',
        w: 110,
        on: true,
        get: ({ last }) => R.toMs(last),
        text: lastRunText,
        cell: (workflow) => muted(lastRunText(workflow)),
      },
    ],
    row: ({ id }) => ` data-wf-row="${esc(id)}" tabindex="0"`,
    rowClass: ({ id }) => `${picked.has(id) ? 'picked' : ''}${isOpen(id) ? ' dw-on' : ''}`,
    empty: emptyText,
    loading: () => kindsSeen().some((category) => !KINDS[category].source().listed()),
    redraw: () => draw(),
  });

  const filter = R.filter.bar({
    el: $('wf-fbar'),
    store: 'rabbidlab.automation',
    key: 'flows',
    grid: () => grid,
    noun: 'workflows',
    rows,
    redraw: () => draw(),
  });

  function drawNumbers(workflows) {
    const countOf = (category) => workflows.filter((workflow) => workflow.category === category).length;
    $('wf-n-computers').textContent = countOf('Computers');
    $('wf-n-people').textContent = countOf('People');
    $('wf-n-on').textContent = workflows.filter((workflow) => stateOf(workflow) === 'Enabled').length;
  }

  function drawTicks() {
    R.grid.ticks(table, 'wfTick', picked);
    R.grid.actions($('wf-act'), picked.size, 'Select workflows first');
    grid.recount();
  }

  function markOpenRow() {
    table.querySelectorAll('[data-wf-row]').forEach((element) => {
      element.classList.toggle('dw-on', isOpen(element.dataset.wfRow));
    });
  }

  function draw() {
    const workflows = rows();
    $('rail-workflows').textContent = workflows.length || '';
    if (!onPage()) {
      return;
    }

    const ids = new Set(workflows.map(({ id }) => id));
    [...picked].filter((id) => !ids.has(id)).forEach((id) => picked.delete(id));

    drawNumbers(workflows);
    filter.draw();
    grid.tools($('wf-tools'), $('wf-rows'));
    grid.draw(workflows.filter(filter.test()));
    drawTicks();
    const problems = kindsSeen().map((category) => KINDS[category].source().problem());
    R.say('wf-problem', problems.filter(Boolean).join(' '));
  }

  // --- reading ---
  // a failed one shows its problem under the list
  const read = () => Promise.all(kindsSeen().map((category) => KINDS[category].source().load().catch(() => {})));

  let drawn = '';
  R.live({
    page: onPage,
    every: 30000,
    read: async () => {
      await read();
      return JSON.stringify(rows());
    },
    now: () => drawn,
    draw: (now) => {
      drawn = now;
      draw();
      R.workflows.redraw();
    },
    areas: () => [table],
  });

  // --- doing things ---
  async function forEachKind(workflows, act, done) {
    try {
      for (const [category, { source }] of Object.entries(KINDS)) {
        const ids = workflows.filter((workflow) => workflow.category === category).map(({ workflowId }) => workflowId);
        if (ids.length) {
          await act(source(), ids);
        }
      }
      workflows.forEach(({ id }) => picked.delete(id));
      toast(done, workflows.map(({ name }) => name).join(', '));
    } catch (error) {
      oops(error);
      await read();
    }
    draw();
  }

  const nounFor = (workflows) => (workflows.length === 1 ? 'Workflow' : `${workflows.length} workflows`);

  function turnOn(workflows, on) {
    const go = () => forEachKind(
      workflows,
      (source, ids) => source.turn(ids, on),
      `${nounFor(workflows)} ${on ? 'enabled' : 'disabled'}.`);

    const erasing = on ? workflows.filter(({ reimages }) => reimages) : [];
    if (!erasing.length) {
      go();
      return;
    }
    const title = erasing.length === 1 ? `Enable ${erasing[0].name}?` : `Enable ${erasing.length} workflows that reimage computers?`;
    sure(title, 'Computers are reimaged and their disks erased each time it starts.', 'Enable', go);
  }

  function askDelete(workflows) {
    const isOne = workflows.length === 1;
    const title = isOne ? workflows[0].name : count(workflows.length, 'workflow');
    const hasPeople = workflows.some(({ category }) => category === 'People');
    const text = [
      isOne
        ? 'It no longer runs. Its jobs stay in Jobs, and what it ran stays in Activity.'
        : 'They no longer run. Their jobs stay in Jobs, and what they ran stays in Activity.',
      hasPeople && 'What is already scheduled for people still runs.',
    ].filter(Boolean).join(' ');

    sure(`Delete ${title}?`, text, 'Delete', () => forEachKind(
      workflows,
      (source, ids) => source.del(ids),
      `${nounFor(workflows)} deleted.`));
  }

  function openActions(place, ids) {
    const workflows = rows().filter(({ id }) => ids.has(id));
    const mine = workflows.filter((workflow) => !isReadOnly(workflow));
    const one = workflows.length === 1 ? workflows[0] : null;
    const canRun = one && !one.unpublished && (one.category === 'Computers' || one.on);

    R.actions.open(place, {
      items: [
        { act: 'run', label: 'Run…', disabled: !canRun },
        { act: 'edit', label: 'Edit…', disabled: !one || !mine.length },
        { act: 'on', label: 'Enable', disabled: !mine.some(({ on }) => !on) },
        { act: 'off', label: 'Disable', disabled: !mine.some(({ on }) => on) },
        { act: 'export', label: 'Export to CSV' },
        '-',
        { act: 'delete', label: 'Delete…', hint: String(mine.length), disabled: !mine.length, danger: true },
      ],
      pick: (act) => {
        switch (act) {
          case 'run':
          case 'edit':
            sourceOf(one)[act](one.workflowId);
            break;
          case 'export':
            grid.csv(grid.sorted(workflows), 'workflows');
            break;
          case 'delete':
            askDelete(mine);
            break;
          default: {
            const on = act === 'on';
            turnOn(mine.filter((workflow) => workflow.on !== on), on);
          }
        }
      },
    });
  }

  table.addEventListener('click', (event) => {
    const ticked = R.grid.tick(event, table, 'wfTick', picked);
    if (ticked !== null) {
      if (ticked) {
        drawTicks();
      }
      return;
    }

    const row = event.target.closest('[data-wf-row]');
    const workflow = row && rows().find(({ id }) => id === row.dataset.wfRow);
    if (!workflow) {
      return;
    }
    if (isOpen(workflow.id)) {
      panel.close();
    } else {
      sourceOf(workflow).open(workflow.workflowId);
    }
    markOpenRow();
  });

  table.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-wf-row]')) {
      event.target.click();
    }
  });

  $('wf-act').addEventListener('click', () => openActions($('wf-act'), picked));
  R.grid.rightClick(table, 'wfTick', () => picked, openActions);
  $('wf-new').addEventListener('click', () => {
    location.hash = '#workflows/new';
  });
  panel.el.addEventListener('close', markOpenRow);

  document.addEventListener('rabbidlab:devlist', ({ detail }) => {
    if (detail === 'flows' || detail === 'people') {
      draw();
    }
  });

  document.addEventListener('rabbidlab:show', async () => {
    if (onPage()) {
      draw();
      await read();
      draw();
    }
  });

  // for the number in the sidebar
  document.addEventListener('rabbidlab:me', () => {
    if (has('seats.workflows')) {
      R.workflows.load().then(draw).catch(() => {});
    }
  });

  R.homePart('flows', {
    group: 'Automation',
    title: 'Workflows',
    icon: 'org',
    about: 'What starts each one, and when it last ran',
    can: () => kindsSeen().length > 0,
    open: ['Workflows', '#workflows'],
    cols: ['Workflow', 'Starts', 'State', 'Last run'],
    none: 'No workflows yet.',
    every: 60000,
    read: async () => {
      await read();
      return rows();
    },
    rows: (workflows) => workflows
      .toSorted((a, b) => R.toMs(b.last) - R.toMs(a.last))
      .map((workflow) => ({
        id: workflow.id,
        icon: KINDS[workflow.category].icon,
        name: workflow.name,
        v: [workflow.trigger, stateOf(workflow), workflow.last ? { at: workflow.last } : 'Never run'],
      })),
    go: (id) => {
      const { category, workflowId } = splitId(id);
      KINDS[category].source().show(workflowId);
    },
  });
})();
