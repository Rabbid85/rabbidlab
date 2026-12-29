// Which channel hears about what (Bots.Tell.cs): a bot's Notifications page, and the same list while a bot is added.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, toast } = R;
  const { page, open: openBot, events, change, channelPick, channelName } = R.bots;

  const OWN = 'bot'; // in place of an event: everything the bot does itself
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

  const isOwn = (event) => event.id in OWN_ICON;
  const eventsOf = (platform) => events().filter((event) => platform === 'discord' || !event.onlyDiscord);
  const ownOf = (platform) => eventsOf(platform).filter(isOwn);

  // --- The list ---
  const row = (id, name, icon, select, isOn) => `
    <div class="bt-nr${isOn ? ' on' : ''}">
      <span>${icon}<b>${esc(name)}</b></span>
      <div class="ds-r">${select(`data-bt-tell="${id}" aria-label="Channel for ${esc(name)}"`)}</div>
    </div>`;

  const list = ({ platform, tell }, channels, canMake = false) => {
    const makes = canMake && platform === 'discord' && channels ? '<option value="new">New channel</option>' : '';
    const pick = (value, extra) => (attributes) => channelPick(attributes, value, 'Not sent', channels, extra);

    const eventRow = (event) => {
      const icon = svg(OWN_ICON[event.id] || GROUP_ICON[event.group]);
      return row(event.id, event.name, icon, pick(tell[event.id], isOwn(event) ? makes : ''), !!tell[event.id]);
    };
    const allRow = () => {
      const chosen = [...new Set(ownOf(platform).map((event) => tell[event.id]))];
      const isMixed = chosen.length > 1;
      const mixed = isMixed ? `<option value="${MIXED}" selected>Different channels</option>` : '';
      return row(OWN, 'All of these', '', pick(isMixed ? '' : chosen[0], mixed + makes), true);
    };

    const groups = Object.entries(Object.groupBy(eventsOf(platform), (event) => event.group));
    return groups.map(([group, those]) => `
      <h4 class="bt-g">${group}</h4>
      ${isOwn(those[0]) ? allRow() : ''}
      ${those.map(eventRow).join('')}`).join('');
  };

  // A bot that is still being added: kept until Add bot.
  const put = ({ platform, tell }, id, channel) => {
    if (channel === MIXED) return;
    const ids = id === OWN ? ownOf(platform).map((event) => event.id) : [id];
    ids.forEach((one) => {
      if (channel) tell[one] = channel;
      else delete tell[one];
    });
  };

  // --- A bot that is there ---
  const save = async (id, select) => {
    const channel = select.value;
    if (channel === MIXED) return;

    const where = select.selectedOptions[0].textContent;
    const saved = await change('/tell', { event: id, channel });
    if (!saved) return;

    const first = id === OWN ? ownOf(openBot().platform)[0].id : id;
    if (channel === 'new') {
      toast('Channel made.', `The bot made #${channelName(openBot().tell[first])}. Only administrators can see it.`);
      return;
    }
    if (id === OWN) {
      toast('Saved.', channel ? `Everything the bot does is posted in ${where}.` : 'Nothing the bot does is posted.');
      return;
    }
    const { name } = events().find((event) => event.id === id);
    toast('Saved.', `${name}: ${channel ? `posted in ${where}` : 'not sent'}.`);
  };

  page.addEventListener('change', (e) => {
    const { btTell } = e.target.dataset;
    if (btTell && e.target.closest('#bt-body')) save(btTell, e.target);
  });

  R.bots.pages.notify = { list, put };
})();
