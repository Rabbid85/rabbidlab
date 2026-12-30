// the sign-in page: setting the lab up the first time, and signing in from then on
(() => {
  const SignIn = window.RabbidLabSignIn;
  const { $, showError, send, showKind, goOn } = SignIn;
  const Brand = window.RabbidLabBrand;
  const asked = new URLSearchParams(location.search);

  // the answer of /api/signin
  let lab = null;

  // the window of Try it in Settings, back from the company
  function finishTry() {
    new BroadcastChannel('rabbidlab-company').postMessage('tried');
    window.close();
    // still here when nobody opened it from Settings
    setTimeout(() => location.replace('/#settings/signin'), 300);
  }

  function writtenIdle(minutes) {
    if (minutes % 60) {
      return `${minutes} minutes`;
    }
    return minutes === 60 ? '1 hour' : `${minutes / 60} hours`;
  }

  function showIdle() {
    const minutes = Number(asked.get('idle'));
    if (minutes > 0) {
      $('idle-text').textContent = `You were signed out after ${writtenIdle(minutes)} of inactivity.`;
      $('idle-note').hidden = false;
    }
  }

  function drawLook(brand) {
    SignIn.showLabBackground(brand.background);
    SignIn.showQuotes(brand);
  }

  function drawBrand() {
    const brand = Brand.apply(lab.brand);
    // the DEV sign beside the name says that part
    const product = lab.product.replace(/ Dev$/, '');
    const name = brand.name || product;
    SignIn.useAppName(name);
    document.title = `${lab.setUp ? 'Sign in to' : 'Set up'} ${name}`;
    for (const place of document.querySelectorAll('[data-product]')) {
      place.textContent = name;
    }

    // empty when it has a tag nobody knows before signing in, such as {username}
    const tagline = Brand.fill(brand.tagline, { hostname: lab.machine, version: lab.version, domain: lab.domain });
    $('side-tag').textContent = tagline || '';
    $('side-tag').hidden = !tagline;
    drawLook(brand);

    const foot = document.querySelector('[data-version]');
    foot.textContent = `${lab.machine} · ${lab.version}`;
    foot.title = `${product} ${lab.version} on ${lab.machine} (${lab.platform})`;
    document.body.classList.toggle('is-dev', lab.dev);
  }

  function drawSetUp() {
    $('heading').textContent = 'Set up';
    $('local-go').textContent = 'Create account';
    $('ad-go').textContent = 'Connect and sign in';
    $('confirm-row').hidden = false;

    $('local-user').value = 'admin';
    $('local-password-label').textContent = 'Password (at least 8 characters)';
    $('local-password').autocomplete = 'new-password';
  }

  function drawSignIn() {
    $('ad-context').hidden = false;
    $('other-kind').hidden = !lab.domain;
    $('local-context').hidden = !lab.domain;
    $('local-context-name').textContent = lab.machine;
    // Change has them now, a form with only two boxes is all it takes to sign in
    $('where-boxes').append($('ad-where'));

    if (lab.company) {
      $('co-mark').className = `co-mark ${lab.company.kind === 'google' ? 'g' : 'ms'}`;
      $('co-word').textContent = `Sign in with ${lab.company.word}`;
      $('co-go').addEventListener('click', () => {
        SignIn.rememberKind('ad');
        $('co-go').classList.add('going');
      });
    }
  }

  // setting up from another computer takes the code first, there are no forms until then
  function needsSetupCode() {
    return !lab.setUp && lab.setupCode && lab.plain !== 'refused';
  }

  function firstKind() {
    if (lab.setUp) {
      return lab.domain && SignIn.lastKind() !== 'local' ? 'ad' : 'local';
    }
    return location.hash === '#ad' ? 'ad' : 'local';
  }

  function askSetupCode() {
    SignIn.hideForms();
    $('setup-form').hidden = false;
    $('setup-note').hidden = false;
    $('lead').textContent = 'Enter the setup code from the server.';
    $('lead').hidden = false;
    $('setup-code').focus();
  }

  async function sendSetupCode(event) {
    event.preventDefault();
    SignIn.useSetupCode($('setup-code').value.trim());
    const result = await send('/api/setup/code', {}, $('setup-go'));
    if (!result) {
      return;
    }

    $('setup-go').disabled = false;
    if (!result.ok) {
      SignIn.useSetupCode('');
      showError(result.problem);
      return;
    }

    lab.thisDomain = result.answer.thisDomain;
    $('setup-form').hidden = true;
    $('setup-note').hidden = true;
    $('other-kind').hidden = false;
    showKind(firstKind());
  }

  // with AllowPlainHttp it's only a warning, without it nobody signs in from another computer
  function showPlainHttp() {
    const isRefused = lab.plain === 'refused';
    $('plain-note').textContent = isRefused
      ? `This console uses plain HTTP, so your password and session would be sent over the network unencrypted. Open the console at its HTTPS address (such as https://${location.hostname}). To set up HTTPS, run Setup again and select a certificate, or put an HTTPS reverse proxy in front of the console.`
      : 'This console uses plain HTTP. Your password and session are sent over the network unencrypted. An administrator allowed this with AllowPlainHttp.';
    $('plain-note').classList.toggle('warn', !isRefused);
    $('plain-note').hidden = false;
    if (isRefused) {
      SignIn.hideForms();
    }
  }

  async function sendPassword(kind, url, body) {
    const button = $(`${kind}-go`);
    const result = await send(url, body, button);
    if (!result) {
      return;
    }

    SignIn.clearPasswords();
    if (result.ok) {
      // off while the card fades away, or Enter signs in a second time
      button.disabled = goOn(result.answer);
      return;
    }

    button.disabled = false;
    showError(result.problem);
    SignIn.holdBack(kind, result.answer);
  }

  function signIn(kind, more) {
    SignIn.rememberKind(SignIn.pickedKind());
    sendPassword(kind, '/api/signin', {
      username: $(`${kind}-user`).value,
      password: $(`${kind}-password`).value,
      ...more,
      code: SignIn.unlockCode(kind),
    });
  }

  function sendLocal(event) {
    event.preventDefault();
    if (lab.setUp) {
      signIn('local', { local: true });
      return;
    }

    const username = $('local-user').value;
    const password = $('local-password').value;
    if (password !== $('local-confirm').value) {
      showError('The passwords don\'t match.');
      return;
    }
    sendPassword('local', '/api/setup/local', { username, password });
  }

  function sendDirectory(event) {
    event.preventDefault();
    const { domain, server } = SignIn.where();
    if (lab.setUp) {
      signIn('ad', { server, domain: domain === lab.domain ? undefined : domain });
      return;
    }

    sendPassword('ad', '/api/setup/directory', {
      domain,
      server,
      username: $('ad-user').value,
      password: $('ad-password').value,
    });
  }

  // back from Microsoft or Google, true when the page goes on from here
  async function finishCompany(said) {
    // or a refresh asks again
    history.replaceState(null, '', location.pathname);
    if (said === 'gone') {
      showError('The sign-in timed out, or was started in another tab. Try again.');
      return false;
    }

    const result = await send('/api/signin/company', {}, $('co-go'));
    if (result?.ok) {
      goOn(result.answer);
      return true;
    }

    if (result) {
      showError(result.problem);
    }
    return false;
  }

  function drawForms() {
    if (lab.setUp) {
      drawSignIn();
    } else {
      drawSetUp();
    }

    SignIn.startDomain(lab, SignIn.forgetBefore);
    SignIn.startKind(lab);
    if (needsSetupCode()) {
      showKind('local');
      askSetupCode();
    } else {
      showKind(firstKind());
    }

    if (lab.plain) {
      showPlainHttp();
    }
  }

  async function open() {
    const wasDeclined = asked.has('declined');
    if (wasDeclined) {
      history.replaceState(null, '', 'signin.html');
    }

    const answer = await SignIn.getJson('/api/signin');
    lab = answer.body;
    if (lab.user) {
      SignIn.openConsole();
      return;
    }

    drawBrand();
    drawForms();
    // hidden until now, so nothing on it moves
    document.body.classList.remove('loading');
    SignIn.startUpdates();

    const said = asked.get('company');
    if (said && await finishCompany(said)) {
      return;
    }
    if (lab.notice && lab.plain !== 'refused') {
      SignIn.offerNotice(lab.notice, wasDeclined);
    }
  }

  function start() {
    // whoever signs in now starts as themselves
    SignIn.tryStorage(() => sessionStorage.removeItem('rabbidlab.preview'));
    // the last name used to be kept here, it shouldn't stay in a browser
    SignIn.tryStorage(() => localStorage.removeItem('rabbidlab.lastperson'));

    SignIn.startBoxes();
    SignIn.startSide();
    SignIn.startLook();
    drawLook(Brand.now);
    showIdle();

    SignIn.startCode();
    SignIn.startNotice();
    SignIn.startWaits();
    SignIn.startWhere();
    $('setup-form').addEventListener('submit', sendSetupCode);
    $('local-form').addEventListener('submit', sendLocal);
    $('ad-form').addEventListener('submit', sendDirectory);

    open().catch(() => {
      document.body.classList.remove('loading');
      showError(SignIn.unreachable('refresh the page'));
    });
  }

  if (asked.has('tried')) {
    finishTry();
  } else {
    start();
  }
})();
