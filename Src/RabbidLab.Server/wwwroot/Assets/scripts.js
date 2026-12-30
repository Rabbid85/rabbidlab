// Automation, Scripts: the library every other page picks scripts from
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, has, get, panel, when, listed, many, ell, muted, toMs } = R;

  // same numbers as ScriptAccess.cs
  const LEVEL = { run: 1, view: 2, edit: 3, delete: 4 };

  let scripts = null;
  let access = { levels: [], categories: [], add: false };

  const all = () => scripts || [];
  const find = (id) => all().find((script) => script.id === id);
  const levelName = (level) => access.levels[level];
  const categoryNames = () => access.categories.map((category) => category.name);
  const canEditIn = (name) => access.categories.some((category) => category.name === name && category.mine >= LEVEL.edit);
  const canAdd = () => access.categories.some((category) => category.mine >= LEVEL.edit);
  const canRun = (script) => script.level >= LEVEL.run && has('seats.scripts.run');
  const canCopy = (script) => script.level >= LEVEL.view && canAdd();
  const canSee = () => has('seats.scripts.run') || has('seats.scripts.edit') || has('seats.workflows');
  const isOpen = () => R.where()[0] === 'scripts';

  async function read() {
    const [newScripts, newAccess] = await Promise.all([
      get('/api/devices/scripts'),
      get('/api/devices/scripts/access').catch(() => access),
    ]);
    scripts = newScripts;
    access = newAccess;
  }

  async function load() {
    await read();
    drawPage();
  }

  // roles are only sent to people who may see them
  function whoCanRun(script) {
    if (!script.roles) {
      return `Your roles: ${levelName(script.level)}`;
    }
    const roles = script.roles.filter((role) => role.level >= LEVEL.run).map((role) => role.name);
    return listed(['Administrator', ...roles]);
  }

  // --- the list ---
  function nameHtml(script) {
    const also = script.alsoIn.length ? `<i class="sc-also">Also in ${esc(listed(script.alsoIn))}</i>` : '';
    return `<b class="ell">${esc(script.name)}</b>${also}`;
  }

  function rolesHtml(script) {
    return ell(whoCanRun(script)) + (script.own ? '<i class="sc-own">Its own</i>' : '');
  }

  function optionsHtml(script) {
    return script.options.length ? ell(R.scriptOpts.asks(script)) : muted('None');
  }

  // one row per category it's in
  function categoryRows() {
    return all().flatMap((script) => script.categories.map((category) => ({
      ...script,
      category,
      alsoIn: script.categories.filter((other) => other !== category),
    })));
  }

  const grid = R.grid({
    el: $('dv-scripts'),
    key: 'scripts',
    group: { on: true, keys: ['cat'] },
    picked: () => list.picked.size,
    lead: R.grid.tickColumn('scTick'),
    cols: [
      { key: 'name', label: 'Name', w: 240, fixed: true, get: (s) => s.name, cell: nameHtml },
      {
        key: 'cat',
        label: 'Category',
        w: 170,
        on: true,
        get: (s) => s.category,
        group: { key: (s) => s.category, rank: (s) => categoryNames().indexOf(s.category) },
      },
      { key: 'runs', label: 'Allowed roles', w: 230, on: true, get: whoCanRun, cell: rolesHtml },
      { key: 'language', label: 'Language', w: 100, on: true, get: (s) => D.languages[s.language] },
      { key: 'about', label: 'Description', w: 280, on: true, get: (s) => s.about || '', cell: (s) => ell(s.about || '', 'muted') },
      { key: 'asks', label: 'Options', w: 170, on: true, get: R.scriptOpts.asks, cell: optionsHtml },
      {
        key: 'changed',
        label: 'Modified',
        w: 150,
        on: true,
        get: (s) => toMs(s.changed),
        text: (s) => s.changed || '',
        cell: (s) => muted(when(s.changed)),
      },
      { key: 'by', label: 'By', w: 110, on: true, get: (s) => (s.builtIn ? 'Built-in' : R.personName(s.by)) },
      {
        key: 'minutes',
        label: 'Time limit',
        w: 100,
        get: (s) => s.minutes,
        text: (s) => `${s.minutes} min`,
        cell: (s) => muted(`${s.minutes} min`),
      },
      { key: 'jobs', label: 'Jobs', w: 180, get: (s) => s.jobs.join(', ') },
    ],
    row: (s) => ` data-row="script:${esc(s.id)}"`,
    rowClass: (s) => (list.picked.has(s.id) ? 'picked' : ''),
    empty: emptyText,
    loading: () => !scripts,
    redraw: () => drawPage(),
  });

  const list = R.tickedList({
    table: $('dv-scripts'),
    attr: 'scTick',
    grid: () => grid,
    rows: all,
    file: 'scripts-ticked',
    changed: drawActions,
    open: (row) => {
      if (panel.shows('devices', row)) {
        panel.close();
      } else {
        D.scripts.open(find(row.slice('script:'.length)));
      }
    },
  });

  const filterBar = R.filter.bar({
    el: $('sp-fbar'),
    store: 'rabbidlab.automation',
    key: 'scripts',
    noun: 'scripts',
    grid: () => grid,
    rows: categoryRows,
    redraw: () => drawPage(),
  });

  function emptyText() {
    if (!scripts) {
      return 'Could not load the list.';
    }
    return canAdd() ? 'No scripts yet. Select New script to add one.' : 'No scripts yet.';
  }

  function drawActions() {
    const count = list.picked.size;
    const button = $('sp-act');
    const counter = button.querySelector('.cnt');

    button.disabled = !count;
    button.dataset.tip = count ? '' : 'Select scripts first';
    counter.hidden = !count;
    counter.textContent = count;
    grid.recount();
  }

  function drawPage() {
    $('rail-scripts').textContent = all().length || '';
    if (!isOpen()) {
      return;
    }

    const builtIn = all().filter((script) => script.builtIn).length;
    $('sp-n-all').textContent = all().length;
    $('sp-n-mine').textContent = all().length - builtIn;
    $('sp-n-built').textContent = builtIn;
    $('sp-n-used').textContent = all().filter((script) => script.jobs.length).length;
    $('sp-new').hidden = !canAdd();
    $('sp-run').hidden = !all().some(canRun);

    // ticks on scripts someone else deleted
    for (const id of list.picked) {
      if (!find(id)) {
        list.picked.delete(id);
      }
    }

    filterBar.draw();
    grid.tools($('sp-tools'), $('sp-rows'));
    grid.draw(categoryRows().filter(filterBar.test()));
    D.mark();
    list.draw();
  }

  function runTicked() {
    D.runScripts(list.rows().filter(canRun).map((script) => script.id));
  }

  $('sp-new').addEventListener('click', () => D.scripts.edit(null));
  $('sp-run').addEventListener('click', runTicked);
  $('sp-act').addEventListener('click', () => {
    const ticked = list.rows();
    const runnable = ticked.filter(canRun).length;

    R.actions.open($('sp-act'), {
      items: [
        { act: 'run', label: 'Run…', hint: String(runnable), disabled: !runnable },
        { act: 'copy', label: 'Duplicate', disabled: ticked.length !== 1 || !canCopy(ticked[0]) },
      ],
      pick: (act) => {
        if (act === 'run') {
          runTicked();
        } else {
          D.scripts.edit(ticked[0], true);
        }
      },
    });
  });

  // --- reading it again ---
  document.addEventListener('rabbidlab:show', async (event) => {
    const [page, , rest] = event.detail;
    if (page !== 'scripts' || rest?.[0] === 'run') {
      return;
    }

    drawPage();
    try {
      await load();
      R.say('sp-problem', '');
    } catch (error) {
      R.say('sp-problem', error.message);
      drawPage();
    }
  });

  // the count in the sidebar
  document.addEventListener('rabbidlab:me', () => {
    if (canSee() && !scripts) {
      load().catch(() => {});
    }
  });

  let drawn = null;
  R.live({
    page: () => isOpen() && canSee(),
    every: 30000,
    read: async () => {
      await read();
      return scripts;
    },
    now: () => drawn,
    draw: (now) => {
      drawn = now;
      drawPage();
    },
    areas: () => [$('dv-scripts')],
  });

  D.scripts = {
    LEVEL,
    all,
    find,
    load,
    canEditIn,
    canAdd,
    canCopy,
    whoCanRun,
    levelName,
    categoryNames,
    levelNames: () => access.levels,
    canAddCategory: () => access.add,
  };

  // --- Overview ---
  function outcome(job) {
    const { running, waiting, failed = 0, refused = 0, noanswer = 0 } = job.states;
    const bad = failed + refused + noanswer;
    if (running || waiting) {
      return 'Running';
    }
    return bad ? `Failed on ${bad} of ${job.computers}` : 'Completed';
  }

  async function readMostRun() {
    const [jobs] = await Promise.all([
      get('/api/devices/jobs').catch(() => []),
      load(),
    ]);

    return all().map((script) => {
      const runs = jobs.filter((job) => job.kind === 'script' && job.title === script.name);
      const last = runs.sort((a, b) => toMs(b.at) - toMs(a.at))[0];
      return { id: script.id, name: script.name, times: runs.length, canRun: canRun(script), last };
    });
  }

  function overviewRow({ last, ...script }) {
    if (!last) {
      return { ...script, tone: '', v: ['Not run yet', '', ''] };
    }

    const result = outcome(last);
    const where = last.computers === 1 ? last.names[0] : { text: many(last.computers), n: last.computers };
    return { ...script, tone: result.startsWith('Failed') ? 'bad' : '', v: [result, where, { at: last.at }] };
  }

  R.homePart('scripts', {
    group: 'Automation',
    title: 'Scripts',
    icon: 'code',
    about: 'The scripts that run most, one click away',
    can: canSee,
    open: ['Scripts', '#scripts'],
    cols: ['Script', 'Last run', 'Ran on', 'When'],
    none: 'No scripts yet.',
    every: 60000,
    read: readMostRun,
    rows: (found) => found.toSorted((a, b) => b.times - a.times || a.name.localeCompare(b.name)).map(overviewRow),
    go: (id, row) => {
      if (row.canRun) {
        D.runScripts([id]);
      } else {
        location.hash = '#scripts';
      }
    },
  });
})();
