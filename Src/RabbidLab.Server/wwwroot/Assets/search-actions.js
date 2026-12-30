// what opening something from the search does, and the things to do that are in it
(() => {
  const R = window.RabbidLab;
  const S = R.search;
  const { $ } = R;

  // a page needs a moment before its button is there
  function waitFor(find, then, delay = 60) {
    const started = Date.now();
    const look = () => {
      const element = find();
      if (element && !element.disabled) {
        then(element);
      } else if (Date.now() - started < 8000) {
        setTimeout(look, 150);
      }
    };
    setTimeout(look, delay);
  }

  R.after = (hash, find, then) => {
    if (location.hash !== hash) {
      location.hash = hash;
    }
    waitFor(find, then);
  };

  function clickOn(hash, selector) {
    R.after(hash, () => document.querySelector(selector), (button) => button.click());
  }

  function openComputer(id) {
    const isListed = () => R.devices.computers().some((computer) => computer.id === id);
    R.after('#seats', () => (isListed() ? document.body : null), () => R.devices.open(id));
  }

  // the panel opens with whatever was opened last, so give it time to change
  function clickInPanel(selector) {
    const { el: panel } = R.panel;
    waitFor(() => panel.open && panel.querySelector(selector), (button) => button.click(), 150);
  }

  const ACTIONS = [
    {
      id: 'scan',
      label: 'Scan the network',
      icon: 'radar',
      hint: 'Network',
      words: 'ping sweep discover find devices',
      can: 'network.scan',
      run: () => clickOn('#network', '#net-scan'),
    },
    {
      id: 'sync',
      label: 'Sync domain controllers',
      icon: 'refresh',
      hint: 'Sync',
      words: 'replicate replication repadmin',
      can: 'ad.change',
      run: () => clickOn('#sync', '[data-sy-run="dcs"]'),
    },
    {
      id: 'updates',
      label: 'Check for updates',
      icon: 'updates',
      hint: 'Updates',
      words: 'update upgrade version',
      can: 'updates.install',
      run: () => $('upd-check').click(),
    },
    {
      id: 'link',
      label: 'Add a link',
      icon: 'plus',
      hint: 'Links',
      words: 'new bookmark site',
      can: 'links.edit',
      run: () => clickOn('#links', '#ln-add'),
    },
    {
      id: 'sensor',
      label: 'Add a sensor',
      icon: 'plus',
      hint: 'Sensors',
      words: 'new check monitor ping',
      can: 'sensors.edit',
      run: () => clickOn('#sensors', '#sn-add'),
    },
    {
      id: 'alert',
      label: 'New alert',
      icon: 'bell',
      hint: 'Alerts',
      words: 'notify notification rule',
      can: 'sensors.alerts',
      run: () => clickOn('#alerts', '#ea-new'),
    },
    {
      id: 'keys',
      label: 'Keyboard shortcuts',
      icon: 'grip',
      hint: 'Settings',
      words: 'keys hotkeys shortcut',
      run: () => {
        location.hash = '#settings/keys';
      },
    },
    {
      id: 'signout',
      label: 'Sign out',
      icon: 'logout',
      hint: 'Your account',
      words: 'log off logout',
      run: () => $('signout').click(),
    },
  ];

  // by the t of a result. it's data and not a function, so Recent still works after a reload
  const OPENERS = {
    hash: ({ h: hash }) => {
      location.hash = hash;
    },
    ad: ({ page, key }) => R.adOpen(page, key),
    pc: ({ id }) => openComputer(id),
    net: ({ id }) => R.openNetwork(id),
    url: ({ u: url }) => window.open(url, '_blank', 'noopener'),
    act: ({ id }) => ACTIONS.find((action) => action.id === id).run(),
  };

  Object.assign(S, {
    ACTIONS,
    clickInPanel,
    open: (go) => OPENERS[go.t](go),
  });
})();
