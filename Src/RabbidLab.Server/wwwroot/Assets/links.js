// The Links page: your links in the view you picked, their groups, and reading them again
(() => {
  const R = window.RabbidLab;
  const { $, esc, say, has, count, toast } = R;
  const L = R.links;

  const VIEWS = [
    ['panels', 'Panels', 'view-tiles', 'Each group a panel, its links as cards.'],
    ['plain', 'No boxes', 'view-list', 'No boxes: the logo, the name and the address.'],
    ['logos', 'Big logos', 'view-icons', 'Big logos, the ones you opened lately first.'],
    ['pictures', 'Pictures', 'browser', 'A picture of each page.'],
    ['board', 'Board', 'columns', 'Small, wide and big, as you arrange them.'],
    ['folders', 'Folders', 'box', 'A folder for each group.'],
    ['list', 'List', 'list', 'A row for each link, with columns.'],
  ];

  const listArea = $('ln-list');
  const groupList = $('ln-nav');
  const folderWindow = $('ln-folder');

  // the group being arranged on the board
  L.arranging = null;
  let openFolder = null;
  let showsHidden = false;

  L.isOpen = () => R.where()[0] === 'links';

  // --- drawing ---
  const isTable = () => L.view === 'list' && !L.mode && L.all.length > 0;
  const isShown = (link) => showsHidden || !L.hidden.has(link.id);
  const searchText = () => $('ln-fbar').querySelector('[data-fb="text"]')?.value.trim();

  function shownLinks() {
    const matches = L.filterBar.test();
    return L.all.filter((link) => matches(link) && isShown(link));
  }

  function drawCount() {
    $('rail-links').textContent = L.mine().length || '';
    $('ln-tab-yours').textContent = L.mine().length;
    // Overview and Admin portals show them too
    document.dispatchEvent(new Event('rabbidlab:links'));
  }

  function drawTools() {
    $('ln-fbar').hidden = !L.all.length;
    // rows already have ticks
    $('ln-select').hidden = L.view === 'list';
    $('ln-hidden').hidden = !L.hidden.size;
    $('ln-hidden').setAttribute('aria-pressed', String(showsHidden));
    $('ln-hidden').dataset.tip = showsHidden ? 'Leave hidden links out' : 'Show the links you hid';
    $('ln-hidden-n').textContent = L.hidden.size;
  }

  function groupLink(key, name, links, isCurrent) {
    const down = links.filter(L.isDown).length;
    return `
      <a href="#links" data-ln-g="${esc(key)}"${isCurrent ? ' aria-current="page"' : ''}>
        <span>${esc(name)}</span>
        ${down ? `<i class="ln-gdown">${down} down</i>` : ''}
        <small>${links.length}</small>
      </a>`;
  }

  function drawGroups() {
    const matches = L.filterBar.test('group');
    const links = L.all.filter((link) => matches(link) && isShown(link));
    const picked = L.filterBar.picked('group');
    const names = L.inGroup('', links).length ? [...L.groups, ''] : L.groups;
    const groups = names.map((group) => {
      const name = group || L.NO_GROUP;
      return groupLink(group, name, L.inGroup(group, links), picked.includes(name));
    });

    groupList.hidden = !L.groups.length && !L.mine().some(L.isChecked);
    groupList.innerHTML = groupLink('*', 'All links', links, !picked.length) + groups.join('') + L.checksHtml();
  }

  function groupHtml({ name, links }) {
    const heading = groupTools.heading(name, links.length).replace('<h2>', `<h2>${L.groupIcon(name)}`);
    const add = has('links.edit') ? ` <button type="button" class="link" data-addto="${esc(name)}">Add a link</button>` : '';
    const empty = `<p class="hint lnone">No links in this group yet.${add}</p>`;
    return `
      <section class="lgroup" data-name="${esc(name)}">
        ${L.groups.length ? heading : ''}
        ${links.length ? L.cardsHtml(links) : empty}
      </section>`;
  }

  function drawCards(links) {
    const isFiltered = L.filterBar.any();
    const isFolders = L.view === 'folders' && !L.mode;
    const groups = [...L.groups, '']
      .map((name) => ({ name, links: L.inGroup(name, links) }))
      .filter((group) => group.links.length || (group.name && !isFiltered));

    let html = groups.map(groupHtml).join('');
    if (isFolders) {
      html = links.length ? L.foldersHtml(groups) : '';
    }
    const nothing = L.all.length ? '<p class="hint">No links match the filter.</p>' : '';
    listArea.innerHTML = html || nothing;

    if (!isFiltered && !isFolders) {
      listArea.insertAdjacentHTML('beforeend', groupTools.out(groups.some(({ name }) => !name)));
    }
    if (L.view === 'logos' && !L.mode) {
      if (!isFiltered) {
        listArea.insertAdjacentHTML('afterbegin', L.recentHtml(links));
      } else if (searchText()) {
        // Enter opens this one
        listArea.querySelector('.lv-app')?.classList.add('first');
      }
    }
    groupTools.settle();
    L.paint(listArea);
  }

  function drawLinks() {
    const links = shownLinks();
    listArea.hidden = isTable();
    $('ln-card').hidden = !isTable();
    // the list has it beside its Actions
    $('ln-add-pair').hidden = isTable();
    listArea.classList.remove(...VIEWS.map(([view]) => `lv-${view}`));
    if (!L.mode) {
      listArea.classList.add(`lv-${L.view}`);
    }

    if (isTable()) {
      listArea.innerHTML = '';
      L.drawTable(links);
    } else {
      drawCards(links);
    }
  }

  function drawEmpty() {
    $('ln-empty').hidden = L.all.length > 0 || L.groups.length > 0;
    $('ln-empty-text').textContent = has('links.edit')
      ? `Add the devices and sites you sign in to every day, such as your router, NAS or iDRACs. Paste an address and ${R.app()} fills in the name, icon and IP address.`
      : 'No links have been added.';
  }

  L.draw = () => {
    drawTools();
    L.filterBar.draw();
    drawGroups();
    drawLinks();
    viewMenu.draw();
    drawFolder();
    drawEmpty();
    drawCount();
    L.drawTop();
    L.drawEditState();
    L.startClock();
  };

  function redraw() {
    if (L.isOpen()) {
      L.draw();
    } else {
      drawCount();
    }
  }

  // --- reading ---
  const ONE_MINUTE = 60000;
  let revision = 0;
  let nextCheck = 60;
  let timer = 0;
  // on their way to the server, a read in between would undo them
  let hiding = 0;
  let savingLayout = 0;

  L.take = (answer) => {
    L.all = answer.links;
    L.groups = answer.groups;
    L.checks = answer.checks;
    L.roles = answer.roles;
    L.hidden = new Set(answer.hidden);
    L.opened = answer.opened;
    if (!savingLayout) {
      L.view = answer.layout.view;
      L.sizes = answer.layout.sizes;
    }
    if (!L.hidden.size) {
      showsHidden = false;
    }
    revision = answer.revision;
    L.isRead = true;
  };

  async function readStates() {
    const answer = await R.get('/api/links/states');
    nextCheck = answer.next;
    return {
      states: answer.states,
      revision: answer.revision,
      round: { checked: answer.checked, took: answer.took, due: answer.due },
      links: answer.revision === revision ? null : await R.get('/api/links'),
    };
  }

  const isBusy = () => groupTools.busy() || hiding > 0;

  function takeStates({ states, round, links }) {
    L.states = states;
    L.takeRound(round);
    if (links && !isBusy()) {
      L.take(links);
    }
  }

  // on any other page only the number beside Links needs them
  async function checkFromElsewhere() {
    clearTimeout(timer);
    if (L.isOpen()) {
      return;
    }
    if (!document.hidden) {
      try {
        takeStates(await readStates());
        drawCount();
      } catch {
        // the next one will do
      }
    }
    timer = setTimeout(checkFromElsewhere, nextCheck * 1000);
  }

  L.live = R.live({
    page: () => L.isOpen() && has('links.view'),
    hold: () => isBusy() || L.isRefreshing,
    every: () => Math.min(nextCheck, 10) * 1000,
    read: readStates,
    now: () => ({ states: L.states, revision, round: L.round, links: null }),
    draw: (answer) => {
      takeStates(answer);
      if (answer.links) {
        say('ln-problem', '');
      }
      L.draw();
    },
    areas: () => [listArea, $('ln-table')],
  });

  L.checkStates = () => (L.isOpen() ? L.live.now() : checkFromElsewhere());

  L.refresh = async () => {
    try {
      L.take(await R.get('/api/links'));
      say('ln-problem', '');
    } catch (err) {
      // read them again with the next states
      revision = -1;
      say('ln-problem', err.message);
    }
    redraw();
    L.checkStates();
  };

  // --- hiding one from your own page ---
  function setHidden(id, isHidden) {
    if (isHidden) {
      L.hidden.add(id);
    } else {
      L.hidden.delete(id);
    }
    if (!L.hidden.size) {
      showsHidden = false;
    }
  }

  function hideToast({ id, name }, isHidden) {
    if (isHidden) {
      const undo = { label: 'Undo', run: () => hide(id, false) };
      toast(`${name} hidden.`, 'Only from your links. Everyone else still sees it.', { action: undo });
    } else {
      toast(`${name} is back in your links.`);
    }
  }

  async function hide(id, isHidden) {
    const link = L.find(id);
    if (!link || L.hidden.has(id) === isHidden) {
      return;
    }

    setHidden(id, isHidden);
    hiding += 1;
    L.draw();
    try {
      const answer = await R.send('/api/links/hide', { id, hidden: isHidden });
      hiding -= 1;
      // the last answer has them all
      if (!hiding) {
        L.take(answer);
      }
      hideToast(link, isHidden);
    } catch (err) {
      hiding -= 1;
      setHidden(id, !isHidden);
      toast('Could not change the link.', err.message, { tone: 'warn' });
    }
    L.draw();
  }

  $('ln-hidden').addEventListener('click', () => {
    showsHidden = !showsHidden;
    L.draw();
  });

  // --- the view, and the sizes on the board ---
  async function saveLayout(change) {
    savingLayout += 1;
    try {
      const layout = await R.send('/api/links/layout', change);
      savingLayout -= 1;
      const isSame = layout.view === L.view && JSON.stringify(layout.sizes) === JSON.stringify(L.sizes);
      if (!savingLayout && !isSame) {
        L.view = layout.view;
        L.sizes = layout.sizes;
        L.draw();
      }
    } catch (err) {
      savingLayout -= 1;
      toast('Could not keep your layout.', err.message, { tone: 'warn' });
    }
  }

  function setView(view) {
    if (view === L.view) {
      return;
    }
    L.view = view;
    L.arranging = null;
    openFolder = null;
    L.picked.clear();
    L.draw();
    const [, name] = VIEWS.find(([key]) => key === view);
    toast(`${name}.`, 'Your links show this way, kept for you wherever you sign in.');
    saveLayout({ view });
  }

  const viewMenu = R.viewMenu({
    button: $('ln-view'),
    menu: $('ln-view-menu'),
    views: () => VIEWS,
    now: () => L.view,
    mini: L.smallView,
    painted: L.paint,
    pick: setView,
  });

  function toggleArranging(group) {
    const isDone = L.arranging === group;
    L.arranging = isDone ? null : group;
    L.draw();
    if (isDone) {
      toast(`${group || L.NO_GROUP} is arranged.`, 'Only for you: everyone arranges their own page.');
    }
  }

  function changeSize(id) {
    const size = { s: 'w', w: 'b', b: 's' }[L.sizes[id] || 's'];
    if (size === 's') {
      delete L.sizes[id];
    } else {
      L.sizes[id] = size;
    }
    L.draw();
    listArea.querySelector(`[data-size="${CSS.escape(id)}"]`).focus();
    saveLayout({ id, size });
  }

  // --- an open folder ---
  function folderState(links) {
    const web = links.filter(L.isChecked);
    const down = web.filter(L.isDown).length;
    const late = web.filter(L.isLate).length;
    if (down) {
      return `, ${down} down`;
    }
    if (late) {
      return `, ${late} not responding`;
    }
    return web.length && web.every((link) => L.status(link) === 'up') ? ', all responding' : '';
  }

  function drawFolder() {
    const isThere = [...L.groups, ''].includes(openFolder);
    if (L.view !== 'folders' || L.mode || !isThere) {
      openFolder = null;
      folderWindow.close();
      return;
    }

    const links = L.inGroup(openFolder, shownLinks());
    $('ln-folder-ic').innerHTML = L.groupIcon(openFolder);
    $('ln-folder-title').textContent = openFolder || L.NO_GROUP;
    $('ln-folder-sub').textContent = `${count(links.length, 'link')}${folderState(links)}`;
    $('ln-folder-all').hidden = links.length < 2;
    $('ln-folder-all').dataset.openall = openFolder;
    $('ln-folder-links').innerHTML = links.length
      ? L.cardsHtml(links)
      : '<p class="hint">None of its links match the filter.</p>';
    R.paint($('ln-folder-links'));
    if (!folderWindow.open) {
      folderWindow.showModal();
    }
  }

  folderWindow.addEventListener('close', () => {
    openFolder = null;
  });
  folderWindow.addEventListener('click', (e) => {
    if (e.target === folderWindow || e.target.closest('[data-fx]')) {
      folderWindow.close();
    }
  });

  // --- groups ---
  const byName = (a, b) => a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: 'base' });
  const orderNow = () => JSON.stringify([...L.groups, ''].map((group) => L.inGroup(group).map(({ id }) => id)));

  // ids is the whole group in its new order
  async function arrange(group, ids) {
    const moved = ids.map(L.find).filter(Boolean);
    moved.forEach((link) => {
      link.group = group || null;
    });
    L.all = [...L.all.filter((link) => !moved.includes(link)), ...moved];
    L.draw();

    const drawn = orderNow();
    try {
      L.take(await R.send('/api/links/arrange', { group, ids }));
      say('ln-problem', '');
    } catch (err) {
      say('ln-problem', err.message);
    }
    if (orderNow() !== drawn) {
      L.draw();
    }
  }

  function moveLink(id, group, ids) {
    // the filter hides some of the group, so it goes to the end of all of it
    const others = L.inGroup(group).filter((link) => link.id !== id).map((link) => link.id);
    arrange(group, L.filterBar.any() ? [...others, id] : ids);
  }

  function sortGroup(group, direction) {
    const links = L.inGroup(group).sort(byName);
    if (direction === 'za') {
      links.reverse();
    }
    arrange(group, links.map(({ id }) => id));
  }

  function sortedAs(group) {
    const links = L.inGroup(group);
    const isInOrder = (isRight) => links.every((link, index) => !index || isRight(byName(links[index - 1], link)));
    if (isInOrder((difference) => difference <= 0)) {
      return 'az';
    }
    return isInOrder((difference) => difference >= 0) ? 'za' : '';
  }

  function headingButtons(group, number) {
    if (L.mode) {
      return L.pickAllButton(group);
    }
    const isArranging = L.arranging === group;
    const arrangeButton = `
      <button type="button" class="link lv-arr${isArranging ? ' on' : ''}" data-arrange="${esc(group)}">
        ${isArranging ? 'Done' : 'Arrange'}
      </button>`;
    const openButton = `
      <button type="button" class="link lopen" data-openall="${esc(group)}" data-tip="Each in a new tab">Open all</button>`;
    return (L.view === 'board' && number ? arrangeButton : '') + (number > 1 ? openButton : '');
  }

  const groupTools = R.groupTools(listArea, {
    api: '/api/links/groups',
    thing: 'link',
    problem: 'ln-problem',
    can: () => has('links.edit'),
    names: () => L.groups,
    order: (names) => {
      L.groups = names;
    },
    count: (name) => L.inGroup(name).length,
    also: headingButtons,
    places: true,
    move: moveLink,
    sort: sortGroup,
    sorted: sortedAs,
    take: L.take,
    draw: L.draw,
    renamed: (name, to) => {
      L.filterBar.rename('group', name, to);
      L.draw();
    },
  });
  $('ln-newgroup').addEventListener('click', groupTools.create);

  groupList.addEventListener('click', (e) => {
    const group = e.target.closest('[data-ln-g]')?.dataset.lnG;
    if (group === undefined) {
      return;
    }
    e.preventDefault();
    L.filterBar.pick('group', group === '*' ? [] : [group || L.NO_GROUP]);
  });

  // --- opening them ---
  const browserUrl = (url) => (URL.canParse(url) ? new URL(url).href : url);
  let redrawTimer = 0;

  L.noteOpened = async (id) => {
    L.opened[id] = { last: new Date().toISOString(), week: (L.opened[id]?.week || 0) + 1 };
    // these two don't say when
    if (L.view !== 'plain' && L.view !== 'folders') {
      clearTimeout(redrawTimer);
      redrawTimer = setTimeout(redraw, 300);
    }
    try {
      L.opened[id] = await R.send(`/api/links/${encodeURIComponent(id)}/opened`, {});
    } catch {
      // the next read has it right
    }
  };

  // browsers allow one tab a click until pop-ups are allowed here
  let blocked = [];

  function openTab(url) {
    const tab = window.open(url, '_blank');
    if (!tab) {
      return false;
    }
    tab.opener = null;
    const link = L.all.find((item) => browserUrl(item.url) === browserUrl(url));
    if (link) {
      L.noteOpened(link.id);
    }
    return true;
  }

  L.openAll = (urls) => {
    blocked = urls.filter((url) => !openTab(url));
    if (!blocked.length) {
      $('lopen-dialog').close();
      return;
    }

    const again = blocked.length === 1 ? 'Open the last link' : `Open the remaining ${blocked.length}`;
    $('lopen-title').textContent = `Opened ${urls.length - blocked.length} of ${urls.length} links`;
    $('lopen-site').textContent = location.origin;
    $('lopen-site2').textContent = location.origin;
    $('lopen-again').textContent = again;
    $('lopen-go').textContent = again;
    if (!$('lopen-dialog').open) {
      $('lopen-dialog').showModal();
    }
  };
  $('lopen-go').addEventListener('click', () => L.openAll(blocked));
  $('lopen-close').addEventListener('click', () => $('lopen-dialog').close());

  $('ln-fbar').addEventListener('keydown', (e) => {
    const first = listArea.querySelector('.lv-app.first');
    if (e.key !== 'Enter' || !first || !e.target.matches('[data-fb="text"]')) {
      return;
    }
    e.preventDefault();
    openTab(L.find(first.dataset.id).url);
  });

  // --- clicks ---
  function clickOnLink(e) {
    const button = e.target.closest('button');
    const anchor = e.target.closest('a.lv-go');
    const { hide: hideId, edit, openall } = button?.dataset || {};
    if (anchor) {
      L.noteOpened(anchor.closest('[data-id]').dataset.id);
    } else if (hideId) {
      hide(hideId, !L.hidden.has(hideId));
    } else if (edit) {
      L.edit(L.find(edit));
    } else if (openall !== undefined) {
      L.openAll(L.inGroup(openall, shownLinks()).map(({ url }) => url));
    }
  }

  for (const area of [listArea, $('ln-table'), folderWindow]) {
    area.addEventListener('click', clickOnLink);
    // the middle button opens a tab too
    area.addEventListener('auxclick', (e) => {
      if (e.button === 1 && e.target.closest('a.lv-go')) {
        clickOnLink(e);
      }
    });
  }

  listArea.addEventListener('click', (e) => {
    const { arrange: group, size, folder, addto } = e.target.closest('button')?.dataset || {};
    if (group !== undefined) {
      toggleArranging(group);
    } else if (size) {
      changeSize(size);
    } else if (folder !== undefined) {
      openFolder = folder;
      drawFolder();
    } else if (addto) {
      L.add(addto);
    }
  });

  // --- showing the page ---
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , [tab]] = e.detail;
    clearTimeout(timer);
    if (L.mode) {
      L.setMode('');
    }
    if (!has('links.view')) {
      return;
    }
    if (page !== 'links') {
      timer = setTimeout(checkFromElsewhere, ONE_MINUTE);
      return;
    }

    if (L.isRead) {
      L.draw();
    }
    const isForAlerts = tab === 'watch';
    if (isForAlerts) {
      history.replaceState(null, '', '#links');
    }
    L.refresh().then(() => {
      if (isForAlerts && has('links.edit') && has('sensors.edit')) {
        L.setMode('alerts');
      }
    });
  });

  document.addEventListener('visibilitychange', () => {
    if (!document.hidden && has('links.view')) {
      checkFromElsewhere();
    }
  });
  document.addEventListener('rabbidlab:me', () => {
    if (has('links.view') && !L.isOpen()) {
      L.refresh();
    }
  });
})();
