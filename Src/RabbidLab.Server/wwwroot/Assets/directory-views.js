// the open Active Directory page's tabs, and its views down the left with how many are in each
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg } = R;
  const { directory } = R;
  const { pages, lists, open, totals } = directory;

  // two pages that look like one with two tabs
  const HEALTH_TABS = [
    { page: 'domain', icon: 'shield', label: 'Checks' },
    { page: 'dcs', icon: 'server', label: 'On each computer' },
  ];
  const isHealth = () => open.page === 'domain' || open.page === 'dcs';

  const all = () => pages[open.page].views.flatMap(([, views]) => views);
  const find = (key) => all().find((view) => view.key === key) || all()[0];
  const tabs = () => pages[open.page].tabs || [];
  const openTab = () => tabs().find((tab) => tab.key === open.tab) || tabs()[0];

  function isIn(view, row) {
    const tab = openTab();
    return (!tab || tab.where(row)) && (!view.where || view.where(row));
  }

  // rows of the open view, before the filter
  function rows() {
    const view = find(open.view);
    return (lists[open.page] || []).filter((row) => isIn(view, row));
  }

  // counting them all is slow with thousands, so only when the list or the tab is another one
  let counted = { list: null, tab: null, numbers: {} };

  function numbers() {
    const list = lists[open.page] || [];
    const tab = openTab();
    if (counted.list !== list || counted.tab !== tab) {
      const inViews = all().map((view) => [view.key, list.filter((row) => isIn(view, row)).length]);
      counted = { list, tab, numbers: Object.fromEntries(inViews) };
    }
    return counted.numbers;
  }

  // the number beside the page's name on the left
  function countPage(page) {
    const list = lists[page];
    if (list) {
      const [first] = pages[page].tabs || [];
      totals[page] = first ? list.filter(first.where).length : list.length;
    }
  }

  // --- tabs ---
  let otherAskedAt = 0;

  // the tab that isn't open has a number too. once a minute at most, or one that fails is asked for on every draw
  async function readOtherHealthTab() {
    const other = open.page === 'dcs' ? 'domain' : 'dcs';
    if (lists[other] || !directory.info?.state || Date.now() - otherAskedAt < 60000) {
      return;
    }
    otherAskedAt = Date.now();
    try {
      const list = await pages[other].load();
      lists[other] ??= list;
    } catch {
      return;
    }
    if (isHealth()) {
      drawTabs();
    }
  }

  function tabHtml({ attributes, icon, label, number }) {
    return `<a ${attributes}>${svg(icon)}${esc(label)} <small>${number === undefined ? '' : number.toLocaleString()}</small></a>`;
  }

  function healthTab({ page, icon, label }) {
    const current = page === open.page ? ' aria-current="true"' : '';
    return tabHtml({ attributes: `href="#ad/${page}" data-tab="${page}"${current}`, icon, label, number: lists[page]?.length });
  }

  function pageTab({ key, icon, label, where }) {
    const current = key === (openTab()?.key || '') ? ' aria-current="true"' : '';
    return tabHtml({ attributes: `data-tab="${key}"${current}`, icon, label, number: lists[open.page]?.filter(where).length });
  }

  function drawTabs() {
    if (isHealth()) {
      readOtherHealthTab();
      $('dir-tabs').innerHTML = HEALTH_TABS.map(healthTab).join('');
      return;
    }
    const { title, icon } = pages[open.page];
    const shown = tabs().length ? tabs() : [{ key: '', label: title, icon, where: () => true }];
    $('dir-tabs').innerHTML = shown.map(pageTab).join('');
  }

  $('dir-tabs').addEventListener('click', ({ target }) => {
    const key = target.closest('[data-tab]')?.dataset.tab;
    if (key && tabs().length && key !== openTab().key) {
      open.tab = key;
      directory.draw();
    }
  });

  // --- the list down the left ---
  function viewHtml(view) {
    const isRead = Boolean(lists[open.page]);
    const isOpen = view.key === open.view;
    // some count something else than their rows
    const number = view.number && isRead ? view.number() : numbers()[view.key];
    if (view.quiet && !number && !isOpen) {
      return '';
    }
    const tone = number && view.tone ? ` class="tone ${view.tone}"` : '';
    return `
      <a href="#ad/${open.page}/${view.key}"${isOpen ? ' aria-current="page"' : ''}>
        <span class="nm">${esc(view.label)}</span><small${tone}>${isRead ? number.toLocaleString() : ''}</small>
      </a>`;
  }

  function drawViews() {
    const groups = pages[open.page].views.map(([, views]) => views.map(viewHtml).join(''));
    $('dir-views').innerHTML = groups.filter(Boolean).join('<i></i>');
    const entry = open.page === 'dcs' ? 'domain' : open.page;
    document.querySelector(`#dir-rail a[data-adpage="${entry}"]`).after($('dir-views'));
    for (const small of document.querySelectorAll('#dir-rail [data-n]')) {
      small.textContent = totals[small.dataset.n]?.toLocaleString() ?? '';
    }
  }

  R.directoryViews = { all, find, rows, numbers, countPage, drawTabs, drawViews };
})();
