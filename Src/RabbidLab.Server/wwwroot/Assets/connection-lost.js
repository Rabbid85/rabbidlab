// The server can't be reached: a full screen counts down to the next attempt and shows how much has loaded once it answers.
(() => {
  const R = window.RabbidLab;
  const { wait } = R;
  const { READ, fetchQuietly } = R.requests;
  const EVERY = 5000;
  const GIVE_UP_AFTER = 120000; // half as often from then on, and the sign-in page once it answers

  let screen = null;
  let isAsking = false;

  function serverName() {
    return location.hostname.toUpperCase() || R.app();
  }

  function read(path) {
    return fetchQuietly(path, { headers: READ }).catch(() => null);
  }

  // state is wait (seconds left), try, or load (percent)
  function write(state, number, title, line) {
    screen.dataset.state = state;
    [number, title, line].forEach((text, index) => {
      const part = screen.children[index];
      if (part.textContent !== String(text)) {
        part.textContent = text;
      }
    });
  }

  async function countDown(milliseconds, isLate) {
    const line = `Seconds until the next attempt${isLate ? '\nThe sign-in page opens when the server answers.' : ''}`;
    // by the clock, a tab in the background is slower
    const until = Date.now() + milliseconds;
    let left = Math.ceil((until - Date.now()) / 1000);
    while (left > 0) {
      write('wait', left, 'Connection lost', line);
      await wait(until - Date.now() - (left - 1) * 1000);
      left = Math.ceil((until - Date.now()) / 1000);
    }
  }

  // true when the page can go on, false when it left for the sign-in page
  async function reconnect() {
    const lostAt = Date.now();
    while (true) {
      const isLate = Date.now() - lostAt >= GIVE_UP_AFTER;
      write('try', 0, 'Connection lost', `Connecting to ${serverName()}`);
      const [answer] = await Promise.all([read('/api/signin'), wait(600)]);
      if (answer && (isLate || answer.status === 401)) {
        R.session.toSignIn();
        return false;
      }
      if (answer) {
        return true;
      }
      await countDown(isLate ? 2 * EVERY : EVERY, isLate);
    }
  }

  function loaded(count, steps) {
    return Math.round((100 * count) / (steps.length + 1));
  }

  async function loadAgain() {
    const steps = R.opening.stepsHere().filter((step) => step.path !== '/api/signin');
    for (const [index, step] of steps.entries()) {
      write('load', loaded(index + 1, steps), 'Connected', step.doing);
      await Promise.all([read(step.path), wait(250)]);
    }
    write('load', 100, 'Back online', '');
  }

  async function show() {
    screen = document.createElement('div');
    screen.className = 'boot lost';
    screen.setAttribute('role', 'status');
    // the number isn't read aloud every second
    screen.innerHTML = '<b class="lost-num" aria-hidden="true"></b><h2></h2><p></p>';
    document.body.append(screen);
    if (!await reconnect()) {
      return;
    }

    await loadAgain();
    const leaving = screen;
    screen = null;
    await wait(700);
    leaving.classList.add('out');
    document.dispatchEvent(new Event('rabbidlab:online'));
    await wait(500);
    leaving.remove();
  }

  // while starting, installing or signing out there is a screen already
  function isExpected() {
    return R.session.isOver() || R.updateScreen.isUnderWay();
  }

  // one failed read may be a hiccup, so the server is asked once more
  async function check() {
    if (screen || isAsking || isExpected() || document.body.classList.contains('booting')) {
      return;
    }

    isAsking = true;
    const answer = await read('/api/status');
    isAsking = false;
    if (!answer && !screen && !isExpected()) {
      show();
    }
  }

  R.connection = {
    serverName,
    check,
    show,
  };
})();
