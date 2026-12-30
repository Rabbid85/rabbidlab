// Your own account: the chip and its menu at the top right, and Settings, Account with where you're signed in and your password.
(() => {
  const R = window.RabbidLab;
  const { $, busy, esc, get, initials, say, send, shortAgo, when } = R;

  // who is signed in, and how
  function howSignedIn({ source, username, domain: ownDomain, server }, { domain: serverDomain }) {
    if (source === 'windows') {
      return {
        icon: 'monitor',
        title: 'Signed in with a Windows account',
        where: `On ${ownDomain}`,
        name: username,
        about: `Windows · ${username}`,
      };
    }
    if (source !== 'ad') {
      const account = `${R.app()} account`;
      return {
        icon: 'server',
        title: 'Signed in with a local account',
        where: 'Stored on this server',
        name: account,
        about: account,
      };
    }

    const domain = ownDomain || serverDomain;
    const controller = server && server !== domain ? server : '';
    return {
      icon: 'globe',
      title: 'Signed in with Active Directory',
      where: controller ? `${domain} · via ${controller.split('.')[0].toUpperCase()}` : domain,
      controller,
      name: `${username}@${domain}`,
      about: `Active Directory · ${username}@${domain}`,
    };
  }

  // everyone has User, it only shows when it's all they have
  function shownRoles({ roles }) {
    const others = roles.filter((role) => role.id !== 'user');
    return others.length ? others : roles;
  }

  function roleButton(role) {
    return `
      <button type="button" class="rchip" data-my-role="${esc(role.id)}" data-color="${esc(role.color)}">${esc(role.name)}</button>`;
  }

  function draw(user, server) {
    const name = user.name || R.personName(user.username);
    const how = howSignedIn(user, server);
    const roles = shownRoles(user);

    $('avatar').textContent = initials(name);
    $('account-name').textContent = name;
    $('account-role').textContent = roles[0]?.name || '';
    $('account').hidden = false;

    $('avatar-big').textContent = initials(name);
    $('menu-name').textContent = name;
    $('menu-user').textContent = how.name;
    $('menu-roles').innerHTML = roles.map(roleButton).join('');
    R.paint($('menu-roles'));
    $('menu-how-icon').firstElementChild.setAttribute('href', `#i-${how.icon}`);
    $('menu-how').textContent = how.title;
    $('menu-where').textContent = how.where;
    $('menu-where').title = how.controller || '';
    $('menu-password').hidden = user.source !== 'local';

    $('acc-name').textContent = name;
    $('acc-user').textContent = user.username;
    $('acc-how').textContent = how.about;
    $('acc-password-row').hidden = user.source !== 'local';
  }

  async function readSessions() {
    const own = R.me().username.toLowerCase();
    const sessions = (await get('/api/sessions')).filter(({ username }) => username.toLowerCase() === own);
    $('menu-sessions').textContent = sessions.length || '';
    return sessions;
  }

  function sessionRow(session) {
    const isHere = /^(::1|127\.|::ffff:127\.)/.test(session.address || '');
    const about = [
      isHere ? 'This computer' : session.address,
      `Signed in ${when(session.started)}`,
      `last seen ${shortAgo(session.lastSeen)}`,
    ];
    const act = session.current ? 'data-signout' : 'data-end';
    return `
      <div class="ds-row" data-session="${esc(session.id)}">
        <div class="ds-l">
          <b>${esc(session.device)}${session.current ? '<span class="ds-scope">This browser</span>' : ''}</b>
          <span>${esc(about.filter(Boolean).join(' · '))}</span>
        </div>
        <div class="ds-r"><button type="button" class="ds-btn" ${act}>Sign out</button></div>
      </div>`;
  }

  async function drawSessions() {
    let sessions;
    try {
      sessions = await readSessions();
    } catch (error) {
      $('acc-sessions').innerHTML = '';
      say('acc-sessions-problem', error.message);
      return;
    }

    say('acc-sessions-problem', '');
    // this browser first
    sessions.sort((a, b) => b.current - a.current);
    $('acc-sessions').innerHTML = sessions.map(sessionRow).join('') || '<p class="ds-empty">No active sessions.</p>';
  }

  async function endSession(id) {
    busy($('acc-sessions'), 'Signing out the session…');
    let problem = '';
    try {
      await send(`/api/sessions/${encodeURIComponent(id)}/signout`);
    } catch (error) {
      problem = error.message;
    }
    busy($('acc-sessions'), '');
    await drawSessions();
    if (problem) {
      say('acc-sessions-problem', problem);
    }
  }

  $('acc-sessions').addEventListener('click', (event) => {
    if (event.target.closest('[data-signout]')) {
      R.session.signOut();
    } else if (event.target.closest('[data-end]')) {
      endSession(event.target.closest('[data-session]').dataset.session);
    }
  });

  function setMenu(isOpen) {
    $('account-menu').hidden = !isOpen;
    $('account-chip').setAttribute('aria-expanded', String(isOpen));
    if (isOpen) {
      // only the number in the menu, it can do without
      readSessions().catch(() => {});
    }
  }

  $('account-chip').addEventListener('click', () => setMenu($('account-menu').hidden));
  $('account-menu').addEventListener('click', (event) => {
    if (event.target.closest('a, #menu-password, [data-my-role]')) {
      setMenu(false);
    }
  });
  document.addEventListener('click', (event) => {
    if (!$('account-menu').hidden && !$('account').contains(event.target)) {
      setMenu(false);
    }
  });
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !$('account-menu').hidden) {
      setMenu(false);
      $('account-chip').focus();
    }
  });
  $('signout').addEventListener('click', R.session.signOut);

  // a new password ends every session of theirs, this one too
  function openPassword() {
    $('mypw-current').value = '';
    $('mypw-new').value = '';
    say('mypw-problem', '');
    $('mypw-dialog').showModal();
    $('mypw-current').focus();
  }

  async function savePassword() {
    say('mypw-problem', '');
    $('mypw-save').disabled = true;
    busy($('mypw-dialog'), 'Changing your password…');
    try {
      await send('/api/me/password', { current: $('mypw-current').value, password: $('mypw-new').value });
    } catch (error) {
      say('mypw-problem', error.message);
      busy($('mypw-dialog'), '');
      $('mypw-save').disabled = false;
      return;
    }
    location.replace('/signin.html');
  }

  $('menu-password').addEventListener('click', openPassword);
  $('acc-password').addEventListener('click', openPassword);
  $('mypw-cancel').addEventListener('click', () => $('mypw-dialog').close());
  $('mypw-save').addEventListener('click', savePassword);

  document.addEventListener('rabbidlab:show', ({ detail: [page, name] }) => {
    if (page === 'settings' && name === 'account') {
      drawSessions();
    }
  });
  R.ahead(async () => {
    if (R.where()[1] !== 'account') {
      await drawSessions();
    }
  });

  R.myAccount = { draw, shownRoles };
})();
