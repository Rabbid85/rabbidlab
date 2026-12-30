// The session in this tab: signs out when nobody uses the page, and tells the server which tabs are open.
(() => {
  const R = window.RabbidLab;
  const { $ } = R;
  const { HEADERS, fetchQuietly } = R.requests;
  const LAST_USED = 'rabbidlab.active';
  const MINUTE = 60000;

  let idleMinutes = 30; // 0 is never
  let usedHere = Date.now();
  let toldAt = 0;
  let tellingLater = null;
  let isOver = false;
  let mousePlace = '';

  function post(path, options = {}) {
    return fetchQuietly(path, { method: 'POST', headers: HEADERS, ...options });
  }

  // the sign-in page comes back here afterwards
  function toSignIn(isIdle = false) {
    if (location.hash.length > 1) {
      sessionStorage.setItem('rabbidlab.back', location.hash);
    }
    location.replace(isIdle ? `/signin.html?idle=${idleMinutes}` : '/signin.html');
  }

  function timeLeft() {
    if (idleMinutes === 0) {
      return Infinity;
    }

    // another tab in use counts too
    const lastUsed = Math.max(usedHere, Number(R.stored(LAST_USED)) || 0);
    return lastUsed + idleMinutes * MINUTE - Date.now();
  }

  // the server ended it: signed out elsewhere, a new password, or time ran out
  function end() {
    isOver = true;
    toSignIn(timeLeft() <= 0);
  }

  async function signOut() {
    isOver = true;
    await post('/api/signout').catch(() => {});
    location.replace('/signin.html');
  }

  async function signOutIdle() {
    isOver = true;
    await post('/api/signout?idle=true').catch(() => {});
    toSignIn(true);
  }

  function setIdleMinutes(minutes) {
    if (Number.isInteger(minutes)) {
      idleMinutes = minutes;
    }
  }

  async function tellServer() {
    toldAt = Date.now();
    try {
      const response = await post('/api/sessions/active');
      const answer = response.ok ? await response.json() : null;
      setIdleMinutes(answer?.idle);
    } catch {
      // told again a minute from now
    }
  }

  // once a minute is enough
  function tellServerSoon(now) {
    if (now - toldAt >= MINUTE) {
      tellServer();
      return;
    }

    tellingLater ??= setTimeout(() => {
      tellingLater = null;
      tellServer();
    }, MINUTE - (now - toldAt));
  }

  function countUse() {
    const now = Date.now();
    if (now - usedHere < 2000) {
      return;
    }

    usedHere = now;
    R.store(LAST_USED, String(now));
    tellServerSoon(now);
  }

  // browsers send a move when the page shifts under a still mouse
  function hasMoved(event) {
    const place = `${Math.round(event.screenX / 4)},${Math.round(event.screenY / 4)}`;
    const isNew = place !== mousePlace;
    mousePlace = place;
    return isNew;
  }

  function noticeUse(event) {
    // in the warning only its buttons count
    if (isOver || $('idle-dialog').contains(event.target)) {
      return;
    }
    if (event.type === 'mousemove' && !hasMoved(event)) {
      return;
    }
    countUse();
  }

  function stay() {
    usedHere = 0;
    countUse();
    $('idle-dialog').close();
  }

  function warn(left) {
    const dialog = $('idle-dialog');
    const seconds = Math.ceil(left / 1000);
    $('idle-lead').textContent = `No activity was detected for a while. You will be signed out in ${seconds} seconds.`;
    if (!dialog.open) {
      dialog.showModal();
    }
  }

  function checkIdle() {
    if (isOver) {
      return;
    }

    const left = timeLeft();
    if (left <= 0) {
      signOutIdle();
    } else if (left <= MINUTE) {
      warn(left);
    } else if ($('idle-dialog').open) {
      // used again in another tab
      $('idle-dialog').close();
    }
  }

  for (const type of ['pointerdown', 'keydown', 'wheel', 'touchstart', 'mousemove']) {
    addEventListener(type, noticeUse, { capture: true, passive: true });
  }
  $('idle-stay').addEventListener('click', stay);
  $('idle-out').addEventListener('click', signOut);
  $('idle-dialog').addEventListener('cancel', (event) => {
    event.preventDefault();
    stay();
  });
  tellServer();
  setInterval(checkIdle, 1000);

  // the server ends the session a few seconds after the last tab closed
  const bytes = crypto.getRandomValues(new Uint8Array(12));
  const tab = Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');

  function tellTab(gone) {
    post('/api/sessions/tab', { body: JSON.stringify({ id: tab, gone }), keepalive: gone }).catch(() => {});
  }

  tellTab(false);
  setInterval(() => tellTab(false), 30000);
  addEventListener('pagehide', () => tellTab(true));

  R.session = {
    toSignIn,
    end,
    signOut,
    setIdleMinutes,
    isOver: () => isOver,
  };
})();
