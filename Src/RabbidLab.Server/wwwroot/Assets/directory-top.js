// the numbers at the top of the Active Directory pages, and New: over a list, or at the top where there is none, like on the Org chart
(() => {
  const R = window.RabbidLab;
  const { $, esc } = R;
  const { directory } = R;
  const { pages, lists, open, totals } = directory;

  const NEW = {
    users: { icon: 'user-plus', label: 'New user', run: () => R.newAccount.openUser() },
    groups: { icon: 'users', label: 'New group', run: () => R.newGroup.openGroup() },
    computers: { icon: 'laptop', label: 'New computer', run: () => R.newGroup.openComputer() },
  };
  const FAILED = '—';
  let isOrgFailed = false;

  const isTool = (page) => page === 'org' || page === 'attrs';
  const isNotSetUp = () => Boolean(directory.info) && !directory.info.state;
  const canMake = () => Boolean(directory.info?.state) && !directory.info.state.readOnly;

  const isOnList = () => R.where()[0] === 'ad' && open.page in NEW;
  const newThing = () => NEW[isOnList() ? open.page : 'users'];

  // null while it's being read
  function numberHtml([number, label]) {
    const shown = number === null ? '<i class="sk sk-num"></i>' : esc(number.toLocaleString());
    return `<div><b>${shown}</b><span>${esc(label)}</span></div>`;
  }

  // what's been read so far. The Org chart reads the people itself, so that one is on its way
  function toolNumbers(page) {
    const waiting = isOrgFailed ? FAILED : null;
    return ['users', 'groups', 'computers']
      .filter((key) => totals[key] !== undefined || (key === 'users' && page === 'org' && !isNotSetUp()))
      .map((key) => [totals[key] ?? waiting, pages[key].title]);
  }

  function pageNumbers() {
    if (isNotSetUp()) {
      return [];
    }
    const { stats, numbers, nouns } = pages[open.page];
    const list = lists[open.page];
    const waiting = open.problem ? FAILED : null;
    if (numbers) {
      return numbers(list).map(([number, label]) => [number ?? waiting, label]);
    }
    return stats.map((key) => {
      const label = key === 'all' ? R.upperFirst(nouns[1]) : R.directoryViews.find(key).label;
      return [list ? R.directoryViews.numbers()[key] : waiting, label];
    });
  }

  function draw() {
    const page = R.where()[0];
    if (page !== 'ad' && !isTool(page)) {
      return;
    }
    const isReadOnly = Boolean(directory.info?.state?.readOnly);
    $('dir-cmd').hidden = isNotSetUp() || isReadOnly || isOnList();
    for (const id of ['dir-add', 'dir-add-more']) {
      $(id).hidden = isReadOnly || !isOnList();
    }
    for (const id of ['dir-new', 'dir-new-more', 'dir-add', 'dir-add-more']) {
      $(id).disabled = !directory.info?.state;
    }
    const { icon, label } = newThing();
    R.newLabel($('dir-new'), icon, label);
    R.newLabel($('dir-add'), icon, label);
    $('dir-stats').innerHTML = (page === 'ad' ? pageNumbers() : toolNumbers(page)).map(numberHtml).join('');
  }

  for (const id of ['dir-new', 'dir-add']) {
    $(id).addEventListener('click', () => newThing().run());
    $(`${id}-more`).addEventListener('click', () => R.picker.menu($(id), Object.values(NEW), { key: 'dir.new' }));
  }

  // a right-click on Users, Groups or Computers at the left makes one of those
  $('dir-rail').addEventListener('contextmenu', (event) => {
    const link = event.target.closest('[data-adpage]');
    const thing = NEW[link?.dataset.adpage];
    if (thing && canMake()) {
      event.preventDefault();
      const { left, bottom } = link.getBoundingClientRect();
      const place = { x: event.clientX || left + 40, y: event.clientY || bottom, row: link };
      R.actions.open(place, { items: [{ label: `${thing.label}…` }], pick: thing.run });
    }
  });

  async function readFor(page) {
    if (!directory.info) {
      directory.info = await directory.readInfo();
      draw();
    }
    if (page === 'org' && directory.info.state && totals.users === undefined) {
      const { users } = await R.keep('/api/ad/users', 60000); // the chart asks for the same thing
      totals.users = users.filter((user) => !user.system).length;
    }
  }

  document.addEventListener('rabbidlab:show', async ({ detail: [page] }) => {
    if (!isTool(page)) {
      return;
    }
    isOrgFailed = false;
    draw();
    try {
      await readFor(page);
    } catch {
      isOrgFailed = true;
    }
    draw();
  });

  R.directoryTop = { draw };
})();
