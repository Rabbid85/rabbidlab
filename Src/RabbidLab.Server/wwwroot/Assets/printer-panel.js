// Devices, Printers: a printer or a print server in the side panel
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, has, panel, toast, sure, when, many, names, oops, BRAKE } = R;
  const { head, section, facts, qa, none, chip } = R;
  const P = D.printers;

  let shown = null; // { printer, tab }

  const rowOf = (printer) => `printer:${printer.id}`;
  const isShown = () => !!shown && panel.shows('devices', rowOf(shown.printer));
  const hasQueue = (printer) => !!(printer.listed && printer.share && printer.found);

  // --- a printer ---
  function tabsHtml(printer) {
    const tabs = [
      ['summary', 'Summary', ''],
      ['queue', 'Queue', P.queue.count(printer) ?? ''],
      ['history', 'History', ''],
    ];
    const links = tabs.map(([key, label, count]) => {
      const current = shown.tab === key ? ' aria-current="true"' : '';
      return `<a role="tab" data-pq-tab="${key}"${current}>${label}${count === '' ? '' : `<small>${count}</small>`}</a>`;
    });
    return `<div class="tabs2 dw-tabs" role="tablist">${links.join('')}</div>`;
  }

  function buttonsHtml(printer) {
    const buttons = [];

    if (P.canChange() && printer.kind !== 'universal' && printer.computers.length) {
      buttons.push(qa('data-prl-remove', 'trash', 'Remove from all computers'));
    }
    if (hasQueue(printer) && has('seats.printers')) {
      buttons.push(printer.status === 'Paused'
        ? qa('data-pq-printer="resume"', 'play', 'Resume printing')
        : qa('data-pq-printer="pause"', 'pause', 'Pause printing'));
      buttons.push(qa('data-pq-printer="purge"', 'x', 'Cancel all jobs'));
    }

    return buttons.length ? `<div class="dw-bar">${buttons.join('')}</div>` : '';
  }

  function problemsHtml(problems) {
    const lines = problems.map((problem) => `<li>${svg('alert')}<span>${esc(problem)}</span></li>`);
    return `<ul class="pr-probs">${lines.join('')}</ul>`;
  }

  const plain = (label, value) => value != null && value !== '' && [label, esc(value)];
  const mono = (label, value) => value && [label, `<span class="mono">${esc(value)}</span>`];

  function deviceHtml(printer) {
    const { device } = printer;
    if (!device.answered) {
      return none(`No SNMP response from ${printer.ip}. The printer may be off, on a network this server cannot reach, or have SNMP disabled.`);
    }
    return R.supplyBars(device.supplies) + facts([
      plain('Model', device.model),
      mono('Serial number', device.serial),
      plain('Pages printed', device.pages?.toLocaleString()),
      plain('Last checked', when(device.at)),
    ], 'wide');
  }

  function serverFacts(printer) {
    const { found, published } = printer;
    return facts([
      plain('Print server', printer.server),
      mono('Share', printer.share),
      mono('Address', printer.ip),
      mono('Port', printer.port),
      plain('Location', printer.location || 'Not set'),
      plain('Comment', printer.description),
      found && plain('Status', printer.status || 'Ready'),
      found && plain('Jobs in queue', printer.jobs),
      plain('In Active Directory', published ? 'Listed' : 'Not listed'),
    ], 'wide');
  }

  function computerHtml(computer) {
    return `
      <div class="mrow acc-row" data-prl-pc="${esc(computer.id)}">
        <span class="pic small">${svg('monitor')}</span>
        <div class="two">
          <b>${esc(computer.computer)}</b>
          <small>${esc([computer.driver, computer.port].filter(Boolean).join(' · '))}</small>
        </div>
        ${computer.offline ? chip('Offline', 'off', 'power') : ''}
        ${svg('right', 'acc-go')}
      </div>`;
  }

  function summaryHtml(printer) {
    const { problems, computers } = printer;
    const list = computers.length
      ? `<div class="dw-list">${computers.map(computerHtml).join('')}</div>`
      : none('Not installed on any computer. Add it from a computer panel, or select computers and use Actions.');

    return [
      problems.length && section(`Problems <small>${problems.length}</small>`, problemsHtml(problems)),
      printer.device && section('Printer status (SNMP)', deviceHtml(printer)),
      printer.listed && section('Print server', serverFacts(printer)),
      section(`Computers <small>${computers.length}</small>`, list),
    ].filter(Boolean).join('');
  }

  function draw() {
    const { printer, tab } = shown;
    const about = [P.kindName(printer.kind), P.addressText(printer) || printer.server].filter(Boolean).join(' · ');

    panel.body.innerHTML = head('printer', printer.name, about)
      + buttonsHtml(printer)
      + (hasQueue(printer) ? tabsHtml(printer) : '')
      + (tab === 'summary' ? summaryHtml(printer) : P.queue.html(printer, tab));
    if (tab !== 'summary') {
      P.queue.fill(printer, tab);
    }
  }

  function openPrinter(printer) {
    shown = { printer, tab: 'summary' };
    draw();
    panel.open('devices', rowOf(printer));
    D.mark();
    P.queue.read();
  }

  function showTab(tab) {
    shown.tab = tab;
    draw();
    P.queue.read();
  }

  // --- a print server ---
  let shownServer = null;
  let drawnServer = '';
  const isServerShown = () => !!shownServer && panel.shows('devices', `printserver:${shownServer.server}`);

  function sharedHtml(printer) {
    const about = [printer.drivers[0], printer.ip || printer.port].filter(Boolean).join(' · ');
    return `
      <div class="mrow acc-row" data-ps-printer="${esc(printer.id)}">
        <span class="pic small">${svg('printer')}</span>
        <div class="two">
          <b>${esc(printer.name)}</b>
          <small>${esc(about)}</small>
        </div>
        ${printer.status ? chip(printer.status, 'off') : ''}
        ${svg('right', 'acc-go')}
      </div>`;
  }

  function serverHtml(server) {
    if (server.problem) {
      const how = `${R.app()} connects over File and Printer Sharing (port 445) using this server's computer account.`;
      return section('Unreachable', `
        ${problemsHtml([server.problem])}
        ${none(`${how} Last checked ${when(server.at)}.`)}`);
    }

    const printers = P.on(server);
    const list = `<div class="dw-list">${printers.map(sharedHtml).join('')}</div>`;
    return section(`Printers <small>${printers.length}</small>`, printers.length ? list : none('No shared printers.'));
  }

  function openServer(server) {
    shownServer = server;
    drawnServer = serverHtml(server);
    panel.body.innerHTML = head('server', server.server, server.host) + drawnServer;
    panel.open('devices', `printserver:${server.server}`);
    D.mark();
  }

  // --- the list was read again ---
  function refresh() {
    if (isShown()) {
      const now = P.find(shown.printer.id);
      if (!now) {
        panel.close();
        return;
      }

      const isChanged = JSON.stringify(now) !== JSON.stringify(shown.printer);
      shown.printer = now;
      if (isChanged) {
        draw();
      }
      return;
    }

    if (isServerShown()) {
      const now = P.findServer(shownServer.server);
      if (now && serverHtml(now) !== drawnServer) {
        openServer(now);
      }
    }
  }

  // --- what the buttons do ---
  function askRemove(printer) {
    const known = new Map(D.rows().map((computer) => [computer.id, computer]));
    const installs = printer.computers.filter((install) => known.has(install.id));
    const computers = installs.map((install) => known.get(install.id));

    const title = `Remove ${printer.name} from ${many(computers.length)}?`;
    const lead = `${names(computers)}. The printer is removed for all users on each computer.`;
    sure(title, lead, 'Remove', async () => {
      try {
        // a connection is \\server\Printer on one computer and plain Printer on the next, one job per name
        for (const [name, group] of Map.groupBy(installs, (install) => install.as || printer.name)) {
          const on = group.map((install) => known.get(install.id));
          await P.sendJob(on, { action: 'remove', name }, on.length > BRAKE ? on.length : 0);
        }
        toast('Printer removal requested.', `${printer.name} on ${names(computers)}.`);
      } catch (error) {
        oops(error);
      }
    });
  }

  function openShared(id) {
    panel.close();
    P.showTab('printers');
    openPrinter(P.find(id));
  }

  const CLICKS = {
    prlRemove: () => askRemove(shown.printer),
    prlPc: (id) => D.open(id, 'printers'),
    pqTab: showTab,
    pqPrinter: (action) => P.queue.change(shown.printer, action),
  };
  const CLICKABLE = '[data-prl-remove], [data-prl-pc], [data-pq-tab], [data-pq-printer]';

  panel.el.addEventListener('click', (event) => {
    const shared = event.target.closest('[data-ps-printer]');
    if (shared && isServerShown()) {
      openShared(shared.dataset.psPrinter);
      return;
    }

    const button = event.target.closest(CLICKABLE);
    if (button && isShown()) {
      const name = Object.keys(CLICKS).find((key) => key in button.dataset);
      CLICKS[name](button.dataset[name]);
    }
  });

  P.panel = {
    open: openPrinter,
    openServer,
    refresh,
    draw,
    // the printer whose queue is on screen
    queueShown: () => (isShown() && hasQueue(shown.printer) ? shown : null),
  };
})();
