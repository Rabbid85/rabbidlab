// Sync: every DC with every other, then Microsoft 365 through Entra Connect. This draws the page and takes its clicks
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, count, get, has } = R;
  const { sync } = R;
  const { at, m365Label } = sync.parts;

  const FILTERS = [
    ['all', 'Everything'],
    ['user', 'Users'],
    ['group', 'Groups'],
    ['computer', 'Computers'],
    ['bad', 'Problems'],
  ];
  const HOURS_25 = 25 * 3600000;

  // --- the top ---
  function drawState(waiting) {
    const el = $('sync-state');
    if (sync.data.running) {
      R.topState(el, 'Syncing');
    } else if (waiting) {
      R.topState(el, '');
    } else {
      R.topState(el, 'In sync', 'ok');
    }
  }

  // Entra Connect, Entra Cloud Sync, or neither
  function m365Words() {
    const { entra, m365 } = sync.data;
    if (entra?.kind === 'connect') {
      const tenant = entra.tenant ? `, to ${entra.tenant}` : '';
      return {
        label: 'Last Microsoft 365 sync',
        value: m365?.at ? at(m365.at) : 'Not yet',
        tip: `Entra Connect on ${entra.server}${tenant}.`,
      };
    }
    if (entra?.kind === 'cloud') {
      return {
        label: 'Sync to Entra ID',
        value: 'Cloud Sync',
        tip: 'The service account of Entra Cloud Sync was found in this domain. It syncs by itself, about every 2 minutes.',
      };
    }
    return {
      label: 'Sync to Entra ID',
      value: 'None found',
      tip: 'Checked this domain for Entra Connect (its MSOL_ account) and Entra Cloud Sync (its service account). Neither was found.',
    };
  }

  function drawTop(waiting) {
    const { dcs } = sync.data;
    const { label, value, tip } = m365Words();
    drawState(waiting);
    $('sync-n-waiting').textContent = String(waiting);
    $('sync-n-dcs').textContent = `${dcs.filter((dc) => dc.s !== 'bad').length} of ${dcs.length}`;
    $('sync-l-m365').textContent = label;
    $('sync-n-m365').textContent = value;
    $('sync-n-m365').parentElement.dataset.tip = tip;
  }

  // --- the buttons ---
  // empty when they can
  function whyNot(what) {
    if (sync.data.running) {
      return 'A sync is running.';
    }
    if (!has('ad.change')) {
      return 'Your role does not include syncing.';
    }
    if (!sync.data.canSync) {
      return 'Set up the service account first.';
    }
    const needsWindows = what !== 'm365' && !sync.data.windows;
    return needsWindows ? 'Syncing domain controllers requires Rabbid Lab on Windows.' : '';
  }

  function runButton(what, look, icon, label) {
    const why = whyNot(what);
    const off = why ? ` disabled data-tip="${esc(why)}"` : '';
    return `<button type="button" class="${look}" data-sy-run="${what}"${off}>${svg(icon)}${label}</button>`;
  }

  function typeButton(type, label, tip) {
    return `<button type="button" data-sy-type="${type}" aria-pressed="${sync.type === type}" data-tip="${tip}">${label}</button>`;
  }

  // with no Entra Connect there's only the DCs, so one button
  function buttonsHtml() {
    if (!sync.data.m365) {
      return `<div class="sy-acts">${runButton('dcs', 'primary sy-btn', 'refresh', 'Sync DCs')}</div>`;
    }
    const fullNote = `
      <p class="sy-info">
        ${svg('alert')}
        <span>A <b>full sync</b> re-imports every object from AD and Entra ID and re-applies every sync rule. It can take minutes on a small domain or hours on a large one, and other syncs wait until it finishes. Use it after changing sync rules or filtering, or when sync is stuck.</span>
      </p>`;
    return `
      <div class="sy-acts">
        ${runButton('all', 'primary sy-btn', 'refresh', 'Sync all')}
        ${runButton('dcs', 'sy-btn sy-btn2', 'server', 'Sync DCs')}
        ${runButton('m365', 'sy-btn sy-btn2', 'cloud', 'Sync Microsoft 365')}
        <span class="grow"></span>
        <span class="sy-type">
          <span class="sy-typel">Microsoft 365</span>
          <span class="sy-seg" role="group" aria-label="Microsoft 365 sync type">
            ${typeButton('delta', 'Delta', 'Syncs only what changed. Usually under a minute.')}
            ${typeButton('full', 'Full', 'Re-imports every object. Minutes to hours.')}
          </span>
        </span>
      </div>
      ${sync.type === 'full' ? fullNote : ''}`;
  }

  function drawButtons() {
    $('sy-acts').innerHTML = buttonsHtml();
  }

  // --- the page ---
  const pageHtml = () => `
    <div class="gcard sy-card">
      <div class="sy-head">
        <h2 id="sy-title"></h2>
        <p class="muted" id="sy-sub"></p>
      </div>
      <div id="sy-acts"></div>
      <div class="gbar">
        ${sync.lists.dcButton()}
        <div id="sy-dc-tools"></div>
      </div>
      <div class="table adt drows sy-dcs" id="sy-rows"></div>
    </div>
    <div class="gcard">
      <div class="gbar">
        <span class="sy-gtitle">Recent changes</span>
        ${sync.lists.changeButton()}
        <span class="sy-seg" id="sy-filters"></span>
        <div id="sy-feed-tools"></div>
      </div>
      <div class="table adt drows" id="sy-feed"></div>
    </div>`;

  // a day of changes, more when a DC has missed some for longer
  function aboutChanges() {
    const { changes, since, more, last } = sync.data;
    const number = changes.length ? count(changes.length, 'change') : 'No changes';
    const span = Date.now() - R.toMs(since) < HOURS_25 ? 'in the last day' : `since ${at(since)}`;
    const newest = more ? ', the newest 300 shown' : '';
    const lastSync = last ? ` Last sync at ${at(last)}.` : '';
    return `${number} ${span}${newest}.${lastSync}`;
  }

  function filterButton([key, label]) {
    return `<button type="button" data-sy-filter="${key}" aria-pressed="${sync.filter === key}">${label}</button>`;
  }

  sync.draw = () => {
    const body = $('sync-body');
    const waiting = sync.waiting().length;
    R.skeleton(body, '');
    if (!$('sy-rows')) {
      body.innerHTML = pageHtml();
      sync.lists.make();
    }
    $('sy-title').textContent = waiting ? `${count(waiting, 'change')} pending replication` : 'All domain controllers are in sync';
    $('sy-sub').textContent = aboutChanges();
    $('sy-filters').innerHTML = FILTERS.map(filterButton).join('');
    drawButtons();
    sync.lists.draw();
    drawTop(waiting);
    sync.panel.draw();
  };

  $('page-sync').addEventListener('click', (event) => {
    if (sync.lists.click(event)) {
      return;
    }
    const clicked = event.target.closest('[data-sy-run], [data-sy-type], [data-sy-filter], [data-sy-open]');
    if (!clicked || clicked.disabled) {
      return;
    }
    const { syRun, syType, syFilter, syOpen } = clicked.dataset;
    if (syRun) {
      sync.run(syRun);
    } else if (syType) {
      sync.type = syType;
      drawButtons();
    } else if (syFilter) {
      sync.filter = syFilter;
      sync.draw();
    } else {
      sync.panel.open(syOpen);
    }
  });

  // --- going there ---
  document.addEventListener('rabbidlab:show', ({ detail: [page] }) => {
    if (page !== 'sync') {
      sync.stop();
      return;
    }
    if (sync.data) {
      sync.draw();
    } else {
      R.skeleton($('sync-body'), 'rows', 6);
    }
    sync.open();
  });

  document.addEventListener('visibilitychange', () => {
    if (!document.hidden && R.where()[0] === 'sync') {
      sync.read();
    }
  });

  R.ahead(async () => {
    if (sync.canSee() && !sync.data) {
      const answer = await get('/api/sync');
      sync.data ||= answer;
    }
  });

  // --- on the Overview ---
  const TONES = { bad: 'bad', wait: 'warn', run: 'warn' };

  function homeRow(name, icon, part, words) {
    return { id: name, tone: TONES[part.s] || '', icon, name, v: words };
  }

  R.homePart('sync', {
    group: 'Directory',
    title: 'Sync',
    icon: 'refresh',
    about: 'Each domain controller, and whether it is in sync',
    can: sync.canSee,
    open: ['Sync', '#sync'],
    cols: ['Domain controller', 'State', 'Site'],
    none: 'No domain controllers were found.',
    every: 60000,
    read: () => get('/api/sync'),
    rows: ({ dcs, m365 }) => {
      const rows = dcs.map((dc) => homeRow(dc.name, 'server', dc, [dc.label, dc.site]));
      if (m365) {
        rows.push(homeRow('Microsoft 365', 'cloud', m365, [m365Label(m365), m365.server]));
      }
      return rows;
    },
    go: () => { location.hash = '#sync'; },
  });
})();
