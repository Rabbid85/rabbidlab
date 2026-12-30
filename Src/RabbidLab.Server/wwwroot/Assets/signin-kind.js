// a local account or Active Directory: the link that switches, and names typed with their place
(() => {
  const {
    $, showError, startOver, showDirectory, needDomains, hasAskedDomains, findDomain, where, goToDomain,
  } = window.RabbidLabSignIn;

  let lab = null;
  let kind = 'local';
  // where the page was before a typed name took it somewhere else
  let before = null;

  function leadFor() {
    if (!lab.setUp) {
      return kind === 'ad' ? 'Connect to your Active Directory domain.' : 'Create the administrator account.';
    }
    // the line under the button says it then
    return lab.domain ? '' : 'Sign in with your local account.';
  }

  function firstBox() {
    if (kind === 'local') {
      return lab.setUp ? 'local-user' : 'local-password';
    }
    return $('ad-domain').value || lab.thisDomain || lab.domain ? 'ad-user' : 'ad-domain';
  }

  function showKind(wanted) {
    kind = wanted;
    const isLocal = kind === 'local';
    $('local-form').hidden = !isLocal;
    $('ad-form').hidden = isLocal;
    // a domain account signs in with the company or with its password
    $('co-ways').hidden = isLocal || !lab.company;

    const lead = leadFor();
    $('lead').textContent = lead;
    $('lead').hidden = !lead;
    $('other-kind').textContent = isLocal ? 'Use Active Directory instead' : 'Use a local account instead';
    $('other-kind').classList.toggle('to-ad', isLocal);

    const isLocked = $(`${kind}-go`).classList.contains('locked');
    $('admin-unlock').hidden = !isLocked;
    showError('');
    showDirectory(!isLocal);
    $(firstBox()).focus();
  }

  function forgetBefore() {
    before = null;
  }

  function switchKind() {
    forgetBefore();
    showKind(kind === 'local' ? 'ad' : 'local');
  }

  // what this browser opens with next time, a typed .\name is only for once
  function pickedKind() {
    return before ? before.kind : kind;
  }

  // like windows: .\name, SERVER\name, DOMAIN\name and name@domain
  function placeOf(typed) {
    const name = typed.trim();
    if (name.startsWith('.\\') || name.startsWith('./')) {
      return { kind: 'local' };
    }

    const slash = name.indexOf('\\');
    const hasSlash = slash > 0;
    const at = name.lastIndexOf('@');
    let place = at > 0 ? name.slice(at + 1) : '';
    if (hasSlash) {
      place = name.slice(0, slash);
    }

    place = place.toLowerCase();
    if (!place) {
      return null;
    }
    if (hasSlash && place === lab.machine.toLowerCase()) {
      return { kind: 'local' };
    }

    const domain = findDomain(place, hasSlash);
    return domain ? { kind: 'ad', domain } : null;
  }

  // what they typed so far goes along, with the caret where it was
  function moveTyped(from, to) {
    const oldName = $(`${from}-user`);
    const name = $(`${to}-user`);
    const { selectionStart, selectionEnd } = oldName;
    name.value = oldName.value;
    oldName.value = '';
    $(`${to}-password`).value = $(`${from}-password`).value;
    $(`${from}-password`).value = '';

    startOver(to);
    showKind(to);
    name.setSelectionRange(selectionStart, selectionEnd);
  }

  function goTo(place) {
    if (place.kind !== kind) {
      moveTyped(kind, place.kind);
    }
    if (place.domain) {
      goToDomain(place.domain, place.server);
    }
  }

  function followName() {
    const typed = $(`${kind}-user`).value;
    if (/[\\@]/.test(typed) && !hasAskedDomains()) {
      needDomains().then(followName);
    }

    const place = placeOf(typed);
    if (place) {
      const { domain, server } = where();
      before ??= { kind, domain: domain.toLowerCase() || lab.domain, server };
      goTo(place);
    } else if (before) {
      const back = before;
      forgetBefore();
      goTo(back);
    }
  }

  function startKind(answer) {
    lab = answer;
    $('other-kind').addEventListener('click', switchKind);
    if (lab.setUp && lab.domain) {
      $('local-user').addEventListener('input', followName);
      $('ad-user').addEventListener('input', followName);
    }
  }

  Object.assign(window.RabbidLabSignIn, { startKind, showKind, forgetBefore, pickedKind });
})();
