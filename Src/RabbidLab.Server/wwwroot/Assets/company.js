// Company accounts in Settings, Sign-in: setting up Microsoft or Google sign-in, trying it and turning it on
(() => {
  const R = window.RabbidLab;
  const {
    $, esc, get, send, say, sure, toast, when, doing,
  } = R;

  const COMPANIES = {
    microsoft: {
      name: 'Microsoft 365',
      word: 'Microsoft',
      lead: 'Your tenant only.',
      needs: 'so Microsoft needs an app registration of your own for it. It takes about five minutes in the Microsoft Entra admin center.',
      steps: [
        'Under App registrations, add a new registration for accounts in this organizational directory only, with a Web redirect URI of the address below.',
        'Under Token configuration, add the optional claims onprem_sid and amr to the ID token. onprem_sid says which AD account it is; amr says whether a second step was done.',
        'Under Certificates & secrets, add a client secret and copy its value. Sign-in stops when it expires, until a new one is saved here.',
      ],
      matching: 'An AD account synced to Microsoft 365 signs in as itself, matched by its SID. A cloud-only account cannot use it.',
      claim: 'Add the amr claim',
    },
    google: {
      name: 'Google Workspace',
      word: 'Google',
      lead: 'Your Workspace only.',
      needs: 'so Google needs an app of your own for it. It takes about five minutes in the Google Cloud console.',
      steps: [
        'In Google Auth Platform, in a project of yours, make an app with Internal as its audience, so only your Workspace can use it.',
        'Add a client of the Web application type, with the address below as an authorized redirect URI.',
        'Under Settings, Advanced settings, turn on Authentication strength claims. Without it Google never says whether a second step was done.',
      ],
      matching: 'A Google account signs in as the AD account with the same email the first time, and from then on by Google\'s own ID for it, so a changed email cannot move it to someone else.',
      claim: 'Turn on Authentication strength claims',
    },
  };
  const SAVED_SECRET = 'Saved. Leave empty to keep it';

  // the answer of /api/settings/signin/company
  let setup = null;
  // which company the window is for
  let kind = '';
  let watching = 0;

  function says() {
    if (!setup.domain) {
      return 'For Active Directory accounts. Set up Active Directory first.';
    }
    if (!setup.live) {
      return 'Nobody: everyone signs in with a password and the code from the authenticator app.';
    }
    const { word } = COMPANIES[setup.live.kind];
    return `Each AD account is set to ${word} or to its password and code, in Roles and people. Local accounts keep their password and code.`;
  }

  function usedBy() {
    if (!setup.people) {
      return 'Nobody has signed in with it yet.';
    }
    const people = setup.people === 1 ? '1 person has' : `${setup.people} people have`;
    return `${people} signed in with it, the last on ${when(setup.last)}.`;
  }

  function drawLive() {
    const { live } = setup;
    const place = live.kind === 'microsoft' ? 'your tenant' : live.domain;
    const accounts = setup.set === 1 ? '1 account is' : `${setup.set} accounts are`;
    $('co-live-head').textContent = `${live.name} sign-in is on`;
    $('co-live-text').textContent = [
      `For ${place} since ${when(live.at)}, turned on by ${R.personName(live.by)}.`,
      `${accounts} set to it.`,
      usedBy(),
      `When ${COMPANIES[live.kind].word} skips its own second step, ${R.app()} asks for its code.`,
    ].join(' ');
    $('co-change').hidden = !setup.admin;
  }

  function draw() {
    $('co-kind').value = setup.live ? setup.live.kind : '';
    $('co-kind').disabled = !setup.admin || !setup.domain;
    $('co-says').textContent = says();
    $('co-live').hidden = !setup.live;
    if (setup.live) {
      drawLive();
    }
  }

  async function read() {
    try {
      setup = await get('/api/settings/signin/company');
      say('co-problem', '');
      draw();
      if ($('co-dialog').open) {
        drawTried();
      }
    } catch (error) {
      say('co-problem', error.message);
    }
  }

  function secondStep(step) {
    const { word, claim } = COMPANIES[kind];
    if (step === 'done') {
      return `${word} said a second step was done.`;
    }
    if (step === 'skipped') {
      return `${word} said no second step was done, so ${R.app()} asks for its code.`;
    }
    return `${word} did not say whether a second step was done, so ${R.app()} asks for its code every time. ${claim} to change that.`;
  }

  function triedWords(tried) {
    if (!tried) {
      return `Try it opens ${COMPANIES[kind].word} in a new window, where you sign in with your own account. Nobody is signed in here.`;
    }
    if (!tried.ok) {
      return tried.problem;
    }
    return `It works. ${tried.email} came back as ${tried.account}. ${secondStep(tried.step)}`;
  }

  // the line is always there, so the window keeps its size
  function drawTried() {
    const isThisDraft = setup.draft?.kind === kind;
    const tried = isThisDraft ? setup.tried : null;
    const isWorking = !!tried?.ok;
    $('co-tried').textContent = triedWords(tried);
    $('co-tried').classList.toggle('ok', isWorking);
    $('co-tried').classList.toggle('bad', !!tried && !isWorking);
    $('co-on').disabled = !isWorking;
  }

  function savedDetails() {
    return [setup.draft, setup.live].find((details) => details?.kind === kind);
  }

  function rules() {
    const { word, matching } = COMPANIES[kind];
    return [
      matching,
      'Turning it on switches nobody: each account is set to it in Roles and people, and from then on does not use its password here, except on the server itself.',
      `${word} only says who someone is; their role and lockout stay ${R.app()}'s.`,
    ].join(' ');
  }

  function openSetup(company) {
    kind = company;
    const {
      name, lead, needs, steps,
    } = COMPANIES[kind];
    const isMicrosoft = kind === 'microsoft';
    const saved = savedDetails();

    $('co-title').textContent = `Set up ${name} sign-in`;
    $('co-lead').textContent = `${lead} ${R.app()} runs on your server, ${needs}`;
    $('co-steps').innerHTML = steps.map((step) => `<li>${esc(step)}</li>`).join('');
    $('co-back').textContent = setup.back || 'Open the console at its HTTPS address first. Microsoft and Google only send people back to an HTTPS address.';

    $('co-tenant-row').hidden = !isMicrosoft;
    $('co-domain-row').hidden = isMicrosoft;
    $('co-tenant').value = saved?.tenant || '';
    $('co-domain').value = saved?.domain || setup.domain;
    $('co-client').value = saved?.clientId || '';
    $('co-secret').value = '';
    $('co-secret').placeholder = saved ? SAVED_SECRET : '';

    $('co-rules').textContent = rules();
    $('co-on').textContent = setup.live ? 'Save' : 'Turn on';
    say('co-dlg-problem', '');
    drawTried();
    $('co-dialog').showModal();
    $(isMicrosoft ? 'co-tenant' : 'co-domain').focus();
  }

  function finishTry() {
    clearInterval(watching);
    doing($('co-try'));
    read();
  }

  function showProblem(error) {
    if (!error.cancelled) {
      say('co-dlg-problem', error.message);
    }
  }

  async function saveDraft() {
    await send('/api/settings/signin/company/setup', {
      kind,
      tenant: $('co-tenant').value,
      domain: $('co-domain').value,
      clientId: $('co-client').value,
      secret: $('co-secret').value,
    });
    $('co-secret').value = '';
    $('co-secret').placeholder = SAVED_SECRET;
  }

  async function tryIt() {
    // opened right in the click, later the browser blocks it
    const popup = window.open('', 'rabbidlab-try', 'popup,width=520,height=700');
    doing($('co-try'), 'Trying');
    say('co-dlg-problem', '');
    try {
      await saveDraft();
      if (!popup) {
        throw new Error('The browser blocked the window. Allow pop-ups for this console, then select Try it again.');
      }

      popup.location = '/api/signin/company/start?try=1';
      clearInterval(watching);
      watching = setInterval(() => {
        if (popup.closed) {
          finishTry();
        }
      }, 700);
    } catch (error) {
      popup?.close();
      doing($('co-try'));
      showProblem(error);
    }
  }

  async function turnOn() {
    const { name } = COMPANIES[kind];
    const isReplacing = !!setup.live;
    doing($('co-on'), isReplacing ? 'Saving' : 'Turning on');
    try {
      await send('/api/settings/signin/company/on', {});
      $('co-dialog').close();
      if (isReplacing) {
        toast(`${name} sign-in is saved.`, 'The accounts set to it stay set to it.');
      } else {
        toast(`${name} sign-in is on.`, 'Nobody is switched yet. Set who uses it in Roles and people, under People.');
      }
    } catch (error) {
      showProblem(error);
    }
    doing($('co-on'));
    read();
  }

  async function turnOff(name) {
    try {
      await send('/api/settings/signin/company/off', {});
      toast(`${name} sign-in is off.`, 'Every AD account signs in with its password and code from its next sign-in.');
    } catch (error) {
      if (!error.cancelled) {
        toast('Could not turn it off.', error.message, { tone: 'warn' });
      }
    }
    read();
  }

  // the box stays on what is on now, picking one only opens its window
  function pickCompany() {
    const picked = $('co-kind').value;
    $('co-kind').value = setup.live ? setup.live.kind : '';
    if (picked) {
      openSetup(picked);
      return;
    }

    if (setup.live) {
      const { name } = setup.live;
      sure(
        `Turn off ${name} sign-in?`,
        'Every account set to it signs in with its password and the code from the authenticator app again, from its next sign-in. Nobody is signed out now, and nobody stays set to it.',
        'Turn off',
        () => turnOff(name),
        { safe: true },
      );
    }
  }

  document.addEventListener('rabbidlab:show', ({ detail: [page, section] }) => {
    if (page === 'settings' && section === 'signin') {
      read();
    }
  });
  // from the window of Try it, signin.js sends it
  new BroadcastChannel('rabbidlab-company').onmessage = finishTry;

  $('co-kind').addEventListener('change', pickCompany);
  $('co-change').addEventListener('click', () => openSetup(setup.live.kind));
  $('co-dialog').addEventListener('close', draw);
  $('co-cancel').addEventListener('click', () => $('co-dialog').close());
  $('co-try').addEventListener('click', tryIt);
  $('co-on').addEventListener('click', turnOn);
})();
