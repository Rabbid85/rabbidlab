// The window of one sensor. What it shows is in sensor-window-parts.js
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, toast, listed } = R;
  const S = R.sensors;

  const dialog = $('sview-dialog');
  const menu = $('sv-menu');
  const menuButton = $('sv-acts');
  const pane = $('sv-pane');
  const tabs = $('sv-nav');

  // the last answer about the sensor in the window
  let detail = null;
  let tab = '';
  let drawnPane = '';

  const addressOf = (id, action) => `/api/sensors/${encodeURIComponent(id)}${action ? `/${action}` : ''}`;
  const isShowing = (id) => dialog.open && detail.sensor.id === id;

  // --- drawing ---
  const tabButton = ({ key, icon, name, note, tone }) => `
    <button type="button" data-sv-tab="${key}" aria-current="${key === tab}">
      ${svg(icon)}
      <span>${name}</span>
      ${note === undefined ? '' : `<small${tone ? ` class="tone ${tone}"` : ''}>${note}</small>`}
    </button>`;

  function drawTabs(all) {
    const hadFocus = tabs.contains(document.activeElement);
    tabs.innerHTML = all.map(tabButton).join('');
    if (hadFocus) {
      tabs.querySelector('[aria-current="true"]').focus();
    }
  }

  function drawPane({ key, name, html }) {
    const content = `<h3 class="sv-h">${name}</h3>${html(detail)}`;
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

  function drawWindow() {
    const { sensor } = detail;
    const all = S.windowTabs(sensor);
    if (!all.some(({ key }) => key === tab)) {
      tab = all[0].key;
    }

    const about = [
      S.checkName(sensor),
      S.address(sensor),
      sensor.checked && `Checked ${S.shortSince(sensor.checked)} ago`,
    ];
    $('sv-title').textContent = sensor.name;
    $('sv-what').innerHTML = `
      <b class="s-${sensor.status}">${S.statusName(sensor)}</b>
      <span>${esc(about.filter(Boolean).join(' · '))}</span>`;
    drawTabs(all);
    drawPane(all.find(({ key }) => key === tab));
  }

  // --- opening it, and keeping up ---
  S.open = async (id) => {
    say('sv-problem', '');
    try {
      const answer = await R.get(addressOf(id));
      if (detail?.sensor.id !== id) {
        tab = '';
        // still turning for the one before
        R.doing(menuButton);
      }
      detail = answer;
    } catch (err) {
      say('sn-problem', err.message);
      return;
    }

    closeMenu();
    drawWindow();
    if (!dialog.open) {
      dialog.showModal();
    }
  };

  S.refreshWindow = async () => {
    if (!dialog.open) {
      return;
    }
    const { id } = detail.sensor;
    try {
      const answer = await R.get(addressOf(id));
      if (isShowing(id)) {
        detail = answer;
        drawWindow();
      }
    } catch (err) {
      say('sv-problem', err.message);
    }
  };

  // --- what its card shows ---
  async function saveCard(keys, isForAll = false) {
    const { id, kind } = detail.sensor;
    const changed = S.all.filter((sensor) => sensor.id === id || (isForAll && sensor.kind === kind));
    for (const sensor of [detail.sensor, ...changed]) {
      sensor.card = [...keys];
    }
    drawWindow();
    S.draw();

    try {
      S.take(await R.send(addressOf(id, 'card'), { keys, same: isForAll }));
      say('sv-problem', '');
      if (isForAll) {
        toast('Cards changed.', `Every ${S.KINDS[kind].name} sensor shows the same, where it reports them.`);
      }
    } catch (err) {
      say('sv-problem', err.message);
      await S.reload();
      await S.refreshWindow();
    }
    S.draw();
  }

  function moveOnCard(keys, { svMove, by }) {
    const from = keys.indexOf(svMove);
    const to = from + Number(by);
    const moved = [...keys];
    moved[from] = keys[to];
    moved[to] = svMove;
    saveCard(moved);
  }

  function cardClicked(button) {
    const keys = S.partsOnCard(detail.sensor).map(({ key }) => key);
    const { svMove, svOff, svOn } = button.dataset;
    if (svMove) {
      moveOnCard(keys, button.dataset);
    } else if (svOff) {
      saveCard(keys.filter((key) => key !== svOff));
    } else if (svOn) {
      saveCard([...keys, svOn]);
    } else {
      saveCard(keys, true);
    }
  }

  // --- its actions ---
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
  async function change(action, body) {
    const { id } = detail.sensor;
    say('sv-problem', '');
    try {
      S.take(await R.send(addressOf(id, action), body));
      S.draw();
      if (isShowing(id)) {
        await S.refreshWindow();
      }
    } catch (err) {
      say(isShowing(id) ? 'sv-problem' : 'sn-problem', err.message);
    }
  }

  async function checkNow() {
    const { id } = detail.sensor;
    R.doing(menuButton, 'Checking');
    await change('check', {});
    if (detail.sensor.id === id) {
      R.doing(menuButton);
    }
  }

  async function sendTestAlert() {
    const { id } = detail.sensor;
    say('sv-problem', '');
    R.doing(menuButton, 'Sending');
    try {
      const { went, failed } = await R.send(addressOf(id, 'test'), {});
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
    if (detail.sensor.id === id) {
      R.doing(menuButton);
    }
  }

  function runAction(action) {
    if (action === 'pause') {
      showMenu(S.pauseMenu(detail.sensor));
      return;
    }

    closeMenu();
    if (action === 'resume') {
      change('pause', { paused: false });
    } else if (action === 'check') {
      checkNow();
    } else if (action === 'test') {
      sendTestAlert();
    } else {
      dialog.close();
      S.edit(detail.sensor);
    }
  }

  function pauseFor(minutes) {
    const dependents = $('sv-menu-deps')?.checked ?? false;
    closeMenu();
    change('pause', { paused: true, minutes: minutes || null, dependents });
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
      showMenu(S.actionsMenu(detail.sensor));
    } else {
      closeMenu();
    }
  });

  // --- the rest of the window ---
  $('sv-close').addEventListener('click', () => dialog.close());

  tabs.addEventListener('click', (e) => {
    const button = e.target.closest('[data-sv-tab]');
    if (button) {
      tab = button.dataset.svTab;
      drawWindow();
    }
  });

  pane.addEventListener('click', (e) => {
    const button = e.target.closest('[data-sv-move], [data-sv-off], [data-sv-on], [data-sv-same]');
    if (button) {
      cardClicked(button);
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

  dialog.addEventListener('close', () => {
    closeMenu();
    tab = '';
  });
})();
