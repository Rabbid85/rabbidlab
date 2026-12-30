// everything Ctrl+K can find, and which of it matches what's typed
(() => {
  const R = window.RabbidLab;
  const S = R.search;
  const { has, get, saved, save } = R;
  const ORDER = [
    'Recent',
    'Pages',
    'Users',
    'Groups',
    'Computers',
    'Devices',
    'Network',
    'Links',
    'Sensors',
    'Settings',
    'Actions',
  ];
  const DIRECTORY = {
    user: { group: 'Users', page: 'users', icon: 'user' },
    group: { group: 'Groups', page: 'groups', icon: 'users' },
    computer: { group: 'Computers', page: 'computers', icon: 'laptop' },
  };
  const NOT_RECENT = ['Pages', 'Settings', 'Actions'];
  const GROUPS = { pc: 'Devices', net: 'Network', url: 'Links', hash: 'Sensors' };
  let sensors = [];
  let network = null;

  // of is the thing itself, for its facts at the right
  function pageItem(page) {
    return {
      ref: `page:${page.id}`,
      group: 'Pages',
      icon: page.icon,
      label: page.label,
      hint: page.where,
      letter: S.letterOf(page),
      go: { t: 'hash', h: page.hash },
    };
  }

  function computerItem(computer) {
    return {
      ref: `pc:${computer.id}`,
      group: 'Devices',
      icon: computer.server ? 'server' : 'monitor',
      label: computer.computer,
      hint: computer.os || '',
      go: { t: 'pc', id: computer.id },
      of: computer,
    };
  }

  function networkItem(device) {
    return {
      ref: `net:${device.id}`,
      group: 'Network',
      icon: 'radar',
      label: device.name || device.ip,
      hint: (device.name ? device.ip : device.vendor) || '',
      words: `${device.ip} ${device.vendor || ''} ${device.mac || ''}`,
      go: { t: 'net', id: device.id },
      of: device,
    };
  }

  function linkItem(link) {
    return {
      ref: `link:${link.id}`,
      group: 'Links',
      icon: 'link',
      label: link.name || link.url,
      hint: (link.url || '').replace(/^https?:\/\//, ''),
      words: link.url,
      go: { t: 'url', u: link.url },
      of: link,
    };
  }

  function sensorItem(sensor) {
    return {
      ref: `sensor:${sensor.id}`,
      group: 'Sensors',
      icon: 'activity',
      label: sensor.name,
      hint: sensor.target || sensor.type || '',
      words: `${sensor.type || ''} ${sensor.target || ''}`,
      go: { t: 'hash', h: '#sensors' },
      of: sensor,
    };
  }

  function actionItem(action) {
    return {
      ref: `act:${action.id}`,
      group: 'Actions',
      icon: action.icon,
      label: action.label,
      hint: action.hint,
      words: action.words,
      go: { t: 'act', id: action.id },
    };
  }

  // a page of Settings and its sections, as its own sidebar has them
  function settingsItem(link) {
    const nameOf = (other) => (other.querySelector('span') || other).textContent.trim();
    const { sub, sec = '' } = link.dataset;
    const name = nameOf(link);
    return {
      ref: `set:${sub}:${sec}`,
      group: 'Settings',
      icon: 'gear',
      label: sec ? `${nameOf(settingsPage(sub))} › ${name}` : name,
      hint: 'Settings',
      go: { t: 'hash', h: link.getAttribute('href') },
    };
  }

  function settingsPage(sub) {
    return document.querySelector(`#page-settings nav a[data-sub="${sub}"]:not([data-sec])`);
  }

  function settingsItems() {
    const pages = S.PAGES.map((page) => page.hash);
    return [...document.querySelectorAll('#page-settings nav a[data-sub]:not([hidden], .dev-only)')]
      .filter((link) => S.can(link.dataset.can) && S.can(settingsPage(link.dataset.sub)?.dataset.can))
      .filter((link) => !pages.includes(link.getAttribute('href')))
      .map(settingsItem);
  }

  function everything() {
    const devices = (R.networkNow?.() || network)?.devices || [];
    const links = R.linksNow?.()?.links || [];
    return [
      ...S.pages().map(pageItem),
      ...(has('seats.view') ? R.devices.computers().map(computerItem) : []),
      ...devices.map(networkItem),
      ...links.map(linkItem),
      ...sensors.map(sensorItem),
      ...settingsItems(),
      ...S.ACTIONS.filter((action) => S.can(action.can)).map(actionItem),
    ];
  }

  // pages that weren't opened yet haven't read these
  function readMore(changed) {
    if (S.can('sensors.view')) {
      get('/api/sensors').then((answer) => {
        sensors = answer.sensors || [];
        changed();
      }).catch(() => {});
    }
    if (S.can('network.view') && !R.networkNow?.()) {
      get('/api/network').then((answer) => {
        network = answer;
        changed();
      }).catch(() => {});
    }
  }

  const found = new Map(); // text -> what Active Directory has, until the window is opened again
  let asking = '';
  let timer = 0;

  function directoryItem(match) {
    const { group, page, icon } = DIRECTORY[match.kind];
    const isUser = match.kind === 'user';
    const key = { user: match.username, group: match.dn, computer: match.name }[match.kind];
    return {
      ref: `ad:${match.kind}:${match.dn}`,
      group,
      icon,
      label: match.name,
      hint: (isUser ? match.username : match.where) || '',
      words: `${match.username || ''} ${match.where || ''}`,
      go: { t: 'ad', page, key },
      of: match,
    };
  }

  async function readDirectory(text, changed) {
    asking = text;
    changed();
    const matches = await get(`/api/ad/find?q=${encodeURIComponent(text)}`).catch(() => []);
    found.set(text, matches.map(directoryItem));

    if (asking === text) {
      asking = '';
    }
    changed();
  }

  // the domain is asked as you type, once for each text
  function askDirectory(text, changed) {
    clearTimeout(timer);
    if (text !== asking && text.length >= 2 && !found.has(text) && has('ad.view')) {
      timer = setTimeout(() => readDirectory(text, changed), 220);
    }
  }

  function recentKey() {
    return `rabbidlab.search.recent.${R.me().username}`;
  }

  // the group something opened before belongs to
  function groupOf({ t: type, page }) {
    return GROUPS[type] || R.upperFirst(page);
  }

  function kindOf(go) {
    return groupOf(go).replace(/s$/, '');
  }

  function recent() {
    return saved(recentKey()) || [];
  }

  function remember({ ref, group, icon, label, hint, go }) {
    if (NOT_RECENT.includes(group)) {
      return;
    }
    const item = {
      ref,
      kind: kindOf(go),
      icon,
      label,
      hint,
      go,
    };
    save(recentKey(), [item, ...recent().filter((other) => other.ref !== ref)].slice(0, 6));
  }

  function wordsOf(text) {
    return text.toLowerCase().split(/\s+/).filter(Boolean);
  }

  // names that start with it go first
  function matching(items, text) {
    const words = wordsOf(text);
    const isMatch = ({ label, hint = '', words: more = '', group }) => {
      const all = `${label} ${hint} ${more} ${group}`.toLowerCase();
      return words.every((word) => all.includes(word));
    };
    const [starts, others] = [[], []];
    for (const item of items.filter(isMatch)) {
      (item.label.toLowerCase().startsWith(words[0]) ? starts : others).push(item);
    }
    return [...starts, ...others];
  }

  function itemsFor(text) {
    if (!text) {
      const all = everything();
      return [
        ...recent().slice(0, 3).map((item) => ({ ...item, group: 'Recent' })),
        ...all.filter((item) => ['Pages', 'Actions'].includes(item.group)),
      ];
    }

    const groups = Object.groupBy(matching([...everything(), ...(found.get(text.toLowerCase()) || [])], text), (item) => item.group);
    return ORDER.flatMap((group) => (groups[group] || []).slice(0, group === 'Pages' ? 8 : 6));
  }

  Object.assign(S, {
    everything,
    readMore,
    askDirectory,
    isAsking: (text) => asking === text,
    forgetDirectory: () => found.clear(),
    groupOf,
    kindOf,
    remember,
    wordsOf,
    itemsFor,
  });
})();
