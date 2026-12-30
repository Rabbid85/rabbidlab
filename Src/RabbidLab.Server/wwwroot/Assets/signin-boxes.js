// the boxes to type in: their borders, the eye in a password and the caps lock warning
(() => {
  const { $ } = window.RabbidLabSignIn;
  const PASSWORDS = ['local-password', 'local-confirm', 'ad-password'];
  const CODES = ['local-code', 'ad-code'];

  // the label floats into the border, a legend in a fieldset keeps a gap open for it
  function addBorder(box) {
    const label = box.querySelector('.fld');
    const words = document.createElement('span');
    const legend = document.createElement('legend');
    legend.append(words);

    const border = document.createElement('fieldset');
    border.className = 'in-line';
    border.setAttribute('aria-hidden', 'true');
    border.append(legend);
    label.after(border);

    const copyLabel = () => {
      words.textContent = label.textContent;
    };
    copyLabel();
    new MutationObserver(copyLabel).observe(label, { childList: true, characterData: true, subtree: true });
  }

  function reveal(eye, isShown) {
    $(eye.dataset.reveal).type = isShown ? 'text' : 'password';
    eye.classList.toggle('on', isShown);
    eye.setAttribute('aria-label', isShown ? 'Hide password' : 'Show password');
  }

  function addEye(eye) {
    const box = $(eye.dataset.reveal);
    eye.addEventListener('click', () => {
      reveal(eye, box.type === 'password');
      box.focus();
    });
  }

  function addCapsLock(id) {
    const box = $(id);
    const warning = $(`${id}-caps`);

    // autofill sends key events that know nothing about caps lock
    const check = (event) => {
      warning.hidden = !event.getModifierState?.('CapsLock');
    };
    box.addEventListener('keydown', check);
    box.addEventListener('keyup', check);
    box.addEventListener('mousedown', check);
    box.addEventListener('blur', () => {
      warning.hidden = true;
    });
  }

  // a sent password doesn't stay on the page, right or wrong
  function clearPasswords() {
    for (const id of [...PASSWORDS, ...CODES]) {
      $(id).value = '';
    }
    for (const eye of document.querySelectorAll('[data-reveal]')) {
      reveal(eye, false);
    }
  }

  function startBoxes() {
    document.querySelectorAll('.input').forEach(addBorder);
    document.querySelectorAll('[data-reveal]').forEach(addEye);
    PASSWORDS.forEach(addCapsLock);
  }

  Object.assign(window.RabbidLabSignIn, { startBoxes, clearPasswords });
})();
