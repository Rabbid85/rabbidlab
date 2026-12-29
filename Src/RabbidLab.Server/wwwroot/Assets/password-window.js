// Reset password, and the window that shows a made password once
(() => {
  const R = window.RabbidLab;
  const { $, say } = R;

  const dialog = $('reset-dialog');
  let target = null; // one account: { who, path, after }. several users: { run }

  // --- Generate or Enter password, also in the New user window ---
  function passwordChoice(rowId, inputId) {
    const row = $(rowId);
    const input = $(inputId);

    function choose(way) {
      R.press(row, 'pw', way);
      input.hidden = way !== 'type';
    }

    row.addEventListener('click', (event) => {
      const button = event.target.closest('[data-pw]');
      if (!button) {
        return;
      }
      choose(button.dataset.pw);
      if (!input.hidden) {
        input.focus();
      }
    });

    return {
      read: () => (input.hidden ? '' : input.value),
      clear() {
        choose('make');
        input.value = '';
      },
    };
  }

  const choice = passwordChoice('reset-pwmode', 'reset-password');

  // --- a made password, shown once ---
  function showSecret(title, lead, text, { mustChange, warning = '', isList = false }) {
    $('secret-title').textContent = title;
    $('secret-lead').textContent = mustChange ? `${lead} A new password must be set at first sign-in.` : lead;
    $('secret-text').textContent = text;
    $('secret-text').classList.toggle('many', isList);
    say('secret-warning', warning);
    $('secret-dialog').showModal();
  }

  function show(who, password, mustChange, warning) {
    showSecret(`Password for ${who}`, `Give this password to ${who}.`, password, { mustChange, warning });
  }

  function showAll(made, mustChange) {
    const longest = Math.max(...made.map(([user]) => user.username.length));
    const lines = made.map(([user, answer]) => user.username.padEnd(longest + 3) + answer.password);
    showSecret('New passwords', 'Give each user their password.', lines.join('\n'), { mustChange, isList: true });
  }

  $('secret-done').addEventListener('click', () => {
    $('secret-text').textContent = '';
    $('secret-dialog').close();
  });

  // --- the reset window ---
  function open(title, lead) {
    $('reset-title').textContent = title;
    $('reset-lead').textContent = lead;
    choice.clear();
    $('reset-change').checked = true;
    say('reset-problem', '');
    dialog.showModal();
  }

  function reset(who, path, lead, after) {
    target = { who, path, after };
    open(`Reset password for ${who}`, lead);
  }

  // run gets what was chosen and answers [user, answer] for each one that worked
  function resetMany(users, run) {
    target = { run };
    open(
      `Reset passwords for ${users.length} users`,
      'Each user gets a unique password unless you enter one for all of them. This also unlocks locked-out accounts.',
    );
  }

  async function saveMany(form) {
    dialog.close();
    const answers = await target.run(form);
    const made = answers.filter(([, answer]) => answer.password);
    if (made.length) {
      showAll(made, form.mustChange);
    }
  }

  async function saveOne(form) {
    const { who, path, after } = target;
    R.doing($('reset-go'), 'Resetting');

    try {
      const { password } = await R.send(path, form);
      dialog.close();
      if (password) {
        show(who, password, form.mustChange);
      } else {
        R.toast(`Password reset for ${who}.`);
      }
      after();
    } catch (error) {
      say('reset-problem', error.message);
    } finally {
      R.doing($('reset-go'));
    }
  }

  $('reset-go').addEventListener('click', () => {
    const form = { password: choice.read(), mustChange: $('reset-change').checked };
    if (target.run) {
      saveMany(form);
    } else {
      saveOne(form);
    }
  });
  $('reset-cancel').addEventListener('click', () => dialog.close());

  R.passwords = { reset, resetMany, show, choice: passwordChoice };
})();
