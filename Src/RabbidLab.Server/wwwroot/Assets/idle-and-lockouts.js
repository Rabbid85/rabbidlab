// Settings, Sign-in: signing out when idle, how many wrong passwords lock an account, and the accounts that are locked.
(() => {
  const R = window.RabbidLab;
  const { $, esc, get, has, say, send, shortAgo, sure, toast } = R;

  let saved = null; // { idle, lockAfter }

  function drawChoices() {
    $('si-idle').value = String(saved.idle);
    $('si-lock').value = String(saved.lockAfter);
    $('si-idle').disabled = false;
    $('si-lock').disabled = false;
  }

  async function readChoices() {
    try {
      saved = await get('/api/settings/signin');
      drawChoices();
    } catch (error) {
      say('si-problem', error.message);
    }
  }

  async function save(change, savedText) {
    say('si-problem', '');
    try {
      saved = await send('/api/settings/signin', change);
      R.session.setIdleMinutes(saved.idle);
      toast('Saved.', savedText());
    } catch (error) {
      say('si-problem', error.message);
    }
    // what's saved, also when it didn't work
    drawChoices();
  }

  function idleText() {
    if (saved.idle === 0) {
      return 'Idle sign-out is disabled.';
    }
    return `Users are signed out after ${$('si-idle').selectedOptions[0].textContent} of inactivity.`;
  }

  function lockText() {
    return `Accounts are locked out after ${saved.lockAfter} failed sign-in attempts.`;
  }

  function lockedRow({ from, key, name, since, wrong }) {
    const ago = shortAgo(since);
    const last = from ? `, last from ${R.devices.addressText(from)}` : '';
    const about = `Locked ${ago === 'Now' ? 'just now' : ago} · ${wrong} failed attempts${last}`;
    const button = `<button type="button" class="ds-btn" data-unlock="${esc(key)}" data-name="${esc(name)}">Unlock</button>`;
    return R.settingRow(esc(name), esc(about), button);
  }

  // names that aren't accounts here, only how many
  function othersText(number) {
    if (!number) {
      return '';
    }
    const names = number === 1 ? '1 other name that is not an account here is' : `${number} other names that are not accounts here are`;
    return `${names} also locked out. They unlock automatically after 24 hours.`;
  }

  async function drawLocks() {
    say('si-locks-problem', '');
    try {
      const { locked, others } = await get('/api/settings/signin/locks');
      $('si-locks').innerHTML = locked.map(lockedRow).join('');
      $('si-locks-none').hidden = locked.length > 0;
      $('si-locks-others').textContent = othersText(others);
      $('si-locks-others').hidden = !others;
    } catch (error) {
      R.skeleton($('si-locks'), '');
      say('si-locks-problem', error.message);
    }
  }

  async function unlock(key, name) {
    let problem = '';
    try {
      await send('/api/settings/signin/locks/unlock', { key });
      toast('Account unlocked.', name);
    } catch (error) {
      problem = error.message;
    }
    await drawLocks();
    if (problem) {
      say('si-locks-problem', problem);
    }
  }

  // empty until they're read
  $('si-idle').selectedIndex = -1;
  $('si-lock').selectedIndex = -1;

  $('si-idle').addEventListener('change', () => save({ idle: Number($('si-idle').value) }, idleText));
  $('si-lock').addEventListener('change', () => save({ lockAfter: Number($('si-lock').value) }, lockText));
  $('si-locks').addEventListener('click', (event) => {
    const button = event.target.closest('[data-unlock]');
    if (button) {
      const { name, unlock: key } = button.dataset;
      const lead = `${name} can sign in again immediately. The failed attempt count is reset.`;
      sure(`Unlock ${name}?`, lead, 'Unlock', () => unlock(key, name), { type: 'UNLOCK', safe: true });
    }
  });
  document.addEventListener('rabbidlab:show', ({ detail: [page, name] }) => {
    if (page !== 'settings' || name !== 'signin') {
      return;
    }
    say('si-problem', '');
    if (has('access.unlock')) {
      drawLocks();
    }
    if (has('access.roles')) {
      readChoices();
    }
  });
})();
