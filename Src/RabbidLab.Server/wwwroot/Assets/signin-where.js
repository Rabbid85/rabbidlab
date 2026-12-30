// the Where you sign in window, Change opens it over the form
(() => {
  const { $, whereError, needDomains } = window.RabbidLabSignIn;

  let closing = 0;

  function setOpen(isOpen) {
    clearTimeout(closing);
    $('ad-change').setAttribute('aria-expanded', String(isOpen));
    for (const part of document.querySelectorAll('.card-body, .card-foot')) {
      part.inert = isOpen;
    }
  }

  function openWhere() {
    const slot = $('where-slot');
    setOpen(true);
    whereError('');
    slot.hidden = false;
    // drawn closed once, or it doesn't pop in
    void slot.offsetWidth;
    slot.classList.add('open');
    $('where-win').focus({ preventScroll: true });
    needDomains();
  }

  function closeWhere() {
    const slot = $('where-slot');
    setOpen(false);
    slot.classList.remove('open');
    closing = setTimeout(() => {
      slot.hidden = true;
    }, 140);
    $($('ad-user').value ? 'ad-password' : 'ad-user').focus();
  }

  // the first Esc is for an open list
  function closeWithEscape(event) {
    const openList = $('where-win').querySelector('.combo-list:not([hidden])');
    if (event.key === 'Escape' && !openList) {
      closeWhere();
    }
  }

  function startWhere() {
    $('ad-change').addEventListener('click', openWhere);
    $('where-back').addEventListener('click', closeWhere);
    $('where-x').addEventListener('click', closeWhere);
    // before the box itself gets the key and closes its list
    $('where-win').addEventListener('keydown', closeWithEscape, true);
  }

  Object.assign(window.RabbidLabSignIn, { startWhere });
})();
