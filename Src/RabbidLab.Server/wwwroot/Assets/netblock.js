// Devices, network block: the Actions items, the note and switch in a computer's panel, and the Blocked list
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, send, say, when, toMs } = R;
  const { nameCell, ell, muted, listed, many } = R;

  const FIRST_CLIENT = '1.1.506'; // older ones can't block
  const NOBODY_BLOCKED = 'No computer is blocked.';

  const canBlock = () => has('seats.block');
  const canBlockThis = (computer) => D.reaches('seats.block', computer);
  const isReady = (computer) => computer.approved && !computer.server;
  const isBlocked = (computer) => !!computer.blocked && !computer.blocked.unblocking;
  const isTooOld = (computer) => !computer.thisServer && !computer.canBlock;

  // blocked, and we can still talk to it
  const isInReach = (computer) => computer.online && computer.blocked.seen && !computer.blocked.unblocking;

  function computersWord(computers) {
    return computers.length < 3 ? listed(computers.map((computer) => computer.computer)) : many(computers.length);
  }

  // --- in words ---
  function stateWord({ blocked }) {
    if (blocked.unblocking) {
      return 'Unblock waiting';
    }
    return blocked.seen ? 'Network blocked' : 'Block waiting';
  }

  function blockedByText({ blocked }) {
    const reason = blocked.why ? ` ${blocked.why}` : '';
    return `${when(blocked.since)}, by ${R.personName(blocked.by) || 'someone'}.${reason}`;
  }

  function waitingText({ blocked, lastSeen }) {
    if (blocked.unblocking) {
      return 'Unblock is waiting. It is unblocked as soon as it is back in contact.';
    }
    return blocked.seen
      ? `It has not reached ${R.app()} since ${when(lastSeen)}, so it cannot be unblocked from here yet.`
      : 'It is blocked as soon as it is back in contact.';
  }

  function tooOldText(computers) {
    return `${computersWord(computers)} ${computers.length === 1 ? 'has a client' : 'have clients'} older than ${FIRST_CLIENT}`;
  }

  // --- Actions ---
  D.addAction({
    act: 'block',
    menu: 'Network',
    label: 'Block network…',
    can: (computers) => canBlock() && computers.some((computer) => isReady(computer) && !isBlocked(computer)),
    run: (computers) => askBlock(computers),
  });
  D.addAction({
    act: 'unblock',
    menu: 'Network',
    label: 'Unblock network…',
    can: (computers) => canBlock() && computers.some((computer) => isReady(computer) && isBlocked(computer)),
    run: (computers) => askUnblock(computers),
  });

  // --- a computer's panel ---
  D.hooks.netState = (computer) => {
    if (!computer.blocked) {
      return '';
    }
    const isInPlace = isBlocked(computer) && computer.blocked.seen;
    return `<span class="state ${isInPlace ? 'bad' : 'waiting'}">${stateWord(computer)}</span>`;
  };

  D.hooks.seatNote = (computer) => {
    if (!computer.blocked) {
      return '';
    }

    const text = isInReach(computer)
      ? `This computer is cut off from the network and the internet. It is still connected to ${R.app()}.`
      : waitingText(computer);
    const canUnblock = canBlockThis(computer) && isBlocked(computer);

    return `
      <div class="dw-note nb-note">
        ${svg('lock')}
        <div>
          <b>${stateWord(computer)}</b>
          <p>${esc(blockedByText(computer))}</p>
          <p>${esc(text)}</p>
        </div>
        ${canUnblock ? '<button type="button" class="small" data-nb-unblock>Unblock network</button>' : ''}
      </div>`;
  };

  function switchText(computer) {
    if (computer.thisServer) {
      return `Off. The ${R.app()} server cannot be blocked.`;
    }
    if (!computer.canBlock) {
      return `Off. Its client is older than ${FIRST_CLIENT} and cannot block the network. It updates itself.`;
    }
    if (!computer.blocked) {
      return 'Off. This computer can reach the network and the internet.';
    }

    const state = isBlocked(computer) ? 'On' : 'Turning off';
    const waiting = isInReach(computer) ? '' : ` ${waitingText(computer)}`;
    return `${state}. ${blockedByText(computer)}${waiting}`;
  }

  D.hooks.seatNet = (computer) => {
    if (!isReady(computer) || (!canBlock() && !computer.blocked)) {
      return '';
    }

    const isStuck = computer.thisServer || (computer.blocked ? computer.blocked.unblocking : !computer.canBlock);
    const checked = isBlocked(computer) ? ' checked' : '';
    const disabled = isStuck || !canBlockThis(computer) ? ' disabled' : '';

    return `
      <div class="nb-sw">
        <div>
          <b>Block network</b>
          <span>${esc(switchText(computer))}</span>
        </div>
        <input type="checkbox" class="switch" role="switch" data-nb-sw aria-label="Block network"${checked}${disabled}>
      </div>`;
  };

  panel.el.addEventListener('click', (event) => {
    const computer = event.target.closest('[data-nb-unblock]') && D.computerInPanel();
    if (computer) {
      askUnblock([computer]);
    }
  });

  panel.el.addEventListener('change', (event) => {
    const box = event.target.closest('[data-nb-sw]');
    const computer = box && D.computerInPanel();
    if (!computer) {
      return;
    }

    // the switch flips back by itself until they answer the window
    if (box.checked) {
      askBlock([computer], D.panelAgain);
    } else {
      askUnblock([computer], D.panelAgain);
    }
  });

  // --- sending it ---
  async function sendToAll(computers, path, body) {
    const result = { done: [], waiting: [], failed: [], problem: '', isCancelled: false };

    for (const computer of computers) {
      try {
        const { state } = await send(`/api/clients/${encodeURIComponent(computer.id)}/${path}`, body);
        const answered = state === 'waiting' ? result.waiting : result.done;
        answered.push(computer);
      } catch (error) {
        if (error.cancelled) {
          result.isCancelled = true;
          break;
        }
        result.failed.push(computer);
        result.problem ||= error.message;
      }
    }

    return result;
  }

  async function showResult() {
    D.picked.clear();
    await D.reload();
  }

  function sayFailed(what, { failed, problem }) {
    if (failed.length) {
      const where = failed.length === 1 ? failed[0].computer : many(failed.length);
      toast(`Could not ${what} the network on ${where}.`, problem, { tone: 'warn' });
    }
  }

  // --- the Block window ---
  let request = null; // { computers, putBack, isSent }

  function sayNothingToBlock(ready, tooOld) {
    let reason = 'The selected computers are blocked already, or in a group where your roles cannot block.';
    if (ready.length === 1 && ready[0].thisServer) {
      reason = `${ready[0].computer} is the ${R.app()} server. It cannot be blocked.`;
    } else if (tooOld.length) {
      reason = `${tooOldText(tooOld)}, which cannot block the network. Clients update themselves.`;
    }
    toast('Nothing to block.', reason, { tone: 'warn' });
  }

  function skippedText(ready, tooOld) {
    const skipped = [];
    const server = ready.find((computer) => computer.thisServer);
    if (server) {
      skipped.push(`${server.computer} is the ${R.app()} server. It is not blocked.`);
    }
    if (tooOld.length) {
      skipped.push(`${tooOldText(tooOld)} and ${tooOld.length === 1 ? 'is' : 'are'} not blocked.`);
    }
    return skipped.join(' ');
  }

  function notesHtml(computers) {
    const user = computers.find((computer) => computer.user)?.user;
    const who = computers.length === 1 ? `${user} is` : 'People signed in are';

    const notes = [
      user && ['users', `${who} told that IT blocked it.`],
      ['refresh', 'It stays through a restart.'],
      ['lock', 'With no server: its code, or an administrator after 24 hours.'],
    ].filter(Boolean);

    return notes.map(([icon, text]) => `
      <li>
        ${svg(icon)}
        <span>${esc(text)}</span>
      </li>`).join('');
  }

  function askBlock(selected, putBack = () => {}) {
    const ready = selected.filter(isReady);
    const tooOld = ready.filter(isTooOld);
    const computers = ready.filter((computer) => (
      !computer.thisServer && computer.canBlock && !isBlocked(computer) && canBlockThis(computer)
    ));
    if (!computers.length) {
      putBack();
      sayNothingToBlock(ready, tooOld);
      return;
    }

    const isOne = computers.length === 1;
    const controller = computers.find((computer) => computer.dc);
    const skipped = skippedText(ready, tooOld);

    request = { computers, putBack, isSent: false };
    $('nb-title').textContent = `Block the network on ${isOne ? computers[0].computer : many(computers.length)}?`;
    $('nb-lead').textContent = isOne
      ? `It is cut off from the network and the internet. It stays connected to ${R.app()}.`
      : `They are cut off from the network and the internet. They stay connected to ${R.app()}.`;
    $('nb-why').value = '';
    $('nb-few').innerHTML = notesHtml(computers);
    $('nb-skip').textContent = skipped;
    $('nb-skip').hidden = !skipped;
    say('nb-dc', controller
      ? `${controller.computer} is a domain controller. While it is blocked, computers cannot sign in to the domain through it, and it does not replicate.`
      : '');
    say('nb-problem', '');

    $('nb-dialog').showModal();
    $('nb-why').focus();
  }

  D.askBlock = askBlock;

  async function block() {
    R.doing($('nb-go'), 'Blocking');
    try {
      const result = await sendToAll(request.computers, 'block', { why: $('nb-why').value.trim() });
      if (result.isCancelled) {
        return;
      }

      request.isSent = true;
      $('nb-dialog').close();
      await showResult();
      sayBlocked(result);
    } finally {
      R.doing($('nb-go'));
    }
  }

  function sayBlocked(result) {
    const { done, waiting } = result;

    sayFailed('block', result);
    if (done.length) {
      toast(`Network blocked on ${computersWord(done)}.`, `${done.length === 1 ? 'It is' : 'They are'} still connected to ${R.app()}.`);
    }
    if (waiting.length === 1) {
      toast(`${waiting[0].computer} is out of contact.`, 'It is blocked as soon as it is back.');
    } else if (waiting.length) {
      toast(`${computersWord(waiting)} are out of contact.`, 'They are blocked as soon as they are back.');
    }
  }

  $('nb-go').addEventListener('click', block);
  $('nb-cancel').addEventListener('click', () => $('nb-dialog').close());
  $('nb-why').addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      $('nb-go').click();
    }
  });
  $('nb-dialog').addEventListener('close', () => {
    if (!request.isSent) {
      request.putBack();
    }
  });

  // --- unblocking ---
  async function unblock(computers) {
    const result = await sendToAll(computers, 'unblock');
    const { done, waiting } = result;
    await showResult();

    sayFailed('unblock', result);
    if (done.length) {
      toast(`Network unblocked on ${computersWord(done)}.`);
    }
    if (waiting.length === 1) {
      toast(`${waiting[0].computer} is unblocked as soon as it is back in contact.`);
    } else if (waiting.length) {
      toast(`${computersWord(waiting)} are unblocked as soon as they are back in contact.`);
    }
  }

  async function readCode(computer) {
    if (!has('seats.remove')) {
      return '';
    }
    try {
      const { code } = await send(`/api/clients/${encodeURIComponent(computer.id)}/code`);
      return code || '';
    } catch {
      return ''; // the window says where else to find it
    }
  }

  async function askUnblockOffline(computer) {
    const name = computer.computer;
    const code = await readCode(computer);
    const whereIsCode = code ? ', below' : ' (shown in its panel to whoever may remove computers)';

    const lead = [
      `${name} has not reached ${R.app()} since ${when(computer.lastSeen)}, so it cannot be unblocked from here yet.`,
      'It is unblocked as soon as it is back in contact.',
      `To unblock it now, at the computer: open ${R.app()} Client, click Unblock with a code and enter its uninstall code${whereIsCode}.`,
      'Without the code, an administrator of the computer can unblock it there 24 hours after it was last in contact.',
    ].join(' ');

    sure(`Unblock the network on ${name}?`, lead, 'Unblock when it is back', () => unblock([computer]), { safe: true, code });
  }

  async function askUnblock(selected, putBack = () => {}) {
    const computers = selected.filter((computer) => isBlocked(computer) && canBlockThis(computer));
    const only = computers.length === 1 ? computers[0] : null;

    if (only && !only.online) {
      await askUnblockOffline(only);
    } else if (computers.length) {
      const reason = only?.blocked.why ? ` It was blocked for this reason: ${only.blocked.why}` : '';
      const lead = `${only ? 'The computer' : computersWord(computers)} can reach the network and the internet again.${reason}`;
      const where = only ? only.computer : many(computers.length);
      sure(`Unblock the network on ${where}?`, lead, 'Unblock network', () => unblock(computers), { safe: true });
    }
    putBack();
  }

  // --- the Blocked list, a tab next to Computers ---
  const blockedComputers = () => D.computers().filter((computer) => computer.blocked);

  function contactWord(computer) {
    if (!isBlocked(computer) || !computer.blocked.seen) {
      return stateWord(computer);
    }
    return computer.online ? 'Connected' : 'No contact';
  }

  function contactCell(computer) {
    const word = contactWord(computer);
    return `<span class="state ${word === 'Connected' ? 'online' : 'waiting'}">${word}</span>`;
  }

  const COLUMNS = [
    {
      key: 'computer',
      label: 'Computer',
      w: 190,
      fixed: true,
      get: (computer) => computer.computer,
      cell: (computer) => nameCell(/server/i.test(computer.os || '') ? 'server' : 'laptop', computer.computer),
    },
    {
      key: 'since',
      label: 'Blocked since',
      w: 170,
      on: true,
      nofilter: true,
      get: (computer) => toMs(computer.blocked.since),
      text: (computer) => computer.blocked.since,
      cell: (computer) => ell(when(computer.blocked.since)),
    },
    {
      key: 'by',
      label: 'Blocked by',
      w: 150,
      on: true,
      filter: true,
      get: (computer) => R.personName(computer.blocked.by),
    },
    {
      key: 'why',
      label: 'Reason',
      w: 320,
      on: true,
      nofilter: true,
      get: (computer) => computer.blocked.why || '',
      cell: (computer) => (computer.blocked.why ? ell(computer.blocked.why) : muted('No reason given')),
    },
    {
      key: 'contact',
      label: R.app(),
      w: 150,
      on: true,
      filter: true,
      get: contactWord,
      cell: contactCell,
    },
    {
      key: 'user',
      label: 'Signed in',
      w: 130,
      get: (computer) => computer.user || '',
    },
  ];

  let blockedGrid = null;
  function grid() {
    blockedGrid ||= R.grid({
      el: $('dv-blocked'),
      key: 'blocked',
      sort: { key: 'since', dir: -1 },
      cols: COLUMNS,
      row: (computer) => ` data-row="${esc(computer.id)}"`,
      empty: NOBODY_BLOCKED,
      loading: () => D.reading(),
      redraw: () => D.draw(),
    });
    return blockedGrid;
  }

  D.lists.blocked = [
    'Blocked',
    'lock',
    `Cut off from the network and the internet. A computer that still reaches ${R.app()} is unblocked from here.`,
  ];
  D.more.blocked = {
    under: 'computers',
    tabs: (tab) => tab('#seats/blocked', D.at() === 'blocked', 'lock', 'Blocked', D.reading() ? '' : blockedComputers().length),
    table: 'dv-blocked',
    grid,
    rows: blockedComputers,
    count: () => blockedComputers().length || '',
    can: () => has('seats.view'),
    noun: 'computers',
    load: async () => {},
    every: 10000,
    empty: () => NOBODY_BLOCKED,
  };

  $('dv-blocked').addEventListener('click', (event) => {
    const row = event.target.closest('[data-row]');
    if (row) {
      D.open(row.dataset.row);
    }
  });
})();
