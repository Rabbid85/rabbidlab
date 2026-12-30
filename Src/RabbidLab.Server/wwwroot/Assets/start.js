// Starting the page: who is signed in decides what shows, and the page comes up once it has read what's on it.
(() => {
  const R = window.RabbidLab;
  const { $, get, has } = R;

  let failures = 0;
  let isStarted = false;

  // in a preview this is the other person, and a bar over the page says so
  function drawPreview({ preview, previews }) {
    document.body.classList.toggle('previews', previews);
    $('viewas').hidden = !preview;
    $('viewas-name').textContent = preview?.name || '';
    $('viewas-what').textContent = preview?.title ? `, ${preview.title}` : '';
  }

  function drawAbout(answer) {
    $('top-version').textContent = answer.version;
    document.body.classList.toggle('is-dev', answer.dev);
    R.lab.setProduct(answer.product);
  }

  function showPage(answer) {
    const { user } = answer;
    R.lab.setTagValues({
      name: user.name || R.personName(user.username),
      username: user.username,
      hostname: answer.machine,
      domain: user.domain || answer.domain,
      version: answer.version,
      role: R.myAccount.shownRoles(user)[0]?.name,
    });
    window.RabbidLabBrand.apply(answer.brand);
    R.myAccount.draw(user, answer);
    R.pages.show();
    if (has('updates.view')) {
      R.updates.ask();
    }
    if (has('seats.view') || has('sessions.view')) {
      R.devices.reload();
    }
    document.dispatchEvent(new CustomEvent('rabbidlab:me', { detail: user }));
  }

  function finish() {
    if (isStarted) {
      return;
    }

    isStarted = true;
    document.body.classList.remove('booting');
    setTimeout(() => $('boot-wait')?.remove(), 300);
    R.opening.finish();
    R.requests.readAhead();
  }

  function hasPlaceholders() {
    return [...document.querySelectorAll('.main .page:not([hidden]) .sk')].some((each) => each.offsetWidth > 0);
  }

  // the page's first reads are back. a slow one for some other page doesn't hold it up
  function finishWhenRead() {
    const from = Date.now();
    let quietLooks = 0;

    function look() {
      quietLooks = R.requests.isWaiting() ? 0 : quietLooks + 1;
      const waited = Date.now() - from;
      if (quietLooks >= 2 || waited > 4000 || (waited > 1500 && !hasPlaceholders())) {
        finish();
      } else {
        setTimeout(look, 25);
      }
    }
    look();
  }

  function startAgain() {
    failures += 1;
    if (failures > 1) {
      R.connection.show();
      document.addEventListener('rabbidlab:online', start, { once: true });
      return;
    }

    // one hiccup only gets the loading screen
    const words = document.querySelector('#boot-wait .boot-words span');
    if (words) {
      words.textContent = `Connecting to ${R.connection.serverName()}`;
    }
    setTimeout(start, 2000);
  }

  async function start() {
    let answer;
    try {
      answer = await get('/api/signin');
    } catch {
      if (!R.session.isOver()) {
        startAgain();
      }
      return;
    }

    const { user } = answer;
    if (!user) {
      R.session.toSignIn();
      return;
    }

    R.session.setIdleMinutes(answer.idle);
    drawAbout(answer);
    drawPreview(user);
    document.body.classList.toggle('ad-scoped', user.adScoped);
    R.access.signIn(user);
    R.opening.signedIn(answer.version);
    try {
      showPage(answer);
    } catch (error) {
      // the opening screen waits for this, so the page comes up without what went wrong
      console.error('Rabbid Lab: starting the page went wrong', error);
    }
    finishWhenRead();
  }

  // Settings, About
  async function readAbout() {
    try {
      const { product, repository, server, startedAt, version } = await get('/api/status');
      $('ab-version').textContent = `${product.replace(/ Dev$/, '')} ${version}`;
      $('ab-server').textContent = server;
      $('ab-since').textContent = R.when(startedAt);
      $('ab-repo').href = repository;
      $('ab-repo-text').textContent = repository.replace(/^https?:\/\//, '');
    } catch {
      // the lines stay empty, opening it again asks again
    }
  }

  $('viewas-stop').addEventListener('click', () => R.previewAs(''));
  $('va-start').addEventListener('click', () => R.preview.choose($('va-start'), '#overview'));
  document.addEventListener('rabbidlab:show', ({ detail: [page, name] }) => {
    if (page === 'settings' && name === 'about') {
      readAbout();
    }
  });

  // when every other script is there
  document.addEventListener('DOMContentLoaded', start);
})();
