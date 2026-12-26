// Bots (Bots.cs, BotDiscord.cs): Discord bots that run on this server. #bots is the list, #bots/new adds one, and #bots/<id>/<section> is a bot's own page with its features down the left.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, head, strip, qa, say, count, muted } = R;
  const LOGO = '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M20.317 4.3698a19.7913 19.7913 0 00-4.8851-1.5152.0741.0741 0 00-.0785.0371c-.211.3753-.4447.8648-.6083 1.2495-1.8447-.2762-3.68-.2762-5.4868 0-.1636-.3933-.4058-.8742-.6177-1.2495a.077.077 0 00-.0785-.037 19.7363 19.7363 0 00-4.8852 1.515.0699.0699 0 00-.0321.0277C.5334 9.0458-.319 13.5799.0992 18.0578a.0824.0824 0 00.0312.0561c2.0528 1.5076 4.0413 2.4228 5.9929 3.0294a.0777.0777 0 00.0842-.0276c.4616-.6304.8731-1.2952 1.226-1.9942a.076.076 0 00-.0416-.1057c-.6528-.2476-1.2743-.5495-1.8722-.8923a.077.077 0 01-.0076-.1277c.1258-.0943.2517-.1923.3718-.2914a.0743.0743 0 01.0776-.0105c3.9278 1.7933 8.18 1.7933 12.0614 0a.0739.0739 0 01.0785.0095c.1202.099.246.1981.3728.2924a.077.077 0 01-.0066.1276 12.2986 12.2986 0 01-1.873.8914.0766.0766 0 00-.0407.1067c.3604.698.7719 1.3628 1.225 1.9932a.076.076 0 00.0842.0286c1.961-.6067 3.9495-1.5219 6.0023-3.0294a.077.077 0 00.0313-.0552c.5004-5.177-.8382-9.6739-3.5485-13.6604a.061.061 0 00-.0312-.0286zM8.02 15.3312c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9555-2.4189 2.157-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.9555 2.4189-2.1569 2.4189zm7.9748 0c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9554-2.4189 2.1569-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.946 2.4189-2.1568 2.4189z"/></svg>';
  const FEATURE = {
    notify: ['alert', 'Notifications', 'Tells a channel when jobs, workflows and alerts change.'],
    rules: ['list', 'Rules', 'One post with the rules. New members can be made to agree before they see the other channels.'],
    honeypot: ['shield', 'Honeypot', 'A channel nobody should post in. Whoever does is banned or kicked.'],
    posts: ['message', 'Posts', 'Write posts as the bot and edit them later.'],
    commands: ['code', 'Commands', 'What people can type to the bot in Discord.'],
  };
  const PAGE = { ...FEATURE, members: ['users', 'Members', ''], channels: ['list', 'Channels', ''], activity: ['history', 'Activity log', ''], settings: ['gear', 'Settings', ''] };
  const NAV = [['Features', Object.keys(FEATURE)], ['Server', ['members', 'channels']], ['Bot', ['activity', 'settings']]];
  const STATE = { online: ['Online', 'green'], connecting: ['Connecting', 'amber'], failed: ['Sign-in failed', 'red'], off: ['Stopped', 'grey'] };

  let data = null; // /api/bots
  let bot = null; // /api/bots/<id>, the one that is open
  let members = null;
  let draft = null; // what is being typed: the rules, or a post
  let found = null; // a new bot's token, once it is checked
  const picked = new Set();
  const at = () => R.where();
  const onPage = () => at()[0] === 'bots';
  const open = () => (onPage() ? at()[2][0] || '' : '');
  const part = () => (at()[2][1] in PAGE ? at()[2][1] : bot?.features[0] || 'notify');
  const may = () => !!data?.canManage;
  const path = (rest = '') => `/api/bots/${encodeURIComponent(bot.id)}${rest}`;
  const badge = (b) => `<span class="ubadge ${STATE[b.state][1]}">${STATE[b.state][0]}</span>`;
  const pic = `<span class="pic bt-pic">${LOGO}</span>`;
  const who = (icon, name) => `<div class="who"><span class="pic">${svg(icon)}</span><b class="ell">${esc(name)}</b></div>`;
  const button = (attr, icon, label, main = false) => `<button type="button" class="small${main ? ' primary' : ''}" ${attr}>${icon ? svg(icon) : ''}${label}</button>`;
  const lock = () => (may() ? '' : ' disabled');
  const onoff = (attr, on, name) => `<input type="checkbox" class="switch" role="switch" ${attr}${on ? ' checked' : ''}${lock()} aria-label="${esc(name)}">`;
  const row = (name, about, right) => `<div class="ds-row"><div class="ds-l"><b>${name}</b><span>${about}</span></div><div class="ds-r">${right}</div></div>`;
  const channelName = (id) => bot.channels?.find((c) => c.id === id)?.name;
  const channelPick = (attr, value, none, from = bot.channels) => `<select ${attr}${lock()}>${none ? `<option value="">${none}</option>` : value ? '' : '<option value="">Select a channel</option>'}`
    + `${value && !from?.some((c) => c.id === value) ? `<option value="${esc(value)}" selected>${from ? 'Deleted channel' : 'Not connected'}</option>` : ''}${(from || []).map((c) => `<option value="${esc(c.id)}"${c.id === value ? ' selected' : ''}>#${esc(c.name)}</option>`).join('')}</select>`;
  // Everything a bot can post by itself, with a channel beside each: on New bot, and on the bot's own page.
  const EVENT_ICON = { Jobs: 'history', Workflows: 'org', Alerts: 'alert', Devices: 'devices' };
  const tellList = (tell, from) => [...new Set(data.events.map((e) => e.group))].map((g) => `<h4 class="bt-g">${g}</h4>${data.events.filter((e) => e.group === g).map((e) => `<div class="bt-nr${tell[e.id] ? ' on' : ''}"><span>${svg(EVENT_ICON[g])}<b>${esc(e.name)}</b></span>`
    + `<div class="ds-r">${channelPick(`data-bt-tell="${e.id}" aria-label="Channel for ${esc(e.name)}"`, tell[e.id], 'Not sent', from)}</div></div>`).join('')}`).join('');

  // --- The list ---
  const botsGrid = R.grid({
    el: $('bt-table'), key: 'bots', sort: { key: 'name', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-bt-tick-all aria-label="Select all"></label>', cell: (b) => tickBox(b.id, b.name) },
    cols: [
      { key: 'name', label: 'Name', w: 200, fixed: true, get: (b) => b.name, cell: (b) => `<div class="who">${pic}<b class="ell">${esc(b.name)}</b></div>` },
      { key: 'platform', label: 'Platform', w: 110, on: true, get: () => 'Discord' },
      { key: 'server', label: 'Connected to', w: 160, on: true, get: (b) => b.serverName },
      { key: 'state', label: 'Status', w: 130, on: true, get: (b) => STATE[b.state][0], cell: badge },
      { key: 'features', label: 'Features', w: 200, on: true, get: (b) => b.features.map((f) => FEATURE[f][1]).join(', '), cell: (b) => `<span class="ell">${esc(b.features.map((f) => FEATURE[f][1]).join(', ') || 'None')}</span>` },
      { key: 'last', label: 'Last activity', w: 220, on: true, nofilter: true, get: (b) => new Date(b.last?.at || b.added).getTime(), text: (b) => b.last?.text || '', cell: (b) => (b.last ? `<span class="ell muted">${esc(b.last.text)}</span>` : '') },
    ],
    row: (b) => ` data-bt-row="${esc(b.id)}" tabindex="0"`, rowClass: (b) => (picked.has(b.id) ? 'picked' : ''),
    empty: () => 'No bots yet. Select New bot to add one.', loading: () => !data, redraw: () => drawList(),
  });
  const tickBox = (id, name) => `<label class="tk"><input type="checkbox" data-bt-tick="${esc(id)}" aria-label="Select ${esc(name)}"${picked.has(id) ? ' checked' : ''}></label>`;
  const filter = R.filter.bar({ el: $('bt-fbar'), store: 'rabbidlab.bots', key: 'bots', grid: () => botsGrid, noun: 'bots', rows: () => data?.bots || [], redraw: () => drawList() });
  const drawTicks = (table, acts, grid) => {
    R.grid.ticks(table, 'btTick', picked);
    acts.disabled = !picked.size;
    acts.dataset.tip = picked.size ? '' : 'Select rows first';
    acts.querySelector('.cnt').hidden = !picked.size;
    acts.querySelector('.cnt').textContent = picked.size;
    grid.recount();
  };
  const drawList = () => {
    if (!data) return;
    const bad = data.bots.filter((b) => b.state === 'failed').length;
    $('rail-bots').textContent = data.bots.length || '';
    $('bt-state').textContent = !data.bots.length ? 'No bots yet.' : bad ? `${count(bad, 'bot needs', 'bots need')} attention.` : `${count(data.bots.length, 'bot', 'bots')} on this server.`;
    $('bt-n-all').textContent = data.bots.length;
    $('bt-n-on').textContent = data.bots.filter((b) => b.state === 'online').length;
    $('bt-n-bad').textContent = bad;
    if (!onPage() || open()) return;
    $('bt-new').hidden = !may();
    filter.draw();
    botsGrid.tools($('bt-tools'), $('bt-rows'));
    botsGrid.draw(data.bots.filter(filter.test()));
    drawTicks($('bt-table'), $('bt-act'), botsGrid);
  };
  const load = async () => {
    try {
      data = await get('/api/bots');
      say('bt-problem', '');
    } catch (e) {
      say('bt-problem', e.message);
      data ||= { bots: [], events: [], canManage: false };
    }
    drawList();
  };
  const reload = async () => {
    bot = await get(path());
    await load();
    drawBot();
  };
  // A change to the open bot: sent, read back and shown. Whatever was refused is put back as it was.
  const change = async (rest, body, title, text = '') => {
    try {
      await R.devices.confirmed(() => send(path(rest), body || {}));
      if (title) toast(title, text);
      return true;
    } catch (e) {
      if (!e.cancelled) toast('That did not work.', e.message, { tone: 'warn' });
      return false;
    } finally {
      await reload().catch(() => {});
    }
  };

  // --- One bot ---
  // The lists on a bot's page: what is in each, and its columns.
  const LISTS = {
    posts: { noun: 'posts', rows: () => bot.posts.map((p) => ({ ...p, name: p.title || p.text })), sort: { key: 'at', dir: -1 }, add: () => button('data-bt-post', 'plus', 'New post', true), empty: 'No posts yet. Select New post to write one.',
      cols: [['name', 'Post', 260, 'message'], ['channel', 'Channel', 150, null, (p) => `#${channelName(p.channel) || 'deleted'}`], ['by', 'Written by', 140], ['at', 'Last changed', 170]] },
    commands: { noun: 'commands', rows: () => bot.commands.map((c) => ({ ...c, id: c.name, name: `/${c.name}`, state: c.on ? 'On' : 'Off' })), sort: { key: 'name', dir: 1 }, empty: '',
      cols: [['name', 'Command', 140, 'code'], ['about', 'What it does', 280], ['who', 'Who can use it', 230], ['state', 'State', 90]] },
    members: { noun: 'members', rows: () => members || [], loading: () => !members, sort: { key: 'name', dir: 1 }, empty: 'No members.',
      cols: [['name', 'Member', 200, 'user'], ['username', 'Username', 160], ['roles', 'Roles', 200, null, (m) => m.roles.join(', ') || (bot.rules.agree ? 'Not agreed yet' : 'None')], ['joined', 'Joined', 170]] },
    channels: { noun: 'channels', rows: () => bot.channels || [], sort: null, add: () => button('data-bt-channel', 'plus', 'New channel', true), empty: 'The channels show when the bot is connected.',
      cols: [['name', 'Channel', 220, 'list'], ['category', 'Category', 150], ['use', 'Used for', 170, null, uses], ['see', 'Who can see it', 150]] },
    activity: { noun: 'entries', rows: () => bot.log.map((l, i) => ({ ...l, id: String(i), name: l.text })), sort: { key: 'at', dir: -1 }, empty: 'Nothing yet.',
      cols: [['name', 'What happened', 380, 'history'], ['by', 'By', 160], ['at', 'When', 180]] },
  };
  function uses(c) {
    return [c.id === bot.rules.channel ? 'Rules' : '', c.id === bot.trap.channel ? 'Honeypot' : '', Object.values(bot.tell).includes(c.id) ? 'Notifications' : ''].filter(Boolean).join(', ') || 'Nothing';
  }
  const TIMES = ['at', 'joined'];
  const grids = {};
  const gridOf = (key) => {
    const l = LISTS[key];
    return (grids[key] ||= R.grid({
      el: () => $('bt-l-table'), key: `bot-${key}`, sort: l.sort || { key: 'category', dir: 1 },
      lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-bt-tick-all aria-label="Select all"></label>', cell: (x) => tickBox(x.id, x.name) },
      cols: l.cols.map(([k, label, w, icon, words], i) => {
        const text = (x) => (words ? words(x) : TIMES.includes(k) ? (x[k] ? R.when(x[k]) : '') : x[k] || '');
        return { key: k, label, w, on: true, fixed: !i, nofilter: TIMES.includes(k), get: (x) => (TIMES.includes(k) ? new Date(x[k] || 0).getTime() : text(x)), text, cell: (x) => (icon ? who(icon, text(x)) : muted(text(x))) };
      }),
      row: (x) => ` data-bt-item="${esc(x.id)}" tabindex="0"`, rowClass: (x) => `${picked.has(x.id) ? 'picked' : ''}${panel.shows(`bot-${key}`, x.id) ? ' dw-on' : ''}`,
      empty: () => l.empty, loading: () => !!l.loading?.(), redraw: () => drawItems(key),
    }));
  };
  const drawItems = (key) => {
    if (!$('bt-l-table') || part() !== key) return;
    gridOf(key).tools($('bt-l-tools'), $('bt-l-rows'));
    gridOf(key).draw(LISTS[key].rows());
    drawTicks($('bt-l-table'), $('bt-l-act'), gridOf(key));
  };
  const listCard = (key) => `<div class="gcard"><div class="gbar"><button type="button" class="small" id="bt-l-act" aria-haspopup="menu" disabled>Actions<b class="cnt" hidden></b>${svg('chevron-down')}</button><div id="bt-l-tools"></div><span id="bt-l-rows"></span><span class="grow"></span>`
    + `${may() && LISTS[key].add ? LISTS[key].add() : ''}</div><div class="table adt drows" id="bt-l-table"></div></div>`;

  const parts = (text) => text.trim().split(/\n[ \t]*\n\s*/).filter(Boolean).map((r) => (/^\*[^*].*\*$/s.test(r) ? ['', r.slice(1, -1)] : [r.split('\n')[0].replace(/^\d{1,2}[.)]\s+/, ''), r.split('\n').slice(1).join('\n')]));
  // The post as Discord shows it.
  const preview = (title, inner, agree) => `<div class="bt-msg"><span class="bt-av">${esc(bot.name[0] || '')}</span><div><p class="bt-by"><b>${esc(bot.name)}</b><i>APP</i></p><div class="bt-embed">${title ? `<h4>${esc(title)}</h4>` : ''}${inner}</div>${agree ? '<span class="bt-agree">I agree</span>' : ''}</div></div>`;
  const lines = (t) => esc(t).replace(/\n/g, '<br>');
  const drawPreview = () => {
    const el = $('bt-preview');
    if (!el || !draft) return;
    let n = 0;
    el.innerHTML = draft.kind === 'rules'
      ? preview('Server rules', parts(draft.text).map(([name, text]) => (name ? `<p><b>${++n}. ${esc(name)}</b>${text ? `<br>${lines(text)}` : ''}</p>` : `<p><em>${lines(text)}</em></p>`)).join('') || '<p>Nothing written yet.</p>', draft.agree)
      : preview(draft.title, `<p>${lines(draft.text) || 'Nothing written yet.'}</p>`);
  };
  const editor = (title, form) => `<div class="bt-edit jb-edit"><section class="jb-part"><div class="jb-ph"><h3>${title}</h3></div>${form}</section><aside class="jb-card"><p class="jb-ch">Preview in Discord</p><div id="bt-preview"></div></aside></div>`;
  const field = (label, inner, note = '') => `<label class="bt-f"><span>${label}</span>${inner}${note ? `<small>${note}</small>` : ''}</label>`;
  const rulesForm = () => {
    draft = draft?.kind === 'rules' ? draft : { kind: 'rules', channel: bot.rules.channel || bot.channels?.find((c) => c.name === 'rules')?.id || '', text: bot.rules.text, agree: bot.rules.agree };
    return editor('The post', field('Channel', channelPick('data-bt-d="channel"', draft.channel)) + field('Rules', `<textarea rows="14" maxlength="6000" data-bt-d="text"${lock()}>${esc(draft.text)}</textarea>`, 'The first line of a rule is its name. An empty line starts the next one.')
      + `<label class="bt-tick"><input type="checkbox" data-bt-d="agree"${draft.agree ? ' checked' : ''}${lock()}><span><b>New members must agree</b><small>They see only this channel until they select I agree. Everybody who is in the server now keeps every channel.</small></span></label>`
      + (may() ? `<div class="bt-foot">${button('data-bt-save-rules', '', bot.rules.posted ? 'Save' : 'Post the rules', true)}</div>` : ''));
  };
  const postForm = () => editor(draft.id ? 'Edit post' : 'New post', (draft.id ? '' : field('Channel', channelPick('data-bt-d="channel"', draft.channel))) + field('Title (optional)', `<input maxlength="256" data-bt-d="title" value="${esc(draft.title)}" autocomplete="off">`)
    + field('Text', `<textarea rows="10" maxlength="4000" data-bt-d="text">${esc(draft.text)}</textarea>`) + `<div class="bt-foot">${button('data-bt-cancel', '', 'Cancel')}${button('data-bt-send', '', draft.id ? 'Save' : 'Post', true)}</div>`);

  const BODY = {
    notify: () => `<section class="ds-sec">${tellList(bot.tell, bot.channels)}</section>`
      + '<p class="bt-say">Alerts follow the same rules and quiet hours as everywhere else in Rabbid Lab.</p>',
    rules: rulesForm,
    honeypot: () => `<section class="ds-sec">${row('Channel', 'Choose one nobody has a reason to post in. The bot posts a warning there.', channelPick('data-bt-trap="channel"', bot.trap.channel))}`
      + `${row('Whoever posts there', 'Staff who can ban, manage messages or manage the server are left alone.', `<select data-bt-trap="act"${lock()}><option value="ban">Is banned</option><option value="kick"${bot.trap.act === 'kick' ? ' selected' : ''}>Is kicked</option></select>`)}`
      + `${row('Delete their messages', 'Across the whole server.', `<select data-bt-trap="hours"${lock()}>${[[1, 'Last hour'], [24, 'Last 24 hours'], [168, 'Last 7 days']].map(([v, t]) => `<option value="${v}"${bot.trap.hours === v ? ' selected' : ''}>${t}</option>`).join('')}</select>`)}`
      + `${row('Caught', 'Accounts removed by the honeypot.', `<b class="num">${bot.trap.caught}</b>`)}</section>${may() ? `<div class="bt-foot">${button('data-bt-save-trap', '', 'Save', true)}</div>` : ''}`,
    settings: () => `<section class="ds-sec">${row('Bot token', bot.problem ? esc(bot.problem) : 'Saved encrypted on this server. It is never shown again.', may() ? button('data-bt-token', '', 'Replace…') : '')}${row('Connected to', 'The server this bot works in.', `<b>${esc(bot.serverName)}</b>`)}`
      + `${row('Added by', esc(R.when(bot.added)), `<b>${esc(bot.by)}</b>`)}`
      + `${may() ? row('Remove this bot', 'Rabbid Lab forgets the bot and its token. Its posts stay.', button('data-bt-remove', '', 'Remove…')) : ''}</section>`,
  };
  const drawBot = () => {
    if (!onPage() || !bot || open() !== bot.id) return;
    const key = part();
    $('bt-title').innerHTML = `<button type="button" class="jb-back" data-bt-back>${svg('back')}Bots</button><div class="bt-h1">${pic}<h1>${esc(bot.name)}</h1>${badge(bot)}<span>Discord · ${esc(bot.serverName)}</span></div>`;
    $('bt-restart').hidden = !may() || bot.state === 'off';
    $('bt-power').hidden = !may();
    $('bt-power').innerHTML = `${svg(bot.state === 'off' ? 'play' : 'power')}${bot.state === 'off' ? 'Start' : 'Stop'}`;
    $('bt-nav').innerHTML = NAV.map(([g, keys]) => `<p class="rail-label">${g}</p>${keys.map((k) => `<a href="#bots/${esc(bot.id)}/${k}"${k === key ? ' aria-current="page"' : ''}>${svg(PAGE[k][0])}<span>${PAGE[k][1]}</span>${FEATURE[k] && !bot.features.includes(k) ? '<small>Off</small>' : ''}</a>`).join('')}`).join('');
    const [, name, about] = PAGE[key];
    const on = !FEATURE[key] || bot.features.includes(key);
    if (draft && (draft.kind !== (key === 'rules' ? 'rules' : key === 'posts' ? 'post' : '') || draft.bot !== bot.id)) draft = null;
    $('bt-body').innerHTML = `<div class="bt-sh"><div><h2>${name}</h2>${about ? `<p>${about}</p>` : ''}</div>${FEATURE[key] ? onoff(`data-bt-feature="${key}"`, on, name) : ''}</div>`
      + (bot.problem && key !== 'settings' ? `<p class="hint problem">${esc(bot.problem)}</p>` : '')
      + (!on ? `<p class="bt-off">${name} ${/s$/.test(name) ? 'are' : 'is'} turned off for this bot.</p>` : key === 'posts' && draft ? postForm() : BODY[key] ? BODY[key]() : listCard(key));
    if (draft) draft.bot = bot.id;
    drawPreview();
    if (on && LISTS[key]) drawItems(key);
    if (key === 'members' && !members) loadMembers();
  };
  const loadMembers = async () => {
    const id = bot.id;
    try {
      const got = await get(path('/members'));
      if (bot?.id === id) members = got.members;
    } catch (e) {
      members = [];
      toast('The members could not be read.', e.message, { tone: 'warn' });
    }
    drawItems('members');
  };

  // --- A row of a bot's list, in the side panel ---
  const openItem = (key, x) => {
    const facts = LISTS[key].cols.slice(1).filter(([k]) => k !== 'about').map(([k, label, , , words]) => [label, esc(words ? words(x) : TIMES.includes(k) ? (x[k] ? R.when(x[k]) : '') : x[k] || 'None')]);
    const bar = !may() ? '' : key === 'members' && !x.why ? qa('data-bt-act="kick"', 'user-minus', 'Kick') + qa('data-bt-act="timeout"', 'clock', x.timedOut ? 'Lift timeout' : 'Time out') + qa('data-bt-act="ban"', 'lock', 'Ban')
      : key === 'posts' ? `<button type="button" class="primary dw-edit" data-bt-edit>${svg('edit')}<span>Edit</span></button>${qa('data-bt-del', 'trash', 'Delete')}` : key === 'commands' ? qa('data-bt-cmd', 'power', x.on ? 'Turn off' : 'Turn on') : '';
    panel.body.innerHTML = head(PAGE[key][0], x.name, key === 'commands' ? x.about : key === 'members' && x.isBot ? 'Bot' : PAGE[key][1]) + (bar ? `<div class="dw-bar">${bar}</div>` : '') + strip(facts)
      + (key === 'posts' ? R.section('Text', `<p class="bt-text">${lines(x.text)}</p>`) : '') + (x.timedOut ? `<p class="dw-how">Timed out until ${esc(R.when(x.timedOut))}.</p>` : '') + (x.why ? `<p class="hint">${esc(x.why)}</p>` : '');
    panel.open(`bot-${key}`, x.id);
    drawItems(key);
  };
  const itemOpen = () => { const key = part(); return panel.is(`bot-${key}`) ? LISTS[key].rows().find((x) => panel.shows(`bot-${key}`, x.id)) : null; };
  let acting = null;
  const askAct = (what, m) => {
    acting = { what, m };
    $('bt-act-title').textContent = `${{ kick: 'Kick', ban: 'Ban', timeout: 'Time out' }[what]} ${m.name}?`;
    $('bt-act-lead').textContent = { kick: 'They leave the server and can join again with an invite.', ban: 'They leave the server and cannot join again until the ban is lifted.', timeout: 'They cannot post or talk until the time is over.' }[what];
    $('bt-act-time').hidden = what !== 'timeout';
    $('bt-act-clean').hidden = what !== 'ban';
    $('bt-act-reason').value = '';
    say('bt-act-problem', '');
    $('bt-act-go').textContent = { kick: 'Kick', ban: 'Ban', timeout: 'Time out' }[what];
    $('bt-act-dialog').showModal();
  };
  const act = async (m, body) => {
    await send(path(`/members/${encodeURIComponent(m.id)}`), body);
    members = null;
    panel.close();
    await reload();
    toast(bot.log[0]?.text || 'Done.');
  };
  $('bt-act-cancel').addEventListener('click', () => $('bt-act-dialog').close());
  $('bt-act-go').addEventListener('click', async () => {
    try {
      await act(acting.m, { what: acting.what, reason: $('bt-act-reason').value, minutes: Number($('bt-act-minutes').value), hours: Number($('bt-act-hours').value) });
      $('bt-act-dialog').close();
    } catch (e) { say('bt-act-problem', e.message); }
  });
  panel.el.addEventListener('click', (e) => {
    const x = itemOpen();
    if (!x) return;
    const what = e.target.closest('[data-bt-act]')?.dataset.btAct;
    if (what === 'timeout' && x.timedOut) act(x, { what, minutes: 0, hours: 0 }).catch((err) => R.oops(err));
    else if (what) askAct(what, x);
    else if (e.target.closest('[data-bt-edit]')) { draft = { kind: 'post', bot: bot.id, id: x.id, channel: x.channel, title: x.title, text: x.text }; panel.close(); drawBot(); }
    else if (e.target.closest('[data-bt-del]')) deletePosts([x]);
    else if (e.target.closest('[data-bt-cmd]')) { panel.close(); change('/commands', { command: x.id, on: !x.on }, `${x.name} turned ${x.on ? 'off' : 'on'}.`); }
  });
  const each = async (list, work, done) => {
    try {
      for (const x of list) await work(x);
      toast(done);
    } catch (e) { toast('That did not work.', e.message, { tone: 'warn' }); }
    picked.clear();
    panel.close();
    await reload().catch(() => {});
  };
  const deletePosts = (list) => sure(list.length === 1 ? 'Delete this post?' : `Delete ${list.length} posts?`, `${list.length === 1 ? 'It is' : 'They are'} deleted in Discord too.`, 'Delete',
    () => each(list, (p) => send(path(`/posts/${encodeURIComponent(p.id)}/delete`), {}), list.length === 1 ? 'Post deleted.' : 'Posts deleted.'));

  // --- New bot: the token, the bot it belongs to, and its server ---
  const intoServer = () => found?.is.servers.find((s) => s.id === found.server);
  const drawNew = () => {
    const f = found?.is;
    $('bt-make').innerHTML = `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-bt-back>${svg('back')}Bots</button><h1>New bot</h1></div><div class="jb-ebtns"><button type="button" data-bt-back>Cancel</button><button type="button" class="primary" data-bt-add${f?.servers.length ? '' : ' disabled'}>Add bot</button></div></header>`
      + `<section class="jb-part"><div class="jb-ph"><h3>Connection</h3></div>${f
        ? `<div class="bt-found">${pic}<div><b>${esc(f.name)}</b><small>Discord${f.servers.length === 1 ? ` · ${esc(f.servers[0].name)}` : ''}</small></div>${f.servers.length ? '<span class="ubadge green">Connected</span>' : ''}<span class="grow"></span>${button('data-bt-again', '', 'Change')}</div>`
          + (f.servers.length > 1 ? field('Server', `<select id="bt-server">${f.servers.map((s) => `<option value="${esc(s.id)}"${s.id === found.server ? ' selected' : ''}>${esc(s.name)}</option>`).join('')}</select>`) : f.servers.length ? ''
            : `<p class="bt-say">${esc(f.name)} is not in a server yet. <a href="${esc(f.invite)}" target="_blank" rel="noopener">Add it to a server</a>, then select Check again.</p><div>${button('data-bt-recheck', 'refresh', 'Check again')}</div>`)
        : field('Bot token', '<input type="password" id="bt-token" placeholder="Paste it here" autocomplete="off" spellcheck="false">', 'In Discord\'s Developer Portal, open the application, then Bot, then Reset Token. A bot can only run in one place, so stop it anywhere else first.')}`
      + '<p class="hint problem" id="bt-new-problem" role="alert" hidden></p></section>'
      + (intoServer() ? `<section class="jb-part" id="bt-new-tell"><div class="jb-ph"><h3>Notifications</h3></div><div>${tellList(found.tell, intoServer().channels)}</div></section>` : '');
  };
  const check = async (token) => {
    say('bt-new-problem', '');
    R.busy($('bt-make').querySelector('.jb-part'), 'Connecting', 'Asking Discord about this token…');
    try {
      const is = await send('/api/bots/check', { token });
      found = { token, is, server: is.servers[0]?.id, tell: {} };
      drawNew();
    } catch (e) {
      say('bt-new-problem', e.message);
    } finally {
      const box = $('bt-make').querySelector('.jb-part');
      if (box) R.busy(box, '');
    }
  };
  $('bt-make').addEventListener('input', (e) => { const v = e.target.value.trim(); if (e.target.id === 'bt-token' && v.length > 50) check(v); });
  $('bt-make').addEventListener('change', (e) => {
    if (e.target.id === 'bt-server') { found.server = e.target.value; found.tell = {}; drawNew(); return; }
    const key = e.target.dataset.btTell;
    if (!key) return;
    if (e.target.value) found.tell[key] = e.target.value; else delete found.tell[key];
    e.target.closest('.bt-nr').classList.toggle('on', !!e.target.value);
  });
  $('bt-make').addEventListener('click', async (e) => {
    if (e.target.closest('[data-bt-again]')) { found = null; drawNew(); }
    if (e.target.closest('[data-bt-recheck]')) check(found.token);
    if (!e.target.closest('[data-bt-add]')) return;
    try {
      const made = await R.devices.confirmed(() => send('/api/bots', { token: found.token, server: found.server, tell: found.tell }));
      found = null;
      await load();
      location.hash = `#bots/${made.id}`;
      toast(`${made.name} was added.`, `It works in ${made.serverName}.`);
    } catch (err) { if (!err.cancelled) say('bt-new-problem', err.message); }
  });

  // --- Clicks ---
  const page = $('page-bots');
  const tableClick = (e, table, acts, grid) => {
    const ticked = R.grid.tick(e, table, 'btTick', picked);
    if (ticked) drawTicks(table, acts, grid);
    return ticked !== null;
  };
  $('bt-table').addEventListener('click', (e) => {
    if (tableClick(e, $('bt-table'), $('bt-act'), botsGrid)) return;
    const r = e.target.closest('[data-bt-row]');
    if (r) location.hash = `#bots/${r.dataset.btRow}`;
  });
  $('bt-new').addEventListener('click', () => { location.hash = '#bots/new'; });
  $('bt-act').addEventListener('click', () => {
    const list = data.bots.filter((b) => picked.has(b.id));
    R.actions.open($('bt-act'), {
      items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(may() ? ['-', { act: 'restart', label: 'Restart' }, { act: 'on', label: 'Start' }, { act: 'off', label: 'Stop' }] : [])],
      pick: async (what) => {
        if (what === 'export') { botsGrid.csv(botsGrid.sorted(list), 'bots'); return; }
        picked.clear();
        if (what === 'clear') { drawList(); return; }
        try {
          for (const b of list) await send(`/api/bots/${encodeURIComponent(b.id)}/${what === 'restart' ? 'restart' : 'power'}`, { on: what === 'on' });
          toast({ restart: 'Restarted.', on: 'Started.', off: 'Stopped.' }[what], list.map((b) => b.name).join(', '));
        } catch (err) { R.oops(err); }
        load();
      },
    });
  });
  page.addEventListener('click', (e) => {
    const hit = (s) => e.target.closest(`[data-bt-${s}]`);
    if (hit('back')) { location.hash = '#bots'; return; }
    if (!bot) return;
    if (e.target.closest('#bt-l-table')) {
      const key = part();
      if (tableClick(e, $('bt-l-table'), $('bt-l-act'), gridOf(key))) return;
      const x = LISTS[key].rows().find((y) => y.id === e.target.closest('[data-bt-item]')?.dataset.btItem);
      if (x && panel.shows(`bot-${key}`, x.id)) panel.close();
      else if (x) openItem(key, x);
      return;
    }
    if (e.target.closest('#bt-l-act')) {
      const key = part();
      const list = LISTS[key].rows().filter((x) => picked.has(x.id));
      R.actions.open($('bt-l-act'), {
        items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(!may() ? [] : key === 'posts' ? ['-', { act: 'delete', label: 'Delete…', hint: String(list.length), danger: true }] : key === 'commands' ? ['-', { act: 'on', label: 'Turn on' }, { act: 'off', label: 'Turn off' }] : [])],
        pick: (what) => {
          if (what === 'export') gridOf(key).csv(gridOf(key).sorted(list), `bot-${key}`);
          else if (what === 'clear') { picked.clear(); drawItems(key); } else if (what === 'delete') deletePosts(list);
          else each(list, (c) => send(path('/commands'), { command: c.id, on: what === 'on' }), `Commands turned ${what}.`);
        },
      });
      return;
    }
    if (hit('save-rules')) saveRules();
    if (hit('save-trap')) {
      const v = (k) => page.querySelector(`[data-bt-trap="${k}"]`).value;
      change('/trap', { channel: v('channel'), act: v('act'), hours: Number(v('hours')) }, 'Honeypot saved.');
    }
    if (hit('post')) { draft = { kind: 'post', bot: bot.id, id: '', channel: '', title: '', text: '' }; drawBot(); }
    if (hit('cancel')) { draft = null; drawBot(); }
    if (hit('send')) sendPost();
    if (hit('channel')) { $('bt-ch-name').value = ''; say('bt-ch-problem', ''); $('bt-ch-dialog').showModal(); }
    if (hit('token')) { $('bt-tok-new').value = ''; say('bt-tok-problem', ''); $('bt-tok-dialog').showModal(); }
    if (hit('remove')) {
      sure(`Remove ${bot.name}?`, `Rabbid Lab forgets the bot and its token. Its posts stay in ${bot.serverName}.${bot.rules.agree ? ' New members can no longer agree to the rules, so turn off New members must agree first.' : ''}`, 'Remove', async () => {
        try {
          await R.devices.confirmed(() => send(path('/delete'), {}));
          toast(`${bot.name} was removed.`);
          bot = null;
          await load();
          location.hash = '#bots';
        } catch (err) { if (!err.cancelled) R.oops(err); }
      });
    }
  });
  $('bt-power').addEventListener('click', () => change('/power', { on: bot.state === 'off' }, `${bot.name} ${bot.state === 'off' ? 'started' : 'stopped'}.`));
  $('bt-restart').addEventListener('click', () => change('/restart', {}, `${bot.name} restarted.`));
  const saveRules = async () => {
    const { channel, text, agree } = draft;
    const go = async () => {
      R.busy($('bt-body'), 'Saving the rules', agree && !bot.rules.agree ? 'Giving everybody who is in the server the Member role first…' : '');
      try {
        await send(path('/rules'), { channel, text, agree });
        draft = null;
        toast('Rules saved.', `They are in #${channelName(channel)}.`);
        await reload();
      } catch (e) { toast('The rules were not saved.', e.message, { tone: 'warn' }); } finally { R.busy($('bt-body'), ''); }
    };
    if (agree && !bot.rules.agree) sure('New members must agree?', 'Everybody who is in the server now gets a Member role. After that, @everyone sees only the rules channel, and I agree gives the role.', 'Turn on', go);
    else go();
  };
  const sendPost = async () => {
    try {
      await send(path('/posts'), { post: draft.id, channel: draft.channel, title: draft.title, text: draft.text });
      toast(draft.id ? 'Post saved.' : 'Posted.', `In #${channelName(draft.channel)}.`);
      draft = null;
      await reload();
    } catch (e) { toast('That did not work.', e.message, { tone: 'warn' }); }
  };
  page.addEventListener('input', (e) => {
    const k = e.target.dataset.btD;
    if (!k || !draft) return;
    draft[k] = e.target.type === 'checkbox' ? e.target.checked : e.target.value;
    drawPreview();
  });
  page.addEventListener('change', (e) => {
    const d = e.target.dataset;
    if (d.btFeature) change('/feature', { feature: d.btFeature, on: e.target.checked }, `${FEATURE[d.btFeature][1]} turned ${e.target.checked ? 'on' : 'off'}.`);
    if (d.btTell && e.target.closest('#bt-body')) change('/tell', { event: d.btTell, channel: e.target.value }, 'Saved.', e.target.value ? `It is posted in ${e.target.selectedOptions[0].textContent}.` : 'It is not sent.');
  });
  $('bt-ch-cancel').addEventListener('click', () => $('bt-ch-dialog').close());
  $('bt-ch-go').addEventListener('click', async () => {
    try {
      await send(path('/channels'), { name: $('bt-ch-name').value });
      $('bt-ch-dialog').close();
      toast('Channel made.');
      await reload();
    } catch (e) { say('bt-ch-problem', e.message); }
  });
  $('bt-tok-cancel').addEventListener('click', () => $('bt-tok-dialog').close());
  $('bt-tok-go').addEventListener('click', async () => {
    try {
      await R.devices.confirmed(() => send(path('/token'), { token: $('bt-tok-new').value }));
      $('bt-tok-dialog').close();
      toast('Token replaced.');
      await reload();
    } catch (e) { if (!e.cancelled) say('bt-tok-problem', e.message); }
  });

  // --- Which of the three pages shows ---
  document.addEventListener('rabbidlab:show', async (e) => {
    if (e.detail[0] !== 'bots') return;
    const id = open();
    $('bt-list-view').hidden = !!id;
    $('bt-make').hidden = id !== 'new';
    $('bt-one').hidden = !id || id === 'new';
    picked.clear();
    if (id === 'new') { found = null; drawNew(); $('bt-token').focus(); return; }
    if (!id) { if (data) drawList(); load(); return; }
    if (bot?.id === id) { drawBot(); return; }
    bot = members = draft = null;
    $('bt-title').innerHTML = $('bt-nav').innerHTML = '';
    R.skeleton($('bt-body'), 'rows', 6);
    try {
      if (!data) await load();
      const got = await get(`/api/bots/${encodeURIComponent(id)}`);
      if (open() !== id) return;
      bot = got;
      drawBot();
    } catch (err) {
      R.oops(err);
      location.hash = '#bots';
    }
  });
  R.live({ page: () => onPage() && !open(), every: 15000, read: () => get('/api/bots'), now: () => data, draw: (got) => { data = got; drawList(); }, areas: () => [$('bt-table')] });
  // While something is being written, nothing is drawn over it.
  R.live({ page: () => onPage() && !!bot && open() === bot.id, every: 10000, read: () => get(path()), now: () => bot, draw: (got) => { bot = got; drawBot(); }, hold: () => !!draft || part() === 'honeypot', areas: () => [$('bt-body')] });
  document.addEventListener('rabbidlab:me', () => { if (has('bots.view') && !data) load(); });
})();
