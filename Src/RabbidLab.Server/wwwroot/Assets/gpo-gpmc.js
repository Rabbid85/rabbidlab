// installing Group Policy Management on this server, from the Group Policy page and Deploy the client
(() => {
  const R = window.RabbidLab;
  const { get, send, sure, oops, toast } = R;

  const STATE = '/api/gpo/gpmc';
  const INSTALLING = 'Installing Group Policy Management';
  const ASK_AGAIN = 2000;

  let needsRestart = null; // null until somebody asks

  const sayChanged = () => document.dispatchEvent(new CustomEvent('rabbidlab:gpmc'));
  const pause = () => new Promise((resolve) => {
    setTimeout(resolve, ASK_AGAIN);
  });

  async function waitForInstall(where) {
    for (;;) {
      await pause();
      const state = await get(STATE).catch(() => null); // busy server, the next one gets through
      if (state && !state.running) {
        return state;
      }
      if (typeof state?.percent === 'number') {
        R.busy(where, INSTALLING, `${state.percent}%`);
      }
    }
  }

  function sayInstalled({ here, restart, output }) {
    if (here) {
      toast('Group Policy Management installed.', 'All Group Policy features are now available.');
    } else if (restart) {
      const what = 'Restart required. Restart this server to finish the installation.';
      toast('Group Policy Management installed.', what, { stay: true });
    } else {
      const lastLine = (output || '').split('\n').filter(Boolean).pop();
      const why = lastLine || 'See the Activity log for details.';
      toast('Could not install Group Policy Management.', why, { tone: 'warn', stay: true });
    }
  }

  async function install(where) {
    try {
      await send(`${STATE}/install`, {});
    } catch (error) {
      oops(error);
      return;
    }

    R.busy(where, INSTALLING, 'Starting…');
    const state = await waitForInstall(where);
    R.busy(where, '');
    needsRestart = state.restart;
    sayInstalled(state);
    sayChanged();
  }

  async function askInstall(where) {
    let state;
    try {
      state = await get(STATE);
    } catch (error) {
      oops(error);
      return;
    }

    const isDownloaded = state.command.startsWith('Add-WindowsCapability');
    const lead = `Runs as SYSTEM on ${state.machine}, the ${R.app()} server. This can take a few minutes.`
      + (isDownloaded ? ' It is downloaded from Windows Update.' : '');
    sure('Install Group Policy Management?', lead, 'Install', () => install(where), { code: state.command, safe: true });
  }

  async function readRestart() {
    try {
      needsRestart = (await get(STATE)).restart;
    } catch {
      return; // the page says it's missing, that's true too
    }
    if (needsRestart) {
      sayChanged();
    }
  }

  // installed, but Windows wants a restart first. Asked once, the event comes when it turns out so
  R.gpmcWaiting = () => {
    if (needsRestart === null) {
      needsRestart = false;
      readRestart();
    }
    return needsRestart;
  };

  document.addEventListener('click', ({ target }) => {
    if (target.closest('[data-install-gpmc]')) {
      askInstall(target.closest('.lib') || document.body);
    }
  });
})();
