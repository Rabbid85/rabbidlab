// Domain health, On each computer: the line above the list, and why some computers couldn't be read
(() => {
  const R = window.RabbidLab;
  const { esc, svg, dcSettings } = R;
  const { KIND_WORDS, isRead, computerCount, settingsFor, computersOf, offCount, readAt } = dcSettings;

  const POLICY = 'Network access: Remotely accessible registry paths and subpaths';

  const hasDcs = (kind) => kind === 'all' || kind === 'dc';
  const line = (icon, title, text = '', look = '') => `${svg(icon, look)}<span><b>${esc(title)}</b> ${esc(text)}</span>`;
  const warning = (text) => `<span class="warn">${esc(text)}</span>`;

  // PC01, PC02, PC03 and 12 more
  function firstNames(names) {
    return names.length <= 4 ? R.listed(names) : `${names.slice(0, 3).join(', ')} and ${names.length - 3} more`;
  }

  // --- why ---
  const REASONS = {
    denied: (names, { user }) => `${user || 'The service account'} cannot read the registry on ${names}. Add the registry paths to ${POLICY} in their GPO, or read as an account in their Administrators group.`,
    registry: (names) => `The Remote Registry service is not running on ${names}. Set it to Automatic with a GPO, under System Services.`,
    unreachable: (names) => `${names} could not be reached on port 445. Check that they are on, and that the firewall allows File and Printer Sharing.`,
    client: (names) => `The client on ${names} has not sent its security settings yet. It sends them with its next inventory, once it has updated to this version.`,
  };

  // by reason, the names of the computers. Anything we have no reason for goes by its own words
  function unreadComputers(settings, kind) {
    const found = {};
    for (const { values, kindOf } of settingsFor(settings, kind)) {
      for (const [name, value] of Object.entries(values)) {
        if (!isRead(value) && value.problem && (kind === 'all' || kindOf[name] === kind)) {
          const reason = value.why in REASONS ? value.why : value.problem;
          (found[reason] ||= new Set()).add(name);
        }
      }
    }
    return found;
  }

  function warnings(settings, kind) {
    const unread = unreadComputers(settings, kind);
    const known = Object.keys(REASONS).filter((reason) => unread[reason]).map((reason) => {
      const text = warning(REASONS[reason](firstNames([...unread[reason]].sort()), settings.info));
      const copy = reason === 'denied' ? '<button type="button" class="small" data-banner="dcs-paths">Copy the paths</button>' : '';
      return text + copy;
    });
    const others = Object.keys(unread).filter((reason) => !(reason in REASONS)).slice(0, 2).map(warning);
    return [...known, ...others].join('');
  }

  // --- the line itself ---
  const HOW = {
    all: ' Domain controllers are read over the network; servers and PCs send theirs through the client.',
    dc: '',
    server: ' Each one’s client sends them with its inventory.',
    pc: ' Each one’s client sends them with its inventory.',
  };

  function noComputers(kind, isReading) {
    if (isReading && hasDcs(kind)) {
      const title = 'Reading security settings from each domain controller.';
      return line('refresh', title, 'They show here as soon as they are read.', 'dcs-spin');
    }
    const text = `Servers and PCs show here once the ${R.app()} client is installed and approved on them. It sends their settings with its inventory.`;
    return line('server', `No ${KIND_WORDS[kind][1]} yet.`, text);
  }

  function summary(settings, kind, computers) {
    const [one, many] = KIND_WORDS[kind];
    const total = settingsFor(settings, kind).length;
    const off = offCount(settings, kind);
    const title = off
      ? `${off} of ${total} settings are not compliant on one or more ${many}.`
      : `All ${total} settings are compliant on every ${one} read.`;

    // the newest, iso dates sort as text
    const last = computers.map(({ at }) => at || '').sort().at(-1);
    const read = settings.info.reading && hasDcs(kind)
      ? 'Reading the domain controllers again.'
      : `${computerCount(computers.length, kind)}, last read at ${readAt(last)}.`;
    return line('server', title, read + HOW[kind]);
  }

  dcSettings.banner = (settings, kind) => {
    const { windows, account, reading } = settings.info;
    if (!windows) {
      return line('alert', `Settings are read from each computer only when ${R.app()} runs on Windows.`);
    }
    if (!account) {
      return line('alert', 'Settings are read from each computer as the service account.', 'Set up the service account to read them.');
    }
    const computers = computersOf(settings, kind);
    return computers.length ? summary(settings, kind, computers) + warnings(settings, kind) : noComputers(kind, reading);
  };

  dcSettings.copyPaths = async ({ info: { paths } }) => {
    try {
      await navigator.clipboard.writeText(paths.join('\r\n'));
      R.toast('Copied the registry paths.', `Paste them into ${POLICY}, one per line.`);
    } catch {
      R.toast('Could not copy the registry paths.', paths.join('; '), { tone: 'warn' });
    }
  };
})();
