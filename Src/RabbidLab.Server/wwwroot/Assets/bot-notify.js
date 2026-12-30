// which channel hears about what: a bot's Notifications page, and the same list while a bot is added
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { esc, svg, toast } = R;

  // in place of an event: everything the bot does itself
  const OWN = 'bot';
  const MIXED = 'mixed';
  const GROUP_ICON = { Jobs: 'history', Workflows: 'org', Alerts: 'alert', Devices: 'devices' };
  const OWN_ICON = {
    'bot.honeypot': 'shield',
    'bot.moderated': 'user-off',
    'bot.cleared': 'trash',
    'bot.agreed': 'user-check',
    'bot.changed': 'edit',
    'bot.problem': 'alert',
  };

  const isOwn = (event) => Object.hasOwn(OWN_ICON, event.id);
  const eventsOf = (platform) => B.events().filter((event) => platform === 'discord' || !event.onlyDiscord);
  const ownOf = (platform) => eventsOf(platform).filter(isOwn);

  function row(id, name, icon, pick) {
    return `
      <div class="bt-nr${pick.isOn ? ' on' : ''}">
        <span>${icon}<b>${esc(name)}</b></span>
        <div class="ds-r">
          ${B.channelPick({ ...pick, attributes: `data-bt-tell="${id}" aria-label="Channel for ${esc(name)}"`, none: 'Not sent' })}
        </div>
      </div>`;
  }

  // canMake: the bot is connected, so it can make a channel for it
  function listOf({ platform, tell }, channels, canMake = false) {
    const mark = platform === 'teams' ? '' : '#';
    const makes = canMake && platform === 'discord' && channels ? '<option value="new">New channel</option>' : '';

    function eventRow(event) {
      const icon = svg(OWN_ICON[event.id] || GROUP_ICON[event.group]);
      const value = tell[event.id];
      return row(event.id, event.name, icon, { value, channels, mark, first: isOwn(event) ? makes : '', isOn: Boolean(value) });
    }

    function allRow() {
      const chosen = [...new Set(ownOf(platform).map((event) => tell[event.id]))];
      const isMixed = chosen.length > 1;
      const mixed = isMixed ? `<option value="${MIXED}" selected>Different channels</option>` : '';
      return row(OWN, 'All of these', '', { value: isMixed ? '' : chosen[0], channels, mark, first: mixed + makes, isOn: true });
    }

    const groups = Object.entries(Object.groupBy(eventsOf(platform), (event) => event.group));
    return groups.map(([group, events]) => `
      <h4 class="bt-g">${group}</h4>
      ${isOwn(events[0]) ? allRow() : ''}
      ${events.map(eventRow).join('')}`).join('');
  }

  // for a bot that is still being added, it is kept until Add bot
  function put({ platform, tell }, id, channel) {
    if (channel === MIXED) {
      return;
    }

    const ids = id === OWN ? ownOf(platform).map((event) => event.id) : [id];
    for (const one of ids) {
      if (channel) {
        tell[one] = channel;
      } else {
        delete tell[one];
      }
    }
  }

  function saySaved(id, channel, where) {
    if (channel === 'new') {
      const first = id === OWN ? ownOf(B.open().platform)[0].id : id;
      const made = B.channelName(B.open().tell[first]);
      toast('Channel made.', `The bot made #${made}. Only administrators can see it.`);
    } else if (id === OWN) {
      toast('Saved.', channel ? `Everything the bot does is posted in ${where}.` : 'Nothing the bot does is posted.');
    } else {
      const { name } = B.events().find((event) => event.id === id);
      toast('Saved.', `${name}: ${channel ? `posted in ${where}` : 'not sent'}.`);
    }
  }

  B.page.addEventListener('change', async ({ target }) => {
    const { btTell } = target.dataset;
    if (!btTell || !target.closest('#bt-body') || target.value === MIXED) {
      return;
    }

    const channel = target.value;
    const where = target.selectedOptions[0].textContent;
    if (await B.change('/tell', { event: btTell, channel })) {
      saySaved(btTell, channel, where);
    }
  });

  function draw(body) {
    body.insertAdjacentHTML('beforeend', `
      <section class="ds-sec">${listOf(B.open(), B.open().channels, true)}</section>
      <p class="bt-say">Alerts follow the same rules and quiet hours as everywhere else in Rabbid Lab.</p>`);
  }

  B.pages.notify = { draw };
  B.notify = { listOf, put };
})();
