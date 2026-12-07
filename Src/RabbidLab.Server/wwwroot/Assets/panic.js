// Panic mode (Panic.cs): its section in Settings, Sign-in, the window that turns it on, the line in the account menu that has to be held, and on the server itself the bar that turns it off. Ctrl+K reaches the same window (search.js).
(() => {
  const R = window.RabbidLab;
  const { $, svg, get, send, say, sure, toast, when, has } = R;
  if (!$('panic-dialog')) return;

  let now = { on: false, here: false, can: false, at: null, by: '' };
  const OFF = () => `For an incident. Everyone is signed out, nobody can sign in, and ${R.app()} sends nothing to any computer: no jobs, scripts, tools, installs or workflows, and no Active Directory changes. It stays on until an administrator turns it off on the server itself.`;
  const SINCE = () => `Since ${when(now.at)}, turned on by ${now.by || 'someone'}. Nobody else can sign in and nothing is sent to any computer.`;
  const ON = () => `${SINCE()}${now.here ? ' You are on the server itself, the one place it is turned off.' : ''}`;

  const draw = () => {
    $('pn-head').textContent = now.on ? 'Panic mode is on' : 'Panic mode';
    $('pn-text').textContent = now.on ? ON() : OFF();
    $('pn-on').hidden = now.on;
    $('pn-off').hidden = !now.on || !now.here;
    // On every page while it is on: only someone on the server itself is signed in to see it.
    document.body.classList.toggle('has-panic', now.on);
    $('panic-bar').hidden = !now.on;
    $('panic-bar').innerHTML = now.on ? `<div class="alarm-in"><span class="alarm-mark">${svg('lock')}</span><div><b>Panic mode is on</b><span>${R.esc(SINCE())}</span></div>`
      + `${now.can && now.here ? '<button type="button" class="alarm-ack" data-panic-off>Turn off panic mode…</button>' : ''}</div>` : '';
  };
  const read = async () => {
    try {
      now = await get('/api/panic');
      draw();
    } catch {
      // As it was: the next page or sign-in reads again.
    }
  };
  document.addEventListener('rabbidlab:me', read);
  document.addEventListener('rabbidlab:show', (e) => { if (e.detail[0] === 'settings' && e.detail[1] === 'signin') read(); });

  // --- On: what stops, then the word that means it ---
  const ask = () => {
    if (!has('access.panic') || now.on) return;
    $('panic-typed').value = '';
    $('panic-go').disabled = true;
    say('panic-problem', '');
    $('panic-dialog').showModal();
    $('panic-typed').focus();
  };
  $('panic-typed').addEventListener('input', () => { $('panic-go').disabled = $('panic-typed').value.trim().toUpperCase() !== 'PANIC'; });
  $('panic-typed').addEventListener('keydown', (e) => { if (e.key === 'Enter' && !$('panic-go').disabled) $('panic-go').click(); });
  $('panic-cancel').addEventListener('click', () => $('panic-dialog').close());
  $('panic-go').addEventListener('click', async () => {
    R.doing($('panic-go'), 'Turning on');
    say('panic-problem', '');
    try {
      await R.devices.confirmed(() => send('/api/panic', { typed: 'PANIC' }));
      location.replace('/signin.html'); // everyone is out, this page included
    } catch (e) {
      R.doing($('panic-go'));
      if (!e.cancelled) say('panic-problem', e.message);
    }
  });
  $('pn-on').addEventListener('click', ask);

  // --- Off: on the server itself, with who it is confirmed first ---
  const calm = () => sure('Turn off panic mode?', `People can sign in again, and ${R.app()} sends to computers again. Jobs that were cancelled do not start again. People workflows and offboarding stages that came due while it was on run now.`, 'Turn off panic mode', async () => {
    try {
      await R.devices.confirmed(() => send('/api/panic/off', {}));
      toast('Panic mode is off.', 'People can sign in again.');
    } catch (e) {
      if (!e.cancelled) toast('Could not turn off panic mode.', e.message, { tone: 'warn' });
    }
    read();
  }, { safe: true });
  $('pn-off').addEventListener('click', calm);
  $('panic-bar').addEventListener('click', (e) => { if (e.target.closest('[data-panic-off]')) calm(); });

  // --- The account menu's last line: a press does nothing, it has to be held ---
  const HOLD = 1500;
  const line = $('menu-panic');
  let held = 0;
  const press = () => {
    clearTimeout(held);
    line.classList.add('down');
    line.querySelector('small').textContent = 'Hold';
    held = setTimeout(() => {
      held = 0;
      line.classList.remove('down');
      document.body.click(); // closes the menu, as a click outside it does
      ask();
    }, HOLD);
  };
  const letGo = () => {
    if (!held) return;
    clearTimeout(held);
    held = 0;
    line.classList.remove('down');
    line.querySelector('small').textContent = 'Keep holding';
  };
  line.addEventListener('pointerdown', press);
  for (const type of ['pointerup', 'pointerleave', 'pointercancel']) line.addEventListener(type, letGo);

  R.panic = { ask };
})();
