// The scan window, as NinjaOne makes a discovery job: Network's Scan now (once, without a job) and New scan job, and Edit for a job that does nothing but scan.
// At the left every range Rabbid Lab knows, in the app's grid grouped by site (this server's networks, each Active Directory site's subnets, ranges typed into scan
// jobs before), with find, a tick for a range or a whole site, and Targets under it to type ranges into. At the right the job: its name, what will run, when it scans
// on its own, watching, what devices are asked, and the ping settings. The job page's Scan the network step chooses its ranges in the same window, with Done.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, toast, get, send, count, oops } = R;

  // When it scans on its own, as Jobs keeps it (JobSchedule): only by hand, or every hour, day, week or month at 6:00 AM.
  const WHENS = [['hand', 'Only when someone selects Run now'], ['hour', 'Every hour'], ['day', 'Every day at 6:00 AM'], ['week', 'Every week, on Monday at 6:00 AM'],
    ['month', 'Every month, on the 1st at 6:00 AM']];
  const SIX = { at: '06:00', day: 1, monthDay: '1' };
  const TYPED = 'Added by hand'; // where ranges typed in are listed (ScanSteps.TypedGroup)
  const VPN_WARN = 'A VPN connection is chosen. Other people’s computers are on the network behind it, so scan it only if you are allowed to.';
  const TOO_BIG = 'Larger than a /20. Type the parts to scan into Targets, from /20 to /30.';
  const blank = () => ({ targets: [], timeout: 1000, pings: 1, gap: 0, watch: false, deep: false });

  // A range written the usual way, with its network address: 10.10.1.7/24 is 10.10.1.0/24. Null unless IPv4 from /20 to /30, as the server takes them.
  const normal = (text) => {
    const m = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\/(\d{1,2})$/.exec(String(text).trim());
    if (!m || m.slice(1, 5).some((v) => Number(v) > 255)) return null;
    const bits = Number(m[5]);
    if (bits < 20 || bits > 30) return null;
    const ip = m.slice(1, 5).reduce((n, v) => n * 256 + Number(v), 0);
    const size = 2 ** (32 - bits);
    const start = Math.floor(ip / size) * size;
    return `${[16777216, 65536, 256, 1].map((d) => Math.floor(start / d) % 256).join('.')}/${bits}`;
  };
  const sizeOf = (cidr) => 2 ** (32 - Number(cidr.split('/')[1])) - 2;

  // What a scan covers in a few words, as the server says it (ScanSteps.Label): This server, HQ-ATL and BR-CHI.
  const label = (targets) => {
    if (targets.length === 1 && !targets[0].site) return targets[0].cidr;
    const sites = [...new Set(targets.map((t) => t.site || 'added ranges'))];
    if (!sites.length) return 'the network';
    if (sites.length > 3) return `${sites[0]}, ${sites[1]} and ${sites.length - 2} more sites`;
    return sites.length === 1 ? sites[0] : `${sites.slice(0, -1).join(', ')} and ${sites[sites.length - 1]}`;
  };

  let offer = null; // /api/network/offer
  // The window open: the job being changed (or null), done for a step, now for a scan without a job, after for a saved job, every range listed, the ticked ones by CIDR, and the job's settings.
  let st = null;
  const groupOrder = () => [...new Set(st.ranges.map((r) => r.site))];
  const pickedRanges = () => st.ranges.filter((r) => st.picked.has(r.cidr));
  const addresses = () => pickedRanges().reduce((n, r) => n + r.size, 0);
  const choosable = (r) => r.scannable && !r.vpn; // what a site's tick or Choose every range takes: never a VPN connection by itself
  const inSite = (site) => st.ranges.filter((r) => r.site === site);
  const full = (list) => list.some(choosable) && list.filter(choosable).every((r) => st.picked.has(r.cidr));
  const some = (list) => list.some((r) => st.picked.has(r.cidr));
  const targets = () => pickedRanges().map((r) => ({ cidr: r.cidr, name: r.name, site: r.site === TYPED ? null : r.site }));
  const autoName = () => `Scan ${label(targets())}`;
  const whenWord = () => (st.when === 'keep' ? R.jobs.whenWords(st.job) : WHENS.find(([k]) => k === st.when)[1]);

  // --- The ranges, in the app's grid ---

  const tickOf = (r) => (r.scannable
    ? `<label class="tk"><input type="checkbox" data-nj-pick="${esc(r.cidr)}" aria-label="Choose ${esc(r.name)}"${st.picked.has(r.cidr) ? ' checked' : ''}></label>`
    : `<label class="tk" data-tip="${esc(TOO_BIG)}"><input type="checkbox" disabled aria-label="${esc(r.name)} is too large to scan"></label>`);
  const siteHead = (xs) => {
    const site = xs[0].site;
    const list = inSite(site);
    const on = full(list);
    return `<input type="checkbox" data-nj-site="${esc(site)}" aria-label="Choose every range in ${esc(site)}"${on ? ' checked' : ''}${!on && some(list) ? ' data-part' : ''}`
      + `${list.some(choosable) ? '' : ' disabled'}><b>${esc(site)}</b><span class="nj-about ell">${esc(xs[0].about)}</span>`;
  };
  const siteSide = (xs) => {
    const n = inSite(xs[0].site).filter((r) => st.picked.has(r.cidr)).length;
    return n ? `<span class="nj-gsum">${esc(`${n} chosen`)}</span>` : '';
  };
  const grid = R.grid({
    el: $('nj-grid'), key: 'netjob', headButton: false, group: { on: true, keys: ['site'] },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-nj-all aria-label="Choose every range"></label>', cell: tickOf },
    cols: [
      { key: 'name', label: 'Name', w: 260, on: true, fixed: true, nogroup: true, get: (r) => r.name,
        cell: (r) => `<span class="nj-rn"><b class="ell">${esc(r.name)}</b>${r.vpn ? `<span class="nj-vpn" data-tip="${esc(r.from)}">VPN</span>` : ''}</span>` },
      { key: 'cidr', label: 'Range', w: 150, on: true, nogroup: true, get: (r) => r.cidr, cell: (r) => `<span class="mono ell">${esc(r.cidr)}</span>` },
      { key: 'size', label: 'Addresses', w: 110, on: true, nogroup: true, get: (r) => r.size,
        cell: (r) => (r.scannable ? `<span>${r.size.toLocaleString()}</span>` : `<span class="muted" data-tip="${esc(TOO_BIG)}">Too large</span>`) },
      { key: 'site', label: 'Site', w: 150, get: (r) => r.site, group: { key: (r) => r.site, head: siteHead, side: siteSide, rank: (r) => groupOrder().indexOf(r.site) } },
    ],
    row: (r) => ` data-nj-row="${esc(r.cidr)}"`, rowClass: (r) => (st.picked.has(r.cidr) ? 'picked' : ''),
    empty: () => (st?.problem ? st.problem : 'No range matches. Try a site, a name or part of an address.'), loading: () => !offer, redraw: () => drawList(),
  });
  const shown = () => {
    const t = st.find.trim().toLowerCase();
    return st.ranges.filter((r) => !t || `${r.name} ${r.cidr} ${r.site} ${r.about}`.toLowerCase().includes(t));
  };
  // A site's group opens when one of its ranges is chosen or found.
  const unfold = (list) => new Set(list.map((r) => r.site)).forEach((site) => grid.fold(`netjob/${site}`, false));

  // --- Drawing ---

  // keepText: the Targets box as typed, while something in it is not a range.
  const drawList = (keepText = false) => {
    if (!st) return;
    grid.draw(offer ? shown() : []);
    $('nj-grid').querySelectorAll('[data-part]').forEach((b) => { b.indeterminate = true; });
    const all = $('nj-grid').querySelector('[data-nj-all]');
    if (all) {
      all.checked = full(st.ranges);
      all.indeterminate = !all.checked && st.picked.size > 0;
    }
    const scannable = st.ranges.filter((r) => r.scannable).length;
    $('nj-count').textContent = offer ? `${st.picked.size} of ${count(scannable, 'range')} chosen · ${addresses().toLocaleString()} addresses` : '';
    if (!keepText) $('nj-targets').value = pickedRanges().map((r) => r.cidr).join(', ');
    drawSide();
  };
  const namesOf = (list) => (list.length > 2 ? count(list.length, 'range') : list.map((r) => r.name).join(' and '));
  const drawSide = () => {
    if (!st.named) $('nj-name').value = autoName();
    const list = pickedRanges();
    const names = namesOf(list);
    const when = st.done ? 'each time the job runs' : whenWord().replace(/^Only /, '').replace(/^E/, 'e');
    $('nj-says').innerHTML = list.length
      ? esc(st.now ? `Scans ${names}, ${addresses().toLocaleString()} addresses, once. No job is made.` : `Scans ${names}, ${addresses().toLocaleString()} addresses, in ${label(targets())}, ${when}. `
        + (st.watch ? 'Between runs, each device found is checked every 15 minutes.' : 'Nothing is checked between runs.'))
        + (list.some((r) => r.vpn) ? `<span class="nj-warn">${svg('alert')}${esc(VPN_WARN)}</span>` : '')
      : esc(`Tick the ranges ${st.now ? 'to scan' : 'this job scans'}, or type them into Targets.`);
    const ready = list.length > 0 && (st.done || st.now || $('nj-name').value.trim().length > 0);
    $('nj-save').disabled = !ready;
    $('nj-run').disabled = !ready;
  };
  const whenOptions = () => [...WHENS, ...(st.when === 'keep' ? [['keep', R.jobs.whenWords(st.job)]] : [])]
    .map(([k, l]) => `<option value="${k}"${k === st.when ? ' selected' : ''}>${esc(l)}</option>`).join('');

  // --- Opening ---

  // Every range from the server's answer, then any of the job's own the answer no longer has (a subnet taken out of Active Directory), under their sites.
  const rangesOf = (given) => {
    const list = offer.groups.flatMap((g) => g.ranges.map((r) => ({ ...r, site: g.key, about: g.about })));
    given.filter((t) => !list.some((r) => r.cidr === t.cidr)).forEach((t) => list.push({ cidr: t.cidr, name: t.name, size: sizeOf(t.cidr), from: st.now ? 'Scanned before' : 'In this job',
      vpn: false, scannable: true, site: t.site || TYPED, about: t.site ? 'Not listed in Active Directory now' : 'Typed in by hand' }));
    return list;
  };
  const show = async (o) => {
    const scan = o.job ? o.job.steps.find((s) => s.kind === 'scan')?.scan : o.scan;
    const given = scan?.targets || [];
    const when = o.job ? (WHENS.some(([k]) => k === o.job.when) ? o.job.when : 'keep') : o.when || 'hand';
    st = { job: o.job || null, done: o.done || null, now: o.go || null, after: o.after || null, back: o.back || null, ranges: [], picked: new Set(given.map((t) => t.cidr)), find: '', problem: '',
      named: !!o.job, when, on: o.job ? o.job.on : true, watch: !!scan?.watch, deep: !!scan?.deep, timeout: scan?.timeout ?? 1000, pings: scan?.pings ?? 1, gap: scan?.gap ?? 0 };
    const own = !st.done && !st.now; // a job of its own: a name, a schedule and Turned on
    $('nj-title-text').textContent = st.now ? 'Scan now' : st.done ? 'Choose ranges' : o.job ? `Edit ${o.job.name}` : 'New scan job';
    ['nj-namef', 'nj-whenrow', 'nj-onf'].forEach((id) => { $(id).hidden = !own; });
    $('nj-watchrow').hidden = !!st.now;
    $('nj-save').hidden = st.now ? !st.after : !own;
    $('nj-save').textContent = st.now ? 'Make a scan job' : 'Save';
    $('nj-run').textContent = st.now ? 'Scan' : st.done ? 'Done' : 'Save and run';
    R.wayBack($('nj-cancel'), st.back && 'Scan now');
    $('nj-name').value = o.job?.name || '';
    $('nj-when').innerHTML = whenOptions();
    $('nj-on').checked = st.on;
    $('nj-watch').checked = st.watch;
    $('nj-deep').checked = st.deep;
    [['nj-timeout', st.timeout], ['nj-pings', st.pings], ['nj-gap', st.gap]].forEach(([id, v]) => { $(id).value = v; });
    $('nj-find').value = '';
    $('nj-sites').hidden = true;
    R.say('nj-terr', '');
    R.say('nj-problem', '');
    offer = null;
    drawList();
    if (!$('netjob-dialog').open) $('netjob-dialog').showModal();
    try {
      offer = await get('/api/network/offer');
    } catch (e) {
      offer = { groups: [] };
      st.problem = e.message;
    }
    $('nj-sites').hidden = !offer.siteProblem;
    $('nj-sites').textContent = offer.siteProblem ? `Active Directory sites are not listed: ${offer.siteProblem}` : '';
    st.ranges = rangesOf(given);
    // The first Scan now starts with this server's own networks chosen.
    if (st.now && !given.length) inSite('This server').filter(choosable).forEach((r) => st.picked.add(r.cidr));
    // Open: this server's networks, ranges typed in, and the sites with ranges chosen. The rest start closed, so many sites fit on one page.
    groupOrder().forEach((site) => grid.fold(`netjob/${site}`, !(site === 'This server' || site === TYPED || st.ranges.some((r) => r.site === site && st.picked.has(r.cidr)))));
    drawList();
    if (st.now) $('nj-run').focus(); // Enter scans what was scanned last
  };

  // --- What the window does ---

  const scanOf = () => ({ targets: targets(), timeout: st.timeout, pings: st.pings, gap: st.gap, watch: st.watch, deep: st.deep });
  const close = () => { $('netjob-dialog').close(); st = null; };
  const save = async (run) => {
    const old = st.job;
    const keep = st.when === 'keep';
    const name = $('nj-name').value.trim();
    const form = {
      id: old?.id || null, name, about: old?.about || '', on: st.on, steps: [{ kind: 'scan', pick: null, scan: scanOf() }],
      when: keep ? old.when : st.when, at: keep ? old.at : SIX.at, date: old?.date || null, day: keep ? old.day : SIX.day, monthDay: keep ? old.monthDay : SIX.monthDay,
      ends: old?.ends || 'never', until: old?.until || null, times: old?.times || 10, busy: old?.busy || 'skip', retry: old?.retry ?? 0, offline: old?.offline || 'wait',
      alert: old?.alert ?? true, run,
    };
    $('nj-save').disabled = true;
    $('nj-run').disabled = true;
    try {
      const r = await send('/api/jobs', form);
      const saved = old ? `${name} changed.` : `${name} saved in Jobs.`;
      if (r.run) toast(saved, `It started: scanning ${label(form.steps[0].scan.targets)}.`);
      else if (r.problem) toast(saved, `It did not run: ${r.problem}`, { tone: 'warn' });
      else toast(saved, `${whenWord()}.${st.on ? '' : ' It is turned off.'}`);
      const after = st.after;
      close();
      after?.(r.id);
    } catch (e) {
      R.say('nj-problem', e.message);
      drawSide();
    }
  };
  // Typed targets: each a range from /20 to /30. One not listed yet goes in Added by hand. Anything else is named under the box, and the ticks stay as they were.
  const readTargets = () => {
    const words = $('nj-targets').value.split(/[\s,;]+/).filter(Boolean);
    const bad = words.filter((w) => !normal(w));
    R.say('nj-terr', bad.length ? `Not a range: ${bad.join(', ')}. Type ranges from /20 to /30, such as 10.10.40.0/24.` : '');
    if (bad.length) return;
    const cidrs = [...new Set(words.map(normal))];
    cidrs.filter((c) => !st.ranges.some((r) => r.cidr === c)).forEach((c) => st.ranges.push({ cidr: c, name: c, size: sizeOf(c), from: 'Typed in', vpn: false, scannable: true,
      site: TYPED, about: 'Typed in by hand' }));
    st.picked = new Set(cidrs);
    unfold(pickedRanges());
    drawList();
  };

  const win = $('netjob-dialog');
  // A tick in a site's heading chooses the site; it doesn't open or close the group as a click on the rest of the heading does.
  win.addEventListener('click', (e) => { if (e.target.closest('input[data-nj-site]')) e.stopPropagation(); }, true);
  win.addEventListener('change', (e) => {
    if (!st) return;
    const t = e.target;
    if (t.dataset.njPick) { if (t.checked) st.picked.add(t.dataset.njPick); else st.picked.delete(t.dataset.njPick); drawList(); return; }
    if (t.dataset.njSite !== undefined) { inSite(t.dataset.njSite).filter(t.checked ? choosable : () => true).forEach((r) => (t.checked ? st.picked.add(r.cidr) : st.picked.delete(r.cidr))); drawList(); return; }
    if (t.matches('[data-nj-all]')) { st.ranges.filter(t.checked ? choosable : () => true).forEach((r) => (t.checked ? st.picked.add(r.cidr) : st.picked.delete(r.cidr))); drawList(); return; }
    if (t.id === 'nj-targets') { readTargets(); return; }
    if (t.id === 'nj-when') st.when = t.value;
    if (t.id === 'nj-on') st.on = t.checked;
    if (t.id === 'nj-watch') st.watch = t.checked;
    if (t.id === 'nj-deep') st.deep = t.checked;
    drawSide();
  });
  win.addEventListener('input', (e) => {
    if (!st) return;
    const t = e.target;
    if (t.id === 'nj-find') { st.find = t.value; if (st.find.trim()) unfold(shown()); drawList(true); }
    if (t.id === 'nj-name') { st.named = !!t.value.trim(); drawSide(); }
    const limits = { 'nj-timeout': ['timeout', 100, 10000], 'nj-pings': ['pings', 1, 5], 'nj-gap': ['gap', 0, 5000] }[t.id];
    if (limits) st[limits[0]] = Math.min(limits[2], Math.max(limits[1], Number(t.value) || limits[1]));
  });
  $('nj-close').addEventListener('click', close);
  const cancel = () => { if (st.back) show({ scan: scanOf(), go: st.back, after: st.after }).catch(oops); else close(); };
  $('nj-cancel').addEventListener('click', cancel);
  win.addEventListener('cancel', (e) => { if (e.target === win && st?.back) { e.preventDefault(); cancel(); } });
  const scanOnce = async () => {
    $('nj-save').disabled = true;
    $('nj-run').disabled = true;
    try {
      await st.now(scanOf(), `${count(addresses(), 'address', 'addresses')} in ${namesOf(pickedRanges())}.`);
      close();
    } catch (e) {
      R.say('nj-problem', e.message);
      drawSide();
    }
  };
  // Make a scan job, in Scan now: the same window as New scan job, with the ranges and settings kept, and a schedule.
  $('nj-save').addEventListener('click', () => { if (st.now) show({ scan: scanOf(), after: st.after, when: 'day', back: st.now }).catch(oops); else save(false); });
  $('nj-run').addEventListener('click', () => {
    if (st.now) { scanOnce(); return; }
    if (!st.done) { save(true); return; }
    const done = st.done;
    const scan = scanOf();
    close();
    done(scan);
  });
  win.addEventListener('close', () => { st = null; });

  R.netjob = {
    // A scan job: a new one (job null) or one that only scans. after(id) follows a save.
    open: ({ job = null, after = null } = {}) => show({ job, after }).catch(oops),
    // Scan now: go(scan, words) starts it, and the window stays with the reason if it can't. job(id) follows a job made from it; without job there is no Make a scan job.
    now: ({ scan, go, job }) => show({ scan, go, after: job }).catch(oops),
    // A Scan the network step of a bigger job: done(scan) gets its ranges and settings.
    step: ({ scan, done }) => show({ scan, done }).catch(oops),
    blank,
    label,
  };
})();
