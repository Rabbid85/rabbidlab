// What the Links pages share: the links as read, and what each one says about itself
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, clock, count } = R;

  const L = {
    all: [],
    states: {},
    // seconds
    checks: { every: 60, downAfter: 30 },
    round: { checked: null, took: 0, due: null },
    groups: [],
    roles: [],
    hidden: new Set(),
    opened: {},
    view: 'panels',
    // board only, small ones aren't kept
    sizes: {},
    isRead: false,
    // no icon at all, null means the first letter
    NO_ICON: 'none',
    NO_GROUP: 'No group',
    // group names can't start with a space
    NEW_GROUP: ' new',
  };
  R.links = L;

  L.find = (id) => L.all.find((link) => link.id === id);
  L.mine = () => L.all.filter((link) => !L.hidden.has(link.id));
  L.inGroup = (group, links = L.all) => links.filter((link) => (link.group || '') === group);
  R.linksNow = () => (L.isRead ? { links: L.mine(), groups: L.groups } : null);

  // for Overview, null until they're read
  L.answers = () => (L.isRead ? L.mine().map((link) => ({
    id: link.id,
    name: link.name,
    url: link.url,
    host: L.hostOf(link.url),
    face: link.icon === L.NO_ICON ? `<i>${svg('link')}</i>` : L.face(link, 'hm-logo'),
    tone: L.status(link),
    ms: L.states[link.id]?.ms,
    last: L.opened[link.id]?.last,
  })) : null);

  // the flask over an area, with a bar under it
  L.showProgress = (area, text, detail, part) => {
    R.busy(area, text, detail);
    const cover = area.querySelector(':scope > .busy-cover');
    if (!cover.querySelector('.ld-bar')) {
      cover.insertAdjacentHTML('beforeend', '<span class="ubar ld-bar"><i></i></span>');
    }
    cover.querySelector('.ld-bar i').style.width = `${Math.round(part * 100)}%`;
  };

  // work gets each one, and how many are left to start
  L.atOnce = (items, limit, work) => {
    const waiting = [...items];
    const next = async () => {
      while (waiting.length) {
        const item = waiting.shift();
        await work(item, waiting.length);
      }
    };
    return Promise.all(Array.from({ length: limit }, next));
  };

  // --- addresses ---
  L.hostOf = (url) => {
    try {
      return new URL(url).host;
    } catch {
      return url;
    }
  };
  L.withScheme = (typed) => {
    const url = typed.trim();
    return /^[a-z][a-z0-9+.-]*:\/\//i.test(url) ? url : `http://${url}`;
  };
  L.typedHost = (typed) => L.hostOf(L.withScheme(typed));
  L.isChecked = (link) => /^https?:/i.test(link.url);
  L.hasPicture = (link) => Boolean(link.icon) && link.icon !== L.NO_ICON;

  function isInLab(link) {
    const host = String(link.address || L.hostOf(link.url))
      .toLowerCase()
      .replace(/^\[([^\]]+)\].*$/, '$1')
      .replace(/^([^:]+):\d+$/, '$1');
    const isPrivate = /^(10|127)\.|^192\.168\.|^172\.(1[6-9]|2\d|3[01])\.|^169\.254\.|^(fc|fd|fe80:)/.test(host);
    return isPrivate || !host.includes('.') || /\.(local|lan|home\.arpa|internal|localdomain)$/.test(host);
  }
  L.isInLab = isInLab;

  // --- who sees it ---
  L.whoSees = (link) => {
    if (link.owner) {
      return 'me';
    }
    return link.roles?.length ? 'roles' : 'all';
  };
  L.roleName = (id) => L.roles.find((role) => role.id === id)?.name || id;
  L.roleNames = (ids) => ids.map(L.roleName).join(', ');
  L.whoWords = (link) => ({
    me: 'Only you',
    roles: L.roleNames(link.roles || []),
    all: 'Everyone',
  }[L.whoSees(link)]);
  L.canChange = (link) => (link.owner ? has('links.own') : has('links.edit'));
  L.canAdd = () => has('links.edit') || has('links.own');

  L.whoChip = (link) => {
    if (L.whoSees(link) === 'all') {
      return '';
    }
    const words = L.whoWords(link);
    const tip = link.owner ? 'Only you see this link' : `Only people with ${words} see this link`;
    const icon = link.owner ? 'user' : 'shield';
    return `<i class="lwho${link.owner ? ' me' : ''}" data-tip="${esc(tip)}">${svg(icon)}${esc(words)}</i>`;
  };

  // --- how it answers ---
  L.duration = (seconds) => {
    if (seconds < 60) {
      return `${seconds} seconds`;
    }
    return seconds === 60 ? 'a minute' : `${seconds / 60} minutes`;
  };

  // also the class names in links.css
  L.status = (link) => {
    if (!L.isChecked(link)) {
      return 'none';
    }
    const state = L.states[link.id];
    if (!state) {
      return 'wait';
    }
    if (state.up) {
      return 'up';
    }
    return state.down ? 'down' : 'late';
  };
  L.isDown = (link) => L.status(link) === 'down';
  L.isLate = (link) => L.status(link) === 'late';
  L.isWrong = (link) => L.isDown(link) || L.isLate(link);
  L.wrongClass = (link) => (L.isWrong(link) ? ` ${L.status(link)}` : '');

  L.downFor = (link) => {
    const { since } = L.states[link.id];
    if (!since) {
      return 'Down';
    }
    const minutes = Math.max(1, Math.round((Date.now() - Date.parse(since)) / 60000));
    return minutes >= 120 ? `Down ${Math.floor(minutes / 60)} h` : `Down ${minutes} min`;
  };

  // under its name, the address or what's wrong with it
  L.addressLine = (link) => {
    if (L.isDown(link)) {
      return L.downFor(link);
    }
    return L.isLate(link) ? 'Not responding' : L.hostOf(link.url);
  };

  L.alertWords = (link) => {
    const type = L.states[link.id]?.alert;
    if (!link.sensor || type === '') {
      return 'Off';
    }
    return type ? `On, ${type}` : 'On';
  };
  L.hasAlerts = (link) => L.alertWords(link) !== 'Off';

  // --- when they opened it ---
  L.openedAgo = (iso) => {
    const seconds = (Date.now() - new Date(iso)) / 1000;
    const days = Math.floor(seconds / 86400);
    if (seconds < 60) {
      return 'Just now';
    }
    if (seconds < 3600) {
      return `${Math.floor(seconds / 60)} min ago`;
    }
    if (days < 1) {
      return `${Math.floor(seconds / 3600)} h ago`;
    }
    if (days < 30) {
      return days === 1 ? 'Yesterday' : `${days} days ago`;
    }
    return shortDate(iso);
  };

  function shortDate(iso) {
    return new Date(iso).toLocaleDateString([], { month: 'short', day: 'numeric' });
  }

  L.openedWhen = (link) => {
    const open = L.opened[link.id];
    if (!open) {
      return 'Never';
    }
    const days = -R.daysFromToday(open.last);
    if (days <= 0) {
      return `Today, ${clock(open.last)}`;
    }
    if (days === 1) {
      return 'Yesterday';
    }
    if (days < 7) {
      return `${days} days ago`;
    }
    return days < 14 ? 'Last week' : shortDate(open.last);
  };

  // --- the figures on big links ---
  const FIGURES_KEY = 'rabbidlab.links.figures';
  L.MOST_FIGURES = 4;
  L.FIGURES = [
    ['answer', 'Answer time'],
    ['opened', 'Last opened'],
    ['times', 'Opened this week'],
    ['who', 'Visible to'],
    ['where', 'Where'],
    ['week', 'This week'],
    ['cert', 'Certificate'],
  ];

  function keptFigures() {
    const kept = R.saved(FIGURES_KEY);
    if (!Array.isArray(kept)) {
      return ['answer', 'opened', 'who'];
    }
    const known = kept.filter((key) => L.FIGURES.some(([figure]) => figure === key));
    return [...new Set(known)].slice(0, L.MOST_FIGURES);
  }

  L.figures = keptFigures();
  L.keepFigures = (figures) => {
    L.figures = figures;
    R.save(FIGURES_KEY, figures);
  };

  function answerFigure(link) {
    const state = L.states[link.id];
    const why = state?.why ? `: ${state.why}` : '';
    const since = state?.since ? ` since ${clock(state.since)}` : '';
    return {
      none: { text: 'Not checked', tone: 'quiet', tip: 'Only web addresses are checked.' },
      wait: { text: 'Checking…', tone: 'quiet' },
      up: { text: `${state?.ms} ms`, tone: 'ok' },
      down: { text: 'Down', tone: 'bad', tip: `No response${since}${why}.` },
      late: {
        text: 'Retrying',
        tone: 'warn',
        tip: `Not responding${why}. Marked down after ${L.duration(L.checks.downAfter)}.`,
      },
    }[L.status(link)];
  }

  function openedFigure(link) {
    const open = L.opened[link.id];
    if (!open) {
      return { text: 'Never', tone: 'quiet', tip: 'You haven\'t opened it from here.' };
    }
    return { text: L.openedAgo(open.last), tip: `You last opened it from here ${R.when(open.last)}.` };
  }

  function timesFigure(link) {
    const times = L.opened[link.id]?.week;
    if (!times) {
      return { text: 'None', tone: 'quiet' };
    }
    return { text: times === 1 ? 'Once' : `${times} times`, tip: 'By you, from here, in the last 7 days.' };
  }

  function weekFigure(link) {
    const percent = L.states[link.id]?.week;
    if (percent == null) {
      return link.sensor
        ? { text: 'Not yet', tone: 'quiet', tip: 'Its first checks are on the way.' }
        : { text: 'Alerts off', tone: 'quiet', tip: 'Only a link with alerts on keeps its week.' };
    }
    // rounded down, 99.95 isn't 100
    const text = `${Math.min(100, Math.floor(percent * 10) / 10)}%`;
    const tip = 'How much of the last 7 days it answered.';
    if (percent < 99) {
      return { text, tone: 'bad', tip };
    }
    return { text, tone: percent < 100 ? 'warn' : '', tip };
  }

  function certificateFigure(link) {
    if (!/^https:/i.test(link.url)) {
      return { text: 'None', tone: 'quiet', tip: 'Not an https address.' };
    }
    const cert = L.states[link.id]?.cert;
    if (!cert) {
      return { text: 'Not read yet', tone: 'quiet', tip: 'Read with its next check.' };
    }
    if (cert.days < 0) {
      return { text: 'Expired', tone: 'bad', tip: `It ran out ${count(-cert.days, 'day')} ago.` };
    }
    const tip = `It runs out in ${count(cert.days, 'day')}.`;
    if (cert.self && cert.days >= 30) {
      return { text: 'Self-signed', tone: 'quiet', tip: `Signed by the site itself. ${tip}` };
    }
    return { text: count(cert.days, 'day'), tone: cert.days < 30 ? 'warn' : '', tip };
  }

  function whoFigure(words) {
    return { text: words, tone: words === 'Everyone' ? 'quiet' : '' };
  }

  function whereFigure(link) {
    return isInLab(link) ? { text: 'In the lab' } : { text: 'Internet', tone: 'quiet' };
  }

  // the Edit window passes the people picked there, they aren't saved yet
  L.figure = (key, link, who = L.whoWords(link)) => {
    const figures = {
      answer: ['Answer', answerFigure],
      opened: ['Last opened', openedFigure],
      times: ['Opened this week', timesFigure],
      who: ['Visible to', () => whoFigure(who)],
      where: ['Where', whereFigure],
      week: ['This week', weekFigure],
      cert: ['Certificate', certificateFigure],
    };
    const [label, read] = figures[key];
    return { label, tone: '', tip: '', ...read(link) };
  };

  L.figuresHtml = (link) => {
    const cells = L.figures.map((key) => {
      const { text, label, tone, tip } = L.figure(key, link);
      const hint = tip ? ` data-tip="${esc(tip)}"` : '';
      return `<span class="lfig${tone ? ` ${tone}` : ''}"${hint}><b>${esc(text)}</b><small>${label}</small></span>`;
    });
    return cells.length ? `<span class="lfigs" data-n="${cells.length}">${cells.join('')}</span>` : '';
  };
})();
