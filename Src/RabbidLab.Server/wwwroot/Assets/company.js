// Company accounts (CompanySignIn.cs): Settings, Sign-in. Pick Microsoft 365 or Google Workspace, set it up, try it with your own account, then turn it on. Who signs in with it is set on each account (signwith.js).
(() => {
  const R = window.RabbidLab;
  const { $, esc, get, send, say, sure, toast, when, doing } = R;
  if (!$('co-dialog')) return;

  const NAME = { microsoft: 'Microsoft 365', google: 'Google Workspace' };
  const WORD = { microsoft: 'Microsoft', google: 'Google' };
  const LEAD = {
    microsoft: () => `Your tenant only. ${R.app()} runs on your server, so Microsoft needs an app registration of your own for it. It takes about five minutes in the Microsoft Entra admin center.`,
    google: () => `Your Workspace only. ${R.app()} runs on your server, so Google needs an app of your own for it. It takes about five minutes in the Google Cloud console.`,
  };
  const STEPS = {
    microsoft: [
      'Under App registrations, add a new registration for accounts in this organizational directory only, with a Web redirect URI of the address below.',
      'Under Token configuration, add the optional claims onprem_sid and amr to the ID token. onprem_sid says which AD account it is; amr says whether a second step was done.',
      'Under Certificates & secrets, add a client secret and copy its value. Sign-in stops when it expires, until a new one is saved here.',
    ],
    google: [
      'In Google Auth Platform, in a project of yours, make an app with Internal as its audience, so only your Workspace can use it.',
      'Add a client of the Web application type, with the address below as an authorized redirect URI.',
      'Under Settings, Advanced settings, turn on Authentication strength claims. Without it Google never says whether a second step was done.',
    ],
  };
  const RULES = (k) => `${k === 'microsoft' ? 'An AD account synced to Microsoft 365 signs in as itself, matched by its SID. A cloud-only account cannot use it.'
    : 'A Google account signs in as the AD account with the same email the first time, and from then on by Google\'s own ID for it, so a changed email cannot move it to someone else.'}`
    + ` Turning it on switches nobody: each account is set to it in Roles and people, and from then on does not use its password here, except on the server itself. ${WORD[k]} only says who someone is; their role, lockout and panic mode stay ${R.app()}'s.`;
  const STEP = (k, step) => (step === 'done' ? `${WORD[k]} said a second step was done.`
    : step === 'skipped' ? `${WORD[k]} said no second step was done, so ${R.app()} asks for its code.`
      : `${WORD[k]} did not say whether a second step was done, so ${R.app()} asks for its code every time. ${k === 'microsoft' ? 'Add the amr claim' : 'Turn on Authentication strength claims'} to change that.`);

  let now = null; // what /api/settings/signin/company says
  let kind = ''; // the window's company

  const draw = () => {
    const live = now?.live;
    $('co-kind').value = live?.kind || '';
    $('co-kind').disabled = !now?.admin || !now?.domain;
    $('co-says').textContent = !now?.domain ? 'For Active Directory accounts. Set up Active Directory first.'
      : live ? `Each AD account is set to ${WORD[live.kind]} or to its password and code, in Roles and people. Local accounts keep their password and code.`
        : 'Nobody: everyone signs in with a password and the code from the authenticator app.';
    $('co-live').hidden = !live;
    if (!live) return;
    $('co-live-head').textContent = `${live.name} sign-in is on`;
    const used = now.people ? `${now.people} ${now.people === 1 ? 'person has' : 'people have'} signed in with it, the last on ${when(now.last)}.` : 'Nobody has signed in with it yet.';
    $('co-live-text').textContent = `For ${live.kind === 'microsoft' ? 'your tenant' : live.domain} since ${when(live.at)}, turned on by ${live.by}. ${now.set === 1 ? '1 account is' : `${now.set} accounts are`} set to it. ${used} `
      + `When ${WORD[live.kind]} skips its own second step, ${R.app()} asks for its code.`;
    $('co-change').hidden = !now.admin;
  };
  const read = async () => {
    try {
      now = await get('/api/settings/signin/company');
      say('co-problem', '');
      draw();
      if ($('co-dialog').open) tried();
    } catch (e) {
      say('co-problem', e.message);
    }
  };
  document.addEventListener('rabbidlab:show', (e) => { if (e.detail[0] === 'settings' && e.detail[1] === 'signin') read(); });

  // --- The window: what to make at the company, its details, Try it, then Turn on ---
  // The line above the buttons is always there, so the window keeps its size: what Try it does, then what it found.
  const tried = () => {
    const t = now?.draft?.kind === kind ? now.tried : null;
    const line = $('co-tried');
    line.classList.toggle('ok', !!t?.ok);
    line.classList.toggle('bad', !!t && !t.ok);
    line.textContent = !t ? `Try it opens ${WORD[kind]} in a new window, where you sign in with your own account. Nobody is signed in here.`
      : t.ok ? `It works. ${t.email} came back as ${t.account}. ${STEP(kind, t.step)}` : t.problem;
    $('co-on').disabled = !t?.ok;
  };
  const open = (k) => {
    kind = k;
    const was = now.draft?.kind === k ? now.draft : now.live?.kind === k ? now.live : null;
    $('co-title').textContent = `Set up ${NAME[k]} sign-in`;
    $('co-lead').textContent = LEAD[k]();
    $('co-steps').innerHTML = STEPS[k].map((s) => `<li>${esc(s)}</li>`).join('');
    $('co-back').textContent = now.back || 'Open the console at its HTTPS address first. Microsoft and Google only send people back to an HTTPS address.';
    $('co-tenant-row').hidden = k !== 'microsoft';
    $('co-domain-row').hidden = k !== 'google';
    $('co-tenant').value = was?.tenant || '';
    $('co-domain').value = was?.domain || now.domain || '';
    $('co-client').value = was?.clientId || '';
    $('co-secret').value = '';
    $('co-secret').placeholder = was ? 'Saved. Leave empty to keep it' : '';
    $('co-rules').textContent = RULES(k);
    $('co-on').textContent = now.live ? 'Save' : 'Turn on';
    say('co-dlg-problem', '');
    tried();
    $('co-dialog').showModal();
    (k === 'microsoft' ? $('co-tenant') : $('co-domain')).focus();
  };
  $('co-cancel').addEventListener('click', () => $('co-dialog').close());
  $('co-dialog').addEventListener('close', draw);

  // Try it: what is typed is saved first (nobody signs in with it yet), then the company opens in a window of its own and its answer comes back here.
  let watching = 0;
  const back = () => {
    clearInterval(watching);
    doing($('co-try'));
    read();
  };
  try { new BroadcastChannel('rabbidlab-company').onmessage = (e) => { if (e.data === 'tried') back(); }; } catch { /* the window closing is seen instead */ }
  $('co-try').addEventListener('click', async () => {
    // Opened now, while the click still counts, or the browser blocks it; it goes to the company once the details are saved.
    const win = window.open('', 'rabbidlab-try', 'popup,width=520,height=700');
    doing($('co-try'), 'Trying');
    say('co-dlg-problem', '');
    try {
      await R.devices.confirmed(() => send('/api/settings/signin/company/setup', {
        kind, tenant: $('co-tenant').value, domain: $('co-domain').value, clientId: $('co-client').value, secret: $('co-secret').value,
      }));
      $('co-secret').value = '';
      $('co-secret').placeholder = 'Saved. Leave empty to keep it';
      if (!win) throw new Error('The browser blocked the window. Allow pop-ups for this console, then select Try it again.');
      win.location = '/api/signin/company/start?try=1';
      clearInterval(watching);
      watching = setInterval(() => { if (win.closed) back(); }, 700);
    } catch (e) {
      win?.close();
      doing($('co-try'));
      if (!e.cancelled) say('co-dlg-problem', e.message);
    }
  });

  $('co-on').addEventListener('click', async () => {
    const replacing = !!now.live;
    doing($('co-on'), replacing ? 'Saving' : 'Turning on');
    try {
      await R.devices.confirmed(() => send('/api/settings/signin/company/on', {}));
      $('co-dialog').close();
      toast(replacing ? `${NAME[kind]} sign-in is saved.` : `${NAME[kind]} sign-in is on.`,
        replacing ? 'The accounts set to it stay set to it.' : 'Nobody is switched yet. Set who uses it in Roles and people, under People.');
    } catch (e) {
      if (!e.cancelled) say('co-dlg-problem', e.message);
    }
    doing($('co-on'));
    read();
  });

  // The drop-down: a company opens its window, and stays as it was until that is turned on; Nobody asks before turning it off.
  $('co-kind').addEventListener('change', () => {
    const k = $('co-kind').value;
    $('co-kind').value = now?.live?.kind || '';
    if (k) {
      open(k);
      return;
    }
    if (!now?.live) return;
    const was = now.live;
    sure(`Turn off ${was.name} sign-in?`, 'Every account set to it signs in with its password and the code from the authenticator app again, from its next sign-in. Nobody is signed out now, and nobody stays set to it.', 'Turn off', async () => {
      try {
        await R.devices.confirmed(() => send('/api/settings/signin/company/off', {}));
        toast(`${was.name} sign-in is off.`, 'Every AD account signs in with its password and code from its next sign-in.');

      } catch (e) {
        if (!e.cancelled) toast('Could not turn it off.', e.message, { tone: 'warn' });
      }
      read();
    }, { safe: true });
  });
  $('co-change').addEventListener('click', () => { if (now?.live) open(now.live.kind); });
})();
