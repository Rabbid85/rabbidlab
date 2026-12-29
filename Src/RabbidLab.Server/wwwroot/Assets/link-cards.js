// How a link looks: a card for each view, the folders, and the cards to tick
(() => {
  const R = window.RabbidLab;
  const { esc, svg, letter, colour, count } = R;
  const L = R.links;

  // --- the icon ---
  L.face = (link, className, tip = '') => {
    const isPicture = L.hasPicture(link);
    let inside = '';
    if (isPicture) {
      inside = `<img src="${esc(link.icon)}" alt="">`;
    } else if (link.icon !== L.NO_ICON) {
      inside = `<b>${letter(link.name)}</b>`;
    }
    const hint = tip ? ` data-tip="${esc(tip)}"` : '';
    return `<span class="${className}${isPicture ? '' : ' letter'}"${hint} data-color="${colour(link.name)}">${inside}</span>`;
  };

  function logo(link) {
    const { text, tip } = L.figure('answer', link);
    return L.face(link, 'lv-ico', L.isChecked(link) ? tip || text : '');
  }

  const GROUP_ICONS = [
    [/stream|media|movie|\btv\b|video|music/i, 'monitor'],
    [/idrac|\bilo\b|ipmi|\bbmc\b/i, 'server'],
    [/network|wi-?fi|router|switch|firewall|unifi/i, 'org'],
    [/server|storage|\bnas\b|backup|host/i, 'disk'],
    [/home|smart|\biot\b|camera/i, 'plug'],
    [/tool|util/i, 'wrench'],
  ];
  L.groupIcon = (group) => svg(GROUP_ICONS.find(([words]) => words.test(group))?.[1] || 'link');

  // --- parts of a card ---
  L.loadImage = (source) => new Promise((resolve, reject) => {
    const image = new Image();
    image.onload = () => resolve(image);
    image.onerror = reject;
    image.src = source;
  });

  L.addressAndHost = (address, host) => (address && address !== host ? `${address} · ${host}` : host);

  const openAttributes = (link) => `href="${esc(link.url)}" target="_blank" rel="noopener noreferrer" draggable="false"`;
  const anchor = (link, inside) => `<a class="lv-go" ${openAttributes(link)}>${inside}</a>`;

  function toolButtons(link, inWords = false) {
    const isHidden = L.hidden.has(link.id);
    const verb = isHidden ? 'Show' : 'Hide';
    const tip = isHidden ? 'Show it again' : 'Hide from your links';
    const edit = `
      <button type="button" data-edit="${esc(link.id)}" data-tip="Edit the link" aria-label="Edit ${esc(link.name)}">
        ${svg('edit')}
      </button>`;
    return `
      <span class="lv-tools">
        <button type="button" data-hide="${esc(link.id)}"${inWords ? '' : ` data-tip="${tip}"`} aria-label="${verb} ${esc(link.name)}">
          ${inWords ? verb : svg(isHidden ? 'eye' : 'eye-off')}
        </button>
        ${L.canChange(link) ? edit : ''}
      </span>`;
  }
  L.toolButtons = toolButtons;

  function card(link, className, inside, canDrag = true) {
    const hidden = L.hidden.has(link.id) ? ' lhidden' : '';
    const drag = canDrag && R.has('links.edit') ? ` draggable="true" data-drag="${esc(link.id)}"` : '';
    return `<div class="lv-card ${className}${L.wrongClass(link)}${hidden}" data-id="${esc(link.id)}"${drag}>${inside}</div>`;
  }

  const trouble = (link) => (L.isWrong(link) ? `<em class="lv-say">${L.figure('answer', link).text}</em>` : '');

  function shield(link) {
    if (!L.hasAlerts(link)) {
      return '';
    }
    return `<span class="lv-guard" data-tip="${L.isDown(link) ? 'Alerting' : 'Alerts on'}">${svg('shield')}</span>`;
  }

  // --- Panels ---
  function fact(label, text, className = '', tip = text) {
    return `
      <span class="${className}">
        <b data-tip="${esc(tip)}">${esc(text)}</b>
        <small>${label}</small>
      </span>`;
  }

  function facts(link) {
    const { text, tip } = L.figure('answer', link);
    const opened = L.openedWhen(link);
    return `
      <span class="lv-facts">
        ${fact('Response', L.isWrong(link) ? L.addressLine(link) : text, L.status(link), tip || text)}
        ${fact('Last opened', opened, opened === 'Never' ? 'none' : '')}
        ${fact('Alerts', L.alertWords(link), L.hasAlerts(link) ? '' : 'none')}
      </span>`;
  }

  function panelCard(link) {
    return card(link, 'lv-tile', `
      ${anchor(link, `
        ${logo(link)}
        <span class="lv-txt">
          <b>${esc(link.name)}</b>
          <small>${esc(link.description || L.hostOf(link.url))}</small>
        </span>
        ${facts(link)}`)}
      ${toolButtons(link)}`);
  }

  // --- No boxes ---
  function plainCard(link) {
    const alerts = L.hasAlerts(link) ? `<em class="lv-tag">${L.isDown(link) ? 'Alerting' : 'Alerts on'}</em>` : '';
    return card(link, 'lv-free', `
      ${anchor(link, `
        ${logo(link)}
        <span class="lv-txt">
          <b><span>${esc(link.name)}</span>${alerts}${L.whoChip(link)}</b>
          ${link.description ? `<small>${esc(link.description)}</small>` : ''}
          <code>${esc(L.addressLine(link))}</code>
        </span>`)}
      ${toolButtons(link, true)}`);
  }

  // --- Big logos ---
  function logoCard(link) {
    return card(link, 'lv-app', `
      ${anchor(link, `
        <span class="lv-big">${logo(link)}${shield(link)}</span>
        <b>${esc(link.name)}</b>
        ${trouble(link)}`)}
      ${toolButtons(link)}`);
  }

  L.recentHtml = (links) => {
    const latestFirst = (a, b) => Date.parse(L.opened[b.id].last) - Date.parse(L.opened[a.id].last);
    const recent = links.filter((link) => L.opened[link.id]).sort(latestFirst).slice(0, 6);
    if (!recent.length) {
      return '';
    }
    const items = recent.map((link) => `
      <a class="lv-go lv-rapp" ${openAttributes(link)} data-id="${esc(link.id)}">
        ${L.face(link, 'lv-ico')}
        <span>
          <b>${esc(link.name)}</b>
          <small>${esc(L.openedWhen(link))}</small>
        </span>
      </a>`);
    return `
      <section class="lv-recent">
        <p class="lv-rh">Opened lately</p>
        <div class="lv-rrow">${items.join('')}</div>
      </section>`;
  };

  // --- Pictures: a drawing of the kind of page it is ---
  const STREAMING = new RegExp([
    'netflix', 'hulu', 'disney', 'max\\.com', 'hbo', 'plex', 'jellyfin', 'emby', 'youtube', 'twitch', 'spotify',
    'primevideo', 'peacock', 'paramount', 'crunchyroll', 'tubi', 'sling', 'directv', 'espn',
  ].join('|'), 'i');
  const DRAWINGS = {
    stream: '<span class="lv-posters"><i></i><i></i><i></i><i></i><i></i></span>',
    signin: '<i class="lv-field"></i><i class="lv-field"></i><i class="lv-btn"></i>',
    page: '<i class="lv-line"></i><i class="lv-line short"></i><i class="lv-line"></i>',
  };

  function pageKind(link) {
    if (STREAMING.test(link.url)) {
      return 'stream';
    }
    return L.isInLab(link) ? 'signin' : 'page';
  }

  function pictureCard(link) {
    const kind = pageKind(link);
    const opened = L.opened[link.id] ? `Opened ${R.lowerFirst(L.openedWhen(link))}` : 'Never opened';
    return card(link, 'lv-pic', `
      ${anchor(link, `
        <span class="lv-shot ${kind}" data-color="${colour(link.name)}" data-tint="${esc(link.id)}">
          <span class="lv-pg">${link.icon === L.NO_ICON ? '' : L.face(link, 'lv-slogo')}${DRAWINGS[kind]}</span>
        </span>
        <span class="lv-pinfo">
          <span class="lv-ptop"><b>${esc(link.name)}</b>${shield(link)}</span>
          <code>${esc(L.addressLine(link))}</code>
          <small>${opened}</small>
        </span>`)}
      ${toolButtons(link)}`);
  }

  // --- Board ---
  const SIZE_NAMES = { s: 'Small', w: 'Wide', b: 'Big' };
  L.sizeOf = (link) => L.sizes[link.id] || 's';

  function boardCard(link) {
    const size = L.sizeOf(link);
    const more = `
      ${link.description ? `<small>${esc(link.description)}</small>` : ''}
      <code>${esc(L.addressLine(link))}</code>`;
    const inside = `
      <span class="lv-bhead">${logo(link)}${size === 's' ? trouble(link) : ''}${shield(link)}</span>
      <b>${esc(link.name)}</b>
      ${size === 's' ? '' : more}
      ${size === 'b' ? L.figuresHtml(link) : ''}`;

    if (L.arranging !== (link.group || '')) {
      return card(link, `lv-bento ${size}`, anchor(link, inside) + toolButtons(link));
    }
    const label = `${esc(link.name)}: ${SIZE_NAMES[size]}. Press to change its size.`;
    return card(link, `lv-bento ${size} arr`, `
      <button type="button" class="lv-bgo" data-size="${esc(link.id)}" aria-label="${label}">
        ${inside}
        <span class="lv-zchip">${SIZE_NAMES[size]}</span>
      </button>`, false);
  }

  // --- Folders ---
  L.foldersHtml = (groups) => {
    const folders = groups.filter(({ links }) => links.length).map(({ name, links }) => {
      const down = links.filter(L.isDown).length;
      const logos = links.slice(0, 9).map((link) => L.face(link, `lv-mini${L.isDown(link) ? ' down' : ''}`));
      return `
        <button type="button" class="lv-folder${down ? ' down' : ''}" data-folder="${esc(name)}">
          <span class="lv-fgrid">${logos.join('')}</span>
          ${down ? `<em class="lv-fbad">${down}</em>` : ''}
          <b>${esc(name || L.NO_GROUP)}</b>
          <small>${count(links.length, 'link')}${down ? `, ${down} down` : ''}</small>
        </button>`;
    });
    return `<div class="lv-flist">${folders.join('')}</div>`;
  };

  // --- cards to tick, while selecting or turning alerts on ---
  function tickState(link) {
    if (!L.canPick(link)) {
      return ' lw-off';
    }
    if (!L.picked.has(link.id)) {
      return '';
    }
    return L.mode === 'alerts' && link.sensor ? ' lw-on lw-was' : ' lw-on';
  }

  function tickCard(link) {
    const hasNoIcon = link.icon === L.NO_ICON;
    const hidden = L.hidden.has(link.id) ? ' lhidden' : '';
    const about = link.description ? ` data-tip="${esc(link.description)}"` : '';
    return `
      <div class="ltile lcard${L.wrongClass(link)}${hidden}${tickState(link)}" data-id="${esc(link.id)}">
        ${L.canPick(link) ? `<span class="lw-tick">${svg('check')}</span>` : ''}
        <a class="lgo${hasNoIcon ? ' bare' : ''}" ${openAttributes(link)}>
          ${hasNoIcon ? '' : L.face(link, 'lic')}
          <span class="lt">
            <b${about}><span class="lnm">${esc(link.name)}</span>${L.figures.includes('who') ? '' : L.whoChip(link)}</b>
            <code>${esc(L.addressAndHost(link.address, L.hostOf(link.url)))}</code>
          </span>
          ${L.figuresHtml(link)}
        </a>
      </div>`;
  }

  // --- all of them ---
  const CARDS = {
    panels: panelCard,
    plain: plainCard,
    logos: logoCard,
    pictures: pictureCard,
    board: boardCard,
    // an open folder has big logos in it
    folders: logoCard,
  };
  L.cardHtml = (link) => (L.mode ? tickCard(link) : CARDS[L.view](link));

  L.cardsHtml = (links) => {
    const cards = links.map(L.cardHtml).join('');
    return `<div class="${L.mode ? 'ltiles lcards' : 'lv-cards'}">${cards}</div>`;
  };

  // --- the small pictures in the View list ---
  const byGroup = (links) => [...L.groups, '']
    .map((name) => ({ name, links: L.inGroup(name, links) }))
    .filter((group) => group.links.length);

  function smallList(links) {
    const rows = links.slice(0, 9).map((link) => `
      <div>
        ${L.face(link, 'lx-ic')}
        <b>${esc(link.name)}</b>
        <span>${esc(link.description || '')}</span>
        <code>${esc(L.hostOf(link.url))}</code>
      </div>`);
    return `<div class="lv-mlist">${rows.join('')}</div>`;
  }

  function smallGroup(view, groups) {
    const none = { name: '', links: [] };
    const { name, links } = groups.reduce((most, group) => (group.links.length > most.links.length ? group : most), none);
    return `
      <section class="lgroup">
        <div class="lhead">
          <h2>${L.groupIcon(name)}${esc(name || L.NO_GROUP)}<small>${links.length}</small></h2>
        </div>
        <div class="lv-cards">${links.slice(0, 8).map(CARDS[view]).join('')}</div>
      </section>`;
  }

  L.smallView = (view) => {
    const links = L.mine();
    let inside;
    if (view === 'folders') {
      inside = L.foldersHtml(byGroup(links).slice(0, 4));
    } else if (view === 'list') {
      inside = smallList(links);
    } else {
      inside = smallGroup(view, byGroup(links));
    }
    return `<div class="lv-scale lv-${view}">${inside}</div>`;
  };

  // --- each site's colour, from its icon ---
  const siteColors = new Map();
  const SAMPLE = 24;

  function mainColor(pixels) {
    let red = 0;
    let green = 0;
    let blue = 0;
    let total = 0;
    for (let at = 0; at < pixels.length; at += 4) {
      const [r, g, b, alpha] = pixels.slice(at, at + 4);
      const brightest = Math.max(r, g, b);
      const darkest = Math.min(r, g, b);
      const isBlackOrWhite = brightest < 30 || darkest > 225;
      if (alpha >= 128 && !isBlackOrWhite) {
        // strong colours count the most
        const weight = (brightest - darkest) / brightest + 0.05;
        red += r * weight;
        green += g * weight;
        blue += b * weight;
        total += weight;
      }
    }
    return total ? `rgb(${[red, green, blue].map((sum) => Math.round(sum / total)).join(' ')})` : '';
  }

  async function readSiteColor(icon) {
    try {
      const image = await L.loadImage(icon);
      const canvas = document.createElement('canvas');
      canvas.width = SAMPLE;
      canvas.height = SAMPLE;
      const context = canvas.getContext('2d', { willReadFrequently: true });
      context.drawImage(image, 0, 0, SAMPLE, SAMPLE);
      return mainColor(context.getImageData(0, 0, SAMPLE, SAMPLE).data);
    } catch {
      return '';
    }
  }

  L.paint = (root) => {
    R.paint(root);
    root.querySelectorAll('[data-tint]').forEach(async (picture) => {
      const link = L.find(picture.dataset.tint);
      if (!link || !L.hasPicture(link)) {
        return;
      }
      if (!siteColors.has(link.icon)) {
        siteColors.set(link.icon, readSiteColor(link.icon));
      }
      const color = await siteColors.get(link.icon);
      if (color) {
        picture.style.setProperty('--brand', color);
      }
    });
  };
})();
