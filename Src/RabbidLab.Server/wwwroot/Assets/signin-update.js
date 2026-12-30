// what the foot of the card says about an update, nothing while there is none
(() => {
  const { $ } = window.RabbidLabSignIn;

  let timer = 0;
  let version = '';
  let runningVersion = '';
  let isUnderWay = false;
  let installingSince = 0;
  let moving = 0;

  function say({ text, tone, canInstall = false }) {
    $('update-text').textContent = text;
    $('update').className = `update ${tone}`;
    $('update').hidden = false;
    $('update-install').hidden = !canInstall;
  }

  function hideBar() {
    $('update-bar').hidden = true;
  }

  function drawBar(percent) {
    $('update-bar').hidden = false;
    $('update-fill').style.width = `${Math.min(100, percent)}%`;
  }

  function stopMoving() {
    clearInterval(moving);
    moving = 0;
  }

  // the server is gone for about a minute, the last third of the bar creeps on without it
  function moveBar() {
    const elapsed = Date.now() - installingSince;
    drawBar(66 + 32 * (1 - Math.exp(-elapsed / 12000)));
  }

  function showInstalling() {
    installingSince ||= Date.now();
    moveBar();
    moving ||= setInterval(moveBar, 250);
    say({ text: `Installing version ${version}. This page reloads when the update is complete.`, tone: 'busy' });
  }

  function wordsFor({ status, available, installHere }) {
    const words = {
      waiting: { text: `Version ${available} will install shortly.`, tone: 'busy' },
      downloading: { text: `Downloading version ${available}…`, tone: 'busy' },
      failed: { text: `Version ${available} failed to install. Sign in for details.`, tone: 'bad' },
    };

    // most people who sign in can't install it and would only ask about it
    if (installHere) {
      words.available = { text: `Version ${available} is available.`, tone: 'busy', canInstall: true };
    }
    return words[status];
  }

  function draw(update) {
    version = update.available || version;
    isUnderWay = ['waiting', 'downloading', 'installing'].includes(update.status);

    if (update.status === 'installing') {
      // counted from when the server began, so every open page shows the same
      if (update.installingFor != null) {
        installingSince = Date.now() - update.installingFor * 1000;
      }
      showInstalling();
      return;
    }

    stopMoving();
    installingSince = 0;
    if (update.status === 'downloading') {
      const share = update.total ? (update.downloaded || 0) / update.total : 0;
      drawBar(4 + 62 * share);
    } else {
      hideBar();
    }

    const words = wordsFor(update);
    if (words) {
      say(words);
    } else {
      $('update').hidden = true;
    }
  }

  function finish(newVersion) {
    stopMoving();
    drawBar(100);
    say({ text: `Update installed. Now running version ${newVersion}.`, tone: 'ok' });
    setTimeout(() => location.reload(), 1500);
  }

  // on opening, the server looks for a new version itself when it hasn't for a minute
  async function check(isOpening = false) {
    clearTimeout(timer);
    let isBusy = isUnderWay;
    try {
      const url = `/api/update/watch?opened=${isOpening}&wait=${isOpening}`;
      const response = await fetch(url, { headers: { Accept: 'application/json' } });
      if (!response.ok) {
        throw new Error(response.statusText);
      }

      const update = await response.json();
      if (runningVersion && update.version !== runningVersion) {
        finish(update.version);
        return;
      }

      runningVersion = update.version;
      draw(update);
      isBusy = update.checking || isUnderWay;
    } catch {
      // no answer in the middle of an update, it's starting again as the new version
      if (isUnderWay) {
        showInstalling();
      }
    }
    timer = setTimeout(check, isBusy ? 1000 : 30000);
  }

  async function install() {
    say({ text: `Starting the update to version ${version}…`, tone: 'busy' });
    drawBar(4);
    try {
      const response = await fetch('/api/update/watch/install', {
        method: 'POST',
        headers: { 'X-Rabbid-Lab': '1', Accept: 'application/json' },
      });
      const update = await response.json();
      if (response.ok) {
        draw(update);
      } else {
        hideBar();
        say({ text: update.error || response.statusText, tone: 'bad' });
      }
    } catch {
      // the check below says where it stands
    }
    check();
  }

  function startUpdates() {
    $('update-install').addEventListener('click', install);
    check(true);
  }

  Object.assign(window.RabbidLabSignIn, { startUpdates });
})();
