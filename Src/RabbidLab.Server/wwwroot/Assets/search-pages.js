// the pages Ctrl+K finds, and the letter after G that goes to each
(() => {
  const R = window.RabbidLab;
  const { has } = R;

  // people can change these in Settings, Keyboard shortcuts. the ids are saved with them, so Activity is still queue
  const LETTERS = {
    overview: 'o',
    links: 'l',
    sensors: 's',
    devices: 'd',
    network: 'n',
    users: 'u',
    groups: 'g',
    computers: 'c',
    gpo: 'p',
    domain: 'h',
    sync: 'y',
    alerts: 'a',
    queue: 'q',
    jobs: 'j',
    workflows: 'f',
    people: 'r',
    wiki: 'w',
    settings: 't',
  };

  const DIRECTORY = 'ad.view ad.connect';
  const JOBS = 'ad.view jobs.view jobs.manage seats.actions seats.installs seats.scripts.run seats.scripts.edit seats.workflows';
  const SECTIONS = {
    Lab: [
      { id: 'overview', label: 'Overview', icon: 'overview', can: 'overview.view' },
      { id: 'queue', label: 'Activity', icon: 'list', can: `activity.view ${JOBS}` },
      { id: 'links', label: 'Links', icon: 'link', can: 'links.view' },
      { id: 'sensors', label: 'Sensors', icon: 'activity', can: 'sensors.view' },
      { id: 'devices', label: 'Devices', icon: 'monitor', can: 'seats.view sessions.view' },
      { id: 'network', label: 'Network', icon: 'radar', can: 'network.view' },
    ],
    'Active Directory': [
      { id: 'users', label: 'Users', icon: 'user', can: DIRECTORY },
      { id: 'groups', label: 'Groups', icon: 'users', can: DIRECTORY },
      { id: 'computers', label: 'Computers', icon: 'laptop', can: DIRECTORY },
    ],
    Directory: [
      { id: 'gpo', label: 'Group Policy', icon: 'policy', can: 'gpo.view' },
      { id: 'domain', label: 'Domain health', icon: 'shield', can: DIRECTORY },
      { id: 'sync', label: 'Sync', icon: 'refresh', can: 'ad.view' },
    ],
    Apps: [
      { id: 'apps', label: 'Connected apps', icon: 'plug', can: 'apps.view' },
      { id: 'bots', label: 'Bots', icon: 'bot', can: 'bots.view' },
    ],
    Alerts: [
      { id: 'alerts', label: 'Alerts', icon: 'bell', can: 'sensors.alerts' },
    ],
    Automation: [

      { id: 'jobs', label: 'Jobs', icon: 'history', can: 'jobs.view jobs.manage' },
      { id: 'workflows', label: 'Workflows', icon: 'org', can: 'ad.view seats.workflows' },
      { id: 'scripts', label: 'Scripts', icon: 'code', can: 'seats.scripts.run seats.scripts.edit seats.workflows' },
    ],
    Settings: [
      { id: 'people', label: 'Roles and people', icon: 'shield', can: 'access.view' },
    ],
    Help: [
      { id: 'wiki', label: 'Wiki', icon: 'book' },
      { id: 'settings', label: 'Settings', icon: 'gear' },
      { id: 'whats-new', label: 'What’s new', icon: 'new' },
    ],
  };
  const HASHES = {
    queue: '#activity',
    devices: '#seats',
    users: '#ad/users',
    groups: '#ad/groups',
    computers: '#ad/computers',
    domain: '#ad/domain',
    people: '#settings/people',
  };

  const PAGES = Object.entries(SECTIONS).flatMap(([where, pages]) => pages.map((page) => ({
    ...page,
    where,
    hash: HASHES[page.id] || `#${page.id}`,
    letter: LETTERS[page.id] || '',
  })));
  let ownLetters = {}; // page id -> letter, - is none

  // permissions as in data-can, one of them is enough
  function can(permissions) {
    return !permissions || permissions.split(/\s+/).some((permission) => has(permission));
  }

  function letterOf(page) {
    const letter = ownLetters[page.id] ?? page.letter;
    return letter === '-' ? '' : letter;
  }

  R.search = {
    PAGES,
    can,
    letterOf,
    pages: () => PAGES.filter((page) => can(page.can)),
    ownLetters: () => ownLetters,
    setOwnLetters: (letters) => {
      ownLetters = letters;
    },
  };
})();
