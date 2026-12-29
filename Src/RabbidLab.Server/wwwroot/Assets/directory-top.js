// the top of the Active Directory pages: the numbers and the New button. The Org chart and the Attribute browser have it too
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

  // what the open list has, or a user where it's something else
  function newButton() {
    const isListed = R.where()[0] === 'ad' && open.page in NEW;
    return NEW[isListed ? open.page : 'users'];
  }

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
    $('dir-cmd').hidden = isNotSetUp();
    $('dir-new-split').hidden = isReadOnly;
    for (const button of $('dir-new-split').querySelectorAll('button')) {
      button.disabled = !directory.info?.state;
    }
    R.newLabel($('dir-new'), newButton().icon, newButton().label);
    $('dir-stats').innerHTML = (page === 'ad' ? pageNumbers() : toolNumbers(page)).map(numberHtml).join('');
  }

  $('dir-new').addEventListener('click', () => {
    if (canMake()) {
      newButton().run();
    }
  });
  $('dir-new-more').addEventListener('click', () => {
    if (canMake()) {
      R.picker.menu($('dir-new-split'), Object.values(NEW), { key: 'dir.new' });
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
