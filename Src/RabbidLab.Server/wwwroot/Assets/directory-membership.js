// the Member of and Members tabs: ticks, removing, and reading who is in a group
(() => {
  const R = window.RabbidLab;
  const { esc, svg, count, sameText } = R;
  const { directory } = R;
  const { requests, run } = R.directoryChanges;
  const { displayName, picture } = R.directoryParts;

  // nobody is in their primary group on paper
  const EMPTY = {
    users: 'Domain Users (primary group) only.',
    computers: 'Domain Computers (primary group) only.',
    groups: 'Not a member of any groups.',
  };

  let members = null; // the open group's, or { problem }
  let membersOf = ''; // its DN
  let picked = new Set(); // DNs, on whichever of the two tabs is open

  // Staff / Sales, from the end of a DN
  function placeOf(dn) {
    const names = [];
    for (let parent = directory.parentOf(dn); parent && !directory.isDomain(parent); parent = directory.parentOf(parent)) {
      names.unshift(directory.nameOf(parent));
    }
    return names.join(' / ') || directory.info.state.domain;
  }

  async function read(group) {
    const answer = await R.get(`/api/ad/groups/members?dn=${encodeURIComponent(group.dn)}`);
    const found = answer.map((member) => ({
      dn: member.dn,
      name: member.name,
      kind: member.kind,
      where: member.where,
      sub: member.username || member.where || '',
    }));
    return Object.assign(found, { more: answer.more });
  }

  async function readOpen(group) {
    membersOf = group.dn;
    members = null;
    const answer = await read(group).catch((error) => ({ problem: error.message }));
    // another group can be open by now
    if (membersOf === group.dn) {
      members = answer;
      R.directoryPanel.draw();
    }
  }

  // --- the list, the same for both tabs ---
  function faceOf(item) {
    // from another domain, or something AD has no page for
    if (item.kind === 'other') {
      return `<span class="pic small">${svg('user')}</span>`;
    }
    return picture(item.kind, item.name, 'small');
  }

  function lineHtml(item, canChange, removeLabel) {
    const tick = `
      <label class="tk">
        <input type="checkbox" data-dw-pick="${esc(item.dn)}"${picked.has(item.dn) ? ' checked' : ''} aria-label="Select ${esc(item.name)}">
      </label>`;
    const remove = `
      <button type="button" class="at-more dw-x" data-dw-out="${esc(item.dn)}" data-tip="Remove" aria-label="${esc(removeLabel)}">
        ${svg('x')}
      </button>`;
    return `
      <div class="mrow">
        ${canChange ? tick : ''}
        ${faceOf(item)}
        <div class="two"><b>${esc(item.name)}</b><small>${esc(item.sub)}</small></div>
        ${canChange ? remove : ''}
      </div>`;
  }

  function headLine(total) {
    const isAll = picked.size === total;
    const isMixed = picked.size > 0 && !isAll;
    return `
      <div class="mrow dw-pick-head">
        <label class="tk">
          <input type="checkbox" data-dw-pick-all${isAll ? ' checked' : ''}${isMixed ? ' data-mixed' : ''} aria-label="Select all">
        </label>
        <span>${picked.size ? `${picked.size} selected` : 'Select all'}</span>
      </div>`;
  }

  function listHtml(items, canChange, removeLabelOf) {
    const here = new Set(items.map((item) => item.dn));
    picked = picked.intersection(here);
    return `
      <div class="dw-list">
        ${canChange ? headLine(items.length) : ''}
        ${items.map((item) => lineHtml(item, canChange, removeLabelOf(item))).join('')}
      </div>`;
  }

  function buttons(hasRows, command, label) {
    if (!R.has('ad.groups')) {
      return '';
    }
    const number = picked.size ? ` (${picked.size})` : '';
    const remove = `
      <button type="button" class="small" data-dw-remove${picked.size ? '' : ' disabled'}>${svg('user-minus')}Remove${number}</button>`;
    return `
      <span class="dw-sec-do">
        ${hasRows ? remove : ''}
        <button type="button" class="small" data-dw-cmd="${command}">${svg('user-plus')}${label}</button>
      </span>`;
  }

  // --- Member of ---
  function groupsPane(page, row) {
    const groups = (row.groups || []).map((group) => ({ dn: group.dn, name: group.name, kind: 'group', sub: placeOf(group.dn) }));
    const body = groups.length
      ? listHtml(groups, R.has('ad.groups'), (group) => `Remove from ${group.name}`)
      : R.none(EMPTY[page]);
    return R.section(`Member of <small>${groups.length}</small>`, body, buttons(groups.length > 0, 'groups-add', 'Add to groups'));
  }

  // --- Members ---
  function membersPane(page, group) {
    if (membersOf !== group.dn) {
      readOpen(group);
    }
    const isRead = Array.isArray(members);
    let body = `<div class="op-items">${'<i class="sk op-sk"></i>'.repeat(4)}</div>`;
    if (members?.problem) {
      body = `<p class="hint problem">${esc(members.problem)}</p>`;
    } else if (isRead) {
      body = members.length ? listHtml(members, R.has('ad.groups'), (member) => `Remove ${member.name}`) : R.none('No members.');
    }
    const title = isRead ? `Members <small>${members.length}</small>` : 'Members';
    return R.section(title, body, buttons(isRead && members.length > 0, 'members-add', 'Add members'));
  }

  // --- removing ---
  function itemsOn(tab, row) {
    if (tab === 'members') {
      return Array.isArray(members) ? members : [];
    }
    return row.groups || [];
  }

  function remove({ tab, page, row }, items) {
    const isMembers = tab === 'members';
    const what = items.length === 1 ? items[0].name : count(items.length, isMembers ? 'member' : 'group');
    const said = isMembers ? `${what} from ${row.name}` : `${displayName(row)} from ${what}`;
    const dns = items.map((item) => item.dn);

    const go = () => {
      picked.clear();
      run(page, [row], {
        doing: isMembers ? 'Removing members' : 'Removing from groups',
        done: `Removed ${said}.`,
        request: () => (isMembers ? requests.members(row, { remove: dns }) : requests.groups(page, row, { remove: dns })),
      });
    };

    if (items.length === 1) {
      go();
    } else {
      const names = items.map((item) => item.name).join(', ');
      R.sure(`Remove ${said}?`, names, isMembers ? 'Remove members' : 'Remove from groups', go);
    }
  }

  function click(event, place) {
    const one = event.target.closest('[data-dw-out]');
    const items = itemsOn(place.tab, place.row);
    if (one) {
      remove(place, items.filter((item) => sameText(item.dn, one.dataset.dwOut)));
    } else if (event.target.closest('[data-dw-remove]')) {
      remove(place, items.filter((item) => picked.has(item.dn)));
    }
  }

  // answers whether it was one of its ticks
  function tick(box, { tab, row }) {
    if (box.dataset.dwPick !== undefined) {
      if (box.checked) {
        picked.add(box.dataset.dwPick);
      } else {
        picked.delete(box.dataset.dwPick);
      }
      return true;
    }
    if (box.dataset.dwPickAll !== undefined) {
      picked = new Set(box.checked ? itemsOn(tab, row).map((item) => item.dn) : []);
      return true;
    }
    return false;
  }

  function clearTicks() {
    picked.clear();
  }

  function forget() {
    membersOf = '';
  }

  R.directoryMembership = { read, groupsPane, membersPane, click, tick, clearTicks, forget };
})();
