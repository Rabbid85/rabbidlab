// the window that fixes a service account that can't sign in
(() => {
  const R = window.RabbidLab;
  const { $, say, directory, serviceAccount } = R;

  const REPAIRS = {
    rejected: {
      badge: 'Sign-in failed',
      button: 'Repair',
      how: 'Resets the password to a new random value and tests sign-in.',
      done: 'Service account repaired.',
    },
    locked: {
      badge: 'Locked out',
      button: 'Unlock and test',
      how: 'Unlocks the account and tests sign-in.',
      done: 'Service account unlocked.',
    },
    disabled: {
      badge: 'Disabled',
      button: 'Enable and test',
      how: 'Enables the account, clears its expiration date and tests sign-in.',
      done: 'Service account enabled.',
    },
  };

  const dialog = $('svcfix-dialog');
  let repair = null;

  // null when nothing is wrong
  function repairFor(state) {
    const found = REPAIRS[state.problem];
    if (!found) {
      return null;
    }

    // not ours to reset, whoever owns the account has the new password
    if (state.problem === 'rejected' && !state.made) {
      return {
        badge: found.badge,
        isOwn: true,
        button: 'Update password',
        about: `Enter the new password for ${state.account}. ${R.app()} tests it and stores it encrypted.`,
        lead: `Enter the new password for ${state.account}. It is tested, then stored encrypted on this server.`,
        done: 'Password updated.',
      };
    }
    return {
      ...found,
      isOwn: false,
      about: `${found.how} Requires domain admin credentials, which are not saved.`,
      lead: `${found.how} Enter domain admin credentials. They are used once and not saved.`,
    };
  }

  function firstBox() {
    if (repair.isOwn) {
      return 'svcfix-account-password';
    }
    return $('svcfix-user').value ? 'svcfix-password' : 'svcfix-user';
  }

  function open() {
    const state = directory.account();
    repair = repairFor(state);
    $('svcfix-title').textContent = repair.button;
    $('svcfix-lead').textContent = repair.lead;
    $('svcfix-go').textContent = repair.button;
    $('svcfix-admin').hidden = repair.isOwn;
    $('svcfix-own').hidden = !repair.isOwn;
    $('svcfix-own-label').textContent = `New password for ${state.account}`;
    $('svcfix-user').value = directory.myName();
    clearPasswords();
    say('svcfix-problem', '');

    dialog.showModal();
    $(firstBox()).focus();
  }

  function clearPasswords() {
    $('svcfix-password').value = '';
    $('svcfix-account-password').value = '';
  }

  function close() {
    clearPasswords();
    dialog.close();
  }

  async function run() {
    const { account } = directory.account();
    say('svcfix-problem', '');
    $('svcfix-go').disabled = true;
    R.busy(dialog, `${repair.button}…`);

    try {
      const { state } = await R.send('/api/ad/service/repair', {
        username: $('svcfix-user').value.trim(),
        password: $('svcfix-password').value,
        accountPassword: $('svcfix-account-password').value,
      });
      close();
      if (state.problem) {
        R.toast(`${account} still cannot sign in.`, state.problemText, { tone: 'warn' });
      } else {
        R.toast(repair.done, 'Sign-in test passed. Active Directory pages are available again.');
      }
      directory.accountChanged();
    } catch (error) {
      if (!error.cancelled) {
        say('svcfix-problem', error.message);
      }
    } finally {
      R.busy(dialog, '');
      $('svcfix-go').disabled = false;
    }
  }

  $('as-fix').addEventListener('click', open);
  $('svcfix-go').addEventListener('click', run);
  $('svcfix-cancel').addEventListener('click', close);
  dialog.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('input')) {
      $('svcfix-go').click();
    }
  });

  serviceAccount.repairFor = repairFor;
})();
