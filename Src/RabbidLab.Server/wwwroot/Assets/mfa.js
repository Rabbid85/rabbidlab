// Settings, Account: your own authenticator app. Moving it to a new phone asks for a code from the old one first.
(() => {
  const R = window.RabbidLab;
  const { $, doing, get, say, send, toast, when } = R;
  const dialog = $('mfa-dialog');

  let since = '';
  // the window first asks for a code from the old phone, then shows the new one's QR code
  let isOldPhone = false;
  let isMoving = false;

  // with one administrator a lost phone means a trip to the server
  function adminsWarning(admins) {
    if (admins == null || admins > 1) {
      return '';
    }
    const who = admins === 1 ? 'Only one administrator has' : 'No administrator has';
    return `${who} MFA set up. If that phone is lost, the only way back in is `
      + '--reset-mfa on the server. Assign the Administrator role to a second user.';
  }

  async function draw() {
    let answer;
    try {
      answer = await get('/api/mfa');
    } catch (error) {
      $('acc-mfa-text').textContent = error.message;
      return;
    }

    since = answer.since;
    $('acc-mfa-text').textContent = since
      ? `Enabled since ${when(since)}. Required for all users.`
      : 'Not set up. MFA is required for all users. Set it up now, or you will be prompted at your next sign-in.';
    $('acc-mfa').textContent = since ? 'Move to a new phone' : 'Set up';
    $('acc-mfa').hidden = false;
    const warning = adminsWarning(answer.admins);
    $('acc-mfa-warn').textContent = warning;
    $('acc-mfa-warn').hidden = !warning;
  }

  async function newSecret() {
    try {
      const { qr, secret } = await send('/api/mfa/setup');
      // a picture the server draws
      $('mfa-qr').innerHTML = qr;
      $('mfa-secret').textContent = secret.replace(/(.{4})/g, '$1 ').trim();
    } catch (error) {
      say('mfa-problem', error.message);
    }
  }

  function leadText() {
    if (isOldPhone) {
      return 'First, enter a code from the authenticator app on your old phone.';
    }
    const scan = isMoving
      ? 'Now scan this QR code with the authenticator app on your new phone'
      : 'Scan this QR code with an authenticator app, such as Microsoft Authenticator or Google Authenticator';
    return `${scan}. Then enter the 6-digit code from the app.`;
  }

  async function showStep() {
    $('mfa-title').textContent = isMoving ? 'Move to a new phone' : 'Set up MFA';
    $('mfa-lead').textContent = leadText();
    $('mfa-setup').hidden = isOldPhone;
    $('mfa-save').textContent = isOldPhone ? 'Next' : 'Enable';
    doing($('mfa-save'));
    $('mfa-code').value = '';
    say('mfa-problem', '');
    if (!isOldPhone) {
      await newSecret();
    }
  }

  async function open() {
    isMoving = !!since;
    isOldPhone = isMoving;
    await showStep();
    dialog.showModal();
    $('mfa-code').focus();
  }

  async function save() {
    doing($('mfa-save'), 'Checking');
    say('mfa-problem', '');
    try {
      await send(isOldPhone ? '/api/mfa/off' : '/api/mfa/on', { code: $('mfa-code').value });
    } catch (error) {
      say('mfa-problem', error.message);
      // after ten minutes the server wants a new one scanned
      if (!isOldPhone && /took too long/.test(error.message)) {
        newSecret();
      }
      $('mfa-code').select();
      doing($('mfa-save'));
      return;
    }

    if (isOldPhone) {
      // closed now, the next sign-in sets up the new one
      isOldPhone = false;
      await showStep();
      $('mfa-code').focus();
    } else {
      dialog.close();
      doing($('mfa-save'));
      const title = isMoving ? 'MFA moved to the new phone.' : 'MFA enabled.';
      toast(title, 'Your next sign-in requires a code from the authenticator app.');
    }
    draw();
  }

  $('acc-mfa').addEventListener('click', open);
  $('mfa-cancel').addEventListener('click', () => dialog.close());
  $('mfa-save').addEventListener('click', save);
  $('mfa-code').addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      $('mfa-save').click();
    }
  });
  document.addEventListener('rabbidlab:show', ({ detail: [page, name] }) => {
    if (page === 'settings' && name === 'account') {
      draw();
    }
  });
  R.ahead(async () => {
    if (R.where()[1] !== 'account') {
      await draw();
    }
  });
})();
