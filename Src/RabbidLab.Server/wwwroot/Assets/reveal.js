// the eye on every password box, also on the ones drawn later
(() => {
  const PASSWORD = 'input[type="password"]';

  function show(wrap, isShown) {
    const eye = wrap.querySelector('.pw-eye');
    const label = isShown ? 'Hide password' : 'Show password';
    wrap.querySelector('input').type = isShown ? 'text' : 'password';
    eye.innerHTML = `<svg aria-hidden="true"><use href="#i-${isShown ? 'eye-off' : 'eye'}"/></svg>`;
    eye.dataset.tip = label;
    eye.setAttribute('aria-label', label);
    eye.setAttribute('aria-pressed', String(isShown));
  }

  function addEye(input) {
    if (input.closest('.pw-wrap')) {
      return;
    }
    const wrap = document.createElement('span');
    wrap.className = 'pw-wrap';
    const eye = document.createElement('button');
    eye.type = 'button';
    eye.className = 'pw-eye';

    input.before(wrap);
    wrap.append(input, eye);
    show(wrap, false);
  }

  function addEyes(element) {
    if (element.matches(PASSWORD)) {
      addEye(element);
    }
    element.querySelectorAll(PASSWORD).forEach(addEye);
  }

  document.addEventListener('click', (event) => {
    const wrap = event.target.closest('.pw-eye')?.closest('.pw-wrap');
    if (wrap) {
      const input = wrap.querySelector('input');
      show(wrap, input.type === 'password');
      input.focus();
    }
  });

  // a window that closes hides its passwords again. close doesn't bubble, so it's caught on the way down
  document.addEventListener('close', (event) => {
    event.target.querySelectorAll('.pw-wrap').forEach((wrap) => show(wrap, false));
  }, true);

  addEyes(document.body);
  new MutationObserver((changes) => {
    for (const { addedNodes } of changes) {
      [...addedNodes].filter((node) => node.nodeType === Node.ELEMENT_NODE).forEach(addEyes);
    }
  }).observe(document.body, { childList: true, subtree: true });
})();
