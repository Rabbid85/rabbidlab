// What Add a link and Edit link share: reading the site, the icon, and who sees the link
(() => {
  const R = window.RabbidLab;
  const { $, say, has } = R;
  const L = R.links;

  const F = {
    // the window that's open: its ids, area, draw, found and group
    window: null,
    // null is a new one
    link: null,
    icon: null,
    isUploaded: false,
    siteIcon: null,
    siteFrom: null,
    isSiteRead: false,
    ip: '',
    who: 'all',
    roles: new Set(),
  };
  L.form = F;

  let readUrl = '';
  let latestRead = 0;

  F.begin = (window, link) => {
    F.stopReading();
    readUrl = '';
    const isUploaded = link?.iconFrom === 'own';
    Object.assign(F, {
      window,
      link,
      icon: link?.icon || null,
      isUploaded,
      siteIcon: link && !isUploaded && L.hasPicture(link) ? link.icon : null,
      siteFrom: link?.iconFrom || null,
      isSiteRead: false,
      ip: link?.address || '',
      who: 'all',
      roles: new Set(link?.roles),
    });
    if (link) {
      F.who = L.whoSees(link);
    } else if (!has('links.edit')) {
      F.who = 'me';
    }
    F.cover('');
  };

  // --- reading the site ---
  // the returned function says if it's still the latest one
  F.startReading = () => {
    latestRead += 1;
    const number = latestRead;
    return () => number === latestRead;
  };
  F.stopReading = () => {
    latestRead += 1;
  };

  F.cover = (text) => {
    R.busy(F.window.area(), text);
    $(F.window.save).disabled = Boolean(text);
  };

  async function askSite(url) {
    try {
      return await R.send('/api/links/look', { url });
    } catch (err) {
      return { problem: err.message };
    }
  }

  const pause = (milliseconds) => new Promise((resolve) => {
    setTimeout(resolve, milliseconds);
  });

  function useSiteIcon({ icon, iconFrom }) {
    F.siteIcon = icon;
    F.siteFrom = iconFrom;
    F.isSiteRead = true;
  }

  function showSiteIcon() {
    F.icon = F.siteIcon;
    F.isUploaded = false;
  }

  function filledInText({ name, description, icon, address }, host) {
    const parts = [name && 'name', description && 'description', icon && 'icon', address && 'IP'].filter(Boolean);
    return parts.length
      ? `Filled in the ${R.listed(parts)} from ${host}.`
      : `${host} did not provide a name or details. Enter them manually.`;
  }

  F.readSite = async (overwrites) => {
    const { url: urlBox, name, about, problem, found, draw } = F.window;
    const url = $(urlBox).value.trim();
    // pasting asks, and leaving the box asks again
    if (!url || (!overwrites && url === readUrl)) {
      return;
    }
    readUrl = url;
    say(problem, '');

    const host = L.typedHost(url);
    const isLatest = F.startReading();
    F.cover(`Checking ${host}…`);
    // long enough to see it
    const [site] = await Promise.all([askSite(url), pause(600)]);
    if (!isLatest()) {
      return;
    }
    F.cover('');

    // a site that didn't answer never replaces what they typed
    const fill = (id, text) => {
      if (text && ((overwrites && !site.problem) || !$(id).value.trim())) {
        $(id).value = text;
      }
    };
    fill(name, site.name);
    fill(about, site.description);
    F.ip = site.address || F.ip;
    if (site.icon) {
      useSiteIcon(site);
      if (overwrites || !F.icon) {
        showSiteIcon();
      }
    }
    found(!site.problem, site.problem || filledInText(site, host));
    draw();
  };

  // --- the icon ---
  F.iconKind = () => {
    if (!F.icon) {
      return 'letter';
    }
    if (F.icon === L.NO_ICON) {
      return 'none';
    }
    return F.isUploaded ? 'upload' : 'site';
  };

  async function readSiteIcon() {
    const { url: urlBox, problem, found, draw } = F.window;
    const url = $(urlBox).value.trim();
    if (!url) {
      found(false, 'Paste the address first to get the site icon.');
      $(urlBox).focus();
      return;
    }

    say(problem, '');
    const host = L.typedHost(url);
    const isLatest = F.startReading();
    F.cover(`Getting the icon from ${host}…`);
    const site = await askSite(url);
    if (!isLatest()) {
      return;
    }
    F.cover('');

    if (site.icon) {
      useSiteIcon(site);
      showSiteIcon();
      found(true, `Icon retrieved from ${host}.`);
    } else {
      found(false, `No icon found on ${host}. Upload an image instead.`);
    }
    draw();
  }

  F.pickIcon = (kind) => {
    if (kind === 'upload') {
      $(F.window.file).click();
      return;
    }
    // what the site has now, not what we saved back then
    if (kind === 'site' && !F.isSiteRead) {
      readSiteIcon();
      return;
    }
    F.isUploaded = false;
    F.icon = { site: F.siteIcon, letter: null, none: L.NO_ICON }[kind];
    F.window.draw();
  };

  const MOST_PIXELS = 128;
  const MOST_SVG = 150000;

  function readFile(file) {
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(reader.result);
      reader.onerror = reject;
      reader.readAsDataURL(file);
    });
  }

  async function smallPicture(file) {
    const source = await readFile(file);
    if (file.type === 'image/svg+xml' && source.length < MOST_SVG) {
      return source;
    }
    const image = await L.loadImage(source);
    const scale = Math.min(1, MOST_PIXELS / Math.max(image.width, image.height));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(image.width * scale));
    canvas.height = Math.max(1, Math.round(image.height * scale));
    canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
    return canvas.toDataURL('image/png');
  }

  F.takeUploads = (input) => {
    input.addEventListener('change', async () => {
      const [file] = input.files;
      if (!file?.type.startsWith('image/')) {
        return;
      }
      try {
        F.icon = await smallPicture(file);
        F.isUploaded = true;
        F.window.draw();
      } catch {
        say(F.window.problem, 'Could not read the image file.');
      }
      // or picking the same one again does nothing
      input.value = '';
    });
  };

  // --- who sees it ---
  F.canShowTo = (who) => {
    if (who === 'me') {
      return has('links.own');
    }
    return has('links.edit') && (who !== 'roles' || L.roles.length > 0);
  };

  F.whyNot = (who) => {
    if (F.canShowTo(who)) {
      return '';
    }
    if (who === 'me') {
      return 'Your roles do not include adding links only you see.';
    }
    return has('links.edit')
      ? 'There are no roles besides Administrator and User.'
      : 'Your roles do not include managing links.';
  };

  F.whoBody = () => ({ who: F.who, roles: F.who === 'roles' ? [...F.roles] : null });

  // --- saving ---
  function iconFrom() {
    if (F.isUploaded) {
      return 'own';
    }
    return F.icon && F.icon === F.siteIcon ? F.siteFrom : null;
  }

  F.save = () => {
    const { url, name, about, group } = F.window;
    const body = {
      url: $(url).value,
      name: $(name).value,
      group: group(),
      description: $(about).value,
      address: F.ip,
      icon: F.icon,
      iconFrom: iconFrom(),
      // sensors are shared, so none on a link only you see
      watch: F.who === 'me' ? null : R.watchLink.form(),
      ...F.whoBody(),
    };
    return R.send(F.link ? `/api/links/${encodeURIComponent(F.link.id)}` : '/api/links', body);
  };
})();
