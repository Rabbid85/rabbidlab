// Bots (Bots.cs): Discord, Slack and Teams bots that run on this server. #bots is the list, #bots/new asks which bot to add, #bots/new/<platform> sets it up, and #bots/<id>/<section> is a bot's own page with its features down the left.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, head, strip, qa, say, muted } = R;
  const PLATFORM = {
    discord: ['Discord', 'Notifications, rules, welcome messages, a honeypot, posts, commands and members.', 'Server', 'The server this bot works in.'],
    slack: ['Slack', 'Notifications and posts.', 'Workspace', 'The workspace this bot works in.'],
    teams: ['Teams', 'Notifications only. It posts in the channels you add.', 'Team', 'The channels this bot posts in.'],
  };
  const FEATURE = {
    notify: ['alert', 'Notifications', 'Tells a channel when jobs, workflows and alerts change.'],
    rules: ['list', 'Rules', 'One post with the rules. New members can be made to agree before they see the other channels.'],
    welcome: ['user-plus', 'Welcome', 'Posts in a channel who joins the server, and who leaves if you want that too.'],
    honeypot: ['shield', 'Honeypot', 'A channel nobody should post in. Whoever does is banned or kicked, so spam bots remove themselves.'],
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
  let roles = null; // the server's roles, read with the members
  let unsaved = {}; // the honeypot's title, text and name, while they are not saved
  let made = null; // the bot that is being added
  const picked = new Set();
  const at = () => R.where();
  const onPage = () => at()[0] === 'bots';
  const open = () => (onPage() ? at()[2][0] || '' : '');
  // The pages a bot has: its platform's features, and members only in Discord.
  const fits = (k) => k in PAGE && (!FEATURE[k] || bot.can.includes(k)) && (k !== 'members' || bot.platform === 'discord');
  const part = () => (fits(at()[2][1]) ? at()[2][1] : bot?.features[0] || 'notify');
  const may = () => !!data?.canManage;
  const path = (rest = '') => `/api/bots/${encodeURIComponent(bot.id)}${rest}`;
  const badge = (b) => `<span class="ubadge ${STATE[b.state][1]}">${STATE[b.state][0]}</span>`;
  const pic = (p) => `<span class="pic bt-pic bt-${p}">${R.marks[p]}</span>`;
  const who = (icon, name) => `<div class="who"><span class="pic">${svg(icon)}</span><b class="ell">${esc(name)}</b></div>`;
  const button = (attr, icon, label, main = false) => `<button type="button" class="small${main ? ' primary' : ''}" ${attr}>${icon ? svg(icon) : ''}${label}</button>`;
  const linkButton = (href, label, main = false, attr = '') => `<a class="button small${main ? ' primary' : ''}" href="${esc(href)}" target="_blank" rel="noopener" ${attr}>${label}</a>`;
  const lock = () => (may() ? '' : ' disabled');
  const onoff = (attr, on, name) => `<input type="checkbox" class="switch" role="switch" ${attr}${on ? ' checked' : ''}${lock()} aria-label="${esc(name)}">`;
  const row = (name, about, right) => `<div class="ds-row"><div class="ds-l"><b>${name}</b><span>${about}</span></div><div class="ds-r">${right}</div></div>`;
  const channelName = (id) => bot.channels?.find((c) => c.id === id)?.name;
  const mark = () => ((bot && open() === bot.id ? bot.platform : at()[2][1]) === 'teams' ? '' : '#');
  const channelPick = (attr, value, none, from = bot.channels, extra = '') => `<select ${attr}${lock()}>${none ? `<option value="">${none}</option>` : value ? '' : '<option value="">Select a channel</option>'}${extra}`
    + `${value && !from?.some((c) => c.id === value) ? `<option value="${esc(value)}" selected>${from ? 'Deleted channel' : 'Not connected'}</option>` : ''}${(from || []).map((c) => `<option value="${esc(c.id)}"${c.id === value ? ' selected' : c.why ? ' disabled' : ''}>${mark()}${esc(c.name)}${c.why ? ' (bot not invited)' : ''}</option>`).join('')}</select>`;
  // Everything a bot can post by itself, with a channel beside each: on New bot, and on the bot's own page.
  const EVENT_ICON = { Jobs: 'history', Workflows: 'org', Alerts: 'alert', Devices: 'devices' };
  const tellList = (tell, from) => [...new Set(data.events.map((e) => e.group))].map((g) => `<h4 class="bt-g">${g}</h4>${data.events.filter((e) => e.group === g).map((e) => `<div class="bt-nr${tell[e.id] ? ' on' : ''}"><span>${svg(EVENT_ICON[g])}<b>${esc(e.name)}</b></span>`
    + `<div class="ds-r">${channelPick(`data-bt-tell="${e.id}" aria-label="Channel for ${esc(e.name)}"`, tell[e.id], 'Not sent', from)}</div></div>`).join('')}`).join('');

  // --- The list ---
  const botsGrid = R.grid({
    el: $('bt-table'), key: 'bots', sort: { key: 'name', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-bt-tick-all aria-label="Select all"></label>', cell: (b) => tickBox(b.id, b.name) },
    cols: [
      { key: 'name', label: 'Name', w: 200, fixed: true, get: (b) => b.name, cell: (b) => `<div class="who">${pic(b.platform)}<b class="ell">${esc(b.name)}</b></div>` },
      { key: 'platform', label: 'Platform', w: 110, on: true, get: (b) => b.platformName },
      { key: 'server', label: 'Connected to', w: 160, on: true, get: (b) => b.serverName },
      { key: 'state', label: 'Status', w: 130, on: true, get: (b) => STATE[b.state][0], cell: badge },
      { key: 'features', label: 'Features', w: 200, on: true, get: (b) => b.features.map((f) => FEATURE[f][1]).join(', '), cell: (b) => `<span class="ell">${esc(b.features.map((f) => FEATURE[f][1]).join(', ') || 'None')}</span>` },
      { key: 'last', label: 'Last activity', w: 220, on: true, nofilter: true, get: (b) => new Date(b.last?.at || b.added).getTime(), text: (b) => b.last?.text || '', cell: (b) => (b.last ? `<span class="ell muted">${esc(b.last.text)}</span>` : '') },
    ],
    row: (b) => ` data-bt-row="${esc(b.id)}" tabindex="0"`, rowClass: (b) => (picked.has(b.id) ? 'picked' : ''),
    empty: () => 'No bots yet. Select Add bot to add one.', loading: () => !data, redraw: () => drawList(),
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
    $('bt-n-all').textContent = data.bots.length;
    $('bt-n-on').textContent = data.bots.filter((b) => b.state === 'online').length;
    R.num($('bt-n-bad'), bad, true);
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
    posts: { noun: 'posts', rows: () => bot.posts.map((p) => ({ ...p, name: p.title || (bot.platform === 'discord' ? R.chattext.plain(p.text) : p.text) })), sort: { key: 'at', dir: -1 }, add: () => button('data-bt-post', 'plus', 'New post', true), empty: 'No posts yet. Select New post to write one.',
      cols: [['name', 'Post', 260, 'message'], ['channel', 'Channel', 150, null, (p) => (channelName(p.channel) ? `#${channelName(p.channel)}` : 'Deleted channel')], ['by', 'Written by', 140], ['at', 'Last changed', 170]] },
    commands: { noun: 'commands', rows: () => bot.commands.map((c) => ({ ...c, id: c.name, name: `/${c.name}`, state: c.on ? 'On' : 'Off' })), sort: { key: 'name', dir: 1 }, empty: '',
      cols: [['name', 'Command', 140, 'code'], ['about', 'What it does', 280], ['who', 'Who can use it', 230], ['state', 'State', 90]] },
    members: { noun: 'members', rows: () => members || [], loading: () => !members, sort: { key: 'name', dir: 1 }, empty: 'No members.',
      cols: [['name', 'Member', 200, 'user'], ['username', 'Username', 160], ['roles', 'Roles', 200, null, (m) => m.roles.join(', ') || (bot.rules.agree ? 'Not agreed yet' : 'None')], ['joined', 'Joined', 170]] },
    channels: { noun: 'channels', rows: () => bot.channels || [], sort: null, add: () => (bot.platform === 'slack' ? '' : button('data-bt-channel', 'plus', bot.platform === 'teams' ? 'Add a channel' : 'New channel', true)), empty: 'The channels show when the bot is connected.',
      cols: [['name', 'Channel', 220, 'list'], ['category', 'Category', 150], ['use', 'Used for', 170, null, uses], ['see', 'Who can see it', 150]] },
    activity: { noun: 'entries', rows: () => bot.log.map((l, i) => ({ ...l, id: String(i), name: l.text })), sort: { key: 'at', dir: -1 }, empty: 'Nothing yet.',
      cols: [['name', 'What happened', 380, 'history'], ['by', 'By', 160], ['at', 'When', 180]] },
  };
  function uses(c) {
    return [c.id === bot.rules.channel ? 'Rules' : '', R.bots.pages.welcome.uses(c.id) ? 'Welcome' : '', c.id === bot.trap.channel ? 'Honeypot' : '', Object.values(bot.tell).includes(c.id) ? 'Notifications' : ''].filter(Boolean).join(', ') || 'Nothing';
  }
  const TIMES = ['at', 'joined'];
  const grids = {};
  // Slack channels have no category, and Teams says nothing about who can see one.
  const colsOf = (key) => LISTS[key].cols.filter(([k]) => key !== 'channels' || bot.platform === 'discord' || (k !== 'category' && (k !== 'see' || bot.platform === 'slack')));
  const gridOf = (key) => {
    const l = LISTS[key];
    return (grids[`${key}-${bot.platform}`] ||= R.grid({
      el: () => $('bt-l-table'), key: `bot-${key}`, sort: l.sort || { key: bot.platform === 'discord' ? 'category' : 'name', dir: 1 },
      lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-bt-tick-all aria-label="Select all"></label>', cell: (x) => tickBox(x.id, x.name) },
      cols: colsOf(key).map(([k, label, w, icon, words], i) => {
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

  // The rules in a text, as BotRules.cs reads them.
  const bare = (name) => name.replace(/(\*\*|__|~~)(.+?)\1/g, '$2').replace(/^(?:#{1,3}|-#|>|[-*])\s+/, '').replace(/^\d{1,2}[.)]\s+/, '');
  const parts = (text) => text.trim().split(/\n[ \t]*\n\s*/).filter(Boolean).map((r) => (/^\*[^*\s].*\*$/s.test(r) ? ['', r] : [bare(r.split('\n')[0]), r.split('\n').slice(1).join('\n')]));
  const face = () => (bot.icon ? `<img class="bt-av" src="${esc(bot.icon)}" alt="">` : `<span class="bt-av">${esc(bot.name[0] || '')}</span>`);
  // The post as Discord shows it.
  const preview = (title, inner, under = '') => `<div class="bt-msg">${face()}<div><p class="bt-by"><b>${esc(bot.name)}</b><i>APP</i></p><div class="bt-embed">${title ? `<h4>${esc(title)}</h4>` : ''}${inner}</div>${under}</div></div>`;
  const lines = (t) => esc(t).replace(/\n/g, '<br>');
  const shows = (text) => (bot.platform === 'discord' ? `<div class="cht-text">${R.chattext.html(text)}</div>` : `<p>${lines(text)}</p>`); // Slack has marks of its own
  const drawPreview = () => {
    const el = $('bt-preview');
    if (!el || !draft) return;
    let n = 0;
    const low = el.scrollTop > 0 && el.scrollTop + el.clientHeight >= el.scrollHeight - 2;
    const y = el.scrollTop;
    const none = '<p>Nothing written yet.</p>';
    el.innerHTML = draft.kind === 'rules'
      ? preview('Server rules', parts(draft.text).map(([name, text], i) => `<div class="bt-rule" data-bt-rule="${i}">${name ? `<b>${++n}. ${esc(name)}</b>` : ''}${text ? shows(text) : ''}</div>`).join('') || none, draft.agree ? '<span class="bt-agree">I agree</span>' : '')
      : preview(draft.title, draft.text.trim() ? shows(draft.text.trim()) : none);
    el.scrollTop = low ? el.scrollHeight : y;
  };
  // The first line of each rule is its name, so it is bold in the box as well. An empty line starts the next rule.
  const BLOCK = ':scope > :is(div, ul, ol, blockquote, h1, h2, h3, h6)';
  const linesOf = (el) => [...el.children].flatMap((c) => (/^(DIV|BLOCKQUOTE)$/.test(c.nodeName) && c.querySelector(BLOCK) ? linesOf(c) : [c])); // the browser puts a new list inside the line it was
  const eachRule = (box, fn) => { let first = true; let n = -1; for (const c of linesOf(box)) { const empty = !c.textContent.trim(); if (first && !empty) n += 1; fn(c, first && !empty, n); first = empty; } };
  const nameRules = () => {
    const box = $('bt-body').querySelector('.bt-rules .cht-box');
    if (!box) return;
    const names = new Set();
    const closing = (el) => el.childNodes.length === 1 && el.firstChild.nodeName === 'I'; // a closing line has no name
    eachRule(box, (el, name) => { if (name && el.nodeName === 'DIV' && !closing(el)) names.add(el); });
    box.querySelectorAll('.cht-name').forEach((el) => { if (!names.has(el)) el.classList.remove('cht-name'); });
    names.forEach((el) => el.classList.add('cht-name'));
  };
  // The rule being written stays in sight at the right.
  const followRule = () => {
    const box = $('bt-body').querySelector('.bt-rules .cht-box');
    const spot = getSelection().anchorNode;
    if (!box?.contains(spot)) return;
    let at = -1;
    eachRule(box, (el, name, n) => { if (el.contains(spot)) at = n; });
    const el = $('bt-preview').querySelector(`[data-bt-rule="${at}"]`);
    if (!el) return;
    const [a, b] = [el.getBoundingClientRect(), $('bt-preview').getBoundingClientRect()];
    if (a.bottom > b.bottom - 12) $('bt-preview').scrollTop += a.bottom - b.bottom + 24; else if (a.top < b.top + 12) $('bt-preview').scrollTop -= b.top - a.top + 24;
  };
  // Writing at the left, the post at the right, half each.
  const editor = (title, form) => `<div class="bt-half jb-edit"><section><h3>${title}</h3>${form}</section><section><h3>Preview in ${bot.platformName}</h3><div class="bt-pre" id="bt-preview" tabindex="0"></div></section></div>`;
  const textBox = (label, text, note, cls = '') => (bot.platform === 'discord'
    ? `<div class="bt-f bt-grow ${cls}" data-bt-d="text"><span>${label}</span>${R.chattext.box(text, label, !may(), '')}${note ? `<small>${note}</small>` : ''}</div>`
    : `<label class="bt-f bt-grow"><span>${label}</span><textarea maxlength="4000" data-bt-d="text">${esc(text)}</textarea></label>`);
  const field = (label, inner, note = '') => `<label class="bt-f"><span>${label}</span>${inner}${note ? `<small>${note}</small>` : ''}</label>`;
  const rulesForm = () => {
    draft = draft?.kind === 'rules' ? draft : { kind: 'rules', channel: bot.rules.channel || bot.channels?.find((c) => c.name === 'rules')?.id || '', text: bot.rules.text, agree: bot.rules.agree };
    return editor('The post', field('Channel', channelPick('data-bt-d="channel"', draft.channel)) + textBox('Rules', draft.text, 'The first line of a rule is its name. An empty line starts the next one.', 'bt-rules')
      + `<label class="bt-tick"><input type="checkbox" data-bt-d="agree"${draft.agree ? ' checked' : ''}${lock()}><span><b>New members must agree</b><small>They see only this channel until they select I agree. Everybody who is in the server now keeps every channel.</small></span></label>`
      + (may() ? `<div class="bt-foot">${button('data-bt-save-rules', '', bot.rules.posted ? 'Save' : 'Post the rules', true)}</div>` : ''));
  };
  const postForm = () => editor(draft.id ? 'Edit post' : 'New post', (draft.id ? '' : field('Channel', channelPick('data-bt-d="channel"', draft.channel))) + field('Title (optional)', `<input maxlength="256" data-bt-d="title" value="${esc(draft.title)}" autocomplete="off">`)
    + textBox('Text', draft.text) + `<div class="bt-foot">${button('data-bt-cancel', '', 'Cancel')}${button('data-bt-send', '', draft.id ? 'Save' : 'Post', true)}</div>`);

  // --- The honeypot's page ---
  const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
  const WHEN = [['day', 'Every day'], ...[1, 2, 3, 4, 5, 6, 0].map((d) => [`week:${d}`, `Every ${DAYS[d]}`]), ['month:1', 'Monthly, 1st'], ['month:15', 'Monthly, 15th']];
  const whenOf = (t) => (t.often === 'week' ? `week:${t.on}` : t.often === 'month' ? `month:${t.date}` : 'day');
  const nextOf = (k) => new Date(bot.trap[k].next).toLocaleString([], { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
  const select = (attr, value, items, name) => `<select ${attr}${lock()} aria-label="${name}">${items.map(([v, t]) => `<option value="${v}"${String(v) === String(value) ? ' selected' : ''}>${t}</option>`).join('')}</select>`;
  const cell = (label, inner, cls = '') => `<div class="bt-f ${cls}"><span>${label}</span><div>${inner}</div></div>`;
  const saved = (k) => (k === 'name' ? channelName(bot.trap.channel) || '' : bot.trap[k]);
  const shown = (k) => unsaved[k] ?? saved(k);
  const canSave = (k) => (k === 'words' ? ('title' in unsaved || 'text' in unsaved) && shown('title').trim() && shown('text').trim() : 'name' in unsaved && shown('name'));
  const saveButton = (k) => (may() ? `<button type="button" class="small primary" data-bt-save-trap="${k}"${canSave(k) ? '' : ' disabled'}>Save</button>` : '');
  const trapPart = (name, why, inner) => `<section><div><h4>${name}</h4><p>${why}</p></div><div class="bt-cells">${inner}</div></section>`;
  // Who writes it, and then either when the bot does or the boxes for your own.
  const turnPart = (k, name, why, who, label, mine) => {
    const t = bot.trap[k];
    return trapPart(name, why, cell(who, select(`data-bt-who="${k}"`, t.own ? 'you' : 'bot', [['bot', 'The bot'], ['you', 'You']], label))
      + (t.own ? mine() : `<div class="bt-f bt-two"><span>${k === 'words' ? 'New message' : 'New name'}</span><div>${select(`data-bt-when="${k}"`, whenOf(t), WHEN, 'How often')}${select(`data-bt-at="${k}"`, t.at, R.halves, 'Time')}`
        + `${may() ? button(`data-bt-change-trap="${k}"`, 'refresh', 'Change now') : ''}</div><small>Next one: ${nextOf(k)}</small></div>`));
  };
  const spared = () => `<div class="bt-wide bt-spared">${may() ? R.findadd.box('data-bt-spare', 'Add a member or a role') : ''}${bot.trap.spared.map((s) => `<span class="np-chip addr">${svg(s.role ? 'users' : 'user')}${esc(s.name)}`
    + `${may() ? `<button type="button" class="np-x" data-bt-unspare="${esc(s.id)}" aria-label="Remove ${esc(s.name)}">${svg('x')}</button>` : ''}</span>`).join('')}</div>`;

  const BODY = {
    notify: () => `<section class="ds-sec">${tellList(bot.tell, bot.channels)}</section>`
      + '<p class="bt-say">Alerts follow the same rules and quiet hours as everywhere else in Rabbid Lab.</p>',
    rules: rulesForm,
    welcome: () => R.bots.pages.welcome.body(),
    honeypot: () => {
      const t = bot.trap;
      return `<div class="bt-trap jb-edit">${trapPart('Trap channel', 'Spam bots post in every channel they can see. Nobody else posts in this one, so whoever does is removed.', cell('Channel', channelPick('data-bt-trap="channel" aria-label="Channel"', t.channel, '', bot.channels, '<option value="new">New channel</option>'))
          + cell('Whoever posts there', select('data-bt-trap="act"', t.act, [['ban', 'Is banned'], ['kick', 'Is kicked']], 'Whoever posts there')) + cell('Delete their messages', select('data-bt-trap="hours"', t.hours, [[1, 'Last hour'], [24, 'Last 24 hours'], [168, 'Last 7 days']], 'Delete their messages')))}`
        + trapPart(`Never ${t.act === 'ban' ? 'banned' : 'kicked'}`, `Staff who can ban, manage messages or manage the server are always left alone.${may() ? ' Add anyone else here.' : ''}`, spared())
        + (!t.channel ? '' : turnPart('words', 'Message', 'It is in the channel and tells real people not to post there.', 'Written by', 'Who writes the message', () => cell('Title', `<input maxlength="200" data-bt-typed="title" value="${esc(shown('title'))}" autocomplete="off" aria-label="Title"${lock()}>`, 'bt-two')
          + cell('Text', `<div class="bt-words" data-bt-typed="text">${R.chattext.box(shown('text'), 'Text', !may(), saveButton('words'))}</div>`, 'bt-wide'))
          + turnPart('name', 'Channel name', 'A new name now and then makes the channel harder for spam bots to skip.', 'Chosen by', 'Who chooses the channel name', () => cell('Name', `<label class="bt-hash"><i>#</i><input maxlength="100" data-bt-typed="name" value="${esc(shown('name'))}" autocomplete="off" spellcheck="false" aria-label="Channel name"${lock()}></label>${saveButton('name')}`, 'bt-two')))
        + '</div>';
    },
    settings: () => `<section class="ds-sec">${bot.platform === 'teams' ? '' : row('Bot token', bot.problem ? esc(bot.problem) : 'Saved encrypted on this server. It is never shown again.', may() ? button('data-bt-token', '', 'Replace…') : '')}${row(bot.platform === 'teams' ? 'Posts in' : 'Connected to', PLATFORM[bot.platform][3], `<b>${esc(bot.serverName)}</b>`)}`
      + `${row('Added by', esc(R.when(bot.added)), `<b>${esc(bot.by)}</b>`)}`
      + `${may() ? row('Remove this bot', 'Its posts stay. What signs it in is deleted from this server.', button('data-bt-remove', '', 'Remove…')) : ''}</section>`,
  };
  const drawBot = () => {
    if (!onPage() || !bot || open() !== bot.id) return;
    const key = part();
    $('bt-title').innerHTML = `${R.backLink('Bots', 'data-bt-back')}<div class="bt-h1">${pic(bot.platform)}<h1>${esc(bot.name)}</h1>${badge(bot)}<span>${bot.platformName} · ${esc(bot.serverName)}</span></div>`;
    $('bt-restart').hidden = !may() || bot.state === 'off';
    $('bt-power').hidden = !may();
    $('bt-power').innerHTML = `${svg(bot.state === 'off' ? 'play' : 'power')}${bot.state === 'off' ? 'Start' : 'Stop'}`;
    $('bt-nav').innerHTML = NAV.map(([g, keys]) => `<p class="rail-label">${g === 'Server' ? PLATFORM[bot.platform][2] : g}</p>${keys.filter(fits).map((k) => `<a href="#bots/${esc(bot.id)}/${k}"${k === key ? ' aria-current="page"' : ''}>${svg(PAGE[k][0])}<span>${PAGE[k][1]}</span>${FEATURE[k] && !bot.features.includes(k) ? '<small>Off</small>' : ''}</a>`).join('')}`).join('');
    const [, name, about] = PAGE[key];
    const on = !FEATURE[key] || bot.features.includes(key);
    if (draft && (draft.kind !== (key === 'rules' ? 'rules' : key === 'posts' ? 'post' : '') || draft.bot !== bot.id)) draft = null;
    $('bt-body').innerHTML = `<div class="bt-sh"><div><h2>${name}</h2>${about ? `<p>${about}</p>` : ''}</div>${FEATURE[key] ? onoff(`data-bt-feature="${key}"`, on, name) : ''}</div>`
      + (bot.problem && key !== 'settings' ? `<p class="hint problem">${esc(bot.problem)}</p>` : '')
      + (!on ? `<p class="bt-off">${name} ${/s$/.test(name) ? 'are' : 'is'} turned off for this bot.</p>` : key === 'posts' && draft ? postForm() : BODY[key] ? BODY[key]() : listCard(key));
    if (draft) draft.bot = bot.id;
    nameRules();
    drawPreview();
    if (on && LISTS[key]) drawItems(key);
    if ((key === 'members' || (key === 'honeypot' && on && may() && bot.state === 'online')) && !members) loadMembers();
  };
  const loadMembers = async () => {
    const id = bot.id;
    try {
      const got = await get(path('/members'));
      if (bot?.id === id) ({ members, roles } = got);
    } catch (e) {
      members = [];
      toast('The members could not be read.', e.message, { tone: 'warn' });
    }
    drawItems('members');
  };

  // --- A row of a bot's list, in the side panel ---
  const openItem = (key, x) => {
    const facts = colsOf(key).slice(1).filter(([k]) => k !== 'about').map(([k, label, , , words]) => [label, esc(words ? words(x) : TIMES.includes(k) ? (x[k] ? R.when(x[k]) : '') : x[k] || 'None')]);
    const bar = !may() ? '' : key === 'members' && !x.why ? qa('data-bt-act="kick"', 'user-minus', 'Kick') + qa('data-bt-act="timeout"', 'clock', x.timedOut ? 'Lift timeout' : 'Time out') + qa('data-bt-act="ban"', 'lock', 'Ban')
      : key === 'posts' ? `<button type="button" class="primary dw-edit" data-bt-edit>${svg('edit')}<span>Edit</span></button>${qa('data-bt-del', 'trash', 'Delete')}` : key === 'channels' && bot.platform === 'teams' ? qa('data-bt-hook', 'link', 'Replace the address') + qa('data-bt-unhook', 'trash', 'Remove') : key === 'commands' ? qa('data-bt-cmd', 'power', x.on ? 'Turn off' : 'Turn on') : '';
    panel.body.innerHTML = head(PAGE[key][0], x.name, key === 'commands' ? x.about : key === 'members' && x.isBot ? 'Bot' : PAGE[key][1]) + (bar ? `<div class="dw-bar">${bar}</div>` : '') + strip(facts)
      + (key === 'posts' ? R.section('Text', `<div class="bt-text">${shows(x.text)}</div>`) : '') + (x.timedOut ? `<p class="dw-how">Timed out until ${esc(R.when(x.timedOut))}.</p>` : '') + (x.why ? `<p class="hint">${esc(x.why)}</p>` : '');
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
    else if (e.target.closest('[data-bt-hook]')) askChannel(x.name);
    else if (e.target.closest('[data-bt-unhook]')) sure(`Remove ${x.name}?`, 'The bot no longer posts there. Notifications sent there are turned off.', 'Remove', () => { panel.close(); change('/hooks/delete', { name: x.id }, `${x.name} was removed.`); });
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

  // --- Add bot: which bot, then its setup ---
  const startNew = (platform) => {
    made = platform in PLATFORM ? { platform, token: '', name: 'Teams', hooks: [{ name: '', url: '' }], is: null, server: '', tell: {} } : null;
    drawNew();
    $('bt-make').querySelector('.jb-part input')?.focus();
  };
  const intoServer = () => made?.is?.servers.find((s) => s.id === made.server);
  const hooksIn = () => made.hooks.filter((h) => h.name.trim() && h.url.trim());
  const CONNECT = {
    discord: () => `<div>${row('Create the application', 'In the Developer Portal, select New Application. Give it the name the bot should have in Discord.', linkButton('https://discord.com/developers/applications?new_application=true', 'Open Developer Portal'))}`
      + `${row('Copy its token', 'Open Bot in the menu of the application, then select Reset Token and Copy. Nothing else has to be set there.', '')}</div>`
      + field('Bot token', '<input type="password" id="bt-token" placeholder="Paste it here" autocomplete="off" spellcheck="false">',
        'If you already have a bot, paste its token. A bot can only run in one place, so stop it anywhere else first.'),
    slack: () => field('Bot token', '<input type="password" id="bt-token" placeholder="xoxb-…" autocomplete="off" spellcheck="false">',
      'In the Slack app, under OAuth &amp; Permissions, add the bot scopes chat:write, channels:read and groups:read, install the app, then copy the Bot User OAuth Token. Invite the bot to each channel it posts in.'),
    teams: () => field('Name', `<input data-bt-name maxlength="80" value="${esc(made.name)}" autocomplete="off">`)
      + `<div class="bt-hooks"><p><span>Channel</span><span>Webhook address</span></p>${made.hooks.map((h, i) => `<div data-bt-row-hook="${i}"><input data-bt-h="name" maxlength="80" value="${esc(h.name)}" placeholder="General" aria-label="Channel" autocomplete="off"><input data-bt-h="url" maxlength="500" value="${esc(h.url)}" placeholder="https://" aria-label="Webhook address" autocomplete="off" spellcheck="false">`
        + `${made.hooks.length > 1 ? `<button type="button" class="bt-x" data-bt-hook-del aria-label="Remove">${svg('x')}</button>` : '<i></i>'}</div>`).join('')}</div>`
      + `<p class="bt-say">In Teams, open the channel's menu, select Workflows, and add one that posts when it receives a webhook request. It gives you the address.</p><div class="bt-acts">${button('data-bt-hook-more', 'plus', 'Add a channel')}${button(`data-bt-test${hooksIn().length ? '' : ' disabled'}`, 'message', 'Send a test post')}</div>`,
  };
  const connected = (f) => `<div class="bt-found">${pic(made.platform)}<div><b>${esc(f.name)}</b><small>${PLATFORM[made.platform][0]}${f.servers.length === 1 ? ` · ${esc(f.servers[0].name)}` : ''}</small></div>${f.servers.length ? '<span class="ubadge green">Connected</span>' : ''}<span class="grow"></span>${button('data-bt-again', '', 'Change')}</div>`
    + (f.servers.length > 1 ? field('Server', `<select id="bt-server">${f.servers.map((s) => `<option value="${esc(s.id)}"${s.id === made.server ? ' selected' : ''}>${esc(s.name)}</option>`).join('')}</select>`) : '')
    + (made.platform !== 'discord' ? '' : `<div>${row(f.servers.length ? 'Use a different server' : 'Add it to your server', `${f.servers.length ? 'A bot works in one server here. ' : ''}Discord opens in a new tab. Select the server, then Authorize. You need the Manage Server permission there.`, linkButton(f.invite, 'Add to a server', !f.servers.length, 'data-bt-invite'))}</div>`)
    + (made.waiting ? `<p class="bt-say bt-wait">Waiting for ${esc(f.name)} to join. This page continues by itself.</p>` : '');
  const drawNew = () => {
    const head = (back, title, add = '') => `<header class="jb-ehead"><div class="jb-etitle">${R.backLink(back[1], `data-bt-back="${back[0]}"`)}${title}</div><div class="jb-ebtns"><button type="button" data-bt-back>Cancel</button>${add}</div></header>`;
    if (!made) {
      $('bt-make').innerHTML = `${head(['#bots', 'Bots'], '<h1>Add bot</h1>')}<section class="jb-part"><div class="jb-ph"><h3>Which bot</h3></div><div class="bt-which">${Object.entries(PLATFORM).map(([k, [name, about]]) => `<a href="#bots/new/${k}">${pic(k)}<span><b>${name}</b><small>${about}</small></span>${svg('chevron-down')}</a>`).join('')}</div></section>`;
      return;
    }
    const channels = made.platform === 'teams' ? hooksIn().map((h) => ({ id: h.name.trim(), name: h.name.trim() })) : intoServer()?.channels;
    const ready = made.platform === 'teams' ? channels.length && made.name.trim() : !!intoServer();
    $('bt-make').innerHTML = head(['#bots/new', 'Add bot'], `<div class="bt-h1">${pic(made.platform)}<h1>Set up a ${PLATFORM[made.platform][0]} bot</h1></div>`, `<button type="button" data-bt-add="more"${ready ? '' : ' disabled'}>Add and set up another</button><button type="button" class="primary" data-bt-add${ready ? '' : ' disabled'}>Add bot</button>`)
      + `<section class="jb-part"><div class="jb-ph"><h3>Connection</h3></div>${made.is ? connected(made.is) : CONNECT[made.platform]()}<p class="hint problem" id="bt-new-problem" role="alert" hidden></p></section>`
      + (ready ? `<section class="jb-part" id="bt-new-tell"><div class="jb-ph"><h3>Notifications</h3></div><div>${tellList(made.tell, channels)}</div></section>` : '');
  };
  // Looks for a server the bot was not in before, until it joins one or the page is left.
  const look = async (mine) => {
    clearTimeout(mine.timer);
    const still = () => made === mine && mine.waiting && open() === 'new';
    if (!still()) return;
    if (!document.hidden) {
      try {
        const is = await send('/api/bots/check', { platform: mine.platform, token: mine.token });
        if (!still()) return;
        const joined = is.servers.find((s) => !mine.is.servers.some((x) => x.id === s.id));
        say('bt-new-problem', '');
        if (joined) {
          Object.assign(mine, { is, server: joined.id, tell: {}, waiting: false });
          drawNew();
          return;
        }
      } catch (e) {
        if (still()) say('bt-new-problem', e.message);
      }
    }
    clearTimeout(mine.timer);
    mine.timer = setTimeout(() => look(mine), 4000);
  };
  const wait = () => {
    if (!made.waiting) { made.waiting = true; drawNew(); }
    clearTimeout(made.timer);
    made.timer = setTimeout(look, 4000, made);
  };
  document.addEventListener('visibilitychange', () => { if (!document.hidden && made?.waiting) look(made); });
  const check = async (token) => {
    const mine = made;
    say('bt-new-problem', '');
    const box = $('bt-make').querySelector('.jb-part');
    R.busy(box, 'Connecting', `Asking ${PLATFORM[mine.platform][0]} about this token…`);
    try {
      const is = await send('/api/bots/check', { platform: mine.platform, token });
      Object.assign(mine, { token, is, server: is.servers[0]?.id, tell: {} });
      if (made !== mine) return;
      drawNew();
      if (!is.servers.length) wait();
    } catch (e) {
      if (made === mine) say('bt-new-problem', e.message);
    } finally {
      R.busy(box, '');
    }
  };
  // Typing in a Teams box redraws only when Add bot or the list of channels changes, and the cursor stays where it was.
  const typed = (t) => {
    const before = JSON.stringify([hooksIn().map((h) => h.name.trim()), !!made.name.trim()]);
    if (t.dataset.btName !== undefined) made.name = t.value; else made.hooks[t.closest('[data-bt-row-hook]').dataset.btRowHook][t.dataset.btH] = t.value;
    const names = hooksIn().map((h) => h.name.trim());
    if (before === JSON.stringify([names, !!made.name.trim()])) return;
    Object.keys(made.tell).forEach((k) => { if (!names.includes(made.tell[k])) delete made.tell[k]; });
    const same = t.dataset.btName !== undefined ? '[data-bt-name]' : `[data-bt-row-hook="${t.closest('[data-bt-row-hook]').dataset.btRowHook}"] [data-bt-h="${t.dataset.btH}"]`;
    const caret = t.selectionStart;
    drawNew();
    const box = $('bt-make').querySelector(same);
    box.focus();
    box.setSelectionRange(caret, caret);
  };
  $('bt-make').addEventListener('input', (e) => {
    const v = e.target.value.trim();
    if (e.target.id === 'bt-token') { if (v.length > 40) check(v); } else if (e.target.matches('[data-bt-name], [data-bt-h]')) typed(e.target);
  });
  $('bt-make').addEventListener('change', (e) => {
    if (e.target.id === 'bt-server') { made.server = e.target.value; made.tell = {}; drawNew(); return; }
    const key = e.target.dataset.btTell;
    if (!key) return;
    if (e.target.value) made.tell[key] = e.target.value; else delete made.tell[key];
    e.target.closest('.bt-nr').classList.toggle('on', !!e.target.value);
  });
  $('bt-make').addEventListener('click', async (e) => {
    const hit = (s) => e.target.closest(`[data-bt-${s}]`);
    if (hit('again')) startNew(made.platform);
    else if (hit('invite')) setTimeout(() => made && wait());
    else if (hit('hook-more')) { made.hooks.push({ name: '', url: '' }); drawNew(); $('bt-make').querySelector(`[data-bt-row-hook="${made.hooks.length - 1}"] input`).focus(); }
    else if (hit('hook-del')) { made.hooks.splice(hit('hook-del').closest('[data-bt-row-hook]').dataset.btRowHook, 1); drawNew(); }
    else if (hit('test')) {
      say('bt-new-problem', '');
      try {
        const { sent } = await send('/api/bots/test', { platform: 'teams', hooks: made.hooks });
        toast('Test post sent.', `Look in ${sent}.`);
      } catch (err) { say('bt-new-problem', err.message); }
    } else if (hit('add')) {
      const more = hit('add').dataset.btAdd === 'more';
      try {
        const { platform, token, server, hooks, tell } = made;
        const is = await R.devices.confirmed(() => send('/api/bots', platform === 'teams' ? { platform, name: made.name, hooks, tell } : { platform, token, server, tell }));
        made = null;
        await load();
        if (more) startNew(platform); else location.hash = `#bots/${is.id}`;
        toast(`${is.name} was added.`, platform === 'teams' ? `It posts in ${is.serverName}.` : `It works in ${is.serverName}.`);
      } catch (err) { if (!err.cancelled) say('bt-new-problem', err.message); }
    }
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
      items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(may() ? ['-', { act: 'on', label: 'Start' }, { act: 'off', label: 'Stop' }, { act: 'restart', label: 'Restart' }] : [])],
      pick: async (what) => {
        if (what === 'export') { botsGrid.csv(botsGrid.sorted(list), 'bots'); return; }
        picked.clear();
        if (what === 'clear') { drawList(); return; }
        try {
          for (const b of list.filter((x) => what !== 'restart' || x.state !== 'off')) await send(`/api/bots/${encodeURIComponent(b.id)}/${what === 'restart' ? 'restart' : 'power'}`, { on: what === 'on' });
          toast({ restart: 'Restarted.', on: 'Started.', off: 'Stopped.' }[what], list.map((b) => b.name).join(', '));
        } catch (err) { R.oops(err); }
        load();
      },
    });
  });
  page.addEventListener('click', (e) => {
    const hit = (s) => e.target.closest(`[data-bt-${s}]`);
    if (hit('back')) { location.hash = e.target.closest('[data-bt-back]').dataset.btBack || '#bots'; return; }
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
    if (hit('save-trap')) saveTrap(hit('save-trap').dataset.btSaveTrap);
    if (hit('change-trap')) changeTrap(hit('change-trap').dataset.btChangeTrap);
    if (hit('unspare')) setSpared(bot.trap.spared.filter((s) => s.id !== hit('unspare').dataset.btUnspare));
    if (hit('post')) { draft = { kind: 'post', bot: bot.id, id: '', channel: '', title: '', text: '' }; drawBot(); }
    if (hit('cancel')) { draft = null; drawBot(); }
    if (hit('send')) sendPost();
    if (hit('channel')) askChannel();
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
  // Start, Stop and Restart stay on the bot until it is online again, or says why it is not.
  const power = async (rest, body, doing, done) => {
    const mine = bot;
    const box = $('bt-one');
    R.busy(box, `${doing} ${mine.name}`, '');
    try {
      await send(path(rest), body);
      for (let i = 0; i < 20; i++) {
        const got = await get(`/api/bots/${encodeURIComponent(mine.id)}`);
        if (bot?.id !== mine.id) return;
        bot = got;
        if (bot.state !== 'connecting') break;
        await new Promise((r) => setTimeout(r, 750));
      }
      if (bot.state === 'failed') toast(`${bot.name} could not sign in.`, bot.problem, { tone: 'warn' });
      else if (bot.state === 'connecting') toast(`${bot.name} is still connecting.`, 'It keeps trying by itself.', { tone: 'warn' });
      else toast(`${bot.name} ${done}.`, bot.state === 'online' ? 'It is online.' : '');
    } catch (e) { toast('That did not work.', e.message, { tone: 'warn' }); } finally {
      R.busy(box, '');
      await load();
      drawBot();
    }
  };
  $('bt-power').addEventListener('click', () => (bot.state === 'off' ? power('/power', { on: true }, 'Starting', 'started') : power('/power', { on: false }, 'Stopping', 'stopped')));
  $('bt-restart').addEventListener('click', () => power('/restart', {}, 'Restarting', 'restarted'));
  // --- The honeypot: a drop-down is saved when it changes, and what is typed waits for Save ---
  const THING = { words: 'message', name: 'name' };
  const sayNow = (k, done) => toast(done, k === 'words' ? `It now says “${bot.trap.title}”.` : `The channel is now #${channelName(bot.trap.channel)}.`);
  const sayNext = (k) => toast('Saved.', `The next ${THING[k]} comes ${nextOf(k)}.`);
  // What takes Discord a moment: the page waits, reads the bot again, then says what changed.
  const trapWork = async (rest, body, doing, done) => {
    R.busy($('bt-body'), doing, '');
    try {
      await send(path(rest), body);
      await reload();
      done();
    } catch (e) {
      toast('That did not work.', e.message, { tone: 'warn' });
      await reload().catch(() => {});
    } finally { R.busy($('bt-body'), ''); }
  };
  const turnOf = (k) => { const { own, often, on, date, at: time } = bot.trap[k]; return { own, often, on, date, at: time }; };
  const setTrap = (k, value) => {
    const body = { channel: k === 'channel' ? value : '', act: k === 'act' ? value : bot.trap.act, hours: k === 'hours' ? Number(value) : bot.trap.hours };
    if (k === 'hours') change('/trap', body, 'Saved.');
    else trapWork('/trap', body, value === 'new' ? 'Making the channel' : 'Saving the honeypot', () => (value === 'new' ? toast('Channel made.', `The bot made #${channelName(bot.trap.channel)} at the top of the server.`) : toast('Saved.', k === 'channel' ? `It is in #${channelName(value)}.` : '')));
  };
  const setTurn = async (k, turn, after = () => sayNext(k)) => {
    try {
      await send(path(`/trap/${k}`), { ...turnOf(k), ...turn });
      await reload();
      after();
    } catch (e) {
      toast('That did not work.', e.message, { tone: 'warn' });
      await reload().catch(() => {});
    }
  };
  const setWhen = (k, value) => {
    const [often, n] = value.split(':');
    setTurn(k, { often, ...(often === 'week' ? { on: Number(n) } : often === 'month' ? { date: Number(n) } : {}) });
  };
  // You starts from what is in Discord now, which stays until something else is saved.
  const setWho = (k, own) => {
    (k === 'words' ? ['title', 'text'] : ['name']).forEach((x) => delete unsaved[x]);
    setTurn(k, { own }, () => {
      if (!own) { sayNext(k); return; }
      const first = page.querySelector(`[data-bt-typed="${k === 'words' ? 'title' : 'name'}"]`);
      first?.focus({ preventScroll: true });
      first?.select();
    });
  };
  const write = (k, el) => {
    if (k === 'name') {
      const at = el.selectionStart;
      const name = el.value.toLowerCase().replace(/[^\p{L}\p{N}_]+/gu, '-').replace(/^-/, '');
      if (name !== el.value) { el.value = name; el.setSelectionRange(at, at); }
    } else if (k === 'text' && !el.closest('.cht-box')) return;
    unsaved[k] = k === 'text' ? R.chattext.read(el.closest('.cht')) : el.value;
    const save = k === 'name' ? 'name' : 'words';
    page.querySelector(`[data-bt-save-trap="${save}"]`).disabled = !canSave(save);
  };
  const saveTrap = (k) => {
    const body = k === 'words' ? { title: shown('title'), text: shown('text') } : { name: shown('name').replace(/-$/, '') };
    trapWork(`/trap/${k}`, { ...turnOf(k), ...body }, k === 'words' ? 'Saving the message' : 'Changing the name', () => {
      Object.keys(body).forEach((x) => delete unsaved[x]);
      drawBot();
      sayNow(k, k === 'words' ? 'Message saved.' : 'Channel name saved.');
    });
  };
  const changeTrap = (k) => trapWork('/trap/change', { what: k }, k === 'words' ? 'Changing the message' : 'Changing the name', () => sayNow(k, k === 'words' ? 'Message changed.' : 'Name changed.'));
  const setSpared = (spared) => change('/trap/spared', { spared }, 'Saved.');
  const spare = (role) => (x) => ({ id: x.id, name: x.name, role, icon: role ? 'users' : 'user', sub: role ? 'Role' : x.username, also: x.username, off: bot.trap.spared.some((s) => s.id === x.id) ? 'On the list' : '' });
  R.findadd.on(page, '[data-bt-spare]', {
    items: () => [...(roles || []).map(spare(true)), ...(members || []).map(spare(false))],
    pick: async ({ id, name, role }) => {
      await setSpared([...bot.trap.spared, { id, name, role }]);
      page.querySelector('[data-bt-spare]')?.focus();
    },
    none: (q) => (members ? `No member or role is called ${q}.` : 'The members are still being read from Discord.'),
  });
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
    const k = e.target.closest('[data-bt-d]')?.dataset.btD;
    const written = e.target.closest('[data-bt-typed]')?.dataset.btTyped;
    if (written) { write(written, e.target); return; }
    const chat = e.target.closest('.cht');
    if (!k || !draft || (chat && !e.target.matches('.cht-box'))) return;
    draft[k] = chat ? R.chattext.read(chat) : e.target.type === 'checkbox' ? e.target.checked : e.target.value;
    nameRules();
    drawPreview();
    if (chat) followRule();
  });
  page.addEventListener('change', (e) => {
    const d = e.target.dataset;
    if (d.btTrap) setTrap(d.btTrap, e.target.value);
    if (d.btWho) setWho(d.btWho, e.target.value === 'you');
    if (d.btWhen) setWhen(d.btWhen, e.target.value);
    if (d.btAt) setTurn(d.btAt, { at: e.target.value });
    if (d.btFeature) change('/feature', { feature: d.btFeature, on: e.target.checked }, `${FEATURE[d.btFeature][1]} turned ${e.target.checked ? 'on' : 'off'}.`);
    if (d.btTell && e.target.closest('#bt-body')) change('/tell', { event: d.btTell, channel: e.target.value }, 'Saved.', e.target.value ? `It is posted in ${e.target.selectedOptions[0].textContent}.` : 'It is not sent.');
  });
  // In Discord a channel is made. In Teams it is one that exists, with the address its workflow gave.
  let hook = null; // the Teams channel that gets a new address
  const askChannel = (name = null) => {
    hook = name;
    const teams = bot.platform === 'teams';
    $('bt-ch-title').textContent = !teams ? 'New channel' : name ? `Replace the address of ${name}` : 'Add a channel';
    $('bt-ch-name').value = name || '';
    $('bt-ch-name').disabled = !!name;
    $('bt-ch-hook').hidden = !teams;
    $('bt-ch-url').value = '';
    $('bt-ch-go').textContent = !teams ? 'Create' : name ? 'Replace' : 'Add';
    say('bt-ch-problem', '');
    $('bt-ch-dialog').showModal();
  };
  $('bt-ch-cancel').addEventListener('click', () => $('bt-ch-dialog').close());
  $('bt-ch-go').addEventListener('click', async () => {
    try {
      const teams = bot.platform === 'teams';
      await send(path(teams ? '/hooks' : '/channels'), { name: $('bt-ch-name').value, url: $('bt-ch-url').value });
      $('bt-ch-dialog').close();
      panel.close();
      toast(!teams ? 'Channel made.' : hook ? 'Address replaced.' : 'Channel added.');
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

  // What a page of a bot with a file of its own (bot-welcome.js) draws with.
  R.bots = { page, open: () => bot, may, lock, change, redraw: () => drawBot(), channelPick, channelName, select, cell, onoff, face, pages: {} };

  // --- Which of the three pages shows ---
  document.addEventListener('rabbidlab:show', async (e) => {
    if (e.detail[0] !== 'bots') return;
    const id = open();
    $('bt-list-view').hidden = !!id;
    $('bt-make').hidden = id !== 'new';
    $('bt-one').hidden = !id || id === 'new';
    picked.clear();
    if (panel.owner.startsWith('bot-')) panel.close();
    unsaved = {};
    R.bots.pages.welcome?.reset();
    if (id === 'new') {
      if (!data) await load();
      if (!may()) { location.hash = '#bots'; return; }
      startNew(at()[2][1]);
      return;
    }
    if (!id) { if (data) drawList(); load(); return; }
    if (bot?.id === id) { drawBot(); return; }
    bot = members = roles = draft = null;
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
  R.live({ page: () => onPage() && !!bot && open() === bot.id, every: 10000, read: () => get(path()), now: () => bot, draw: (got) => { bot = got; drawBot(); }, hold: () => !!draft || R.bots.pages.welcome.isWriting() || Object.keys(unsaved).length > 0 || !!document.activeElement?.closest('.bt-trap [data-bt-typed]'), areas: () => [$('bt-body')] });
  document.addEventListener('rabbidlab:me', () => { if (has('bots.view') && !data) load(); });

  // On Overview (home-pages.js).
  R.homePart('bots', {
    group: 'Apps', title: 'Bots', icon: 'bot', about: 'Each bot, running or not', can: () => has('bots.view'), open: ['Bots', '#bots'],
    cols: ['Bot', 'Status', 'Connected to', 'Last activity'], none: 'No bots yet.', every: 30000, read: () => get('/api/bots'),
    rows: (got) => got.bots.map((b) => ({ id: b.id, tone: { red: 'bad', amber: 'warn' }[STATE[b.state][1]] || '', name: b.name, v: [STATE[b.state][0], b.serverName, b.last ? { at: b.last.at } : 'None'] })),
    go: (id) => { location.hash = `#bots/${encodeURIComponent(id)}`; },
  });
})();
