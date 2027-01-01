// the list of bots, and their part on Overview
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, has, get, send, toast, oops } = R;

  // a badge's colour to what Overview calls it
  const TONES = { red: 'bad', amber: 'warn' };

  const featureNames = (bot) => bot.features.map((feature) => B.FEATURES[feature].name).join(', ');
  const isListShown = () => B.isShown() && !B.address()[0];

  const COLUMNS = [
    {
      key: 'name',
      label: 'Name',
      w: 200,
      fixed: true,
      get: (bot) => bot.name,
      cell: (bot) => R.pictureCell(B.picture(bot.platform), bot.name),
    },
    { key: 'platform', label: 'Platform', w: 110, on: true, get: (bot) => bot.platformName },
    { key: 'server', label: 'Connected to', w: 160, on: true, get: (bot) => bot.serverName },
    { key: 'state', label: 'Status', w: 130, on: true, get: (bot) => B.STATES[bot.state].name, cell: B.stateBadge },
    {
      key: 'features',
      label: 'Features',
      w: 200,
      on: true,
      get: featureNames,
      cell: (bot) => R.ell(featureNames(bot) || 'None'),
    },
    {
      key: 'last',
      label: 'Last activity',
      w: 220,
      on: true,
      nofilter: true,
      get: (bot) => new Date(bot.last?.at || bot.added).getTime(),
      text: (bot) => bot.last?.text || '',
      cell: (bot) => (bot.last ? R.ell(bot.last.text, 'muted') : ''),
    },
  ];

  const grid = R.grid({
    el: $('bt-table'),
    key: 'bots',
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('btTick'),
    cols: COLUMNS,
    row: (bot) => ` data-row="${esc(bot.id)}" tabindex="0"`,
    empty: () => 'No bots yet. Select Add bot to add one.',
    loading: () => !B.all(),
    redraw: () => draw(),
    picked: () => list.rows().length,
    clear: () => list.clear(),
  });

  const filter = R.filter.bar({
    el: $('bt-fbar'),
    store: 'rabbidlab.bots',
    key: 'bots',
    grid: () => grid,
    noun: 'bots',
    rows: () => B.all()?.bots || [],
    redraw: () => draw(),
  });

  const list = R.tickedList({
    table: $('bt-table'),
    attr: 'btTick',
    grid: () => grid,
    rows: () => B.all()?.bots || [],
    file: 'bots',
    button: $('bt-act'),
    tip: 'Select bots first',
    menu: openActions,
    open: (id) => {
      location.hash = `#bots/${id}`;
    },
  });

  function draw() {
    if (!B.all()) {
      return;
    }

    const { bots } = B.all();
    const count = (state) => bots.filter((bot) => bot.state === state).length;
    $('rail-bots').textContent = bots.length || '';
    $('bt-n-all').textContent = bots.length;
    $('bt-n-on').textContent = count('online');
    R.num($('bt-n-bad'), count('failed'), true);
    if (!isListShown()) {
      return;
    }

    $('bt-new').hidden = !B.mayManage();
    filter.draw();
    grid.tools($('bt-tools'), $('bt-rows'));
    grid.draw(bots.filter(filter.test()));
    list.draw();
  }

  const WORK = {
    on: { label: 'Start', done: 'Started.' },
    off: { label: 'Stop', done: 'Stopped.' },
    restart: { label: 'Restart', done: 'Restarted.' },
  };

  async function run(what, bots) {
    list.untick(bots);
    // a stopped one isn't started by Restart
    const those = what === 'restart' ? bots.filter((bot) => bot.state !== 'off') : bots;
    if (!those.length) {
      toast('Nothing to restart.', 'What you selected is stopped. Select Start instead.', { tone: 'warn' });
      return;
    }

    const { done, problem } = await R.sendEach(those, (bot) => (what === 'restart'
      ? send(B.pathOf(bot.id, '/restart'))
      : send(B.pathOf(bot.id, '/power'), { on: what === 'on' })));

    if (problem) {
      oops({ message: problem });
    } else if (done) {
      toast(WORK[what].done, those.map((bot) => bot.name).join(', '));
    }
    B.load();
  }

  function openActions(place, bots) {
    const work = Object.entries(WORK).map(([act, { label }]) => ({ act, label }));
    list.openActions(place, bots, { first: B.mayManage() ? [...work, '-'] : [], pick: run });
  }

  $('bt-new').addEventListener('click', () => {
    location.hash = '#bots/new';
  });

  R.live({
    page: isListShown,
    every: 15000,
    read: () => get('/api/bots'),
    now: B.all,
    draw: B.takeAll,
    areas: () => [$('bt-table')],
  });

  // the sidebar says how many there are
  document.addEventListener('rabbidlab:me', () => {
    if (has('bots.view') && !B.all()) {
      B.load();
    }
  });

  R.homePart('bots', {
    group: 'Apps',
    title: 'Bots',
    icon: 'bot',
    about: 'Each bot, running or not',
    can: () => has('bots.view'),
    open: ['Bots', '#bots'],
    cols: ['Bot', 'Status', 'Connected to', 'Last activity'],
    none: 'No bots yet.',
    every: 30000,
    read: () => get('/api/bots'),
    rows: ({ bots }) => bots.map((bot) => ({
      id: bot.id,
      tone: TONES[B.STATES[bot.state].tone] || '',
      name: bot.name,
      v: [B.STATES[bot.state].name, bot.serverName, bot.last ? { at: bot.last.at } : 'None'],
    })),
    go: (id) => {
      location.hash = `#bots/${encodeURIComponent(id)}`;
    },
  });

  B.list = { draw, leave: list.clear };
})();
