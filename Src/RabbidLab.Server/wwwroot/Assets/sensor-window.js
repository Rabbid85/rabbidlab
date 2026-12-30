// The window of one device. Its lists are in sensor-window-lists.js, its checks in sensor-window-parts.js
(() => {
  const R = window.RabbidLab;
  const { $, esc, say, toast, has, listed } = R;
  const S = R.sensors;

  const dialog = $('sview-dialog');
  const menu = $('sv-menu');
  const menuButton = $('sv-acts');
  const pane = $('sv-pane');
  const nav = $('sv-nav');

  // the sensor they opened it with, its device, and the last answer about each check by id
  let openedId = '';
  let device = null;
  let details = {};
  let tab = '';
  let drawnNav = '';
  let drawnPane = '';

  const addressOf = (id, action) => `/api/sensors/${encodeURIComponent(id)}${action ? `/${action}` : ''}`;
  const isShowing = (id) => dialog.open && openedId === id;
  const tabOf = ({ id }) => `check:${id}`;

  // --- what is down the left ---
  function checkNames() {
    const { sensors } = device;
    if (sensors.length === 1) {
      return ['Status'];
    }
    const names = sensors.map(S.checkName);
    return names.map((name, i) => {
      const isAlone = names.filter((other) => other === name).length === 1;
      return isAlone ? name : `${name}, ${sensors[i].name}`;
    });
  }

  const CHECK_TROUBLE = { down: { text: 'Down', tone: 'bad' }, warn: { text: 'Warning', tone: 'warn' } };

  function checkTabs() {
    const names = checkNames();
    return device.sensors.map((sensor, i) => ({
      key: tabOf(sensor),
      name: names[i],
      trouble: CHECK_TROUBLE[sensor.status],
      side: has('sensors.edit') ? '<button type="button" class="sv-edit" data-sv-edit>Edit this check</button>' : '',
      html: () => S.checkPane(details[sensor.id]),
    }));
  }

  // a part on the page can be what a check said, that has no list
  function tabFor(sensor, part, lists) {
    const isList = (key) => lists.some((list) => list.key === key);
    if (isList(part)) {
      return part;
    }
    if (part === 'response') {
      return tabOf(device.sensors.find(S.isTimed) || sensor);
    }
    if (part === 'reports') {
      return tabOf(device.sensors.find((other) => !other.reading && !S.isTimed(other)) || sensor);
    }
    return sensor.reading && lists.length ? lists[0].key : tabOf(sensor);
  }

  // --- drawing ---
  const navButton = ({ key, name, trouble }) => `
    <button type="button" data-sv-tab="${esc(key)}" aria-current="${key === tab}">
      <span>${esc(name)}</span>
      ${trouble ? `<small class="${trouble.tone}">${esc(trouble.text)}</small>` : ''}
    </button>`;

  function drawNav(lists, checks) {
    const line = lists.length ? '<hr>' : '';
    const html = lists.map(navButton).join('') + line + checks.map(navButton).join('');
    if (html === drawnNav) {
      return;
    }
    const hadFocus = nav.contains(document.activeElement);
    nav.innerHTML = html;
    drawnNav = html;
    if (hadFocus) {
      nav.querySelector('[aria-current="true"]').focus();
    }
  }

  function drawPane({ key, name, side, html }) {
    const content = `
      <header class="sv-h">
        <h3>${esc(name)}</h3>
        <span>${side}</span>
      </header>
      ${html()}`;
    // it follows the checks, so leave the keyboard alone when nothing changed
    if (content === drawnPane) {
      return;
    }
    const scrolled = pane.dataset.tab === key ? pane.scrollTop : 0;
    pane.dataset.tab = key;
    pane.innerHTML = content;
    drawnPane = content;
    pane.scrollTop = scrolled;
    S.paint(pane);
  }

  function drawHead() {
    const { head, sensors, reading, source, status } = device;
    const problems = S.problems(device);
    const tone = problems.find(({ tone: look }) => look === 'bad')?.tone || problems[0]?.tone || status;
    const worst = sensors.find((sensor) => sensor.status === status);
    const about = [
      (reading.os || '').replace(/ build-\d+$/, ''),
      reading.model,
      S.address(head),
      head.checked && `checked ${S.shortSince(head.checked)} ago`,
    ];
    $('sv-logo').innerHTML = S.picture(sensors.find(({ id }) => S.linkIcons[id]) || source || head);
    $('sv-title').textContent = device.name;
    $('sv-about').textContent = about.filter(Boolean).join(', ');
    $('sv-state').className = tone;
    $('sv-state').textContent = problems.map(({ text }) => text).join(' ') || S.stateText(worst);
  }

  function drawWindow(part) {
    device = S.deviceOf(S.find(openedId), ({ id }) => details[id]?.reading);
    const lists = S.windowLists(device);
    const checks = checkTabs();
    const all = [...lists, ...checks];
    if (!all.some(({ key }) => key === tab)) {
      tab = tabFor(S.find(openedId), part, lists);
    }
    drawHead();
    drawNav(lists, checks);
    drawPane(all.find(({ key }) => key === tab));
  }

  // --- opening it, and keeping up ---
  async function readDetails(sensor) {
    const answers = await Promise.all(S.deviceOf(sensor).sensors.map(({ id }) => R.get(addressOf(id))));
    return Object.fromEntries(answers.map((answer) => [answer.sensor.id, answer]));
  }

  // one check was added or left while they were read
  const hasAll = (sensor) => S.deviceOf(sensor).sensors.every(({ id }) => details[id]);

  S.open = async (id, part) => {
    const sensor = S.find(id);
    if (!sensor) {
      say('sn-problem', 'Sensor not found. It may have been deleted.');
      return;
    }

    say('sv-problem', '');
    openedId = id;
    try {
      const answers = await readDetails(sensor);
      // they clicked another one meanwhile
      if (openedId !== id) {
        return;
      }
      details = answers;
    } catch (err) {
      say('sn-problem', err.message);
      return;
    }
    if (!S.find(id) || !hasAll(S.find(id))) {
      return;
    }

    closeMenu();
    // still turning for the one before
    R.doing(menuButton);
    tab = '';
    drawWindow(part);
    if (!dialog.open) {
      dialog.showModal();
    }
    // a closed window can't scroll, it would come back where they left the last one
    pane.scrollTop = 0;
    nav.querySelector('[aria-current="true"]').scrollIntoView({ block: 'nearest' });
  };

  S.refreshWindow = async () => {
    if (!dialog.open) {
      return;
    }
    const id = openedId;
    if (!S.find(id)) {
      dialog.close();
      return;
    }

    try {
      const answers = await readDetails(S.find(id));
      if (isShowing(id) && S.find(id)) {
        details = answers;
        if (hasAll(S.find(id))) {
          drawWindow();
        }
      }
    } catch (err) {
      say('sv-problem', err.message);
    }
  };

  // --- its actions ---
  const openCheck = () => device.sensors.find((sensor) => tabOf(sensor) === tab);

  // on the page of a check only that one, on a list all of them
  function scope() {
    const check = device.sensors.length > 1 && openCheck();
    return check
      ? { sensors: [check], title: checkNames()[device.sensors.indexOf(check)], isPart: true }
      : { sensors: device.sensors, title: device.name, isPart: false };
  }

  S.isMenuOpen = () => !menu.hidden;

  function showMenu(html) {
    menu.innerHTML = html;
    menu.hidden = false;
    menuButton.setAttribute('aria-expanded', 'true');
    menu.querySelector('button').focus();
  }

  function closeMenu() {
    menu.hidden = true;
    menuButton.setAttribute('aria-expanded', 'false');
  }

  // checks can take a while, by then they may have closed it or opened another
  async function change(sensors, action, body) {
    const id = openedId;
    say('sv-problem', '');
    try {
      await Promise.all(sensors.map((sensor) => R.send(addressOf(sensor.id, action), body)));
      await S.read();
      S.draw();
      if (isShowing(id)) {
        await S.refreshWindow();
      }
    } catch (err) {
      say(isShowing(id) ? 'sv-problem' : 'sn-problem', err.message);
    }
  }

  async function checkNow(sensors) {
    const id = openedId;
    R.doing(menuButton, 'Checking');
    await change(sensors, 'check', {});
    if (openedId === id) {
      R.doing(menuButton);
    }
  }

  // two checks with the same alert type would send the same test twice
  const oneOfEachAlert = (sensors) => sensors.filter(({ type }, i) => sensors.findIndex((other) => other.type === type) === i);

  async function sendTestAlert(sensors) {
    const id = openedId;
    say('sv-problem', '');
    R.doing(menuButton, 'Sending');
    try {
      const answers = await Promise.all(oneOfEachAlert(sensors).map((sensor) => R.send(addressOf(sensor.id, 'test'), {})));
      const went = [...new Set(answers.flatMap((answer) => answer.went))];
      const failed = [...new Set(answers.flatMap((answer) => answer.failed))];
      const problems = failed.join(' ');
      const tone = failed.length ? 'warn' : '';
      if (went.length) {
        toast('Test alert sent.', `Sent to ${listed(went)}. ${problems}`.trim(), { tone });
      } else {
        toast('Could not send the test alert.', problems, { tone });
      }
      if (isShowing(id)) {
        await S.refreshWindow();
      }
    } catch (err) {
      toast('Could not send the test alert.', err.message, { tone: 'warn' });
    }
    if (openedId === id) {
      R.doing(menuButton);
    }
  }

  function runAction(action) {
    const { sensors, title } = scope();
    if (action === 'pause') {
      showMenu(S.pauseMenu(sensors, title));
      return;
    }

    closeMenu();
    if (action === 'resume') {
      change(sensors.filter(({ paused }) => paused), 'pause', { paused: false });
    } else if (action === 'check') {
      checkNow(sensors);
    } else if (action === 'test') {
      sendTestAlert(sensors);
    } else {
      dialog.close();
      S.editDevice(device.id);
    }
  }

  function pauseFor(minutes) {
    const dependents = $('sv-menu-deps')?.checked ?? false;
    closeMenu();
    change(scope().sensors, 'pause', { paused: true, minutes: minutes || null, dependents });
  }

  menu.addEventListener('click', (e) => {
    const time = e.target.closest('[data-mins]');
    const action = e.target.closest('[data-sv-do]');
    if (time) {
      pauseFor(Number(time.dataset.mins));
    } else if (action) {
      runAction(action.dataset.svDo);
    }
  });

  menuButton.addEventListener('click', () => {
    if (menu.hidden) {
      const { sensors, title, isPart } = scope();
      showMenu(S.actionsMenu(sensors, isPart ? title : ''));
    } else {
      closeMenu();
    }
  });

  // --- the rest of the window ---
  $('sv-close').addEventListener('click', () => dialog.close());

  nav.addEventListener('click', (e) => {
    const button = e.target.closest('[data-sv-tab]');
    if (button) {
      tab = button.dataset.svTab;
      drawWindow();
    }
  });

  pane.addEventListener('click', (e) => {
    if (e.target.closest('[data-sv-edit]')) {
      const check = openCheck();
      dialog.close();
      S.edit(check);
    }
  });

  // Pause redraws the menu under the click, so look at where the click was
  dialog.addEventListener('click', (e) => {
    if (!e.composedPath().includes(menu.parentElement)) {
      closeMenu();
    }
  });

  dialog.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && S.isMenuOpen()) {
      // only the menu, the window stays
      e.preventDefault();
      closeMenu();
      menuButton.focus();
    }
  });

  dialog.addEventListener('close', closeMenu);
})();
