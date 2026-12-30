// a bot's Members page: who is in the Discord server, and kicking, banning and timing them out
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, get, send, panel, toast } = R;
  const { makeList, nameColumn, textColumn, timeColumn } = B.lists;

  const ACTS = {
    kick: {
      icon: 'user-minus',
      name: 'Kick',
      doing: 'Kicking',
      lead: 'They leave the server and can join again with an invite.',
    },
    ban: {
      icon: 'lock',
      name: 'Ban',
      doing: 'Banning',
      lead: 'They leave the server and cannot join again until the ban is lifted.',
    },
    timeout: {
      icon: 'clock',
      name: 'Time out',
      doing: 'Timing out',
      lead: 'They cannot post or talk until the time is over.',
    },
  };

  let last = null; // { id, members, roles } of the bot they were read for
  let isOld = true;

  const current = () => (last && last.id === B.open()?.id ? last : null);

  // Discord is asked for them, so only once each time a page with them is opened. The old ones stay meanwhile
  async function need() {
    if (!isOld) {
      return;
    }

    isOld = false;
    const { id } = B.open();
    let read = null;
    try {
      read = await get(B.pathOf(id, '/members'));
    } catch (error) {
      toast('The members could not be read.', error.message, { tone: 'warn' });
    }
    // another bot can be open by now
    if (B.open()?.id === id) {
      last = { id, ...(read || current() || { members: [], roles: [] }) };
      list.drawRows();
    }
  }

  function setOld() {
    isOld = true;
  }

  function rolesWord({ roles }) {
    return roles.join(', ') || (B.open().rules.agree ? 'Not agreed yet' : 'None');
  }

  const COLUMNS = [
    nameColumn('Member', 200, 'user'),
    textColumn('username', 'Username', 160),
    textColumn('roles', 'Roles', 200, rolesWord),
    timeColumn('joined', 'Joined', 170),
  ];

  function buttonsFor(member) {
    // why says what keeps the bot from it, such as a role above its own
    if (member.why) {
      return [];
    }
    const buttons = ['kick', 'timeout', 'ban'].map((what) => {
      const { icon, name } = ACTS[what];
      return { icon, label: name, run: () => ask(what, member) };
    });
    if (member.timedOut) {
      buttons[1] = { icon: 'clock', label: 'Lift timeout', run: () => liftTimeout(member) };
    }
    return buttons;
  }

  function moreAbout({ timedOut, why }) {
    return `
      ${timedOut ? `<p class="dw-how">Timed out until ${esc(R.when(timedOut))}.</p>` : ''}
      ${why ? `<p class="hint">${esc(why)}</p>` : ''}`;
  }

  const list = makeList('members', {
    icon: 'users',
    columns: () => COLUMNS,
    rows: () => current()?.members || [],
    sort: () => ({ key: 'name', dir: 1 }),
    empty: 'No members.',
    isLoading: () => !current(),
    buttons: buttonsFor,
    under: (member) => (member.isBot ? 'Bot' : 'Members'),
    more: moreAbout,
  });

  let asked = null; // { what, member }

  async function act({ what, member }, how) {
    await send(B.pathOf(B.open().id, `/members/${encodeURIComponent(member.id)}`), { what, ...how });
    setOld();
    panel.close();
    await B.reload();
    toast(B.open().log[0]?.text || 'Done.');
  }

  const liftTimeout = (member) => act({ what: 'timeout', member }, { minutes: 0, hours: 0 }).catch(R.oops);

  function ask(what, member) {
    const { name, lead } = ACTS[what];
    asked = { what, member };
    $('bt-act-title').textContent = `${name} ${member.name}?`;
    $('bt-act-lead').textContent = lead;
    $('bt-act-time').hidden = what !== 'timeout';
    $('bt-act-clean').hidden = what !== 'ban';
    $('bt-act-reason').value = '';
    $('bt-act-go').textContent = name;
    R.say('bt-act-problem', '');
    $('bt-act-dialog').showModal();
  }

  $('bt-act-cancel').addEventListener('click', () => $('bt-act-dialog').close());
  $('bt-act-go').addEventListener('click', () => {
    B.submit($('bt-act-go'), ACTS[asked.what].doing, 'bt-act-problem', async () => {
      await act(asked, {
        reason: $('bt-act-reason').value,
        minutes: Number($('bt-act-minutes').value),
        hours: Number($('bt-act-hours').value),
      });
      $('bt-act-dialog').close();
    });
  });

  B.pages.members = {
    icon: 'users',
    name: 'Members',
    ...list,
    draw: (body) => {
      list.draw(body);
      need();
    },
    leave: () => {
      setOld();
      list.leave();
    },
  };
  B.members = {
    need,
    list: () => current()?.members || [],
    roles: () => current()?.roles || [],
    isRead: () => Boolean(current()),
  };
})();
