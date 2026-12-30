// a bot's Channels page. In Discord a channel is made, in Teams it is one that is there, with the address its workflow gave
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, send, sure, panel, toast } = R;
  const { makeList, nameColumn, textColumn } = B.lists;

  function usesOf({ id }) {
    const { rules, trap, tell } = B.open();
    const uses = [
      id === rules.channel && 'Rules',
      B.welcome.isUsing(id) && 'Welcome',
      id === trap.channel && 'Honeypot',
      Object.values(tell).includes(id) && 'Notifications',
    ];
    return uses.filter(Boolean).join(', ') || 'Nothing';
  }

  const NAME = nameColumn('Channel', 220, 'list');
  const CATEGORY = textColumn('category', 'Category', 150);
  const USES = textColumn('use', 'Used for', 170, usesOf);
  const VISIBLE = textColumn('see', 'Who can see it', 150);
  // Slack has no categories, and Teams doesn't say who can see a channel either
  const COLUMNS = {
    discord: [NAME, CATEGORY, USES, VISIBLE],
    slack: [NAME, USES, VISIBLE],
    teams: [NAME, USES],
  };

  function adder() {
    const { platform } = B.open();
    if (platform === 'slack') {
      return '';
    }
    return B.button('data-bt-channel', 'plus', platform === 'teams' ? 'Add a channel' : 'New channel', true);
  }

  function askToRemove({ id, name }) {
    sure(`Remove ${name}?`, 'The bot no longer posts there. Notifications sent there are turned off.', 'Remove', () => {
      panel.close();
      B.change('/hooks/delete', { name: id }, `${name} was removed.`);
    });
  }

  function buttonsFor(channel) {
    if (B.open().platform !== 'teams') {
      return [];
    }
    return [
      { icon: 'link', label: 'Replace the address', run: () => ask(channel.name) },
      { icon: 'trash', label: 'Remove', run: () => askToRemove(channel) },
    ];
  }

  const NEW = { title: 'New channel', go: 'Create', doing: 'Creating', done: 'Channel made.' };
  const ADD = { title: 'Add a channel', go: 'Add', doing: 'Adding', done: 'Channel added.' };
  const REPLACE = { title: 'Replace the address of', go: 'Replace', doing: 'Replacing', done: 'Address replaced.' };

  let words = NEW; // what the window is open for

  // name is the Teams channel that gets a new address
  function ask(name = '') {
    const isTeams = B.open().platform === 'teams';
    const forTeams = name ? REPLACE : ADD;
    words = isTeams ? forTeams : NEW;

    $('bt-ch-title').textContent = `${words.title} ${name}`.trim();
    $('bt-ch-name').value = name;
    $('bt-ch-name').disabled = Boolean(name);
    $('bt-ch-hook').hidden = !isTeams;
    $('bt-ch-url').value = '';
    $('bt-ch-go').textContent = words.go;
    R.say('bt-ch-problem', '');
    $('bt-ch-dialog').showModal();
  }

  $('bt-ch-cancel').addEventListener('click', () => $('bt-ch-dialog').close());
  $('bt-ch-go').addEventListener('click', () => {
    const { id, platform } = B.open();
    B.submit($('bt-ch-go'), words.doing, 'bt-ch-problem', async () => {
      const channel = { name: $('bt-ch-name').value, url: $('bt-ch-url').value };
      await send(B.pathOf(id, platform === 'teams' ? '/hooks' : '/channels'), channel);
      $('bt-ch-dialog').close();
      panel.close();
      toast(words.done);
      await B.reload();
    });
  });
  B.page.addEventListener('click', ({ target }) => {
    if (target.closest('[data-bt-channel]')) {
      ask();
    }
  });

  B.pages.channels = {
    icon: 'list',
    name: 'Channels',
    ...makeList('channels', {
      icon: 'list',
      columns: (platform) => COLUMNS[platform],
      rows: () => B.open()?.channels || [],
      sort: (platform) => ({ key: platform === 'discord' ? 'category' : 'name', dir: 1 }),
      empty: 'The channels show when the bot is connected.',
      adder,
      buttons: buttonsFor,
      under: () => 'Channels',
      more: ({ why }) => (why ? `<p class="hint">${R.esc(why)}</p>` : ''),
    }),
  };
})();
