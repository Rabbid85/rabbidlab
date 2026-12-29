// the domain's health checks, for Domain health, Overview and what needs you
(() => {
  const R = window.RabbidLab;
  const { lists } = R.directory;
  const PATH = '/api/ad/domain';
  const FIVE_MINUTES = 5 * 60000;

  let checks = null; // the last ones read
  let couldNotRead = false;

  const tellPages = () => document.dispatchEvent(new CustomEvent('rabbidlab:domain'));

  // undefined until they're read, null when they can't be
  function failed() {
    if (checks) {
      return checks.filter((check) => check.tone === 'bad');
    }
    return couldNotRead ? null : undefined;
  }

  function note(list) {
    if (list === checks) {
      return;
    }
    checks = list;
    lists.domain = list;
    tellPages();
  }

  async function read() {
    const list = await R.get(PATH);
    note(list);
    return list;
  }

  // Overview needs them before anyone opens Domain health
  async function start() {
    if (!R.has('ad.view') || lists.domain) {
      return;
    }

    try {
      await read();
    } catch {
      // no account yet, or a role that covers only part of the domain
      couldNotRead = true;
      tellPages();
    }
  }

  document.addEventListener('rabbidlab:me', start);
  document.addEventListener('rabbidlab:ad', () => {
    checks = null;
    couldNotRead = false;
    start();
  });

  R.live({
    page: () => R.where()[0] === 'overview' && !!checks,
    every: FIVE_MINUTES,
    read: () => R.get(PATH),
    now: () => checks,
    draw: note,
  });

  R.domainChecks = { all: () => checks, failed, note, read };
})();
