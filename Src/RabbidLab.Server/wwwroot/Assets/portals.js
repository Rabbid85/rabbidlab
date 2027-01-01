// Links > Admin portals: the sites from portal-catalog.js, by group
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, colour, letter, count } = R;
  const L = R.links;

  const groups = R.portalCatalog;
  const all = groups.flatMap((group) => group.portals);
  const table = $('lp-table');
  const tab = $('ln-portals');

  let openGroup = 'all';
  let openPublisher = '';
  const picked = new Set();

  // --- shared with the Add from the catalogue window ---
  const P = {
    groups,
    all,
    groupName: (id) => groups.find((group) => group.id === id).name,
    // the link they see it as, if it's been added
    linkOf: ({ id }) => L.all.find((link) => link.catalog === id),
  };
  R.portals = P;

  P.matches = ({ name, what, url, group }, text) => {
    const words = `${name} ${what} ${L.hostOf(url)} ${P.groupName(group)}`;
    return words.toLowerCase().includes(text.trim().toLowerCase());
  };

  // by host, the value changes when the icon does
  let icons = {};
  const letterHtml = ({ name }) => `<b>${letter(name)}</b>`;

  P.face = (portal) => {
    const host = L.hostOf(portal.url);
    if (!icons[host]) {
      return `<span class="lx-ic letter" data-color="${colour(portal.name)}">${letterHtml(portal)}</span>`;
    }
    const source = `/api/links/portals/icons/${encodeURIComponent(host)}?v=${encodeURIComponent(icons[host])}`;
    return `
      <span class="lx-ic lp-own">
        <img src="${source}" alt="" loading="lazy" decoding="async" data-lp-icon="${esc(portal.id)}">
      </span>`;
  };

  // --- the list ---
  const PUBLISHERS = [
    [/apple\.com/, 'Apple'],
    [/google\.com/, 'Google'],
    [/samsung/, 'Samsung'],
  ];

  function publisherOf({ group, url }) {
    if (group === 'community') {
      return 'Community';
    }
    return PUBLISHERS.find(([site]) => site.test(url))?.[1] || 'Microsoft';
  }

  function shownPortals() {
    return all.filter((portal) => (openGroup === 'all' || portal.group === openGroup)
      && (!openPublisher || publisherOf(portal) === openPublisher)
      && P.matches(portal, $('lp-find').value));
  }

  const COLUMNS = [
    {
      key: 'name',
      label: 'Portal',
      w: 225,
      fixed: true,
      get: (portal) => portal.name,
      word: (portal) => portal.name,
      cell: (portal) => `
        <div class="who">
          ${P.face(portal)}
          <a class="lp-go ell" href="${esc(portal.url)}" target="_blank" rel="noopener noreferrer"
            tabindex="-1" draggable="false">${esc(portal.name)}</a>
        </div>`,
    },
    {
      key: 'what',
      label: 'Description',
      w: 230,
      on: true,
      get: (portal) => portal.what,
    },
    {
      key: 'host',
      label: 'Address',
      w: 200,
      on: true,
      get: (portal) => L.hostOf(portal.url),
      cell: (portal) => `<span class="mono ell">${esc(L.hostOf(portal.url))}</span>`,
    },
    {
      key: 'group',
      label: 'Group',
      w: 150,
      on: true,
      // the catalogue's order, not A to Z
      get: (portal) => groups.findIndex(({ id }) => id === portal.group),
      text: (portal) => P.groupName(portal.group),
      cell: (portal) => R.ell(P.groupName(portal.group)),
    },
    {
      key: 'had',
      label: 'In Links',
      w: 70,
      on: true,
      get: (portal) => (P.linkOf(portal) ? 'Yes' : 'No'),
    },
    {
      key: 'maker',
      label: 'Publisher',
      w: 85,
      on: true,
      get: publisherOf,
    },
  ];

  const grid = R.grid({
    el: table,
    key: 'portals',
    cols: COLUMNS,
    sort: { key: 'name', dir: 1 },
    lead: R.grid.tickColumn('lpTick'),
    row: () => ' tabindex="0"',
    empty: () => 'No portals match.',
    redraw: () => drawList(),
    picked: () => picked.size,
    clear: clearTicks,
  });

  function drawTicks() {
    R.grid.ticks(table, 'lpTick', picked);
    R.grid.actions($('lp-act'), picked.size, 'Select portals first');
    grid.recount();
  }

  function clearTicks() {
    picked.clear();
    drawTicks();
  }

  function drawList() {
    const portals = shownPortals();
    const ids = new Set(portals.map(({ id }) => id));
    for (const id of picked) {
      if (!ids.has(id)) {
        picked.delete(id);
      }
    }
    grid.draw(portals);
    grid.tools($('lp-tools'), $('lp-rows'));
    R.paint(table);
    drawTicks();
  }

  function groupLink(id, label, number) {
    return `
      <a href="#links/portals" data-lp-g="${id}"${openGroup === id ? ' aria-current="page"' : ''}>
        ${label}
        <small>${number}</small>
      </a>`;
  }

  function drawGroups() {
    const links = groups.map(({ id, name, portals }) => groupLink(id, `<span class="nm">${esc(name)}</span>`, portals.length));
    $('lp-nav').innerHTML = `
      <p class="rail-label">Browse</p>
      ${groupLink('all', `${svg('globe')}<span>All portals</span>`, all.length)}
      <p class="rail-label">Groups</p>
      <div class="dkids lp-kids">${links.join('')}</div>`;
  }

  const addedNow = () => all.filter(P.linkOf).map(({ id }) => id).join();
  let addedDrawn = '';

  function draw() {
    addedDrawn = addedNow();
    $('lp-maker').classList.toggle('set', Boolean(openPublisher));
    $('lp-maker-v').hidden = !openPublisher;
    $('lp-maker-v').textContent = openPublisher;
    drawGroups();
    drawList();
  }

  // --- clicks ---
  $('lp-nav').addEventListener('click', (e) => {
    const id = e.target.closest('[data-lp-g]')?.dataset.lpG;
    if (id) {
      e.preventDefault();
      openGroup = id;
      draw();
    }
  });
  $('lp-find').addEventListener('input', drawList);

  $('lp-maker').addEventListener('click', () => {
    const publishers = Object.entries(Object.groupBy(all, publisherOf));
    R.actions.open($('lp-maker'), {
      items: [
        { act: '', label: 'Any publisher' },
        '-',
        ...publishers.map(([name, portals]) => ({ act: name, label: name, hint: String(portals.length) })),
      ],
      pick: (name) => {
        openPublisher = name;
        draw();
      },
    });
  });

  R.grid.opens(table, 'a.lp-go');
  table.addEventListener('click', (e) => {
    if (R.grid.tick(e, table, 'lpTick', picked)) {
      drawTicks();
    }
  });

  function openActions(place, ids) {
    const portals = all.filter(({ id }) => ids.has(id));
    const notAdded = portals.filter((portal) => !P.linkOf(portal));
    const isOne = portals.length === 1;
    const does = {
      add: () => P.add(notAdded),
      open: () => L.openAll(portals.map(({ url }) => url)),
      copy: () => R.copyText(portals.map(({ url }) => url).join('\n'), isOne ? 'the link' : count(portals.length, 'link')),
    };
    R.actions.open(place, {
      items: [
        {
          act: 'add',
          label: 'Add from the catalogue…',
          hint: String(notAdded.length),
          disabled: !notAdded.length || !L.canAdd(),
        },
        { act: 'open', label: isOne ? 'Open in a new tab' : `Open ${portals.length} in new tabs` },
        { act: 'copy', label: isOne ? 'Copy link' : `Copy ${portals.length} links` },
      ],
      pick: (act) => does[act](),
    });
  }
  $('lp-act').addEventListener('click', () => openActions($('lp-act'), picked));
  R.grid.rightClick(table, 'lpTick', () => picked, openActions);

  // --- the sites' own icons ---
  // the server gets them the first time someone opens this
  const MOST_TRIES = 60;
  let areIconsDone = false;
  let iconTries = 0;
  let iconTimer = 0;

  async function readIcons() {
    clearTimeout(iconTimer);
    if (areIconsDone || tab.hidden) {
      return;
    }
    let answer;
    try {
      answer = await R.get('/api/links/portals/icons');
    } catch {
      // letters will do
      return;
    }

    const isChanged = JSON.stringify(answer.icons) !== JSON.stringify(icons);
    icons = answer.icons;
    areIconsDone = !answer.pulling;
    if (isChanged && !tab.hidden) {
      draw();
    }
    iconTries += 1;
    if (answer.pulling && iconTries < MOST_TRIES) {
      iconTimer = setTimeout(readIcons, 4000);
    }
  }

  // error events don't bubble
  document.addEventListener('error', ({ target }) => {
    const portal = all.find(({ id }) => id === target.dataset?.lpIcon);
    if (portal) {
      const box = target.parentElement;
      box.classList.replace('lp-own', 'letter');
      box.dataset.color = colour(portal.name);
      box.innerHTML = letterHtml(portal);
      R.paint(box.parentElement);
    }
  }, true);

  // --- which tab shows ---
  document.addEventListener('rabbidlab:links', () => {
    if (!tab.hidden && addedNow() !== addedDrawn) {
      draw();
    }
  });

  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , [name]] = e.detail;
    if (page !== 'links') {
      return;
    }
    const isPortals = name === 'portals';
    $('ln-yours').hidden = isPortals;
    $('ln-tools').hidden = isPortals;
    tab.hidden = !isPortals;
    $('ln-tab-portals').textContent = all.length;
    for (const anchor of $('ln-tabs').querySelectorAll('[data-ltab]')) {
      if ((anchor.dataset.ltab === 'portals') === isPortals) {
        anchor.setAttribute('aria-current', 'page');
      } else {
        anchor.removeAttribute('aria-current');
      }
    }
    if (isPortals) {
      draw();
      readIcons();
    }
  });
})();
