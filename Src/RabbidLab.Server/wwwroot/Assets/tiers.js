// Devices: the tier each computer is in, and putting one in another tier by hand. A Windows Server starts in tier 0 and
// everything else in tier 2; a role works on computers in its own tier and the tiers below it (the server's Tiers.cs
// decides, this shows it). Three ways to move a computer: Change tier in the Actions menu, for one or many; the Tier
// card on a computer's Summary tab; and the tier in the list. The page itself is console.js and devices.js.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, toast, sure, has, names, many, section } = R;

  const MEANS = ['Only Administrator works on it.', 'Administrator and tier 1 roles work on it.', 'Every role with the permission works on it.'];
  const REASON = 120;
  // Whether this person may move a computer, and into which tiers: only between the tiers their own roles work on.
  const mine = () => R.me()?.tiers?.['seats.tiers'] ?? 3;
  const moves = (c) => has('seats.tiers') && !c.server && mine() <= c.tier;
  const hand = (c) => !!c.tierBy;
  const whoWhy = (c) => `Set by ${c.tierBy}${c.tierWhy ? `: ${c.tierWhy}` : ''}`;
  const pin = (c) => (hand(c) ? `<i class="tier-hand" data-tip="${esc(whoWhy(c))}">${svg('pin')}</i>` : '');

  // --- Saving ---------------------------------------------------------------------------------------------------------
  const save = async (on, tier, reason) => {
    try {
      const said = await D.confirmed(() => send('/api/clients/tier', { clients: on.map((c) => c.id), tier, reason }));
      await D.reload();
      D.panelAgain();
      if (said?.moved) toast(`${on.length === 1 ? `${on[0].computer} is` : `${many(on.length)} are`} now in tier ${tier}.`, MEANS[tier].replace('it.', on.length === 1 ? 'it.' : 'them.'));
      return true;
    } catch (e) {
      if (!e.cancelled) toast('Could not change the tier.', e.message, { tone: 'warn' });
      return false;
    }
  };
  // A Windows Server leaving tier 0 is asked about once more: lower roles get to run code on it as SYSTEM.
  const lowers = (on, tier) => on.filter((c) => c.tierAuto === 0 && c.tier === 0 && tier > 0);
  const warning = (on, tier) => {
    const servers = lowers(on, tier);
    if (!servers.length) return '';
    const who = servers.length === 1 ? servers[0].computer : `${servers.length} of these computers`;
    return `${who} run${servers.length === 1 ? 's' : ''} Windows Server. Tier ${tier}${tier === 1 ? '' : ' and tier 1'} roles will be able to run scripts and tools on ${servers.length === 1 ? 'it' : 'them'} as SYSTEM. `
      + 'Anyone who can work on a domain controller can take over the domain.';
  };
  const move = (on, tier, reason) => {
    const warn = warning(on, tier);
    if (!warn) return save(on, tier, reason);
    sure(`Move ${on.length === 1 ? on[0].computer : many(on.length)} to tier ${tier}?`, warn, 'Move', () => save(on, tier, reason));
    return null;
  };

  // --- The Change tier window, for one computer or the ticked ones -------------------------------------------------------
  let win = null; // { on, tier } while it's open
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog tier-dialog';
  dialog.id = 'tier-dialog';
  dialog.setAttribute('aria-labelledby', 'tier-title');
  dialog.innerHTML = '<h2 id="tier-title">Change tier</h2><p class="dialog-lead" id="tier-lead"></p><div class="tier-opts" id="tier-opts" role="radiogroup" aria-label="Tier"></div>'
    + `<div class="form"><label for="tier-why">Reason (optional)</label><input id="tier-why" maxlength="${REASON}" autocomplete="off" placeholder="For example: runs the lathe, do not touch"></div>`
    + '<p class="hint tier-warn" id="tier-warn" hidden></p><p class="hint problem" id="tier-problem" role="alert" hidden></p>'
    + '<div class="dialog-foot"><button type="button" id="tier-cancel">Cancel</button><button type="button" class="primary" id="tier-go">Save</button></div>';
  document.body.append(dialog);
  const drawWin = () => {
    const { on, tier } = win;
    const auto = on.every((c) => c.tierAuto === on[0].tierAuto) ? on[0].tierAuto : null;
    $('tier-opts').innerHTML = [0, 1, 2].map((t) => `<button type="button" role="radio" class="tier-opt" data-tier-opt="${t}" aria-checked="${t === tier}"${mine() > t ? ' disabled data-tip="Above your roles"' : ''}>`
      + `<b>Tier ${t}</b><span>${MEANS[t]}</span>${t === auto ? '<small>By itself</small>' : ''}</button>`).join('');
    const warn = tier == null ? '' : warning(on, tier);
    $('tier-warn').textContent = warn;
    $('tier-warn').hidden = !warn;
    $('tier-go').disabled = tier == null;
  };
  const openWin = (on) => {
    const list = on.filter(moves);
    if (!list.length) {
      toast('You cannot change the tier of these computers.', 'They are in a tier above your roles.', { tone: 'warn' });
      return;
    }
    const one = list.length === 1;
    win = { on: list, tier: one ? list[0].tier : null };
    $('tier-lead').textContent = `${one ? `${list[0].computer} is in tier ${list[0].tier}${hand(list[0]) ? `, set by ${list[0].tierBy}` : ', the tier it gets by itself'}.` : `${names(list)}.`}`
      + ` A role works on computers in its own tier and the tiers below it.${list.length < on.length ? ` ${on.length - list.length} above your roles ${on.length - list.length === 1 ? 'is' : 'are'} left out.` : ''}`;
    $('tier-why').value = one ? list[0].tierWhy || '' : '';
    $('tier-problem').hidden = true;
    drawWin();
    dialog.showModal();
  };
  $('tier-opts').addEventListener('click', (e) => {
    const b = e.target.closest('[data-tier-opt]');
    if (!b || b.disabled) return;
    win.tier = Number(b.dataset.tierOpt);
    drawWin();
  });
  $('tier-cancel').addEventListener('click', () => dialog.close());
  $('tier-go').addEventListener('click', async () => {
    const { on, tier } = win;
    const reason = $('tier-why').value.trim();
    $('tier-go').disabled = true;
    // The window says what lowering a server means, so Save is the answer to it.
    if (await save(on, tier, reason)) dialog.close();
    $('tier-go').disabled = false;
  });
  D.hooks.changeTier = openWin;

  // --- The tier in the list: a drop-down for whoever may move the computer -----------------------------------------------
  D.hooks.tierCell = (c) => (moves(c)
    ? `<span class="tier-cell"><button type="button" class="tier-pick" data-tier-pick="${esc(c.id)}" aria-haspopup="menu">Tier ${c.tier}${svg('chevron-down')}</button>${pin(c)}</span>`
    : `<span class="tier-cell">Tier ${c.tier}${pin(c)}</span>`);
  $('seats-table').addEventListener('click', (e) => {
    const b = e.target.closest('[data-tier-pick]');
    const c = b && D.computers().find((x) => x.id === b.dataset.tierPick);
    if (!c) return;
    R.actions.open(b, {
      items: [0, 1, 2].map((t) => ({ act: String(t), label: `Tier ${t}`, hint: t === c.tier ? 'Now' : t === c.tierAuto ? 'By itself' : '', disabled: t === c.tier || mine() > t })),
      pick: (act) => move([c], Number(act), c.tierWhy || ''),
    });
  });

  // --- The Tier card on a computer's Summary tab -------------------------------------------------------------------------
  D.hooks.seatCards = (c) => {
    if (c.server || c.tier == null) return '';
    const can = moves(c);
    return section('Tier', `<div class="seg tier-seg" role="radiogroup" aria-label="Tier">${[0, 1, 2].map((t) => `<button type="button" role="radio" data-tier-set="${t}" aria-pressed="${t === c.tier}"${can && mine() <= t ? '' : ' disabled'}>Tier ${t}</button>`).join('')}</div>`
      + `<p class="dw-how">${esc(`${MEANS[c.tier]} By itself ${c.computer} is in tier ${c.tierAuto}: a Windows Server starts in tier 0 and every other computer in tier 2.`)}</p>`
      + (can ? `<div class="form tier-form"><label for="tier-card-why">Reason (optional)</label><input id="tier-card-why" maxlength="${REASON}" autocomplete="off" placeholder="For example: runs the lathe, do not touch" value="${esc(c.tierWhy || '')}"></div>`
        : `<p class="dw-how">${esc(`${c.tierWhy ? `Reason: ${c.tierWhy} ` : ''}${has('seats.tiers') ? 'It is in a tier above your roles, so you cannot move it.' : 'Your roles do not include changing tiers.'}`)}</p>`),
    `<span class="seat-lock"${hand(c) ? ` data-tip="${esc(whoWhy(c))}"` : ''}>${hand(c) ? `Set by ${esc(c.tierBy)}` : 'Set by itself'}</span>`);
  };
  const open = () => D.computers().find((c) => R.panel.shows('seats', c.id));
  R.panel.el.addEventListener('click', (e) => {
    const b = e.target.closest('[data-tier-set]');
    const c = b && open();
    if (!c || b.disabled || Number(b.dataset.tierSet) === c.tier) return;
    move([c], Number(b.dataset.tierSet), $('tier-card-why')?.value.trim() || '');
  });
  // The reason alone: saved when the box is left.
  R.panel.el.addEventListener('change', (e) => {
    const c = e.target.id === 'tier-card-why' && open();
    if (c && e.target.value.trim() !== (c.tierWhy || '')) save([c], c.tier, e.target.value.trim());
  });
})();
