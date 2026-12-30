// what every piece of the sign-in page uses, the console's own parts aren't loaded here
(() => {
  const KIND = 'rabbidlab-signin-kind';
  const ACCEPTED_HERE = 'rabbidlab.notice.here';
  const BACK = 'rabbidlab.back';
  const FORMS = ['setup-form', 'local-form', 'ad-form', 'co-ways', 'other-kind', 'admin-unlock'];

  let setupCode = '';

  function $(id) {
    return document.getElementById(id);
  }

  // a private window can refuse storage, then nothing is remembered
  function tryStorage(action) {
    try {
      return action();
    } catch {
      return null;
    }
  }

  function rememberKind(kind) {
    tryStorage(() => localStorage.setItem(KIND, kind));
  }

  function lastKind() {
    return tryStorage(() => localStorage.getItem(KIND));
  }

  function acceptNoticeHere(wording) {
    tryStorage(() => sessionStorage.setItem(ACCEPTED_HERE, wording));
  }

  // setting up from another computer, every request needs the code
  function useSetupCode(code) {
    setupCode = code;
  }

  function withSetupCode(headers) {
    return setupCode ? { ...headers, 'X-Rabbid-Lab-Setup': setupCode } : headers;
  }

  function showError(text) {
    $('error').textContent = text;
    $('error').hidden = !text;
  }

  function unreachable(then) {
    return `Could not connect to the server. Check that the Rabbid Lab service is running, then ${then}.`;
  }

  async function getJson(url) {
    const response = await fetch(url, { headers: withSetupCode({ Accept: 'application/json' }) });
    return {
      ok: response.ok,
      body: await response.json().catch(() => ({})),
    };
  }

  // null when the server can't be reached, the page already says so then
  async function send(url, body, button) {
    showError('');
    button.disabled = true;

    const notice = tryStorage(() => sessionStorage.getItem(ACCEPTED_HERE)) || undefined;
    const headers = { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/json', Accept: 'application/json' };
    try {
      const response = await fetch(url, {
        method: 'POST',
        headers: withSetupCode(headers),
        body: JSON.stringify({ ...body, notice }),
      });
      const answer = await response.json().catch(() => null);
      return {
        ok: response.ok,
        answer,
        problem: answer?.error || `The server returned HTTP ${response.status}. Try again.`,
      };
    } catch {
      showError(unreachable('try again'));
      button.disabled = false;
      return null;
    }
  }

  // back to the page they were on when idle signed them out
  function openConsole() {
    const back = tryStorage(() => sessionStorage.getItem(BACK)) || '';
    tryStorage(() => sessionStorage.removeItem(BACK));
    location.replace(back.startsWith('#') ? `/${back}` : '/');
  }

  // the console only plays its opening screen after a sign-in
  function enter() {
    tryStorage(() => sessionStorage.setItem('rabbidlab.signedin', '1'));
    document.body.classList.add('leaving');

    const isStill = matchMedia('(prefers-reduced-motion: reduce)').matches;
    setTimeout(openConsole, isStill ? 0 : 380);
  }

  function hideForms() {
    for (const id of FORMS) {
      $(id).hidden = true;
    }
  }

  function element(tag, text, className) {
    const made = document.createElement(tag);
    made.textContent = text;
    if (className) {
      made.className = className;
    }
    return made;
  }

  // from the sprite at the top of signin.html
  function icon(name) {
    return `<svg aria-hidden="true"><use href="#i-${name}"/></svg>`;
  }

  window.RabbidLabSignIn = {
    $,
    tryStorage,
    rememberKind,
    lastKind,
    acceptNoticeHere,
    useSetupCode,
    showError,
    unreachable,
    getJson,
    send,
    openConsole,
    enter,
    hideForms,
    element,
    icon,
  };
})();
