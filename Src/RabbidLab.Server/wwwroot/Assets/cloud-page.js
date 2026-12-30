// the four Microsoft cloud pages, #entra/<list>/<view> and so on: made from their services, drawn, and what they do when clicked
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, get, panel, stat } = R;
  const { cloud } = R;
  const { services } = cloud;

  const EVERYTHING = () => true;
  const SECONDS_15 = 15000;
  const MINUTES_2 = 120000;
  const pages = {}; // service -> { list, view, ticked, grid, filter }

  const part = (service, name) => $(`cl-${service}-${name}`);
  const listOf = (service) => services[service].lists[pages[service].list];
  const viewOf = (service) => listOf(service).views.find((view) => view.key === pages[service].view);
  const isRead = (list) => Boolean(cloud.lists[list.path]?.rows);

  function viewRows(service) {
    return cloud.rowsOf(listOf(service)).filter(viewOf(service)?.where || EVERYTHING);
  }

  const shownRows = (service) => viewRows(service).filter(pages[service].filter.test());

  // null while it's being read
  function countWord(list) {
    if (isRead(list)) {
      return cloud.rowsOf(list).length.toLocaleString();
    }
    return cloud.lists[list.path] ? '—' : null;
  }

  // --- making the pages ---
  function railHtml(service) {
    const links = Object.entries(services[service].lists).map(([key, list]) => `
      <a href="#${service}/${key}" data-cl-list="${key}">
        ${svg(list.icon)}
        <span>${esc(list.name)}</span>
        <small data-cl-n="${key}"></small>
      </a>
      <div class="dkids" data-cl-views="${key}"></div>`);
    return `
      <nav class="dnav lists" id="cl-${service}-rail" aria-label="${esc(services[service].name)}">
        <p class="rail-label">Browse</p>
        ${links.join('')}
        <div class="dir-acct" data-cl-acct hidden>
          ${svg('cloud')}
          <span data-cl-tenant></span>
          <button type="button" class="icon" data-cl-conn data-tip="Connection" aria-label="Connection">${svg('gear')}</button>
        </div>
      </nav>`;
  }

  function pageHtml(service) {
    return `
      <header class="ptop">
        <h1>${esc(services[service].name)}</h1>
        <em class="ptop-state" id="cl-${service}-state" hidden></em>
        <div class="ptop-nums" id="cl-${service}-stats"></div>
      </header>
      <div class="cl-gate" id="cl-${service}-gate"></div>
      <div class="dir-area">
        ${railHtml(service)}
        <div class="dmain">
          <div class="lib" id="cl-${service}-lib">
            <div class="lib-body">
              <div class="dbar">
                <div class="tabs2" id="cl-${service}-tabs"></div>
                <span class="grow"></span>
                <div class="cmd-side">
                  <span class="cmd-l">View</span>
                  <span id="cl-${service}-rows"></span>
                  <div class="gdock">
                    <button type="button" data-cl-refresh data-tip="Refresh" aria-label="Refresh">${svg('refresh')}</button>
                    <button type="button" class="gexp" data-cl-export data-tip="Export" aria-label="Export">${svg('download')}</button>
                  </div>
                </div>
              </div>
              <div id="cl-${service}-fbar"></div>
              <p class="hint note" id="cl-${service}-note" hidden></p>
              <div class="gcard">
                <div class="gbar">
                  <button type="button" class="small" id="cl-${service}-act" aria-haspopup="menu" disabled>
                      Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}
                    </button>
                  <div id="cl-${service}-tools"></div>
                </div>
                <div class="table adt drows" id="cl-${service}-table"></div>
              </div>
              <p class="hint problem" id="cl-${service}-problem" hidden></p>
            </div>
          </div>
        </div>
      </div>`;
  }

  function emptyWords(service) {
    const list = listOf(service);
    return cloud.lists[list.path]?.error ? `Could not read ${list.name.toLowerCase()}.` : `No ${list.noun}.`;
  }

  function makePage(service) {
    const store = `rabbidlab.cloud.${service}`;
    const page = {
      list: Object.keys(services[service].lists)[0],
      view: 'all',
      ticked: new Set(),
    };
    pages[service] = page;
    $(`page-${service}`).innerHTML = pageHtml(service);
    page.grid = R.grid({
      el: part(service, 'table'),
      store,
      key: () => page.list,
      cols: () => listOf(service).cols,
      sort: () => listOf(service).sort,
      lead: () => R.grid.tickColumn('clTick', (row) => listOf(service).cols[0].get(row), cloud.keyOf),
      row: (row) => ` data-cl-row="${esc(cloud.keyOf(row))}"`,
      empty: () => emptyWords(service),
      loading: () => !cloud.lists[listOf(service).path],
      redraw: () => draw(service),
    });
    page.filter = R.filter.bar({
      el: part(service, 'fbar'),
      store,
      key: () => page.list,
      grid: () => page.grid,
      noun: () => listOf(service).noun,
      rows: () => viewRows(service),
      redraw: () => draw(service),
    });
    listen(service);
  }

  // --- drawing ---
  function viewHtml(service, view) {
    const { list, view: openView } = pages[service];
    const number = cloud.rowsOf(listOf(service)).filter(view.where || EVERYTHING).length;
    const tone = number && view.tone ? `tone ${view.tone}` : '';
    const current = view.key === openView ? ' aria-current="page"' : '';
    return `
      <a href="#${service}/${list}/${view.key}"${current}>
        <span class="nm">${esc(view.label)}</span>
        <small class="${tone}">${isRead(listOf(service)) ? number.toLocaleString() : ''}</small>
      </a>`;
  }

  // only the open list shows its views
  function drawViews(service, holder) {
    const isOpen = holder.dataset.clViews === pages[service].list;
    const views = isOpen ? listOf(service).views : [];
    holder.innerHTML = views.map((view) => viewHtml(service, view)).join('');
  }

  function drawRail(service) {
    const page = $(`page-${service}`);
    const { lists } = services[service];
    for (const link of page.querySelectorAll('a[data-cl-list]')) {
      const key = link.dataset.clList;
      if (key === pages[service].list) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
      link.querySelector('small').textContent = isRead(lists[key]) ? countWord(lists[key]) : '';
    }
    for (const holder of page.querySelectorAll('[data-cl-views]')) {
      drawViews(service, holder);
    }
    page.querySelector('[data-cl-acct]').hidden = false;
    page.querySelector('[data-cl-tenant]').textContent = cloud.connection.domain || cloud.connection.tenant || '';
  }

  function drawTab(service, rows) {
    const list = listOf(service);
    const view = pages[service].view === 'all' ? null : viewOf(service);
    const number = isRead(list) ? rows.length.toLocaleString() : '';
    const name = view?.label || list.name;
    part(service, 'tabs').innerHTML = `<a aria-current="true">${svg(list.icon)}${esc(name)} <small>${number}</small></a>`;
  }

  function drawLine(service, name, text) {
    part(service, name).hidden = !text;
    part(service, name).textContent = text;
  }

  function drawTicks(service) {
    R.grid.ticks(part(service, 'table'), 'clTick', pages[service].ticked);
    R.grid.actions(part(service, 'act'), tickedRows(service).length, `Select ${listOf(service).noun} first`);
  }

  function drawTable(service, rows) {
    const { list, grid } = pages[service];
    if (cloud.lists[listOf(service).path]) {
      grid.draw(rows);
    } else {
      R.skeleton(part(service, 'table'), 'rows', 6);
    }
    drawTicks(service);
    for (const row of part(service, 'table').querySelectorAll('[data-cl-row]')) {
      row.classList.toggle('dw-on', cloud.panel.isOpen(service, list, row.dataset.clRow));
    }
  }

  function draw(service) {
    const state = cloud.connect.draw(service);
    const isOff = state !== null;
    $(`page-${service}`).classList.toggle('cl-off', isOff);
    R.topState(part(service, 'state'), state || '');
    if (isOff) {
      part(service, 'stats').replaceChildren();
      part(service, 'table').replaceChildren();
      return;
    }

    const rows = shownRows(service);
    const { lists } = services[service];
    part(service, 'stats').innerHTML = Object.values(lists).map((list) => stat(countWord(list), list.name)).join('');
    drawRail(service);
    drawTab(service, rows);
    pages[service].filter.draw();
    pages[service].grid.tools(part(service, 'tools'), part(service, 'rows'));
    drawLine(service, 'problem', cloud.lists[listOf(service).path]?.error || '');
    drawLine(service, 'note', services[service].note?.(cloud.connection) || '');
    drawTable(service, rows);
  }

  cloud.drawPage = () => {
    const service = cloud.openService();
    if (service) {
      draw(service);
    }
  };

  // whatever of it is on screen
  cloud.draw = () => {
    cloud.drawPage();
    if (panel.is('cloud')) {
      cloud.panel.draw();
    }
  };

  // --- clicks ---
  function tickedRows(service) {
    return cloud.rowsOf(listOf(service)).filter((row) => pages[service].ticked.has(cloud.keyOf(row)));
  }

  function saveCsv(service, rows, name) {
    const { grid, list } = pages[service];
    grid.csv(grid.sorted(rows), `${service}-${list}${name}`);
  }

  function clearTicks(service) {
    pages[service].ticked.clear();
    drawTicks(service);
  }

  function refresh(service, button) {
    R.refresh(button, part(service, 'lib'), `Refreshing ${services[service].name}…`, async () => {
      await cloud.connect.readAgain();
      cloud.load(service, true);
      await Promise.all(Object.values(cloud.reading));
    });
  }

  const CLICKS = {
    'cl-connect': (service, button) => cloud.connect.connect(button),
    'cl-signin': () => cloud.connect.openSignIn(),
    'cl-cancel': () => cloud.connect.cancel(),
    'cl-manual': () => cloud.openManual(),
    'cl-back': () => cloud.connect.setAway(false),
    'cl-retry': () => cloud.connect.readAgain(),
    'cl-conn': () => cloud.panel.openConnection(),
    'cl-export': (service) => saveCsv(service, shownRows(service), ''),
    'cl-refresh': refresh,
  };

  function openActions(service, button) {
    const rows = tickedRows(service);
    R.actions.open(button, {
      items: [
        { act: 'export', label: 'Export selected', hint: String(rows.length) },
        { act: 'clear', label: 'Clear selection' },
      ],
      pick: (act) => {
        if (act === 'export') {
          saveCsv(service, rows, '-selected');
        } else {
          clearTicks(service);
        }
      },
    });
  }

  function clickTable(service, event) {
    const { list, ticked } = pages[service];
    const changed = R.grid.tick(event, part(service, 'table'), 'clTick', ticked);
    if (changed !== null) {
      if (changed) {
        drawTicks(service);
      }
      return;
    }
    const row = event.target.closest('[data-cl-row]');
    if (row) {
      cloud.panel.openRow(service, list, row.dataset.clRow);
    }
  }

  function listen(service) {
    $(`page-${service}`).addEventListener('click', (event) => {
      for (const [name, run] of Object.entries(CLICKS)) {
        const button = event.target.closest(`[data-${name}]`);
        if (button) {
          run(service, button);
          return;
        }
      }
    });
    part(service, 'table').addEventListener('click', (event) => clickTable(service, event));
    part(service, 'act').addEventListener('click', (event) => openActions(service, event.currentTarget));
  }

  Object.keys(services).forEach(makePage);

  // --- going to a page, and keeping it fresh ---
  document.addEventListener('rabbidlab:show', async ({ detail: [service, , path] }) => {
    if (!(service in services)) {
      return;
    }
    const [wantedList, wantedView] = path || [];
    const { lists } = services[service];
    const page = pages[service];
    const list = wantedList in lists ? wantedList : Object.keys(lists)[0];
    if (list !== page.list) {
      if (panel.is('cloud')) {
        panel.close();
      }
      page.ticked.clear();
    }
    page.list = list;
    page.view = lists[list].views.some((view) => view.key === wantedView) ? wantedView : 'all';
    draw(service);
    if (!cloud.connection && !cloud.problem) {
      await cloud.readConnection();
    }
    cloud.load(service);
    draw(service);
    cloud.connect.poll();
  });

  R.ahead(async () => {
    if (cloud.canView() && !cloud.connection) {
      await cloud.readConnection();
    }
  });

  // someone else connecting or disconnecting shows here too, a sign-in under way is followed by cloud.connect
  R.live({
    page: () => Boolean(cloud.openService()),
    hold: cloud.isConnecting,
    every: SECONDS_15,
    read: () => get('/api/cloud'),
    now: () => (cloud.problem ? null : cloud.connection),
    draw: (connection) => {
      const before = cloud.connection;
      cloud.connection = connection;
      cloud.problem = '';
      cloud.connect.showChange(before);
    },
  });

  const openPaths = () => Object.values(services[cloud.openService()]?.lists || {}).map((list) => list.path);

  // one list Microsoft refuses says why, the others still update
  R.live({
    page: () => Boolean(cloud.openService()) && cloud.isConnected() && cloud.canView(),
    hold: () => Object.keys(cloud.reading).length > 0,
    every: MINUTES_2,
    read: async () => Object.fromEntries(await Promise.all(openPaths().map(async (path) => [path, await cloud.readList(path)]))),
    now: () => Object.fromEntries(openPaths().map((path) => {
      const { at, ...answer } = cloud.lists[path] || {};
      return [path, answer];
    })),
    draw: (answers) => {
      for (const [path, answer] of Object.entries(answers)) {
        cloud.lists[path] = { ...answer, at: Date.now() };
      }
      cloud.draw();
    },
    areas: () => [cloud.openService() ? part(cloud.openService(), 'table') : null],
  });
})();
