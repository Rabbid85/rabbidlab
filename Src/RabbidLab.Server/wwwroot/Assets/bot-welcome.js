// A bot's Welcome page (BotWelcome.cs): the messages at the left, and the channels as Discord shows them at the right.
// bots.js draws it as one of a bot's pages.
(() => {
  const R = window.RabbidLab;
  const { esc, svg, toast } = R;
  const { page, open: openBot, may, lock, change, redraw, channelPick, channelName, select, cell, onoff, face } = R.bots;

  // Each message: its heading, what a toast says about it, and who it is about in the preview.
  const KIND = {
    join: ['Someone joins', 'someone joins', 'Riley'],
    agree: ['Someone agrees to the rules', 'someone agrees to the rules', 'Riley'],
    leave: ['Someone leaves', 'someone leaves', 'Jordan'],
    kick: ['Someone is kicked or banned', 'someone is kicked or banned', 'Casey'],
    boost: ['Someone boosts the server', 'someone boosts the server', 'Sam'],
  };
  const TYPERS = [['admins', 'Only admins'], ['staff', 'Admins and moderators'], ['all', 'Everyone']];
  const TYPERS_ARE = {
    admins: 'Roles that can ban members or manage the server.',
    staff: 'Roles that can ban, kick or time out members, manage messages or manage the server.',
    all: 'Everyone who can see the channel.',
  };
  const WRITERS = { discord: 'Discord', bot: 'The bot', you: 'You' };
  const WORDS = [['{member}', 'Member’s name'], ['{server}', 'Server name'], ['{number}', 'Number of members']];
  const GONE = ['leave', 'kick'];

  let opened = 'join'; // the message whose boxes show
  let arrived = ''; // the message that was just turned on
  let typed = {}; // the text of each message that is not saved

  const welcome = () => openBot().welcome;
  const messageOf = (kind) => welcome().messages.find((m) => m.kind === kind);
  const channelOf = (message) => message.channel || welcome().channel;
  const wordsOf = (message) => {
    const saved = message.by === 'you' ? message.text : message.example;
    return typed[message.kind] ?? saved;
  };

  // --- The left half: the channel, and a line for each message ---
  const field = (label, inner, note) => `<div class="bt-f"><span>${label}</span><div>${inner}</div><small>${note}</small></div>`;

  const canSave = (message) => !!typed[message.kind];

  const textBox = (message) => {
    const save = `<button type="button" class="small primary" data-bw-save${canSave(message) ? '' : ' disabled'}>Save</button>`;
    const adders = WORDS.map(([word, name]) => `
      <button type="button" class="small" data-bw-add="${word}">${svg('plus')}${name}</button>`).join('');
    return `
      <div class="bt-f bw-text" data-bw-text="${message.kind}">
        <span>Message</span>
        ${R.chattext.box(wordsOf(message), 'Message', !may(), may() ? save : '')}
        ${may() ? `<p class="bw-add"><small>Add to the message:</small>${adders}</p>` : ''}
      </div>`;
  };

  const noteOf = (message) => {
    if (message.by === 'discord') return 'Discord writes a different one each time, in the channel above.';
    const instead = message.native ? ', in place of Discord’s own' : '';
    return `${message.by === 'bot' ? 'A different message' : 'The same message'} each time${instead}.`;
  };

  const boxes = (message) => {
    const writers = Object.entries(WRITERS).filter(([by]) => by !== 'discord' || message.native);
    const others = openBot().channels?.filter((c) => c.id !== welcome().channel);
    const main = `#${esc(channelName(welcome().channel) || 'deleted-channel')}`;
    const attr = `data-bw-channel="${message.kind}" aria-label="Posted in"`;
    const place = message.by === 'discord' ? '' : cell('Posted in', channelPick(attr, message.channel, main, others));
    return `
      <div class="bw-boxes">
        ${field('Written by', select(`data-bw-by="${message.kind}"`, message.by, writers, 'Written by'), noteOf(message))}
        ${place}
        ${message.by === 'you' ? textBox(message) : ''}
      </div>`;
  };

  const line = (message) => {
    const [name] = KIND[message.kind];
    const isOpen = message.on && opened === message.kind;
    const heading = message.on
      ? `<button type="button" data-bw-open="${message.kind}" aria-expanded="${isOpen}">${svg('chevron-down')}<b>${name}</b></button>`
      : `<span><b>${name}</b></span>`;
    return `
      <div class="bw-line">
        <div class="bw-head">${heading}${onoff(`data-bw-on="${message.kind}"`, message.on, name)}</div>
        ${isOpen ? boxes(message) : ''}
      </div>`;
  };

  const form = () => {
    const { channel, typers, messages } = welcome();
    const add = '<option value="new">New channel</option>';
    const pick = channelPick('data-bw-main aria-label="Channel"', channel, '', openBot().channels, add);
    const whoCan = select('data-bw-typers', typers, TYPERS, 'Who can type there');
    const who = channel ? field('Who can type there', whoCan, TYPERS_ARE[typers]) : '';
    const lines = `<div class="bw-lines">${messages.map(line).join('')}</div>`;
    const first = '<p class="bt-say">Select a channel to choose what is posted in it.</p>';
    return `
      <div class="bw-top">${cell('Channel', pick)}${who}</div>
      ${channel ? lines : first}`;
  };

  // --- The right half: Discord ---
  const shown = (message) => {
    const name = KIND[message.kind][2];
    const member = GONE.includes(message.kind) ? `<b>${name}</b>` : `<span class="bw-at">@${name}</span>`;
    return R.chattext.html(wordsOf(message))
      .replaceAll('{member}', member)
      .replaceAll('{server}', () => esc(openBot().serverName))
      .replaceAll('{number}', openBot().welcome.members);
  };

  const post = (message) => {
    const isNew = arrived === message.kind ? ' in' : '';
    if (message.by === 'discord') {
      const isJoin = message.kind === 'join';      const says = isJoin ? `<b>${KIND.join[2]}</b> joined the party.` : `<b>${KIND.boost[2]}</b> just boosted the server!`;
      return `<p class="bw-own bw-${message.kind}${isNew}">${svg(isJoin ? 'right' : 'star')}<span>${says}</span></p>`;
    }
    return `
      <div class="bt-msg${isNew}">
        ${face()}
        <div>
          <p class="bt-by"><b>${esc(openBot().name)}</b><i>APP</i></p>
          <div class="cht-text" data-bw-says="${message.kind}">${shown(message)}</div>
        </div>
      </div>`;
  };

  const discord = () => {
    const on = welcome().messages.filter((m) => m.on);
    const channels = [...new Set([welcome().channel, ...on.map(channelOf)])].filter(Boolean);
    return channels.map((channel) => {
      const posts = on.filter((m) => channelOf(m) === channel).map(post).join('');
      const name = esc(channelName(channel) || 'deleted-channel');
      return `
        <section>
          <h4><i>#</i>${name}</h4>
          ${posts || '<em>Nothing is posted here.</em>'}
        </section>`;
    }).join('');
  };

  // --- Saving ---
  const save = async (message, changes, text) => {
    const { kind, on, by, channel } = message;
    const written = typed[kind];
    if (changes.channel === undefined) delete typed[kind]; // another channel leaves the text as it is
    const saved = await change(`/welcome/${kind}`, { on, by, channel, text: message.text, ...changes }, 'Saved.', text);
    if (!saved && written !== undefined) {
      typed[kind] = written; // what was refused can be corrected
      redraw();
    }
    return saved;
  };

  const turn = async (message, on) => {
    const [, about] = KIND[message.kind];
    const where = `#${channelName(channelOf(message)) || ''}`;
    const says = on ? `A message is posted in ${where} when ${about}.` : `Nothing is posted when ${about}.`;
    const before = opened;
    opened = on ? message.kind : opened;
    arrived = on ? message.kind : '';
    const saved = await save(message, { on }, says);
    arrived = '';
    if (saved) return;
    opened = before;
    redraw();
  };

  const toEnd = (box) => {
    box.focus({ preventScroll: true });
    getSelection().selectAllChildren(box);
    getSelection().collapseToEnd();
  };

  // Yours starts from what the bot would say.
  const setWriter = async (message, by) => {
    const text = message.text || message.example;
    const saved = await save(message, { by, text }, by === 'discord' ? 'Discord writes it again.' : noteOf({ ...message, by }));
    if (!saved || by !== 'you') return;
    const box = page.querySelector(`[data-bw-text="${message.kind}"] .cht-box`);
    if (!box) return;
    toEnd(box);
    box.closest('.bw-text').scrollIntoView({ block: 'nearest' });
  };

  const setChannel = async (channel) => {
    const isNew = channel === 'new';
    const saved = await change('/welcome', { channel });
    if (!saved) return;
    const name = channelName(welcome().channel);
    if (isNew) toast('Channel made.', `The bot made #${name}. Only admins can type in it.`);
    else toast('Saved.', `The messages are posted in #${name}.`);
  };

  const write = (root) => {
    const message = messageOf(root.dataset.bwText);
    const text = R.chattext.read(root.querySelector('.cht'));
    typed[message.kind] = text;
    if (text === message.text) delete typed[message.kind];
    root.querySelector('[data-bw-save]').disabled = !canSave(message);
    page.querySelector(`[data-bw-says="${message.kind}"]`).innerHTML = shown(message);
  };

  const addWord = (root, word) => {
    const box = root.querySelector('.cht-box');
    if (document.activeElement !== box) toEnd(box);
    document.execCommand('insertText', false, word);
    write(root);
  };

  // --- What is clicked and typed ---
  page.addEventListener('mousedown', (e) => {
    if (e.target.closest('[data-bw-add]')) e.preventDefault(); // the cursor stays in the message
  });
  page.addEventListener('click', (e) => {
    const heading = e.target.closest('[data-bw-open]');
    if (heading) {
      const { bwOpen } = heading.dataset;
      opened = opened === bwOpen ? '' : bwOpen;
      redraw();
      return;
    }
    const root = e.target.closest('[data-bw-text]');
    const word = e.target.closest('[data-bw-add]')?.dataset.bwAdd;
    if (word) addWord(root, word);
    if (e.target.closest('[data-bw-save]')) {
      const { bwText } = root.dataset;
      save(messageOf(bwText), { text: typed[bwText] }, 'The new message is used from now on.');
    }
  });
  page.addEventListener('input', (e) => {
    const root = e.target.closest('[data-bw-text]');
    if (root && e.target.matches('.cht-box')) write(root);
  });
  page.addEventListener('change', (e) => {
    const { bwMain, bwTypers, bwOn, bwBy, bwChannel } = e.target.dataset;
    const { value } = e.target;
    if (bwMain !== undefined) setChannel(value);
    if (bwTypers !== undefined) change('/welcome', { typers: value }, 'Saved.', `${TYPERS_ARE[value].replace(/\.$/, '')} can type in it.`);
    if (bwOn) turn(messageOf(bwOn), e.target.checked);
    if (bwBy) setWriter(messageOf(bwBy), value);
    if (bwChannel) save(messageOf(bwChannel), { channel: value }, `This message is posted in #${channelName(value || welcome().channel)}.`);
  });

  R.bots.pages.welcome = {
    body: () => `
      <div class="bt-half jb-edit bw-page">
        <section class="bw-form">${form()}</section>
        <section><h3>In Discord</h3><div class="bt-pre bw-discord" tabindex="0">${discord()}</div></section>
      </div>`,
    uses: (channel) => {
      if (!openBot().features.includes('welcome')) return false;
      return channel === welcome().channel || welcome().messages.some((m) => m.on && m.channel === channel);
    },
    isWriting: () => Object.keys(typed).length > 0,
    reset: () => {
      opened = 'join';
      typed = {};
    },
  };
})();
