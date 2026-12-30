// Settings, Console address: port 443 on or off. Rabbid Lab restarts for it, and the page waits until it's back.
(() => {
  const R = window.RabbidLab;
  const { $, busy, send, sure, toast, wait } = R;

  async function isAnswering() {
    try {
      const response = await fetch('/api/health', { cache: 'no-store' });
      return response.ok;
    } catch {
      return false;
    }
  }

  // gone and then back, a restart too quick to see is over after 12 seconds
  async function waitForRestart() {
    let wasGone = false;
    for (let second = 1; second <= 60; second += 1) {
      await wait(1000);
      const isBack = await isAnswering();
      if (isBack && (wasGone || second > 13)) {
        return;
      }
      wasGone ||= !isBack;
    }
  }

  async function change(isOn) {
    const app = R.app();
    const section = $('ca-net').closest('.ds-sec');
    let answer;
    try {
      answer = await send('/api/console/443', { on: isOn });
    } catch (error) {
      toast('Could not change the port 443 setting.', error.message, { tone: 'warn' });
      R.consoleAddress.read();
      return;
    }

    if (!answer.restarting) {
      const title = `Saved. Port 443 is ${isOn ? 'enabled' : 'disabled'} after the next restart.`;
      toast(title, `${app} is not running as a service here. Restart it manually.`);
      R.consoleAddress.read();
      return;
    }

    busy(section, `Restarting ${app}`, 'The page reconnects when the server is back.');
    await waitForRestart();
    location.reload();
  }

  function ask(isOn) {
    const { port } = R.consoleAddress.now();
    const app = R.app();
    const address = `https://${location.hostname} without a port number`;
    const restart = `${app} restarts, which takes a few seconds.`;
    if (isOn) {
      const lead = `The console will open at ${address}. Port ${port} continues to work, `
        + `and computers in Devices continue to use it. ${restart}`;
      sure('Also listen on port 443?', lead, 'Enable', () => change(true));
    } else {
      const lead = `${address} will stop working. Port ${port} is not affected. ${restart}`;
      sure('Stop listening on port 443?', lead, 'Disable', () => change(false));
    }
  }

  $('ca-net').addEventListener('change', (event) => {
    if (event.target.id === 'ca-443') {
      const isOn = event.target.checked;
      // as it is until it's really changed
      event.target.checked = !isOn;
      ask(isOn);
    }
  });
})();
