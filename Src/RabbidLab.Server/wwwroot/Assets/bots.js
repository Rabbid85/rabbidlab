// bots: what the whole page shares. The list, Add bot and the pages of one bot are in the bot-*.js files
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, get, send, say, toast, options } = R;

  const PLATFORMS = {
    discord: {
      name: 'Discord',
      about: 'Notifications, rules, welcome messages, a honeypot, posts, commands and members.',
      place: 'Server',
      placeAbout: 'The server this bot works in.',
    },
    slack: {
      name: 'Slack',
      about: 'Notifications and posts.',
      place: 'Workspace',
      placeAbout: 'The workspace this bot works in.',
    },
    teams: {
      name: 'Teams',
      about: 'Notifications only. It posts in the channels you add.',
      place: 'Team',
      placeAbout: 'The channels this bot posts in.',
    },
  };

  // what a bot can do. Each one has a page and can be turned off
  const FEATURES = {
    notify: {
      icon: 'alert',
      name: 'Notifications',
      about: 'Tells a channel what this bot does, and when jobs, workflows and alerts change.',
    },
    rules: {
      icon: 'list',
      name: 'Rules',
      about: 'One post with the rules. New members can be made to agree before they see the other channels.',
    },
    welcome: {
      icon: 'user-plus',
      name: 'Welcome',
      about: 'Posts in a channel who joins the server, and who leaves if you want that too.',
    },
    honeypot: {
      icon: 'shield',
      name: 'Honeypot',
      about: 'A channel nobody should post in. Whoever does is banned or kicked, so spam bots remove themselves.',
    },
    posts: {
      icon: 'message',
      name: 'Posts',
      about: 'Write posts as the bot and edit them later.',
    },
    commands: {
      icon: 'code',
      name: 'Commands',
      about: 'What people can type to the bot in Discord.',
    },
  };

  const STATES = {
    online: { name: 'Online', tone: 'green' },
    connecting: { name: 'Connecting', tone: 'amber' },
    failed: { name: 'Sign-in failed', tone: 'red' },
    off: { name: 'Stopped', tone: 'grey' },
  };

  let all = null; // /api/bots
  let bot = null; // /api/bots/<id>, the one that is open

  const isShown = () => R.where()[0] === 'bots';
  // what comes after #bots in the address: a bot or new, then its page or the platform
  const address = () => (isShown() ? R.where()[2] : []);
  const mayManage = () => Boolean(all?.canManage);
  const pathOf = (id, rest = '') => `/api/bots/${encodeURIComponent(id)}${rest}`;

  function takeAll(read) {
    all = read;
    B.list.draw();
  }

  async function load() {
    try {
      const read = await get('/api/bots');
      say('bt-problem', '');
      takeAll(read);
    } catch (error) {
      say('bt-problem', error.message);
      takeAll(all || { bots: [], events: [], canManage: false });
    }
  }

  async function reload() {
    const { id } = bot;
    const [read] = await Promise.all([get(pathOf(id)), load()]);
    // another one can be open by now
    if (bot?.id === id) {
      bot = read;
      B.draw();
    }
  }

  const failed = (error) => {
    if (!error.cancelled) {
      toast('That did not work.', error.message, { tone: 'warn' });
    }
  };

  // sends a change to the open bot and shows the bot again. What was refused goes back to how it was
  async function change(rest, body, title, text = '') {
    let isSaved = false;
    try {
      await send(pathOf(bot.id, rest), body);
      isSaved = true;
      if (title) {
        toast(title, text);
      }
    } catch (error) {
      failed(error);
    }
    await reload().catch(() => {});
    return isSaved;
  }

  // the button says what it is doing until it is done, so a second click can't send it twice
  async function submit(button, word, problem, work) {
    say(problem, '');
    R.doing(button, word);
    try {
      await work();
    } catch (error) {
      if (!error.cancelled) {
        say(problem, error.message);
      }
    } finally {
      R.doing(button);
    }
  }

  const lock = () => (mayManage() ? '' : ' disabled');
  const picture = (platform) => `<span class="pic bt-pic bt-${platform}">${R.channels.logo(platform)}</span>`;
  const stateBadge = ({ state }) => R.badge(STATES[state].name, STATES[state].tone);

  function button(attributes, icon, label, isMain = false) {
    return `
      <button type="button" class="small${isMain ? ' primary' : ''}" ${attributes}>${icon ? svg(icon) : ''}${label}</button>`;
  }

  function onOff(attributes, isOn, name) {
    return `
      <input type="checkbox" class="switch" role="switch" ${attributes}${isOn ? ' checked' : ''}${lock()}
        aria-label="${esc(name)}">`;
  }

  function select(attributes, value, choices, name) {
    return `<select ${attributes}${lock()} aria-label="${name}">${options(choices, value)}</select>`;
  }

  // a box with its label over it, and a line under it
  function field(label, box, note = '') {
    return `
      <label class="bt-f">
        <span>${label}</span>
        ${box}
        ${note ? `<small>${note}</small>` : ''}
      </label>`;
  }

  // the same for more than one box
  function cell(label, boxes, { look = '', note = '' } = {}) {
    return `
      <div class="bt-f ${look}">
        <span>${label}</span>
        <div>${boxes}</div>
        ${note ? `<small>${note}</small>` : ''}
      </div>`;
  }

  const channelName = (id) => bot.channels?.find((channel) => channel.id === id)?.name;

  // none is the choice for no channel, first goes above the channels
  function channelPick({ attributes, value, channels, none = '', first = '', mark = '#' }) {
    const nothing = none || (value ? '' : 'Select a channel');
    const isKnown = !value || channels?.some((channel) => channel.id === value);
    const unknown = `<option value="${esc(value)}" selected>${channels ? 'Deleted channel' : 'Not connected'}</option>`;

    const choice = ({ id, name, why }) => {
      const state = id === value ? ' selected' : why && ' disabled';
      return `<option value="${esc(id)}"${state || ''}>${mark}${esc(name)}${why ? ' (bot not invited)' : ''}</option>`;
    };

    return `
      <select ${attributes}${lock()}>
        ${nothing ? `<option value="">${nothing}</option>` : ''}
        ${first}
        ${isKnown ? '' : unknown}
        ${(channels || []).map(choice).join('')}
      </select>`;
  }

  // the bot's picture in a preview
  function face() {
    return bot.icon
      ? `<img class="bt-av" src="${esc(bot.icon)}" alt="">`
      : `<span class="bt-av">${esc(bot.name[0] || '')}</span>`;
  }

  const B = {
    PLATFORMS,
    FEATURES,
    STATES,
    page: $('page-bots'),
    pages: {}, // the pages of one bot, each file adds its own
    isShown,
    address,
    mayManage,
    pathOf,
    all: () => all,
    takeAll,
    events: () => all.events,
    open: () => bot,
    take: (read) => {
      bot = read;
    },
    load,
    reload,
    change,
    failed,
    submit,
    picture,
    stateBadge,
    button,
    onOff,
    select,
    field,
    cell,
    lock,
    channelName,
    channelPick,
    face,
  };
  R.bots = B;
})();
