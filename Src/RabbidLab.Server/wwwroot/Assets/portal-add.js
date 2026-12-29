// The Add from the catalogue window: tick admin portals, and each becomes a link
(() => {
  const R = window.RabbidLab;
  const { $, esc, say, has, count } = R;
  const L = R.links;
  const P = R.portals;

  const dialog = $('cat-dialog');
  const LINK_GROUP = 'Admin portals';

  // a group's id, all, or ticked
  let open = 'all';
  const ticked = new Set();

  // --- drawing ---
  function shownPortals() {
    const portals = P.all.filter(({ id, group }) => open === 'all' || group === open || (open === 'ticked' && ticked.has(id)));
    return portals.filter((portal) => P.matches(portal, $('cat-find').value));
  }

  function groupButton(id, label, number, tickedNumber = 0) {
    return `
      <button type="button" data-cat-g="${id}"${open === id ? ' aria-current="true"' : ''}>
        <span>${esc(label)}</span>
        ${tickedNumber ? `<b>${tickedNumber}</b>` : ''}
        <small>${number}</small>
      </button>`;
  }

  function drawGroups() {
    const groups = P.groups.map(({ id, name, portals }) => {
      const tickedHere = portals.filter((portal) => ticked.has(portal.id)).length;
      return groupButton(id, name, portals.length, tickedHere);
    });
    $('cat-groups').innerHTML = `
      ${groupButton('all', 'All portals', P.all.length)}
      ${groupButton('ticked', 'Selected', ticked.size)}
      <i></i>
      ${groups.join('')}`;
  }

  function rowHtml(portal) {
    const isAdded = Boolean(P.linkOf(portal));
    const state = isAdded ? ' checked disabled' : '';
    return `
      <label class="pk-row lp-row${isAdded ? ' lp-had' : ''}">
        <input type="checkbox" data-cat-tick="${esc(portal.id)}"${ticked.has(portal.id) ? ' checked' : state}>
        ${P.face(portal)}
        <span class="lp-name">${esc(portal.name)}</span>
        <span class="lp-what">${esc(portal.what)}</span>
        ${isAdded ? '<span class="lp-tag">In Links</span>' : `<code class="lp-host">${esc(L.hostOf(portal.url))}</code>`}
      </label>`;
  }

  function drawRows() {
    const text = $('cat-find').value.trim();
    const portals = shownPortals();
    const hasHeadings = open === 'all' && !text;
    const rows = portals.map((portal, index) => {
      const isFirst = portals[index - 1]?.group !== portal.group;
      const heading = hasHeadings && isFirst ? `<p class="lp-ghead">${esc(P.groupName(portal.group))}</p>` : '';
      return heading + rowHtml(portal);
    });
    const nothing = text ? `No portals match "${text}".` : 'No portals selected.';
    $('cat-rows').innerHTML = rows.join('') || `<p class="lp-none">${esc(nothing)}</p>`;
    R.paint($('cat-rows'));
  }

  function drawFoot() {
    $('cat-n').textContent = ticked.size ? `${ticked.size} selected` : 'None selected';
    $('cat-go').disabled = !ticked.size;
    $('cat-go').textContent = ticked.size ? `Add ${count(ticked.size, 'link')}` : 'Add links';
  }

  function draw() {
    drawGroups();
    drawRows();
    drawFoot();
  }

  // --- opening it ---
  function fillGroups() {
    const isThere = L.groups.includes(LINK_GROUP);
    const canMakeIt = has('links.edit') && !isThere;
    const choices = [...L.groups.map((name) => [name, name]), ['', L.NO_GROUP]];
    if (canMakeIt) {
      choices.unshift([L.NEW_GROUP, `New group: ${LINK_GROUP}`]);
    }
    const usual = isThere ? LINK_GROUP : '';
    $('cat-to').innerHTML = R.options(choices, canMakeIt ? L.NEW_GROUP : usual);
  }

  function fillWho() {
    const choices = [];
    if (has('links.edit')) {
      choices.push(['all', 'Everyone'], ...L.roles.map(({ id, name }) => [id, name]));
    }
    if (has('links.own')) {
      choices.push(['me', 'Only you']);
    }
    $('cat-who').innerHTML = R.options(choices, choices[0][0]);
  }

  P.add = (portals = []) => {
    if (!L.canAdd()) {
      return;
    }
    open = portals.length ? 'ticked' : 'all';
    ticked.clear();
    for (const { id } of portals) {
      ticked.add(id);
    }
    $('cat-find').value = '';
    fillGroups();
    fillWho();
    say('cat-problem', '');
    draw();
    dialog.showModal();
    $('cat-find').focus();
  };

  // --- adding them ---
  function whoBody(picked) {
    const isRole = picked !== 'all' && picked !== 'me';
    return isRole ? { who: 'roles', roles: [picked] } : { who: picked, roles: null };
  }

  function whoSeesThem(picked) {
    const words = { all: 'Everyone sees them.', me: 'Only you see them.' };
    return words[picked] || `${L.roleName(picked)} sees them.`;
  }

  async function addPicked() {
    const portals = P.all.filter(({ id }) => ticked.has(id));
    const group = $('cat-to').value === L.NEW_GROUP ? LINK_GROUP : $('cat-to').value;
    const who = $('cat-who').value;
    const showThem = {
      label: 'Show',
      run: () => {
        location.hash = '#links';
      },
    };

    say('cat-problem', '');
    R.doing($('cat-go'), 'Adding');
    let done = 0;
    try {
      for (const { id, name, url, what } of portals) {
        await R.send('/api/links', {
          url,
          name: name.slice(0, 60),
          description: what.slice(0, 200),
          group,
          catalog: id,
          ...whoBody(who),
        });
        ticked.delete(id);
        done += 1;
      }
      dialog.close();
      R.toast(`${count(done, 'link')} added${group ? ` to ${group}` : ''}.`, whoSeesThem(who), { action: showThem });
    } catch (err) {
      say('cat-problem', `${done ? `Added ${done} of ${portals.length}. ` : ''}${err.message}`);
    }
    R.doing($('cat-go'));
    await L.refresh();
    draw();
  }

  // --- clicks ---
  $('cat-groups').addEventListener('click', (e) => {
    const id = e.target.closest('[data-cat-g]')?.dataset.catG;
    if (id) {
      open = id;
      drawGroups();
      drawRows();
    }
  });
  $('cat-find').addEventListener('input', drawRows);
  $('cat-all').addEventListener('click', () => {
    for (const portal of shownPortals()) {
      if (!P.linkOf(portal)) {
        ticked.add(portal.id);
      }
    }
    draw();
  });
  $('cat-rows').addEventListener('change', ({ target }) => {
    if (target.checked) {
      ticked.add(target.dataset.catTick);
    } else {
      ticked.delete(target.dataset.catTick);
    }
    drawGroups();
    drawFoot();
  });
  $('cat-cancel').addEventListener('click', () => dialog.close());
  $('cat-go').addEventListener('click', addPicked);
})();
