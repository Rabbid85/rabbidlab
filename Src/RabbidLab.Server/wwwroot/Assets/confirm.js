// Confirm it's you: a code or a password before the server runs or saves the risky things
(() => {
  const R = window.RabbidLab;
  const { $, send, say } = R;
  const dialog = $('confirm-dialog');
  const codeBox = $('cf-code');
  const passwordBox = $('cf-password');

  let asking = null;

  function clearBoxes() {
    codeBox.value = '';
    passwordBox.value = '';
  }

  // send() in requests.js calls this and tries again, nobody else has to
  function askConfirm(how) {
    // two requests can be refused at once, there's only one window
    if (asking) {
      return asking.answer;
    }

    asking = { how };
    asking.answer = new Promise((resolve, reject) => {
      asking.resolve = resolve;
      asking.reject = reject;
    });

    const byCode = how === 'code';
    const what = byCode ? 'Enter the code from your authenticator app.' : 'Enter your password.';
    $('cf-lead').textContent = `${what} You will be asked again after 10 minutes.`;
    $('cf-code-label').hidden = !byCode;
    codeBox.hidden = !byCode;
    $('cf-password-label').hidden = byCode;
    passwordBox.hidden = byCode;

    clearBoxes();
    say('cf-problem', '');
    dialog.showModal();
    (byCode ? codeBox : passwordBox).focus();

    return asking.answer;
  }

  async function confirm() {
    if (!asking) {
      return;
    }

    const answer = asking.how === 'code' ? { code: codeBox.value } : { password: passwordBox.value };
    passwordBox.value = '';
    R.doing($('cf-go'), 'Confirming');

    try {
      await send('/api/confirm', answer);
      const { resolve } = asking;
      asking = null;
      dialog.close();
      resolve();
    } catch (error) {
      say('cf-problem', error.message);
    }

    R.doing($('cf-go'));
  }

  function confirmOnEnter(event) {
    if (event.key === 'Enter') {
      confirm();
    }
  }

  $('cf-go').addEventListener('click', confirm);
  $('cf-cancel').addEventListener('click', () => dialog.close());
  codeBox.addEventListener('keydown', confirmOnEnter);
  passwordBox.addEventListener('keydown', confirmOnEnter);

  dialog.addEventListener('close', () => {
    clearBoxes();
    if (!asking) {
      return;
    }

    const { reject } = asking;
    asking = null;
    reject(Object.assign(new Error('Cancelled.'), { cancelled: true }));
  });

  R.askConfirm = askConfirm;
})();
