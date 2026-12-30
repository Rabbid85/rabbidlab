// a bot's Welcome page: the messages at the left, and the channels as Discord shows them at the right
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { esc, svg, toast } = R;
  const { page } = B;

  // each message: its heading, what a toast says about it, and who it is about in the preview
  const KINDS = {
    join: { name: 'Someone joins', when: 'someone joins', who: 'Riley' },
    agree: { name: 'Someone agrees to the rules', when: 'someone agrees to the rules', who: 'Riley' },
    leave: { name: 'Someone leaves', when: 'someone leaves', who: 'Jordan' },
    kick: { name: 'Someone is kicked or banned', when: 'someone is kicked or banned', who: 'Casey' },
    boost: { name: 'Someone boosts the server', when: 'someone boosts the server', who: 'Sam' },
  };
  // they aren't in the server any more, so Discord can't link to them
  const GONE = ['leave', 'kick'];

  const TYPERS = [['admins', 'Only admins'], ['staff', 'Admins and moderators'], ['all', 'Everyone']];
  const TYPERS_ARE = {
    admins: 'Roles that can ban members or manage the server.',
    staff: 'Roles that can ban, kick or time out members, manage messages or manage the server.',
    all: 'Everyone who can see the channel.',
  };
  const WRITERS = { discord: 'Discord', bot: 'The bot', you: 'You' };
  const WORDS = [['{member}', 'Member’s name'], ['{server}', 'Server name'], ['{number}', 'Number of members']];

  let opened = 'join'; // the message whose boxes show
  let arrived = ''; // the message that was just turned on
  let typed = {}; // the text of each message that isn't saved

  const welcome = () => B.open().welcome;
  const messageOf = (kind) => welcome().messages.find((message) => message.kind === kind);
  const channelOf = (message) => message.channel || welcome().channel;
  const nameOf = (channel) => B.channelName(channel) || 'deleted-channel';

  function wordsOf({ kind, by, text, example }) {
    return typed[kind] ?? (by === 'you' ? text : example);
  }

  function textBox(message) {
    const { kind } = message;
    const save = `
      <button type="button" class="small primary" data-bw-save${typed[kind] ? '' : ' disabled'}>Save</button>`;
    const adders = WORDS.map(([word, name]) => `
      <button type="button" class="small" data-bw-add="${word}">${svg('plus')}${name}</button>`).join('');
    return `
      <div class="bt-f bw-text" data-bw-text="${kind}">
        <span>Message</span>
        ${R.chattext.box(wordsOf(message), 'Message', !B.mayManage(), B.mayManage() ? save : '')}
        ${B.mayManage() ? `<p class="bw-add"><small>Add to the message:</small>${adders}</p>` : ''}
      </div>`;
  }

  function aboutWriter({ by, native }) {
    if (by === 'discord') {
      return 'Discord writes a different one each time, in the channel above.';
    }
    const instead = native ? ', in place of Discord’s own' : '';
    return `${by === 'bot' ? 'A different message' : 'The same message'} each time${instead}.`;
  }

  function placeBox({ kind, channel }) {
    const main = welcome().channel;
    return B.cell('Posted in', B.channelPick({
      attributes: `data-bw-channel="${kind}" aria-label="Posted in"`,
      value: channel,
      channels: B.open().channels?.filter(({ id }) => id !== main),
      none: `#${esc(nameOf(main))}`,
    }));
  }

  function boxes(message) {
    const { kind, by, native } = message;
    const writers = Object.entries(WRITERS).filter(([writer]) => writer !== 'discord' || native);
    const writer = B.select(`data-bw-by="${kind}"`, by, writers, 'Written by');
    return `
      <div class="bw-boxes">
        ${B.cell('Written by', writer, { note: aboutWriter(message) })}
        ${by === 'discord' ? '' : placeBox(message)}
        ${by === 'you' ? textBox(message) : ''}
      </div>`;
  }

  function line(message) {
    const { kind, on } = message;
    const { name } = KINDS[kind];
    const isOpen = on && opened === kind;
    const openable = `
      <button type="button" data-bw-open="${kind}" aria-expanded="${isOpen}">${svg('chevron-down')}<b>${name}</b></button>`;
    return `
      <div class="bw-line">
        <div class="bw-head">
          ${on ? openable : `<span><b>${name}</b></span>`}
          ${B.onOff(`data-bw-on="${kind}"`, on, name)}
        </div>
        ${isOpen ? boxes(message) : ''}
      </div>`;
  }

  function form() {
    const { channel, typers, messages } = welcome();
    const pick = B.channelPick({
      attributes: 'data-bw-main aria-label="Channel"',
      value: channel,
      channels: B.open().channels,
      first: '<option value="new">New channel</option>',
    });
    if (!channel) {
      return `
        <div class="bw-top">${B.cell('Channel', pick)}</div>
        <p class="bt-say">Select a channel to choose what is posted in it.</p>`;
    }

    const whoCan = B.select('data-bw-typers', typers, TYPERS, 'Who can type there');
    return `
      <div class="bw-top">
        ${B.cell('Channel', pick)}
        ${B.cell('Who can type there', whoCan, { note: TYPERS_ARE[typers] })}
      </div>
      <div class="bw-lines">${messages.map(line).join('')}</div>`;
  }

  function shownText(message) {
    const { who } = KINDS[message.kind];
    const member = GONE.includes(message.kind) ? `<b>${who}</b>` : `<span class="bw-at">@${who}</span>`;
    return R.chattext.html(wordsOf(message))
      .replaceAll('{member}', member)
      .replaceAll('{server}', () => esc(B.open().serverName))
      .replaceAll('{number}', welcome().members);
  }

  function discordsOwn(kind, isNew) {
    const isJoin = kind === 'join';
    const says = isJoin
      ? `<b>${KINDS.join.who}</b> joined the party.`
      : `<b>${KINDS.boost.who}</b> just boosted the server!`;
    return `<p class="bw-own bw-${kind}${isNew}">${svg(isJoin ? 'right' : 'star')}<span>${says}</span></p>`;
  }

  function post(message) {
    const { kind, by } = message;
    const isNew = arrived === kind ? ' in' : '';
    if (by === 'discord') {
      return discordsOwn(kind, isNew);
    }
    return `
      <div class="bt-msg${isNew}">
        ${B.face()}
        <div>
          <p class="bt-by"><b>${esc(B.open().name)}</b><i>APP</i></p>
          <div class="cht-text" data-bw-says="${kind}">${shownText(message)}</div>
        </div>
      </div>`;
  }

  function channels() {
    const shown = welcome().messages.filter(({ on }) => on);
    const places = [...new Set([welcome().channel, ...shown.map(channelOf)])].filter(Boolean);
    return places.map((channel) => {
      const posts = shown.filter((message) => channelOf(message) === channel).map(post);
      return `
        <section>
          <h4><i>#</i>${esc(nameOf(channel))}</h4>
          ${posts.join('') || '<em>Nothing is posted here.</em>'}
        </section>`;
    }).join('');
  }

  function draw(body) {
    body.insertAdjacentHTML('beforeend', `
      <div class="bt-half jb-edit bw-page">
        <section class="bw-form">${form()}</section>
        <section>
          <h3>In Discord</h3>
          <div class="bt-pre bw-discord" tabindex="0">${channels()}</div>
        </section>
      </div>`);
  }

  async function save(message, changes, says) {
    const { kind, on, by, channel, text } = message;
    const written = typed[kind];
    // another channel leaves the text as it is
    if (changes.channel === undefined) {
      delete typed[kind];
    }
    const isSaved = await B.change(`/welcome/${kind}`, { on, by, channel, text, ...changes }, 'Saved.', says);

    // what was refused can be corrected
    if (!isSaved && written !== undefined) {
      typed[kind] = written;
      B.draw();
    }
    return isSaved;
  }

  async function turn(message, isOn) {
    const { kind } = message;
    const { when } = KINDS[kind];
    const where = `#${B.channelName(channelOf(message)) || ''}`;
    const before = opened;
    if (isOn) {
      opened = kind;
      arrived = kind;
    }

    const says = isOn ? `A message is posted in ${where} when ${when}.` : `Nothing is posted when ${when}.`;
    const isSaved = await save(message, { on: isOn }, says);
    arrived = '';
    if (!isSaved) {
      opened = before;
      B.draw();
    }
  }

  function goToEnd(box) {
    box.focus({ preventScroll: true });
    getSelection().selectAllChildren(box);
    getSelection().collapseToEnd();
  }

  // yours starts from what the bot would say
  async function saveWriter(message, by) {
    const text = message.text || message.example;
    const says = by === 'discord' ? 'Discord writes it again.' : aboutWriter({ ...message, by });
    const isSaved = await save(message, { by, text }, says);
    const box = page.querySelector(`[data-bw-text="${message.kind}"] .cht-box`);
    if (isSaved && by === 'you' && box) {
      goToEnd(box);
      box.closest('.bw-text').scrollIntoView({ block: 'nearest' });
    }
  }

  async function saveChannel(channel) {
    if (!await B.change('/welcome', { channel })) {
      return;
    }
    const name = B.channelName(welcome().channel);
    if (channel === 'new') {
      toast('Channel made.', `The bot made #${name}. Only admins can type in it.`);
    } else {
      toast('Saved.', `The messages are posted in #${name}.`);
    }
  }

  function saveTypers(typers) {
    const who = TYPERS_ARE[typers].replace(/\.$/, '');
    B.change('/welcome', { typers }, 'Saved.', `${who} can type in it.`);
  }

  function takeTyped(root) {
    const message = messageOf(root.dataset.bwText);
    const text = R.chattext.read(root.querySelector('.cht'));
    typed[message.kind] = text;
    if (text === message.text) {
      delete typed[message.kind];
    }
    root.querySelector('[data-bw-save]').disabled = !typed[message.kind];
    page.querySelector(`[data-bw-says="${message.kind}"]`).innerHTML = shownText(message);
  }

  function addWord(root, word) {
    const box = root.querySelector('.cht-box');
    if (document.activeElement !== box) {
      goToEnd(box);
    }
    document.execCommand('insertText', false, word);
    takeTyped(root);
  }

  page.addEventListener('mousedown', (event) => {
    // the cursor stays in the message
    if (event.target.closest('[data-bw-add]')) {
      event.preventDefault();
    }
  });

  page.addEventListener('click', ({ target }) => {
    const kind = target.closest('[data-bw-open]')?.dataset.bwOpen;
    if (kind) {
      opened = opened === kind ? '' : kind;
      B.draw();
      return;
    }

    const root = target.closest('[data-bw-text]');
    const word = target.closest('[data-bw-add]')?.dataset.bwAdd;
    if (word) {
      addWord(root, word);
    }
    if (target.closest('[data-bw-save]')) {
      const { bwText } = root.dataset;
      save(messageOf(bwText), { text: typed[bwText] }, 'The new message is used from now on.');
    }
  });

  page.addEventListener('input', ({ target }) => {
    const root = target.closest('[data-bw-text]');
    if (root && target.matches('.cht-box')) {
      takeTyped(root);
    }
  });

  page.addEventListener('change', ({ target }) => {
    const { bwMain, bwTypers, bwOn, bwBy, bwChannel } = target.dataset;
    const { value } = target;
    if (bwMain !== undefined) {
      saveChannel(value);
    }
    if (bwTypers !== undefined) {
      saveTypers(value);
    }
    if (bwOn) {
      turn(messageOf(bwOn), target.checked);
    }
    if (bwBy) {
      saveWriter(messageOf(bwBy), value);
    }
    if (bwChannel) {
      const where = B.channelName(value || welcome().channel);
      save(messageOf(bwChannel), { channel: value }, `This message is posted in #${where}.`);
    }
  });

  function isUsing(channel) {
    const isOn = B.open().features.includes('welcome');
    return isOn && (channel === welcome().channel || welcome().messages.some(({ on, channel: own }) => on && own === channel));
  }

  B.pages.welcome = {
    draw,
    isWriting: () => Object.keys(typed).length > 0,
    forget: () => {
      opened = 'join';
      typed = {};
    },
  };
  B.welcome = { isUsing };
})();
