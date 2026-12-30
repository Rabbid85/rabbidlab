// changing Group Policy: as the service account, or with a domain admin's login when it isn't allowed to
(() => {
  const R = window.RabbidLab;
  const { $, say, send } = R;
  const policy = R.groupPolicy;
  const dialog = $('gpo-login-dialog');
  const userBox = $('gpo-l-user');
  const passwordBox = $('gpo-l-password');

  let login = null; // { username, password } until the action that asked for it is over
  let lastUser = '';
  let running = 0; // actions under way
  let waiting = null; // { resolve, reject } while the window is open

  // several changes with one login, it's gone after the last
  async function together(work) {
    running += 1;
    try {
      return await work();
    } finally {
      running -= 1;
      if (!running) {
        login = null;
      }
    }
  }

  function askLogin(why) {
    return new Promise((resolve, reject) => {
      waiting = { resolve, reject };
      $('gpo-l-lead').textContent = why;
      say('gpo-l-problem', '');
      userBox.value = lastUser;
      passwordBox.value = '';
      dialog.showModal();
      (lastUser ? passwordBox : userBox).focus();
    });
  }

  function useLogin() {
    const username = userBox.value.trim();
    const password = passwordBox.value;
    if (!username || !password) {
      say('gpo-l-problem', 'Enter the username and password.');
      return;
    }

    login = { username, password };
    lastUser = username;
    const { resolve } = waiting;
    waiting = null;
    dialog.close();
    resolve();
  }

  $('gpo-l-go').addEventListener('click', useLogin);
  $('gpo-l-cancel').addEventListener('click', () => dialog.close());
  dialog.addEventListener('keydown', ({ key, target }) => {
    if (key === 'Enter' && target.matches('input')) {
      useLogin();
    }
  });
  dialog.addEventListener('close', () => {
    passwordBox.value = ''; // not left in the page
    waiting?.reject(Object.assign(new Error('Cancelled.'), { cancelled: true }));
    waiting = null;
  });

  async function sendWithLogin(path, body) {
    try {
      return await send(path, { ...body, ...login });
    } catch (error) {
      if (!error.answer?.login) {
        throw error;
      }
      login = null; // that one didn't work
      await askLogin(error.message);
      return sendWithLogin(path, body);
    }
  }

  // where gets the flask over it while this runs
  function change(path, body = {}, where = $('gpo-lib'), what = 'Applying Group Policy changes') {
    return together(async () => {
      R.busy(where, what);
      try {
        return await sendWithLogin(path, body);
      } finally {
        R.busy(where, '');
      }
    });
  }

  // one that fails doesn't stop the rest, closing the login does
  function changeEach(rows, changeOne) {
    return together(async () => {
      const result = { done: [], failed: [], isCancelled: false };
      for (const row of rows) {
        try {
          await changeOne(row);
          result.done.push(row);
        } catch (error) {
          if (error.cancelled) {
            result.isCancelled = true;
            break;
          }
          result.failed.push({ row, problem: error.message });
        }
      }
      return result;
    });
  }

  Object.assign(policy, { change, changeEach, isChanging: () => running > 0 });
  R.gpoChange = change; // Deploy the client on Devices
})();
