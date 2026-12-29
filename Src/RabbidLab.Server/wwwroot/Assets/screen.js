// Tools, Screenshot: what's on someone's screen right now. they get a note about it
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, toast, none, clock } = R;

  const ID = 'screen';
  const MOST = 12; // they're only in this page's memory

  let state = null;

  function reset() {
    state = { screen: 0, screens: 1, shots: [], open: null, isTaking: false, problem: '' };
  }

  const signedIn = () => T.computer().users()[0] || '';
  const shortName = (user) => user.split('\\').pop();
  const imageOf = (shot) => `data:image/jpeg;base64,${shot.picture}`;

  // --- drawing ---
  function barHtml() {
    const user = signedIn();
    const screens = Array.from({ length: state.screens }, (_, number) => `
      <button type="button" data-screen="${number}" aria-pressed="${number === state.screen}">Screen ${number + 1}</button>`);

    return `
      <div class="seg" role="group" aria-label="Screen">${screens.join('')}</div>
      <button type="button" class="small primary" id="scr-take"${state.isTaking || !user ? ' disabled' : ''}>
        ${svg('eye')}${state.shots.length ? 'Take another' : 'Take a screenshot'}
      </button>
      <span class="tools-live">${user ? `Of ${esc(T.computer().name)} · ${esc(user)} signed in` : 'Nobody is signed in'}</span>`;
  }

  function stageHtml() {
    const name = esc(T.computer().name);
    const user = esc(shortName(signedIn()));

    if (state.isTaking) {
      return `
        <div class="scr-stage">
          <span class="scr-prog"><i></i></span>
          <p>Asking ${name} for screen ${state.screen + 1}…</p>
        </div>`;
    }
    if (state.problem && !state.open) {
      return none(state.problem);
    }
    if (state.open) {
      return shotHtml(state.open);
    }

    const lead = user
      ? `Take a picture of what is on ${name}'s screen right now. ${user} sees a short note that IT took one.`
      : `Nobody is signed in to ${name}, so there is no screen to take.`;
    return `
      <div class="scr-stage">
        <span class="pic">${svg('eye')}</span>
        <p>${lead}</p>
      </div>`;
  }

  function shotHtml(shot) {
    const thumbs = state.shots.map((other, number) => `
      <button type="button" class="scr-thumb${other === shot ? ' on' : ''}" data-shot="${number}">
        <img src="${imageOf(other)}" alt="">
        <span>${esc(clock(other.at))}</span>
      </button>`);

    const about = `Screen ${shot.screen + 1} of ${shot.screens} · ${shot.width} × ${shot.height}`;
    return `
      <figure class="scr-pic">
        <img src="${imageOf(shot)}" alt="Screen ${shot.screen + 1} of ${esc(T.computer().name)}">
      </figure>
      <div class="scr-cap">
        <span>Taken at ${esc(clock(shot.at))} by you · ${about}</span>
        <span class="scr-told">${svg('message')}${esc(shortName(shot.whose))} saw a note that IT took it.</span>
        <button type="button" class="small" id="scr-save">${svg('download')}Save</button>
      </div>
      ${thumbs.length > 1 ? `<div class="scr-strip">${thumbs.join('')}</div>` : ''}`;
  }

  function draw() {
    if (T.isShown(ID)) {
      $('scr-bar').innerHTML = barHtml();
      $('scr-view').innerHTML = stageHtml();
    }
  }

  function mount(pane) {
    pane.innerHTML = `
      <div class="fbar tools-bar scr-bar" id="scr-bar"></div>
      <div id="scr-view"></div>
      <p class="tools-foot">Nothing is kept on the computer or on the server. Every screenshot is recorded in the activity log.</p>`;
    pane.addEventListener('click', clicked);
    draw();
  }

  // --- taking and saving ---
  async function take() {
    const computer = T.computer();
    const taking = state;
    taking.isTaking = true;
    taking.problem = '';
    draw();

    try {
      const shot = await computer.send('screen', { screen: taking.screen, user: signedIn() });
      taking.screens = Math.max(1, shot.screens);
      taking.shots = [shot, ...taking.shots].slice(0, MOST);
      taking.open = shot;
    } catch (error) {
      taking.problem = error.cancelled ? '' : error.message;
      T.failed(`Could not take a screenshot of ${computer.name}.`, error);
    }

    taking.isTaking = false;
    draw();
  }

  function save({ picture, at }) {
    const bytes = Uint8Array.from(atob(picture), (letter) => letter.charCodeAt(0));
    const time = at.slice(0, 19).replace(/[:T]/g, '-');
    R.saveFile(`${T.computer().name} ${time}.jpg`, [bytes], 'image/jpeg');
    toast('The screenshot was saved', 'to your Downloads folder.');
  }

  function clicked(event) {
    const screen = event.target.closest('[data-screen]');
    const shot = event.target.closest('[data-shot]');

    if (event.target.closest('#scr-take')) {
      take();
    } else if (event.target.closest('#scr-save')) {
      save(state.open);
    } else if (screen) {
      state.screen = Number(screen.dataset.screen);
      draw();
    } else if (shot) {
      state.open = state.shots[shot.dataset.shot];
      draw();
    }
  }

  T.add({ id: ID, name: 'Screenshot', icon: 'eye', permission: 'seats.screen', mount, reset });
})();
