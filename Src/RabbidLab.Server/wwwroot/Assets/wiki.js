// the wiki: its articles come from wiki.html, the find box looks in all of their text
(() => {
  const R = window.RabbidLab;
  const { $, esc } = R;

  let articles = null; // [{ key, title, group, html, text }]
  let reading = null;
  const opened = R.recent('wiki');

  const keyInAddress = () => R.where()[2][0];

  async function fetchArticles() {
    const answer = await fetch('Assets/wiki.html');
    if (!answer.ok) {
      throw new Error(answer.statusText);
    }
    const page = new DOMParser().parseFromString(await answer.text(), 'text/html');
    const found = [...page.querySelectorAll('article[data-key]')];
    // signed out, this is the sign-in page
    if (!found.length) {
      throw new Error('The answer is not the wiki.');
    }
    articles = found.map((article) => ({
      ...article.dataset,
      html: article.innerHTML,
      // its lines are broken anywhere, words have to be found across them
      text: article.textContent.replace(/\s+/g, ' ').toLowerCase(),
    }));
  }

  async function load() {
    reading ||= fetchArticles();
    try {
      await reading;
    } catch (error) {
      // opening the wiki again tries again
      reading = null;
      throw error;
    }
  }

  // --- the page ---
  function groupHtml(group, shown, open) {
    const links = shown.filter((article) => article.group === group).map((article) => `
      <a href="#wiki/${article.key}"${article === open ? ' aria-current="page"' : ''}>
        <span class="nm">${esc(article.title)}</span>
      </a>`);
    return `<p class="side-label">${esc(group)}</p>${links.join('')}`;
  }

  function nextLink(article, className, label) {
    return `
      <a href="#wiki/${article.key}" class="${className}">
        <small>${label}</small>
        <b>${esc(article.title)}</b>
      </a>`;
  }

  function draw() {
    const find = $('wiki-find').value.trim().toLowerCase();
    const shown = articles.filter(({ title, text }) => title.toLowerCase().includes(find) || text.includes(find));
    const groups = [...new Set(shown.map(({ group }) => group))];
    const index = Math.max(0, articles.findIndex(({ key }) => key === keyInAddress()));
    const open = articles[index];
    const before = articles[index - 1];
    const after = articles[index + 1];

    $('wiki-toc').innerHTML = groups.map((group) => groupHtml(group, shown, open)).join('')
      || '<p class="side-sub">No articles found.</p>';
    $('wiki-body').innerHTML = `
      <p class="wiki-group">${esc(open.group)}</p>
      <h2>${esc(open.title)}</h2>
      ${open.html}`;
    for (const element of $('wiki-body').querySelectorAll('[data-app]')) {
      element.textContent = R.app();
    }
    $('wiki-next').innerHTML = `
      ${before ? nextLink(before, 'prev', 'Previous') : '<span></span>'}
      ${after ? nextLink(after, 'next', 'Next') : ''}`;
  }

  async function show() {
    if (!articles) {
      R.skeleton($('wiki-toc'), 'rows', 8);
      R.skeleton($('wiki-body'), 'rows', 6);
    }
    try {
      await load();
    } catch {
      $('wiki-toc').innerHTML = '<p class="side-sub">Could not load the articles.</p>';
      $('wiki-body').innerHTML = '<p class="hint problem">Could not load the wiki. Open it again to retry.</p>';
      return;
    }
    draw();
    if (articles.some(({ key }) => key === keyInAddress())) {
      opened.add({ id: keyInAddress() });
    }
  }

  $('wiki-find').addEventListener('input', () => {
    if (articles) {
      draw();
    }
  });
  document.addEventListener('rabbidlab:show', ({ detail: [page] }) => {
    if (page === 'wiki') {
      show();
    }
  });
  R.ahead(load);

  // --- on Overview ---
  // at is when this person last opened it
  async function readAll() {
    await load();
    const times = Object.fromEntries(opened.list().map(({ id, at }) => [id, at]));
    return articles.map((article) => ({ ...article, at: times[article.key] }));
  }

  const lastOpenedFirst = async () => (await readAll()).sort((a, b) => R.toMs(b.at) - R.toMs(a.at));

  async function search(words) {
    const find = words.toLowerCase();
    const isTitled = (article) => article.title.toLowerCase().includes(find);
    const found = (await readAll()).filter((article) => isTitled(article) || article.text.includes(find));
    return found.sort((a, b) => isTitled(b) - isTitled(a));
  }

  R.homePart('wiki', {
    group: 'Help',
    title: 'Wiki',
    icon: 'book',
    about: 'Search it, or go back to what you read last',
    can: () => true,
    open: ['Wiki', '#wiki'],
    cols: ['Article', 'Part', 'Read'],
    find: 'Search the wiki',
    none: 'No articles yet.',
    every: 60000,
    read: lastOpenedFirst,
    search,
    rows: (found) => found.map(({ key, title, group, at }) => ({ id: key, name: title, v: [group, { at }] })),
    go: (key) => {
      location.hash = `#wiki/${key}`;
    },
  });
})();
