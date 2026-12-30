// This computer, when it isn't in Devices yet: a bar that offers the client. Its installer already knows this server.
(() => {
  const R = window.RabbidLab;
  const { $, get } = R;
  const LATER = 'rabbidlab.here.later';
  const MONTH = 30 * 86400000;

  let isWatching = false;

  function isPutOff() {
    return Number(R.stored(LATER) || 0) > Date.now();
  }

  // GitHub's installer doesn't know this server, so Settings has the command for it
  function offerHowTo() {
    const link = $('here-download');
    $('here-text').textContent = 'This computer is not connected. The client installer is not on this server.';
    link.href = '#settings/seats/client';
    link.removeAttribute('download');
    link.querySelector('span').textContent = 'How to install it';
  }

  async function offer() {
    if (!/Windows/.test(navigator.userAgent) || isPutOff()) {
      return;
    }

    let answer;
    try {
      answer = await get('/api/clients/here');
    } catch {
      return;
    }

    // the client only connects over https, one that stopped checking in counts as not there
    if (answer.seat?.online || answer.thisServer || !answer.server.startsWith('https://')) {
      return;
    }
    if (!answer.msi) {
      offerHowTo();
    }
    $('herebar').hidden = false;
  }

  function sayConnected(computer) {
    const next = computer.approved ? '' : ' Approve it under Devices.';
    $('here-text').textContent = `${computer.computer} connected.${next}`;
    $('here-download').hidden = true;
    setTimeout(() => {
      $('herebar').hidden = true;
    }, 12000);
  }

  // after the download, for three minutes
  async function watch() {
    if (isWatching) {
      return;
    }

    isWatching = true;
    for (let tries = 0; tries < 36; tries += 1) {
      await R.wait(5000);
      // one that fails is asked again in a moment
      const answer = await get('/api/clients/here').catch(() => null);
      if (answer?.seat?.online) {
        sayConnected(answer.seat);
        break;
      }
    }
    isWatching = false;
  }

  $('here-download').addEventListener('click', () => {
    if ($('here-download').hasAttribute('download')) {
      watch();
    }
  });
  $('here-later').addEventListener('click', () => {
    R.store(LATER, String(Date.now() + MONTH));
    $('herebar').hidden = true;
  });

  document.addEventListener('rabbidlab:me', offer);
})();
