// the right side of the search: the facts of what is highlighted and what can be done to it
(() => {
  const R = window.RabbidLab;
  const S = R.search;
  const { has, when, upperFirst } = R;
  const KINDS = {
    Pages: 'Page',
    Users: 'Person',
    Groups: 'Group',
    Computers: 'Computer',
    Devices: 'Device',
    Network: 'Network device',
    Links: 'Link',
    Sensors: 'Sensor',
    Settings: 'Setting',
    Actions: 'Action',
  };
  // something opened before as it is now, or as it was when it can't be found anymore
  function current(item) {
    if (item.group !== 'Recent') {
      return item;
    }
    return S.everything().find((other) => other.ref === item.ref) || { ...item, group: S.groupOf(item.go) };
  }

  function statusOf({ locked, enabled }) {
    if (locked) {
      return 'Locked out';
    }
    return enabled === false ? 'Disabled' : 'Enabled';
  }

  // the domain's own list knows more, once it has been read
  function directoryFacts({ group, go, of: match = {} }) {
    const row = R.adPeek(go.page, go.key);
    const where = ['OU', match.where || row?.where];
    if (group === 'Groups') {
      return [
        ['Group type', row && (row.security ? 'Security' : 'Distribution')],
        ['Group scope', row?.scope],
        where,
      ];
    }
    return [
      ['Logon name', group === 'Users' && (match.username || go.key)],
      ['Status', row && statusOf(row)],
      ['Last sign-in', row && (row.lastSignIn ? when(row.lastSignIn) : 'Never')],
      where,
    ];
  }

  function onlineWord({ online }) {
    return online ? 'Online' : 'Offline';
  }

  const FACTS = {
    Pages: ({ hint, letter }) => [
      ['Section', hint],
      ['Shortcut', letter ? `G then ${letter.toUpperCase()}` : 'None'],
    ],
    Users: directoryFacts,
    Groups: directoryFacts,
    Computers: directoryFacts,
    Devices: ({ of: computer }) => computer && [
      ['Status', onlineWord(computer)],
      ['Operating system', computer.os],
      ['Signed in', computer.user],
      ['Last seen', computer.lastSeen && when(computer.lastSeen)],
      ['Client', computer.version],
    ],
    Network: ({ of: device }) => device && [
      ['Type', upperFirst(device.kind || '')],
      ['IP address', device.ip],
      ['Status', device.isNew ? 'New' : onlineWord(device)],
      ['Vendor', device.vendor],
      ['MAC address', device.mac],
    ],
    Links: ({ hint, of: link }) => [
      ['Address', hint],
      ['Group', link?.group],
    ],
    Sensors: ({ of: sensor }) => sensor && [
      ['Type', upperFirst(sensor.type || '')],
      ['Target', sensor.target],
      ['Status', upperFirst(sensor.status || '')],
    ],
    Settings: ({ hint }) => [['Where', hint]],
    Actions: ({ hint }) => [['Where', hint]],
  };

  function directoryActions({ page, key }) {
    const may = (command) => R.adMay(command);
    const isUser = page === 'users';
    const isLocked = isUser && R.adPeek(page, key)?.locked;
    return [
      isLocked && may('unlock') && { label: 'Unlock account', icon: 'unlock', run: () => R.adOpen(page, key, 'unlock') },
      isUser && may('password') && { label: 'Reset password…', icon: 'key', run: () => R.adOpen(page, key, 'password') },
      page === 'groups' && may('members-add')
        && { label: 'Add members…', icon: 'user-plus', run: () => R.adOpen(page, key, 'members-add') },
    ].filter(Boolean);
  }

  function scanAgain(go) {
    S.open(go);
    S.clickInPanel('[data-net-again]');
  }

  // rows: the most common things. more opens the item's own Actions menu
  function actionsFor({ group, go }) {
    const open = { label: group === 'Actions' ? 'Run' : 'Open', icon: 'arrow', run: () => S.open(go) };
    if (go.t === 'ad') {
      return { rows: [open, ...directoryActions(go)], more: () => R.adOpen(go.page, go.key, 'menu') };
    }
    if (go.t === 'pc') {
      const more = () => {
        S.open(go);
        S.clickInPanel('.dw-acts, [data-dw-more]');
      };
      return { rows: [open], more };
    }

    const scan = { label: 'Scan again', icon: 'refresh', run: () => scanAgain(go) };
    return { rows: go.t === 'net' && has('network.scan') ? [open, scan] : [open] };
  }

  S.preview = (highlighted) => {
    const item = current(highlighted);
    return {
      item,
      kind: KINDS[item.group],
      facts: (FACTS[item.group](item) || []).filter(([, value]) => value),
      ...actionsFor(item),
    };
  };
})();
