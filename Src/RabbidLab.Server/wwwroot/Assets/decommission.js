// Decommissioned computers on Devices: a tab next to Computers. A computer that left is kept here with what is known about it; it comes back by Recommission while its client has not been told to uninstall, and after that by installing the client on it again (Clients.cs). Plugs into console.js through RabbidLab.devices.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, get, send, section, when, closeX } = R;

  let gone = null; // /api/clients/gone: [{ id, computer, os, version, lastSeen, joined, group, decommissioned, by, left, inventory }]
  let on = null; // the one open in the side panel
  // Read again, the open panel follows: drawn as it is now, or closed when its computer has come back or been removed.
  const load = async () => {
    gone = await get('/api/clients/gone');
    if (panel.is('gone')) draw();
  };
  const again = async () => {
    await load().catch(() => {});
    D.draw();
  };
  // Decommission and its Undo happen on Computers (devices.js): this list follows.
  D.hooks.goneChanged = again;
  const one = (id) => (gone || []).find((c) => c.id === id);
  const may = (c) => has('seats.decommission') && D.reaches('seats.decommission', c);
  // Its client: still on the computer until it checks in and is told to uninstall.
  const client = (c) => (c.left ? `Told to uninstall ${when(c.left)}` : 'Still installed. It is told to uninstall when the computer is next on');
  const fact = (label, value) => `<div class="dw-fact"><span class="l">${esc(label)}</span><span class="v">${esc(value || 'Unknown')}</span></div>`;

  let g = null;
  const grid = () => (g ||= R.grid({
    el: $('dv-gone'), key: 'decommissioned', sort: { key: 'computer', dir: 1 },
    cols: [
      { key: 'computer', label: 'Computer', w: 180, fixed: true, get: (c) => c.computer, cell: (c) => `<div class="who"><span class="pic">${svg(/server/i.test(c.os || '') ? 'server' : 'laptop')}</span><b class="ell">${esc(c.computer)}</b></div>` },
      { key: 'os', label: 'Operating system', w: 200, on: true, get: (c) => c.os || '' },
      { key: 'when', label: 'Decommissioned', w: 150, on: true, get: (c) => +new Date(c.decommissioned), text: (c) => when(c.decommissioned), cell: (c) => `<span class="ell">${esc(when(c.decommissioned))}</span>` },
      { key: 'by', label: 'By', w: 130, on: true, get: (c) => c.by || '' },
      { key: 'client', label: 'Client', w: 150, on: true, get: (c) => (c.left ? 'Told to uninstall' : 'Still installed'),
        cell: (c) => `<span class="state ${c.left ? 'offline' : 'waiting'}">${c.left ? 'Told to uninstall' : 'Still installed'}</span>` },
      { key: 'seen', label: 'Last seen', w: 140, get: (c) => +new Date(c.lastSeen), text: (c) => when(c.lastSeen), cell: (c) => `<span class="muted">${esc(when(c.lastSeen))}</span>` },
      { key: 'model', label: 'Model', w: 190, get: (c) => [c.inventory?.manufacturer, c.inventory?.model].filter(Boolean).join(' ') },
      { key: 'serial', label: 'Serial number', w: 140, get: (c) => c.inventory?.serial || '' },
    ],
    // Recommission is on the row while it still can be done.
    tail: () => ((gone || []).some((c) => !c.left && may(c)) ? { w: 124, cell: (c) => `<span class="acts">${!c.left && may(c) ? '<button type="button" class="small" data-gone-back>Recommission</button>' : ''}</span>` } : null),
    row: (c) => ` data-gone="${esc(c.id)}" tabindex="0"`, rowClass: (c) => (panel.shows('gone', c.id) ? 'dw-on' : ''),
    empty: () => D.more.gone.empty(), loading: () => !gone && !D.failed(),
    redraw: () => D.draw(),
  }));

  D.lists.gone = ['Decommissioned', 'power', 'Computers taken out of use. What is known about each is kept until it is removed.'];
  D.more.gone = {
    under: 'computers',
    tabs: (make) => make('#seats/gone', D.at() === 'gone', 'power', 'Decommissioned', gone ? gone.length : ''),
    table: 'dv-gone',
    grid,
    rows: () => gone || [],
    count: () => (gone ? gone.length : ''),
    can: () => has('seats.view'),
    load,
    noun: 'computers',
    empty: () => (!gone ? 'Could not load the list.' : 'No decommissioned computers. Decommission is under Actions on a computer: its client is uninstalled and its history is kept here.'),
  };

  // --- One of them in the side panel: what it was, where its client stands, and the two things left to do with it ---
  const draw = () => {
    const c = one(on);
    if (!c) {
      if (panel.is('gone')) panel.close();
      return;
    }
    const inv = c.inventory || {};
    const acts = (!c.left && may(c) ? `<button type="button" class="small" data-gone-back>${svg('refresh')}Recommission…</button>` : '')
      + (has('seats.remove') && D.reaches('seats.remove', c) ? `<button type="button" class="small danger" data-gone-remove>${svg('trash')}Remove from Devices…</button>` : '');
    panel.body.innerHTML = `<div class="dw-head"><span class="pic dw-pic">${svg(/server/i.test(c.os || '') ? 'server' : 'laptop')}</span><div class="dw-name"><h2 id="dw-title">${esc(c.computer)}</h2>`
      + `<p>${esc([inv.manufacturer, inv.model].filter(Boolean).join(' ') || c.os || 'Computer')}</p></div>${closeX}</div>`
      + (acts ? `<div class="dw-bar">${acts}</div>` : '')
      + `<div class="dw-strip"><div><span class="l">State</span><span class="v"><span class="state offline">Decommissioned</span></span></div><div><span class="l">Operating system</span><span class="v">${esc(c.os || 'Unknown')}</span></div>`
      + `<div><span class="l">Group</span><span class="v">${esc(R.groups?.name(c.group) || 'Unknown')}</span></div></div>`
      + section('Details', `<div class="dw-facts">${fact('Decommissioned', `${when(c.decommissioned)}${c.by ? ` by ${c.by}` : ''}`)}${fact('Its client', client(c))}${fact('Last seen', when(c.lastSeen))}`
        + `${fact('First connected', when(c.joined))}${fact('Client version', c.version)}${fact('Serial number', inv.serial)}${fact('Client ID', c.id)}</div>`)
      + section('Kept', '<p class="dw-how">Its jobs, notes, activity and inventory are kept as they were. They show on the computer again when it comes back, and are deleted when it is removed.</p>')
      + section('To bring it back', `<p class="dw-how">${esc(c.left ? 'Install the client on it again. It then waits for approval, with its history.'
        : 'Recommission it while its client is still installed: the uninstall is called off and it goes back into Computers as it was. Once its client has been told to uninstall, install the client on it again.')}</p>`);
    R.paint(panel.body);
  };
  const open = (id) => {
    on = id;
    draw();
    panel.open('gone', id);
    D.draw();
  };
  const act = async (c, what, bold, text) => {
    try {
      await send(`/api/clients/${encodeURIComponent(c.id)}/${what}`);
      if (panel.shows('gone', c.id)) panel.close();
      toast(bold, text);
    } catch (err) {
      toast(`Could not complete the action on ${c.computer}.`, err.message, { tone: 'warn' });
    }
    await again();
    D.reload();
  };
  const back = (c) => sure(`Recommission ${c.computer}?`, 'For a computer that is staying after all. The uninstall is called off, and it goes back into Computers with its jobs, notes, activity and inventory.', 'Recommission',
    () => act(c, 'recommission', `${c.computer} was recommissioned.`, 'It is back in Computers. Its client was not uninstalled.'), { safe: true });
  const remove = (c) => sure(`Remove ${c.computer} from Devices?`, `Everything kept about it is deleted: its jobs, notes, activity and inventory.${c.left ? '' : ' Its client stays installed and asks to be approved again.'}`, 'Remove',
    () => act(c, 'remove', `${c.computer} was removed.`, 'What was kept about it is deleted.'));

  $('dv-gone').addEventListener('click', (e) => {
    const c = one(e.target.closest('[data-gone]')?.dataset.gone);
    if (!c) return;
    if (e.target.closest('[data-gone-back]')) back(c);
    else if (panel.shows('gone', c.id)) panel.close();
    else open(c.id);
  });
  $('dv-gone').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-gone]')) e.target.click(); });
  panel.el.addEventListener('click', (e) => {
    const c = panel.is('gone') ? one(on) : null;
    if (!c) return;
    if (e.target.closest('[data-gone-back]')) back(c);
    else if (e.target.closest('[data-gone-remove]')) remove(c);
  });
  panel.el.addEventListener('close', () => { if (D.at() === 'gone') D.draw(); });
  // Its panel belongs to its tab: gone with another list or page. Its count beside the tab is read as Devices opens, and every half minute while another of its lists shows (its own list reads itself).
  const here = () => R.where()[0] === 'seats' && has('seats.view');
  document.addEventListener('rabbidlab:show', () => {
    if (panel.is('gone') && !(here() && D.at() === 'gone')) panel.close();
    if (here()) again();
  });
  setInterval(() => { if (here() && D.at() !== 'gone' && !document.hidden) again(); }, 30000);

})();
