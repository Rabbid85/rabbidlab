// The scan window: Scan now, a scan job, or the ranges of a job's Scan the network step
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, toast, get, send, count, oops, listed, options } = R;

  const WHENS = [
    ['hand', 'Only when someone selects Run now'],
    ['hour', 'Every hour'],
    ['day', 'Every day at 6:00 AM'],
    ['week', 'Every week, on Monday at 6:00 AM'],
    ['month', 'Every month, on the 1st at 6:00 AM'],
  ];
  const START = { at: '06:00', day: 1, monthDay: '1' };
  const NEW_SCAN = { targets: [], timeout: 1000, pings: 1, gap: 0, watch: false, deep: false };
  // [setting, least, most] by the id of its box
  const LIMITS = {
    'nj-timeout': ['timeout', 100, 10000],
    'nj-pings': ['pings', 1, 5],
    'nj-gap': ['gap', 0, 5000],
  };

  const THIS_SERVER = 'This server';
  const TYPED = 'Added by hand';
  const TOO_BIG = 'Larger than a /20. Type the parts to scan into Targets, from /20 to /30.';
  const VPN_WARNING = 'A VPN connection is chosen. Other people’s computers are on the network behind it, '
    + 'so scan it only if you are allowed to.';

  const dialog = $('netjob-dialog');
  const table = $('nj-grid');

  // the window that is open, and what the server offers it
  let scan = null;
  let offer = null;

  // --- ranges ---
  // 10.10.1.7/24 is really 10.10.1.0/24. null when the server wouldn't take it
  function networkOf(text) {
    const match = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\/(\d{1,2})$/.exec(text);
    if (!match) {
      return null;
    }
    const parts = match.slice(1, 5).map(Number);
    const bits = Number(match[5]);
    if (parts.some((part) => part > 255) || bits < 20 || bits > 30) {
      return null;
    }

    const address = parts.reduce((total, part) => total * 256 + part, 0);
    const size = 2 ** (32 - bits);
    const start = Math.floor(address / size) * size;
    const network = [16777216, 65536, 256, 1].map((unit) => Math.floor(start / unit) % 256);
    return `${network.join('.')}/${bits}`;
  }

  const sizeOf = (cidr) => 2 ** (32 - Number(cidr.split('/')[1])) - 2;

  // the server says it the same way, ScanSteps.Label
  function label(targets) {
    if (targets.length === 1 && !targets[0].site) {
      return targets[0].cidr;
    }
    const sites = [...new Set(targets.map((target) => target.site || 'added ranges'))];
    if (sites.length > 3) {
      return `${sites[0]}, ${sites[1]} and ${sites.length - 2} more sites`;
    }
    return listed(sites) || 'the network';
  }

  function typedRange(cidr, from) {
    return {
      cidr,
      name: cidr,
      size: sizeOf(cidr),
      from,
      vpn: false,
      scannable: true,
      site: TYPED,
      about: 'Typed in by hand',
    };
  }

  // a subnet can be gone from Active Directory while the job still has it
  function missingRange({ cidr, name, site }) {
    const range = { ...typedRange(cidr, scan.onScan ? 'Scanned before' : 'In this job'), name };
    return site ? { ...range, site, about: 'Not listed in Active Directory now' } : range;
  }

  function allRanges(targets) {
    const offered = offer.groups.flatMap((group) => group.ranges.map((range) => ({ ...range, site: group.key, about: group.about })));
    const missing = targets.filter((target) => !offered.some((range) => range.cidr === target.cidr));
    return [...offered, ...missing.map(missingRange)];
  }

  // --- what is chosen ---
  const isPicked = (range) => scan.picked.has(range.cidr);
  // ticking a whole site never takes a vpn along
  const canPick = (range) => range.scannable && !range.vpn;
  const pickedRanges = () => scan.ranges.filter(isPicked);
  const addressCount = () => pickedRanges().reduce((total, range) => total + range.size, 0);
  const rangesIn = (site) => scan.ranges.filter((range) => range.site === site);
  const siteNames = () => [...new Set(scan.ranges.map((range) => range.site))];

  function isAllPicked(ranges) {
    const pickable = ranges.filter(canPick);
    return pickable.length > 0 && pickable.every(isPicked);
  }

  function dropBadTargets() {
    scan.hasBadTargets = false;
    R.say('nj-terr', '');
  }

  function pick(ranges, isOn) {
    dropBadTargets();
    for (const range of ranges) {
      if (!isOn) {
        scan.picked.delete(range.cidr);
      } else if (canPick(range)) {
        scan.picked.add(range.cidr);
      }
    }
    drawList();
  }

  function pickedTargets() {
    return pickedRanges().map(({ cidr, name, site }) => ({ cidr, name, site: site === TYPED ? null : site }));
  }

  function scanForm() {
    const { timeout, pings, gap, watch, deep } = scan;
    return { targets: pickedTargets(), timeout, pings, gap, watch, deep };
  }

  // --- the list ---
  function tickCell(range) {
    if (!range.scannable) {
      return `
        <label class="tk" data-tip="${esc(TOO_BIG)}">
          <input type="checkbox" disabled aria-label="${esc(range.name)} is too large to scan">
        </label>`;
    }
    return `
      <label class="tk">
        <input type="checkbox" data-nj-pick="${esc(range.cidr)}" aria-label="Choose ${esc(range.name)}"${isPicked(range) ? ' checked' : ''}>
      </label>`;
  }

  function nameCell(range) {
    const vpn = range.vpn ? `<span class="nj-vpn" data-tip="${esc(range.from)}">VPN</span>` : '';
    return `
      <span class="nj-rn">
        <b class="ell">${esc(range.name)}</b>
        ${vpn}
      </span>`;
  }

  function sizeCell(range) {
    return range.scannable
      ? `<span>${range.size.toLocaleString()}</span>`
      : `<span class="muted" data-tip="${esc(TOO_BIG)}">Too large</span>`;
  }

  // the rows are only the ones found, the tick is for the whole site
  function siteHead([{ site, about }]) {
    const ranges = rangesIn(site);
    const isAll = isAllPicked(ranges);
    const isPart = !isAll && ranges.some(isPicked);
    const state = `${isAll ? ' checked' : ''}${isPart ? ' data-part' : ''}${ranges.some(canPick) ? '' : ' disabled'}`;
    return `
      <input type="checkbox" data-nj-site="${esc(site)}" aria-label="Choose every range in ${esc(site)}"${state}>
      <b>${esc(site)}</b>
      <span class="nj-about ell">${esc(about)}</span>`;
  }

  function siteSide([{ site }]) {
    const picked = rangesIn(site).filter(isPicked).length;
    return picked ? `<span class="nj-gsum">${picked} chosen</span>` : '';
  }

  const grid = R.grid({
    el: table,
    key: 'netjob',
    headButton: false,
    group: { on: true, keys: ['site'] },
    lead: {
      w: 18,
      head: '<label class="tk"><input type="checkbox" data-nj-all aria-label="Choose every range"></label>',
      cell: tickCell,
    },
    cols: [
      { key: 'name', label: 'Name', w: 260, on: true, fixed: true, nogroup: true, get: (range) => range.name, cell: nameCell },
      {
        key: 'cidr',
        label: 'Range',
        w: 150,
        on: true,
        nogroup: true,
        get: (range) => range.cidr,
        cell: (range) => `<span class="mono ell">${esc(range.cidr)}</span>`,
      },
      { key: 'size', label: 'Addresses', w: 110, on: true, nogroup: true, get: (range) => range.size, cell: sizeCell },
      {
        key: 'site',
        label: 'Site',
        w: 150,
        get: (range) => range.site,
        group: {
          key: (range) => range.site,
          head: siteHead,
          side: siteSide,
          rank: (range) => siteNames().indexOf(range.site),
        },
      },
    ],
    row: (range) => ` data-nj-row="${esc(range.cidr)}"`,
    rowClass: (range) => (isPicked(range) ? 'picked' : ''),
    empty: () => scan?.problem || 'No range matches. Try a site, a name or part of an address.',
    loading: () => !offer,
    redraw: () => drawList(),
  });

  function foundRanges() {
    const text = scan.find.trim().toLowerCase();
    return scan.ranges.filter(({ name, cidr, site, about }) => `${name} ${cidr} ${site} ${about}`.toLowerCase().includes(text));
  }

  const setFolded = (site, isFolded) => grid.fold(`netjob/${site}`, isFolded);

  function unfold(ranges) {
    for (const { site } of ranges) {
      setFolded(site, false);
    }
  }

  // --- drawing ---
  function drawList() {
    if (!scan) {
      return;
    }
    grid.draw(offer ? foundRanges() : []);
    for (const box of table.querySelectorAll('[data-part]')) {
      box.indeterminate = true;
    }
    const all = table.querySelector('[data-nj-all]');
    if (all) {
      all.checked = isAllPicked(scan.ranges);
      all.indeterminate = !all.checked && scan.picked.size > 0;
    }

    const scannable = scan.ranges.filter((range) => range.scannable).length;
    $('nj-count').textContent = offer
      ? `${scan.picked.size} of ${count(scannable, 'range')} chosen · ${addressCount().toLocaleString()} addresses`
      : '';
    // a typo in there stays until they fix it or tick something
    if (!scan.hasBadTargets) {
      $('nj-targets').value = pickedRanges().map((range) => range.cidr).join(', ');
    }
    drawSide();
  }

  const rangeNames = (ranges) => (ranges.length > 2 ? count(ranges.length, 'range') : listed(ranges.map((range) => range.name)));
  const whenText = () => (scan.when === 'keep' ? R.jobs.whenWords(scan.job) : WHENS.find(([key]) => key === scan.when)[1]);

  function summaryText(ranges) {
    const what = `Scans ${rangeNames(ranges)}, ${addressCount().toLocaleString()} addresses`;
    if (scan.onScan) {
      return `${what}, once. No job is made.`;
    }
    const when = scan.onDone ? 'each time the job runs' : R.lowerFirst(whenText().replace(/^Only /, ''));
    const between = scan.watch
      ? 'Between runs, each device found is checked every 15 minutes.'
      : 'Nothing is checked between runs.';
    return `${what}, in ${label(pickedTargets())}, ${when}. ${between}`;
  }

  function summary() {
    const ranges = pickedRanges();
    if (!ranges.length) {
      return `Tick the ranges ${scan.onScan ? 'to scan' : 'this job scans'}, or type them into Targets.`;
    }
    const warning = ranges.some((range) => range.vpn) ? `<span class="nj-warn">${svg('alert')}${esc(VPN_WARNING)}</span>` : '';
    return esc(summaryText(ranges)) + warning;
  }

  const isOwnJob = () => !scan.onDone && !scan.onScan;

  function drawSide() {
    if (!scan.isNamed) {
      $('nj-name').value = `Scan ${label(pickedTargets())}`;
    }
    $('nj-says').innerHTML = summary();
    const isReady = scan.picked.size > 0 && (!isOwnJob() || $('nj-name').value.trim().length > 0);
    $('nj-save').disabled = !isReady;
    $('nj-run').disabled = !isReady;
  }

  // --- opening ---
  function titleText() {
    if (scan.onScan) {
      return 'Scan now';
    }
    if (scan.onDone) {
      return 'Choose ranges';
    }
    return scan.job ? `Edit ${scan.job.name}` : 'New scan job';
  }

  function runLabel() {
    if (scan.onScan) {
      return 'Scan';
    }
    return scan.onDone ? 'Done' : 'Save and run';
  }

  function fillWindow() {
    const { job, when, isOn, watch, deep, timeout, pings, gap } = scan;
    const isOwn = isOwnJob();
    $('nj-title-text').textContent = titleText();
    for (const id of ['nj-namef', 'nj-whenrow', 'nj-onf']) {
      $(id).hidden = !isOwn;
    }
    $('nj-watchrow').hidden = !!scan.onScan;
    $('nj-save').hidden = scan.onScan ? !scan.onSaved : !isOwn;
    $('nj-save').textContent = scan.onScan ? 'Make a scan job' : 'Save';
    $('nj-run').textContent = runLabel();
    R.wayBack('netjob-dialog', scan.onBack && 'Scan now', backToScan);

    const kept = when === 'keep' ? [['keep', whenText()]] : [];
    $('nj-when').innerHTML = options([...WHENS, ...kept], when);
    $('nj-name').value = job?.name || '';
    $('nj-on').checked = isOn;
    $('nj-watch').checked = watch;
    $('nj-deep').checked = deep;
    $('nj-timeout').value = timeout;
    $('nj-pings').value = pings;
    $('nj-gap').value = gap;
    $('nj-find').value = '';
    $('nj-sites').hidden = true;
    R.say('nj-terr', '');
    R.say('nj-problem', '');
  }

  // null when it can't be read, the reason goes where the list would be
  async function readOffer(mine) {
    try {
      return await get('/api/network/offer');
    } catch (error) {
      mine.problem = error.message;
      return { groups: [] };
    }
  }

  // a schedule this window doesn't have stays as it is
  function whenOf(job) {
    return WHENS.some(([key]) => key === job.when) ? job.when : 'keep';
  }

  // onDone is for a step, onScan for a scan without a job, onSaved for a saved job
  async function open({ job = null, settings, when = 'hand', onDone, onScan, onSaved, onBack }) {
    const { targets, ...rest } = { ...NEW_SCAN, ...settings };
    const mine = {
      ...rest,
      job,
      onDone,
      onScan,
      onSaved,
      onBack,
      when: job ? whenOf(job) : when,
      isOn: job ? job.on : true,
      isNamed: !!job,
      ranges: [],
      picked: new Set(targets.map((target) => target.cidr)),
      find: '',
      problem: '',
      hasBadTargets: false,
    };
    scan = mine;
    offer = null;
    fillWindow();
    drawList();
    if (!dialog.open) {
      dialog.showModal();
    }

    const answer = await readOffer(mine);
    // they closed it while it was reading
    if (scan !== mine) {
      return;
    }
    offer = answer;
    $('nj-sites').hidden = !offer.siteProblem;
    $('nj-sites').textContent = offer.siteProblem ? `Active Directory sites are not listed: ${offer.siteProblem}` : '';

    scan.ranges = allRanges(targets);
    // the first Scan now starts with this server's own networks
    if (onScan && !targets.length) {
      pick(rangesIn(THIS_SERVER), true);
    }
    // the rest starts folded, or a lot of sites won't fit
    for (const site of siteNames()) {
      setFolded(site, site !== THIS_SERVER && site !== TYPED && !rangesIn(site).some(isPicked));
    }
    drawList();
    if (onScan) {
      $('nj-run').focus();
    }
  }

  function backToScan() {
    open({ settings: scanForm(), onScan: scan.onBack, onSaved: scan.onSaved });
  }

  function makeJob() {
    open({ settings: scanForm(), when: 'day', onSaved: scan.onSaved, onBack: scan.onScan });
  }

  // --- saving and scanning ---
  const close = () => dialog.close();

  function jobForm(run) {
    const { job, when, isOn } = scan;
    const time = when === 'keep' ? job : { ...START, when };
    return {
      id: job?.id || null,
      name: $('nj-name').value.trim(),
      about: job?.about || '',
      on: isOn,
      steps: [{ kind: 'scan', pick: null, scan: scanForm() }],
      when: time.when,
      at: time.at,
      date: job?.date || null,
      day: time.day,
      monthDay: time.monthDay,
      ends: job?.ends || 'never',
      until: job?.until || null,
      times: job?.times || 10,
      busy: job?.busy || 'skip',
      retry: job?.retry ?? 0,
      offline: job?.offline || 'wait',
      alert: job?.alert ?? true,
      run,
    };
  }

  function saySaved(answer, saved, { ranges, schedule }) {
    if (answer.run) {
      toast(saved, `It started: scanning ${ranges}.`);
    } else if (answer.problem) {
      toast(saved, `It did not run: ${answer.problem}`, { tone: 'warn' });
    } else {
      toast(saved, schedule);
    }
  }

  // the buttons are off while it works, a problem stays in the window
  async function work(run, after) {
    const mine = scan;
    $('nj-save').disabled = true;
    $('nj-run').disabled = true;
    try {
      const answer = await run();
      // it could be another window by now
      if (scan === mine) {
        close();
      }
      after?.(answer);
    } catch (error) {
      if (scan === mine) {
        R.say('nj-problem', error.message);
        drawSide();
      } else {
        oops(error);
      }
    }
  }

  function save(run) {
    const { job, isOn, onSaved } = scan;
    const form = jobForm(run);
    const saved = job ? `${form.name} changed.` : `${form.name} saved in Jobs.`;
    const words = {
      ranges: label(pickedTargets()),
      schedule: `${whenText()}.${isOn ? '' : ' It is turned off.'}`,
    };
    work(() => send('/api/jobs', form), (answer) => {
      saySaved(answer, saved, words);
      onSaved?.(answer.id);
    });
  }

  function scanOnce() {
    const words = `${count(addressCount(), 'address', 'addresses')} in ${rangeNames(pickedRanges())}.`;
    work(() => scan.onScan(scanForm(), words));
  }

  function finish() {
    const { onDone } = scan;
    const form = scanForm();
    close();
    onDone(form);
  }

  function readTargets() {
    const words = $('nj-targets').value.split(/[\s,;]+/).filter(Boolean);
    const bad = words.filter((word) => !networkOf(word));
    scan.hasBadTargets = bad.length > 0;
    R.say('nj-terr', bad.length ? `Not a range: ${bad.join(', ')}. Type ranges from /20 to /30, such as 10.10.40.0/24.` : '');
    if (bad.length) {
      return;
    }

    scan.picked = new Set(words.map(networkOf));
    for (const cidr of scan.picked) {
      if (!scan.ranges.some((range) => range.cidr === cidr)) {
        scan.ranges.push(typedRange(cidr, 'Typed in'));
      }
    }
    unfold(pickedRanges());
    drawList();
  }

  // --- events ---
  const TICKS = { 'nj-on': 'isOn', 'nj-watch': 'watch', 'nj-deep': 'deep' };

  function pickOne(cidr, isOn) {
    dropBadTargets();
    if (isOn) {
      scan.picked.add(cidr);
    } else {
      scan.picked.delete(cidr);
    }
    drawList();
  }

  dialog.addEventListener('change', ({ target }) => {
    if (!scan) {
      return;
    }
    const { njPick, njSite, njAll } = target.dataset;
    if (njPick) {
      pickOne(njPick, target.checked);
    } else if (njSite !== undefined) {
      pick(rangesIn(njSite), target.checked);
    } else if (njAll !== undefined) {
      pick(scan.ranges, target.checked);
    } else if (target.id === 'nj-targets') {
      readTargets();
    } else if (target.id === 'nj-when') {
      scan.when = target.value;
      drawSide();
    } else if (TICKS[target.id]) {
      scan[TICKS[target.id]] = target.checked;
      drawSide();
    }
  });

  dialog.addEventListener('input', ({ target }) => {
    if (!scan) {
      return;
    }
    if (target.id === 'nj-find') {
      scan.find = target.value;
      if (scan.find.trim()) {
        unfold(foundRanges());
      }
      drawList();
    } else if (target.id === 'nj-name') {
      scan.isNamed = !!target.value.trim();
      drawSide();
    } else if (LIMITS[target.id]) {
      const [setting, least, most] = LIMITS[target.id];
      scan[setting] = Math.min(most, Math.max(least, Number(target.value) || least));
    }
  });

  // the tick in a site's heading would fold the site too
  dialog.addEventListener('click', (event) => {
    if (event.target.closest('input[data-nj-site]')) {
      event.stopPropagation();
    }
  }, true);

  $('nj-save').addEventListener('click', () => {
    if (scan.onScan) {
      makeJob();
    } else {
      save(false);
    }
  });

  $('nj-run').addEventListener('click', () => {
    if (scan.onScan) {
      scanOnce();
    } else if (scan.onDone) {
      finish();
    } else {
      save(true);
    }
  });

  $('nj-close').addEventListener('click', close);
  $('nj-cancel').addEventListener('click', close);
  dialog.addEventListener('cancel', (event) => {
    if (event.target === dialog && scan?.onBack) {
      event.preventDefault();
      backToScan();
    }
  });
  dialog.addEventListener('close', () => {
    scan = null;
  });

  R.netjob = {
    // a job that does nothing but scan, or a new one
    open: ({ job = null, after } = {}) => open({ job, settings: job?.steps.find((step) => step.kind === 'scan')?.scan, onSaved: after }),
    // go starts it. without job there's no Make a scan job
    now: ({ scan: settings, go, job }) => open({ settings, onScan: go, onSaved: job }),
    step: ({ scan: settings, done }) => open({ settings, onDone: done }),
    blank: () => ({ ...NEW_SCAN, targets: [] }),
    label,
  };
})();
