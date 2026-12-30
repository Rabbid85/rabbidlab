// a bot's Honeypot page. A drop-down is saved when it changes, what is typed waits for Save
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, svg, send, toast } = R;
  const { page } = B;

  const DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
  const TIMES = [
    ['day', 'Every day'],
    ...DAYS.map((day, index) => [`week:${(index + 1) % 7}`, `Every ${day}`]),
    ['month:1', 'Monthly, 1st'],
    ['month:15', 'Monthly, 15th'],
  ];
  const ACTS = [['ban', 'Is banned'], ['kick', 'Is kicked']];
  const HOURS = [[1, 'Last hour'], [24, 'Last 24 hours'], [168, 'Last 7 days']];

  // what changes now and then: the bot does it, or somebody writes their own
  const TURNS = {
    words: {
      name: 'Message',
      about: 'It is in the channel and tells real people not to post there.',
      thing: 'message',
      boxes: ['title', 'text'],
      who: 'Written by',
      whoLabel: 'Who writes the message',
      next: 'New message',
      saving: 'Saving the message',
      saved: 'Message saved.',
      changed: 'Message changed.',
      now: () => `It now says “${trap().title}”.`,
      own: ownWords,
    },
    name: {
      name: 'Channel name',
      about: 'A new name now and then makes the channel harder for spam bots to skip.',
      thing: 'name',
      boxes: ['name'],
      who: 'Chosen by',
      whoLabel: 'Who chooses the channel name',
      next: 'New name',
      saving: 'Changing the name',
      saved: 'Channel name saved.',
      changed: 'Name changed.',
      now: () => `The channel is now #${B.channelName(trap().channel)}.`,
      own: ownName,
    },
  };

  let typed = {}; // the title, text and name that aren't saved yet

  const trap = () => B.open().trap;
  const saved = (box) => (box === 'name' ? B.channelName(trap().channel) || '' : trap()[box]);
  const shown = (box) => typed[box] ?? saved(box);

  function canSave(turn) {
    const { boxes } = TURNS[turn];
    return boxes.some((box) => box in typed) && boxes.every((box) => shown(box).trim());
  }

  function part(name, about, boxes) {
    return `
      <section>
        <div>
          <h4>${name}</h4>
          <p>${about}</p>
        </div>
        <div class="bt-cells">${boxes}</div>
      </section>`;
  }

  function channelPart() {
    const { channel, act, hours } = trap();
    const pick = B.channelPick({
      attributes: 'data-bt-trap="channel" aria-label="Channel"',
      value: channel,
      channels: B.open().channels,
      first: '<option value="new">New channel</option>',
    });
    const about = 'Spam bots post in every channel they can see. Nobody else posts in this one, so whoever does is removed.';
    return part('Trap channel', about, `
      ${B.cell('Channel', pick)}
      ${B.cell('Whoever posts there', B.select('data-bt-trap="act"', act, ACTS, 'Whoever posts there'))}
      ${B.cell('Delete their messages', B.select('data-bt-trap="hours"', hours, HOURS, 'Delete their messages'))}`);
  }

  function sparedChip({ id, name, role }) {
    const remove = `
      <button type="button" class="np-x" data-bt-unspare="${esc(id)}" aria-label="Remove ${esc(name)}">${svg('x')}</button>`;
    return `
      <span class="np-chip addr">
        ${svg(role ? 'users' : 'user')}${esc(name)}
        ${B.mayManage() ? remove : ''}
      </span>`;
  }

  function sparedPart() {
    const more = B.mayManage() ? ' Add anyone else here.' : '';
    const about = `Staff who can ban, manage messages or manage the server are always left alone.${more}`;
    return part(`Never ${trap().act === 'ban' ? 'banned' : 'kicked'}`, about, `
      <div class="bt-wide bt-spared">
        ${B.mayManage() ? R.findadd.box('data-bt-spare', 'Add a member or a role') : ''}
        ${trap().spared.map(sparedChip).join('')}
      </div>`);
  }

  function saveButton(turn) {
    if (!B.mayManage()) {
      return '';
    }
    return `
      <button type="button" class="small primary" data-bt-save-trap="${turn}"${canSave(turn) ? '' : ' disabled'}>Save</button>`;
  }

  function ownWords() {
    const title = `
      <input maxlength="200" data-bt-typed="title" value="${esc(shown('title'))}" autocomplete="off" aria-label="Title"${B.lock()}>`;
    const text = `
      <div class="bt-words" data-bt-typed="text">
        ${R.chattext.box(shown('text'), 'Text', !B.mayManage(), saveButton('words'))}
      </div>`;
    return B.cell('Title', title, { look: 'bt-two' }) + B.cell('Text', text, { look: 'bt-wide' });
  }

  function ownName() {
    return B.cell('Name', `
      <label class="bt-hash">
        <i>#</i>
        <input maxlength="100" data-bt-typed="name" value="${esc(shown('name'))}" autocomplete="off" spellcheck="false"
          aria-label="Channel name"${B.lock()}>
      </label>
      ${saveButton('name')}`, { look: 'bt-two' });
  }

  function timeOf({ often, on, date }) {
    if (often === 'week') {
      return `week:${on}`;
    }
    return often === 'month' ? `month:${date}` : 'day';
  }

  function nextTime(turn) {
    const written = { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' };
    return new Date(trap()[turn].next).toLocaleString([], written);
  }

  function byTheBot(turn) {
    const { at } = trap()[turn];
    return B.cell(TURNS[turn].next, `
      ${B.select(`data-bt-when="${turn}"`, timeOf(trap()[turn]), TIMES, 'How often')}
      ${B.select(`data-bt-at="${turn}"`, at, R.halfHours, 'Time')}
      ${B.mayManage() ? B.button(`data-bt-change-trap="${turn}"`, 'refresh', 'Change now') : ''}`, {
      look: 'bt-two',
      note: `Next one: ${nextTime(turn)}`,
    });
  }

  function turnPart(turn) {
    const { name, about, who, whoLabel, own } = TURNS[turn];
    const isOwn = trap()[turn].own;
    const writers = [['bot', 'The bot'], ['you', 'You']];
    const writer = B.select(`data-bt-who="${turn}"`, isOwn ? 'you' : 'bot', writers, whoLabel);
    return part(name, about, B.cell(who, writer) + (isOwn ? own() : byTheBot(turn)));
  }

  function draw(body) {
    body.insertAdjacentHTML('beforeend', `
      <div class="bt-trap jb-edit">
        ${channelPart()}
        ${sparedPart()}
        ${trap().channel ? turnPart('words') + turnPart('name') : ''}
      </div>`);

    // the box to add somebody finds the members
    if (B.mayManage() && B.open().state === 'online') {
      B.members.need();
    }
  }

  // what takes Discord a moment: the page waits, reads the bot again, then says what changed
  async function work(rest, body, doing, done) {
    R.busy($('bt-body'), doing);
    try {
      await send(B.pathOf(B.open().id, rest), body);
      await B.reload();
      done();
    } catch (error) {
      B.failed(error);
      await B.reload().catch(() => {});
    } finally {
      R.busy($('bt-body'), '');
    }
  }

  function saveChannel(channel) {
    const { act, hours } = trap();
    const isNew = channel === 'new';
    work('/trap', { channel, act, hours }, isNew ? 'Making the channel' : 'Saving the honeypot', () => {
      if (isNew) {
        toast('Channel made.', `The bot made #${B.channelName(trap().channel)} at the top of the server.`);
      } else {
        toast('Saved.', `It is in #${B.channelName(channel)}.`);
      }
    });
  }

  function saveTrap(box, value) {
    const { act, hours } = trap();
    if (box === 'channel') {
      saveChannel(value);
    } else if (box === 'act') {
      work('/trap', { channel: '', act: value, hours }, 'Saving the honeypot', () => toast('Saved.'));
    } else {
      B.change('/trap', { channel: '', act, hours: Number(value) }, 'Saved.');
    }
  }

  function turnNow(turn) {
    const { own, often, on, date, at } = trap()[turn];
    return { own, often, on, date, at };
  }

  const saveTurn = (turn, changes) => B.change(`/trap/${turn}`, { ...turnNow(turn), ...changes });
  const sayNext = (turn) => toast('Saved.', `The next ${TURNS[turn].thing} comes ${nextTime(turn)}.`);

  async function saveTime(turn, changes) {
    if (await saveTurn(turn, changes)) {
      sayNext(turn);
    }
  }

  function saveWhen(turn, value) {
    const [often, number] = value.split(':');
    const day = { week: 'on', month: 'date' }[often];
    saveTime(turn, day ? { often, [day]: Number(number) } : { often });
  }

  // yours starts from what is in Discord now, which stays until something else is saved
  async function saveWriter(turn, isOwn) {
    const { boxes } = TURNS[turn];
    boxes.forEach((box) => delete typed[box]);
    if (!await saveTurn(turn, { own: isOwn })) {
      return;
    }
    if (!isOwn) {
      sayNext(turn);
      return;
    }

    const first = page.querySelector(`[data-bt-typed="${boxes[0]}"]`);
    first?.focus({ preventScroll: true });
    first?.select();
  }

  function saveOwn(turn) {
    const { boxes, saving, saved: done, now } = TURNS[turn];
    const written = Object.fromEntries(boxes.map((box) => [box, shown(box)]));
    if (turn === 'name') {
      written.name = written.name.replace(/-$/, '');
    }

    work(`/trap/${turn}`, { ...turnNow(turn), ...written }, saving, () => {
      boxes.forEach((box) => delete typed[box]);
      B.draw();
      toast(done, now());
    });
  }

  function changeNow(turn) {
    const { thing, changed, now } = TURNS[turn];
    work('/trap/change', { what: turn }, `Changing the ${thing}`, () => toast(changed, now()));
  }

  let saving = Promise.resolve();

  // one at a time, so each starts from what the last one left
  function changeSpared(edit) {
    const { id } = B.open();
    saving = saving.then(() => {
      const isThere = B.open()?.id === id;
      return isThere && B.change('/trap/spared', { spared: edit(trap().spared) }, 'Saved.');
    });
    return saving;
  }

  const isSpared = (id) => trap().spared.some((spared) => spared.id === id);

  function sparedChoice({ id, name, username }, role) {
    return {
      id,
      name,
      role,
      icon: role ? 'users' : 'user',
      sub: role ? 'Role' : username,
      also: username,
      off: isSpared(id) ? 'On the list' : '',
    };
  }

  R.findadd.on(page, '[data-bt-spare]', {
    items: () => [
      ...B.members.roles().map((role) => sparedChoice(role, true)),
      ...B.members.list().map((member) => sparedChoice(member, false)),
    ],
    pick: async ({ id, name, role }) => {
      await changeSpared((spared) => [...spared, { id, name, role }]);
      page.querySelector('[data-bt-spare]')?.focus();
    },
    none: (words) => (B.members.isRead()
      ? `No member or role is called ${words}.`
      : 'The members are still being read from Discord.'),
  });

  page.addEventListener('click', ({ target }) => {
    const { btSaveTrap, btChangeTrap, btUnspare } = target.closest('button')?.dataset || {};
    if (btSaveTrap) {
      saveOwn(btSaveTrap);
    }
    if (btChangeTrap) {
      changeNow(btChangeTrap);
    }
    if (btUnspare) {
      changeSpared((spared) => spared.filter(({ id }) => id !== btUnspare));
    }
  });

  page.addEventListener('change', ({ target }) => {
    const { btTrap, btWho, btWhen, btAt } = target.dataset;
    if (btTrap) {
      saveTrap(btTrap, target.value);
    }
    if (btWho) {
      saveWriter(btWho, target.value === 'you');
    }
    if (btWhen) {
      saveWhen(btWhen, target.value);
    }
    if (btAt) {
      saveTime(btAt, { at: target.value });
    }
  });

  // what Discord makes of it: small letters, and a dash for a space
  function tidyName(input) {
    const spot = input.selectionStart;
    const name = input.value.toLowerCase().replace(/[^\p{L}\p{N}_]+/gu, '-').replace(/^-/, '');
    if (name !== input.value) {
      input.value = name;
      input.setSelectionRange(spot, spot);
    }
  }

  page.addEventListener('input', ({ target }) => {
    const box = target.closest('[data-bt-typed]')?.dataset.btTyped;
    const chat = target.closest('.cht');
    if (!box || (chat && !target.matches('.cht-box'))) {
      return;
    }

    if (box === 'name') {
      tidyName(target);
    }
    typed[box] = chat ? R.chattext.read(chat) : target.value;
    if (typed[box] === saved(box)) {
      delete typed[box];
    }

    const turn = box === 'name' ? 'name' : 'words';
    page.querySelector(`[data-bt-save-trap="${turn}"]`).disabled = !canSave(turn);
  });

  B.pages.honeypot = {
    draw,
    isWriting: () => Object.keys(typed).length > 0,
    forget: () => {
      typed = {};
    },
  };
})();
