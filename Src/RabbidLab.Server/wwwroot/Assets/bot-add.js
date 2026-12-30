// Add bot: which bot, then its setup. A Discord bot is connected by its token and then waits to join a server
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, svg, send, say, toast, settingRow, formPart } = R;
  const { PLATFORMS } = B;

  const root = $('bt-make');
  const DISCORD_APPS = 'https://discord.com/developers/applications?new_application=true';
  const LOOK_AGAIN = 4000; // a server it joins shows a few seconds later
  const SHORTEST_TOKEN = 40;

  let made = null; // the bot that is being added

  const isShown = () => B.address()[0] === 'new';
  const problem = (text) => say('bt-new-problem', text);

  // a Teams channel counts once it has both a name and an address
  const hooks = () => made.hooks.filter(({ name, url }) => name.trim() && url.trim());
  const hookNames = () => hooks().map(({ name }) => name.trim());

  function channels() {
    return made.platform === 'teams'
      ? hookNames().map((name) => ({ id: name, name }))
      : made.found?.servers.find(({ id }) => id === made.server)?.channels;
  }

  function isReady() {
    return Boolean(made.platform === 'teams' ? hooks().length && made.name.trim() : channels());
  }

  function top(back, title, buttons = '') {
    return `
      <header class="jb-ehead">
        <div class="jb-etitle">${R.backLink(back.name, `data-bt-back="${back.hash}"`)}${title}</div>
        <div class="jb-ebtns"><button type="button" data-bt-back>Cancel</button>${buttons}</div>
      </header>`;
  }

  function drawWhich() {
    const choices = Object.entries(PLATFORMS).map(([platform, { name, about }]) => `
      <a href="#bots/new/${platform}">
        ${B.picture(platform)}
        <span><b>${name}</b><small>${about}</small></span>
        ${svg('chevron-down')}
      </a>`);
    root.innerHTML = top({ name: 'Bots', hash: '#bots' }, '<h1>Add bot</h1>')
      + formPart('', 'Which bot', `<div class="bt-which">${choices.join('')}</div>`);
  }

  function linkButton(address, label, { isMain = false, attributes = '' } = {}) {
    return `
      <a class="button small${isMain ? ' primary' : ''}" href="${esc(address)}" target="_blank" rel="noopener" ${attributes}>
        ${label}
      </a>`;
  }

  const tokenBox = (example) => `
    <input type="password" id="bt-token" placeholder="${example}" autocomplete="off" spellcheck="false">`;

  function askDiscord() {
    const create = 'In the Developer Portal, select New Application. Give it the name the bot should have in Discord.';
    const copy = 'Open Bot in the menu of the application, then select Reset Token and Copy. Nothing else has to be set there.';
    const note = 'If you already have a bot, paste its token. A bot can only run in one place, so stop it anywhere else first.';
    return `
      <div>
        ${settingRow('Create the application', create, linkButton(DISCORD_APPS, 'Open Developer Portal'))}
        ${settingRow('Copy its token', copy, '')}
      </div>
      ${B.field('Bot token', tokenBox('Paste it here'), note)}`;
  }

  function askSlack() {
    const note = 'In the Slack app, under OAuth &amp; Permissions, add the bot scopes chat:write, channels:read and groups:read, '
      + 'install the app, then copy the Bot User OAuth Token. Invite the bot to each channel it posts in.';
    return B.field('Bot token', tokenBox('xoxb-…'), note);
  }

  function hookRow({ name, url }, index) {
    const remove = `<button type="button" class="bt-x" data-bt-hook-del aria-label="Remove">${svg('x')}</button>`;
    return `
      <div data-bt-row-hook="${index}">
        <input data-bt-h="name" maxlength="80" value="${esc(name)}" placeholder="General" aria-label="Channel" autocomplete="off">
        <input data-bt-h="url" maxlength="500" value="${esc(url)}" placeholder="https://" aria-label="Webhook address"
          autocomplete="off" spellcheck="false">
        ${made.hooks.length > 1 ? remove : '<i></i>'}
      </div>`;
  }

  function askTeams() {
    const name = `<input data-bt-name maxlength="80" value="${esc(made.name)}" autocomplete="off">`;
    const test = `data-bt-test${hooks().length ? '' : ' disabled'}`;
    return `
      ${B.field('Name', name)}
      <div class="bt-hooks">
        <p><span>Channel</span><span>Webhook address</span></p>
        ${made.hooks.map(hookRow).join('')}
      </div>
      <p class="bt-say">
        In Teams, open the channel's menu, select Workflows, and add one that posts when it receives a webhook request.
        It gives you the address.
      </p>
      <div class="bt-acts">
        ${B.button('data-bt-hook-more', 'plus', 'Add a channel')}
        ${B.button(test, 'message', 'Send a test post')}
      </div>`;
  }

  const ASK = { discord: askDiscord, slack: askSlack, teams: askTeams };

  function inviteRow({ servers, invite }) {
    const oneServer = servers.length ? 'A bot works in one server here. ' : '';
    const how = 'Discord opens in a new tab. Select the server, then Authorize. You need the Manage Server permission there.';
    const button = linkButton(invite, 'Add to a server', { isMain: !servers.length, attributes: 'data-bt-invite' });
    return `<div>${settingRow(servers.length ? 'Use a different server' : 'Add it to your server', oneServer + how, button)}</div>`;
  }

  function connected() {
    const { name, servers } = made.found;
    const where = servers.length === 1 ? ` · ${esc(servers[0].name)}` : '';
    const choices = servers.map((server) => [server.id, server.name]);
    return `
      <div class="bt-found">
        ${B.picture(made.platform)}
        <div><b>${esc(name)}</b><small>${PLATFORMS[made.platform].name}${where}</small></div>
        ${servers.length ? R.badge('Connected', 'green') : ''}
        <span class="grow"></span>
        ${B.button('data-bt-again', '', 'Change')}
      </div>
      ${servers.length > 1 ? B.field('Server', `<select id="bt-server">${R.options(choices, made.server)}</select>`) : ''}
      ${made.platform === 'discord' ? inviteRow(made.found) : ''}
      ${made.isWaiting ? `<p class="bt-say">Waiting for ${esc(name)} to join. This page continues by itself.</p>` : ''}`;
  }

  function draw() {
    if (!made) {
      drawWhich();
      return;
    }

    const lock = isReady() ? '' : ' disabled';
    const title = `
      <div class="bt-h1">${B.picture(made.platform)}<h1>Set up a ${PLATFORMS[made.platform].name} bot</h1></div>`;
    const buttons = `
      <button type="button" data-bt-add="more"${lock}>Add and set up another</button>
      <button type="button" class="primary" data-bt-add="one"${lock}>Add bot</button>`;
    root.innerHTML = `
      ${top({ name: 'Add bot', hash: '#bots/new' }, title, buttons)}
      ${formPart('', 'Connection', `
        ${made.found ? connected() : ASK[made.platform]()}
        <p class="hint problem" id="bt-new-problem" role="alert" hidden></p>`)}
      ${isReady() ? formPart('', 'Notifications', '<div id="bt-new-tell"></div>') : ''}`;
    drawTell();
  }

  function drawTell() {
    if (isReady()) {
      $('bt-new-tell').innerHTML = B.notify.listOf(made, channels());
    }
  }

  function takeFound(bot, found, server) {
    Object.assign(bot, { found, server, tell: {}, isWaiting: false });
    draw();
  }

  async function check(token) {
    const bot = made;
    const box = root.querySelector('.jb-part');
    const isCurrent = () => made === bot && bot.token === token;
    bot.token = token;
    problem('');
    R.busy(box, 'Connecting', `Asking ${PLATFORMS[bot.platform].name} about this token…`);
    try {
      const found = await send('/api/bots/check', { platform: bot.platform, token });
      if (!isCurrent()) {
        return;
      }
      takeFound(bot, found, found.servers[0]?.id);
      if (!found.servers.length) {
        wait();
      }
    } catch (error) {
      if (isCurrent()) {
        problem(error.message);
      }
    } finally {
      if (isCurrent()) {
        R.busy(box, '');
      }
    }
  }

  // looks for a server it was not in before, until it joins one or the page is left
  async function look(bot) {
    clearTimeout(bot.timer);
    const isWaiting = () => made === bot && bot.isWaiting && isShown();
    if (!isWaiting() || document.hidden) {
      return;
    }

    try {
      const found = await send('/api/bots/check', { platform: bot.platform, token: bot.token });
      if (!isWaiting()) {
        return;
      }
      problem('');
      const joined = found.servers.find(({ id }) => !bot.found.servers.some((server) => server.id === id));
      if (joined) {
        takeFound(bot, found, joined.id);
        return;
      }
    } catch (error) {
      if (!isWaiting()) {
        return;
      }
      problem(error.message);
    }
    lookSoon(bot);
  }

  function lookSoon(bot) {
    clearTimeout(bot.timer);
    bot.timer = setTimeout(look, LOOK_AGAIN, bot);
  }

  function wait() {
    if (!made.isWaiting) {
      made.isWaiting = true;
      draw();
    }
    lookSoon(made);
  }

  document.addEventListener('visibilitychange', () => {
    if (!document.hidden && made?.isWaiting) {
      look(made);
    }
  });

  // a channel that is gone gets no notifications
  function drawHooks() {
    const names = hookNames();
    for (const [event, channel] of Object.entries(made.tell)) {
      if (!names.includes(channel)) {
        delete made.tell[event];
      }
    }
    draw();
  }

  // draws again only when a channel or Add bot changes, and the cursor stays where it was
  function takeTyped(input) {
    const shape = () => JSON.stringify([hookNames(), Boolean(made.name.trim())]);
    const before = shape();
    const row = input.closest('[data-bt-row-hook]')?.dataset.btRowHook;
    if (row === undefined) {
      made.name = input.value;
    } else {
      made.hooks[row][input.dataset.btH] = input.value;
    }
    if (shape() === before) {
      return;
    }

    const spot = input.selectionStart;
    const same = row === undefined ? '[data-bt-name]' : `[data-bt-row-hook="${row}"] [data-bt-h="${input.dataset.btH}"]`;
    drawHooks();
    const box = root.querySelector(same);
    box.focus();
    box.setSelectionRange(spot, spot);
  }

  function addHook() {
    made.hooks.push({ name: '', url: '' });
    draw();
    root.querySelector(`[data-bt-row-hook="${made.hooks.length - 1}"] input`).focus();
  }

  function test(button) {
    B.submit(button, 'Sending', 'bt-new-problem', async () => {
      const { sent } = await send('/api/bots/test', { platform: 'teams', hooks: made.hooks });
      toast('Test post sent.', `Look in ${sent}.`);
    });
  }

  async function add(button) {
    const bot = made;
    if (bot.isAdding) {
      return;
    }

    bot.isAdding = true;
    const { platform, token, server, name, tell } = bot;
    const signIn = platform === 'teams' ? { name, hooks: bot.hooks } : { token, server };
    await B.submit(button, 'Adding', 'bt-new-problem', async () => {
      const added = await send('/api/bots', { platform, ...signIn, tell });
      await B.load();
      toast(`${added.name} was added.`, `It ${platform === 'teams' ? 'posts' : 'works'} in ${added.serverName}.`);
      // somebody can have left the page by now
      if (made !== bot || !isShown()) {
        return;
      }
      if (button.dataset.btAdd === 'more') {
        start(platform);
      } else {
        made = null;
        location.hash = `#bots/${added.id}`;
      }
    });
    bot.isAdding = false;
  }

  function start(platform) {
    const isKnown = Object.hasOwn(PLATFORMS, platform || '');
    made = isKnown ? { platform, token: '', name: 'Teams', hooks: [{ name: '', url: '' }], found: null, server: '', tell: {} } : null;
    draw();
    root.querySelector('.jb-part input')?.focus();
  }

  async function open() {
    if (!B.all()) {
      await B.load();
    }
    if (!isShown()) {
      return;
    }
    if (B.mayManage()) {
      start(B.address()[1]);
    } else {
      location.hash = '#bots';
    }
  }

  root.addEventListener('input', ({ target }) => {
    if (!made) {
      return;
    }

    if (target.matches('[data-bt-name], [data-bt-h]')) {
      takeTyped(target);
    } else if (target.id === 'bt-token' && target.value.trim().length > SHORTEST_TOKEN) {
      check(target.value.trim());
    }
  });

  root.addEventListener('change', ({ target }) => {
    if (target.id === 'bt-server') {
      made.server = target.value;
      made.tell = {};
      draw();
      return;
    }

    const { btTell } = target.dataset;
    if (btTell) {
      B.notify.put(made, btTell, target.value);
      drawTell();
      root.querySelector(`[data-bt-tell="${btTell}"]`).focus();
    }
  });

  root.addEventListener('click', ({ target }) => {
    const button = target.closest('button, a');
    if (!button || !made) {
      return;
    }

    const { btAgain, btInvite, btHookMore, btHookDel, btTest, btAdd } = button.dataset;
    if (btAgain !== undefined) {
      start(made.platform);
    } else if (btInvite !== undefined) {
      // the browser follows the link first
      setTimeout(() => made && wait());
    } else if (btHookMore !== undefined) {
      addHook();
    } else if (btHookDel !== undefined) {
      made.hooks.splice(button.closest('[data-bt-row-hook]').dataset.btRowHook, 1);
      drawHooks();
    } else if (btTest !== undefined) {
      test(button);
    } else if (btAdd) {
      add(button);
    }
  });

  B.add = { open };
})();
