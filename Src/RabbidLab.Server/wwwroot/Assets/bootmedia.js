// Imaging's lists down the left, and two of them: New computers, started from the boot media and waiting, and Boot media, which makes the USB drive, the ISO and the boot image (BootApi.cs). Setups is imaging.js, Images is images.js.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, sure, get, send, count, oops, head, section, strip, qa, say } = R;
  const LISTS = ['setups', 'computers', 'images', 'boot'];
  const VIA = { usb: 'USB drive', iso: 'ISO file', network: 'Network boot' };
  const may = () => has('jobs.manage');
  const confirmed = (act) => R.devices.confirmed(act);

  let at = null; // the list shown; null on a setup's page
  let boot = null; // /api/imaging/boot
  let pcs = null; // /api/imaging/new
  let want = null; // what to do once the boot media is made: usb, iso or wim
  const picked = new Set();

  // --- New computers ---
  const modelOf = (c) => [c.maker, c.model].filter(Boolean).join(' ') || 'Unknown model';
  const nameOf = (c) => (c.serial ? `Serial ${c.serial}` : modelOf(c));
  const stateOf = (c) => (c.here ? ['waiting', 'Waiting'] : ['offline', 'Not responding']);
  const time = (iso) => new Date(iso).getTime();
  const grid = R.grid({
    el: $('im-pc-table'), key: 'imaging-new', sort: { key: 'started', dir: -1 },
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-pc-tick-all aria-label="Select all"></label>',
      cell: (c) => `<label class="tk"><input type="checkbox" data-pc-tick="${esc(c.id)}" aria-label="Select ${esc(nameOf(c))}"${picked.has(c.id) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'serial', label: 'Computer', w: 230, fixed: true, get: nameOf, cell: (c) => `<div class="who"><span class="pic">${svg('laptop')}</span><b class="ell">${esc(nameOf(c))}</b></div>` },
      { key: 'model', label: 'Model', w: 200, on: true, get: modelOf },
      { key: 'state', label: 'State', w: 140, on: true, get: (c) => stateOf(c)[1], cell: (c) => `<span class="state ${stateOf(c)[0]}">${stateOf(c)[1]}</span>` },
      { key: 'via', label: 'Started from', w: 120, on: true, get: (c) => VIA[c.via] || 'Boot media' },
      { key: 'mac', label: 'MAC address', w: 160, on: true, get: (c) => c.mac || '', cell: (c) => `<span class="mono muted">${esc(c.mac || '')}</span>` },
      { key: 'address', label: 'IP address', w: 130, get: (c) => c.address || '', cell: (c) => `<span class="mono muted">${esc(c.address || '')}</span>` },
      { key: 'started', label: 'Started', w: 130, on: true, nofilter: true, get: (c) => time(c.started), text: (c) => c.started, cell: (c) => `<span class="muted">${esc(R.when(c.started))}</span>` },
    ],
    row: (c) => ` data-pc-row="${esc(c.id)}" tabindex="0"`,
    rowClass: (c) => `${picked.has(c.id) ? 'picked' : ''}${panel.shows('newpc', c.id) ? ' dw-on' : ''}`,
    empty: () => 'No new computers. A computer started from the boot media shows up here.',
    loading: () => !pcs, redraw: () => drawPcs(),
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
    if (pcs) {
      $('im-n-new').textContent = pcs.length || '';
      for (const id of picked) if (!pcs.some((c) => c.id === id)) picked.delete(id);
    }
    if (at !== 'computers') return;
    grid.tools($('im-pc-tools'), $('im-pc-rows'));
    grid.draw(pcs || []);
    drawTicks();
  };
  const openPc = (c) => {
    panel.body.innerHTML = head('laptop', nameOf(c), modelOf(c)) + (may() ? `<div class="dw-bar">${qa('data-pc-del', 'trash', 'Remove from list')}</div>` : '')
      + strip([['State', `<span class="state ${stateOf(c)[0]}">${stateOf(c)[1]}</span>`], ['Started from', esc(VIA[c.via] || 'Boot media')], ['Started', esc(R.when(c.started))]])
      + section('Details', `<dl class="im-facts">${[['Serial number', c.serial || 'None'], ['Model', modelOf(c)], ['Memory', c.memory ? `${Math.round(c.memory / 1073741824)} GB` : 'Unknown'],
        ['MAC address', c.mac || 'Unknown'], ['IP address', c.address || 'Unknown'], ['Last response', R.when(c.heard)]].map(([k, v]) => `<div><dt>${k}</dt><dd>${esc(v)}</dd></div>`).join('')}</dl>`)
      + '<p class="im-under">Nothing on it has been changed, and Windows cannot be installed on it from here yet.</p>';
    panel.open('newpc', c.id);
    document.querySelectorAll('#im-pc-table [data-pc-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('newpc', el.dataset.pcRow)));
  };
  const remove = (list) => {
    if (!list.length) return;
    const one = list.length === 1;
    sure(one ? `Remove ${nameOf(list[0])}?` : `Remove ${list.length} computers?`, `${one ? 'It is' : 'They are'} taken off the list. Nothing on ${one ? 'it' : 'them'} is changed, and starting ${one ? 'it' : 'one'} from the boot media again adds it back.`, 'Remove', async () => {
      let failed = '';
      for (const c of list) {
        try {
          await send(`/api/imaging/new/${encodeURIComponent(c.id)}/remove`);
        } catch (e) { failed ||= e.message; }
      }
      if (panel.is('newpc')) panel.close();
      pcs = await get('/api/imaging/new').catch(() => pcs);
      drawPcs();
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
    const c = row && pcs.find((x) => x.id === row.dataset.pcRow);
    if (!c) return;
    if (panel.shows('newpc', c.id)) panel.close();
    else openPc(c);
  });
  $('im-pc-act').addEventListener('click', () => {
    const rows = pcs.filter((c) => picked.has(c.id));
    R.actions.open($('im-pc-act'), {
      items: [{ act: 'export', label: 'Export selected' }, { act: 'clear', label: 'Clear selection' }, ...(may() ? ['-', { act: 'remove', label: 'Remove from list…', hint: String(rows.length), danger: true }] : [])],
      pick: (act) => {
        if (act === 'clear') { picked.clear(); drawTicks(); } else if (act === 'export') grid.csv(grid.sorted(rows), 'new-computers-ticked');
        else if (act === 'remove') remove(rows);
      },
    });
  });
  panel.el.addEventListener('click', (e) => {
    if (panel.is('newpc') && e.target.closest('[data-pc-del]')) remove((pcs || []).filter((c) => panel.shows('newpc', c.id)));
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
      toast('Could not make the USB drive.', t.problem || (out?.output?.[0] || '').trim().split('\n').pop() || 'See the job under Run history.', { tone: 'warn' });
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
  const following = R.live({ page: shown, every: () => (at === 'boot' && !boot?.step ? 15000 : 3000), areas: () => [$('im-computers')], read, now: () => (at === 'boot' ? boot : pcs),
    draw: (got) => { if (at === 'computers') { pcs = got; drawPcs(); } } });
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
    get('/api/imaging/new').then((got) => { pcs = got; drawPcs(); }).catch(() => {});
  });
})();
