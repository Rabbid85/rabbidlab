// Adding computers: the window with the client and how to install it, the same under Settings, Devices, and the client on this server.
(() => {
  const R = window.RabbidLab;
  const { $, get, say, send, toast } = R;
  const D = R.devices;
  const HOW = 'install it silently from a command line or Intune:';

  let isInstallingHere = false;

  function installLine({ version, fingerprint }) {
    const line = `msiexec /i RabbidLab-Client-${version}.msi /qn SERVER=${location.origin}`;
    return fingerprint ? `${line} FINGERPRINT=${fingerprint}` : line;
  }

  function drawWindow(settings) {
    $('install-line').textContent = installLine(settings);
    $('msi-link').hidden = !settings.msi;
    $('get-client').textContent = settings.msi
      ? `Download and run the installer, or ${HOW}`
      : `Download the client from the Rabbid Lab release on GitHub, then ${HOW}`;
    $('policy-link').hidden = !settings.policy;
    $('fingerprint-row').hidden = !settings.fingerprint;
    $('fingerprint').textContent = settings.fingerprint || '';
    $('gpo-fingerprint').hidden = !settings.fingerprint;
    $('join-approve').checked = settings.approve;
  }

  async function openWindow() {
    $('add-dialog').showModal();
    try {
      drawWindow(await get('/api/clients/settings'));
    } catch (error) {
      $('get-client').textContent = `Could not load the install command (${error.message}). Close this window and try again.`;
    }
  }

  function drawSettings(settings) {
    $('seat-approve').checked = settings.approve;
    $('seat-approve').disabled = false;
    $('seat-line').textContent = installLine(settings);
    $('seat-msi-row').hidden = !settings.msi;
    $('seat-policy-row').hidden = !settings.policy;
    $('seat-fp-row').hidden = !settings.fingerprint;
    $('seat-fp').textContent = settings.fingerprint || '';
  }

  async function readSettings() {
    try {
      drawSettings(await get('/api/clients/settings'));
      say('seat-set-problem', '');
    } catch (error) {
      say('seat-set-problem', error.message);
      for (const id of ['seat-line', 'seat-fp']) {
        $(id).querySelector('.sk')?.remove();
      }
    }
  }

  // whether new computers wait for approval, the box goes back when it isn't saved
  async function saveApproval(box) {
    say('seat-set-problem', '');
    try {
      await send('/api/clients/settings', { approve: box.checked });
    } catch (error) {
      box.checked = !box.checked;
      if ($('add-dialog').open) {
        R.oops(error);
      } else {
        say('seat-set-problem', error.message);
      }
    }
  }

  async function installHere() {
    const server = D.rows().find((computer) => computer.server);
    try {
      await send('/api/clients/install-here');
    } catch (error) {
      if (!error.cancelled) {
        toast('Could not install the client.', error.message, { tone: 'warn' });
      }
      return;
    }

    isInstallingHere = true;
    const how = 'The computer connects automatically and appears in the list within a few minutes.';
    toast(`Installing the client on ${server.computer}.`, how);
    D.panelAgain();
    for (const seconds of [20, 45, 90, 150]) {
      setTimeout(D.reload, seconds * 1000);
    }
  }

  $('add-close').addEventListener('click', () => $('add-dialog').close());
  for (const id of ['join-approve', 'seat-approve']) {
    $(id).addEventListener('change', () => saveApproval($(id)));
  }
  $('seat-line-copy').addEventListener('click', () => R.copyFrom($('seat-line'), $('seat-line-copy')));
  $('seat-fp-copy').addEventListener('click', () => R.copyFrom($('seat-fp'), $('seat-fp-copy')));
  document.addEventListener('rabbidlab:show', ({ detail: [page, name] }) => {
    if (page === 'settings' && name === 'seats') {
      readSettings();
    }
  });

  Object.assign(D.hooks, {
    addComputers: openWindow,
    installHere,
    hereStarted: () => isInstallingHere,
  });
})();
