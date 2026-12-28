// Links (#links): the lab's links in groups, each with icon, detail, address and an up/down dot. Adding one reads the site for its name, icon and IP. console.js shares helpers as window.RabbidLab.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, has: can, colour, letter, count, clock: at } = R;
  let links = [];
  let states = {};
  let checks = { every: 60, downAfter: 30 }; // seconds: between checks, and unanswered before a link shows as down
  let revision = 0; // goes up whenever the links change on the server; a new one means read them again
  let groups = []; // their names, in the order they are shown
  let hidden = new Set(); // the links this person hid from their own page
  let opened = {}; // when this person last opened each link from here, and how often this week, by id
  let hiding = 0; // hides on their way to the server: the page shows them already, so no read in between may undo them
  let showHidden = false; // Hidden pressed: they show, faint, to bring back
  let roleList = []; // the roles a link can be for, by id and name
  const NO_GROUP = 'No group'; // what the Group chip calls links in none
  let editing = null; // the link being changed, or null for a new one
  let icon = null; // the dialog's icon: a data: URL, or null for a letter
  let looked = null; // what the site said, for From the site
  let lookedUrl = ''; // the address that was read, so it isn't read twice
  let ip = ''; // the IP shown on the tile: looked up from the address, never typed
  let lookRun = 0; // the newest read: an older one's answer is dropped
  let timer = null;
  // The seven views, each person's own and kept on the server so it follows them: [key, name, icon, what it is].
  const VIEWS = [
    ['panels', 'Panels', 'view-tiles', 'Each group a panel, its links as cards.'],
    ['plain', 'No boxes', 'view-list', 'No boxes: the logo, the name and the address.'],
    ['logos', 'Big logos', 'view-icons', 'Big logos, the ones you opened lately first.'],
    ['pictures', 'Pictures', 'browser', 'A picture of each page.'],
    ['board', 'Board', 'columns', 'Small, wide and big, as you arrange them.'],
    ['folders', 'Folders', 'box', 'A folder for each group.'],
    ['list', 'List', 'list', 'A row for each link, with columns.'],
  ];
  const viewOf = (k) => VIEWS.find(([v]) => v === k) || VIEWS[0];
  let view = 'panels';
  let sizes = {}; // on the board: each link's size, w (wide) or b (big); small isn't kept
  let arranging = null; // the group whose sizes are being changed on the board
  let folder = null; // the group whose folder is open
  let looking = 0; // view and size changes on their way to the server: until they land, a read doesn't undo them

  const NO_ICON = 'none'; // a link's icon when it's to show none at all; with no icon saved it shows its first letter
  const own = (l) => !!l.icon && l.icon !== NO_ICON; // it has a picture
  const pic = (l) => (own(l) ? `<img src="${esc(l.icon)}" alt="">` : `<b>${letter(l.name)}</b>`);
  const host = (url) => {
    try {
      const u = new URL(url);
      return u.host;
    } catch {
      return url;
    }
  };

  // Who sees a link: everyone, people with certain roles, or only the person who added it. Its owner (with Add links only you see) or someone who manages links can change it.
  const whoOf = (l) => (l.owner ? 'me' : l.roles?.length ? 'roles' : 'all');
  const roleName = (id) => roleList.find((r) => r.id === id)?.name || id;
  const whoWords = (l) => (l.owner ? 'Only you' : l.roles?.length ? l.roles.map(roleName).join(', ') : 'Everyone');
  const changes = (l) => (l.owner ? can('links.own') : can('links.edit'));
  const whoChip = (l) => (whoOf(l) === 'all' ? '' : `<i class="lwho${l.owner ? ' me' : ''}" data-tip="${esc(l.owner ? 'Only you see this link' : `Only people with ${whoWords(l)} see this link`)}">`
    + `${svg(l.owner ? 'user' : 'shield')}${esc(whoWords(l))}</i>`);
  const shownNow = () => links.filter((l) => !hidden.has(l.id)); // what this person has on their page: hidden ones don't count

  // --- The links, by group ---

  const span =(s) => (s < 60 ? `${s} seconds` : s === 60 ? 'a minute' : `${s / 60} minutes`);
  // In select mode: a tick on each link, ticked or not. None on a link that isn't a web address.
  const tick = (l) => (!ticking() ? '' : tickable(l) ? `<span class="lw-tick">${svg('check')}</span>` : '');
  const tickClass = (l) => (!ticking() ? '' : !tickable(l) ? ' lw-off' : picking ? (picks.has(l.id) ? ' lw-on' : '') : ticked.has(l.id) ? ` lw-on${l.sensor ? ' lw-was' : ''}` : '');
  // The eye beside the pencil hides a link from this person's page, or shows a hidden one again.
  const hideBtn = (l) => (ticking() ? '' : `<button type="button" class="icon ledit lhide" data-hide="${esc(l.id)}" data-tip="${hidden.has(l.id) ? 'Show it again' : 'Hide from your links'}" aria-label="${hidden.has(l.id) ? 'Show' : 'Hide'} ${esc(l.name)}">${svg(hidden.has(l.id) ? 'eye' : 'eye-off')}</button>`);
  // The figures a big link on the board shows, and the cards while ticking: up to four, picked in Edit on the card itself, the same everywhere and kept in this browser.
  const FIGS = [['answer', 'Answer time'], ['opened', 'Last opened'], ['times', 'Opened this week'], ['who', 'Visible to'], ['where', 'Where'], ['week', 'This week'], ['cert', 'Certificate']];
  const MOST_FIGS = 4;
  const START_FIGS = ['answer', 'opened', 'who'];
  const figsKept = () => {
    try {
      const got = JSON.parse(localStorage.getItem('rabbidlab.links.figures'));
      return Array.isArray(got) ? got.filter((k, i) => FIGS.some(([f]) => f === k) && got.indexOf(k) === i).slice(0, MOST_FIGS) : null;
    } catch {
      return null;
    }
  };
  let figures = figsKept() || START_FIGS;
  const keepFigs = (list) => {
    figures = list;
    try { localStorage.setItem('rabbidlab.links.figures', JSON.stringify(list)); } catch { /* not kept, then */ }
  };
  const ago = (t) => {
    const s = (Date.now() - new Date(t)) / 1000;
    return s < 60 ? 'Just now' : s < 3600 ? `${Math.floor(s / 60)} min ago` : s < 86400 ? `${Math.floor(s / 3600)} h ago` : s < 172800 ? 'Yesterday'
      : s < 30 * 86400 ? `${Math.floor(s / 86400)} days ago` : new Date(t).toLocaleDateString([], { month: 'short', day: 'numeric' });
  };
  // In the lab: a private or link-local address, or a name with no dots or a home suffix. The rest is out on the internet.
  const inLab = (l) => {
    const h = String(l.address || host(l.url)).toLowerCase().replace(/^\[([^\]]+)\].*$/, '$1').replace(/^([^:]+):\d+$/, '$1');
    return /^(10|127)\./.test(h) || /^192\.168\./.test(h) || /^172\.(1[6-9]|2\d|3[01])\./.test(h) || /^169\.254\./.test(h) || /^(fc|fd|fe80:)/.test(h)
      || !h.includes('.') || /\.(local|lan|home\.arpa|internal|localdomain)$/.test(h);
  };
  // A figure: what it says, what it is, how it reads (quiet when there's nothing to say, amber or red when it needs a look), and a hint. Visible to can be the Edit window's own.
  const figure = (k, l, who = null) => {
    const s = states[l.id];
    const o = opened[l.id];
    switch (k) {
      case 'answer':
        return !checked(l) ? ['Not checked', 'Answer', 'quiet', 'Only web addresses are checked.'] : !s ? ['Checking…', 'Answer', 'quiet']
          : s.up ? [`${s.ms} ms`, 'Answer', 'ok'] : s.down ? ['Down', 'Answer', 'bad', `No response${s.since ? ` since ${at(s.since)}` : ''}${s.why ? `: ${s.why}` : ''}.`]
            : ['Retrying', 'Answer', 'warn', `Not responding${s.why ? `: ${s.why}` : ''}. Marked down after ${span(checks.downAfter)}.`];
      case 'opened': return o ? [ago(o.last), 'Last opened', '', `You last opened it from here ${new Date(o.last).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })}.`] : ['Never', 'Last opened', 'quiet', 'You haven\'t opened it from here.'];
      case 'times': return !o?.week ? ['None', 'Opened this week', 'quiet'] : [o.week === 1 ? 'Once' : `${o.week} times`, 'Opened this week', '', 'By you, from here, in the last 7 days.'];
      case 'who': return [who ?? whoWords(l), 'Visible to', (who ? who === 'Everyone' : whoOf(l) === 'all') ? 'quiet' : ''];
      case 'where': return inLab(l) ? ['In the lab', 'Where', ''] : ['Internet', 'Where', 'quiet'];
      case 'week': return s?.week == null ? (l.sensor ? ['Not yet', 'This week', 'quiet', 'Its first checks are on the way.'] : ['Alerts off', 'This week', 'quiet', 'Only a link with alerts on keeps its week.'])
        : [`${s.week >= 100 ? 100 : Math.floor(s.week * 10) / 10}%`, 'This week', s.week < 99 ? 'bad' : s.week < 100 ? 'warn' : '', 'How much of the last 7 days it answered.'];
      case 'cert': {
        if (!/^https:/i.test(l.url)) return ['None', 'Certificate', 'quiet', 'Not an https address.'];
        const c = s?.cert;
        if (!c) return ['Not read yet', 'Certificate', 'quiet', 'Read with its next check.'];
        const when = c.days < 0 ? `It ran out ${-c.days} day${c.days === -1 ? '' : 's'} ago.` : `It runs out in ${c.days} day${c.days === 1 ? '' : 's'}.`;
        return c.days < 0 ? ['Expired', 'Certificate', 'bad', when] : c.self && c.days >= 30 ? ['Self-signed', 'Certificate', 'quiet', `Signed by the site itself. ${when}`]
          : [`${c.days} day${c.days === 1 ? '' : 's'}`, 'Certificate', c.days < 30 ? 'warn' : '', when];
      }
      default: return ['', '', 'quiet'];
    }
  };
  const figCells = (l, list) => list.map((k) => {
    const [v, label, tone, tip] = figure(k, l);
    return `<span class="lfig${tone ? ` ${tone}` : ''}"${tip ? ` data-tip="${esc(tip)}"` : ''}><b>${esc(v)}</b><small>${label}</small></span>`;
  }).join('');
  // While ticking links (Select, Alerts): a card per link. Logo, name, address under it (the description when you point at the name); then its figures, split by thin lines.
  const card = (l) => {
    const s = states[l.id];
    return `<div class="ltile lcard${s?.down ? ' down' : s && !s.up && checked(l) ? ' late' : ''}${hidden.has(l.id) ? ' lhidden' : ''}${tickClass(l)}" data-id="${esc(l.id)}"${can('links.edit') && !ticking() ? ` draggable="true" data-drag="${esc(l.id)}"` : ''}>${tick(l)}`
      + `<a class="lgo${l.icon === NO_ICON ? ' bare' : ''}" href="${esc(l.url)}" target="_blank" rel="noopener noreferrer" draggable="false">`
      + (l.icon === NO_ICON ? '' : `<span class="lic${l.icon ? '' : ' letter'}" data-color="${colour(l.name)}">${pic(l)}</span>`)
      + `<span class="lt"><b${l.description ? ` data-tip="${esc(l.description)}"` : ''}><span class="lnm">${esc(l.name)}</span>${figures.includes('who') ? '' : whoChip(l)}</b>`
      + `<code>${esc(l.address && l.address !== host(l.url) ? `${l.address} · ${host(l.url)}` : host(l.url))}</code></span>`
      + (figures.length ? `<span class="lfigs" data-n="${figures.length}">${figCells(l, figures)}</span>` : '') + '</a>'
      + `${hideBtn(l)}${changes(l) && !ticking() ? `<button type="button" class="icon ledit" data-edit="${esc(l.id)}" aria-label="Edit ${esc(l.name)}">${svg('edit')}</button>` : ''}</div>`;
  };
  const face = (l, cls, tip = '') => `<span class="${cls}${l.icon && l.icon !== NO_ICON ? '' : ' letter'}"${tip ? ` data-tip="${esc(tip)}"` : ''} data-color="${colour(l.name)}">${l.icon === NO_ICON ? '' : pic(l)}</span>`;
  // Dragged to another place or group, for people who may change links.
  const drag = (l) => (can('links.edit') ? ` draggable="true" data-drag="${esc(l.id)}"` : '');

  // --- The seven views ---

  // A group's icon, from what its name says it holds.
  const GICONS = [[/stream|media|movie|\btv\b|video|music/i, 'monitor'], [/idrac|\bilo\b|ipmi|\bbmc\b/i, 'server'], [/network|wi-?fi|router|switch|firewall|unifi/i, 'org'],
    [/server|storage|\bnas\b|backup|host/i, 'disk'], [/home|smart|\biot\b|camera/i, 'plug'], [/tool|util/i, 'wrench']];
  const gicon = (g) => GICONS.find(([re]) => re.test(g))?.[1] || 'link';
  const toneOf = (l) => (!checked(l) ? 'none' : !states[l.id] ? 'wait' : states[l.id].up ? 'up' : states[l.id].down ? 'down' : 'late');
  // The logo, with how it answers as its hint.
  const mark = (l) => {
    const [said, , , tip] = figure('answer', l);
    return face(l, 'lv-ico', toneOf(l) === 'none' ? '' : tip || said);
  };
  // Where a view has no address to say it in: a word, only while something is wrong.
  const trouble = (l) => (['down', 'late'].includes(toneOf(l)) ? `<em class="lv-say">${figure('answer', l)[0]}</em>` : '');
  // A link's alerts: Off, or On with its alert type once that is known.
  const alertOf = (l) => {
    const type = states[l.id]?.alert;
    return !l.sensor || type === '' ? 'Off' : type ? `On, ${type}` : 'On';
  };
  // The shield of a link with alerts on: amber, and red once its alert went off.
  const guard = (l) => (alertOf(l) !== 'Off' ? `<span class="lv-guard" data-tip="${states[l.id]?.down ? 'Alerting' : 'Alerts on'}">${svg('shield')}</span>` : '');
  // Under a name: the address, or what is wrong and for how long.
  const downFor = (l) => {
    const since = states[l.id]?.since;
    const m = since ? Math.max(1, Math.round((Date.now() - Date.parse(since)) / 60000)) : 0;
    return m >= 120 ? `Down ${Math.floor(m / 60)} h` : m ? `Down ${m} min` : 'Down';
  };
  const addr = (l) => (toneOf(l) === 'down' ? downFor(l) : toneOf(l) === 'late' ? 'Not responding' : host(l.url));
  // When this person last opened it from here.
  const openedWhen = (l) => {
    const o = opened[l.id];
    if (!o) return '';
    const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(o.last).setHours(0, 0, 0, 0)) / 864e5);
    return days <= 0 ? `today, ${at(o.last)}` : days === 1 ? 'yesterday' : days < 7 ? `${days} days ago` : days < 14 ? 'last week'
      : new Date(o.last).toLocaleDateString([], { month: 'short', day: 'numeric' });
  };
  // Panels: response, last opened and alerts, each with its label. A word that is cut has the whole of it as its hint.
  const facts = (l) => {
    const [said, , , why] = figure('answer', l);
    const when = openedWhen(l).replace(/^./, (c) => c.toUpperCase()) || 'Never';
    const one = (label, text, cls = '', tip = text) => `<span class="${cls}"><b data-tip="${esc(tip)}">${esc(text)}</b><small>${label}</small></span>`;
    return `<span class="lv-facts">${one('Response', ['down', 'late'].includes(toneOf(l)) ? addr(l) : said, toneOf(l), why || said)}${one('Last opened', when, when === 'Never' ? 'none' : '')}${one('Alerts', alertOf(l), alertOf(l) === 'Off' ? 'none' : '')}</span>`;
  };
  const openedWords = (l) => (opened[l.id] ? `Opened ${openedWhen(l)}` : 'Never opened');
  // Hide and Edit at the top right of a link when it's pointed at; words where there is room.
  const toolsOf = (l, words = false) => {
    const back = hidden.has(l.id);
    return `<span class="lv-tools"><button type="button" data-hide="${esc(l.id)}"${words ? '' : ` data-tip="${back ? 'Show it again' : 'Hide from your links'}"`} aria-label="${back ? 'Show' : 'Hide'} ${esc(l.name)}">`
      + `${words ? (back ? 'Show' : 'Hide') : svg(back ? 'eye' : 'eye-off')}</button>`
      + (changes(l) ? `<button type="button" data-edit="${esc(l.id)}" data-tip="Edit the link" aria-label="Edit ${esc(l.name)}">${svg('edit')}</button>` : '') + '</span>';
  };
  const shell = (l, cls, inner, move = true) => `<div class="lv-card ${cls}${toneOf(l) === 'down' ? ' down' : toneOf(l) === 'late' ? ' late' : ''}${hidden.has(l.id) ? ' lhidden' : ''}" data-id="${esc(l.id)}"${move ? drag(l) : ''}>${inner}</div>`;
  const go = (l, inner, cls = '') => `<a class="lv-go${cls}" href="${esc(l.url)}" target="_blank" rel="noopener noreferrer" draggable="false">${inner}</a>`;
  // Pictures: the page drawn from what it is (a streaming site, a sign-in page in the lab, or a page out on the internet) in its site's colour, which tint() takes from its icon.
  const STREAM = /netflix|hulu|disney|max\.com|hbo|plex|jellyfin|emby|youtube|twitch|spotify|primevideo|peacock|paramount|crunchyroll|tubi|sling|directv|espn/i;
  const shot = (l) => {
    const kind = STREAM.test(l.url) ? 'stream' : inLab(l) ? 'signin' : 'page';
    const page = kind === 'stream' ? '<span class="lv-posters"><i></i><i></i><i></i><i></i><i></i></span>'
      : kind === 'signin' ? '<i class="lv-field"></i><i class="lv-field"></i><i class="lv-btn"></i>' : '<i class="lv-line"></i><i class="lv-line short"></i><i class="lv-line"></i>';
    return `<span class="lv-shot ${kind}" data-color="${colour(l.name)}" data-tint="${esc(l.id)}">`
      + `<span class="lv-pg">${l.icon === NO_ICON ? '' : face(l, 'lv-slogo')}${page}</span></span>`;
  };
  const SIZE = { s: 'Small', w: 'Wide', b: 'Big' };
  const CARDS = {
    // Panels: each group a panel, its links cards in it: the logo, the name, what it is, and three facts under them.
    panels: (l) => shell(l, 'lv-tile', go(l, `${mark(l)}<span class="lv-txt"><b>${esc(l.name)}</b><small>${esc(l.description || host(l.url))}</small></span>${facts(l)}`) + toolsOf(l)),
    // No boxes, like Mafl: the logo in its own square, the name, what it is, and the address in the accent colour.
    plain: (l) => shell(l, 'lv-free', go(l, `${mark(l)}<span class="lv-txt"><b><span>${esc(l.name)}</span>${alertOf(l) !== 'Off' ? `<em class="lv-tag">${toneOf(l) === 'down' ? 'Alerting' : 'Alerts on'}</em>` : ''}${whoChip(l)}</b>`
      + `${l.description ? `<small>${esc(l.description)}</small>` : ''}<code>${esc(addr(l))}</code></span>`) + toolsOf(l, true)),
    // Big logos, like My Apps: the logo, the name under it.
    logos: (l) => shell(l, 'lv-app', go(l, `<span class="lv-big">${mark(l)}${guard(l)}</span><b>${esc(l.name)}</b>${trouble(l)}`) + toolsOf(l)),
    // Pictures, like Linkwarden: a picture of the page over its name, its address and when you last opened it.
    pictures: (l) => shell(l, 'lv-pic', go(l, `${shot(l)}<span class="lv-pinfo"><span class="lv-ptop"><b>${esc(l.name)}</b>${guard(l)}</span><code>${esc(addr(l))}</code><small>${openedWords(l)}</small></span>`) + toolsOf(l)),
    // The board, like Homarr: small is the logo and name, wide adds what it is and the address, big adds the card's figures. While its group is arranged, a press changes its size.
    board: (l) => {
      const z = sizes[l.id] || 's';
      const inner = `<span class="lv-bhead">${mark(l)}${z === 's' ? trouble(l) : ''}${guard(l)}</span><b>${esc(l.name)}</b>`
        + (z === 's' ? '' : `${l.description ? `<small>${esc(l.description)}</small>` : ''}<code>${esc(addr(l))}</code>`)
        + (z === 'b' && figures.length ? `<span class="lfigs" data-n="${figures.length}">${figCells(l, figures)}</span>` : '');
      return arranging === (l.group || '')
        ? shell(l, `lv-bento ${z} arr`, `<button type="button" class="lv-bgo" data-size="${esc(l.id)}" aria-label="${esc(l.name)}: ${SIZE[z]}. Press to change its size.">${inner}<span class="lv-zchip">${SIZE[z]}</span></button>`, false)
        : shell(l, `lv-bento ${z}`, go(l, inner) + toolsOf(l));
    },
  };
  // Big logos: the links opened lately, once, over the groups.
  const recent = (list) => {
    const got = list.filter((l) => opened[l.id]).sort((a, b) => Date.parse(opened[b.id].last) - Date.parse(opened[a.id].last)).slice(0, 6);
    return !got.length ? '' : `<section class="lv-recent"><p class="lv-rh">Opened lately</p><div class="lv-rrow">${got.map((l) => `<a class="lv-go lv-rapp" href="${esc(l.url)}" target="_blank" rel="noopener noreferrer" draggable="false" data-id="${esc(l.id)}">`
      + `${face(l, 'lv-ico')}<span><b>${esc(l.name)}</b><small>${esc(openedWhen(l).replace(/^./, (c) => c.toUpperCase()))}</small></span></a>`).join('')}</div></section>`;
  };
  // Folders, like an iPhone's: one for each group with its first nine logos, and a red count when some are down. Pressed, it opens over the page.
  const folders = (by) => `<div class="lv-flist">${by.filter(([, list]) => list.length).map(([g, list]) => {
    const dn = list.filter((l) => states[l.id]?.down).length;
    return `<button type="button" class="lv-folder${dn ? ' down' : ''}" data-folder="${esc(g)}"><span class="lv-fgrid">${list.slice(0, 9).map((l) => face(l, `lv-mini${states[l.id]?.down ? ' down' : ''}`)).join('')}</span>`
      + `${dn ? `<em class="lv-fbad">${dn}</em>` : ''}<b>${esc(g || NO_GROUP)}</b><small>${list.length} ${list.length === 1 ? 'link' : 'links'}${dn ? `, ${dn} down` : ''}</small></button>`;
  }).join('')}</div>`;
  // While ticking, the cards; otherwise the view's own (an open folder shows big logos).
  const body = (list) => (ticking() ? `<div class="ltiles lcards">${list.map(card).join('')}</div>` : `<div class="lv-cards">${list.map(CARDS[view === 'folders' ? 'logos' : view]).join('')}</div>`);
  // A group's heading, with its icon.
  const headOf = (g, n) => tools.heading(g, n).replace('<h2>', `<h2>${svg(gicon(g))}`);

  // Pictures: each site's colour, from a few pixels of its icon, read once per icon.
  const tints = new Map();
  const tintOf = (src) => new Promise((done) => {
    const img = new Image();
    img.onload = () => {
      try {
        const c = document.createElement('canvas');
        c.width = c.height = 24;
        const g = c.getContext('2d', { willReadFrequently: true });
        g.drawImage(img, 0, 0, 24, 24);
        const px = g.getImageData(0, 0, 24, 24).data;
        let [r, gr, b, w] = [0, 0, 0, 0];
        for (let i = 0; i < px.length; i += 4) {
          const hi = Math.max(px[i], px[i + 1], px[i + 2]);
          const lo = Math.min(px[i], px[i + 1], px[i + 2]);
          if (px[i + 3] < 128 || hi < 30 || lo > 225) continue; // see-through, black or white: not the site's colour
          const k = (hi - lo) / hi + 0.05; // the brighter colours count most
          [r, gr, b, w] = [r + px[i] * k, gr + px[i + 1] * k, b + px[i + 2] * k, w + k];
        }
        done(w ? `rgb(${Math.round(r / w)} ${Math.round(gr / w)} ${Math.round(b / w)})` : '');
      } catch {
        done('');
      }
    };
    img.onerror = () => done('');
    img.src = src;
  });
  const tint = (root) => root.querySelectorAll('[data-tint]').forEach((el) => {
    const l = links.find((x) => x.id === el.dataset.tint);
    if (!l || !own(l)) return;
    if (!tints.has(l.icon)) tints.set(l.icon, tintOf(l.icon));
    tints.get(l.icon).then((c) => { if (c) el.style.setProperty('--brand', c); });
  });

  // The count beside Links in the rail.
  const rail = () => {
    $('rail-links').textContent = shownNow().length || '';
    document.dispatchEvent(new Event('rabbidlab:links'));
  };
  // The filter bar above the links (filter.js): search, a chip per filterable column (groups too), saved filters, and the conditions dialog. Links aren't a table, so these columns exist only for the bar. It filters every view.
  const stateOf = (l) => (!checked(l) ? [4, 'Not checked'] : !states[l.id] ? [3, 'Checking'] : states[l.id].up ? [2, 'Up'] : states[l.id].down ? [0, 'Down'] : [1, 'Not responding']);
  const protocol = (l) => (/^([a-z][a-z0-9+.-]*):/i.exec(l.url) || ['', ''])[1].toUpperCase();
  const mono = (v) => (v ? `<span class="mono ell">${esc(v)}</span>` : '<span class="muted">-</span>');
  const LIST = [
    { key: 'name', label: 'Link', w: 185, fixed: true, get: (l) => l.name, word: (l) => l.name,
      cell: (l) => `<div class="who">${face(l, 'lx-ic')}<a class="lv-go ell" href="${esc(l.url)}" target="_blank" rel="noopener noreferrer" tabindex="-1" draggable="false">${esc(l.name)}</a></div>` },
    { key: 'state', label: 'State', w: 110, on: true, filter: true, get: (l) => stateOf(l)[0], word: (l) => stateOf(l)[1], cell: (l) => {
      const [, , tone, tip] = figure('answer', l);
      return `<span class="ln-st ${tone}"${tip ? ` data-tip="${esc(tip)}"` : ''}>${toneOf(l) === 'down' ? downFor(l) : stateOf(l)[1]}</span>`;
    } },
    { key: 'about', label: 'Description', w: 185, on: true, nofilter: true, get: (l) => l.description || '' },
    { key: 'host', label: 'Address', w: 160, on: true, get: (l) => host(l.url), cell: (l) => mono(host(l.url)) },
    // The chip lists the groups in the page's order, No group last.
    { key: 'group', label: 'Group', w: 110, on: true, filter: true, get: (l) => (l.group ? groups.indexOf(l.group) : groups.length), word: (l) => l.group || NO_GROUP, cell: (l) => `<span class="ell">${esc(l.group || NO_GROUP)}</span>` },
    { key: 'watched', label: 'Alerts', w: 100, on: true, get: alertOf },
    { key: 'answer', label: 'Response', w: 85, on: true, nofilter: true, nogroup: true, get: (l) => (states[l.id]?.up ? states[l.id].ms : ''), word: (l) => (states[l.id]?.up ? `${states[l.id].ms} ms` : ''),
      cell: (l) => (states[l.id]?.up ? `${states[l.id].ms} ms` : '<span class="muted">-</span>') },
    { key: 'opened', label: 'Last opened', w: 120, nofilter: true, nogroup: true, get: (l) => (opened[l.id] ? Date.parse(opened[l.id].last) : ''), word: (l) => (opened[l.id] ? ago(opened[l.id].last) : 'Never'),
      cell: (l) => (opened[l.id] ? ago(opened[l.id].last) : '<span class="muted">Never</span>') },
    { key: 'ip', label: 'IP', w: 130, get: (l) => l.address || '', cell: (l) => mono(l.address) },
    { key: 'protocol', label: 'Protocol', w: 90, get: (l) => protocol(l) },
    { key: 'who', label: 'Visible to', w: 150, filter: true, get: (l) => whoWords(l) },
  ];
  const COLS = R.grid.columns(LIST);
  const FIELDS = [['Link', [
    { key: 'name', label: 'Name', type: 'text', get: (l) => l.name },
    { key: 'state', label: 'State', type: 'choice', get: (l) => stateOf(l)[1] },
    { key: 'group', label: 'Group', type: 'choice', get: (l) => l.group || NO_GROUP },
    { key: 'about', label: 'Detail', type: 'text', get: (l) => l.description || '' },
    { key: 'url', label: 'Address', type: 'text', get: (l) => l.url },
    { key: 'ip', label: 'IP', type: 'text', get: (l) => l.address || '' },
    { key: 'watched', label: 'Alerts on', type: 'yes', get: (l) => alertOf(l) !== 'Off' },
    { key: 'protocol', label: 'Protocol', type: 'choice', get: (l) => protocol(l) },
    { key: 'icon', label: 'Has an icon', type: 'yes', get: (l) => own(l) },
    { key: 'who', label: 'Visible to', type: 'choice', get: (l) => whoWords(l) },
  ]]];
  let barOn = null;
  const bar = () => (barOn ||= R.filter.bar({ el: $('ln-fbar'), key: 'links', grid: () => COLS, rows: () => links, noun: 'links', fields: () => FIELDS,
    find: (l) => [l.name, l.description, l.url, l.address, l.group, stateOf(l)[1]], redraw: () => draw() }));
  // The one group the Group chip shows, when it shows exactly one: where a new link starts.
  const oneGroup = () => {
    const picked = bar().picked('group');
    return picked.length === 1 && picked[0] !== NO_GROUP ? picked[0] : '';
  };
  const shownList = () => links.filter(bar().test()).filter((l) => showHidden || !hidden.has(l.id));
  // The List view: every link a row. The ticks are Select's picks, and Actions does what Select's bar does.
  const asList = () => view === 'list' && !ticking() && links.length > 0;
  const grid = R.grid({
    el: $('ln-table'), key: 'links', cols: LIST, sort: { key: 'name', dir: 1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-ln-all aria-label="Select all"></label>',
      cell: (l) => `<label class="tk"><input type="checkbox" data-ln-tick="${esc(l.id)}" aria-label="${esc(`Select ${l.name}`)}"${picks.has(l.id) ? ' checked' : ''}></label>` },
    tail: { w: 58, cell: (l) => toolsOf(l) },
    row: (l) => ` data-id="${esc(l.id)}" tabindex="0"`, rowClass: (l) => `${picks.has(l.id) ? 'picked' : ''}${hidden.has(l.id) ? ' lhidden' : ''}`,
    empty: 'No links match the filter.', redraw: () => draw(), picked: () => picks.size,
  });
  const drawTicks = () => {
    const boxes = [...$('ln-table').querySelectorAll('[data-ln-tick]')];
    boxes.forEach((b) => { b.checked = picks.has(b.dataset.lnTick); b.closest('.tr').classList.toggle('picked', b.checked); });
    const all = $('ln-table').querySelector('[data-ln-all]');
    if (all) all.checked = boxes.length > 0 && boxes.every((b) => b.checked);
    const act = $('ln-act');
    act.disabled = !picks.size;
    act.querySelector('.cnt').hidden = !picks.size;
    act.querySelector('.cnt').textContent = picks.size;
    if (picks.size) delete act.dataset.tip;
    else act.dataset.tip = 'Select links first';
    grid.recount();
  };
  const drawList = (list) => {
    picks = new Set([...picks].filter((id) => list.some((l) => l.id === id)));
    grid.draw(list);
    grid.tools($('ln-gtools'), $('ln-grows'));
    R.paint($('ln-table'));
    drawTicks();
  };
  const draw = () => {
    $('ln-fbar').hidden = !links.length;
    const find = bar().any(); // the filter bar narrows the page
    const shown = shownList();
    $('ln-hidden').hidden = !hidden.size;
    $('ln-hidden').setAttribute('aria-pressed', String(showHidden));
    $('ln-hidden').dataset.tip = showHidden ? 'Leave hidden links out' : 'Show the links you hid';
    $('ln-hidden-n').textContent = hidden.size;
    $('ln-tab-yours').textContent = shownNow().length;
    bar().draw();
    // Groups down the left, as on Admin portals: the filter bar's Group chip as a list. Each shows its link count after the other selected filters are applied.
    const besides = links.filter(bar().test('group')).filter((l) => showHidden || !hidden.has(l.id));
    const pickedGroups = bar().picked('group');
    // A group with links down says how many, and the checks are under the groups.
    const downIn = (list) => { const n = list.filter((l) => states[l.id]?.down).length; return n ? `<i class="ln-gdown">${n} down</i>` : ''; };
    $('ln-nav').hidden = !groups.length && !shownNow().some(checked);
    $('ln-nav').innerHTML = `<a href="#links" data-ln-g="*"${pickedGroups.length ? '' : ' aria-current="page"'}><span>All links</span>${downIn(besides)}<small>${besides.length}</small></a>`
      + [...groups, ...(besides.some((l) => !l.group) ? [''] : [])].map((g) => `<a href="#links" data-ln-g="${esc(g)}"${pickedGroups.includes(g || NO_GROUP) ? ' aria-current="page"' : ''}>`
        + `<span>${esc(g || NO_GROUP)}</span>${downIn(besides.filter((l) => (l.group || '') === g))}<small>${besides.filter((l) => (l.group || '') === g).length}</small></a>`).join('')
      + whenHtml();
    // Every group in order, empty ones too unless a search is active. Ungrouped links go last.
    const by = [...groups, ''].map((g) => [g, shown.filter((l) => (l.group || '') === g)])
      .filter(([g, list]) => list.length || (g && !find));
    const list = $('ln-list');
    const fold = view === 'folders' && !ticking();
    list.classList.remove(...VIEWS.map(([k]) => `lv-${k}`));
    if (!ticking()) list.classList.add(`lv-${view}`);
    list.hidden = asList();
    $('ln-card').hidden = !asList();
    $('ln-select').hidden = view === 'list'; // its rows have ticks already
    if (asList()) drawList(shown);
    list.innerHTML = asList() ? '' : (fold ? (by.some(([, l]) => l.length) ? folders(by) : '')
      : by.map(([g, ls]) => `<section class="lgroup" data-name="${esc(g)}">${groups.length ? headOf(g, ls.length) : ''}`
        + (ls.length ? body(ls)
          : `<p class="hint lnone">No links in this group yet.${can('links.edit') ? ` <button type="button" class="link" data-addto="${esc(g)}">Add a link</button>` : ''}</p>`)
        + '</section>').join(''))
      || (links.length ? '<p class="hint">No links match the filter.</p>' : '');
    if (!find && !fold && !asList()) list.insertAdjacentHTML('beforeend', tools.out(by.some(([g]) => !g)));
    if (view === 'logos' && !ticking() && !find) list.insertAdjacentHTML('afterbegin', recent(shown));
    // Big logos with a search typed: the first link it leaves is lit, and Enter opens it.
    if (view === 'logos' && !ticking() && searchText()) list.querySelector('.lv-app')?.classList.add('first');
    tools.settle();
    drawPick();
    tint(list);
    drawFolder();
    drawUp();
    $('ln-empty').hidden = links.length > 0 || groups.length > 0;
    $('ln-empty-text').textContent = can('links.edit')
      ? `Add the devices and sites you sign in to every day, such as your router, NAS or iDRACs. Paste an address and ${R.app()} fills in the name, icon and IP address.`
      : 'No links have been added.';
    R.paint($('ln-list'));
    rail();
    drawTop();
    clock();
  };

  // --- How the links are: the label beside the page's name, and the checks under the groups ---

  const checked = (l) => /^https?:/i.test(l.url);
  const tally = () => {
    const web = shownNow().filter(checked);
    const known = web.filter((l) => states[l.id]);
    return { web, known, up: known.filter((l) => states[l.id].up), down: known.filter((l) => states[l.id].down), late: known.filter((l) => !states[l.id].up && !states[l.id].down) };
  };
  const are = (list) => (list.length > 1 ? 'are' : 'is');
  const names = (list) => `${list.slice(0, 3).map((l) => l.name).join(', ')}${list.length > 3 ? ` and ${list.length - 3} more` : ''}`;
  // The label says it in a word or two; its hint names the ones that are wrong.
  const drawTop = () => {
    const { web, known, down, late } = tally();
    const [text, tone, tip] = down.length ? [`${down.length} down`, 'bad', `${names(down)} ${are(down)} down`]
      : late.length ? [`${late.length} not responding`, 'warn', `${names(late)} ${are(late)} not responding. Marked down after ${span(checks.downAfter)} without a response.`]
        : known.length < web.length ? ['Checking', '', ''] : ['All up', 'ok', ''];
    R.topState($('ln-state'), web.length ? text : '', tone, tip);
  };

  // Under the groups: how many are up, the time to the next check (pressed, it checks now) and when the last one ran, from the server's answer.
  let round = { checked: null, took: 0, due: null };
  let checking = false;
  const RING = 2 * Math.PI * 8;
  const mmss = (s) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  const checkAgo = (iso) => { const s = Math.max(0, Math.round((Date.now() - Date.parse(iso)) / 1000)); return s < 60 ? `${s} s ago` : s < 3600 ? `${Math.floor(s / 60)} min ago` : `at ${at(iso)}`; };
  const write = (el, text) => { if (el.textContent !== text) el.textContent = text; };
  const whenHtml = () => {
    const { web, up, down, late } = tally();
    if (!web.length) return '';
    const wrong = down.length ? down : late;
    const head = wrong.length ? `${names(wrong)} ${are(wrong)} ${down.length ? 'down' : 'not responding'}` : `${up.length} of ${web.length} up`;
    return `<div class="ln-when"><span class="ln-wstate${down.length ? ' bad' : late.length ? ' warn' : ''}"><b>${esc(head)}</b>${wrong.length ? `<em>${up.length} of ${web.length} up</em>` : ''}</span>`
      + `<button type="button" class="ln-wbtn${checking ? ' busy' : ''}" id="ln-check"${checking ? ' aria-disabled="true"' : ''}>`
      + `<svg class="ln-ring" viewBox="0 0 20 20" aria-hidden="true"><circle cx="10" cy="10" r="8"/><circle class="v" cx="10" cy="10" r="8" stroke-dasharray="${RING.toFixed(2)}" stroke-dashoffset="0"/></svg>`
      + `<span class="ln-wleft">${checking ? `Checking ${web.length} ${web.length === 1 ? 'link' : 'links'}` : 'Next check in <b data-ln-left></b>'}</span><span class="ln-wgo">Check now</span></button>`
      + `<p class="ln-wdim"${round.checked ? '' : ' hidden'}>Last check <b data-ln-ago></b>, took ${(round.took / 1000).toFixed(1)} s</p></div>`;
  };
  // Once a second while Links is shown: the time to the next check runs down round its ring and the last check's age goes up. At nought the page asks, and the server checks.
  let secs = 0;
  let asked = '';
  const clock = () => {
    clearTimeout(secs);
    if (R.where()[0] !== 'links' || document.hidden) return;
    const now = Date.now();
    const left = $('ln-nav').querySelector('[data-ln-left]');
    if (left && round.due) {
      const due = Date.parse(round.due);
      const s = Math.max(0, Math.ceil((due - now) / 1000));
      write(left, mmss(s));
      const whole = Math.max(1, due - Date.parse(round.checked || round.due));
      $('ln-nav').querySelector('.ln-ring .v')?.setAttribute('stroke-dashoffset', (RING * Math.min(1, Math.max(0, 1 - (due - now) / whole))).toFixed(2));
      if (!s && asked !== round.due) {
        asked = round.due;
        liveLinks.now();
      }
    } else if (left) write(left, 'soon');
    const old = $('ln-nav').querySelector('[data-ln-ago]');
    if (old && round.checked) write(old, checkAgo(round.checked));
    secs = setTimeout(clock, 1000 - (now % 1000) + 20);
  };
  ['rabbidlab:show', 'visibilitychange'].forEach((t) => document.addEventListener(t, clock));
  const takeRound = (answer) => { round = { checked: answer.checked || null, took: answer.took || 0, due: answer.due || null }; };

  // The states, and the links too when they changed; the server says how soon to ask again.
  let wait = 60;
  const readStates = async () => {
    const answer = await R.get('/api/links/states');
    wait = answer.next || 60;
    return { states: answer.states || {}, revision: answer.revision, round: { checked: answer.checked || null, took: answer.took || 0, due: answer.due || null }, links: answer.revision !== revision ? await R.get('/api/links') : null };
  };
  // Off the Links page only the rail's count and dot are updated, so the dot clears once a link is back. Not polled while the tab is hidden; it catches up when visible.
  const check = async () => {
    clearTimeout(timer);
    if (R.where()[0] === 'links') return; // the page keeps up by itself (below)
    if (!document.hidden) {
      try {
        const got = await readStates();
        states = got.states;
        round = got.round;
        if (got.links && !tools.busy() && !hiding) take(got.links);
        rail();
      } catch {
        // The dot stays as it was.
      }
    }
    if (R.where()[0] !== 'links') timer = setTimeout(check, wait * 1000);
  };
  document.addEventListener('visibilitychange', () => { if (!document.hidden && can('links.view')) check(); });
  // On Links every 10 seconds, or sooner when the server says: drawn only when a state or a link changed.
  const liveLinks = R.live({
    page: () => R.where()[0] === 'links' && can('links.view'),
    hold: () => tools.busy() || refreshing || hiding > 0,
    every: () => Math.min(wait, 10) * 1000,
    read: readStates,
    now: () => ({ states, revision, round, links: null }),
    draw: (got) => {
      states = got.states;
      round = got.round;
      if (got.links && !hiding) {
        take(got.links);
        say('ln-problem', '');
      }
      draw();
    },
    areas: () => [$('ln-list'), $('ln-table')],
  });
  const statesNow = () => (R.where()[0] === 'links' ? liveLinks.now() : check());
  // What the server answers to a read or a change: the links and the groups, both in order, and the check times.
  let taken = false;
  const take = (answer) => {
    links = answer.links;
    groups = answer.groups || [];
    checks = answer.checks || checks;
    hidden = new Set(answer.hidden || []);
    opened = answer.opened || {};
    roleList = answer.roles || roleList;
    if (answer.layout && !looking) {
      view = viewOf(answer.layout.view)[0];
      sizes = answer.layout.sizes || {};
    }
    if (!hidden.size) showHidden = false;
    document.dispatchEvent(new Event('rabbidlab:links')); // Admin portals shows which are in Links (portals.js)
    if (answer.revision != null) revision = answer.revision;
    taken = true;
  };
  const refresh = async () => {
    try {
      take(await R.get('/api/links'));
      say('ln-problem', '');
    } catch (err) {
      revision = -1; // read the links again with the next states that come
      say('ln-problem', err.message);
    }
    draw();
    statesNow();
  };
  R.linksNow = () => (taken ? { links: shownNow(), groups } : null); // once read, without the ones hidden

  // Hide a link from your own page, or show it again. Everyone else still sees it. The page updates at once and the server is told after; if it refuses, the link is put back.
  const hide = async (id, on) => {
    const l = links.find((x) => x.id === id);
    if (!l || hidden.has(id) === on) return;
    if (on) hidden.add(id);
    else hidden.delete(id);
    if (!hidden.size) showHidden = false;
    hiding++;
    draw();
    try {
      const answer = await R.send('/api/links/hide', { id, hidden: on });
      if (--hiding === 0) take(answer); // with more on the way, the last answer has them all
      R.toast(on ? `${l.name} hidden.` : `${l.name} is back in your links.`, on ? 'Only from your links. Everyone else still sees it.' : '',
        on ? { action: { label: 'Undo', run: () => hide(id, false) } } : {});
    } catch (err) {
      hiding--;
      if (on) hidden.delete(id);
      else hidden.add(id);
      R.toast('Could not change the link.', err.message, { tone: 'warn' });
    }
    draw();
  };
  [$('ln-list'), $('ln-table')].forEach((el) => el.addEventListener('click', (e) => {
    const b = e.target.closest('[data-hide]');
    if (b) hide(b.dataset.hide, !hidden.has(b.dataset.hide));
  }));
  $('ln-hidden').addEventListener('click', () => {
    showHidden = !showHidden;
    draw();
  });

  // --- The view: one button on the tab line, opening the seven, each with a small picture of your own links that way ---

  // One of your groups drawn in a view, then made small: the one with the most links, or for Folders the first four.
  const mini = (k) => {
    const mine = shownNow();
    const by = [...groups, ''].map((g) => [g, mine.filter((l) => (l.group || '') === g)]).filter(([, ls]) => ls.length);
    const [g, ls] = by.reduce((a, b) => (b[1].length > a[1].length ? b : a), ['', []]);
    const inner = k === 'folders' ? folders(by.slice(0, 4))
      : k === 'list' ? `<div class="lv-mlist">${mine.slice(0, 9).map((l) => `<div>${face(l, 'lx-ic')}<b>${esc(l.name)}</b><span>${esc(l.description || '')}</span><code>${esc(host(l.url))}</code></div>`).join('')}</div>`
      : `<section class="lgroup"><div class="lhead"><h2>${svg(gicon(g))}${esc(g || NO_GROUP)}<small>${ls.length}</small></h2></div><div class="lv-cards">${ls.slice(0, 8).map(CARDS[k]).join('')}</div></section>`;
    return `<div class="lv-scale lv-${k}">${inner}</div>`;
  };
  // The button and its list are the shared View drop-down (viewmenu.js).
  const { draw: drawPick } = R.viewMenu({ button: $('ln-view'), menu: $('ln-view-menu'), views: () => VIEWS, now: () => view, mini, pick: (k) => setView(k), painted: (menu) => { R.paint(menu); tint(menu); } });

  // The view and the board's sizes go to the server, so they follow this person to any browser. The page has them already.
  const keepLook = async (change) => {
    looking++;
    try {
      const got = await R.send('/api/links/layout', change);
      if (--looking === 0 && (got.view !== view || JSON.stringify(got.sizes) !== JSON.stringify(sizes))) {
        view = got.view;
        sizes = got.sizes || {};
        draw();
      }
    } catch (err) {
      looking--;
      R.toast('Could not keep your layout.', err.message, { tone: 'warn' });
    }
  };
  const setView = (k) => {
    if (k === view) return;
    view = k;
    arranging = null;
    folder = null;
    picks.clear();
    draw();
    R.toast(`${viewOf(k)[1]}.`, 'Your links show this way, kept for you wherever you sign in.');
    keepLook({ view: k });
  };

  // The board: Arrange in a group's heading, then a press on a link changes its size, small, wide, big and small again. Done says it's kept.
  $('ln-list').addEventListener('click', (e) => {
    const a = e.target.closest('[data-arrange]');
    if (a) {
      const g = a.dataset.arrange;
      const done = arranging === g;
      arranging = done ? null : g;
      draw();
      if (done) R.toast(`${g || NO_GROUP} is arranged.`, 'Only for you: everyone arranges their own page.');
      return;
    }
    const b = e.target.closest('[data-size]');
    if (!b) return;
    const id = b.dataset.size;
    const next = { s: 'w', w: 'b', b: 's' }[sizes[id] || 's'];
    if (next === 's') delete sizes[id];
    else sizes[id] = next;
    draw();
    $('ln-list').querySelector(`[data-size="${CSS.escape(id)}"]`)?.focus();
    keepLook({ id, size: next });
  });

  // Big logos: Enter in the search opens the first link it leaves, as in Raycast.
  const searchText = () => $('ln-fbar').querySelector('[data-fb="text"]')?.value.trim() || '';
  $('ln-fbar').addEventListener('keydown', (e) => {
    if (e.key !== 'Enter' || view !== 'logos' || ticking() || !e.target.matches('[data-fb="text"]') || !searchText()) return;
    const l = links.find((x) => x.id === $('ln-list').querySelector('.lv-app.first')?.dataset.id);
    if (!l) return;
    e.preventDefault();
    window.open(l.url, '_blank', 'noopener,noreferrer');
    noteOpen(l);
  });

  // Folders: a folder opens over the page with its links as big logos; outside it, its cross or Escape closes it. It keeps up while open, as the page does.
  const fwin = $('ln-folder');
  const drawFolder = () => {
    if (folder === null || view !== 'folders' || ticking() || ![...groups, ''].includes(folder)) {
      folder = null;
      if (fwin.open) fwin.close();
      return;
    }
    const list = shownList().filter((l) => (l.group || '') === folder);
    const web = list.filter(checked);
    const dn = web.filter((l) => states[l.id]?.down).length;
    const late = web.filter((l) => states[l.id] && !states[l.id].up && !states[l.id].down).length;
    $('ln-folder-ic').innerHTML = svg(gicon(folder));
    $('ln-folder-title').textContent = folder || NO_GROUP;
    $('ln-folder-sub').textContent = `${list.length} ${list.length === 1 ? 'link' : 'links'}${dn ? `, ${dn} down` : late ? `, ${late} not responding` : web.length && web.every((l) => states[l.id]?.up) ? ', all responding' : ''}`;
    $('ln-folder-all').hidden = list.length < 2;
    $('ln-folder-all').dataset.openall = folder;
    $('ln-folder-links').innerHTML = list.length ? `<div class="lv-cards">${list.map(CARDS.logos).join('')}</div>` : '<p class="hint">None of its links match the filter.</p>';
    R.paint($('ln-folder-links'));
    if (!fwin.open) fwin.showModal();
  };
  $('ln-list').addEventListener('click', (e) => {
    const f = e.target.closest('[data-folder]');
    if (!f) return;
    folder = f.dataset.folder;
    drawFolder();
  });
  fwin.addEventListener('close', () => { folder = null; });
  fwin.addEventListener('click', (e) => {
    if (e.target === fwin || e.target.closest('[data-fx]')) return fwin.close();
    const h = e.target.closest('[data-hide]');
    if (h) return hide(h.dataset.hide, !hidden.has(h.dataset.hide));
    const ed = e.target.closest('[data-edit]');
    if (ed) open(links.find((l) => l.id === ed.dataset.edit));
  });

  // Names compared the way people read them: case ignored, esxi2 before esxi10.
  const byName = (a, b) => a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: 'base' });
  // A link dragged to a new position: saves its group's links in the new order. Shown at once, then saved. whole: ids is already the whole group (Sort A to Z), so an active filter doesn't matter.
  const arrange = async (id, to, ids, whole = false) => {
    const l = links.find((x) => x.id === id);
    if (!l) return draw();
    // With a filter on, the page shows only part of the group: the link joins the end of all of it.
    if (!whole && bar().any()) ids = [...links.filter((x) => (x.group || '') === to && x.id !== id).map((x) => x.id), id];
    l.group = to || null;
    links = [...links.filter((x) => !ids.includes(x.id)), ...ids.map((x) => links.find((y) => y.id === x)).filter(Boolean)];
    draw();
    // Each group's links in order, to tell whether the server's answer changes anything on the page.
    const shown = () => JSON.stringify([...groups, ''].map((g) => links.filter((x) => (x.group || '') === g).map((x) => x.id)));
    const was = shown();
    try {
      take(await R.send('/api/links/arrange', { group: to, ids }));
      say('ln-problem', '');
    } catch (err) {
      say('ln-problem', err.message);
    }
    if (shown() !== was) draw(); // drawn once already: again only when the server put things elsewhere
  };
  // Groups: rename in place, drag to reorder, sort, delete (console.js has the tools; Sensors uses them too).
  const tools = R.groupTools($('ln-list'), {
    api: '/api/links/groups',
    thing: 'link',
    problem: 'ln-problem',
    can: () => can('links.edit'),
    names: () => groups,
    order: (names) => { groups = names; },
    count: (name) => links.filter((l) => l.group === name).length,
    // Arrange on the board, and Open all: every link in the group, each in a tab of its own.
    also: (g, n) => (ticking() ? tickAll(g)
      : (view === 'board' && n ? `<button type="button" class="link lv-arr${arranging === g ? ' on' : ''}" data-arrange="${esc(g)}">${arranging === g ? 'Done' : 'Arrange'}</button>` : '')
        + (n > 1 ? `<button type="button" class="link lopen" data-openall="${esc(g)}" title="Open every link in this group, each in a new tab">Open all</button>` : '')),
    places: true, // links keep the order they're dragged into
    move: arrange,
    // Sort: the group's links by name, A to Z or Z to A, saved like a drag.
    sort: (g, dir) => {
      const ids = links.filter((x) => (x.group || '') === g).sort((a, b) => byName(a, b) * (dir === 'za' ? -1 : 1)).map((x) => x.id);
      if (ids.length > 1) arrange(ids[0], g, ids, true);
    },
    // Which way the group is sorted now: 'az', 'za', or '' when it's in an order of its own.
    sorted: (g) => {
      const list = links.filter((x) => (x.group || '') === g);
      if (list.every((x, i) => !i || byName(list[i - 1], x) <= 0)) return 'az';
      return list.every((x, i) => !i || byName(list[i - 1], x) >= 0) ? 'za' : '';
    },
    take,
    draw,
    // A group picked in the Group chip stays picked under its new name.
    renamed: (name, to) => {
      bar().rename('group', name, to);
      draw();
    },
  });
  $('ln-newgroup').addEventListener('click', tools.create);
  // Open all: every link in the group in its own tab. Browsers allow one tab per click until pop-ups are allowed for the site, so blocked ones are kept, with steps to allow them and a button to open the rest.
  let waiting = []; // the addresses the browser stopped
  const openTabs = (urls) => urls.filter((url) => {
    const tab = window.open(url, '_blank');
    if (tab) tab.opener = null;
    return !tab;
  });
  const openAll = (urls, of) => {
    waiting = openTabs(urls);
    urls.filter((u) => !waiting.includes(u)).forEach((u) => noteOpen(linkOfUrl(u)));
    if (!waiting.length) {
      if ($('lopen-dialog').open) $('lopen-dialog').close();
      return;
    }
    $('lopen-title').textContent = `Opened ${of - waiting.length} of ${of} links`;
    $('lopen-site').textContent = $('lopen-site2').textContent = location.origin;
    $('lopen-go').textContent = $('lopen-again').textContent = waiting.length === 1 ? 'Open the last link' : `Open the remaining ${waiting.length}`;
    if (!$('lopen-dialog').open) $('lopen-dialog').showModal();
  };
  // A link opened from here is noted for this person, for their cards' Last opened and Opened this week. The card says so at once; the server's answer follows.
  let openSoon = null; // one redraw for several opens, as Open all makes
  const noteOpen = (l) => {
    if (!l) return;
    opened[l.id] = { last: new Date().toISOString(), week: (opened[l.id]?.week || 0) + 1 };
    R.send(`/api/links/${encodeURIComponent(l.id)}/opened`, {}).then((got) => { opened[l.id] = got; }, () => { /* the next read has it right */ });
    if (view === 'plain' || view === 'folders') return; // they don't say when
    clearTimeout(openSoon);
    openSoon = setTimeout(draw, 300);
  };
  const linkOfUrl = (url) => links.find((l) => { try { return new URL(l.url).href === url; } catch { return false; } });
  // The group's links as the page shows them, as the browser writes their addresses.
  const hrefsOf = (g) => shownList().filter((l) => (l.group || '') === g).map((l) => { try { return new URL(l.url).href; } catch { return l.url; } });
  [$('ln-list'), $('ln-table'), fwin].forEach((el) => {
    ['click', 'auxclick'].forEach((type) => el.addEventListener(type, (e) => {
      const a = e.target.closest('a.lgo, a.lv-go');
      if (a && (type === 'click' || e.button === 1) && !ticking()) noteOpen(links.find((l) => l.id === a.closest('[data-id]')?.dataset.id) || linkOfUrl(a.href));
    }));
    el.addEventListener('click', (e) => {
      const b = e.target.closest('[data-openall]');
      if (!b) return;
      const urls = hrefsOf(b.dataset.openall);
      openAll(urls, urls.length);
    });
  });
  $('lopen-go').addEventListener('click', () => openAll(waiting, waiting.length));
  $('lopen-close').addEventListener('click', () => $('lopen-dialog').close());

  // --- Checks: interval, and how long without an answer before a link shows down. Saved on change. ---
  const EVERY = [[15, '15 seconds'], [30, '30 seconds'], [60, '1 minute'], [300, '5 minutes']];
  const AFTER = [[0, 'Immediately'], [15, '15 seconds'], [30, '30 seconds'], [60, '1 minute'], [300, '5 minutes']];
  // waiting: still being read, so nothing can be changed yet.
  const drawChecks = (waiting = false) => {
    const segs = (items, value) => items.map(([v, text]) => `<button type="button" data-value="${v}" aria-pressed="${v === value}"${waiting ? ' disabled' : ''}>${text}</button>`).join('');
    $('lc-every').innerHTML = segs(EVERY, checks.every);
    $('lc-after').innerHTML = segs(AFTER, checks.downAfter);
    $('lc-known').disabled = waiting;
    $('lc-known').checked = checks.describe !== false;
    $('lc-note').textContent = checks.downAfter
      ? `A link that does not respond turns amber and is retried every few seconds. It is marked down (red) after ${span(checks.downAfter)} without a response, so a single slow response does not count as down.`
      : 'A link is marked down (red) the first time it does not respond, even for a single slow response.';
  };
  const saveChecks = async (change) => {
    try {
      take(await R.send('/api/links/checks', change));
      say('lc-checks-problem', '');
    } catch (err) {
      say('lc-checks-problem', err.message);
    }
    drawChecks();
    check();
  };
  const picked = (e) => e.target.closest('button[data-value]')?.dataset.value;
  $('lc-every').addEventListener('click', (e) => { if (picked(e) != null) saveChecks({ every: Number(picked(e)) }); });
  $('lc-after').addEventListener('click', (e) => { if (picked(e) != null) saveChecks({ downAfter: Number(picked(e)) }); });
  // Turned on, the links here get their descriptions first, under the flask.
  $('lc-known').addEventListener('change', async () => {
    const on = $('lc-known').checked;
    const form = $('lc-form');
    if (on) R.busy(form, 'Adding link descriptions…');
    await saveChecks({ describe: on });
    R.busy(form, '');
    draw();
  });
  // Import: adds an exported file alongside what is here. Refresh: re-reads every web link's site, four at a time, with the flask on each tile (or over the section in Settings > Links). One run at a time.
  let refreshing = false;
  const tileOf = (id) => $('ln-list').querySelector(`:is(.ltile, .lv-card)[data-id="${CSS.escape(id)}"]`);
  const refreshLinks = async (host, note) => {
    if (refreshing) return;
    const onPage = host === $('ln-list');
    // Every link with a web address: the server keeps what was set by hand and brings the rest up to date.
    const todo = links.filter(checked);
    ['lc-refresh-done', 'ln-done'].forEach((id) => say(id, ''));
    if (!todo.length) return say(note, 'No links with a web address to refresh.');
    refreshing = true;
    $('ln-refresh').disabled = true;
    $('ln-refresh').classList.add('turning');
    const got = { icon: 0, description: 0, IP: 0 };
    let done = 0;
    let filled = 0;
    let quiet = 0;
    const progress = (name) => {
      // Once nothing is left to start, it says which it's waiting on.
      const waiting = next >= queue.length && inFlight.size ? ` Waiting for ${[...inFlight].join(', ')}` : '';
      if (onPage) return R.toast(`Refreshing ${done} of ${todo.length}…`, waiting.trim(), { stay: true });
      R.busy(host, `Refreshing ${done} of ${todo.length}`, name ? `${name} · ${count(filled, 'link')} updated` : '');
      const cover = host.querySelector(':scope > .busy-cover');
      if (cover && !cover.querySelector('.ld-bar')) cover.insertAdjacentHTML('beforeend', '<span class="ubar ld-bar"><i></i></span>');
      if (cover) cover.querySelector('.ld-bar i').style.width = `${Math.round((done / todo.length) * 100)}%`;
    };
    // Started top to bottom as the page shows them, four at a time. A slow one only holds its own slot, not the group.
    const queues = [...groups, ''].map((g) => todo.filter((l) => (l.group || '') === g)).filter((q) => q.length);
    const rest = todo.filter((l) => !queues.some((q) => q.includes(l)));
    if (rest.length) queues.push(rest);
    const queue = queues.flat();
    const inFlight = new Set(); // the names being read just now
    let next = 0;
    const work = async () => {
      while (next < queue.length) {
        const l = queue[next++];
        inFlight.add(l.name);
        const card = onPage ? tileOf(l.id) : null;
        if (card) R.busy(card, 'Refreshing');
        let r = null;
        try {
          r = await R.send(`/api/links/${encodeURIComponent(l.id)}/refresh`, {});
          r.changed.forEach((c) => { got[c] += 1; });
          if (r.changed.length) filled++;
          else if (r.problem) quiet++;
        } catch {
          quiet++; // gone, or the server didn't answer: counted with the ones that didn't
        }
        inFlight.delete(l.name);
        done++;
        // The tile and its square show what was found straight away.
        const at = links.findIndex((x) => x.id === l.id);
        if (r?.link && at >= 0) links[at] = r.link;
        const now = onPage ? tileOf(l.id) : null;
        if (now && at >= 0) {
          now.outerHTML = ticking() ? card(links[at]) : CARDS[view === 'folders' ? 'logos' : view](links[at]);
          const fresh = tileOf(l.id);
          R.paint(fresh);
          tint(fresh);
          if (r?.changed.length) fresh.classList.add('lfresh');
        } else if (now) R.busy(now, '');
        progress(l.name);
      }
    };
    progress('');
    await Promise.all(Array.from({ length: Math.min(4, queue.length) }, work));
    if (!onPage) R.busy(host, '');
    refreshing = false;
    $('ln-refresh').disabled = false;
    $('ln-refresh').classList.remove('turning');
    draw(); // each link was taken in as it came back: nothing to read again
    const what = [got.icon && count(got.icon, 'icon'), got.description && count(got.description, 'description'), got.IP && count(got.IP, 'IP')].filter(Boolean);
    // The result in a toast, with the activity log for what changed.
    const list = what.length > 1 ? `${what.slice(0, -1).join(', ')} and ${what[what.length - 1]}` : what[0];
    R.toast(filled ? `Updated ${list} on ${count(filled, 'link')}.` : `Refreshed ${count(todo.length, 'link')}.`,
      [filled ? '' : 'No changes found.', quiet ? `${count(quiet, 'link')} did not respond.` : ''].filter(Boolean).join(' '),
      { tone: quiet ? 'warn' : '', action: filled || quiet ? { label: 'Details', href: '#settings/activity/lab' } : null });
  };
  $('lc-refresh').addEventListener('click', () => refreshLinks($('lc-form'), 'lc-refresh-done'));
  $('ln-refresh').addEventListener('click', () => refreshLinks($('ln-list'), 'ln-done'));
  // The cogwheel's menu shuts once a row in it is picked.
  $('ln-gear-menu').addEventListener('click', (e) => { if (e.target.closest('.am-link')) $('ln-gear-menu').hidePopover(); });
  // Export: the server sends the file to save.
  $('ln-export').addEventListener('click', () => {
    const a = document.createElement('a');
    a.href = '/api/links/export';
    a.download = '';
    a.click();
  });
  $('ln-import').addEventListener('click', () => $('ln-import-file').click());
  $('ln-import-file').addEventListener('change', async () => {
    const f = $('ln-import-file').files[0];
    $('ln-import-file').value = '';
    if (!f) return;
    const form = asList() ? $('ln-card') : $('ln-list');
    R.busy(form, `Importing ${f.name}…`);
    try {
      let data = null;
      try {
        data = JSON.parse(await f.text());
      } catch {
        throw new Error('The file is not a Rabbid Lab Links export.');
      }
      const done = await R.send('/api/links/import', data);
      take(done.now);
      const parts = [done.links || done.groups ? `Imported ${count(done.links, 'link')} and ${count(done.groups, 'group')}.` : 'The file has no new links or groups.',
        done.skipped ? `Skipped ${count(done.skipped, 'link')} that already exist.` : '',
        done.refused ? `Could not read ${count(done.refused, 'link')} from the file.` : '',
        done.checks ? 'Check settings were imported from the file.' : ''];
      R.toast(parts[0], parts.slice(1).filter(Boolean).join(' '));
    } catch (err) {
      R.toast('Could not import the file.', err.message, { tone: 'red' });
    }
    R.busy(form, '');
    draw();
    statesNow();
  });
  // Links settings, from the cogwheel's menu: drawn from a fresh read each time it shows.
  document.addEventListener('rabbidlab:show', async (e) => {
    if (e.detail[0] !== 'settings' || e.detail[1] !== 'links' || !can('links.edit')) return;
    say('lc-checks-problem', '');
    drawChecks(true);
    try {
      take(await R.get('/api/links'));
      drawChecks();
    } catch (err) {
      say('lc-checks-problem', err.message);
    }
  });
  $('ln-list').addEventListener('click', (e) => {
    const b = e.target.closest('[data-addto]');
    if (b) open(null, b.dataset.addto);
  });

  // --- Add or edit one: the form beside a preview tile. A list is read first, then ticked before adding ---

  const NEW_GROUP = ' new'; // the group lists' last choice: no group's name starts with a space
  const full = (url) => (/^[a-z][a-z0-9+.-]*:\/\//i.test(url.trim()) ? url.trim() : `http://${url.trim()}`);
  const addresses = (n) => (n === 1 ? '1 address' : `${n} addresses`);
  let siteIcon = null; // the icon the site serves, kept while another is picked
  let siteFrom = null; // where on the site it came from
  let siteFresh = false; // read from the site while this dialog is open, so the site option needn't read it again
  let uploaded = false; // the icon is a picture of the person's own
  const iconKind = () => (icon === NO_ICON ? 'none' : !icon ? 'letter' : uploaded ? 'upload' : 'site');
  const ICON_SAID = { site: 'From the site', letter: 'First letter', upload: 'Uploaded image', none: 'None' };
  // The preview tile and the four icon choices in a strip below it. None keeps an empty slot so nothing moves.
  const drawIcon = () => {
    const url = $('ln-url').value.trim();
    const name = $('ln-name').value.trim() || (url ? host(full(url)) : '');
    const empty = !url && !name;
    const shown = name || 'Name';
    const k = iconKind();
    const face = k === 'none' ? '<span class="ld-slot"></span>' : k === 'letter' ? `<span class="lic letter" data-color="${colour(shown)}"><b>${letter(shown)}</b></span>`
      : `<span class="lic"><img src="${esc(icon)}" alt=""></span>`;
    const where = !url ? 'address' : ip && ip !== host(full(url)) ? `${ip} · ${host(full(url))}` : host(full(url));
    const pick = (kind, title, inner, off) => `<button type="button" data-icon="${kind}" aria-pressed="${k === kind}" title="${title}"${off ? ' disabled' : ''}>${inner}</button>`;
    $('ln-preview').innerHTML = `<div class="ltiles"><div class="ltile${empty ? ' ld-ghost' : ''}"><div class="lgo">${face}`
      + `<span class="lt"><b>${esc(shown)}</b><span>${esc($('ln-about').value.trim() || (empty ? 'Detail' : ''))}</span><code>${esc(where)}</code></span></div></div></div>`
      + '<div class="ld-strip">'
      + pick('site', siteIcon ? 'Site icon' : 'Get the site icon', siteIcon ? `<span class="ld-face"><img src="${esc(siteIcon)}" alt=""></span>` : `<span class="ld-face up">${svg('globe')}</span>`)
      + pick('letter', 'First letter', `<span class="ld-face letter" data-color="${colour(shown)}">${letter(shown)}</span>`)
      + pick('upload', 'Upload an image', uploaded && icon ? `<span class="ld-face"><img src="${esc(icon)}" alt=""></span>` : `<span class="ld-face up">${svg('upload')}</span>`)
      + pick('none', 'No icon', '<span class="ld-face none"></span>')
      + `<span>Icon: ${ICON_SAID[k]}</span></div>`;
    R.paint($('ln-preview'));
  };
  // Under the address: what reading the site filled in, or why it couldn't, and a way to read it again.
  const foundLine = (ok, text) => {
    $('ln-looking').hidden = !text;
    $('ln-looking').className = `ld-found wide${ok ? '' : ' warn'}`;
    $('ln-looking').innerHTML = text ? `${svg(ok ? 'check' : 'alert')}<span>${esc(text)}</span>${$('ln-url').value.trim() ? '<button type="button" class="link" data-again>Refresh</button>' : ''}` : '';
  };
  const groupOf = (id) => ($(id).value === NEW_GROUP ? $(`${id}-new`).value : $(id).value);
  const pickGroup = (id) => {
    const fresh = $(id).value === NEW_GROUP;
    $(`${id}-new`).hidden = !fresh;
    if (fresh) $(`${id}-new`).focus();
  };
  // The open dialog: Add a link's form or the Edit link card. Each defines where its inputs are, what the flask covers while a site is read, how to redraw, and where the read result is shown.
  const ADD = { dialog: 'link-dialog', url: 'ln-url', name: 'ln-name', about: 'ln-about', save: 'ln-save', problem: 'ln-dproblem',
    area: () => $('link-dialog').querySelector(many ? '.ld-list' : '.ld-grid'), draw: () => drawIcon(), found: (ok, text) => foundLine(ok, text), group: () => groupOf('ln-group') };
  const EDIT = { dialog: 'ledit-dialog', url: 'le-url', name: 'le-name', about: 'le-about', save: 'le-save', problem: 'le-problem',
    area: () => $('le-grid'), draw: () => drawEdit(), found: (ok, text) => say('le-problem', ok ? '' : text), group: () => newGroup ?? editGroup };
  const win = () => (editing ? EDIT : ADD);

  // Visible to: Everyone and a role's take Manage links; Only you takes Add links only you see.
  let who = 'all';
  let whoRoles = new Set();
  const WHO_HINT = {
    all: 'Everyone who can open Links sees it.',
    roles: 'Only people with these roles see it, and people who manage links.',
    me: 'Only you see it, wherever you sign in. The server checks it like any other link, so it shows whether the server can reach it.',
  };
  const whoAllowed = (k) => (k === 'me' ? can('links.own') : can('links.edit') && (k !== 'roles' || roleList.length > 0));
  const whyNotWho = (k) => (k === 'me' ? 'Your roles do not include adding links only you see.' : !can('links.edit') ? 'Your roles do not include managing links.' : 'There are no roles besides Administrator and User.');
  const drawWho = () => {
    $('ln-who').querySelectorAll('[data-who]').forEach((b) => {
      const ok = whoAllowed(b.dataset.who);
      b.setAttribute('aria-pressed', String(b.dataset.who === who));
      b.disabled = !ok;
      if (ok) delete b.dataset.tip;
      else b.dataset.tip = whyNotWho(b.dataset.who);
    });
    $('ln-roles').hidden = who !== 'roles';
    $('ln-roles').innerHTML = roleList.map((r) => `<label class="role-pick" data-color="${esc(r.color)}"><input type="checkbox" value="${esc(r.id)}"${whoRoles.has(r.id) ? ' checked' : ''}><span>${esc(r.name)}</span></label>`).join('');
    $('ln-who-hint').textContent = WHO_HINT[who];
    $('link-dialog').classList.toggle('ld-mine', who === 'me'); // a link only you see has no sensor, so no alerts
    R.paint($('ln-roles'));
  };
  $('ln-who').addEventListener('click', (e) => {
    const b = e.target.closest('[data-who]');
    if (!b || b.disabled) return;
    who = b.dataset.who;
    drawWho();
  });
  $('ln-roles').addEventListener('change', (e) => {
    if (e.target.checked) whoRoles.add(e.target.value);
    else whoRoles.delete(e.target.value);
  });
  const whoBody = () => ({ who, roles: who === 'roles' ? [...whoRoles] : null });

  // A new link is one address with its details, or a list: every address is read first, then the ticked ones are added.
  let many = false;
  let rows = null; // the list as read: { url, f, how, keep } for each address, or null before it's read
  let show = 'all';
  const drawSave = () => {
    const n = listed($('ln-many').value).length;
    $('ln-save').textContent = !many ? 'Add link' : rows ? `Add ${count(rows.filter((r) => r.keep).length, 'link')}` : n ? `Check ${addresses(n)}` : 'Check addresses';
    $('ln-many-count').textContent = many && n ? addresses(n) : '';
  };
  const drawMode = () => {
    $('link-dialog').classList.toggle('many', many);
    $('ln-mode').querySelectorAll('button').forEach((b) => b.setAttribute('aria-pressed', (b.dataset.mode === 'many') === many));
    $('ln-dlead').textContent = many
      ? 'Paste the addresses, one per line or separated by commas. Each site is checked, then you select the ones to add.'
      : 'Paste the address. The name, icon and detail are filled in from the site.';
    drawSave();
  };
  // The addresses in a pasted list: split at line ends, commas and semicolons, quotes dropped, each one once.
  const same = (url) => String(url).trim().replace(/^[a-z][a-z0-9+.-]*:\/\//i, '').replace(/\/+$/, '').toLowerCase();
  const listed = (text) => {
    const seen = new Set();
    return String(text).split(/[\r\n,;]+/).map((a) => a.trim().replace(/^["'<]+|["'>]+$/g, '').trim()).filter((a) => a && !seen.has(same(a)) && seen.add(same(a)));
  };
  const READ_AS = { ok: ['Found', 'ok'], none: ['No response', 'warn'], dup: ['Already added', 'muted'] };
  // What the list turned out to be: filters by what each one said, and a tick on each to add it or leave it out.
  const drawFound = () => {
    $('ln-found-head').hidden = $('ln-found').hidden = !rows;
    if (!rows) return;
    const n = (h) => rows.filter((r) => r.how === h).length;
    if (show !== 'all' && !n(show)) show = 'all';
    const shown = rows.map((r, i) => [r, i]).filter(([r]) => show === 'all' || r.how === show);
    const chips = [['all', 'All', rows.length], ['ok', 'Found', n('ok')], ['none', 'No response', n('none')], ['dup', 'Already added', n('dup')]].filter(([k, , c]) => k === 'all' || c);
    $('ln-found').innerHTML = `<div class="seg sn-seg ld-chips">${chips.map(([k, label, c]) => `<button type="button" data-show="${k}" aria-pressed="${show === k}">${label}<small>${c}</small></button>`).join('')}</div>`
      + `<div class="table ld-scroll"><div class="tr ld-lr th"><span><input type="checkbox" data-all aria-label="Select all"${shown.every(([r]) => r.keep) ? ' checked' : ''}></span>`
      + '<span></span><span>Link</span><span>Address</span><span>Result</span></div>'
      + shown.map(([r, i]) => {
        const name = r.f?.name || host(full(r.url));
        const pic = r.f?.icon ? `<span class="lic"><img src="${esc(r.f.icon)}" alt=""></span>` : `<span class="lic letter" data-color="${colour(name)}"><b>${letter(name)}</b></span>`;
        const about = r.how === 'dup' ? 'Skipped (duplicate)' : r.how === 'none' ? 'Added with the address only' : r.f?.description || '';
        const where = r.f?.address && r.f.address !== host(full(r.url)) ? `${r.f.address} · ${host(full(r.url))}` : host(full(r.url));
        return `<div class="tr ld-lr"><span><input type="checkbox" data-row="${i}"${r.keep ? ' checked' : ''} aria-label="Add ${esc(name)}"></span>${pic}`
          + `<span><b>${esc(name)}</b><small>${esc(about)}</small></span><span><code>${esc(where)}</code></span><span class="ld-how ${READ_AS[r.how][1]}">${READ_AS[r.how][0]}</span></div>`;
      }).join('') + '</div>'
      + `<p class="hint">${rows.filter((r) => r.keep).length} of ${rows.length} selected. Clear any you do not want to add.</p>`;
    R.paint($('ln-found'));
  };
  // The flask covers what's being worked on while it reads, with how far along it is.
  const reading = (text, detail, part) => {
    const area = win().area();
    R.busy(area, text, detail);
    const cover = area.querySelector(':scope > .busy-cover');
    if (cover && part != null) {
      if (!cover.querySelector('.ld-bar')) cover.insertAdjacentHTML('beforeend', '<span class="ubar ld-bar"><i></i></span>');
      cover.querySelector('.ld-bar i').style.width = `${Math.round(part * 100)}%`;
    }
    $(win().save).disabled = !!text;
  };
  // Every address is read like a single one, six at a time. Ones already on Links are left unticked.
  const readMany = async () => {
    const all = listed($('ln-many').value);
    say('ln-dproblem', '');
    if (!all.length) return say('ln-dproblem', 'Paste at least one address.');
    const have = new Set(links.map((l) => same(l.url)));
    const run = ++lookRun;
    rows = all.map((url) => ({ url, f: null, how: have.has(same(url)) ? 'dup' : 'new', keep: !have.has(same(url)) }));
    const todo = rows.filter((r) => r.how === 'new');
    const tally = () => `${rows.filter((r) => r.how === 'ok').length} found · ${rows.filter((r) => r.how === 'none').length} no response · ${rows.filter((r) => r.how === 'dup').length} already added`;
    let next = 0;
    let done = 0;
    const read = async () => {
      while (next < todo.length && run === lookRun) {
        const r = todo[next++];
        try {
          r.f = await R.send('/api/links/look', { url: r.url });
        } catch {
          r.f = null; // added with its address for a name
        }
        r.how = r.f && !r.f.problem ? 'ok' : 'none';
        done++;
        if (run === lookRun) reading(`Checking ${done} of ${todo.length}`, tally(), done / todo.length);
      }
    };
    if (todo.length) reading(`Checking 0 of ${todo.length}`, tally(), 0);
    await Promise.all(Array.from({ length: Math.min(6, todo.length) }, read));
    if (run !== lookRun) return;
    reading('');
    show = 'all';
    drawFound();
    drawSave();
  };
  // The ticked ones are added in the order given; any that don't go in stay ticked, with why.
  const addMany = async () => {
    const keep = rows.filter((r) => r.keep);
    say('ln-dproblem', '');
    if (!keep.length) return say('ln-dproblem', 'Select at least one link to add.');
    const group = groupOf('ln-many-group');
    const run = ++lookRun;
    const failed = [];
    for (let i = 0; i < keep.length && run === lookRun; i++) {
      const r = keep[i];
      const f = r.f || {};
      reading(`Adding ${i + 1} of ${keep.length}`, '', (i + 1) / keep.length);
      try {
        await R.send('/api/links', { url: r.url, name: (f.name || '').slice(0, 60), group, description: (f.description || '').slice(0, 200), address: (f.address || '').slice(0, 100), icon: f.icon || null, iconFrom: f.iconFrom || null, ...whoBody() });
        Object.assign(r, { keep: false, how: 'dup' });
      } catch (err) {
        failed.push([r, err.message]);
      }
    }
    if (run !== lookRun) return refresh();
    reading('');
    if (!failed.length) {
      $('link-dialog').close();
      return refresh();
    }
    const added = keep.length - failed.length;
    say('ln-dproblem', `${added ? `Added ${added}. ` : ''}${failed.length === 1 ? `Could not add ${host(full(failed[0][0].url))}` : `Could not add ${failed.length} links`}: ${failed[0][1]}`);
    drawFound();
    drawSave();
    refresh();
  };
  $('ln-mode').addEventListener('click', (e) => {
    const b = e.target.closest('[data-mode]');
    if (!b) return;
    many = b.dataset.mode === 'many';
    say('ln-dproblem', '');
    drawMode();
    drawFound();
    (many ? $('ln-many') : $('ln-url')).focus();
  });
  $('ln-many').addEventListener('input', () => {
    // A changed list is read again before anything is added.
    if (rows) {
      rows = null;
      lookRun++;
      drawFound();
    }
    drawSave();
  });
  $('ln-found').addEventListener('click', (e) => {
    const b = e.target.closest('[data-show]');
    if (!b) return;
    show = show === b.dataset.show ? 'all' : b.dataset.show;
    drawFound();
  });
  $('ln-found').addEventListener('change', (e) => {
    if (e.target.dataset.row !== undefined) rows[Number(e.target.dataset.row)].keep = e.target.checked;
    else if (e.target.dataset.all !== undefined) rows.forEach((r) => { if (show === 'all' || r.how === show) r.keep = e.target.checked; });
    drawFound();
    drawSave();
  });
  // Several addresses pasted into the one address box go to the list instead.
  $('ln-url').addEventListener('paste', (e) => {
    const text = e.clipboardData?.getData('text') || '';
    const parts = listed(text);
    if ($('ln-url').value.trim() || parts.length < 2 || !(/[\r\n]/.test(text.trim()) || parts.every((p) => /[.:]/.test(p)))) return;
    e.preventDefault();
    many = true;
    rows = null;
    $('ln-many').value = parts.join('\n');
    drawMode();
    drawFound();
    $('ln-many').focus();
  });
  // Closing a window stops a read that's still under way.
  $('link-dialog').addEventListener('close', () => { lookRun++; });
  // What both windows start from: the link's icon, its IP and who sees it, or a new link's.
  const begin = (l) => {
    editing = l;
    looked = null;
    lookedUrl = '';
    lookRun++;
    many = false;
    reading('');
    icon = l?.icon || null;
    uploaded = l?.iconFrom === 'own';
    siteIcon = !uploaded && l?.icon && l.icon !== NO_ICON ? l.icon : null;
    siteFrom = l?.iconFrom || null;
    siteFresh = false;
    ip = l?.address || '';
    who = l ? whoOf(l) : can('links.edit') ? 'all' : 'me';
    whoRoles = new Set(l?.roles || []);
  };
  // Editing opens the link's card. A new link opens Add a link, in the group asked for or the one being viewed.
  const open = (l, into) => {
    if (l) return openEdit(l);
    begin(null);
    rows = null;
    show = 'all';
    $('ln-many').value = '';
    $('ln-url').value = '';
    $('ln-name').value = '';
    $('ln-about').value = '';
    // Groups are everyone's: only someone who manages links makes a new one.
    const options = '<option value="">No group</option>' + groups.map((g) => `<option value="${esc(g)}">${esc(g)}</option>`).join('') + (can('links.edit') ? `<option value="${NEW_GROUP}">New group…</option>` : '');
    const start = into ?? oneGroup();
    for (const id of ['ln-group', 'ln-many-group']) {
      $(id).innerHTML = options;
      $(id).value = start;
      $(`${id}-new`).value = '';
      pickGroup(id);
    }
    drawWho();
    say('ln-dproblem', '');
    foundLine(true, '');
    drawMode();
    drawFound();
    drawIcon();
    R.watchLink?.open(); // Alert when it's down: sensors.js fills it in
    $('link-dialog').showModal();
    $('ln-url').focus();
  };
  // Reads the site; fills the empty fields, or all of them when asked to.
  const look = async (all) => {
    const f = win();
    const url = $(f.url).value.trim();
    // Pasting an address and then leaving the box both ask: the second time there's nothing new to read.
    if (!url || (!all && url === lookedUrl)) return;
    lookedUrl = url;
    const run = ++lookRun;
    say(f.problem, '');
    reading(`Checking ${host(full(url))}…`);
    // Long enough to see, so a fast answer isn't a flicker.
    const seen = new Promise((done) => setTimeout(done, 600));
    let answer = null;
    let problem = '';
    try {
      answer = await R.send('/api/links/look', { url });
    } catch (err) {
      problem = err.message;
    }
    await seen;
    if (run !== lookRun) return;
    reading('');
    if (answer) {
      looked = answer;
      // A site that could not be read never replaces what is in a box: its answer only has the address to offer.
      const fill = (id, value) => { if (value && ((all && !looked.problem) || !$(id).value.trim())) $(id).value = value; };
      fill(f.name, looked.name);
      fill(f.about, looked.description);
      if (looked.address) ip = looked.address;
      if (looked.icon) {
        siteIcon = looked.icon;
        siteFrom = looked.iconFrom || null;
        siteFresh = true;
      }
      if (looked.icon && (all || !icon)) {
        icon = looked.icon;
        uploaded = false;
      }
      const got = [looked.name && 'name', looked.description && 'detail', looked.icon && 'icon', looked.address && 'IP'].filter(Boolean);
      const said = got.length > 1 ? `${got.slice(0, -1).join(', ')} and ${got[got.length - 1]}` : got[0];
      f.found(!looked.problem, looked.problem || (said ? `Filled in the ${said} from ${host(full(url))}.` : `${host(full(url))} did not provide a name or details. Enter them manually.`));
    } else {
      f.found(false, problem);
    }
    f.draw();
  };
  // Fetches just the site's icon, for the site option before the site has been read. Name and detail are left alone.
  const pullIcon = async () => {
    const f = win();
    const url = $(f.url).value.trim();
    if (!url) {
      f.found(false, 'Paste the address first to get the site icon.');
      return $(f.url).focus();
    }
    const run = ++lookRun;
    say(f.problem, '');
    reading(`Getting the icon from ${host(full(url))}…`);
    let got = null;
    try {
      got = await R.send('/api/links/look', { url });
    } catch {
      // Said below.
    }
    if (run !== lookRun) return;
    reading('');
    if (got?.icon) {
      siteIcon = got.icon;
      siteFrom = got.iconFrom || null;
      siteFresh = true;
      icon = got.icon;
      uploaded = false;
      f.found(true, `Icon retrieved from ${host(full(url))}.`);
    } else {
      f.found(false, `No icon found on ${host(full(url))}. Upload an image instead.`);
    }
    f.draw();
  };
  // An icon chosen, in either dialog. Upload opens the file picker. The site's icon is fetched first if not yet read here, so it is what the site serves now, not what was saved.
  const pickIcon = (kind, file) => {
    if (kind === 'upload') return $(file).click();
    if (kind === 'site' && !siteFresh) return pullIcon();
    uploaded = false;
    icon = { site: siteIcon, letter: null, none: NO_ICON }[kind];
    return win().draw();
  };
  $('ln-add').addEventListener('click', () => open(null));
  $('ln-add-first').addEventListener('click', () => open(null));
  // The arrow beside Add a link: one link, a list, or portals from the catalogue (portals.js).
  $('ln-add-more').addEventListener('click', () => R.actions.open($('ln-add-pair'), {
    items: [{ act: 'one', label: 'Add a link' }, { act: 'many', label: 'Bulk add' }, '-', { act: 'cat', label: 'Add from the catalogue' }],
    pick: (act) => {
      if (act === 'cat') return R.portals?.add();
      open(null);
      if (act === 'many') {
        many = true;
        drawMode();
        drawFound();
        $('ln-many').focus();
      }
    },
  }));
  // For portals.js: the links and groups as loaded, whether this person can add, and a reload after a change.
  R.links = {
    now: () => ({ links, groups, roles: roleList }),
    take: (answer) => { take(answer); draw(); },
    refresh: () => refresh(),
    open: (l) => open(l),
    // For Overview: this person's links with how each answers, once read; and that one was opened from there.
    answers: () => (taken ? shownNow().map((l) => ({ id: l.id, name: l.name, url: l.url, host: host(l.url), face: l.icon === NO_ICON ? `<i>${svg('link')}</i>` : face(l, 'hm-logo'), tone: toneOf(l), ms: states[l.id]?.ms, last: opened[l.id]?.last })) : null),
    noted: (id) => noteOpen(links.find((l) => l.id === id)),
  };
  $('ln-group').addEventListener('change', () => pickGroup('ln-group'));
  $('ln-many-group').addEventListener('change', () => pickGroup('ln-many-group'));
  [$('ln-list'), $('ln-table')].forEach((el) => el.addEventListener('click', (e) => {
    const b = e.target.closest('[data-edit]');
    if (b) open(links.find((l) => l.id === b.dataset.edit));
  }));
  $('ln-url').addEventListener('change', () => look(false));
  $('ln-url').addEventListener('paste', () => setTimeout(() => { if (!many) look(false); }, 0));
  $('ln-looking').addEventListener('click', (e) => { if (e.target.closest('[data-again]')) look(true); });
  ['ln-url', 'ln-name', 'ln-about'].forEach((id) => $(id).addEventListener('input', drawIcon));
  $('ln-preview').addEventListener('click', (e) => {
    const b = e.target.closest('[data-icon]');
    if (b && !b.disabled) pickIcon(b.dataset.icon, 'ln-icon-file');
  });
  // An uploaded picture, made small: 128 pixels across at most, as a PNG (SVGs as they are).
  ['ln-icon-file', 'le-icon-file'].forEach((id) => $(id).addEventListener('change', () => {
    const f = $(id).files[0];
    $(id).value = '';
    if (!f || !f.type.startsWith('image/')) return;
    const reader = new FileReader();
    const use = (picture) => {
      icon = picture;
      uploaded = true;
      win().draw();
    };
    reader.onload = () => {
      if (f.type === 'image/svg+xml' && reader.result.length < 150000) return use(reader.result);
      const img = new Image();
      img.onload = () => {
        const scale = Math.min(1, 128 / Math.max(img.width, img.height));
        const c = document.createElement('canvas');
        c.width = Math.max(1, Math.round(img.width * scale));
        c.height = Math.max(1, Math.round(img.height * scale));
        c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
        use(c.toDataURL('image/png'));
      };
      img.onerror = () => say(win().problem, 'Could not read the image file.');
      img.src = reader.result;
    };
    reader.readAsDataURL(f);
  }));
  // Developer tools (Dev): test addresses, read as a site that answers or one that doesn't. What is added with them disappears after 30 seconds.
  const testAddress = (how, n) => `https://${how}-${String(n).padStart(2, '0')}.rabbidlab.test`;
  $('ln-dev').addEventListener('click', (e) => {
    const b = e.target.closest('[data-fill]');
    if (!b) return;
    const kind = b.dataset.fill;
    if (kind === 'up' || kind === 'down') {
      $('ln-url').value = testAddress(kind, 1 + Math.floor(Math.random() * 99));
      $('ln-name').value = '';
      $('ln-about').value = '';
      icon = null;
      drawIcon();
      return look(true);
    }
    // A list: every ninth one doesn't answer, and the first link already on Links is in it too.
    const n = Number(kind);
    const lines = Array.from({ length: n }, (_, i) => testAddress(i % 9 === 8 ? 'down' : 'up', i + 1));
    if (links[0]) lines.splice(Math.min(2, lines.length), 0, links[0].url);
    $('ln-many').value = lines.join('\n');
    rows = null;
    drawFound();
    drawSave();
  });
  $('ln-cancel').addEventListener('click', () => $('link-dialog').close());
  // One link saved, from either window: a new one, or the one being changed.
  const saveOne = async () => {
    const f = win();
    let made = false;
    R.doing($(f.save), 'Saving');
    // A new alert type beside the link is made first; the link then uses it.
    if (making) {
      say('le-make-problem', '');
      try {
        Object.assign(watch, { on: true, type: await R.alertTypes.make(making) });
        made = true;
      } catch (err) {
        say('le-make-problem', err.message);
        $('le-make-name').focus();
        return R.doing($(f.save));
      }
    }
    const body = { url: $(f.url).value, name: $(f.name).value, group: f.group(), description: $(f.about).value, address: ip, icon,
      iconFrom: uploaded ? 'own' : icon && icon !== NO_ICON && icon === siteIcon ? siteFrom : null, watch: who === 'me' ? undefined : R.watchLink?.form() ?? undefined, ...whoBody() };
    try {
      await R.send(editing ? `/api/links/${encodeURIComponent(editing.id)}` : '/api/links', body);
      if (editing) keepFigs(figDraft); // the figures on the card in Edit are every card's
      $(f.dialog).close();
      refresh();
    } catch (err) {
      say(f.problem, err.message);
      if (made) await R.watchLink.again().catch(() => {}).then(closeMake);
    } finally {
      R.doing($(f.save));
    }
    return null;
  };
  $('ln-save').addEventListener('click', () => (!many ? saveOne() : rows ? addMany() : readMany()));

  // --- Edit: the icon opens its list; Group, Visible to and Alerts are drop-downs (R.picker.choose), and New alert type… opens beside the link ---

  let editGroup = ''; // the group picked for the link
  let newGroup = null; // the name typed once New group… is picked and Group is its box; null while it is the list
  let watch = null; // the link's alert, { on, type }: what was known as the window opened, then as read. Null when this person can't watch links
  let watchRead = ''; // 'yes' once it is read again, so it can be changed and is sent; 'no' when that read failed
  let making = null; // the new alert type being filled in beside the link, or null
  let faceNow = ''; // what the icon shows, so typing a name doesn't draw a picture again
  let figDraft = []; // the figures on big links as changed here: every big link's once saved
  let figAt = null; // the figure whose list is open: its place, or 'add'
  let figsNow = ''; // what the figures show, so they're drawn again only when that changes and an open list keeps its box
  // The card's figures, as the page will show them: each a button for its list, and Add a figure while there are fewer than four.
  const drawFigs = (seeing) => {
    const more = figDraft.length < MOST_FIGS;
    const html = `<span class="lfigs" data-n="${figDraft.length + (more ? 1 : 0)}">${figDraft.map((k, i) => {
      const [v, label, tone] = figure(k, editing, k === 'who' ? seeing : null);
      return `<button type="button" class="lfig${tone ? ` ${tone}` : ''}" data-le-fig="${i}" aria-haspopup="listbox" aria-expanded="false" data-tip="Change it or take it off"><b>${esc(v)}</b><small>${label}</small></button>`;
    }).join('')}${more ? `<button type="button" class="lfig ladd" data-le-fig="add" aria-haspopup="listbox" aria-expanded="false">${svg('plus')}<small>Add a figure</small></button>` : ''}</span>`;
    if (html === figsNow) return;
    figsNow = html;
    $('le-figs').innerHTML = html;
  };
  const NO_ALERT = 'none';
  const NEW_TYPE = ' new'; // the alert list's first line: no alert type's id starts with a space
  const typeName = (id) => R.watchLink.types().find((t) => t.id === id)?.name || '';
  const groupField = () => (newGroup === null ? `<span id="le-group-l">Group</span><button type="button" class="le-pick" data-le="group" aria-labelledby="le-group-l le-group-v" aria-haspopup="listbox" aria-expanded="false"><b id="le-group-v"></b>${svg('chevron-down')}</button>`
    : '<label for="le-group-new">New group</label><div class="le-with"><input id="le-group-new" maxlength="40" placeholder="Group name" autocomplete="off">'
      + `<button type="button" class="le-ib" data-le-back aria-label="Choose a group instead" data-tip="Choose a group instead">${svg('x')}</button></div>`);
  // How the link is, under its name: kept up while the window is open.
  const drawUp = () => {
    if (!editing || !$('ledit-dialog').open) return;
    const s = states[editing.id];
    const tone = toneOf(editing);
    write($('le-state'), tone === 'up' ? `Up, answered in ${s.ms} ms` : tone === 'none' ? 'Not checked' : tone === 'wait' ? 'Checking…' : addr(editing));
    $('le-state').classList.toggle('bad', tone === 'down');
  };
  // What the window says now. A drop-down is changed in place, so a list that is open keeps its box.
  const drawEdit = () => {
    const url = $('le-url').value.trim();
    const name = $('le-name').value.trim();
    const shown = name || (url ? host(full(url)) : '') || 'Name';
    const k = iconKind();
    const seen = k === 'none' ? '<span class="lic none"></span>' : k === 'letter' ? `<span class="lic letter" data-color="${colour(shown)}"><b>${letter(shown)}</b></span>` : `<span class="lic"><img src="${esc(icon)}" alt=""></span>`;
    $('le-title').textContent = `Edit ${name || 'link'}`;
    if (seen !== faceNow) {
      faceNow = seen;
      $('le-face').innerHTML = `${seen}<i>${svg('edit')}</i>`;
      R.paint($('le-face'));
    }
    const put = (key, said, off = false, tip = '') => {
      const b = $('le-grid').querySelector(`button[data-le="${key}"]`);
      if (!b) return;
      b.querySelector('b').textContent = said;
      b.disabled = off;
      if (tip) b.dataset.tip = tip;
      else delete b.dataset.tip;
    };
    // A long group name or several roles are truncated; the hint has the full text (tips.js shows it only then).
    const seeing = who === 'roles' ? [...whoRoles].map(roleName).join(', ') : who === 'me' ? 'Only you' : 'Everyone';
    put('group', editGroup || 'No group', false, editGroup);
    put('who', seeing, false, seeing);
    drawFigs(seeing);
    $('le-said').hidden = !watch;
    if (!watch) return;
    // A link only you see has no sensor, and only a web address can be checked.
    const mine = who === 'me';
    const web = R.watchLink.web(url);
    if (watchRead === 'yes' && !web) watch.on = false;
    if (making && (mine || !web)) closeMake();
    const type = !mine && web && watch.on ? typeName(watch.type) : '';
    const why = mine ? 'A link only you see cannot have alerts, because alerts are shared.' : !web ? 'Only web addresses (http:// or https://) can be checked.' : watchRead === 'no' ? 'The sensors could not be read. The alerts stay as they are.' : '';
    put('type', making ? 'New alert type' : type ? `On, ${type}` : 'Off', mine || !web || watchRead !== 'yes', type && !making ? `On, ${type}` : '');
    $('le-said').textContent = why || (making ? 'Checked every minute, with the new alert type.' : type ? `Checked every minute. ${R.watchLink.words(watch.type)}`
      : 'Nobody is told when it goes down. Links still shows whether it is up.');
  };
  // The groups and the box for a new group's name take each other's place.
  const drawGroup = () => {
    $('le-group-at').innerHTML = groupField();
    drawEdit();
    $('le-group-at').querySelector(newGroup === null ? '[data-le]' : 'input').focus();
  };
  // A new alert type, beside the link in the same window: Save makes it and the link uses it.
  const openMake = () => {
    const usual = R.watchLink.types().find((t) => t.id === R.watchLink.start());
    making = { name: '', after: 5, again: 0, back: true, to: [...(usual?.to || [])] };
    const side = $('le-side');
    const list = (key, label, lines) => `<label class="le-f"><span>${label}</span><select data-make="${key}">${lines.map(([v, t]) => `<option value="${v}"${v === Number(making[key]) ? ' selected' : ''}>${t}</option>`).join('')}</select></label>`;
    side.innerHTML = `${R.backLink('the link', 'data-le-unmake')}<h3>New alert type</h3>`
      + '<label class="le-f"><span>Name</span><input id="le-make-name" data-make="name" maxlength="40" placeholder="Such as Critical or Office hours" autocomplete="off" spellcheck="false" data-1p-ignore data-lpignore="true" data-bwignore></label>'
      + list('after', 'Alert after down for', R.alertTypes.after) + list('again', 'Reminders', R.alertTypes.again)
      + `<div class="le-f"><span>Send to</span><div class="np" id="le-make-to"></div></div>${list('back', 'Recovery alert', [[1, 'Yes, when it is back up'], [0, 'No']])}`
      + '<p class="le-said" id="le-make-said"></p><p class="hint problem" id="le-make-problem" role="alert" hidden></p>';
    const said = () => { $('le-make-said').textContent = R.watchLink.says(making); };
    R.notes.pick($('le-make-to'), making.to, said);
    side.oninput = (e) => {
      const key = e.target.dataset.make;
      if (!key) return;
      making[key] = key === 'name' ? e.target.value : key === 'back' ? e.target.value === '1' : Number(e.target.value);
      if (key === 'name') say('le-make-problem', '');
      said();
    };
    said();
    side.hidden = false;
    $('ledit-dialog').classList.add('le-making');
    drawEdit();
    $('le-make-name').focus();
  };
  // Back to the link: the alert chosen before is still chosen.
  const closeMake = () => {
    if (!making) return;
    making = null;
    $('le-side').hidden = true;
    $('le-side').innerHTML = '';
    $('ledit-dialog').classList.remove('le-making');
    drawEdit();
  };
  // The lists. Visible to is one list: Everyone, Only you, then roles to tick. Ticking a role makes it "people with a role".
  const LISTS = {
    icon: {
      items: () => [['site', siteIcon ? 'Site icon' : 'Get the site icon'], ['letter', 'First letter'], ['upload', 'Upload an image'], ['none', 'No icon']].map(([key, label]) => ({ key, label, on: key === iconKind() })),
      pick: (k) => pickIcon(k, 'le-icon-file'),
    },
    group: {
      // Groups are everyone's: only someone who manages links makes a new one.
      items: () => [...(can('links.edit') ? [{ key: NEW_GROUP, add: 'New group…' }] : []), { key: '', label: 'No group', on: !editGroup }, ...groups.map((g) => ({ key: g, label: g, on: g === editGroup }))],
      pick: (k) => {
        if (k === NEW_GROUP) {
          newGroup = '';
          return drawGroup();
        }
        editGroup = k;
        return drawEdit();
      },
    },
    who: {
      items: () => {
        const one = (key, label) => ({ key, label, on: who === key, off: !whoAllowed(key), tip: whoAllowed(key) ? '' : whyNotWho(key) });
        return [one('all', 'Everyone'), one('me', 'Only you'), ...(roleList.length ? [{ head: 'People with a role' }] : []),
          ...roleList.map((r) => ({ key: `role:${r.id}`, label: r.name, tick: true, on: who === 'roles' && whoRoles.has(r.id), off: !whoAllowed('roles'), tip: whoAllowed('roles') ? '' : whyNotWho('roles') }))];
      },
      pick: (k) => {
        if (k.startsWith('role:')) {
          // The last role stays ticked: Everyone or Only you is how it stops being for roles.
          const had = who === 'roles' ? whoRoles : new Set();
          const next = roleList.map((r) => r.id).filter((id) => (id === k.slice(5)) !== had.has(id));
          if (!next.length) return;
          whoRoles = new Set(next);
        }
        who = k.startsWith('role:') ? 'roles' : k;
        drawEdit();
      },
    },
    // A figure's list: what goes in its place (one already on the card swaps with it), or Take it off. Add a figure's list is the ones not on it.
    fig: {
      items: () => {
        const cur = figAt === 'add' ? null : figDraft[figAt];
        return [...FIGS.map(([key, label]) => ({ key, label, on: key === cur, off: figAt === 'add' && figDraft.includes(key), tip: figAt === 'add' && figDraft.includes(key) ? 'On the card already' : '' })),
          ...(figAt === 'add' ? [] : [{ key: 'off', label: 'Remove' }])];
      },
      pick: (k) => {
        const next = [...figDraft];
        const there = next.indexOf(k);
        if (k === 'off') next.splice(figAt, 1);
        else if (figAt === 'add') next.push(k);
        else if (there >= 0) [next[there], next[figAt]] = [next[figAt], next[there]];
        else next[figAt] = k;
        figDraft = next;
        drawEdit();
      },
    },
    type: {
      items: () => {
        const now = making ? NEW_TYPE : watch.on && typeName(watch.type) ? watch.type : NO_ALERT;
        return [...(can('sensors.alerts') ? [{ key: NEW_TYPE, add: 'New alert type…' }] : []), { key: NO_ALERT, label: 'Off', on: now === NO_ALERT }, ...R.watchLink.types().map((t) => ({ key: t.id, label: `On, ${t.name}`, on: t.id === now }))];
      },
      pick: (k) => {
        if (k === NEW_TYPE) return making ? $('le-make-name').focus() : openMake();
        watch.on = k !== NO_ALERT;
        if (watch.on) watch.type = k;
        return making ? closeMake() : drawEdit();
      },
    },
  };
  const openEdit = (l) => {
    begin(l);
    $('le-url').value = l.url || '';
    $('le-name').value = l.name || '';
    $('le-about').value = l.description || '';
    editGroup = l.group || '';
    newGroup = null;
    watch = R.watchLink?.known(l) || null;
    watchRead = '';
    faceNow = '';
    figDraft = [...figures];
    figsNow = '';
    $('le-group-at').innerHTML = groupField();
    $('le-type-at').hidden = !watch;
    $('le-figs-at').hidden = !(view === 'board' && sizes[l.id] === 'b'); // only a big link shows them
    $('le-delete').hidden = !(changes(l) || l.owner);
    say('le-problem', '');
    drawEdit();
    $('ledit-dialog').showModal();
    drawUp();
    $('le-name').focus();
    // Its alert is read again before it can be changed: what was known shows until then.
    R.watchLink?.read(l).then((w) => {
      if (editing !== l || !$('ledit-dialog').open || !watch) return;
      watch = w || watch;
      watchRead = w ? 'yes' : 'no';
      drawEdit();
    });
  };
  $('ledit-dialog').addEventListener('close', () => {
    lookRun++;
    R.picker.close();
    closeMake();
  });
  // Escape goes back from the new alert type first.
  $('ledit-dialog').addEventListener('cancel', (e) => {
    if (!making || e.target !== $('ledit-dialog')) return;
    e.preventDefault();
    leaveMake();
  });
  const leaveMake = () => {
    closeMake();
    $('le-grid').querySelector('[data-le="type"]').focus();
  };
  $('le-side').addEventListener('click', (e) => { if (e.target.closest('[data-le-unmake]')) leaveMake(); });
  $('le-face').addEventListener('click', () => R.picker.choose($('le-face'), { key: 'le-icon', ...LISTS.icon }));
  $('le-grid').addEventListener('click', (e) => {
    if (e.target.closest('[data-le-back]')) {
      newGroup = null;
      return drawGroup();
    }
    const b = e.target.closest('button[data-le]');
    if (b) R.picker.choose(b, { key: `le-${b.dataset.le}`, ...LISTS[b.dataset.le] });
  });
  $('le-figs').addEventListener('click', (e) => {
    const b = e.target.closest('[data-le-fig]');
    if (!b) return;
    figAt = b.dataset.leFig === 'add' ? 'add' : Number(b.dataset.leFig);
    R.picker.choose(b, { key: `le-fig-${figAt}`, ...LISTS.fig });
  });
  $('le-grid').addEventListener('input', (e) => { if (e.target.id === 'le-group-new') newGroup = e.target.value; });
  // Escape in the new group's box goes back to the groups, not out of the window.
  $('le-grid').addEventListener('keydown', (e) => {
    if (e.key !== 'Escape' || e.target.id !== 'le-group-new') return;
    e.preventDefault();
    newGroup = null;
    drawGroup();
  });
  ['le-url', 'le-name'].forEach((id) => $(id).addEventListener('input', drawEdit));
  // A link moved to another machine: its IP is looked up again, and what was typed stays.
  $('le-url').addEventListener('change', () => {
    if (host(full($('le-url').value)) === host(editing.url)) return;
    ip = '';
    look(false);
  });
  $('le-again').addEventListener('click', () => look(true));

  $('le-cancel').addEventListener('click', () => $('ledit-dialog').close());
  $('le-save').addEventListener('click', saveOne);
  $('le-delete').addEventListener('click', () => {
    const gone = editing;
    R.sure(`Delete ${gone.name}?`, gone.owner ? 'Only you see this link, so nobody else loses it.' : gone.sensor ? 'The link and its sensor are deleted for all users.' : 'The link is deleted for all users.', 'Delete', async () => {
      try {
        await R.send(`/api/links/${encodeURIComponent(gone.id)}/delete`, {});
        $('ledit-dialog').close();
        refresh();
      } catch (err) {
        say('le-problem', err.message);
      }
    });
  });

  // --- Alerts for many links: tick them and pick the alert type, and each gets a sensor ---
  // Links with alerts on start ticked; unticking one turns its alerts off.

  let watching = false;
  let ticked = new Set();
  // Select ticks links the same way, to change several at once: the ones this person may change.
  let picking = false;
  let picks = new Set();
  const ticking = () => watching || picking;
  const tickable = (l) => (picking ? changes(l) : checked(l));
  const tickAll = (g) => {
    const mine = links.filter((l) => (l.group || '') === g && tickable(l));
    if (!mine.length) return '';
    const all = mine.every((l) => (picking ? picks : ticked).has(l.id));
    return `<button type="button" class="link lw-all" data-tickall="${esc(g)}">${all ? `Clear all ${mine.length}` : `Select all ${mine.length}`}</button>`;
  };
  const drawBar = () => {
    const was = new Set(links.filter((l) => l.sensor).map((l) => l.id));
    const adds = [...ticked].filter((id) => !was.has(id)).length;
    const stops = [...was].filter((id) => !ticked.has(id)).length;
    $('lw-n').textContent = ticked.size;
    $('lw-more').textContent = adds && stops ? `${adds} to turn on · ${stops} to turn off` : adds ? `${adds} to turn on${was.size ? ` · ${was.size} already on` : ''}` : stops ? `${stops} to turn off` : 'No changes';
    $('lw-go-text').textContent = adds && stops ? 'Save' : stops ? 'Turn alerts off' : 'Turn alerts on';
    $('lw-go').disabled = !adds && !stops;
  };
  const setWatching = async (on) => {
    if (on && picking) setPicking(false);
    watching = on;
    $('page-links').classList.toggle('lw-mode', on);
    $('lw-bar').hidden = !on;
    if (on) {
      ticked = new Set(links.filter((l) => l.sensor).map((l) => l.id));
      // The links ticked get the alert type picked here, the usual one to begin with.
      await R.watchLink.read(null);
      const start = R.watchLink.start();
      $('lw-type').innerHTML = R.watchLink.types().map((t) => `<option value="${esc(t.id)}"${t.id === start ? ' selected' : ''}>${esc(t.name)}</option>`).join('');
      drawBar();
    }
    draw();
  };
  $('lw-cancel').addEventListener('click', () => setWatching(false));
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && watching && !document.querySelector('dialog[open]')) setWatching(false); });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && picking && !document.querySelector('dialog[open], .gear-menu:popover-open')) setPicking(false); });
  // While ticking, a click on a tile ticks it instead of opening it.
  $('ln-list').addEventListener('click', (e) => {
    if (!ticking()) return;
    const all = e.target.closest('[data-tickall]');
    const t = e.target.closest('.ltile');
    if (!all && !t) return;
    e.preventDefault();
    e.stopPropagation();
    const set = picking ? picks : ticked;
    if (all) {
      const mine = links.filter((l) => (l.group || '') === all.dataset.tickall && tickable(l));
      const on = !mine.every((l) => set.has(l.id));
      mine.forEach((l) => (on ? set.add(l.id) : set.delete(l.id)));
    } else {
      const l = links.find((x) => x.id === t.dataset.id);
      if (!l || !tickable(l)) return;
      if (set.has(l.id)) set.delete(l.id);
      else set.add(l.id);
    }
    if (picking) drawPicks();
    else drawBar();
    draw();
  }, true);
  $('lw-go').addEventListener('click', async () => {
    const was = new Set(links.filter((l) => l.sensor).map((l) => l.id));
    const watch = [...ticked].filter((id) => !was.has(id));
    const unwatch = [...was].filter((id) => !ticked.has(id));
    R.doing($('lw-go'), 'Saving');
    try {
      const r = await R.send('/api/links/watch', { watch, unwatch, type: $('lw-type').value || null });
      R.doing($('lw-go'));
      const said = [r.watched ? `Alerts are on for ${nLinks(r.watched)}.` : '', r.stopped ? `Alerts are off for ${nLinks(r.stopped)}.` : ''].filter(Boolean).join(' ');
      if (r.skipped.length) R.toast(said || 'No changes made.', `Skipped: ${r.skipped.join('; ')}`, { tone: 'warn' });
      else R.toast(said, r.watched ? 'Their sensors are listed under Sensors.' : '', r.watched ? { action: { href: '#sensors', label: 'Open Sensors' } } : {});
      await setWatching(false);
      refresh();
    } catch (err) {
      R.toast('The alerts were not changed.', err.message, { tone: 'warn' });
      R.doing($('lw-go'));
    }
  });

  // --- Showing the page ---

  // --- Select: tick links, then change them all from the bar at the end of the tab line ---
  // Visible to, group, alerts, hide, delete. Only links this person can change can be ticked.
  const chosen = () => links.filter((l) => picks.has(l.id));
  const nLinks = (n) => `${n} link${n === 1 ? '' : 's'}`;
  const drawPicks = () => {
    picks = new Set([...picks].filter((id) => links.some((l) => l.id === id)));
    const n = picks.size;
    $('lb-n').textContent = n ? `${n} selected` : 'Select the links to change';
    ['lb-who', 'lb-move', 'lb-watch', 'lb-hide', 'lb-delete'].forEach((id) => { $(id).disabled = !n; });
    // Who sees a link and its alerts need the manage-links permission. Your own link can still be moved.
    $('lb-who').hidden = !can('links.edit');
    $('lb-watch').hidden = !(can('links.edit') && can('sensors.edit'));
  };
  const setPicking = (on) => {
    if (on && watching) setWatching(false);
    picking = on;
    picks = new Set();
    $('page-links').classList.toggle('lw-mode', on);
    $('page-links').classList.toggle('lb-mode', on);
    $('ln-tools').hidden = on || !$('ln-portals').hidden;
    $('lb-bar').hidden = !on;
    drawPicks();
    draw();
  };
  // One thing done to each link in turn; the ones the server refused, with why.
  const eachOf = async (list, work) => {
    const failed = [];
    for (const l of list) {
      try { await work(l); } catch (err) { failed.push(`${l.name}: ${err.message}`); }
    }
    return failed;
  };
  // After a change: the links are read again, then what happened is said, with Undo where it can be taken back.
  const told = async (done, text, failed, undo) => {
    await refresh();
    drawPicks();
    if (failed.length) R.toast(failed.length === 1 ? 'One link was not changed.' : `${failed.length} links were not changed.`, failed[0], { tone: 'warn' });
    else R.toast(done, text, undo ? { action: { label: 'Undo', run: undo } } : {});
  };
  // Visible to. Each link is saved the way a single edit saves it, so the server checks and logs every one.
  const saveAs = (l, over) => R.send(`/api/links/${encodeURIComponent(l.id)}`, { url: l.url, name: l.name, group: l.group, description: l.description, address: l.address, icon: l.icon,
    iconFrom: l.iconFrom, place: l.place, catalog: l.catalog, who: whoOf(l), roles: l.roles || null, ...over });
  const saveWho = (l, who, roles) => saveAs(l, { who, roles: who === 'roles' ? roles : null });
  const changeWho = async (who, roles = null) => {
    const list = chosen();
    const was = list.map((l) => ({ id: l.id, who: whoOf(l), roles: l.roles || null }));
    const lost = who === 'me' && list.some((l) => l.sensor); // their sensors go with them, so there is nothing to put back
    const failed = await eachOf(list, (l) => saveWho(l, who, roles));
    const n = list.length - failed.length;
    await told(`${nLinks(n)} ${n === 1 ? 'is' : 'are'} now ${who === 'me' ? 'only yours' : who === 'roles' ? `for ${roles.map(roleName).join(', ')}` : 'for everyone'}.`,
      who === 'all' ? 'Everyone who can open Links sees them.' : who === 'me' ? 'Nobody else sees them.' : 'Only people with those roles see them, and people who manage links.', failed,
      lost ? null : async () => {
        const back = await eachOf(was.map((w) => [links.find((l) => l.id === w.id), w]).filter(([l]) => l).map(([l, w]) => ({ ...l, was: w })), (l) => saveWho(l, l.was.who, l.was.roles));
        await told('Changed back.', '', back);
      });
  };
  const onlyYou = () => {
    const list = chosen();
    const lost = list.filter((l) => l.sensor).length;
    if (!lost) return changeWho('me');
    return R.sure(`Make ${nLinks(list.length)} only yours?`, `${lost === 1 ? 'One of them has alerts on. Its sensor is' : `${lost} of them have alerts on. Their sensors are`} deleted, because sensors are shared.`, 'Change', () => changeWho('me'));
  };
  const pickRoles = (button, right) => {
    const set = new Set();
    R.picker.open(button, { key: 'lb-roles', right, stars: false, clear: false, items: roleList.map((r) => ({ key: r.id, label: r.name })), picked: set, change: () => {},
      foot: [{ label: 'Show to these roles', icon: 'check', run: () => (set.size ? changeWho('roles', [...set]) : R.toast('No role was ticked.', 'Tick at least one role.')) }] });
  };
  // Move to a group: they join the end of it, in one request. Undo puts every group they came from back as it was.
  const moveTo = async (to) => {
    const list = chosen().filter((l) => (l.group || '') !== to);
    if (!list.length) return R.toast('They are in that group already.');
    // Someone who doesn't manage links moves their own, each saved the way an edit saves it.
    if (!can('links.edit')) {
      const from = list.map((l) => [l.id, l.group || null]);
      const failed = await eachOf(list, (l) => saveAs(l, { group: to || null }));
      return told(`${nLinks(list.length - failed.length)} moved to ${to || NO_GROUP}.`, '', failed, async () => {
        const back = await eachOf(from.map(([id, g]) => [links.find((l) => l.id === id), g]).filter(([l]) => l).map(([l, g]) => ({ ...l, from: g })), (l) => saveAs(l, { group: l.from }));
        await told('Moved back.', '', back);
      });
    }
    const inGroup = (g) => links.filter((l) => (l.group || '') === g).map((l) => l.id);
    const before = [...new Set([...list.map((l) => l.group || ''), to])].map((g) => [g, inGroup(g)]);
    try {
      take(await R.send('/api/links/arrange', { group: to, ids: [...inGroup(to), ...list.map((l) => l.id)] }));
    } catch (err) {
      return R.toast('The links were not moved.', err.message, { tone: 'warn' });
    }
    draw();
    drawPicks();
    return R.toast(`${nLinks(list.length)} moved to ${to || NO_GROUP}.`, '', { action: { label: 'Undo', run: async () => {
      try {
        for (const [g, ids] of before) take(await R.send('/api/links/arrange', { group: g, ids }));
      } catch (err) {
        R.toast('Could not move them back.', err.message, { tone: 'warn' });
      }
      draw();
      drawPicks();
    } } });
  };
  // Alerts on or off: the ones that can have them and don't, or the ones that do.
  const watchThem = async (on) => {
    const ids = chosen().filter((l) => checked(l) && !l.owner && !!l.sensor !== on).map((l) => l.id);
    if (!ids.length) return R.toast(on ? 'None of them can have alerts, or their alerts are on already.' : 'None of them has alerts on.');
    try {
      await R.send('/api/links/watch', on ? { watch: ids, unwatch: [], type: null } : { watch: [], unwatch: ids });
    } catch (err) {
      return R.toast('The alerts were not changed.', err.message, { tone: 'warn' });
    }
    return told(`Alerts are ${on ? 'on' : 'off'} for ${nLinks(ids.length)}.`, on ? 'An alert is sent when one stops responding.' : '', []);
  };
  const hideThem = async (on) => {
    const list = chosen().filter((l) => hidden.has(l.id) !== on);
    if (!list.length) return R.toast('They are hidden already.');
    const failed = [];
    for (const l of list) {
      try { take(await R.send('/api/links/hide', { id: l.id, hidden: on })); } catch (err) { failed.push(`${l.name}: ${err.message}`); }
    }
    draw();
    drawPicks();
    if (failed.length) return R.toast('Some links were not hidden.', failed[0], { tone: 'warn' });
    return R.toast(`${nLinks(list.length)} hidden.`, 'Only from your links. Everyone else still sees them.', { action: { label: 'Undo', run: async () => {
      for (const l of list) {
        try { take(await R.send('/api/links/hide', { id: l.id, hidden: false })); } catch { /* it stays hidden; Hidden shows it */ }
      }
      draw();
      drawPicks();
    } } });
  };
  const deleteThem = () => {
    const list = chosen();
    const watched = list.filter((l) => l.sensor).length;
    R.sure(`Delete ${nLinks(list.length)}?`, `${list.every((l) => l.owner) ? 'Only you see them, so nobody else loses them.' : 'They are deleted for all users.'}${watched ? ` ${watched === 1 ? 'One sensor is' : `${watched} sensors are`} deleted with them.` : ''}`, 'Delete', async () => {
      const failed = await eachOf(list, (l) => R.send(`/api/links/${encodeURIComponent(l.id)}/delete`, {}));
      await told(`${nLinks(list.length - failed.length)} deleted.`, '', failed);
    });
  };
  $('ln-select').addEventListener('click', () => setPicking(true));
  $('lb-done').addEventListener('click', () => setPicking(false));
  $('lb-who').addEventListener('click', () => R.picker.menu($('lb-who'), [{ head: 'Visible to' },
    { label: 'Everyone', icon: 'users', off: !can('links.edit'), run: () => changeWho('all') },
    { label: 'People with a role…', icon: 'shield', off: !can('links.edit') || !roleList.length, run: () => pickRoles($('lb-who'), true) },
    { label: 'Only you', icon: 'user', off: !can('links.own') || (!can('links.edit') && chosen().some((l) => !l.owner)), run: onlyYou }], { key: 'lb-who', right: true }));
  $('lb-move').addEventListener('click', () => R.picker.menu($('lb-move'), [{ head: 'Move to' }, ...groups.map((g) => ({ label: g, icon: 'folder', run: () => moveTo(g) })),
    '-', { label: NO_GROUP, run: () => moveTo('') }], { key: 'lb-move', right: true }));
  $('lb-watch').addEventListener('click', () => R.picker.menu($('lb-watch'), [{ label: 'Turn on', icon: 'shield', run: () => watchThem(true) },
    { label: 'Turn off', icon: 'x', run: () => watchThem(false) }], { key: 'lb-watch', right: true }));
  $('lb-hide').addEventListener('click', () => hideThem(true));
  $('lb-delete').addEventListener('click', deleteThem);
  // The List view: a click on a row opens its link, its ticks pick links, and Actions changes the ones picked.
  R.grid.opens($('ln-table'), 'a.lv-go');
  $('ln-table').addEventListener('change', (e) => {
    const t = e.target.closest('[data-ln-tick]');
    if (t) picks[t.checked ? 'add' : 'delete'](t.dataset.lnTick);
    else if (e.target.closest('[data-ln-all]')) picks = new Set(e.target.checked ? shownList().map((l) => l.id) : []);
    else return;
    drawTicks();
  });
  $('ln-act').addEventListener('click', () => {
    const list = chosen();
    const one = list.length === 1;
    const mine = list.every(changes);
    const manage = can('links.edit');
    const does = {
      open: () => openAll(list.map((l) => l.url), list.length),
      copy: () => navigator.clipboard?.writeText(list.map((l) => l.url).join('\n')).then(() => R.toast(one ? 'Link copied.' : `${list.length} links copied.`, ''), () => R.toast('Could not copy the links.', '', { tone: 'warn' })),
      edit: () => open(list[0]),
      all: () => changeWho('all'), roles: () => pickRoles($('ln-act'), false), me: onlyYou,
      watch: () => watchThem(true), unwatch: () => watchThem(false),
      hide: () => hideThem(true), delete: deleteThem,
      clear: () => { picks.clear(); draw(); },
    };
    R.actions.open($('ln-act'), {
      items: [{ act: 'open', label: one ? 'Open in a new tab' : `Open ${list.length} in new tabs` }, { act: 'copy', label: one ? 'Copy link' : `Copy ${list.length} links` }, '-',
        ...(manage || can('links.own') ? [{ act: 'edit', label: 'Edit…', disabled: !one || !mine }] : []),
        ...(manage ? [{ label: 'Visible to', disabled: !mine, sub: [{ act: 'all', label: 'Everyone' }, { act: 'roles', label: 'People with a role…', disabled: !roleList.length }, { act: 'me', label: 'Only you', disabled: !can('links.own') }] }] : []),
        ...(manage || can('links.own') ? [{ label: 'Move to', disabled: !mine, sub: [...groups, ''].map((g) => ({ act: 'move', to: g, label: g || NO_GROUP })) }] : []),
        ...(manage && can('sensors.edit') ? [{ label: 'Alerts', sub: [{ act: 'watch', label: 'Turn on' }, { act: 'unwatch', label: 'Turn off' }] }] : []),
        { act: 'hide', label: 'Hide from your links', disabled: list.every((l) => hidden.has(l.id)) }, { act: 'clear', label: 'Clear selection' }, '-',
        ...(manage || can('links.own') ? [{ act: 'delete', label: 'Delete…', danger: true, disabled: !mine }] : [])],
      pick: (act, item) => (act === 'move' ? moveTo(item.to) : does[act]()),
    });
  });
  // The groups down the left: picking one sets the filter bar's Group chip, so there is one filter, not two.
  $('ln-nav').addEventListener('click', async (e) => {
    // Check now: every link at once, and the page shows what came back.
    if (e.target.closest('#ln-check')) {
      if (checking) return;
      checking = true;
      draw();
      try {
        const got = await R.send('/api/links/check');
        states = got.states || states;
        takeRound(got);
      } catch (err) {
        R.toast('The links were not checked.', err.message, { tone: 'warn' });
      }
      checking = false;
      draw();
      return;
    }
    const a = e.target.closest('[data-ln-g]');
    if (!a) return;
    e.preventDefault();
    bar().pick('group', a.dataset.lnG === '*' ? [] : [a.dataset.lnG || NO_GROUP]);
  });

  document.addEventListener('rabbidlab:show', (e) => {
    clearTimeout(timer);
    if (picking) setPicking(false); // going anywhere, or to the other tab, leaves Select
    if (e.detail[0] !== 'links' || !can('links.view')) {
      if (watching) setWatching(false);
      if (can('links.view')) timer = setTimeout(check, 60000); // the rail's dot keeps up elsewhere
      return;
    }
    // #links/watch, from Pick links in Settings, Links: the page opens ticking. The address goes back to #links.
    const tick = e.detail[2][0] === 'watch' && can('links.edit') && can('sensors.edit');
    if (e.detail[2][0] === 'watch') history.replaceState(null, '', '#links');
    refresh().then(() => { if (tick && !watching) setWatching(true); }); // its check keeps itself going while the page is the one shown
  });
  // The count and the down dot in the rail, when the page itself hasn't asked already.
  document.addEventListener('rabbidlab:me', () => { if (can('links.view') && R.where()[0] !== 'links') refresh(); });
})();
