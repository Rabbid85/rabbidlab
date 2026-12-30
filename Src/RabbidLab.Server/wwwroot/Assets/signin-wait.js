// after wrong passwords: the wait before the next try, a locked name and the administrator's way back in
(() => {
  const { $, showError } = window.RabbidLabSignIn;
  const KINDS = ['local', 'ad'];

  // one each, both names can be waiting
  const countdowns = { local: 0, ad: 0 };

  function isUnlocking(kind) {
    return !$(`${kind}-code-box`).hidden;
  }

  function unlockCode(kind) {
    return isUnlocking(kind) ? $(`${kind}-code`).value : undefined;
  }

  function release(kind) {
    clearInterval(countdowns[kind]);
    const button = $(`${kind}-go`);
    button.disabled = false;
    button.classList.remove('wait', 'fill', 'locked');
    button.style.removeProperty('transition');
    button.style.removeProperty('background-size');
    button.textContent = isUnlocking(kind) ? 'Unlock and sign in' : button.dataset.words;
    $(`${kind}-password`).disabled = false;
  }

  function lock(kind) {
    const button = $(`${kind}-go`);
    button.disabled = true;
    button.classList.add('wait', 'locked');
    button.textContent = 'Locked out';
    $(`${kind}-password`).disabled = true;
    $('admin-unlock').hidden = false;
  }

  function written(seconds) {
    if (seconds < 60) {
      return `${seconds} s`;
    }
    return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
  }

  // one css transition over the whole wait, a script would have to redraw it all the time
  function fill(button, seconds) {
    button.disabled = true;
    button.classList.add('wait', 'fill');
    button.style.setProperty('transition', 'none');
    button.style.setProperty('background-size', '0% 100%');
    void button.offsetWidth;
    button.style.setProperty('transition', `background-size ${seconds}s linear`);
    button.style.setProperty('background-size', '100% 100%');
  }

  function countDown(kind, seconds) {
    const until = Date.now() + seconds * 1000;
    const words = isUnlocking(kind) ? 'Try again in' : 'Retry in';
    const button = $(`${kind}-go`);
    fill(button, seconds);

    const tick = () => {
      const left = Math.ceil((until - Date.now()) / 1000);
      if (left <= 0) {
        release(kind);
        return;
      }
      button.textContent = `${words} ${written(left)}`;
    };
    tick();
    countdowns[kind] = setInterval(tick, 1000);
  }

  function holdBack(kind, answer) {
    const button = $(`${kind}-go`);
    button.dataset.words ||= button.textContent;
    release(kind);

    if (answer?.locked && !isUnlocking(kind)) {
      lock(kind);
    } else if (answer?.wait) {
      countDown(kind, answer.wait);
    }
  }

  // another name, so nothing of the last one's wait or lock is left
  function startOver(kind) {
    const wasHeld = $(`${kind}-go`).dataset.words;
    if (!wasHeld) {
      return;
    }

    $(`${kind}-code-box`).hidden = true;
    $('admin-unlock').hidden = true;
    showError('');
    release(kind);
  }

  function askUnlockCode() {
    const kind = $('ad-form').hidden ? 'local' : 'ad';
    $(`${kind}-code-box`).hidden = false;
    $('admin-unlock').hidden = true;
    showError('');
    release(kind);
    $(`${kind}-password`).focus();
  }

  function startWaits() {
    for (const kind of KINDS) {
      $(`${kind}-user`).addEventListener('input', () => startOver(kind));
    }
    $('admin-unlock').addEventListener('click', askUnlockCode);
  }

  Object.assign(window.RabbidLabSignIn, { startWaits, holdBack, startOver, unlockCode });
})();
