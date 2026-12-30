// the step after the password: the code from the authenticator app, and setting that app up
(() => {
  const {
    $, send, showError, enter, hideForms, openNotice,
  } = window.RabbidLabSignIn;

  let appName = 'Rabbid Lab';
  // what the server said after the password
  let step = null;

  function useAppName(name) {
    appName = name;
  }

  function leadFor({ mfa, reset, company }) {
    const isSetup = mfa === 'setup';
    if (company && !reset) {
      return isSetup
        ? `${company} let you in without a second step, so ${appName} asks for its own. Scan the QR code with an authenticator app, then enter the 6-digit code.`
        : `${company} let you in without a second step this time, so ${appName} asks for its own. Enter the 6-digit code from your authenticator app.`;
    }

    if (!isSetup) {
      return 'Enter the 6-digit code from your authenticator app.';
    }
    return reset
      ? 'Your MFA was reset. Enter the one-time code you received, then scan the QR code with your authenticator app and enter the 6-digit code.'
      : 'Sign-in requires a code from an authenticator app, such as Microsoft Authenticator or Google Authenticator. Scan the QR code with the app, then enter the 6-digit code.';
  }

  function drawBoxes() {
    const isSetup = step.mfa === 'setup';
    const isSkipping = $('mfa-skip').checked;
    $('mfa-code-box').hidden = isSkipping;
    $('mfa-setup').hidden = isSkipping || !isSetup;
    $('mfa-reset-box').hidden = isSkipping || !step.reset;

    if (isSkipping) {
      $('mfa-go').textContent = 'Sign in without a code';
    } else {
      $('mfa-go').textContent = isSetup ? 'Enable and sign in' : 'Verify';
    }
  }

  function popIn() {
    const body = document.querySelector('.card-body');
    body.classList.remove('step-in');
    void body.offsetWidth;
    body.classList.add('step-in');
  }

  // nobody is signed in yet, the ticket goes back with the code
  function askCode(answer) {
    step = answer;
    hideForms();
    $('heading').textContent = step.mfa === 'setup' ? 'Set up MFA' : 'Enter your code';
    $('lead').textContent = leadFor(step);
    $('lead').hidden = false;

    if (step.mfa === 'setup') {
      // drawn by our own server
      $('mfa-qr').innerHTML = step.setup.qr;
      $('mfa-secret').textContent = step.setup.secret.replace(/(.{4})/g, '$1 ').trim();
    }

    $('mfa-reset').value = '';
    $('mfa-code').value = '';
    $('mfa-skip').checked = false;
    // only Dev offers it, and only while its setting allows
    $('mfa-skip-row').hidden = !step.skip;
    drawBoxes();

    $('mfa-form').hidden = false;
    $('mfa-back').hidden = false;
    popIn();
    $(step.reset ? 'mfa-reset' : 'mfa-code').focus();
  }

  // one more step, or they are in and it says true
  function goOn(answer) {
    if (answer?.notice) {
      openNotice(answer.notice, answer.ticket);
      return false;
    }
    if (answer?.mfa) {
      askCode(answer);
      return false;
    }

    enter();
    return true;
  }

  async function sendCode(event) {
    event.preventDefault();
    const isSkipping = $('mfa-skip').checked && !$('mfa-skip-row').hidden;
    const result = await send('/api/signin/mfa', {
      ticket: step.ticket,
      code: isSkipping ? null : $('mfa-code').value,
      reset: isSkipping ? null : $('mfa-reset').value || null,
      skip: isSkipping,
    }, $('mfa-go'));
    if (!result) {
      return;
    }

    if (result.ok) {
      goOn(result.answer);
      return;
    }

    // the ticket ran out, back to the password
    if (result.answer?.again) {
      location.reload();
      return;
    }

    showError(result.problem);
    $('mfa-go').disabled = false;
    $('mfa-code').select();
  }

  function startCode() {
    $('mfa-skip').addEventListener('change', drawBoxes);
    $('mfa-back').addEventListener('click', () => location.reload());
    $('mfa-form').addEventListener('submit', sendCode);
  }

  Object.assign(window.RabbidLabSignIn, { startCode, useAppName, goOn });
})();
