// An update while it goes in: a full screen with the lab's icon and a line that fills, and the same steps on Settings, Updates.
(() => {
  const R = window.RabbidLab;
  const { $ } = R;
  const PARTS = ['step-download', 'step-install', 'step-back'];
  const STAGES = {
    download: { looks: ['now', '', ''], names: ['Downloading', 'Installing', 'Restarting'] },
    install: { looks: ['done', 'now', ''], names: ['Downloaded', 'Installing', 'Restarting'] },
    done: { looks: ['done', 'done', 'done'], names: ['Downloaded', 'Installed', 'Restarted'] },
  };
  const WARNING = 'Rabbid Lab is unavailable for less than a minute while the update installs. '
    + 'The page reloads when the installation completes.';

  let isUnderWay = false;
  let installingSince = 0;
  let ticking = null;
  let stopBackground = null;

  function stopTicking() {
    clearInterval(ticking);
    ticking = null;
  }

  function removeBackground() {
    stopBackground?.();
    stopBackground = null;
    $('update-dialog').querySelector('.boot-bg')?.remove();
  }

  function openScreen() {
    const dialog = $('update-dialog');
    if (dialog.open) {
      return;
    }

    removeBackground();
    $('updlg-icon').innerHTML = R.lab.icon();
    dialog.showModal();
    stopBackground = R.lab.background(dialog, ':scope > :not(.boot-bg)');
  }

  function drawScreen(title, now, percent) {
    // it's read aloud when it changes
    if ($('updlg-title').textContent !== title) {
      $('updlg-title').textContent = title;
    }
    $('updlg-now').textContent = now;
    $('update-dialog').style.setProperty('--p', percent / 100);
    openScreen();
  }

  function draw({ stage, version, percent, now, about }) {
    const isDone = stage === 'done';
    const verb = isDone ? 'Updated' : 'Updating';
    const rounded = `${Math.round(percent)}%`;
    isUnderWay = true;
    drawScreen(`${verb} to ${version}`, now, percent);

    $('upd-status').hidden = true;
    $('upd-installing').hidden = false;
    $('inst-title').textContent = `${verb} to Rabbid Lab ${version}`;
    $('inst-line').textContent = about;
    $('inst-fill').style.width = rounded;
    $('inst-pct').textContent = rounded;
    $('inst-say').textContent = isDone ? 'Update complete. The new version loads in a moment.' : WARNING;

    const { looks, names } = STAGES[stage];
    PARTS.forEach((id, index) => {
      $(id).className = looks[index];
      $(id).textContent = names[index];
    });
  }

  function megabytes(bytes) {
    return (bytes / 1048576).toFixed(1);
  }

  // the download is two thirds of the line
  function showDownload({ version, from, downloaded, total }) {
    stopTicking();
    installingSince = 0;
    const share = total ? downloaded / total : 0;
    const done = megabytes(downloaded);
    const all = `${megabytes(total)} MB`;
    draw({
      stage: 'download',
      version,
      percent: 4 + 62 * share,
      now: total ? `Downloading, ${done} of ${all}` : 'Downloading',
      about: `From ${from}${total ? ` · ${done} MB of ${all}` : ''}`,
    });
  }

  // the server is off while it installs, so the line moves by the clock
  function drawInstalling(version, from) {
    const share = 1 - Math.exp(-(Date.now() - installingSince) / 12000);
    draw({
      stage: 'install',
      version,
      percent: 66 + 32 * share,
      now: 'Installing. The page reloads when it is done.',
      about: `From ${from}`,
    });
  }

  // guess is for when the server went away before it said when it began
  function showInstalling({ version, from, since, guess }) {
    installingSince = since || installingSince || guess;
    drawInstalling(version, from);
    ticking ||= setInterval(() => drawInstalling(version, from), 250);
  }

  function showDone(version, from) {
    stopTicking();
    draw({
      stage: 'done',
      version,
      percent: 100,
      now: 'Loading the new version.',
      about: `From ${from}`,
    });
  }

  function hide() {
    if (!isUnderWay) {
      return;
    }

    isUnderWay = false;
    installingSince = 0;
    stopTicking();
    $('upd-installing').hidden = true;
    $('upd-status').hidden = false;
    $('update-dialog').close();
    removeBackground();
  }

  // escape must not put it away, and browsers let the second one through unless the key is stopped too
  $('update-dialog').addEventListener('cancel', (event) => event.preventDefault());
  $('update-dialog').addEventListener('keydown', (event) => {
    if (event.key === 'Escape') {
      event.preventDefault();
    }
  });

  R.updateScreen = {
    showDownload,
    showInstalling,
    showDone,
    hide,
    isUnderWay: () => isUnderWay,
  };
})();
