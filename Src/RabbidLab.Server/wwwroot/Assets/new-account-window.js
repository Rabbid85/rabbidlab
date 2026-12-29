// New user in Active Directory, and New local account on one computer. Same window, some boxes differ.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, directory } = R;

  const ADMINISTRATORS_SID = 'S-1-5-32-544';
  const USERS_SID = 'S-1-5-32-545';
  const REMOTE_DESKTOP_USERS_SID = 'S-1-5-32-555';
  const COMMON_SIDS = [ADMINISTRATORS_SID, USERS_SID, REMOTE_DESKTOP_USERS_SID];
  const TEXT_BOXES = [
    'new-first',
    'new-last',
    'new-display',
    'new-user',
    'new-full',
    'new-mail',
    'new-job',
    'new-about',
    'new-group-find',
  ];

  const dialog = $('new-dialog');
  const choice = R.passwords.choice('new-pwmode', 'new-password');

  let computer = null; // { id, name, server, groups, done }, null for a user in AD
  let groups = []; // the ones a new AD user joins
  const typed = new Set(); // boxes someone filled in themselves

  function drawGroups() {
    const chips = groups.map((group, index) => `<span class="gchip">${esc(group.name)}<button
      type="button" class="chip-x" data-unjoin="${index}" aria-label="Remove ${esc(group.name)}">${svg('x')}</button></span>`);
    $('new-dir-groups').innerHTML = chips.join('') || R.muted('Domain Users only');
  }

  function clear() {
    for (const id of TEXT_BOXES) {
      $(id).value = '';
    }
    typed.clear();
    choice.clear();
    $('new-change').checked = true;
    $('new-never').checked = false;
    $('new-on').checked = true;
    say('new-problem', '');

    for (const element of dialog.querySelectorAll('.dir-only')) {
      element.hidden = !!computer;
    }
    for (const element of dialog.querySelectorAll('.pc-only')) {
      element.hidden = !computer;
    }
  }

  async function openUser() {
    const { state } = directory.info;
    computer = null;
    groups = [...(state.newUserGroups || [])];
    clear();

    $('acct-title').textContent = 'New user';
    $('new-lead').textContent = `Created in ${state.domain} as ${state.account}.`;
    drawGroups();
    await directory.fillPlaces($('new-ou'), state.newUsers, 'new-problem');
    dialog.showModal();
    $('new-first').focus();
  }

  function localGroupTick(group) {
    const checked = group.sid === USERS_SID ? ' checked' : '';
    return `<label class="role-pick"><input type="checkbox" value="${esc(group.name)}"${checked}>${esc(group.name)}</label>`;
  }

  function openLocal(target) {
    computer = target;
    clear();

    $('acct-title').textContent = `New local account on ${computer.name}`;
    $('new-lead').textContent = computer.server
      ? 'Created on this server.'
      : `The client on ${computer.name} creates the account immediately.`;

    const isCommon = (group) => COMMON_SIDS.includes(group.sid);
    const sorted = computer.groups.toSorted((a, b) => isCommon(b) - isCommon(a));
    $('new-pc-groups').innerHTML = sorted.map(localGroupTick).join('');
    dialog.showModal();
    $('new-user').focus();
  }

  // --- filling it in ---
  function makeUsername(first, last) {
    const text = (first.charAt(0) + last).toLowerCase();
    // é comes apart into e and its accent, then the accent goes
    return text.normalize('NFD').replace(/[^a-z0-9]/g, '').slice(0, 20);
  }

  function followName() {
    const first = $('new-first').value.trim();
    const last = $('new-last').value.trim();
    if (!typed.has('new-display')) {
      $('new-display').value = `${first} ${last}`.trim();
    }
    if (!typed.has('new-user')) {
      $('new-user').value = makeUsername(first, last);
    }
  }

  $('new-first').addEventListener('input', followName);
  $('new-last').addEventListener('input', followName);
  for (const id of ['new-display', 'new-user']) {
    $(id).addEventListener('input', () => typed.add(id));
  }

  // Windows won't have both
  $('new-never').addEventListener('change', () => {
    if ($('new-never').checked) {
      $('new-change').checked = false;
    }
  });
  $('new-change').addEventListener('change', () => {
    if ($('new-change').checked) {
      $('new-never').checked = false;
    }
  });

  R.dropdown($('new-group-find').closest('.adder'), {
    none: 'No matching groups.',
    async find(text) {
      const found = await R.get(`/api/ad/groups?q=${encodeURIComponent(text)}`);
      return found.filter((group) => !groups.some((joined) => joined.dn === group.dn)).slice(0, 30);
    },
    draw: (group, index) => R.option(
      ` data-pick="${index}"`,
      `<span class="pic">${svg('users')}</span>`,
      group.name,
      group.description || group.where,
    ),
    pick(group) {
      groups.push(group);
      drawGroups();
    },
  });

  $('new-dir-groups').addEventListener('click', (event) => {
    const button = event.target.closest('[data-unjoin]');
    if (button) {
      groups.splice(Number(button.dataset.unjoin), 1);
      drawGroups();
    }
  });

  // --- creating it ---
  function readForm() {
    return {
      description: $('new-about').value,
      password: choice.read(),
      mustChange: $('new-change').checked,
      neverExpires: $('new-never').checked,
    };
  }

  function createUser(username) {
    return R.send('/api/ad/users', {
      ...readForm(),
      username,
      first: $('new-first').value,
      last: $('new-last').value,
      display: $('new-display').value,
      email: $('new-mail').value,
      title: $('new-job').value,
      ou: $('new-ou').value,
      enabled: $('new-on').checked,
      groups: groups.map((group) => group.dn),
    });
  }

  function createLocal(name) {
    const ticked = [...$('new-pc-groups').querySelectorAll('input:checked')];
    return R.send(`/api/windows/${encodeURIComponent(computer.id)}/accounts`, {
      ...readForm(),
      name,
      fullName: $('new-full').value,
      groups: ticked.map((box) => box.value),
    });
  }

  function tellCreated(username, { password, warning }) {
    if (password) {
      R.passwords.show(username, password, $('new-change').checked, warning);
    } else if (computer) {
      R.toast(`${username} created.`, warning || '', { tone: warning ? 'warn' : '' });
    } else {
      say('dir-note', warning || `${username} created.`);
    }
  }

  $('new-go').addEventListener('click', async () => {
    const username = $('new-user').value.trim();
    R.doing($('new-go'), 'Creating');
    say('new-problem', computer && !computer.server ? `Contacting ${computer.name}…` : '');

    try {
      const answer = computer ? await createLocal(username) : await createUser(username);
      dialog.close();
      tellCreated(username, answer);
      if (computer) {
        computer.done();
      } else {
        directory.created('users');
      }
    } catch (error) {
      say('new-problem', error.message);
    } finally {
      R.doing($('new-go'));
    }
  });
  $('new-cancel').addEventListener('click', () => dialog.close());

  R.newAccount = { openUser, openLocal };
})();
