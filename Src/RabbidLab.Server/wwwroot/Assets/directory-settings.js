// Settings > Active Directory: the service account, where new things go, and disconnecting it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, sameText, directory, serviceAccount } = R;
  const { account } = directory;

  // the boxes that save as they change, and their name on the server
  const DEFAULTS = {
    'adset-ou': 'newUsers',
    'adset-gou': 'newGroups',
    'adset-cou': 'newComputers',
    'adset-lou': 'leaverOu',
    'adset-share': 'archiveShare',
  };
  const OFFBOARDING = ['leaverOu', 'archiveShare'];

  let allGroups = []; // for the find box

  const isOpen = () => R.where()[0] === 'settings' && R.where()[1] === 'ad' && R.has('ad.connect');

  // --- the account ---
  function rightsWords(state) {
    if (state.kind === 'admin') {
      return `Domain admin in ${state.domain}.`;
    }
    return `In ${state.domain}, ${state.made ? 'with delegated permissions on' : 'scoped to'} ${state.scopeName}.`;
  }

  function aboutWords(state) {
    if (state) {
      const since = state.at ? ` on ${R.when(state.at)}` : '';
      const madeBy = `${state.made ? 'Created' : 'Connected'} by ${R.personName(state.by)}${since}.`;
      return `${rightsWords(state)} ${madeBy} The password is stored encrypted on this server.`;
    }

    const { info } = directory;
    if (info.state) {
      return `Read-only: ${info.domain} is read with this server's computer account. Only admins who can set up the service account, or whose role allows read-only access, can see it. Set up a service account to make changes.`;
    }
    if (info.domain) {
      return `${R.app()} makes changes in ${info.domain} as a service account. Set up a service account to use the Active Directory pages.`;
    }
    return 'This server is not joined to a domain. Connect a domain to manage it here.';
  }

  function drawAccount(state) {
    const { info } = directory;
    const repair = state && serviceAccount.repairFor(state);

    $('as-account').textContent = state ? state.account : 'No service account';
    $('as-state').hidden = !state;
    $('as-state').className = `ubadge ${repair ? 'red' : 'green'}`;
    $('as-state').textContent = repair ? repair.badge : 'Connected';
    $('as-about').textContent = aboutWords(state);

    $('as-setup').hidden = !!state;
    $('as-setup').textContent = info.domain ? 'Set up' : 'Connect a domain';
    $('as-ro-off').hidden = !!state || !info.state;
    $('as-test').hidden = !state;
    $('as-change').hidden = !state;

    say('as-broken', repair ? `${state.problemText} Active Directory pages are read-only until this is fixed.` : '');
    $('as-fix-row').hidden = !repair;
    if (repair) {
      $('as-fix-title').textContent = repair.button;
      $('as-fix-text').textContent = repair.about;
      $('as-fix').textContent = repair.button;
    }
  }

  function passwordWords(state) {
    if (state.rotates) {
      const last = R.when(state.passwordSet || state.at);
      const about = `Changed by ${R.app()} every 30 days. Last changed ${last}. Next change ${R.when(state.passwordNext)}.`;
      return [about, ''];
    }
    if (state.made) {
      return ['A long random password. Set to never expire.', 'Never expires'];
    }
    return [`Managed by you. ${R.app()} stores the password encrypted and does not change it.`, 'Managed by you'];
  }

  function drawPassword(state) {
    const [about, value] = passwordWords(state);
    $('as-password-text').textContent = about;
    $('as-password-value').textContent = value;
    $('as-rotate').hidden = !state.rotates;

    const stays = state.made ? ' The account and its permissions remain in AD until you delete them.' : '';
    $('adset-stop-title').textContent = 'Disconnect service account';
    $('adset-stop-text').textContent = `${state.account}: ${R.app()} deletes the stored password and stops using the account.${stays}`;
  }

  // --- where new things go ---
  function groupChip(group, canRemove) {
    const name = esc(group.name);
    if (!canRemove) {
      return `<span class="uchip pj-chip">${name}</span>`;
    }
    const attributes = `data-as-drop="${esc(group.dn)}" aria-label="Remove ${name}"`;
    return `<span class="uchip pj-chip">${name}<button type="button" class="icon" ${attributes}>${svg('x')}</button></span>`;
  }

  function drawGroups() {
    const state = account();
    const canChange = !state.problem;
    const chips = (state.newUserGroups || []).map((group) => groupChip(group, canChange));
    const find = canChange ? R.findadd.box('data-as-find', 'Find a group by name') : '';
    $('as-groups').innerHTML = chips.join('') + find;
  }

  function lockDefaults(isLocked) {
    for (const id of Object.keys(DEFAULTS)) {
      $(id).disabled = isLocked;
    }
  }

  async function readGroups() {
    try {
      allGroups = await R.keep('/api/ad/groups', 60000);
    } catch {
      // the find box says No group matches
    }
  }

  async function drawDefaults(state) {
    lockDefaults(true);
    $('adset-share').value = state.archiveShare || '';
    say('as-new-problem', '');
    say('as-leave-problem', '');
    drawGroups();

    // can't be read or saved while its sign-in fails
    if (state.problem) {
      return;
    }

    readGroups();
    await directory.fillPlaces($('adset-ou'), state.newUsers, 'adset-problem');
    const places = $('adset-ou').innerHTML;
    $('adset-gou').innerHTML = places;
    $('adset-cou').innerHTML = places;
    $('adset-lou').innerHTML = `<option value="">Not set</option>${places}`;
    $('adset-gou').value = state.newGroups || state.newUsers;
    $('adset-cou').value = state.newComputers || '';
    $('adset-lou').value = state.leaverOu || '';
    lockDefaults(false);
  }

  function draw() {
    const state = account();
    drawAccount(state);
    for (const id of ['as-password-row', 'as-alert-row']) {
      $(id).hidden = !state;
    }
    for (const id of ['as-new', 'as-leave', 'as-danger']) {
      $(id).classList.toggle('gone', !state);
    }

    if (state) {
      drawPassword(state);
      drawDefaults(state);
    }
  }

  // --- reading it ---
  function showUnread(problem) {
    say('adset-problem', problem);
    // never read before, so take the placeholders away
    if ($('as-account').querySelector('.sk')) {
      $('as-account').textContent = 'Service account';
    }
    if ($('as-about').querySelector('.sk')) {
      $('as-about').textContent = '';
    }
  }

  async function read() {
    say('adset-problem', '');
    try {
      directory.info = await directory.readInfo();
    } catch (error) {
      showUnread(error.message);
      return;
    }
    draw();
  }

  document.addEventListener('rabbidlab:show', () => {
    if (isOpen()) {
      read();
    }
  });
  document.addEventListener('rabbidlab:ad', () => {
    if (!isOpen()) {
      return;
    }
    if (directory.info) {
      draw();
    } else {
      read();
    }
  });

  // --- the account's buttons ---
  $('as-setup').addEventListener('click', () => serviceAccount.open(directory.info?.domain));
  $('as-change').addEventListener('click', () => serviceAccount.open(directory.info.domain, account()));
  $('as-ro-off').addEventListener('click', () => serviceAccount.setReadOnly(false));

  $('as-test').addEventListener('click', async () => {
    const before = account();
    R.doing($('as-test'), 'Testing');
    R.toast('Testing sign-in', `${before.domain}…`, { stay: true });

    try {
      const { state } = await R.send('/api/ad/service/test', {});
      if (state.problem) {
        R.toast('Sign-in test failed.', state.problemText, { tone: 'warn' });
      } else {
        R.toast('Sign-in test passed.', `${before.account} signed in to ${before.domain}.`);
      }
      if ((state.problem || '') !== (before.problem || '')) {
        directory.accountChanged();
      }
    } catch (error) {
      R.toast('Could not test sign-in.', error.message, { tone: 'warn' });
    } finally {
      R.doing($('as-test'));
    }
  });

  $('as-rotate').addEventListener('click', async () => {
    R.doing($('as-rotate'), 'Changing');
    try {
      const { next } = await R.send('/api/ad/service/password', {});
      R.toast('Password changed.', `Next change on ${R.when(next)}.`);
      directory.accountChanged();
    } catch (error) {
      if (!error.cancelled) {
        R.toast('Could not change the password.', error.message, { tone: 'warn' });
      }
    } finally {
      R.doing($('as-rotate'));
    }
  });

  async function disconnect({ account: name, made }) {
    try {
      await R.send('/api/ad/disconnect', {});
      const stays = made ? ' If you no longer need the account, delete it in Active Directory Users and Computers.' : '';
      say('as-done', `${name} disconnected.${stays}`);
    } catch (error) {
      say('adset-problem', error.message);
      return;
    }
    directory.accountChanged();
  }

  $('adset-stop').addEventListener('click', () => {
    const state = account();
    const stays = state.made ? ` ${state.account} remains in AD until you delete it.` : '';
    R.sure(
      `Disconnect ${state.account}?`,
      `${R.app()} cannot make AD changes until a service account is set up again.${stays}`,
      'Disconnect',
      () => disconnect(state),
      { type: state.account },
    );
  });

  // --- saving a default ---
  async function saveDefault(field, value) {
    const problemId = OFFBOARDING.includes(field) ? 'as-leave-problem' : 'as-new-problem';
    say('as-done', '');
    try {
      await R.send('/api/ad/settings', { [field]: value });
      directory.info = await directory.readInfo();
      say(problemId, '');
    } catch (error) {
      say(problemId, error.message);
    }
  }

  for (const [id, field] of Object.entries(DEFAULTS)) {
    $(id).addEventListener('change', () => saveDefault(field, $(id).value));
  }

  const joinedGroups = () => (account().newUserGroups || []).map((group) => group.dn);

  async function saveGroups(groups) {
    await saveDefault('newUserGroups', groups);
    drawGroups();
  }

  R.findadd.on($('as-groups'), '[data-as-find]', {
    items() {
      const joined = joinedGroups();
      return allGroups.map((group) => ({
        id: group.dn,
        icon: 'users',
        name: group.name,
        sub: group.description || group.where || '',
        off: joined.some((dn) => sameText(dn, group.dn)) ? 'Added' : '',
      }));
    },
    none: (text) => `No group matches “${text}”.`,
    async pick(group) {
      await saveGroups([...joinedGroups(), group.id]);
      $('as-groups').querySelector('[data-as-find]').focus();
    },
  });
  $('as-groups').addEventListener('click', (event) => {
    const button = event.target.closest('[data-as-drop]');
    if (button) {
      saveGroups(joinedGroups().filter((dn) => dn !== button.dataset.asDrop));
    }
  });
})();
