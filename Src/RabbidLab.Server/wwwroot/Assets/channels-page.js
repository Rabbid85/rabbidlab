// Settings, Notifications: every channel in one list, and the side panel for each
(() => {
  const R = window.RabbidLab;
  const C = R.channels;
  const { $, esc, has, panel, send, toast, ell, listed } = R;

  const STATES = {
    failing: ['Failing', 'red'],
    setup: ['Not configured', 'amber'],
    working: ['Working', 'green'],
    unused: ['Not used yet', 'grey'],
  };

  const isShown = () => R.where()[0] === 'settings' && R.where()[1] === 'notifications';
  const isBuiltIn = (channel) => channel.kind === 'console';
  const kindName = (channel) => C.KINDS[channel.kind] || channel.kind;
  const levelWord = (channel) => C.LEVEL_WORDS[channel.level || ''];
  const usedWord = (channel) => C.usedBy(channel) || 'Nothing yet';
  const lastSent = (channel) => (channel.lastSent ? R.dayAndTime(channel.lastSent) : 'Never');

  function stateOf(channel) {
    if (!channel.ready) {
      return 'setup';
    }
    if (!channel.lastTried) {
      return 'unused';
    }
    return channel.lastProblem ? 'failing' : 'working';
  }

  const stateWord = (channel) => STATES[stateOf(channel)][0];

  function stateCell(channel) {
    const [word, tone] = STATES[stateOf(channel)];
    const tip = stateOf(channel) === 'failing' ? ` data-tip="${esc(channel.lastProblem)}"` : '';
    return `<span class="ubadge ${tone}"${tip}>${word}</span>`;
  }

  function nameCell(channel) {
    return `<div class="who">${C.picture(channel.kind)}<b class="ell">${esc(channel.name)}</b></div>`;
  }

  function moreButton(channel) {
    return `
      <button type="button" class="at-more" data-nt-more="${esc(channel.id)}" data-tip="Actions"
        aria-label="${esc(`Actions for ${channel.name}`)}">
        ${R.svg('dots')}
      </button>`;
  }

  const COLUMNS = [
    { key: 'name', label: 'Notification channel', w: 220, fixed: true, get: (c) => c.name, cell: nameCell },
    { key: 'type', label: 'Type', w: 100, on: true, get: kindName },
    { key: 'how', label: 'Sends through', w: 130, get: C.sendsThrough },
    { key: 'where', label: 'Address', w: 230, get: (c) => c.where || '' },
    { key: 'level', label: 'Gets by severity', w: 240, get: levelWord },
    {
      key: 'used',
      label: 'Used by',
      w: 190,
      on: true,
      get: (c) => c.usedBy.length,
      text: usedWord,
      cell: (c) => ell(usedWord(c), c.usedBy.length ? '' : 'muted'),
    },
    {
      key: 'last',
      label: 'Last sent',
      w: 160,
      on: true,
      get: (c) => R.toMs(c.lastSent),
      text: (c) => (c.lastSent ? R.when(c.lastSent) : 'Never'), // Today means nothing in an exported file
      cell: (c) => ell(lastSent(c), c.lastSent ? '' : 'muted'),
    },
    {
      key: 'state',
      label: 'State',
      w: 130,
      on: true,
      get: (c) => Object.keys(STATES).indexOf(stateOf(c)),
      text: stateWord,
      cell: stateCell,
    },
  ];

  function shownChannels() {
    const typed = $('nt-find').value.trim().toLowerCase();
    return (C.list() || []).filter((channel) => {
      const words = [channel.name, kindName(channel), C.sendsThrough(channel), channel.where || ''];
      return words.some((word) => word.toLowerCase().includes(typed));
    });
  }

  function emptyText() {
    if (C.list().length) {
      return 'No channels match the search.';
    }
    return 'No notification channels yet. Select Add channel to add an email address, a Discord channel or ntfy push notifications.';
  }

  const grid = R.grid({
    el: $('nt-list'),
    key: 'notifications',
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('ntTick'),
    cols: COLUMNS,
    tail: { w: 30, cell: moreButton },
    row: (channel) => ` data-row="${esc(channel.id)}"`,
    empty: emptyText,
    loading: () => !C.list() && !C.problem(),
    redraw: draw,
    picked: () => list.rows().length,
  });

  const list = R.tickedList({
    table: $('nt-list'),
    attr: 'ntTick',
    grid: () => grid,
    rows: shownChannels,
    file: 'notification-channels',
    changed: () => R.grid.actions($('nt-act'), list.rows().length, 'Select channels first'),
    open: (id) => {
      if (panel.shows('channel', id)) {
        panel.close();
      } else {
        drawPanel(C.find(id));
        panel.open('channel', id);
      }
    },
  });

  function draw() {
    if (!isShown()) {
      return;
    }
    R.say('nt-problem', C.problem());
    if (!C.list()) {
      if (C.problem()) {
        R.skeleton($('nt-list'), '');
      }
      return;
    }

    grid.draw(shownChannels());
    list.draw();
    if (panel.is('channel')) {
      const channel = C.find(panel.key);
      if (channel) {
        drawPanel(channel);
      } else {
        panel.close();
      }
    }
  }

  // --- the side panel ---
  function deliveryFacts(channel) {
    const fact = (label, value) => `
      <div class="dw-fact">
        <span class="l">${label}</span>
        <span class="v">${value ? esc(value) : R.muted('Not set')}</span>
      </div>`;

    if (channel.kind === 'email') {
      return fact('Send alerts to', channel.mail.to.join(', '));
    }
    if (isBuiltIn(channel)) {
      return fact('Shown', 'Across every page, to people whose role may see alert banners, until one of them acknowledges it');
    }
    return fact(channel.kind === 'ntfy' ? 'Topic URL' : 'Webhook URL', channel.where);
  }

  function drawPanel(channel) {
    const isFailing = stateOf(channel) === 'failing';
    const names = channel.usedBy;
    const levels = R.options(Object.entries(C.LEVEL_WORDS), channel.level || '');
    const actions = `
      <button type="button" class="small dw-acts" data-nt-pacts aria-haspopup="menu">
        ${R.svg('menu')}Actions${R.svg('chevron-down', 'chev')}
      </button>`;

    panel.body.innerHTML = `
      ${R.pictureHead(C.picture(channel.kind, 'pic dw-pic '), channel.name, `${kindName(channel)} · ${C.sendsThrough(channel)}`)}
      <div class="dw-bar">
        ${isBuiltIn(channel) ? '' : R.editButton('data-nt-pedit', '')}
        <button type="button" class="small" data-nt-ptest>Send test</button>
        ${isBuiltIn(channel) ? '' : actions}
      </div>
      ${R.strip([
        ['Type', esc(kindName(channel))],
        ['Used by', esc(usedWord(channel))],
        ['Last sent', esc(lastSent(channel))],
        ['State', stateWord(channel)],
      ])}
      ${isFailing ? `<p class="hint problem nt-pproblem">${esc(channel.lastProblem)}</p>` : ''}
      ${R.section('Delivery', `
        <div class="dw-facts">
          <div class="dw-fact"><span class="l">Sends through</span><span class="v">${C.sendsThrough(channel)}</span></div>
          ${deliveryFacts(channel)}
        </div>`)}
      ${R.section('Gets by severity', `
        <select class="ar-sel nt-level" data-nt-level aria-label="${esc(`Alerts ${channel.name} gets by severity`)}">${levels}</select>
        <p class="hint ar-note">Alerts of this severity and above come here as well as the alerts it is selected for.</p>`)}
      ${R.section(`Used by <small>${names.length}</small>`, names.length
        ? `<div class="dw-list">${names.map((name) => `<div class="mrow"><b class="ell">${esc(name)}</b></div>`).join('')}</div>`
        : R.none('Nothing sends to it yet.'))}`;
  }

  panel.el.addEventListener('click', ({ target }) => {
    const channel = panel.is('channel') && C.find(panel.key);
    if (!channel) {
      return;
    }

    const actions = target.closest('[data-nt-pacts]');
    if (target.closest('[data-nt-pedit]')) {
      C.open(channel.id);
    } else if (target.closest('[data-nt-ptest]')) {
      sendTests([channel]);
    } else if (actions) {
      R.actions.open(actions, {
        items: [{ act: 'delete', label: 'Delete', danger: true }],
        pick: () => deleteChannels([channel]),
      });
    }
  });

  panel.el.addEventListener('change', async ({ target }) => {
    if (!panel.is('channel') || !target.matches('[data-nt-level]')) {
      return;
    }
    await C.saveLevel(C.find(panel.key), target.value);
    draw();
  });

  // --- tests and deleting ---
  async function sendTests(channels) {
    const [first] = channels;
    const isOne = channels.length === 1;
    const what = isOne ? `test message to ${first.name}` : `test messages to ${channels.length} channels`;
    toast(`Sending ${isOne ? 'a ' : ''}${what}…`, '', { stay: true, tone: 'work' });

    const failed = [];
    for (const channel of channels) {
      try {
        await send('/api/channels/test', { id: channel.id });
      } catch (error) {
        failed.push({ name: channel.name, problem: error.message });
      }
    }

    if (failed.length === 1) {
      toast(`Could not send a test message to ${failed[0].name}.`, failed[0].problem, { tone: 'warn' });
    } else if (failed.length) {
      toast(`Could not send test messages to ${listed(failed.map((failure) => failure.name))}.`, '', { tone: 'warn' });
    } else {
      const sentTo = isOne && first.kind === 'email' && `Sent to ${first.mail.to.join(', ')}. Check the junk folder too.`;
      const done = isOne ? `Test message sent to ${first.name}.` : `Test messages sent to ${channels.length} channels.`;
      toast(done, sentTo || 'Check the channel.');
    }

    await C.load();
    draw();
  }

  function deleteChannels(channels) {
    R.deleteRows({
      rows: channels,
      noun: 'notification channel',
      lead: C.deleteWarning(channels),
      sendOne: async (channel) => C.take(await send(`${C.path(channel.id)}/delete`)),
      after: draw,
    });
  }

  function openMenu(button, channel) {
    const change = [
      { act: 'edit', label: 'Edit' },
      '-',
      { act: 'delete', label: 'Delete', danger: true },
    ];
    R.actions.open(button, {
      items: [{ act: 'test', label: 'Send test' }, ...(isBuiltIn(channel) ? [] : change)],
      pick: (act) => {
        if (act === 'test') {
          sendTests([channel]);
        } else if (act === 'edit') {
          C.open(channel.id);
        } else {
          deleteChannels([channel]);
        }
      },
    });
  }

  $('nt-list').addEventListener('click', ({ target }) => {
    const more = target.closest('[data-nt-more]');
    if (more) {
      openMenu(more, C.find(more.dataset.ntMore));
    }
  });
  $('nt-act').addEventListener('click', () => {
    const ticked = list.rows();
    const mine = ticked.filter((channel) => !isBuiltIn(channel));
    list.openActions($('nt-act'), {
      first: [{ act: 'test', label: 'Send test', hint: String(ticked.length) }],
      last: mine.length ? [{ act: 'delete', label: 'Delete', hint: String(mine.length), danger: true }] : [],
      pick: (act) => (act === 'test' ? sendTests(ticked) : deleteChannels(mine)),
    });
  });
  $('nt-find').addEventListener('input', draw);
  $('nt-add').addEventListener('click', () => C.open());

  document.addEventListener('rabbidlab:channels', draw);
  document.addEventListener('rabbidlab:show', async () => {
    if (isShown() && has('sensors.alerts')) {
      await C.load();
      draw();
    }
  });
})();
