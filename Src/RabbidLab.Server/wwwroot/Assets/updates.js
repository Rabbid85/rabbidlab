// Updates of Rabbid Lab itself: the button in the top bar and Settings, Updates. Every open page hears of one as it starts.
(() => {
  const R = window.RabbidLab;
  const { $, clock, daysFromToday, say, send, toast, wait, when } = R;
  const { READ, request } = R.requests;
  const { allows } = R.access;
  const Screen = R.updateScreen;
  const CHECK_REST = 3000;

  let state = null; // what the server last said
  let heardAt = 0;
  let failingSince = 0;
  let checkedAt = 0;
  let isChecking = false;
  let timer = null;
  let newestAsk = 0;
  let asking = null;

  function isUnderWay() {
    return !!state && ['downloading', 'installing'].includes(state.status);
  }

  function isResting() {
    return Date.now() - checkedAt < CHECK_REST;
  }

  function schedule(milliseconds) {
    clearTimeout(timer);
    timer = setTimeout(ask, milliseconds);
  }

  // an answer still on its way is older than what we have
  function dropAsk() {
    newestAsk += 1;
    asking?.abort();
  }

  // in Docker it can't update itself
  function mayInstall(update) {
    return update.canInstall && allows('updates.install');
  }

  function whoInstalls(update) {
    if (!update.canInstall) {
      return 'Update the container to install it.';
    }
    return update.automatic ? `It installs automatically when nobody is using ${R.app()}.` : 'Ask an admin to install it.';
  }

  function availableLine(update) {
    const installed = `Installed version: ${update.version}.`;
    if (!mayInstall(update)) {
      return `${installed} ${whoInstalls(update)}`;
    }
    if (update.automatic) {
      return `${installed} The update installs automatically when nobody is using ${R.app()}. To install it now, click Install now.`;
    }
    return `${installed} The installation takes about a minute, and Rabbid Lab is unavailable during it.`;
  }

  function checkedLine(iso) {
    if (!iso) {
      return 'Never checked';
    }
    return daysFromToday(iso) === 0 ? `Last checked today at ${clock(iso)}` : `Last checked ${when(iso)}`;
  }

  function drawCard(icon, tone, title, line) {
    $('upd-icon-use').setAttribute('href', `#i-${icon}`);
    $('upd-icon').className = `big-ic ${tone}`;
    $('upd-title').textContent = title;
    $('upd-line').textContent = line;
  }

  function drawStatus(update) {
    const { available, message, version } = update;
    if (update.status === 'available') {
      drawCard('download', 'ember', `Rabbid Lab ${available} is available`, availableLine(update));
    } else if (update.status === 'waiting') {
      drawCard('clock', 'ember', `Version ${available} will install shortly`, message);
    } else if (update.status === 'failed') {
      drawCard('alert', 'bad', `Version ${available} failed to install`, message);
    } else {
      drawCard('check', 'ok', "You're up to date", `Rabbid Lab ${version} · ${checkedLine(update.checkedAt)}`);
    }

    const canBeInstalled = ['available', 'failed'].includes(update.status) && update.canInstall;
    say('upd-problem', update.problem);
    $('upd-install').hidden = !canBeInstalled;
    $('upd-install').disabled = isUnderWay();
    $('upd-check').disabled = isUnderWay() || isChecking || isResting();
    $('upd-auto').checked = update.automatic;
    $('upd-source').href = update.source;
  }

  function drawTopButton({ status, available }) {
    const text = {
      available: `Update to ${available}`,
      waiting: `${available} pending`,
      downloading: `Downloading ${available}`,
      installing: `Installing ${available}`,
      failed: `${available} failed to install`,
    }[status];
    $('top-updates').classList.toggle('ready', !!text);
    $('top-updates').classList.toggle('bad', status === 'failed');
    $('top-updates-text').textContent = text || 'Updates';
  }

  function drawProgress(update) {
    const { status, version, available } = update;
    if (status === 'installing') {
      const since = update.installingFor == null ? 0 : Date.now() - update.installingFor * 1000;
      Screen.showInstalling({ version: available, from: version, since, guess: heardAt });
    } else if (status === 'downloading') {
      Screen.showDownload({ version: available, from: version, downloaded: update.downloaded || 0, total: update.total || 0 });
    } else {
      Screen.hide();
    }
  }

  function reloadIntoNew(update) {
    // not every open page at the same moment
    let delay = Math.random() * Math.min(30000, (update.sessions || 1) * 40);
    if (Screen.isUnderWay()) {
      Screen.showDone(update.version, state.version);
      sessionStorage.setItem('rabbidlab.updated', '1');
      delay += 1500;
    }
    setTimeout(() => location.reload(), delay);
  }

  function nextAskIn(isAnsweredEarly) {
    if (isUnderWay()) {
      return 1000;
    }
    if (document.hidden) {
      return 60000;
    }
    // the server holds a request until something changes, one that comes straight back would go round and round
    return isAnsweredEarly ? 15000 : 300;
  }

  function take(update, isAnsweredEarly = false) {
    heardAt = Date.now();
    failingSince = 0;
    if (state && update.version !== state.version) {
      reloadIntoNew(update);
      return;
    }

    state = update;
    schedule(nextAskIn(isAnsweredEarly));
    drawTopButton(update);
    drawProgress(update);
    drawStatus(update);
    R.needs.look();
  }

  function retryIn(downFor) {
    if (downFor < 30000) {
      return 1500;
    }
    return downFor < 300000 ? 5000 : 15000;
  }

  function noAnswer() {
    failingSince ||= Date.now();
    const downFor = Date.now() - failingSince;

    // installing stops the server, sometimes before we saw the download finish
    if (isUnderWay()) {
      Screen.showInstalling({ version: state.available, from: state.version, guess: heardAt });
      schedule(downFor < 120000 ? 1000 : 3000);
      return;
    }

    drawCard('alert', 'bad', 'Server unreachable', 'Retrying automatically.');
    schedule(retryIn(downFor));
  }

  function address(isHeld) {
    if (isHeld) {
      return `/api/update?after=${encodeURIComponent(state.status)}`;
    }
    return state ? '/api/update' : '/api/update?opened=true';
  }

  async function ask() {
    clearTimeout(timer);
    dropAsk();
    asking = new AbortController();
    const mine = newestAsk;
    const isHeld = !!state && !document.hidden && !isUnderWay();
    const signal = AbortSignal.any([asking.signal, AbortSignal.timeout(isHeld ? 40000 : 4000)]);
    const askedAt = Date.now();

    let update;
    try {
      const response = await request(address(isHeld), { headers: READ, held: isHeld, signal });
      if (!response.ok) {
        throw new Error(response.statusText);
      }
      update = await response.json();
      R.opening.hear('/api/update', update);
    } catch {
      if (mine === newestAsk) {
        noAnswer();
      }
      return;
    }

    if (mine === newestAsk) {
      const isAnsweredEarly = isHeld && update.status === state.status && Date.now() - askedAt < 2000;
      take(update, isAnsweredEarly);
    }
  }

  async function change(path, body) {
    $('upd-check').disabled = true;
    $('upd-install').disabled = true;

    let update;
    try {
      update = await send(path, body);
    } catch (error) {
      say('upd-problem', error.answer ? error.message : `Could not connect to ${R.app()} (${error.message}).`);
      $('upd-check').disabled = isChecking || isResting();
      $('upd-install').disabled = false;
      $('upd-auto').checked = !!state?.automatic;
      return;
    }

    dropAsk();
    take(update);
    R.activityLog.readAgain();
  }

  function install() {
    return change('/api/update/install');
  }

  function drawCheckButton() {
    const button = $('upd-check');
    button.disabled = isResting() || isUnderWay();
    button.textContent = isResting() ? 'Checked just now' : 'Check for updates';
    if (!isResting()) {
      button.style.minWidth = '';
    }
  }

  async function check() {
    const button = $('upd-check');
    // the words change and the width doesn't
    button.style.minWidth = `${button.getBoundingClientRect().width}px`;
    button.textContent = 'Checking';
    button.classList.add('turning');
    isChecking = true;
    await Promise.all([change('/api/update/check'), wait(700)]);
    isChecking = false;
    button.classList.remove('turning');

    // one that reached nothing can be tried again at once
    const problem = $('upd-problem');
    if (!problem.hidden) {
      drawCheckButton();
      toast('Could not check for updates.', problem.textContent, { tone: 'warn' });
      return;
    }

    checkedAt = Date.now();
    drawCheckButton();
    setTimeout(drawCheckButton, CHECK_REST + 50);
    if (state.status === 'current') {
      toast("You're up to date.", `${R.app()} ${state.version} is the latest version.`);
    }
  }

  // a page nobody looks at holds no request open
  document.addEventListener('visibilitychange', () => {
    if (!state) {
      return;
    }
    if (!document.hidden) {
      ask();
    } else if (!isUnderWay()) {
      dropAsk();
      schedule(60000);
    }
  });

  $('upd-check').addEventListener('click', check);
  $('upd-install').addEventListener('click', install);
  $('upd-auto').addEventListener('change', (event) => change('/api/update/settings', { automatic: event.target.checked }));

  Object.assign(R, {
    updateReady: () => (state?.status === 'available' && mayInstall(state) ? state.available : null),
    installUpdate: install,
    updates: { ask },
  });
})();
