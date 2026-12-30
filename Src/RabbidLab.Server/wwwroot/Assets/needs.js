// the flask by your name: how much waits on you, and the list of it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, send, get, toast, sure, count, listed, shortList, oops } = R;

  // a line about more than this has no button, it opens the page where each of them is seen first
  const MOST_NAMED = 3;
  // the surface of the liquid for none, one, two, and three or more
  const LEVELS = [0, 17, 14.5, 12];

  const flask = $('needs-flask');
  const menu = $('needs-menu');

  let lockedOut = [];
  let lines = [];
  let lastCount = 0;

  const namesText = (names) => `${shortList(names, MOST_NAMED)}.`;
  const waitingText = (number) => (number === 1 ? '1 thing needs you' : `${number} things need you`);

  // --- what waits ---
  async function approve(computers) {
    for (const computer of computers) {
      await send(`/api/clients/${encodeURIComponent(computer.id)}/approve`, {});
    }

    const names = computers.map((computer) => computer.computer);
    if (names.length === 1) {
      toast(`${names[0]} approved.`, 'It is in Devices now.');
    } else {
      toast(`${names.length} computers approved.`, `${listed(names)}.`);
    }
    await R.devices.reload();
  }

  function computersLine() {
    const computers = has('seats.approve') ? R.devices.computers().filter((computer) => !computer.approved) : [];
    return computers.length && {
      icon: 'monitor',
      tone: 'amber',
      text: `${count(computers.length, 'computer is', 'computers are')} waiting for approval`,
      about: namesText(computers.map((computer) => computer.computer)),
      page: '#seats',
      button: computers.length <= MOST_NAMED && 'Approve',
      doing: 'Approving',
      run: () => approve(computers),
    };
  }

  function alertsLine() {
    const alerts = has('alerts.banner') ? R.alarms.now() : [];
    const [first] = alerts;
    const isOne = alerts.length === 1;
    return first && {
      icon: 'alert',
      tone: 'red',
      text: `${count(alerts.length, 'alert is', 'alerts are')} not acknowledged`,
      about: isOne ? first.title : `${first.title}, and ${alerts.length - 1} more.`,
      page: '#alerts',
      button: isOne ? 'Acknowledge' : 'Acknowledge all',
      doing: 'Acknowledging',
      run: () => R.alarms.ack(isOne ? first.id : ''),
    };
  }

  function updateLine() {
    const version = R.updateReady();
    return version && {
      icon: 'updates',
      tone: 'accent',
      text: `${R.app()} ${version} is ready to install`,
      about: `The installation takes about a minute, and ${R.app()} is unavailable during it.`,
      page: '#settings/updates',
      button: 'Install',
      doing: 'Installing',
      run: () => R.installUpdate(),
    };
  }

  async function sendUnlock({ key, name }) {
    try {
      await send('/api/settings/signin/locks/unlock', { key });
      toast('Account unlocked.', name);
    } catch (error) {
      toast('Could not unlock the account.', error.message, { tone: 'warn' });
    }
    readLockedOut();
  }

  function askUnlock(account) {
    const about = `${account.name} can sign in again immediately. The failed attempt count is reset.`;
    sure(`Unlock ${account.name}?`, about, 'Unlock', () => sendUnlock(account), { type: 'UNLOCK', safe: true });
  }

  function lockedOutLine() {
    const [first] = lockedOut;
    const isOne = lockedOut.length === 1;
    return first && {
      icon: 'lock',
      tone: 'amber',
      text: `${count(lockedOut.length, 'account is', 'accounts are')} locked out`,
      about: isOne ? `${first.name}, after ${first.wrong} failed attempts.` : namesText(lockedOut.map((account) => account.name)),
      page: '#settings/signin',
      button: isOne && 'Unlock',
      run: () => askUnlock(first),
    };
  }

  function look() {
    lines = [computersLine(), alertsLine(), updateLine(), lockedOutLine()].filter(Boolean);
    draw();
  }

  // the rest of the list is on the page already
  async function readLockedOut() {
    if (!has('access.unlock')) {
      return;
    }
    try {
      lockedOut = (await get('/api/settings/signin/locks')).locked;
    } catch {
      // Settings, Sign-in says what is wrong
      lockedOut = [];
    }
    look();
  }

  // --- the flask ---
  function liquidShape(surface) {
    const slope = (surface - 9.2) * 0.587;
    const left = (10 - slope).toFixed(2);
    const right = (14 + slope).toFixed(2);
    return `M${left} ${surface}H${right}L19.4 18.4A1.7 1.7 0 0 1 17.9 21H6.1A1.7 1.7 0 0 1 4.6 18.4Z`;
  }

  function bubble() {
    flask.classList.remove('fresh');
    // read, so the animation starts over
    void flask.offsetWidth;
    flask.classList.add('fresh');
  }

  function draw() {
    const number = lines.length;
    const surface = LEVELS[Math.min(number, 3)];

    $('needs').hidden = !R.me();
    $('needs-n').textContent = number || '';
    $('needs-liquid').setAttribute('d', number ? liquidShape(surface) : '');
    flask.classList.toggle('on', number > 0);
    flask.dataset.tip = number ? waitingText(number) : 'Nothing needs you';
    flask.querySelectorAll('.needs-bub').forEach((circle, index) => circle.setAttribute('cy', String(surface + 2 + index)));

    if (number > lastCount) {
      bubble();
    }
    lastCount = number;

    if (!menu.hidden) {
      drawMenu();
    }
  }

  // --- the list ---
  function lineHtml({ icon, tone, text, about, button }, index) {
    return `
      <div class="needs-row" data-needs-go="${index}" tabindex="0">
        <span class="pic small needs-${tone}">${svg(icon)}</span>
        <span class="needs-two">
          <b>${esc(text)}</b>
          <small>${esc(about)}</small>
        </span>
        ${button ? `<button type="button" class="small" data-needs-fix="${index}">${button}</button>` : ''}
      </div>`;
  }

  // Everyone is on everybody's list, it says the least
  function roleName() {
    const roles = R.me()?.roles || [];
    const role = roles.find(({ id }) => id !== 'user') || roles[0];
    return role?.name || '';
  }

  function drawMenu() {
    const title = `As ${roleName()}${lines.length ? `, ${waitingText(lines.length)}` : ''}`;
    menu.innerHTML = `
      <div class="needs-sec">
        <p class="needs-h">${esc(title)}</p>
        ${lines.map(lineHtml).join('') || `<p class="needs-none">${svg('check')}Nothing needs you.</p>`}
      </div>`;
  }

  function showMenu(isOpen) {
    menu.hidden = !isOpen;
    flask.setAttribute('aria-expanded', String(isOpen));
    if (isOpen) {
      drawMenu();
      readLockedOut();
    }
  }

  async function runLine(button, { doing, run }) {
    if (doing) {
      R.doing(button, doing);
    }
    try {
      await run();
    } catch (error) {
      oops(error);
    }
    if (button.isConnected) {
      R.doing(button);
    }
    look();
  }

  flask.addEventListener('click', () => showMenu(menu.hidden));

  menu.addEventListener('click', (event) => {
    const button = event.target.closest('[data-needs-fix]');
    if (button) {
      runLine(button, lines[Number(button.dataset.needsFix)]);
      return;
    }
    const row = event.target.closest('[data-needs-go]');
    if (row) {
      showMenu(false);
      location.hash = lines[Number(row.dataset.needsGo)].page;
    }
  });

  menu.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-needs-go]')) {
      event.target.click();
    }
  });

  document.addEventListener('click', (event) => {
    // a line that was dealt with is gone from the page by now, but not from the path of the click
    if (!menu.hidden && !event.composedPath().includes($('needs'))) {
      showMenu(false);
    }
  });

  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !menu.hidden) {
      showMenu(false);
      flask.focus();
    }
  });

  function start() {
    look();
    readLockedOut();
  }

  R.needs = { look };
  document.addEventListener('rabbidlab:me', start);
  if (R.me()) {
    start();
  }
})();
