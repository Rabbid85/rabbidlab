// What the signed-in person may see: pages, settings pages, and everything marked data-can in the page.
(() => {
  const R = window.RabbidLab;

  // the links in the sidebars already say what each page needs
  function readNeeds(links, name) {
    return Object.fromEntries([...document.querySelectorAll(links)].map((link) => [link.dataset[name], link.dataset.can || '']));
  }

  const PAGES = {
    ...readNeeds('.rail a[data-page]', 'page'),
    org: 'ad.view',
    attrs: 'ad.view',
    report: 'activity.view',
  };
  const SETTINGS = readNeeds('.srail a[data-sub]:not([data-sec])', 'sub');

  // in a preview both are the other person's
  let person = null;
  let permissions = new Set();

  function has(permission) {
    return permissions.has(permission);
  }

  // "a b" is either of them, and nobody is allowed anything until sign-in is known
  function allows(list) {
    return !!person && list.split(' ').some(has);
  }

  function canOpen(page) {
    return !person || !PAGES[page] || allows(PAGES[page]);
  }

  function canOpenSettings(name) {
    if (!Object.hasOwn(SETTINGS, name)) {
      return false;
    }
    if (name === 'developer' && !document.body.classList.contains('is-dev')) {
      return false;
    }
    if (name === 'viewas' && person && !person.previews) {
      return false;
    }
    return !person || !SETTINGS[name] || allows(SETTINGS[name]);
  }

  // the wiki is for everyone
  function firstPage() {
    return ['overview', 'links', 'sensors', 'ad', 'seats'].find(canOpen) || 'wiki';
  }

  function firstSettings() {
    return Object.keys(SETTINGS).find(canOpenSettings);
  }

  function hideNotAllowed() {
    for (const element of document.querySelectorAll('[data-can]')) {
      element.classList.toggle('cant', !allows(element.dataset.can));
    }
  }

  function signIn(user) {
    person = user;
    permissions = new Set(user.can);
    hideNotAllowed();
  }

  hideNotAllowed();

  Object.assign(R, {
    has,
    me: () => person,
    access: {
      SETTINGS,
      allows,
      canOpen,
      canOpenSettings,
      firstPage,
      firstSettings,
      signIn,
    },
  });
})();
