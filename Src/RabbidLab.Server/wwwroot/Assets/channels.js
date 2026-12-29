// where alerts can go: email, Discord, Teams and so on, and the Send to list that picks from them
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, send, toast, count, listed } = R;

  const KINDS = {
    email: 'Email',
    discord: 'Discord',
    teams: 'Teams',
    slack: 'Slack',
    ntfy: 'ntfy',
    webhook: 'Webhook',
    console: 'Console banner',
  };
  const MAIL_SENDERS = { gmail: 'Gmail', m365: 'Microsoft 365' };

  // a channel's level gets that severity and every worse one
  const LEVELS = ['critical', 'warning', 'info'];
  const LEVEL_WORDS = {
    '': 'Only the alerts it is selected for',
    critical: 'Every Critical alert',
    warning: 'Every Warning and Critical alert',
    info: 'Every alert',
  };

  const outline = (shapes, width = 2) => `
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="${width}"
      stroke-linecap="round" stroke-linejoin="round">${shapes}</svg>`;
  const LOGOS = {
    email: outline('<rect x="3" y="5" width="18" height="14" rx="2.5"/><path d="m4 7.5 8 5.5 8-5.5"/>'),
    discord: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M20.317 4.3698a19.7913 19.7913 0 00-4.8851-1.5152.0741.0741 0 00-.0785.0371c-.211.3753-.4447.8648-.6083 1.2495-1.8447-.2762-3.68-.2762-5.4868 0-.1636-.3933-.4058-.8742-.6177-1.2495a.077.077 0 00-.0785-.037 19.7363 19.7363 0 00-4.8852 1.515.0699.0699 0 00-.0321.0277C.5334 9.0458-.319 13.5799.0992 18.0578a.0824.0824 0 00.0312.0561c2.0528 1.5076 4.0413 2.4228 5.9929 3.0294a.0777.0777 0 00.0842-.0276c.4616-.6304.8731-1.2952 1.226-1.9942a.076.076 0 00-.0416-.1057c-.6528-.2476-1.2743-.5495-1.8722-.8923a.077.077 0 01-.0076-.1277c.1258-.0943.2517-.1923.3718-.2914a.0743.0743 0 01.0776-.0105c3.9278 1.7933 8.18 1.7933 12.0614 0a.0739.0739 0 01.0785.0095c.1202.099.246.1981.3728.2924a.077.077 0 01-.0066.1276 12.2986 12.2986 0 01-1.873.8914.0766.0766 0 00-.0407.1067c.3604.698.7719 1.3628 1.225 1.9932a.076.076 0 00.0842.0286c1.961-.6067 3.9495-1.5219 6.0023-3.0294a.077.077 0 00.0313-.0552c.5004-5.177-.8382-9.6739-3.5485-13.6604a.061.061 0 00-.0312-.0286zM8.02 15.3312c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9555-2.4189 2.157-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.9555 2.4189-2.1569 2.4189zm7.9748 0c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9554-2.4189 2.1569-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.946 2.4189-2.1568 2.4189z"/></svg>',
    teams: `
      <svg viewBox="0 0 24 24" fill="currentColor" fill-rule="evenodd">
        <circle cx="18" cy="6.8" r="2.3"/>
        <path d="M16.5 10.2h4a1.5 1.5 0 0 1 1.5 1.5v3.6a3.4 3.4 0 0 1-5.5 2.7z"/>
        <path d="M4.5 6h8A2.5 2.5 0 0 1 15 8.5v8a2.5 2.5 0 0 1-2.5 2.5h-8A2.5 2.5 0 0 1 2 16.5v-8A2.5 2.5 0 0 1 4.5 6zM5.3 9h6.4v1.8H9.4V16H7.6v-5.2H5.3z"/>
      </svg>`,
    slack: outline('<path d="M9.5 4v16M14.5 4v16M4 9.5h16M4 14.5h16"/>', 2.6),
    ntfy: outline(`
      <path d="M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2h-8l-4 3v-3a2 2 0 0 1-2-2z"/>
      <path d="m8 8.5 2.5 2-2.5 2M12.5 12.5h3.5"/>`),
    console: outline(`
      <path d="M7 18v-5a5 5 0 0 1 10 0v5M4 21h16M12 3v2M4.4 6.4l1.4 1.4M19.6 6.4l-1.4 1.4"/>`),
  };

  let channels = null;
  let problem = '';

  const find = (id) => channels?.find((channel) => channel.id === id);
  const names = (ids) => listed(ids.map((id) => find(id)?.name).filter(Boolean));
  const logo = (kind) => LOGOS[kind] || svg('link');
  const picture = (kind, look = '') => `<span class="${look}chan-ic ${esc(kind)}">${logo(kind)}</span>`;
  const path = (id) => `/api/channels/${encodeURIComponent(id)}`;

  function sendsThrough(channel) {
    if (channel.kind === 'email') {
      return MAIL_SENDERS[channel.mail?.provider] || 'Mail server';
    }
    return { ntfy: 'Topic', console: 'In the console' }[channel.kind] || 'Webhook';
  }

  const getsEvery = (channel, severity) => LEVELS.indexOf(channel.level) >= LEVELS.indexOf(severity);

  function usedBy(channel) {
    const uses = [
      channel.sensors && count(channel.sensors, 'sensor'),
      channel.links && count(channel.links, 'link'),
      channel.types && count(channel.types, 'alert type'),
      channel.alerts && count(channel.alerts, 'alert'),
    ];
    return listed(uses.filter(Boolean));
  }

  function deleteWarning(rows) {
    const used = rows.filter(usedBy);
    const isOne = rows.length === 1;
    if (!used.length) {
      return `${isOne ? 'This channel is' : 'These channels are'} not in use.`;
    }

    const who = isOne
      ? `Used by ${usedBy(rows[0])}.`
      : `${listed(used.map((channel) => channel.name))} ${used.length === 1 ? 'is' : 'are'} in use.`;
    const what = isOne ? 'this channel, and it is' : 'these channels, and they are';
    return `${who} Alerts stop going to ${what} removed from everything that sends to ${isOne ? 'it' : 'them'}.`;
  }

  async function load() {
    if (!has('sensors.alerts')) {
      return;
    }
    try {
      channels = (await R.get('/api/channels')).channels;
      problem = '';
    } catch (error) {
      problem = error.message;
    }
  }

  // every save answers with all of them
  function take(answer) {
    channels = answer.channels;
    document.dispatchEvent(new CustomEvent('rabbidlab:channels'));
  }

  async function saveLevel(channel, level) {
    try {
      take(await send(`${path(channel.id)}/level`, { level }));
    } catch (error) {
      toast(`Could not save ${channel.name}.`, error.message, { tone: 'warn' });
      return;
    }

    const gets = R.lowerFirst(LEVEL_WORDS[level]);
    const also = level ? ', as well as the alerts it is selected for' : '';
    toast(`${channel.name} saved.`, `It gets ${gets}${also}.`);
  }

  function chip(channel, look = '') {
    return `<span class="np-chip${look}">${picture(channel.kind)}${esc(channel.name)}</span>`;
  }

  function chips(ids) {
    const found = ids.map(find).filter(Boolean);
    return found.map((channel) => chip(channel)).join('') || '<span class="np-chip none">No notifications</span>';
  }

  let pickers = 0;

  // picked is changed in place. always() gives the ones that can't be unticked, and why
  function picker(host, { picked, changed, only = '', always }) {
    pickers += 1;
    const menuId = `np-menu-${pickers}`;
    const menu = () => host.querySelector('.np-menu');

    function optionHtml(channel, locked) {
      const isLocked = locked.ids.includes(channel.id);
      const isOn = isLocked || picked.includes(channel.id);
      const about = [sendsThrough(channel), !channel.ready && 'not configured', isLocked && locked.why].filter(Boolean).join(' · ');
      const look = `${isOn ? ' on' : ''}${isLocked ? ' fixed' : ''}`;

      return `
        <button type="button" class="np-opt${look}" data-np="${esc(channel.id)}" aria-pressed="${isOn}"${isLocked ? ' disabled' : ''}>
          ${picture(channel.kind)}
          <span class="np-t">${esc(channel.name)}<small>${esc(about)}</small></span>
          <i class="np-box">${svg('check')}</i>
        </button>`;
    }

    function draw() {
      const offered = (channels || []).filter((channel) => !only || channel.kind === only);
      const locked = always?.() || { ids: [] };
      const on = offered.filter((channel) => locked.ids.includes(channel.id) || picked.includes(channel.id));
      const chosen = on.map((channel) => chip(channel, locked.ids.includes(channel.id) ? ' fixed' : '')).join('');

      const kinds = Object.keys(KINDS).filter((kind) => offered.some((channel) => channel.kind === kind));
      const choices = kinds.map((kind) => `
        <p class="np-h">${KINDS[kind]}</p>
        ${offered.filter((channel) => channel.kind === kind).map((channel) => optionHtml(channel, locked)).join('')}`);
      const empty = `<p class="np-empty">No ${only ? `${KINDS[only].toLowerCase()} ` : ''}notification channels yet.</p>`;

      host.innerHTML = `
        <button type="button" class="np-btn" popovertarget="${menuId}" aria-haspopup="true">
          ${chosen || '<span class="np-none">None selected</span>'}
          ${svg('chevron-down', 'np-chev')}
        </button>
        <div class="np-menu" id="${menuId}" popover>
          <button type="button" class="np-add" data-np-add>${svg('plus')}Add a notification channel</button>
          ${choices.join('') || empty}
        </div>`;
      host.querySelector('.np-btn').style.setProperty('anchor-name', `--${menuId}`);
      menu().style.setProperty('position-anchor', `--${menuId}`);
    }

    function toggle(id) {
      const index = picked.indexOf(id);
      if (index < 0) {
        picked.push(id);
      } else {
        picked.splice(index, 1);
      }

      const isOpen = menu().matches(':popover-open');
      draw();
      if (isOpen) {
        menu().showPopover();
      }
      changed?.();
    }

    function addNew() {
      menu().hidePopover();
      R.channels.open('', (id) => {
        picked.push(id);
        draw();
        changed?.();
      });
    }

    host.onclick = ({ target }) => {
      const option = target.closest('[data-np]');
      if (option) {
        toggle(option.dataset.np);
      } else if (target.closest('[data-np-add]')) {
        addNew();
      }
    };
    draw();
  }

  R.channels = {
    KINDS,
    LEVELS,
    LEVEL_WORDS,
    list: () => channels,
    problem: () => problem,
    load,
    take,
    saveLevel,
    find,
    names,
    path,
    logo,
    picture,
    sendsThrough,
    getsEvery,
    usedBy,
    deleteWarning,
    chips,
    picker,
  };
})();
