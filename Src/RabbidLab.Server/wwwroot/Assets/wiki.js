// Wiki (#wiki/<article>). Articles are in Assets/wiki.html, loaded once. The left column lists them by group, Search filters to articles containing the text, and each article ends with links to the previous and next.
(() => {
  const R = window.RabbidLab;
  const { $, esc } = R;
  let articles = null; // [{ key, title, group, html, text }]
  const read = R.recent('wiki');

  const load = async () => {
    if (articles) return;
    const r = await fetch('Assets/wiki.html');
    if (!r.ok) throw new Error(r.statusText);
    const doc = new DOMParser().parseFromString(await r.text(), 'text/html');
    const found = [...doc.querySelectorAll('article[data-key]')].map((a) => ({
      key: a.dataset.key, title: a.dataset.title, group: a.dataset.group, html: a.innerHTML, text: a.textContent.toLowerCase(),
    }));
    // Nothing is kept from a bad read, so opening the wiki again tries again.
    if (!found.length) throw new Error('The wiki is empty');
    articles = found;
  };

  const draw = (key) => {
    const find = $('wiki-find').value.trim().toLowerCase();
    const shown = articles.filter((a) => !find || a.title.toLowerCase().includes(find) || a.text.includes(find));
    const groups = [...new Set(shown.map((a) => a.group))];
    const now = articles.find((a) => a.key === key) || articles[0];
    $('wiki-toc').innerHTML = groups.map((g) => `<p class="side-label">${esc(g)}</p>`
      + shown.filter((a) => a.group === g).map((a) => `<a href="#wiki/${a.key}"${a === now ? ' aria-current="page"' : ''}><span class="nm">${esc(a.title)}</span></a>`).join('')).join('')
      || '<p class="side-sub">No articles found.</p>';
    const i = articles.indexOf(now);
    $('wiki-body').innerHTML = `<p class="wiki-group">${esc(now.group)}</p><h2>${esc(now.title)}</h2>${now.html}`;
    $('wiki-body').querySelectorAll('[data-app]').forEach((e) => { e.textContent = R.app(); }); // the app's name, never the lab's
    const prev = articles[i - 1];
    const next = articles[i + 1];
    $('wiki-next').innerHTML = (prev ? `<a href="#wiki/${prev.key}" class="prev"><small>Previous</small><b>${esc(prev.title)}</b></a>` : '<span></span>')
      + (next ? `<a href="#wiki/${next.key}" class="next"><small>Next</small><b>${esc(next.title)}</b></a>` : '');
  };

  const show = async () => {
    const [, , rest] = R.where();
    // Placeholder rows in the column and the article until the articles are read.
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
    draw(rest[0]);
    if (rest[0] && articles.some((a) => a.key === rest[0])) read.add({ id: rest[0] });
  };

  $('wiki-find').addEventListener('input', () => {
    const [, , rest] = R.where();
    if (articles) draw(rest[0]);
  });
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] === 'wiki') show();
  });

  R.ahead(load);

  // On Overview (home-pages.js): the articles read last here, or the first ones.
  const listed = (xs) => xs.map(({ key, title, group }) => ({ key, title, group, at: read.list().find((r) => r.id === key)?.at }));
  R.homePart('wiki', {
    group: 'Help', title: 'Wiki', icon: 'book', about: 'Search it, or go back to what you read last', can: () => true, open: ['Wiki', '#wiki'],
    cols: ['Article', 'Part', 'Read'], find: 'Search the wiki', none: 'No articles yet.', every: 60000,
    read: async () => { await load(); const last = read.list().map((r) => articles.find((a) => a.key === r.id)).filter(Boolean); return listed([...last, ...articles.filter((a) => !last.includes(a))]); },
    search: async (q) => { const has = (s) => s.toLowerCase().includes(q.toLowerCase()); return listed([...articles.filter((a) => has(a.title)), ...articles.filter((a) => !has(a.title) && has(a.text))]); },
    rows: (got) => got.map((a) => ({ id: a.key, name: a.title, v: [a.group, a.at ? { at: a.at } : ''] })),
    go: (key) => { location.hash = `#wiki/${key}`; },
  });
})();
