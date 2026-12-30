// Local accounts: the windows for a new one and for a new password
(() => {
  const R = window.RabbidLab;
  const { $, say, people } = R;

  // --- New local account ---
  const accountDialog = $('local-dialog');

  $('ppl-local').addEventListener('click', () => {
    $('pd-user').value = '';
    $('pd-password').value = '';
    $('pd-problem').hidden = true;
    accountDialog.showModal();
    $('pd-user').focus();
  });

  $('pd-cancel').addEventListener('click', () => accountDialog.close());

  $('pd-go').addEventListener('click', async () => {
    const username = $('pd-user').value.trim();
    try {
      await R.send('/api/accounts', { username, password: $('pd-password').value, roles: [] });
      accountDialog.close();
      R.toast('Account created.', `${username} can sign in with the User role. Give it more roles here.`);
      await people.refresh();
      R.peoplePanel.openPerson('local', username);
    } catch (error) {
      say('pd-problem', error.message);
    }
  });

  // --- New password ---
  const passwordDialog = $('password-dialog');
  let passwordFor = '';

  function changePassword(username) {
    passwordFor = username;
    $('password-lead').textContent = `For the local account ${username}. All of its sessions are signed out.`;
    $('pw-new').value = '';
    $('pw-problem').hidden = true;
    passwordDialog.showModal();
  }

  $('pw-cancel').addEventListener('click', () => passwordDialog.close());

  $('pw-save').addEventListener('click', async () => {
    try {
      await R.send(`/api/accounts/${encodeURIComponent(passwordFor)}/password`, { password: $('pw-new').value });
      passwordDialog.close();
      R.toast('Password changed.', 'All of its sessions are signed out.');
    } catch (error) {
      say('pw-problem', error.message);
    }
  });

  R.localAccounts = { changePassword };
})();
