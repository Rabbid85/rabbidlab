// Devices: Screenshot in a computer's Tools tab (tools.js). Take a screenshot of the screen chosen and see it here, with
// Save and Take another; the ones taken while the tool is open line up underneath, and nothing is kept once you leave.
// The client takes it in the session of whoever is signed in (the client's Screenshot.cs), and they see a short note that
// their IT team took one. Each screenshot asks who you are first and is in the activity log (ScreenApi.cs).
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, send, toast, panel, none, clock } = R;
  const ID = 'screen';
  // One computer's: the screen chosen (from 0, left to right), how many it has once known, the ones taken (newest first),
  // the one shown, and whether one is being taken.
  const fresh = () => ({ screen: 0, screens: 1, shots: [], shown: 0, busy: false, error: '' });
  let st = fresh();
  const pc = () => T.computer()?.computer || 'the computer';
  const who = () => (T.computer()?.user || '').split(',')[0].trim();
  const shown = () => T.shows(ID);

  const bar = () => `<div class="seg" role="group" aria-label="Screen">${Array.from({ length: Math.max(1, st.screens) }, (_, i) => `<button type="button" data-scr-screen="${i}" aria-pressed="${st.screen === i}">Screen ${i + 1}</button>`).join('')}</div>`
    + `<button type="button" class="small primary" id="scr-take"${st.busy || !who() ? ' disabled' : ''}>${svg('eye')}${st.shots.length ? 'Take another' : 'Take a screenshot'}</button>`
    + `<span class="tools-live">${who() ? `Of ${esc(pc())} · ${esc(who())} signed in` : 'Nobody is signed in'}</span>`;
  function draw() {
    if (!shown() || !$('scr-view')) return;
    $('scr-bar').innerHTML = bar();
    const s = st.shots[st.shown];
    $('scr-view').innerHTML = st.busy ? `<div class="scr-stage"><span class="scr-prog"><i></i></span><p>Asking ${esc(pc())} for screen ${st.screen + 1}…</p></div>`
      : st.error && !s ? none(st.error)
        : !s ? `<div class="scr-stage"><span class="pic">${svg('eye')}</span><p>${who() ? `Take a picture of what is on ${esc(pc())}'s screen right now. ${esc(who().split('\\').pop())} sees a short note that IT took one.` : `Nobody is signed in to ${esc(pc())}, so there is no screen to take.`}</p></div>`
          : `<figure class="scr-pic"><img src="data:image/jpeg;base64,${s.picture}" alt="Screen ${s.screen + 1} of ${esc(pc())}"></figure>`
            + `<div class="scr-cap"><span>Taken at ${esc(clock(s.at))} by you · Screen ${s.screen + 1} of ${s.screens} · ${s.width} × ${s.height}</span>`
            + `<span class="scr-told">${svg('message')}${esc(s.whose.split('\\').pop())} saw a note that IT took it.</span><button type="button" class="small" data-scr-save="${st.shown}">${svg('download')}Save</button></div>`
            + (st.shots.length > 1 ? `<div class="scr-strip">${st.shots.map((x, i) => `<button type="button" class="scr-thumb${i === st.shown ? ' on' : ''}" data-scr-show="${i}"><img src="data:image/jpeg;base64,${x.picture}" alt=""><span>${esc(clock(x.at))}</span></button>`).join('')}</div>` : '');
  }
  const mount = (pane) => {
    pane.innerHTML = '<div class="fbar tools-bar scr-bar" id="scr-bar"></div><div id="scr-view"></div><p class="tools-foot">Nothing is kept on the computer or on the server. Every screenshot is recorded in the activity log.</p>';
    draw();
  };
  const take = async () => {
    if (st.busy) return;
    const id = T.id();
    st.busy = true;
    st.error = '';
    draw();
    try {
      const got = await send(T.url('screen'), { screen: st.screen, user: who() });
      if (T.id() !== id) return;
      st.screens = Math.max(1, got.screens || 1);
      st.shots.unshift({ ...got, at: got.at || new Date().toISOString() });
      st.shots = st.shots.slice(0, 12);
      st.shown = 0;
    } catch (e) {
      if (T.id() !== id) return;
      if (!e.cancelled) st.error = e.message;
      T.failed(`Could not take a screenshot of ${pc()}.`, e);
    }
    st.busy = false;
    if (shown()) draw();
  };
  const save = (i) => {
    const s = st.shots[i];
    if (!s) return;
    const a = document.createElement('a');
    a.href = `data:image/jpeg;base64,${s.picture}`;
    a.download = `${pc()} ${String(s.at).slice(0, 19).replace(/[:T]/g, '-')}.jpg`;
    document.body.append(a);
    a.click();
    a.remove();
    toast('The screenshot was saved', 'to your Downloads folder.');
  };

  panel.el.addEventListener('click', (e) => {
    if (!shown()) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    if (e.target.closest('#scr-take')) { take(); return; }
    const screen = on('data-scr-screen');
    if (screen) { st.screen = Number(screen.dataset.scrScreen); draw(); return; }
    const pick = on('data-scr-show');
    if (pick) { st.shown = Number(pick.dataset.scrShow); draw(); return; }
    const keep = on('data-scr-save');
    if (keep) save(Number(keep.dataset.scrSave));
  });

  T.add({ id: ID, name: 'Screenshot', icon: 'eye', perm: 'seats.screen', mount, reset: () => { st = fresh(); } });
})();
