// One page at a time, picked from the address: #sensors, #settings/updates, #seats/computers/online.
(() => {
  const R = window.RabbidLab;
  const { $ } = R;
  const { SETTINGS, canOpen, canOpenSettings, firstPage, firstSettings } = R.access;

  // the page a link led away from, for the way back
  let cameFrom = null;
  let isFromSidebar = false;

  // addresses from older versions still work
  function findMoved(page, rest) {
    const list = `${page}/${rest[0]}`;
    if (['updates', 'activity', 'developer'].includes(page)) {
      return ['settings', page, rest];
    }
    if (page === 'people') {
      return ['settings', 'people', rest];
    }
    if (page === 'role') {
      return ['settings', 'people', ['role', ...rest]];
    }
    if (page === 'local') {
      return ['seats', 'seats', ['admins']];
    }
    if (list === 'seats/scripts') {
      return ['scripts', 'scripts', []];
    }
    if (page === 'lifecycle' || list === 'seats/jobs' || list === 'jobs/history') {
      return ['queue', 'queue', []];
    }
    if (['seats/workflows', 'workflows/computers', 'workflows/people'].includes(list)) {
      return ['workflows', 'workflows', []];
    }
    return null;
  }

  // the page, the settings page or the page again, and what follows it in the address
  function where() {
    const [page, ...rest] = location.hash.slice(1).split('/');
    const moved = findMoved(page, rest);
    if (moved) {
      return moved;
    }
    if (page === 'settings') {
      const name = Object.hasOwn(SETTINGS, rest[0]) ? rest[0] : firstSettings();
      return ['settings', name, rest.slice(1)];
    }
    return [page || firstPage(), page, rest];
  }

  function currentPage() {
    const [name] = where();
    const page = document.querySelector(`.page[data-page="${CSS.escape(name)}"]`);
    return page && canOpen(name) ? page : $(`page-${firstPage()}`);
  }

  function currentSettings() {
    const [, name] = where();
    return document.querySelector(`.sub[data-sub="${canOpenSettings(name) ? name : firstSettings()}"]`);
  }

  function isSettings(page) {
    return page.id === 'page-settings';
  }

  function pageTitle() {
    const page = currentPage();
    return isSettings(page) ? currentSettings().dataset.title : page.dataset.title;
  }

  function setTitle() {
    document.title = `${pageTitle()} · ${R.lab.name()}`;
  }

  function markCurrent(links, isCurrent) {
    for (const link of links) {
      if (isCurrent(link)) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
    }
  }

  // one part of a settings page by its address, or one of its filters
  function findPart(page, settings, name) {
    if (!isSettings(page) || !name) {
      return '';
    }

    const part = settings.querySelector(`.ds-sec[data-sec="${CSS.escape(name)}"]:not(.cant)`);
    const filters = (settings.dataset.filters || '').split(' ');
    return part || filters.includes(name) ? name : '';
  }

  function showSettings(settings, part) {
    const name = settings.dataset.sub;
    for (const links of document.querySelectorAll('.srail .dkids')) {
      links.classList.toggle('open', links.dataset.kids === name);
    }
    for (const section of settings.querySelectorAll('.ds-sec[data-sec]')) {
      section.hidden = !!part && section.dataset.sec !== part;
    }
    settings.classList.toggle('one-sec', !!part);

    markCurrent(document.querySelectorAll('.srail a[data-sub]'), (link) => (
      link.dataset.sub === name && (link.dataset.sec || '') === part
    ));
  }

  function directoryList(name, isDomain, rest) {
    if (isDomain) {
      return 'domain';
    }
    return name === 'ad' ? rest[0] || 'users' : name;
  }

  // Active Directory's pages share one top and one list down the left, they move to the open one
  function showDirectory(page, rest) {
    const name = page.dataset.page;
    const isDomain = name === 'ad' && ['domain', 'dcs'].includes(rest[0]);
    const title = isDomain ? 'Domain health' : 'Active Directory';
    if (name === 'ad') {
      page.dataset.title = title;
    } else {
      $('dir-rail').classList.remove('lists');
    }
    $('dir-rail').classList.toggle('domain-only', isDomain);

    const isDirectory = page.classList.contains('dir-top') && !page.matches('#page-seats, #page-gpo, .cloud-page');
    if (!isDirectory) {
      return;
    }

    page.prepend($('dir-top'));
    page.querySelector('.dir-area').prepend($('dir-rail'));
    $('dir-title').textContent = title;
    markCurrent([$('rail-dir'), $('rail-domain')], (link) => link.id === (isDomain ? 'rail-domain' : 'rail-dir'));

    const list = directoryList(name, isDomain, rest);
    markCurrent(document.querySelectorAll('#dir-rail a[data-adpage]'), (link) => link.dataset.adpage === list);
  }

  // roles and people has no settings list beside it
  function findWayBack(page, settings) {
    if (cameFrom) {
      return cameFrom;
    }
    return isSettings(page) && settings.dataset.sub === 'people' ? { hash: '#settings/account', name: 'Settings' } : null;
  }

  function showWayBack(page, settings) {
    const link = $('backlink');
    const target = findWayBack(page, settings);
    link.hidden = !target;
    if (!target) {
      return;
    }

    link.href = target.hash;
    $('backlink-text').textContent = `Back to ${target.name}`;
    (page.querySelector(':scope > .page-head') || page).prepend(link);
  }

  function show() {
    const page = currentPage();
    const settings = currentSettings();
    const [, , rest] = where();
    for (const each of document.querySelectorAll('.page')) {
      each.hidden = each !== page;
    }
    for (const each of document.querySelectorAll('.sub')) {
      each.hidden = each !== settings;
    }

    markCurrent(document.querySelectorAll('.rail a[data-page]'), (link) => link.dataset.page === page.dataset.page);
    showSettings(settings, findPart(page, settings, rest[0]));
    showDirectory(page, rest);
    showWayBack(page, settings);
    setTitle();
    document.dispatchEvent(new CustomEvent('rabbidlab:show', { detail: where() }));
  }

  // going by the sidebar is moving on, so there is no way back
  document.addEventListener('click', (event) => {
    isFromSidebar = !!event.target.closest('.rail a, .brand');
  }, true);

  // last, after what every other script does with a new address
  document.addEventListener('DOMContentLoaded', () => {
    let last = { page: where()[0], hash: location.hash || `#${where()[0]}`, name: pageTitle() };

    addEventListener('hashchange', () => {
      const [page] = where();
      if (isFromSidebar || cameFrom?.hash === location.hash) {
        cameFrom = null;
      } else if (page !== last.page) {
        cameFrom = { hash: last.hash, name: last.name };
      }
      isFromSidebar = false;
      show();

      // the attribute browser keeps its place while you click through it
      if (page !== 'attrs' || last.page !== 'attrs') {
        document.querySelector('.main').scrollTo(0, 0);
      }
      last = { page, hash: location.hash, name: pageTitle() };
    });
  });

  show();

  Object.assign(R, {
    where,
    pages: {
      show,
      setTitle,
    },
  });
})();
