// The window that Restart, Install updates and Turn on BitLocker open, from Overview and from Devices: every computer in a list to filter, sort and tick, or only the question for one computer.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, get, send, toast, say, many, names, count, BRAKE } = R;
  const D = R.devices;
  const box = $('fix-dialog');
  const TIMES = [['0', 'Now'], ['1', 'In 1 minute'], ['5', 'In 5 minutes'], ['10', 'In 10 minutes'], ['15', 'In 15 minutes'], ['30', 'In 30 minutes'], ['60', 'In 1 hour'], ['120', 'In 2 hours'], ['240', 'In 4 hours'], ['480', 'In 8 hours']];
  $('fix-when').innerHTML = TIMES.map(([k, l]) => `<option value="${k}">${l}</option>`).join('');

  let st = null; // while the window is open: { kind, on (its computers), one (only one), picked (the ticked ones, by id), sending }
  const off = (c) => D.stateOf(c) === 'offline';
  const user = (c) => (off(c) ? '' : c.user || '');
  const called = (on) => (on.length === 1 ? on[0].computer : many(on.length));

  // --- The three things it does ---
  // Sends it as a job of the computers' own, and opens that job.
  const run = (kind, sent) => async (on) => {
    const made = await send('/api/devices/run', { kind, clients: on.map((c) => c.id), count: on.length, ...(kind === 'restart' ? { timer: Number($('fix-when').value) } : {}) });
    return () => {
      toast(sent, `On ${names(on)}.`, { action: { label: 'Queue', run: () => R.queue.open(`device:${made.id}`) } });
      return R.waiting.on() ? null : D.openJob(made.id);
    };
  };
  const KINDS = {
    restart: { title: (on) => `Restart ${on}?`, go: 'Restart', send: run('restart', 'Restart requested.'),
      says: (on) => {
        const at = $('fix-when').value;
        const here = on.filter((c) => !off(c));
        const n = here.filter(user).length;
        const who = n === 1 ? `${here.find(user).user} is signed in and` : `${n} people are signed in and`;
        const people = !here.length ? '' : !n ? 'Nobody is signed in.' : at === '0' ? `${who} ${n === 1 ? 'loses' : 'lose'} any unsaved work.` : `${who} ${n === 1 ? 'gets' : 'get'} a warning now, with time to save.`;
        return people + D.later(on, at === '0' ? 'within 15 minutes' : 'within a day');
      } },
    updates: { title: (on) => `Install updates on ${on}?`, go: 'Install', send: run('updates', 'Update installation started.'),
      says: (on) => {
        const n = on.every((c) => c.inventory?.missing > 0) ? on.reduce((sum, c) => sum + c.inventory.missing, 0) : 0;
        return `${n ? `${count(n, 'update')} will be` : 'All missing updates are'} downloaded and installed. Nothing restarts by itself.${D.later(on, 'within a day')}`;
      } },
    bitlocker: { title: (on) => `Turn on BitLocker on ${on}?`, go: 'Turn on',
      says: (on) => {
        const n = on.filter(off).length;
        return `The Windows drive is encrypted while people keep working. The recovery key is saved in Active Directory.${n ? ` ${n === on.length ? (n === 1 ? 'The computer is' : 'The computers are') : `${n} ${n === 1 ? 'is' : 'are'}`} offline and ${n === 1 ? 'starts' : 'start'} when back online.` : ''}`;
      },
      // A job of its own, run once: its name has the time, as two jobs can't have the same one.
      send: async (on) => {
        const time = new Date().toLocaleString([], { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
        const r = await send('/api/jobs', { name: `Turn on BitLocker on ${called(on)}, ${time}`, on: true, steps: [{ kind: 'bitlocker' }], clients: on.map((c) => c.id), when: 'now', offline: 'wait', fails: 'stop', alert: true });
        return () => (r.problem ? toast('BitLocker was not turned on.', r.problem, { tone: 'warn' }) : toast(`Turning on BitLocker on ${called(on)}.`));
      } },
  };

  // --- The list ---
  const ell = (text, cls = '') => `<span class="ell ${cls}">${esc(text)}</span>`;
  const group = (c) => R.groups.name(c.group) || 'No group';
  const since = (c) => (off(c) ? 0 : Date.parse(c.inventory?.started) || 0);
  const grid = R.grid({
    el: $('fix-table'), key: () => `fix-${st?.kind}`, sort: { key: 'name', dir: 1 }, picked: () => (st ? matching().filter((c) => st.picked.has(c.id)).length : 0),
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-fix-tick-all aria-label="Select all"></label>',
      cell: (c) => `<label class="tk"><input type="checkbox" data-fix-tick="${esc(c.id)}" aria-label="Select ${esc(c.computer)}"></label>` },
    cols: () => [
      { key: 'name', label: 'Name', w: 160, fixed: true, nofilter: true, get: (c) => c.computer, cell: (c) => `<b class="ell">${esc(c.computer)}</b>` },
      { key: 'user', label: 'Signed in', w: 150, on: true, filter: true, get: (c) => user(c) || 'Nobody', cell: (c) => ell(user(c) || 'Nobody', user(c) ? '' : 'muted') },
      { key: 'group', label: 'Group', w: 160, on: true, filter: true, get: group, cell: (c) => ell(group(c)) },
      ...(st?.kind === 'updates' ? [{ key: 'missing', label: 'Updates', w: 100, on: true, nofilter: true, get: (c) => c.inventory?.missing ?? -1, cell: (c) => (c.inventory?.missing == null ? '<span class="muted">Not checked</span>' : String(c.inventory.missing)) }] : []),
      { key: 'up', label: 'Running for', w: 115, on: true, nofilter: true, get: since, cell: (c) => (since(c) ? ell(R.howLong(c.inventory.started), 'muted') : '<span class="muted">-</span>') },
      { key: 'state', label: 'Status', w: 100, on: true, filter: true, get: (c) => (off(c) ? 'Offline' : 'Online'), cell: (c) => ell(off(c) ? 'Offline' : 'Online', off(c) ? 'muted' : '') },
    ],
    empty: 'No computers match.', redraw: () => fill(),
  });
  const filter = R.filter.bar({ el: $('fix-fbar'), store: 'rabbidlab.fix', key: () => st?.kind, grid: () => grid, noun: 'computers', rows: () => st?.on || [], redraw: () => fill() });
  const matching = () => st.on.filter(filter.test());
  // The heading's tick stands for every page of what the filter shows, not only this page.
  const ticks = () => {
    R.grid.ticks($('fix-table'), 'fixTick', st.picked);
    const all = $('fix-table').querySelector('[data-fix-tick-all]');
    const [of, n] = [matching().length, matching().filter((c) => st.picked.has(c.id)).length];
    all.checked = of > 0 && n === of;
    all.indeterminate = n > 0 && n < of;
  };
  const fill = () => {
    if (!st || st.one) return;
    filter.draw();
    grid.tools($('fix-tools'), $('fix-rows'));
    grid.draw(matching());
    ticks();
  };

  // --- What is ticked, in the question and on the button ---
  const chosen = () => st.on.filter((c) => st.picked.has(c.id));
  const draw = () => {
    const on = chosen();
    const kind = KINDS[st.kind];
    const type = on.length > BRAKE;
    if (on.length) $('fix-title').textContent = kind.title(called(on));
    $('fix-says').textContent = on.length ? kind.says(on).trim() : 'Select at least one computer.';
    $('fix-type').classList.toggle('no', !type);
    $('fix-ask').textContent = `Type ${on.length} to confirm`;
    $('fix-go').disabled = !on.length || (type && $('fix-typed').value.trim() !== String(on.length));
  };
  const open = (kind, on) => {
    st = { kind, on, one: on.length === 1, picked: new Set(on.map((c) => c.id)) };
    box.classList.toggle('one', st.one);
    box.classList.toggle('few', !st.one && on.length <= BRAKE);
    $('fix-list').hidden = $('fix-fbar').hidden = st.one;
    $('fix-type').hidden = on.length <= BRAKE;
    $('fix-typed').value = '';
    $('fix-when').hidden = kind !== 'restart';
    // Now only when nobody loses anything: someone signed in, or a computer that is offline and may have someone later, gets a warning.
    $('fix-when').value = on.some((c) => off(c) || user(c)) ? '5' : '0';
    $('fix-go').textContent = KINDS[kind].go;
    say('fix-problem', '');
    draw();
    box.showModal();
    if (st.one) return;
    filter.clear();
    grid.turn(0);
    if (!R.groups.list().length) R.groups.load().then(fill, () => {});
  };

  $('fix-table').addEventListener('click', (e) => {
    if (!R.grid.tick(e, $('fix-table'), 'fixTick', st.picked)) return;
    if (e.target.matches('[data-fix-tick-all]')) matching().forEach((c) => st.picked[e.target.checked ? 'add' : 'delete'](c.id));
    ticks();
    grid.recount();
    draw();
  });
  $('fix-when').addEventListener('change', draw);
  $('fix-typed').addEventListener('input', draw);
  $('fix-typed').addEventListener('keydown', (e) => { if (e.key === 'Enter' && !$('fix-go').disabled) $('fix-go').click(); });
  $('fix-cancel').addEventListener('click', () => box.close());
  box.addEventListener('close', () => { st = null; });
  $('fix-go').addEventListener('click', async () => {
    const [kind, on] = [KINDS[st.kind], chosen()];
    st.sending = true;
    R.doing($('fix-go'), 'Sending');
    try {
      const then = await D.confirmed(() => kind.send(on));
      box.close();
      await then();
    } catch (e) {
      if (!e.cancelled) say('fix-problem', e.message);
    }
    R.doing($('fix-go'));
    if (!st) return;
    st.sending = false;
    draw();
  });
  // Who is signed in and what is online follow the computers while it is open. One that was removed leaves the list.
  for (const e of ['computers', 'groups']) {
    document.addEventListener(`rabbidlab:${e}`, () => {
      if (!st || st.sending) return;
      st.on = st.on.map((c) => D.computers().find((x) => x.id === c.id)).filter((c) => c?.approved);
      if (!st.on.length) { box.close(); return; }
      fill();
      draw();
    });
  }

  R.fix = { open, does: (kind) => kind in KINDS };
})();
