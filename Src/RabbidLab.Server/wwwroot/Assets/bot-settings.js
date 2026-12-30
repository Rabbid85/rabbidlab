// a bot's Settings page: its token, where it works, and removing it
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, send, sure, toast, settingRow } = R;

  function draw(body) {
    const { platform, problem, serverName, added, by } = B.open();
    const { placeAbout } = B.PLATFORMS[platform];
    const replace = B.mayManage() ? B.button('data-bt-token', '', 'Replace…') : '';
    const token = problem ? esc(problem) : 'Saved encrypted on this server. It is never shown again.';
    const about = 'Its posts stay. What signs it in is deleted from this server.';

    body.insertAdjacentHTML('beforeend', `
      <section class="ds-sec">
        ${platform === 'teams' ? '' : settingRow('Bot token', token, replace)}
        ${settingRow(platform === 'teams' ? 'Posts in' : 'Connected to', placeAbout, `<b>${esc(serverName)}</b>`)}
        ${settingRow('Added by', esc(R.when(added)), `<b>${esc(by)}</b>`)}
        ${B.mayManage() ? settingRow('Remove this bot', about, B.button('data-bt-remove', '', 'Remove…')) : ''}
      </section>`);
  }

  function askToken() {
    $('bt-tok-new').value = '';
    R.say('bt-tok-problem', '');
    $('bt-tok-dialog').showModal();
  }

  $('bt-tok-cancel').addEventListener('click', () => $('bt-tok-dialog').close());
  $('bt-tok-go').addEventListener('click', () => {
    B.submit($('bt-tok-go'), 'Replacing', 'bt-tok-problem', async () => {
      await send(B.pathOf(B.open().id, '/token'), { token: $('bt-tok-new').value });
      $('bt-tok-dialog').close();
      toast('Token replaced.');
      await B.reload();
    });
  });

  async function remove({ id, name }) {
    try {
      await send(B.pathOf(id, '/delete'));
      toast(`${name} was removed.`);
      B.take(null);
      await B.load();
      location.hash = '#bots';
    } catch (error) {
      R.oops(error);
    }
  }

  function askToRemove() {
    const bot = B.open();
    const agree = bot.rules.agree
      ? ' New members can no longer agree to the rules, so turn off New members must agree first.'
      : '';
    const lead = `Rabbid Lab forgets the bot and its token. Its posts stay in ${bot.serverName}.${agree}`;
    sure(`Remove ${bot.name}?`, lead, 'Remove', () => remove(bot));
  }

  B.page.addEventListener('click', ({ target }) => {
    if (target.closest('[data-bt-token]')) {
      askToken();
    }
    if (target.closest('[data-bt-remove]')) {
      askToRemove();
    }
  });

  B.pages.settings = { icon: 'gear', name: 'Settings', draw };
})();
