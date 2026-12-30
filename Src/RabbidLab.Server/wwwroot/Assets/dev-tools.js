// Settings, Developer, only in the Dev build: the DEV buttons in some windows, and skipping MFA at the next sign-in.
(() => {
  const R = window.RabbidLab;
  const { $, get, say, send } = R;

  function draw(tools) {
    document.body.classList.toggle('dev-tools', !!tools.on);
    $('dev-tools').checked = !!tools.on;
    $('dev-tools').disabled = false;
    $('dev-skip-mfa').checked = !!tools.skipMfa;
    $('dev-skip-mfa').disabled = false;
  }

  async function read() {
    try {
      draw(await get('/api/devtools'));
      say('dev-problem', '');
    } catch (error) {
      say('dev-problem', error.message);
    }
  }

  async function change(tools) {
    try {
      draw(await send('/api/devtools', tools));
      say('dev-problem', '');
    } catch (error) {
      // the switch goes back to how it is
      await read();
      say('dev-problem', error.message);
    }
  }

  $('dev-tools').addEventListener('change', (event) => change({ on: event.target.checked }));
  $('dev-skip-mfa').addEventListener('change', (event) => change({ skipMfa: event.target.checked }));

  document.addEventListener('rabbidlab:me', () => {
    if (document.body.classList.contains('is-dev')) {
      R.ahead(read);
    }
  });
})();
