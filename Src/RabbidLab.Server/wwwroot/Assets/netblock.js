// Blocking a computer's network on Devices, and opening it again (NetBlocks.cs; the client's NetBlock.cs does it on the
// computer). It is in three places: Block network and Unblock network in both Actions menus, a switch under Network in a
// computer's panel, and a Blocked tab beside Computers. A blocked computer stays connected to Rabbid Lab, so it is
// unblocked from here; one that is out of contact is unblocked as soon as it is back, or at the computer with its
// uninstall code.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, panel, toast, sure, send, say, when } = R;

  const can = () => has('seats.block');
  const reaches = (c) => D.reaches?.('seats.block', c) ?? can();
  const pcNames = (list) => (list.length === 1 ? list[0].computer : list.length === 2 ? `${list[0].computer} and ${list[1].computer}` : `${list.length} computers`);
  // A blocked computer in a word: in place, waiting for the computer to hear, or an unblock waiting for it.
  const word = (c) => (!c.blocked ? '' : c.blocked.unblocking ? 'Unblock waiting' : c.blocked.seen ? 'Network blocked' : 'Block waiting');
  const pill = (c) => (!c.blocked ? '' : `<span class="state ${c.blocked.seen && !c.blocked.unblocking ? 'bad' : 'waiting'}">${word(c)}</span>`);
  const since = (c) => `${when(c.blocked.since)}, by ${c.blocked.by || 'someone'}.${c.blocked.why ? ` ${c.blocked.why}` : ''}`;
  // Whether a blocked computer still reaches Rabbid Lab: that is how it is unblocked from here.
  const away = (c) => (c.blocked.unblocking ? 'Unblock is waiting. It is unblocked as soon as it is back in contact.'
    : c.blocked.seen ? `It has not reached ${R.app()} since ${when(c.lastSeen)}, so it cannot be unblocked from here yet.` : 'It is blocked as soon as it is back in contact.');
  D.hooks.netState = pill;

  // --- In the Actions menus (devices.js draws them): Block for the ones that are not, Unblock for the ones that are ----
  D.hooks.netItems = (E, on) => {
    if (!can()) return [];
    const pcs = on.filter((c) => c.approved && !c.server);
    if (!pcs.length) return [];
    const cut = pcs.filter((c) => c.blocked && !c.blocked.unblocking);
    return ['-', ...(cut.length < pcs.length ? [E('block', 'Block network…')] : []), ...(cut.length ? [E('unblock', 'Unblock network…')] : [])];
  };
  const act0 = D.hooks.act;
  D.hooks.act = (act, on) => (act === 'block' ? (askBlock(on), true) : act === 'unblock' ? (askUnblock(on), true) : act0?.(act, on) || false);

  // --- In a computer's panel: what is so under its facts, and the switch under Network (console.js draws the panel) ----
  D.hooks.seatNote = (c) => (!c.blocked ? '' : `<div class="nb-note">${svg('lock')}<div><b>${word(c)}</b><p>${esc(since(c))}</p>`
    + `<p>${esc(c.online && c.blocked.seen && !c.blocked.unblocking ? `This computer is cut off from the network and the internet. It is still connected to ${R.app()}.` : away(c))}</p></div>`
    + (reaches(c) && !c.blocked.unblocking ? '<button type="button" class="small" data-nb-unblock>Unblock network</button>' : '') + '</div>');
  D.hooks.seatNet = (c) => {
    if (c.server || !c.approved || (!can() && !c.blocked)) return '';
    const on = !!c.blocked && !c.blocked.unblocking;
    const why = c.thisServer ? `Off. The ${R.app()} server cannot be blocked.` : !c.canBlock ? `Off. Its client is older than 1.1.506 and cannot block the network. It updates itself.`
      : c.blocked ? `${on ? 'On' : 'Turning off'}. ${since(c)}${c.online && c.blocked.seen && !c.blocked.unblocking ? '' : ` ${away(c)}`}` : 'Off. This computer can reach the network and the internet.';
    return `<div class="nb-sw"><div><b>Block network</b><span>${esc(why)}</span></div><span class="sw-label">${on ? 'On' : 'Off'}</span>`
      + `<input type="checkbox" class="switch" role="switch" data-nb-sw aria-label="Block network"${on ? ' checked' : ''}${!reaches(c) || c.thisServer || (!c.canBlock && !c.blocked) || c.blocked?.unblocking ? ' disabled' : ''}></div>`;
  };
  const open = () => (panel.is('seats') ? D.rows().find((c) => c.id === panel.key) : null);
  panel.el.addEventListener('click', (e) => {
    if (e.target.closest('[data-nb-unblock]') && open()) askUnblock([open()]);
  });
  panel.el.addEventListener('change', (e) => {
    const sw = e.target.closest('[data-nb-sw]');
    const c = sw && open();
    if (!c) return;
    // The switch goes back until the window is answered: the panel is drawn again with what is so.
    const back = () => D.panelAgain();
    if (sw.checked) askBlock([c], back);
    else askUnblock([c], back);
  });

  // --- Blocking: the question, one line, a reason, and what else happens in three short lines ------------------------------
  let asking = null; // { list, back } while the window is open
  const few = (list) => {
    const one = list.length === 1;
    const someone = list.filter((c) => c.user);
    return [someone.length ? ['users', one ? `${someone[0].user} is told that IT blocked it.` : 'People signed in are told that IT blocked it.'] : null,
      ['refresh', 'It stays through a restart.'], ['lock', 'With no server: its code, or an administrator after 24 hours.']].filter(Boolean);
  };
  const askBlock = (on, back = () => {}) => {
    const pcs = on.filter((c) => c.approved && !c.server);
    const old = pcs.filter((c) => !c.thisServer && !c.canBlock);
    const list = pcs.filter((c) => !c.thisServer && c.canBlock && (!c.blocked || c.blocked.unblocking) && reaches(c));
    if (!list.length) {
      back();
      toast('Nothing to block.', pcs.some((c) => c.thisServer) && pcs.length === 1 ? `${pcs[0].computer} is the ${R.app()} server. It cannot be blocked.`
        : old.length ? `${pcNames(old)} ${old.length === 1 ? 'has a client' : 'have clients'} older than 1.1.506, which cannot block the network. Clients update themselves.` : 'The selected computers are blocked already, or above your tier.', { tone: 'warn' });
      return;
    }
    const one = list.length === 1;
    asking = { list, back, went: false };
    $('nb-title').textContent = `Block the network on ${one ? list[0].computer : `${list.length} computers`}?`;
    $('nb-lead').textContent = `${one ? 'It is' : 'They are'} cut off from the network and the internet. ${one ? 'It stays' : 'They stay'} connected to ${R.app()}.`;
    $('nb-why').value = '';
    $('nb-few').innerHTML = few(list).map(([icon, text]) => `<li>${svg(icon)}<span>${esc(text)}</span></li>`).join('');
    const dc = list.find((c) => c.dc);
    say('nb-dc', dc ? `${dc.computer} is a domain controller. While it is blocked, computers cannot sign in to the domain through it, and it does not replicate.` : '');
    const skipped = [pcs.find((c) => c.thisServer) ? `${pcs.find((c) => c.thisServer).computer} is the ${R.app()} server. It is not blocked.` : '',
      old.length ? `${pcNames(old)} ${old.length === 1 ? 'has a client' : 'have clients'} older than 1.1.506 and ${old.length === 1 ? 'is' : 'are'} not blocked.` : ''].filter(Boolean).join(' ');
    $('nb-skip').textContent = skipped;
    $('nb-skip').hidden = !skipped;
    say('nb-problem', '');
    $('nb-dialog').showModal();
    $('nb-why').focus();
  };
  $('nb-cancel').addEventListener('click', () => $('nb-dialog').close());
  $('nb-dialog').addEventListener('close', () => { if (asking && !asking.went) asking.back(); });
  $('nb-why').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('nb-go').click(); });
  $('nb-go').addEventListener('click', async () => {
    if (!asking) return;
    const { list } = asking;
    const why = $('nb-why').value.trim();
    $('nb-go').disabled = true;
    const [done, waits, failed] = [[], [], []];
    try {
      for (const c of list) {
        try {
          // Who is asking is confirmed once, before the first; a cancel there stops it all.
          const said = await D.confirmed(() => send(`/api/clients/${encodeURIComponent(c.id)}/block`, { why }));
          (said.state === 'waiting' ? waits : done).push(c);
        } catch (e) {
          if (e.cancelled) return;
          failed.push([c, e.message]);
        }
      }
      asking.went = true;
      $('nb-dialog').close();
      D.picked.clear();
      await D.reload();
      if (failed.length) toast(failed.length === 1 ? `Could not block the network on ${failed[0][0].computer}.` : `Could not block the network on ${failed.length} computers.`, failed[0][1], { tone: 'warn' });
      if (done.length) toast(`Network blocked on ${pcNames(done)}.`, `${done.length === 1 ? 'It is' : 'They are'} still connected to ${R.app()}.`);
      if (waits.length) toast(`${pcNames(waits)} ${waits.length === 1 ? 'is' : 'are'} out of contact.`, `${waits.length === 1 ? 'It is' : 'They are'} blocked as soon as ${waits.length === 1 ? 'it is' : 'they are'} back.`);
    } finally {
      $('nb-go').disabled = false;
    }
  });

  // --- Unblocking: at once for a computer in contact; one that is not is unblocked when it is back, and its code is shown ----
  const unblock = async (list) => {
    const [done, waits, failed] = [[], [], []];
    for (const c of list) {
      try {
        const said = await D.confirmed(() => send(`/api/clients/${encodeURIComponent(c.id)}/unblock`));
        (said.state === 'waiting' ? waits : done).push(c);
      } catch (e) {
        if (e.cancelled) break;
        failed.push([c, e.message]);
      }
    }
    D.picked.clear();
    await D.reload();
    if (failed.length) toast(failed.length === 1 ? `Could not unblock the network on ${failed[0][0].computer}.` : `Could not unblock the network on ${failed.length} computers.`, failed[0][1], { tone: 'warn' });
    if (done.length) toast(`Network unblocked on ${pcNames(done)}.`);
    if (waits.length) toast(`${pcNames(waits)} ${waits.length === 1 ? 'is' : 'are'} unblocked as soon as ${waits.length === 1 ? 'it is' : 'they are'} back in contact.`);
  };
  const askUnblock = async (on, back = () => {}) => {
    const list = on.filter((c) => c.blocked && !c.blocked.unblocking && reaches(c));
    if (!list.length) {
      back();
      return;
    }
    const one = list.length === 1;
    // One that is out of contact: when it is unblocked, and how it is brought back at the computer meanwhile.
    if (one && !list[0].online) {
      const c = list[0];
      let code = '';
      if (has('seats.remove')) {
        try {
          code = (await send(`/api/clients/${encodeURIComponent(c.id)}/code`)).code || '';
        } catch {
          // Shown under Uninstall lock in its panel instead.
        }
      }
      sure(`Unblock the network on ${c.computer}?`, `${c.computer} has not reached ${R.app()} since ${when(c.lastSeen)}, so it cannot be unblocked from here yet. It is unblocked as soon as it is back in contact. `
        + `To unblock it now, at the computer: open ${R.app()} Client, click Unblock with a code and enter its uninstall code${code ? ', below' : ' (shown in its panel to whoever may remove computers)'}. `
        + 'Without the code, an administrator of the computer can unblock it there 24 hours after it was last in contact.', 'Unblock when it is back', () => unblock([c]), { safe: true, code });
      back();
      return;
    }
    sure(`Unblock the network on ${one ? list[0].computer : `${list.length} computers`}?`,
      `${one ? 'The computer' : pcNames(list)} can reach the network and the internet again.${one && list[0].blocked.why ? ` It was blocked for this reason: ${list[0].blocked.why}` : ''}`, 'Unblock network', () => unblock(list), { safe: true });
    back();
  };

  // --- The Blocked tab beside Computers: every computer that is blocked, and whether it still reaches Rabbid Lab ------------
  const rows = () => D.computers().filter((c) => c.blocked);
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);
  const contact = (c) => (c.blocked.unblocking ? ['waiting', 'Unblock waiting'] : !c.blocked.seen ? ['waiting', 'Block waiting'] : c.online ? ['online', 'Connected'] : ['waiting', 'No contact']);
  let G = null;
  const grid = () => (G ||= R.grid({
    el: $('dv-blocked'), key: 'blocked', sort: { key: 'since', dir: -1 },
    cols: [
      { key: 'computer', label: 'Computer', w: 190, fixed: true, get: (c) => c.computer, cell: (c) => `<div class="who"><span class="pic">${svg(/server/i.test(c.os || '') ? 'server' : 'laptop')}</span><b class="ell">${esc(c.computer)}</b></div>` },
      { key: 'since', label: 'Blocked since', w: 170, on: true, nofilter: true, get: (c) => ms(c.blocked.since), text: (c) => c.blocked.since, cell: (c) => `<span class="ell">${esc(when(c.blocked.since))}</span>` },
      { key: 'by', label: 'Blocked by', w: 150, on: true, filter: true, get: (c) => c.blocked.by || '' },
      { key: 'why', label: 'Reason', w: 320, on: true, nofilter: true, get: (c) => c.blocked.why || '', cell: (c) => (c.blocked.why ? `<span class="ell">${esc(c.blocked.why)}</span>` : '<span class="muted">No reason given</span>') },
      { key: 'contact', label: R.app(), w: 150, on: true, filter: true, get: (c) => contact(c)[1], cell: (c) => `<span class="state ${contact(c)[0]}">${contact(c)[1]}</span>` },
      { key: 'user', label: 'Signed in', w: 130, get: (c) => c.user || '' },
    ],
    row: (c) => ` data-row="blocked:${esc(c.id)}"`,
    empty: () => D.more.blocked.empty(), loading: () => D.reading(),
    redraw: () => D.draw(),
  }));
  D.lists.blocked = ['Blocked', 'lock', `Cut off from the network and the internet. A computer that still reaches ${R.app()} is unblocked from here.`];
  D.more.blocked = {
    under: 'computers',
    tabs: (make) => make('#seats/blocked', D.at() === 'blocked', 'lock', 'Blocked', D.reading() ? '' : rows().length),
    table: 'dv-blocked', grid, rows, count: () => rows().length || '', can: () => has('seats.view'), noun: 'computers', load: async () => {}, every: 10000,
    empty: () => 'No computer is blocked.',
  };
  $('dv-blocked').addEventListener('click', (e) => {
    const row = e.target.closest('[data-row]');
    if (row) D.open(row.dataset.row.slice(8));
  });
})();
