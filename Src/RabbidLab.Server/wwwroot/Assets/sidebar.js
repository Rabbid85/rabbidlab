// The sidebar: small when asked or when the window is narrow, and the box that finds a setting.
(() => {
  const R = window.RabbidLab;
  const { $ } = R;
  const SIZE = 'rabbidlab.rail';
  const narrow = matchMedia('(max-width: 760px)');

  function draw() {
    const isSmall = narrow.matches || R.stored(SIZE) === 'small';
    const label = isSmall ? 'Expand' : 'Collapse';
    document.body.classList.toggle('rail-small', isSmall);
    $('rail-collapse').setAttribute('aria-expanded', String(!isSmall));
    $('rail-collapse').title = label;
    $('rail-collapse-text').textContent = label;
  }

  function changeSize() {
    R.store(SIZE, document.body.classList.contains('rail-small') ? 'wide' : 'small');
    draw();
  }

  narrow.addEventListener('change', draw);
  $('rail-collapse').addEventListener('click', changeSize);
  draw();

  const find = $('set-find');
  const list = find.closest('nav');

  function settingsLinks() {
    return [...list.querySelectorAll(':scope > a[data-sub]')];
  }

  function isShown(link) {
    return !link.hidden && !!link.offsetParent;
  }

  // the settings on the page count too, and a sentence may go over several lines of the page
  function hasWords(link, words) {
    const page = document.querySelector(`.sub[data-sub="${link.dataset.sub}"]`);
    return `${link.textContent} ${page.textContent}`.replace(/\s+/g, ' ').toLowerCase().includes(words);
  }

  function linksUnder(heading) {
    const links = [];
    let next = heading.nextElementSibling;
    while (next && next.tagName !== 'P') {
      if (next.tagName === 'A') {
        links.push(next);
      }
      next = next.nextElementSibling;
    }
    return links;
  }

  function findSettings() {
    const words = find.value.trim().toLowerCase();
    const links = settingsLinks();
    for (const link of links) {
      link.hidden = !!words && !hasWords(link, words);
    }
    list.classList.toggle('finding', !!words);

    for (const heading of list.querySelectorAll(':scope > .rail-label')) {
      heading.hidden = !linksUnder(heading).some((link) => !link.hidden && !link.classList.contains('cant'));
    }
    $('set-none').hidden = !words || links.some(isShown);
  }

  find.addEventListener('input', findSettings);
  find.addEventListener('keydown', (event) => {
    const first = event.key === 'Enter' && settingsLinks().find(isShown);
    if (first) {
      location.hash = first.getAttribute('href');
    }
  });
})();
