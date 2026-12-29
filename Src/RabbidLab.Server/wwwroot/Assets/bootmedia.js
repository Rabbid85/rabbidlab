// Imaging's lists down the left, and two of them: New computers, started from the boot media, which wait here until someone approves them and picks their setup (InstallsApi.cs),
// and Boot media, which makes the USB drive, the ISO and the boot image (BootApi.cs). Setups is imaging.js, Images is images.js.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, say } = R;
  const LISTS = ['setups', 'computers', 'images', 'boot'];
  const VIA = { usb: 'USB drive', iso: 'ISO file', network: 'Network boot' };
  const may = () => has('jobs.manage');
  const confirmed = (act) => R.devices.confirmed(act);

  let at = null; // the list shown; null on a setup's page
  let boot = null; // /api/imaging/boot
  let news = null; // /api/imaging/new
  const rowsNow = () => (news ? [...news.waiting, ...news.installs] : []); // the computers that wait, then the ones approved in the last week
  let want = null; // what to do once the boot media is made: usb, iso or wim
  const picked = new Set();

  // --- New computers ---
  const modelOf = (c) => [c.maker, c.model].filter(Boolean).join(' ') || 'Unknown model';
  const nameOf = (c) => c.computer || (c.serial ? `Serial ${c.serial}` : modelOf(c));
  // One that was approved: how far the install is, then how its setup went.
  const DOING = { waiting: 'Approved', restarting: 'Approved', erasing: 'Erasing the disk', downloading: 'Downloading the image', applying: 'Installing Windows', starting: 'Starting Windows' };
  const going = (c) => c.state in DOING;
  const stateOf = (c) => {
    if (!c.computer) return c.here ? ['waiting', 'Waiting for approval'] : ['offline', 'Not responding'];
    if (going(c)) return ['run', `${DOING[c.state]}${c.percent && ['downloading', 'applying'].includes(c.state) ? `, ${c.percent}%` : ''}`];
    if (c.state === 'failed') return ['bad', 'Failed'];
    if (c.run?.state === 'running') return ['run', `Setting up, step ${c.run.at + 1} of ${c.run.steps}`];
    return c.run?.state === 'failed' ? ['bad', 'Setup failed'] : ['online', 'Done'];
  };
  const whyOf = (c) => c.problem || (c.run?.state === 'failed' ? c.run.problem : '') || '';
  const canApprove = (c) => !!news?.canApprove && !c.computer && c.here;
  const time = (iso) => new Date(iso).getTime();
  const grid = R.grid({
    el: $('im-pc-table'), key: 'imaging-new', sort: { key: 'started', dir: -1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-pc-tick-all aria-label="Select all"></label>',
      cell: (c) => `<label class="tk"><input type="checkbox" data-pc-tick="${esc(c.id)}" aria-label="Select ${esc(nameOf(c))}"${picked.has(c.id) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'serial', label: 'Computer', w: 200, fixed: true, get: nameOf, cell: (c) => `<div class="who"><span class="pic">${svg('laptop')}</span><b class="ell">${esc(nameOf(c))}</b></div>` },
      { key: 'model', label: 'Model', w: 170, on: true, get: modelOf },
      { key: 'state', label: 'State', w: 210, on: true, get: (c) => stateOf(c)[1], cell: (c) => `<span class="state ${stateOf(c)[0]}"${whyOf(c) ? ` data-tip="${esc(whyOf(c))}"` : ''}>${esc(stateOf(c)[1])}</span>` },
      { key: 'setup', label: 'Setup', w: 150, on: true, get: (c) => c.setupName || '',
        cell: (c) => (canApprove(c) ? `<button type="button" class="small primary" data-pc-approve="${esc(c.id)}">Approve…</button>` : `<span class="ell">${esc(c.setupName || '')}</span>`) },
      { key: 'via', label: 'Started from', w: 120, on: true, get: (c) => VIA[c.via] || 'Boot media' },
      { key: 'mac', label: 'MAC address', w: 160, on: true, get: (c) => c.mac || '', cell: (c) => `<span class="mono muted">${esc(c.mac || '')}</span>` },
      { key: 'address', label: 'IP address', w: 130, get: (c) => c.address || '', cell: (c) => `<span class="mono muted">${esc(c.address || '')}</span>` },
      { key: 'started', label: 'Started', w: 130, on: true, nofilter: true, get: (c) => time(c.started), text: (c) => c.started, cell: (c) => `<span class="muted">${esc(R.when(c.started))}</span>` },
    ],
    row: (c) => ` data-pc-row="${esc(c.id)}" tabindex="0"`,
    rowClass: (c) => `${picked.has(c.id) ? 'picked' : ''}${panel.shows('newpc', c.id) ? ' dw-on' : ''}`,
    empty: () => 'No new computers. A computer started from the boot media shows up here.',
    loading: () => !news, redraw: () => drawPcs(),
  });
  const drawTicks = () => {
    R.grid.ticks($('im-pc-table'), 'pcTick', picked);
    const b = $('im-pc-act');
    b.disabled = !picked.size;
    b.dataset.tip = picked.size ? '' : 'Select computers first';
    b.querySelector('.cnt').hidden = !picked.size;
    b.querySelector('.cnt').textContent = picked.size;
    grid.recount();
  };
  const drawPcs = () => {
    const rows = rowsNow();
    if (news) {
      $('im-n-new').textContent = news.waiting.length || '';
      for (const id of picked) if (!rows.some((c) => c.id === id)) picked.delete(id);
    }
    if (at !== 'computers') return;
    grid.tools($('im-pc-tools'), $('im-pc-rows'));
    grid.draw(rows);
    drawTicks();
    const open = panel.is('newpc') && rows.find((c) => panel.shows('newpc', c.id));
    if (open) openPc(open, true);
    else if (panel.is('newpc')) panel.close();
  };
  const gb = (n) => `${Math.round(n / 1e9).toLocaleString()} GB`;
  const diskOf = (d) => `${d.name || 'Disk'}, ${gb(d.size)}`;
  let shownPc = ''; // the open panel as it was drawn, so an update that changes nothing leaves it alone
  const openPc = (c, again = false) => {
    const why = whyOf(c);
    const says = c.computer ? (going(c) ? 'Its disk is being erased and set up. Keep it plugged in and on the network cable.' : c.state === 'done' ? 'It is in Devices now, approved.' : 'Start it from the boot media to try again.')
      : `Nothing on it has been changed.${c.here ? '' : ' It stopped responding: start it from the boot media again to approve it.'}`;
    const facts = [['Serial number', c.serial || 'None'], ['Model', modelOf(c)], !c.computer && ['Memory', c.memory ? `${Math.round(c.memory / 1073741824)} GB` : 'Unknown'], c.disks && ['Disks', c.disks.map(diskOf).join('; ') || 'None found'],
      ['MAC address', c.mac || 'Unknown'], ['IP address', c.address || 'Unknown'], c.by && ['Approved by', c.by], c.finished && ['Finished', R.when(c.finished)], c.heard && ['Last response', R.when(c.heard)]].filter(Boolean);
    const html = head('laptop', nameOf(c), modelOf(c))
      + (may() ? `<div class="dw-bar">${canApprove(c) ? `<button type="button" class="primary dw-edit" data-pc-yes>${svg('check')}<span>Approve…</span></button>` : ''}${going(c) ? '' : qa('data-pc-del', 'trash', 'Remove from list')}</div>` : '')
      + strip([['State', `<span class="state ${stateOf(c)[0]}">${esc(stateOf(c)[1])}</span>`], c.setupName ? ['Setup', esc(c.setupName)] : ['Started from', esc(VIA[c.via] || 'Boot media')], ['Started', esc(R.when(c.started))]])
      + (why ? `<p class="hint problem">${esc(why)}</p>` : '')
      + section('Details', `<dl class="im-facts">${facts.map(([k, v]) => `<div><dt>${k}</dt><dd>${esc(v)}</dd></div>`).join('')}</dl>`)
      + `<p class="im-under">${says}</p>`;
    if (again && html === shownPc) return;
    shownPc = html;
    const scroll = panel.body.scrollTop;
    panel.body.innerHTML = html;
    if (again) panel.body.scrollTop = scroll;
    else panel.open('newpc', c.id);
    document.querySelectorAll('#im-pc-table [data-pc-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('newpc', el.dataset.pcRow)));
  };
  const readPcs = async () => { news = await get('/api/imaging/new'); drawPcs(); };

  // --- Approve a new computer: its setup, its name, and the disk to erase when it has more than one ---
  let approving = null;
  const approveReady = () => { $('im-ap-go').disabled = !$('im-ap-setup').value || !$('im-ap-name').value.trim() || (approving.disks?.length > 1 && !$('im-ap-disk').value); };
  const openApprove = async (c) => {
    let setups;
    try {
      const got = await get('/api/imaging');
      setups = got.setups.filter((s) => got.images.some((i) => i.id === s.image)).map((s) => ({ ...s, from: got.images.find((i) => i.id === s.image).name }));
    } catch (e) { oops(e); return; }
    approving = c;
    const disks = c.disks || [];
    $('im-ap-title').textContent = `Approve ${c.serial ? `serial ${c.serial}` : modelOf(c)}`;
    $('im-ap-lead').textContent = `${modelOf(c)}, started from ${{ usb: 'the USB drive', iso: 'the ISO file', network: 'the network' }[c.via] || 'the boot media'}. Approving it erases its disk, puts Windows on it and runs the setup.`;
    $('im-ap-setup').innerHTML = setups.length ? setups.map((s) => `<option value="${esc(s.id)}">${esc(`${s.name}, from ${s.from}`)}</option>`).join('') : '<option value="">No setup has an image</option>';
    $('im-ap-name').value = '';
    $('im-ap-disk').innerHTML = `<option value="">Select the disk to erase</option>${disks.map((d) => `<option value="${d.number}">${esc(`Disk ${d.number}: ${diskOf(d)}`)}</option>`).join('')}`;
    for (const id of ['im-ap-disk', 'im-ap-disk-label']) $(id).hidden = disks.length < 2;
    $('im-ap-how').textContent = `${disks.length === 1 ? `Everything on ${diskOf(disks[0])} is erased. ` : ''}The computer joins Devices with this name, already approved. Windows asks for its first account when it starts.`;
    say('im-ap-problem', setups.length ? '' : 'Select an image on a setup’s page first, under Setups.');
    approveReady();
    $('im-ap-dialog').showModal();
    $('im-ap-name').focus();
  };
  const approve = async () => {
    const c = approving;
    const name = $('im-ap-name').value.trim().toUpperCase();
    R.doing($('im-ap-go'), 'Approving');
    try {
      await confirmed(() => send(`/api/imaging/new/${encodeURIComponent(c.id)}/approve`, { setup: $('im-ap-setup').value, name, disk: $('im-ap-disk').value ? Number($('im-ap-disk').value) : null }));
      $('im-ap-dialog').close();
      if (panel.is('newpc')) panel.close();
      toast(`${name} is approved.`, `It is being set up with ${$('im-ap-setup').selectedOptions[0].textContent}.`);
      await readPcs();
    } catch (e) {
      if (!e.cancelled) say('im-ap-problem', e.message);
    }
    R.doing($('im-ap-go'));
    approveReady();
  };
  $('im-ap-go').addEventListener('click', approve);
  $('im-ap-cancel').addEventListener('click', () => $('im-ap-dialog').close());
  for (const id of ['im-ap-setup', 'im-ap-disk']) $(id).addEventListener('change', approveReady);
  $('im-ap-name').addEventListener('input', approveReady);
  $('im-ap-name').addEventListener('keydown', (e) => { if (e.key === 'Enter' && !$('im-ap-go').disabled) approve(); });

  const remove = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    const finished = list.every((c) => c.computer);
    const says = finished ? `${one ? 'It is' : 'They are'} taken off this list. A computer that was set up stays in Devices.`
      : `${one ? 'It is' : 'They are'} taken off the list. Nothing on ${one ? 'it' : 'them'} is changed, and starting ${one ? 'it' : 'one'} from the boot media again adds it back.`;
    sure(one ? `Remove ${nameOf(list[0])}?` : `Remove ${list.length} computers?`, says, 'Remove', async () => {
      let failed = '';
      for (const c of list) {
        try {
          await send(`/api/imaging/${c.computer ? 'installs' : 'new'}/${encodeURIComponent(c.id)}/remove`);
        } catch (e) { failed ||= e.message; }
      }
      if (panel.is('newpc')) panel.close();
      await readPcs().catch(() => {});
      if (failed) toast('Could not remove every computer.', failed, { tone: 'warn' });
      else toast(one ? 'Computer removed.' : `${list.length} computers removed.`, one ? nameOf(list[0]) : '');
    });
  };
  $('im-pc-table').addEventListener('click', (e) => {
    const ticked = R.grid.tick(e, $('im-pc-table'), 'pcTick', picked);
    if (ticked !== null) {
      if (ticked) drawTicks();
      return;
    }
    const row = e.target.closest('[data-pc-row]');
    const c = row && rowsNow().find((x) => x.id === row.dataset.pcRow);
    if (!c) return;
    if (e.target.closest('[data-pc-approve]')) { openApprove(c); return; }
    if (panel.shows('newpc', c.id)) panel.close();
    else openPc(c);
  });
  $('im-pc-act').addEventListener('click', () => {
    const rows = rowsNow().filter((c) => picked.has(c.id));
    const ready = rows.length === 1 && canApprove(rows[0]);
    R.actions.open($('im-pc-act'), {
      items: [...(news.canApprove ? [{ act: 'approve', label: 'Approve…', disabled: !ready }] : []), { act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(may() ? ['-', { act: 'remove', label: 'Remove from list…', hint: String(rows.length), danger: true }] : [])],
      pick: (act) => {
        if (act === 'clear') { picked.clear(); drawTicks(); } else if (act === 'export') grid.csv(grid.sorted(rows), 'new-computers-ticked');
        else if (act === 'approve') openApprove(rows[0]);
        else if (act === 'remove') remove(rows);
      },
    });
  });
  panel.el.addEventListener('click', (e) => {
    const c = panel.is('newpc') && rowsNow().find((x) => panel.shows('newpc', x.id));
    if (!c) return;
    if (e.target.closest('[data-pc-del]')) remove([c]);
    else if (e.target.closest('[data-pc-yes]')) openApprove(c);
  });

  // --- Boot media ---
  const mb = (n) => `${Math.round(n / 1048576).toLocaleString()} MB`;
  const card = (icon, title, about, act, label, on) => `<section class="card dp-card"><div class="dp-head"><span class="big-ic ember">${svg(icon)}</span><div class="dp-title"><b>${title}</b><span>${about}</span></div>`
    + ((act === 'usb' ? boot.canUsb : boot.canManage) ? `<button type="button" class="ds-btn" data-boot="${act}"${on ? '' : ' disabled'}>${svg(act === 'usb' ? 'save' : 'download')}${label}</button>` : '') + '</div></section>';
  // Why it can't be made here at all, or null.
  const never = () => (!boot.supported ? 'Boot media can only be made on a Windows server, with Microsoft\'s ADK. This server is not running Windows.'
    : !boot.https ? 'Boot media trusts this server by its HTTPS certificate, and the console is not using HTTPS. Set up a certificate first.' : null);
  const drawBoot = () => {
    if (at !== 'boot') return;
    const el = $('im-boot');
    if (!boot) { el.innerHTML = ''; R.skeleton(el, 'cards', 3); return; }
    const no = never();
    const on = !no && boot.adk && !boot.step;
    el.innerHTML = (no ? `<p class="hint problem">${esc(no)}</p>` : '')
      + (!no && !boot.adk ? card('box', 'Windows ADK', 'Boot media is made with Microsoft\'s Windows ADK and its Windows PE add-on. They are downloaded from Microsoft and installed on this server.', 'adk', 'Install the ADK', !boot.step) : '')
      + (boot.problem ? `<p class="hint problem">${esc(boot.problem)}</p>` : '')
      + card('save', 'USB drive', 'Start a new computer from it, and it connects to this server. Works on any network, with nothing to set up first.', 'usb', 'Make a USB drive…', on)
      + card('download', 'ISO file', `For a virtual machine, or to make a USB drive with a tool of your own.${boot.ready ? ` ${mb(boot.iso)}.` : ''}`, 'iso', 'Download the ISO', on)
      + card('globe', 'Boot image for your own network boot server', `A WIM file for Windows Deployment Services or another network boot server you already run.${boot.ready ? ` ${mb(boot.wim)}.` : ''}`, 'wim', 'Download the boot image', on)
      + `<p class="im-under">Every one is Windows PE from Microsoft's ADK with Rabbid Lab's imaging tool, so Secure Boot stays on. It trusts only ${esc(boot.server)}'s certificate and holds no password.${boot.ready ? ` Made ${esc(R.when(boot.made))}.` : ''}</p>`;
    R.busy(el, boot.step ? `${boot.step}…` : '', 'This takes several minutes.');
  };
  const download = (what) => {
    const a = document.createElement('a');
    a.href = `/api/imaging/boot/${what}`;
    a.download = '';
    document.body.append(a);
    a.click();
    a.remove();
  };
  // Microsoft signs its boot manager with a 2011 certificate and a 2023 one, and a computer has to trust the one it gets.
  const pickIso = () => R.actions.open($('im-boot').querySelector('[data-boot=iso]'), {
    items: [{ act: 'iso', label: 'For most computers', hint: '2011 certificate' }, { act: 'iso2023', label: 'For computers that refuse it', hint: '2023 certificate' }], pick: download });
  const act = (what) => (what === 'usb' ? openUsb() : what === 'iso' ? pickIso() : download(what));
  const readBoot = async () => {
    const was = boot?.step;
    boot = await get('/api/imaging/boot');
    drawBoot();
    if (!was || boot.step) return;
    if (boot.problem) { want = null; return; }
    if (want === 'adk') { want = null; toast('The Windows ADK is installed.', 'Boot media can be made now.'); return; }
    if (!boot.ready) return;
    const next = want;
    want = null;
    toast('The boot media is ready.');
    if (next && at === 'boot') act(next);
  };
  const begin = async (what) => {
    try {
      await confirmed(() => send(what === 'adk' ? '/api/imaging/boot/adk' : '/api/imaging/boot/make'));
      want = what;
      await readBoot();
      following.now();
    } catch (e) {
      if (!e.cancelled) toast(what === 'adk' ? 'Could not install the ADK.' : 'Could not make the boot media.', e.message, { tone: 'warn' });
    }
  };
  $('im-boot').addEventListener('click', (e) => {
    const what = e.target.closest('[data-boot]')?.dataset.boot;
    if (!what) return;
    if (what === 'adk') {
      sure('Install the Windows ADK?', `The Deployment Tools and the Windows PE add-on are downloaded from Microsoft and installed on ${boot.server}. They take several GB of disk space. Installing them accepts Microsoft's license terms.`, 'Install', () => begin('adk'));
    } else if (boot.ready) act(what);
    else begin(what);
  });

  // --- Make a USB drive: a computer with the client, and a USB drive in it ---
  let drives = [];
  const usbProblem = (text) => say('im-usb-problem', text);
  const usbHow = () => {
    $('im-usb-how').textContent = $('im-usb-for').value ? 'For a computer that refuses the other kind and shows no second entry for it in its boot menu.'
      : 'It has a partition for each of Microsoft\'s Secure Boot certificates, 2011 and 2023. If a computer refuses it, select the second entry for the USB drive in the boot menu.';
  };
  const usbReady = () => { $('im-usb-go').disabled = !$('im-usb-drive').value; };
  const loadDrives = async () => {
    const box = $('im-usb-drive');
    const id = $('im-usb-pc').value;
    drives = [];
    usbProblem('');
    box.innerHTML = `<option value="">${id ? 'Looking for USB drives…' : 'Select a computer first'}</option>`;
    usbReady();
    if (!id) return;
    try {
      const got = await get(`/api/clients/${encodeURIComponent(id)}/tools/drives`);
      if ($('im-usb-pc').value !== id) return;
      drives = got.drives.filter((d) => d.kind === 'usb' && d.size > 0);
      box.innerHTML = drives.length ? `<option value="">Select a USB drive</option>${drives.map((d) => `<option value="${esc(d.drive)}">${esc(`${d.drive} ${[d.label || d.disk || 'USB drive', `${Math.round(d.size / 1e9)} GB`].join(', ')}`)}</option>`).join('')}`
        : '<option value="">No USB drive found</option>';
      if (!drives.length) usbProblem('Plug a USB drive into that computer, then select the computer again.');
    } catch (e) {
      box.innerHTML = '<option value="">No USB drive found</option>';
      usbProblem(e.message);
    }
  };
  const openUsb = async () => {
    let list;
    let here;
    try {
      [list, here] = await Promise.all([get('/api/clients'), get('/api/clients/here').catch(() => null)]);
    } catch (e) { oops(e); return; }
    const on = list.filter((c) => c.approved && c.online).sort((a, b) => a.computer.localeCompare(b.computer));
    $('im-usb-pc').innerHTML = `<option value="">${on.length ? 'Select a computer' : 'No computers online'}</option>${on.map((c) => `<option value="${esc(c.id)}">${esc(`${c.computer}${c.id === here?.seat?.id ? ' (this computer)' : ''}`)}</option>`).join('')}`;
    if (on.some((c) => c.id === here?.seat?.id)) $('im-usb-pc').value = here.seat.id;
    $('im-usb-for').value = '';
    usbHow();
    $('im-usb-dialog').showModal();
    loadDrives();
  };
  const follow = async (job, name) => {
    toast('Making the USB drive…', name, { stay: true, tone: 'work' });
    for (;;) {
      await new Promise((r) => { setTimeout(r, 3000); });
      let t;
      try {
        t = (await get(`/api/devices/jobs/${encodeURIComponent(job)}`)).targets[0];
      } catch { continue; }
      if (t.state === 'waiting' || t.state === 'running') continue;
      if (t.state === 'done') { toast('The USB drive is ready.', 'Start a new computer from it, from its boot menu (F12 on a Dell).'); return; }
      const out = await get(`/api/devices/jobs/${encodeURIComponent(job)}/output/${encodeURIComponent(t.client)}`).catch(() => null);
      toast('Could not make the USB drive.', t.problem || (out?.output?.[0] || '').trim().split('\n').pop() || 'See it in the Queue.', { tone: 'warn' });
      return;
    }
  };
  $('im-usb-pc').addEventListener('change', loadDrives);
  $('im-usb-drive').addEventListener('change', usbReady);
  $('im-usb-for').addEventListener('change', usbHow);
  $('im-usb-cancel').addEventListener('click', () => $('im-usb-dialog').close());
  $('im-usb-go').addEventListener('click', async () => {
    const d = drives.find((x) => x.drive === $('im-usb-drive').value);
    if (!d) return;
    const pc = $('im-usb-pc').selectedOptions[0].textContent;
    $('im-usb-go').disabled = true;
    try {
      const { job } = await confirmed(() => send('/api/imaging/boot/usb', { client: $('im-usb-pc').value, drive: d.drive, size: d.size, only2023: !!$('im-usb-for').value }));
      $('im-usb-dialog').close();
      follow(job, `${d.drive} on ${pc.replace(' (this computer)', '')}`);
    } catch (e) {
      if (!e.cancelled) usbProblem(e.message);
      usbReady();
    }
  });

  // --- The lists down the left ---
  const shown = () => (at === 'computers' || at === 'boot') && !$('page-imaging').hidden;
  const read = async () => {
    if (at === 'boot') { await readBoot(); return boot; }
    return get('/api/imaging/new');
  };
  const following = R.live({ page: shown, every: () => (at === 'boot' && !boot?.step ? 15000 : 3000), areas: () => [$('im-computers')], read, now: () => (at === 'boot' ? boot : news),
    draw: (got) => { if (at === 'computers') { news = got; drawPcs(); } } });
  document.addEventListener('rabbidlab:show', (e) => {
    if (e.detail[0] !== 'imaging') { at = null; return; }
    const sub = e.detail[2]?.[0];
    at = !sub ? 'setups' : LISTS.includes(sub) ? sub : null;
    if (!at) return;
    for (const l of LISTS) {
      $(`im-${l}`).hidden = l !== at;
      const a = document.querySelector(`#im-nav [data-im-list="${l}"]`);
      if (l === at) a.setAttribute('aria-current', 'page');
      else a.removeAttribute('aria-current');
    }
    if (at !== 'computers' && panel.is('newpc')) panel.close();
    drawBoot();
    drawPcs();
    if (at === 'boot') readBoot().catch(oops);
    readPcs().catch(() => {});
  });

  // On Overview (home-pages.js).
  R.homePart('imaging', {
    group: 'Lab', title: 'Imaging', icon: 'disk', about: 'Computers being set up, and the last ones', can: () => has('jobs.view') || has('jobs.manage'), open: ['Imaging', '#imaging'],
    cols: ['Computer', 'Status', 'Setup', 'Started'], none: 'No computer is being set up.', every: 10000, read: () => get('/api/imaging/new'),
    rows: (got) => [...got.waiting, ...got.installs].map((c) => ({ id: c.id, tone: { bad: 'bad', run: 'warn', waiting: 'warn' }[stateOf(c)[0]] || '', icon: 'laptop', name: nameOf(c), v: [stateOf(c)[1], c.setupName, { at: c.started }] })),
    go: (id) => R.after('#imaging/computers', () => news, () => { const c = rowsNow().find((x) => x.id === id); if (c) openPc(c); }),
  });
})();
