// Devices: the group each computer is in, and moving it by hand: Change group in Actions, the Group card on a computer's Summary tab, or the group in the list. Settings, Devices keeps the groups themselves.
// The server's DeviceGroups.cs decides who can work on what; this shows it.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, get, send, toast, sure, has, names, many, listed, head, section, say, doing, qa, strip, muted } = R;

  const REASON = 120;
  let data = null; // /api/devices/groups: { levels, canManage, groups: [{ id, name, parent, rule, by, made, computers, mine, works: [permissions], roles: [{ id, name, color, level, own }] }] }
  const all = () => data?.groups || [];
  const find = (id) => all().find((g) => g.id === id);
  const name = (id) => find(id)?.name || '';
  // Whether a computer in this group is in that one, or in a group inside it.
  const holds = (id, at) => at === id || find(at)?.parent === id;
  const level = (n) => data?.levels?.[n] || '';
  const load = async () => { data = await get('/api/devices/groups'); };
  const again = async () => {
    await load().catch(() => {});
    D.draw();
    D.panelAgain();
    drawList();
    if (R.panel.is('groups')) panel(find(R.panel.key));
    document.dispatchEvent(new CustomEvent('rabbidlab:groups')); // Roles and people names the groups too
  };
  R.groups = { list: all, find, name, holds, level, load, again, canManage: () => !!data?.canManage, works: (perm, id) => works(perm, id) };

  // Who works on the computers of a group, in a sentence, for people who see roles.
  const runs = (g) => (g?.roles || []).filter((r) => r.id !== 'admin' && r.level >= 2);
  const looks = (g) => (g?.roles || []).filter((r) => r.id !== 'admin' && r.level === 1);
  const means = (g) => (!g?.roles ? 'What each role may do there is set on the role, in Roles and people.'
    : `${runs(g).length ? `${listed(['Administrator', ...runs(g).map((r) => r.name)])} work on it.` : 'Only Administrator works on it.'}${looks(g).length ? ` ${listed(looks(g).map((r) => r.name))} can view it.` : ''}`);
  const rolesList = (g) => (!g?.roles ? `<p class="dw-how">${esc(means(g))}</p>`
    : `<ul class="does wide grp-does">${g.roles.map((r) => `<li><b><i class="grp-dot" data-color="${esc(r.color)}"></i>${esc(r.name)}</b><span>${esc(r.id === 'admin' ? 'Everything' : level(r.level))}`
      + `${r.id !== 'admin' && !r.own && g.parent ? `, the same as ${esc(name(g.parent))}` : ''}</span></li>`).join('')}</ul>`);

  // Whether one of this person's device permissions works in a group, as the server says now. A computer is moved where Change computer groups does.
  const works = (perm, id) => !!find(id)?.works?.includes(perm);
  const moves = (c) => has('seats.groups') && !c.server && works('seats.groups', c.group);
  const hand = (c) => !!c.groupBy;
  const whoWhy = (c) => `Set by ${c.groupBy}${c.groupWhy ? `: ${c.groupWhy}` : ''}`;
  const pin = (c) => (hand(c) ? `<i class="grp-hand" data-tip="${esc(whoWhy(c))}">${svg('pin')}</i>` : '');

  // --- Moving: the Change group window, for one computer or the ticked ones. The group is one box; under it, who works on the computers there ---
  let win = null; // { on, to } while it's open; to is a group's id, or '' for the group each gets by itself
  const dialog = document.createElement('dialog');
  dialog.className = 'dialog grp-dialog';
  dialog.id = 'grp-dialog';
  dialog.setAttribute('aria-labelledby', 'grp-title');
  dialog.innerHTML = '<h2 id="grp-title">Change group</h2><p class="dialog-lead" id="grp-lead"></p>'
    + '<div class="form"><label for="grp-to">Group</label><select id="grp-to"></select>'
    + '<p class="form-label" id="grp-who-label">Who works on it there</p><div class="grp-who" id="grp-who"></div>'
    + `<label for="grp-why">Reason (optional)</label><input id="grp-why" maxlength="${REASON}" autocomplete="off" placeholder="For example: the owner's own PC"></div>`
    + '<p class="hint grp-warn" id="grp-warn" hidden></p><p class="hint problem" id="grp-move-problem" role="alert" hidden></p>'
    + '<div class="dialog-foot"><button type="button" id="grp-move-cancel">Cancel</button><button type="button" class="primary" id="grp-move-go">Move</button></div>';
  document.body.append(dialog);
  // Where the computers would be: the chosen group, or the one each gets by itself.
  const target = (c, to) => to || c.groupAuto;
  // A Windows Server that goes where more roles run things is said once more: they get to run code on it as SYSTEM.
  const warning = (on, to) => {
    const servers = on.filter((c) => c.winServer && target(c, to) !== c.group);
    const more = [...new Set(servers.flatMap((c) => runs(find(target(c, to))).filter((r) => !runs(find(c.group)).some((x) => x.id === r.id)).map((r) => r.name)))];
    const leaves = servers.filter((c) => !holds('servers', target(c, to)));
    if (!(data?.groups?.[0]?.roles ? more.length : leaves.length)) return '';
    const who = servers.length === 1 ? servers[0].computer : `${servers.length} of these computers`;
    const it = servers.length === 1 ? 'it' : 'them';
    return `${who} run${servers.length === 1 ? 's' : ''} Windows Server. ${more.length ? `${listed(more)} will be able to` : 'More roles may be able to'} run scripts and tools on ${it} as SYSTEM there. `
      + 'Anyone who can work on a domain controller can take over the domain.';
  };
  const drawWin = () => {
    const { on, to } = win;
    const auto = on.every((c) => c.groupAuto === on[0].groupAuto) ? on[0].groupAuto : null;
    const g = find(to || auto);
    $('grp-to').innerHTML = (data?.canManage ? '<option value="new">New group…</option>' : '')
      + `<option value=""${to === '' ? ' selected' : ''}>${auto ? `By itself: ${esc(name(auto))}` : 'By itself: where each one belongs'}</option>`
      + all().map((x) => `<option value="${esc(x.id)}"${x.id === to ? ' selected' : ''}${x.works.includes('seats.groups') ? '' : ' disabled'}>${x.parent ? '   ' : ''}${esc(x.name)}</option>`).join('');
    $('grp-who-label').textContent = g ? `Who works on ${on.length === 1 ? 'it' : 'them'} in ${g.name}` : 'Who works on them';
    $('grp-who').innerHTML = g ? rolesList(g) : '<p class="dw-how">Each one goes back to the group it gets by itself, with that group\'s roles.</p>';
    R.paint($('grp-who'));
    const warn = warning(on, to);
    $('grp-warn').textContent = warn;
    $('grp-warn').hidden = !warn;
  };
  const save = async (on, to, reason) => {
    try {
      const said = await D.confirmed(() => send('/api/clients/group', { clients: on.map((c) => c.id), group: to || null, reason }));
      await again();
      await D.reload();
      D.panelAgain();
      const where = to ? name(to) : on.every((c) => c.groupAuto === on[0].groupAuto) ? name(on[0].groupAuto) : '';
      if (said?.moved) toast(`${on.length === 1 ? `${on[0].computer} is` : `${many(on.length)} are`} ${where ? `now in ${where}` : 'back where each belongs'}.`, to && find(to)?.roles ? means(find(to)).replace('it.', on.length === 1 ? 'it.' : 'them.') : '');
      return true;
    } catch (e) {
      if (!e.cancelled) say('grp-move-problem', e.message);
      return false;
    }
  };
  const openWin = (on) => {
    const list = on.filter(moves);
    if (!list.length) {
      toast('You cannot move these computers.', 'Moving a computer takes View, run and change in the group it is in.', { tone: 'warn' });
      return;
    }
    const one = list.length === 1;
    win = { on: list, to: one && hand(list[0]) ? list[0].group : one ? '' : list.every((c) => c.group === list[0].group && hand(c)) ? list[0].group : '' };
    $('grp-lead').textContent = `${one ? `${list[0].computer} is in ${name(list[0].group)}${hand(list[0]) ? `, where ${list[0].groupBy} put it` : ', the group it gets by itself'}.` : `${names(list)}.`}`
      + ` A computer is in one group, and each role has a level there.${list.length < on.length ? ` ${on.length - list.length} that your roles cannot move ${on.length - list.length === 1 ? 'is' : 'are'} left out.` : ''}`;
    $('grp-why').value = one ? list[0].groupWhy || '' : '';
    say('grp-move-problem', '');
    drawWin();
    dialog.showModal();
  };
  $('grp-to').addEventListener('change', () => {
    if ($('grp-to').value === 'new') {
      // A new group, made without leaving: it is the choice when it exists.
      drawWin();
      newGroup(null, '', (made) => { win.to = made; drawWin(); });
      return;
    }
    win.to = $('grp-to').value;
    drawWin();
  });
  $('grp-move-cancel').addEventListener('click', () => dialog.close());
  $('grp-move-go').addEventListener('click', async () => {
    doing($('grp-move-go'), 'Moving');
    // The window says what moving a server means, so Move is the answer to it.
    if (await save(win.on, win.to, $('grp-why').value.trim())) dialog.close();
    doing($('grp-move-go'));
  });
  D.hooks.changeGroup = openWin;

  // --- The group in the list: its name, and for whoever can move the computer a button that opens the window ---
  D.hooks.groupCell = (c) => (moves(c)
    ? `<span class="grp-cell"><button type="button" class="grp-pick" data-grp-pick="${esc(c.id)}" aria-haspopup="dialog"><span class="ell">${esc(name(c.group))}</span>${svg('chevron-down')}</button>${pin(c)}</span>`
    : `<span class="grp-cell"><span class="ell">${esc(name(c.group))}</span>${pin(c)}</span>`);
  $('seats-table').addEventListener('click', (e) => {
    const b = e.target.closest('[data-grp-pick]');
    const c = b && D.computers().find((x) => x.id === b.dataset.grpPick);
    if (c) openWin([c]);
  });

  // --- The Group card on a computer's Summary tab ---
  D.hooks.seatCards = (c) => {
    const g = !c.server && find(c.group);
    if (!g) return '';
    const said = `${c.computer} is in ${g.name}${g.parent ? `, inside ${name(g.parent)}` : ''}. `
      + (hand(c) ? `${c.groupBy} put it there${c.groupWhy ? `: ${c.groupWhy}` : ''}. By itself it would be in ${name(c.groupAuto)}.` : `It got there by itself${g.rule ? `: ${g.rule.charAt(0).toLowerCase()}${g.rule.slice(1)}` : ''}.`);
    return section('Group', `<p class="dw-how">${esc(said)}</p>${D.hooks.groupNote?.(c) || ''}${rolesList(g)}`
      + (moves(c) ? `<div class="grp-acts"><button type="button" class="small" data-grp-change>${svg('folder')}Change group…</button></div>`
        : has('seats.groups') ? '<p class="dw-how">Your roles\' level in this group does not reach moving it.</p>' : ''),
    `<span class="seat-lock"${hand(c) ? ` data-tip="${esc(whoWhy(c))}"` : ''}>${hand(c) ? `Set by ${esc(c.groupBy)}` : 'Set by itself'}</span>`);
  };
  const open = () => D.computers().find((c) => R.panel.shows('seats', c.id));
  R.panel.el.addEventListener('click', (e) => {
    if (e.target.closest('[data-grp-change]') && open()) openWin([open()]);
  });

  // --- In Settings, Devices: the groups themselves ---
  const who = (g) => (!g.roles ? '' : g.roles.filter((r) => r.id !== 'admin' && r.level > 0).length ? listed(['Administrator', ...g.roles.filter((r) => r.id !== 'admin' && r.level > 0).map((r) => r.name)]) : 'Administrator only');
  let gridOn = null;
  const grid = () => (gridOn ||= R.grid({
    el: $('grp-table'), key: 'groups', sort: { key: 'name', dir: 1 }, headButton: false,
    cols: [
      // Sorted by the group it is inside first, so a group stays under the one that holds it.
      { key: 'name', label: 'Group', w: 240, fixed: true, get: (g) => (g.parent ? `${name(g.parent)}\n${g.name}` : g.name), text: (g) => g.name,
        cell: (g) => `<div class="who${g.parent ? ' grp-in' : ''}"><span class="pic">${svg('folder')}</span><b class="ell">${esc(g.name)}</b></div>` },
      { key: 'computers', label: 'Computers', w: 110, on: true, get: (g) => g.computers },
      { key: 'rule', label: 'A computer goes in by itself when', w: 270, on: true, get: (g) => g.rule || '', cell: (g) => (g.rule ? `<span class="ell">${esc(g.rule)}</span>` : muted('Only when someone puts it there')) },
      { key: 'roles', label: 'Roles with a level', w: 280, on: true, get: who, cell: (g) => `<span class="ell">${esc(who(g))}</span>` },
    ],
    row: (g) => ` data-grp-row="${esc(g.id)}" tabindex="0"`,
    empty: () => 'Could not load the groups.', loading: () => !data,
    redraw: () => drawList(),
  }));
  function drawList() {
    if (!$('grp-table') || $('grp-table').offsetParent === null) return;
    grid().draw(all());
    grid().tools($('grp-tools'), $('grp-rows'));
    R.paint($('grp-table'));
  }
  // A group in the side panel: what puts computers in it, and each role's level there.
  const empty = (g) => !g.rule && !g.computers && !all().some((x) => x.parent === g.id);
  function panel(g) {
    if (!g) { R.panel.close(); return; }
    const inside = all().filter((x) => x.parent === g.id);
    R.panel.body.innerHTML = head('folder', g.name, g.parent ? `Inside ${name(g.parent)}` : 'Group')
      + (data?.canManage ? `<div class="dw-bar">${g.parent ? '' : qa('data-grp-inside', 'plus', 'New group inside it')}${qa('data-grp-rename', 'edit', 'Rename')}${empty(g) ? qa('data-grp-delete', 'trash', 'Delete') : ''}</div>` : '')
      + strip([['Computers', String(g.computers)], ['Inside', esc(g.parent ? name(g.parent) : 'Nothing')], ['By itself', g.rule ? 'Yes' : 'No'], ...(inside.length ? [['Groups inside', String(inside.length)]] : []),
        // The device policy its computers get (policies.js).
        ...(R.policies?.of(g.id) ? [['Device policy', esc(R.policies.of(g.id))]] : [])])
      + section('A computer goes in by itself when', `<p class="dw-how">${esc(g.rule ? `${g.rule}. Anyone with Change computer groups can still move it by hand.` : 'Never. Someone puts it here from Devices, with Change group.')}</p>`)
      + section('Roles', `${rolesList(g)}<p class="dw-how">${esc(g.parent ? `A role has the level it has in ${name(g.parent)} here, until it is given its own in Roles and people.` : 'A level is set on the role, in Roles and people, under Device access.')}</p>`)
      + (g.by ? section('Made', `<p class="dw-how">${esc(`By ${g.by}${g.made ? `, ${R.day(g.made)}` : ''}.`)}</p>`) : '');
    R.paint(R.panel.body);
    R.panel.open('groups', g.id);
  }

  // The window: a new group, or a new name for one. made(id) is told the new group's id.
  let dlg = null;
  let editing = null; // the group being renamed, or null for a new one
  let after = null;
  const q = (id) => dlg.querySelector(`#grpn-${id}`);
  const fit = () => {
    const typed = q('name').value.trim();
    const taken = all().some((g) => g.id !== editing?.id && g.name.toLowerCase() === typed.toLowerCase());
    q('go').disabled = !typed || taken;
    say('grpn-problem', taken ? `A group named ${typed} already exists.` : '');
    const up = find(q('up').value);
    q('facts').innerHTML = editing ? '' : `<li><b>Computers go in</b><span>Only when someone puts them there, from Devices</span></li>`
      + `<li><b>Roles</b><span>${esc(up ? `The level each role has in ${up.name}, until a role is given its own here` : 'Only Administrator works on it, until a role is given a level here')}</span></li>`;
  };
  const build = () => {
    dlg = document.createElement('dialog');
    dlg.className = 'dialog grp-new-dialog';
    dlg.setAttribute('aria-labelledby', 'grpn-title');
    dlg.innerHTML = '<h2 id="grpn-title"></h2><p class="dialog-lead" id="grpn-lead"></p><div class="form">'
      + '<label for="grpn-name">Name</label><input id="grpn-name" maxlength="40" autocomplete="off" placeholder="Front office, Kiosks, Lab">'
      + '<label for="grpn-up" id="grpn-up-label">Inside</label><select id="grpn-up"></select></div>'
      + '<ul class="does grp-facts" id="grpn-facts"></ul><p class="hint problem" id="grpn-problem" role="alert" hidden></p>'
      + '<div class="dialog-foot"><button type="button" id="grpn-cancel">Cancel</button><button type="button" class="primary" id="grpn-go"></button></div>';
    document.body.append(dlg);
    dlg.addEventListener('input', fit);
    q('up').addEventListener('change', fit);
    q('cancel').addEventListener('click', () => dlg.close());
    q('go').addEventListener('click', async () => {
      doing(q('go'), 'Saving');
      try {
        const typed = q('name').value.trim();
        const up = find(q('up').value);
        const said = await send('/api/devices/groups', editing ? { id: editing.id, name: typed } : { name: typed, parent: up?.id || null });
        dlg.close();
        toast(editing ? `${editing.name} is now ${typed}.` : `${typed} was made.`, editing ? '' : up ? `It is inside ${up.name}, and roles have the same level in it.` : 'Only Administrator works on it, until a role is given a level there.');
        await again();
        after?.(said.id);
      } catch (err) {
        say('grpn-problem', err.message);
      }
      doing(q('go'));
    });
  };
  function newGroup(g, up = '', made = null) {
    if (!dlg) build();
    [editing, after] = [g, made];
    q('title').textContent = g ? `Rename ${g.name}` : 'New group';
    q('lead').textContent = g ? 'Only its name changes. Its computers and each role\'s level stay as they are.' : 'A group can stay empty until computers are put in it.';
    q('name').value = g?.name || '';
    q('up').innerHTML = `<option value="">Nothing: a group of its own</option>${all().filter((x) => !x.parent).map((x) => `<option value="${esc(x.id)}"${x.id === up ? ' selected' : ''}>${esc(x.name)}</option>`).join('')}`;
    q('up').hidden = !!g;
    q('up-label').hidden = !!g;
    q('go').textContent = g ? 'Save' : 'Create group';
    fit();
    dlg.showModal();
    q('name').focus();
  }
  $('grp-new').addEventListener('click', () => newGroup(null));
  $('grp-table').addEventListener('click', (e) => {
    const g = find(e.target.closest('[data-grp-row]')?.dataset.grpRow);
    if (g) (R.panel.shows('groups', g.id) ? R.panel.close() : panel(g));
  });
  $('grp-table').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-grp-row]')) e.target.click(); });
  R.panel.el.addEventListener('click', (e) => {
    const g = R.panel.is('groups') && find(R.panel.key);
    if (!g) return;
    if (e.target.closest('[data-grp-inside]')) newGroup(null, g.id);
    else if (e.target.closest('[data-grp-rename]')) newGroup(g);
    else if (e.target.closest('[data-grp-delete]')) {
      sure(`Delete the group ${g.name}?`, 'It holds no computers. A field or a watched program that was only for it stays, for no computer.', 'Delete', async () => {
        try {
          await send(`/api/devices/groups/${encodeURIComponent(g.id)}/delete`);
          R.panel.close();
          toast(`${g.name} was deleted.`);
        } catch (err) {
          toast(`Could not delete ${g.name}.`, err.message, { tone: 'warn' });
        }
        again();
      });
    }
  });

  // Read when Devices, its settings or Roles and people open: each names the groups.
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, sub] = e.detail;
    if ((has('seats.view') || has('access.view') || has('seats.settings')) && (page === 'seats' || (page === 'settings' && (sub === 'seats' || sub === 'people')))) again();
  });
})();
