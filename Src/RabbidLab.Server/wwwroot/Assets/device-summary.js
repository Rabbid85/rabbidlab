// A computer's Summary tab: its errors, details, hardware and network, and uninstalling its client.
(() => {
  const R = window.RabbidLab;
  const { clock, esc, has, howLong, none, section, shortAgo, svg, when } = R;
  const D = R.devices;

  // where on the computer an error happened, the client's own words for it
  const ERROR_AREAS = {
    update: 'Client update',
    'windows-update': 'Windows Update',
    inventory: 'Inventory',
    connection: 'Server connection',
    orders: 'Jobs and commands',
    client: 'Client',
    'group policy': 'Group Policy',
    watch: 'Watched programs',
  };
  const UPDATE_WORDS = {
    turn: (computer) => `${computer.newest} installs later`,
    updating: (computer) => `${computer.newest} is being installed`,
    stopped: (computer) => `${computer.newest} is stopped`,
    back: (computer) => `went back from ${computer.newest}`,
    missing: (computer) => `did not check in after the update to ${computer.newest}`,
  };
  const HOW_TO_WAKE = 'While the computer is on, run the built-in script Enable Wake-on-LAN. Wake from network must also be enabled in the '
    + 'BIOS (often Power On By PCI-E or Wake on LAN), with ErP and deep sleep disabled.';

  // label and text, a line that doesn't apply is left out
  function facts(lines) {
    return R.facts(lines.filter(Boolean).map(([label, text]) => [label, esc(text)]));
  }

  function paragraph(text, look = '') {
    return `<p class="dw-how${look}">${esc(text)}</p>`;
  }

  function versionText(computer) {
    const note = UPDATE_WORDS[computer.update]?.(computer) || (computer.behind ? 'out of date' : '');
    return `${computer.version || '?'}${note ? ` (${note})` : ''}`;
  }

  function groupText(computer) {
    const reason = computer.groupWhy ? `: ${computer.groupWhy}` : '';
    const who = computer.groupBy ? R.personName(computer.groupBy) + reason : 'itself';
    return `${D.groupName(computer) || 'Unknown'}, set by ${who}`;
  }

  function whenAndWho(iso, who) {
    return `${when(iso)}${who ? ` by ${R.personName(who)}` : ''}`;
  }

  function details(computer) {
    const system = ['Operating system', computer.os || 'Unknown'];
    if (computer.server) {
      return section('Details', facts([system, ['Address', 'This server'], [R.app(), computer.version || '?']]));
    }
    return section('Details', facts([
      system,
      ['Signed in', computer.user || 'None'],
      ['Client', versionText(computer)],
      ['Client ID', computer.id],
      ['Group', groupText(computer)],
      ['Address', D.addressText(computer.address)],
      ['Last seen', shortAgo(computer.lastSeen)],
      ['First connected', when(computer.joined)],
      computer.approved && ['Approved', whenAndWho(computer.approved, computer.approvedBy)],
      computer.rejected && ['Rejected', whenAndWho(computer.rejected, computer.rejectedBy)],
    ]));
  }

  function errorHtml(error) {
    const times = error.count > 1 ? `<br>${error.count.toLocaleString()} times` : '';
    return `
      <div class="mrow">
        <div class="two">
          <b>${esc(ERROR_AREAS[error.area] || error.area)}</b>
          <small>${esc(error.message)}</small>
        </div>
        <span class="err-when">${esc(shortAgo(error.at))}${times}</span>
      </div>`;
  }

  function errors(computer) {
    const { problems } = computer;
    if (!problems?.length || D.stateOf(computer) === 'waiting') {
      return '';
    }
    const clear = has('seats.actions') ? `<button type="button" class="small" data-seat-do="clear">${svg('x')}Clear</button>` : '';
    const list = `<div class="dw-list seat-list err-list">${problems.map(errorHtml).join('')}</div>`;
    return section(`Errors <small>${problems.length}</small>`, list, clear);
  }

  // placeholder rows until the server answered, then why there is nothing
  function waitingHtml({ answer }) {
    if (!answer) {
      return '<div data-seat-skel></div>';
    }
    return none(answer.error
      ? `Could not read the inventory from this computer. ${answer.error}`
      : 'No inventory received yet. Computers send their inventory within 30 minutes of approval (client 1.1.165 or later).');
  }

  function driveText(drive) {
    return drive.total ? `${Math.round(100 * drive.free / drive.total)}% free of ${D.gigabytes(drive.total)}` : 'Unknown';
  }

  function hardware({ computer, answer }) {
    if (computer.server) {
      return '';
    }

    const inventory = answer?.inventory;
    if (!inventory) {
      return D.stateOf(computer) === 'waiting' ? '' : section('Hardware', waitingHtml({ answer }));
    }
    return section('Hardware', facts([
      ['Model', [inventory.manufacturer, inventory.model].filter(Boolean).join(' ') || 'Unknown'],
      inventory.serial && ['Serial number', inventory.serial],
      inventory.processor && ['Processor', inventory.processor],
      inventory.memory && ['Memory', D.gigabytes(inventory.memory)],
      inventory.started && ['Uptime', howLong(inventory.started)],
      ['Restart', inventory.restartNeeded ? 'Required to finish an installation' : 'Not required'],
      inventory.antivirus != null && ['Antivirus', inventory.antivirus ? 'On' : 'Off'],
      inventory.bitLocker != null && ['BitLocker', inventory.bitLocker ? 'On' : 'Off'],
      ...inventory.disks.map((drive) => [`Drive ${drive.name}`, driveText(drive)]),
    ]));
  }

  // whether Windows lets a wired card wake it, and what to do when it doesn't
  function wakeFromSleep(wired) {
    if (!wired.length) {
      return ['Wi-Fi only', 'Most Wi-Fi adapters cannot wake a computer. Use a wired connection.'];
    }
    if (wired.some((adapter) => adapter.wake === true)) {
      return ['Enabled in Windows', ''];
    }
    return wired.every((adapter) => adapter.wake === false) ? ['Disabled in Windows', HOW_TO_WAKE] : ['Unknown', ''];
  }

  // Fast startup or the card's own switch stops most computers here, older clients don't say
  function wakeFromShutdown(wired, hasFastStartup) {
    if (!wired.length) {
      return null;
    }
    if (hasFastStartup) {
      return ['Blocked by Fast startup', HOW_TO_WAKE];
    }

    const adapter = wired.find(({ wakeOff }) => wakeOff != null);
    if (!adapter) {
      return null;
    }
    return adapter.wakeOff ? ['Enabled in Windows', ''] : ['Disabled on the network adapter', HOW_TO_WAKE];
  }

  function adapterFact(adapter) {
    const name = adapter.name || (adapter.kind === 'wifi' ? 'Wi-Fi' : 'Ethernet');
    return [name, [adapter.mac, adapter.ip].filter(Boolean).join(' · ')];
  }

  function network({ computer, answer }) {
    const inventory = answer?.inventory;
    const block = D.hooks.seatNet(computer);
    if (computer.server || (!inventory && !block)) {
      return '';
    }
    if (!inventory) {
      return section('Network', block);
    }
    if (!inventory.nics) {
      return section('Network', block + none('Network adapters appear here with client 1.1.195 or later.'));
    }

    const wired = inventory.nics.filter((adapter) => adapter.kind === 'wired');
    const sleep = wakeFromSleep(wired);
    const shutdown = wakeFromShutdown(wired, inventory.fastStartup);
    const how = sleep[1] || shutdown?.[1];
    return section('Network', block + facts([
      ...inventory.nics.map(adapterFact),
      [shutdown ? 'Wake from sleep' : 'Wake-on-LAN', sleep[0]],
      shutdown && ['Wake from shutdown', shutdown[0]],
    ]) + (how ? paragraph(how) : ''));
  }

  // this server without the client
  function installHere(computer) {
    if (!computer.server) {
      return '';
    }
    const text = D.hooks.hereStarted()
      ? `The ${R.app()} client is being installed on this server. The server appears in the list within a few minutes.`
      : `Install the ${R.app()} client on this server from Actions to view its hardware, software and Windows updates, and to run `
        + 'scripts, updates, restarts and WMI queries. The client is approved automatically and updates itself.';
    return section('Install the client on this server', paragraph(text));
  }

  function codeHtml(code) {
    if (!code) {
      return paragraph('Use this code when the computer cannot connect to this server. '
        + 'Entering it on the computer allows uninstalling for 1 hour.');
    }
    const how = code.held
      ? paragraph('On the computer, open Rabbid Lab Client, click Uninstall and enter this code. Uninstalling is then allowed for 1 hour.')
      : paragraph('This computer has not received its code yet. '
        + 'It receives the code at its next check-in (client 1.1.152 or later).', ' warn');
    return `<div class="seat-code"><code>${esc(code.code)}</code>${R.copyButton(code.code)}</div>${how}`;
  }

  // locked on the computer until it's allowed here, or its code is typed there
  function uninstall({ computer, code }) {
    if (!computer.approved || computer.rejected || computer.server || !has('seats.remove')) {
      return '';
    }

    const isAllowed = !!computer.removalUntil;
    const lock = isAllowed
      ? `<span class="seat-lock open">${svg('check')}Allowed until ${esc(clock(computer.removalUntil))}</span>`
      : `<span class="seat-lock">${svg('lock')}Locked</span>`;
    const how = paragraph(isAllowed
      ? 'The client can now be uninstalled on the computer from Rabbid Lab Client or from Installed apps in Windows.'
      : 'The client cannot be uninstalled on the computer until you allow it here or someone enters the uninstall code on the computer.');
    const buttons = `
      <div class="seat-acts">
        <button type="button" data-seat-do="lock">${isAllowed ? 'Lock again' : 'Allow for an hour'}</button>
        <button type="button" class="danger" data-seat-do="uninstall"${computer.uninstalling ? ' disabled' : ''}>
          ${svg('trash')}${computer.uninstalling ? 'Uninstalling' : 'Uninstall now'}
        </button>
      </div>`;
    const showCode = `<button type="button" class="small" data-seat-do="code">${svg('eye')}Show code</button>`;
    return section('Uninstall the client', how + buttons, lock) + section('Uninstall code', codeHtml(code), code ? '' : showCode);
  }

  function summaryHtml(open) {
    const { computer } = open;
    return errors(computer)
      + details(computer)
      + D.hooks.seatCards(computer)
      + hardware(open)
      + network(open)
      + installHere(computer)
      + uninstall(open);
  }

  Object.assign(D, { summaryHtml, waitingHtml });
})();
