// The opening screen, right after signing in or an update: it says what the page is reading and goes away when that's done.
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, risingFlask, saved, store, stored } = R;
  const SEEN = 'rabbidlab.version.seen';
  const STEP_TIME = 480;
  const FADE_TIME = 500;
  const STANDARD = { kind: 'iconline', when: 'both', note: 'note' };
  const STEPS = [
    { path: '/api/signin', doing: 'Signing in', result: (answer) => answer.user?.name || R.personName(answer.user?.username) },
    { path: '/api/links', doing: 'Loading links', can: 'links.view', result: (answer) => `${answer.links.length} links` },
    { path: '/api/sensors', doing: 'Checking sensors', can: 'sensors.view', result: sensorsResult },
    { path: '/api/clients', doing: 'Loading devices', can: 'seats.view', result: devicesResult },
    { path: '/api/update', doing: 'Checking for updates', can: 'updates.install', result: updateResult },
  ];

  let screen = null;
  let steps = STEPS;
  let landed = 0; // steps shown as done
  let isPageReady = false;
  let isFromSignIn = false;
  let newVersion = '';
  let timer = null;
  let background = null; // { element, stop }, up on its own until the screen comes
  const results = new Map();

  function sensorsResult({ sensors }) {
    const up = sensors.filter((sensor) => sensor.status === 'up').length;
    const down = sensors.filter((sensor) => sensor.status === 'down').length;
    return down ? `${up} up, ${down} down` : `${up} up`;
  }

  function devicesResult(computers) {
    return `${computers.filter((computer) => computer.approved && computer.online).length} online`;
  }

  function updateResult(update) {
    return update.status === 'available' ? `Version ${update.available} available` : 'Up to date';
  }

  function settings() {
    const { kind, when, note } = { ...STANDARD, ...window.RabbidLabBrand.now.look?.opening, ...saved('rabbidlab.opening') };
    return {
      // older versions had other windows
      kind: ['iconline', 'small', 'full'].includes(kind) ? kind : 'iconline',
      when: when === 'updates' ? 'updates' : 'both',
      note: note === 'version' ? 'version' : 'note',
    };
  }

  function wantsStill() {
    return matchMedia('(prefers-reduced-motion: reduce)').matches;
  }

  function stepsHere() {
    return STEPS.filter((step) => !step.can || has(step.can));
  }

  // a read of the page came back while it was starting
  function hear(path, answer) {
    if (!document.body.classList.contains('booting')) {
      return;
    }

    const [address] = path.split('?');
    const step = STEPS.find((each) => each.path === address);
    if (step && !results.has(address)) {
      results.set(address, step.result(answer));
    }
  }

  // the icon and a line: one number moves both the line and the words
  let line = null;

  function showWords(text, look = '') {
    if (text === line.text) {
      return;
    }

    line.text = text;
    for (const old of line.words.querySelectorAll('span:not(.gone)')) {
      if (wantsStill()) {
        old.remove();
      } else {
        old.classList.add('gone');
        old.addEventListener('animationend', () => old.remove(), { once: true });
      }
    }

    const words = document.createElement('span');
    words.textContent = text;
    words.className = look;
    line.words.append(words);
  }

  function doingWords(step) {
    return step.path === '/api/signin' && !isFromSignIn ? 'Checking your session' : step.doing;
  }

  function drawLine() {
    line.root.style.setProperty('--p', line.progress);
    const index = Math.min(steps.length - 1, Math.floor(line.progress * steps.length));
    if (index !== line.index) {
      line.index = index;
      showWords(`${doingWords(steps[index])}…`);
    }
  }

  function moveLine() {
    if (!line || line.frame) {
      return;
    }

    let last = performance.now();
    const move = (now) => {
      if (!line) {
        return;
      }

      const target = landed / steps.length;
      // a background tab comes back after a long gap
      const passed = Math.min(Math.max(0, now - last), 60);
      last = now;
      line.progress = Math.min(target, line.progress + passed / (steps.length * STEP_TIME));
      drawLine();
      line.frame = line.progress < target ? requestAnimationFrame(move) : 0;
    };
    line.frame = requestAnimationFrame(move);
  }

  // the flask: the liquid rises, and what was found stands beside the step
  function withResult(html, step) {
    const result = step && results.get(step.path);
    return html + (result ? `<span> · ${esc(result)}</span>` : '');
  }

  function drawFlask() {
    if (!screen) {
      return;
    }

    const next = steps[landed];
    const last = steps[landed - 1];
    const level = 14 - 24 * (landed / steps.length);
    screen.querySelector('.boot-level').style.transform = `translateY(${level}px)`;
    // the last one stays when all are in, so it's never blank
    const words = next ? `${doingWords(next)}…` : doingWords(last);
    screen.querySelector('.boot-step').innerHTML = withResult(`<b>${esc(words)}</b>`, last);
  }

  function dropSquare() {
    if (wantsStill()) {
      return;
    }

    const flask = screen.querySelector('.flask').getBoundingClientRect();
    const colors = window.RabbidLabColours.tiles;
    const left = flask.left + flask.width * (0.15 + Math.random() * 0.7);
    const square = document.createElement('i');
    square.className = 'boot-drop';
    square.style.left = `${left}px`;
    square.style.background = colors[Math.floor(Math.random() * colors.length)];
    square.style.setProperty('--dx', `${flask.left + flask.width / 2 - left - 6}px`);
    square.style.setProperty('--dy', `${flask.top + flask.height * 0.3 + 30}px`);
    screen.append(square);
    setTimeout(() => square.remove(), 800);
  }

  function fadeOut(element, stop) {
    element.classList.add('out');
    setTimeout(() => {
      element.remove();
      stop?.();
    }, FADE_TIME);
  }

  function welcome() {
    const { name, username } = R.me();
    const [first] = (name || R.personName(username)).split(' ');
    if (line) {
      line.progress = 1;
      drawLine();
      showWords(`Welcome, ${first}.`, 'hi');
      line = null;
    } else {
      const last = steps.findLast((step) => results.get(step.path));
      screen.querySelector('.boot-step').innerHTML = withResult(`<b>Welcome, ${esc(first)}.</b>`, last);
    }

    const leaving = screen;
    const stop = background?.stop;
    screen = null;
    background = null;
    setTimeout(() => fadeOut(leaving, stop), 900);
  }

  // one step at a time once its read is back, then the welcome when the page is ready
  function land() {
    const next = steps[landed];
    if (next && results.has(next.path)) {
      landed += 1;
      if (line) {
        moveLine();
      } else {
        dropSquare();
        setTimeout(drawFlask, 550);
      }
    }

    const isDone = landed >= steps.length && isPageReady;
    timer = isDone ? setTimeout(welcome, 650) : setTimeout(land, STEP_TIME);
  }

  function noteHtml() {
    if (!newVersion) {
      return '';
    }

    const notes = RELEASE_NOTES.find(([version]) => version === newVersion)?.[1];
    if (settings().note === 'note' && notes) {
      return `<p class="boot-note"><b>New in ${esc(newVersion)}:</b> ${esc(notes[0])}</p>`;
    }
    return `<p class="boot-note"><b>Version ${esc(newVersion)}</b> is installed.</p>`;
  }

  function lineHtml() {
    return `
      <div class="boot-solo">
        ${R.lab.icon()}
        <div class="boot-line"><i></i></div>
        <p class="boot-words"></p>
        ${noteHtml()}
      </div>`;
  }

  function flaskHtml() {
    return `
      <div class="boot-flask">${risingFlask}</div>
      <h1 class="boot-name">${esc(R.lab.name())}</h1>
      <p class="boot-step"></p>
      ${noteHtml()}`;
  }

  function screenHtml(kind) {
    if (kind === 'iconline') {
      return lineHtml();
    }
    return kind === 'small' ? `<div class="boot-box">${flaskHtml()}</div>` : flaskHtml();
  }

  // the sign-in page's background, so signing in runs on into this
  function addBackground(kind) {
    const element = document.createElement('div');
    element.className = `boot win ${kind}`;
    element.setAttribute('aria-hidden', 'true');
    document.body.append(element);
    background = { element, stop: R.lab.background(element, '.boot-solo, .boot-solo .boot-note') };
  }

  function removeBackground() {
    if (background) {
      fadeOut(background.element, background.stop);
      background = null;
    }
  }

  function makeScreen(kind) {
    if (kind === 'full') {
      removeBackground();
      const element = document.createElement('div');
      element.className = 'boot';
      document.body.append(element);
      return element;
    }

    if (!background) {
      addBackground(kind);
    }
    background.element.className = `boot win ${kind}`;
    background.element.removeAttribute('aria-hidden');
    return background.element;
  }

  function build() {
    const { kind } = settings();
    screen = makeScreen(kind);
    screen.setAttribute('role', 'status');
    screen.insertAdjacentHTML('beforeend', screenHtml(kind));

    // the icon is already standing there, don't fade it in again
    const loading = $('boot-wait');
    screen.classList.toggle('still', !!loading);
    loading?.remove();
    background?.stop.draw();

    if (kind === 'iconline') {
      line = {
        root: screen.querySelector('.boot-solo'),
        words: screen.querySelector('.boot-words'),
        text: '',
        progress: 0,
        index: -1,
        frame: 0,
      };
      drawLine();
      moveLine();
    } else {
      line = null;
      drawFlask();
    }
  }

  function takeMark(key) {
    const isThere = sessionStorage.getItem(key) === '1';
    sessionStorage.removeItem(key);
    return isThere;
  }

  // only after signing in or an update, on a refresh it looks like loading twice
  function signedIn(version) {
    steps = stepsHere();
    const seen = stored(SEEN);
    store(SEEN, version);
    isFromSignIn = takeMark('rabbidlab.signedin');
    const isUpdated = takeMark('rabbidlab.updated');
    if (isUpdated || (seen && seen !== version)) {
      newVersion = version;
    }

    const isWanted = !!newVersion || (isFromSignIn && settings().when === 'both');
    if (isWanted && document.body.classList.contains('booting')) {
      timer = setTimeout(land, 250);
      build();
    } else {
      removeBackground();
    }
  }

  function fillResults() {
    for (const { path } of steps) {
      if (!results.has(path)) {
        results.set(path, '');
      }
    }
  }

  function finish() {
    isPageReady = true;
    fillResults();
    if (!screen) {
      removeBackground();
    }
  }

  // Settings, Appearance: how it looks, over the page
  function preview() {
    if (screen) {
      return;
    }

    clearTimeout(timer);
    isPageReady = true;
    landed = 0;
    newVersion = RELEASE_NOTES[0][0];
    fillResults();
    timer = setTimeout(land, 400);
    build();
  }

  // before sign-in answers, so the page before this one leads straight into it
  function openEarly() {
    const { kind, when } = settings();
    const isUpdated = sessionStorage.getItem('rabbidlab.updated') === '1';
    const isSignedIn = sessionStorage.getItem('rabbidlab.signedin') === '1';
    if (kind !== 'full' && (isUpdated || (isSignedIn && when === 'both'))) {
      addBackground(kind);
    }
  }

  openEarly();

  R.opening = {
    settings,
    stepsHere,
    hear,
    signedIn,
    finish,
    preview,
    isShown: () => !!screen,
  };
})();
