// one bot's page: its name with Start and Stop, the pages down the left, and which part of Bots shows
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, svg, get, send, toast, panel, oops } = R;
  const { page, pages } = B;

  // how long Start waits for the bot to be online
  const WAITS = 20;
  const WAIT_FOR = 750;

  const GROUPS = {
    Features: Object.keys(B.FEATURES),
    Server: ['members', 'channels'],
    Bot: ['activity', 'settings'],
  };

  const openId = () => B.address()[0] || '';
  const isOpen = () => Boolean(B.open()) && openId() === B.open().id;
  const isFeature = (key) => Object.hasOwn(B.FEATURES, key);
  const about = (key) => B.FEATURES[key] || pages[key];

  // a bot has the pages of what its platform can do, and only Discord tells who the members are
  function hasPage(key) {
    if (!Object.hasOwn(pages, key)) {
      return false;
    }
    const { can, platform } = B.open();
    return isFeature(key) ? can.includes(key) : key !== 'members' || platform === 'discord';
  }

  function openPage() {
    const key = B.address()[1];
    return hasPage(key) ? key : B.open().features[0] || 'notify';
  }

  const isOn = (key) => !isFeature(key) || B.open().features.includes(key);

  function drawTop() {
    const bot = B.open();
    const isStopped = bot.state === 'off';
    $('bt-title').innerHTML = `
      ${R.backLink('Bots', 'data-bt-back')}
      <div class="bt-h1">
        ${B.picture(bot.platform)}
        <h1>${esc(bot.name)}</h1>
        ${B.stateBadge(bot)}
        <span>${bot.platformName} · ${esc(bot.serverName)}</span>
      </div>`;
    $('bt-restart').hidden = !B.mayManage() || isStopped;
    $('bt-power').hidden = !B.mayManage();
    $('bt-power').innerHTML = isStopped ? `${svg('play')}Start` : `${svg('power')}Stop`;
  }

  function link(key) {
    const isCurrent = key === openPage();
    return `
      <a href="#bots/${esc(B.open().id)}/${key}"${isCurrent ? ' aria-current="page"' : ''}>
        ${svg(about(key).icon)}
        <span>${about(key).name}</span>
        ${isOn(key) ? '' : '<small>Off</small>'}
      </a>`;
  }

  function drawLinks() {
    const { place } = B.PLATFORMS[B.open().platform];
    const names = { Server: place };
    $('bt-nav').innerHTML = Object.entries(GROUPS).map(([group, keys]) => `
      <p class="rail-label">${names[group] || group}</p>
      ${keys.filter(hasPage).map(link).join('')}`).join('');
  }

  function heading(key) {
    const { name, about: text } = about(key);
    const { problem } = B.open();
    return `
      <div class="bt-sh">
        <div>
          <h2>${name}</h2>
          ${text ? `<p>${text}</p>` : ''}
        </div>
        ${isFeature(key) ? B.onOff(`data-bt-feature="${key}"`, isOn(key), name) : ''}
      </div>
      ${problem && key !== 'settings' ? `<p class="hint problem">${esc(problem)}</p>` : ''}`;
  }

  function turnedOff(key) {
    const { name } = about(key);
    return `<p class="bt-off">${name} ${name.endsWith('s') ? 'are' : 'is'} turned off for this bot.</p>`;
  }

  // what was typed is only kept for the page it was typed on
  function forgetTyped(except) {
    for (const [key, one] of Object.entries(pages)) {
      if (key !== except) {
        one.forget?.();
      }
    }
  }

  function draw() {
    if (!isOpen()) {
      return;
    }

    const key = openPage();
    const body = $('bt-body');
    forgetTyped(key);
    drawTop();
    drawLinks();
    body.innerHTML = heading(key);
    if (!isOn(key)) {
      body.insertAdjacentHTML('beforeend', turnedOff(key));
      return;
    }
    pages[key].draw(body);
  }

  // waits on the bot until it is online, or says why it is not
  async function untilConnected(id) {
    for (let turn = 0; turn < WAITS; turn += 1) {
      const read = await get(B.pathOf(id));
      if (B.open()?.id !== id) {
        return false;
      }
      B.take(read);
      if (read.state !== 'connecting') {
        break;
      }
      await new Promise((done) => {
        setTimeout(done, WAIT_FOR);
      });
    }
    return true;
  }

  function sayPower(done) {
    const { name, state, problem } = B.open();
    if (state === 'failed') {
      toast(`${name} could not sign in.`, problem, { tone: 'warn' });
    } else if (state === 'connecting') {
      toast(`${name} is still connecting.`, 'It keeps trying by itself.', { tone: 'warn' });
    } else {
      toast(`${name} ${done}.`, state === 'online' ? 'It is online.' : '');
    }
  }

  async function power(rest, body, doing, done) {
    const { id, name } = B.open();
    R.busy($('bt-one'), `${doing} ${name}`);
    try {
      await send(B.pathOf(id, rest), body);
      if (await untilConnected(id)) {
        sayPower(done);
      }
    } catch (error) {
      B.failed(error);
    } finally {
      R.busy($('bt-one'), '');
      await B.load();
      draw();
    }
  }

  $('bt-power').addEventListener('click', () => {
    if (B.open().state === 'off') {
      power('/power', { on: true }, 'Starting', 'started');
    } else {
      power('/power', { on: false }, 'Stopping', 'stopped');
    }
  });
  $('bt-restart').addEventListener('click', () => power('/restart', {}, 'Restarting', 'restarted'));

  page.addEventListener('change', ({ target }) => {
    const { btFeature } = target.dataset;
    if (btFeature) {
      const { name } = B.FEATURES[btFeature];
      B.change('/feature', { feature: btFeature, on: target.checked }, `${name} turned ${target.checked ? 'on' : 'off'}.`);
    }
  });
  page.addEventListener('click', ({ target }) => {
    const back = target.closest('[data-bt-back]');
    if (back) {
      location.hash = back.dataset.btBack || '#bots';
    }
  });

  function leave() {
    B.list.leave();
    Object.values(pages).forEach((one) => one.leave?.());
    if (panel.owner.startsWith('bot-')) {
      panel.close();
    }
  }

  async function open(id) {
    B.take(null);
    forgetTyped();
    $('bt-title').innerHTML = '';
    $('bt-nav').innerHTML = '';
    R.skeleton($('bt-body'), 'rows', 6);
    try {
      if (!B.all()) {
        await B.load();
      }
      const read = await get(B.pathOf(id));
      if (openId() === id) {
        B.take(read);
        draw();
      }
    } catch (error) {
      if (openId() === id) {
        oops(error);
        location.hash = '#bots';
      }
    }
  }

  document.addEventListener('rabbidlab:show', ({ detail }) => {
    if (detail[0] !== 'bots') {
      return;
    }

    const id = openId();
    $('bt-list-view').hidden = Boolean(id);
    $('bt-make').hidden = id !== 'new';
    $('bt-one').hidden = !id || id === 'new';
    leave();

    if (!id) {
      B.list.draw();
      B.load();
    } else if (id === 'new') {
      B.add.open();
    } else if (B.open()?.id === id) {
      draw();
      live.now();
    } else {
      open(id);
    }
  });

  const TYPED = 'input:not([type="checkbox"]), textarea, select, [contenteditable="true"]';
  const isTyping = () => $('bt-body').contains(document.activeElement) && document.activeElement.matches(TYPED);

  const live = R.live({
    page: () => !['', 'new'].includes(openId()),
    every: 10000,
    read: () => get(B.pathOf(openId())),
    now: B.open,
    draw: (read) => {
      if (B.open()?.id === read.id) {
        B.take(read);
        draw();
      }
    },
    // nothing is drawn over what somebody is writing
    hold: () => isTyping() || Object.values(pages).some((one) => one.isWriting?.()),
    // not the whole body, or a text box with words in it holds it for ever
    areas: () => [...$('bt-body').querySelectorAll('.table')],
  });

  B.draw = draw;
})();
