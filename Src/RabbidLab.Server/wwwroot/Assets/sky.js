// The banner's sky. Per mode (dark and light), each person picks what every banner shows: the clock's time of day, one fixed time, one colour, or a solid colour; plus holidays and local weather. Stored in this browser. scene.js and weather.js draw it. Options are in Settings > Banner and the dialog opened from the banner's time.
(() => {
  const KEY = 'rabbidlab.sky';
  const TIMES = [['clock', 'Follow the clock'], ['dawn', 'Dawn'], ['day', 'Day'], ['dusk', 'Dusk'], ['night', 'Night'], ['colour', 'Colour'], ['solid', 'Solid']];
  const COLOURS = { '#5900FF': 'Purple', '#2563EB': 'Blue', '#0D9488': 'Teal', '#16A34A': 'Green', '#DC2626': 'Red', '#EA580C': 'Orange', '#DB2777': 'Pink', '#475569': 'Slate' };
  const START = { dark: 'clock', light: 'clock', darkColour: '#5900FF', lightColour: '#2563EB', holidays: true, weather: true, line: 'top', quote: true };
  // Only what this file can show is taken from what was kept.
  const clean = (o) => ({
    dark: TIMES.some(([k]) => k === o?.dark) ? o.dark : START.dark,
    light: TIMES.some(([k]) => k === o?.light) ? o.light : START.light,
    darkColour: Object.hasOwn(COLOURS, o?.darkColour ?? '') ? o.darkColour : START.darkColour,
    lightColour: Object.hasOwn(COLOURS, o?.lightColour ?? '') ? o.lightColour : START.lightColour,
    holidays: o?.holidays !== false,
    weather: o?.weather !== false,
    line: o?.line === 'bottom' ? 'bottom' : 'top',
    quote: o?.quote !== false,
  });
  let st = { ...START };
  try {
    st = clean(JSON.parse(localStorage.getItem(KEY) || 'null'));
  } catch {
    // The usual sky, this visit.
  }
  const changed = () => window.dispatchEvent(new Event('rabbidlab:sky'));
  const keep = () => {
    try {
      localStorage.setItem(KEY, JSON.stringify(st));
    } catch {
      // This visit only.
    }
    changed();
  };
  // Light mode is the Light theme; every other theme is dark. Read from the DOM, so a mode previewed from the dialog counts.
  const mode = () => (document.documentElement.dataset.theme === 'light' ? 'light' : 'dark');
  // A colour in place of the times of day, for the mode the console is in: the drawing in it, or a solid one.
  const plain = () => ['colour', 'solid'].includes(st[mode()]);

  // The holidays and their dates, every year. Christmas is December 1 to 26.
  const HOLIDAYS = [
    { key: 'halloween', name: 'Halloween', from: (y) => new Date(y, 9, 15), to: (y) => new Date(y, 9, 31) },
    { key: 'christmas', name: 'Christmas', from: (y) => new Date(y, 11, 1), to: (y) => new Date(y, 11, 26) },
  ];
  const today = () => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth(), d.getDate()); };
  const onNow = () => { const d = today(); return HOLIDAYS.find((h) => d >= h.from(d.getFullYear()) && d <= h.to(d.getFullYear())) || null; };
  const next = () => {
    const d = today();
    return [d.getFullYear(), d.getFullYear() + 1].flatMap((y) => HOLIDAYS.map((h) => ({ name: h.name, from: h.from(y) }))).filter((h) => h.from > d).sort((a, b) => a.from - b.from)[0];
  };
  const day = (d) => d.toLocaleDateString([], { month: 'short', day: 'numeric' });
  const query = new URLSearchParams(location.search);
  // ?banner=halloween or ?banner=christmas shows one on any day.
  const asked = query.get('banner');

  // Local weather as the server last read it (/api/weather): { zip, reading, problem, checkedAt, every, canSet }. Fetched on page open and every 5 minutes (due, at the bottom); the server itself checks every 15. ?weather=rain,heavy,most (kind, amount, cloud cover) forces one for testing.
  const KINDS = ['clear', 'rain', 'storm', 'snow', 'ice', 'wind', 'fog'];
  const [tryKind, tryAmount, tryCover] = (query.get('weather') || '').split(',');
  const tried = KINDS.includes(tryKind) ? { kind: tryKind, amount: ['light', 'mid', 'heavy'].includes(tryAmount) ? tryAmount : 'mid',
    cover: ['none', 'few', 'half', 'most', 'over'].includes(tryCover) ? tryCover : tryKind === 'clear' ? 'none' : 'most', tempC: null, windKph: null, says: '', place: '', at: new Date().toISOString() } : null;
  let wx = null;
  let asking = false;
  let askedAt = 0;
  // The lab's location (centre of its ZIP area, from the server), for the sun's position: Follow the clock uses sunrise and sunset (scene.js). Cached in this browser with a timestamp so the first banner drawn is right. Null if the lab has no ZIP.
  const PLACE = 'rabbidlab.sky.place';
  let lab = { at: 0, spot: null };
  try {
    const kept = JSON.parse(localStorage.getItem(PLACE) || 'null');
    if (kept && (kept.spot === null || (Array.isArray(kept.spot) && kept.spot.length === 2 && kept.spot.every(Number.isFinite)))) lab = { at: Number(kept.at) || 0, spot: kept.spot };
  } catch {
    // Asked for again.
  }
  // The lab's place, from what the server just answered.
  const learn = () => {
    lab = { at: Date.now(), spot: Number.isFinite(wx.lat) && Number.isFinite(wx.lon) ? [wx.lat, wx.lon] : null };
    try { localStorage.setItem(PLACE, JSON.stringify(lab)); } catch { /* this visit only */ }
  };
  const headers = { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/json', Accept: 'application/json' };
  const ask = async () => {
    if (asking) return;
    asking = true;
    askedAt = Date.now();
    try {
      const r = await fetch('/api/weather', { headers: { Accept: 'application/json' } });
      if (r.ok) {
        wx = await r.json();
        learn();
        changed();
        draw();
      }
    } catch {
      // No weather until the server answers.
    } finally {
      asking = false;
    }
  };
  // Fahrenheit and mph where they are used (the weather service is US-only), Celsius and km/h elsewhere.
  const imperial = (() => {
    try {
      const region = new Intl.Locale(navigator.language).maximize().region;
      return !region || ['US', 'LR', 'MM', 'BS', 'BZ', 'KY', 'PW'].includes(region);
    } catch {
      return true;
    }
  })();
  const temp = (c) => (c === null || c === undefined ? '' : imperial ? `${Math.round((c * 9) / 5 + 32)}°F` : `${Math.round(c)}°C`);
  const wind = (kph) => (kph === null || kph === undefined ? '' : imperial ? `${Math.round(kph / 1.609)} mph` : `${Math.round(kph)} km/h`);
  const NAMES = { clear: 'Clear', rain: 'Rain', storm: 'Thunderstorm', snow: 'Snow', ice: 'Ice', wind: 'Windy', fog: 'Fog' };
  // A reading in a few words: the weather service's own, or the kind's name, and the temperature.
  const says = (r) => [r.says || NAMES[r.kind] || '', temp(r.tempC)].filter(Boolean).join(', ');
  const reading = () => tried || wx?.reading || null;

  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  // data-sky-pick, not data-sky: <html> itself carries data-sky (the time of day, scene.js), so a rule on that would match every button.
  const seg = (k, choices, on) => `<div class="seg" data-sky-pick="${k}">${choices.map(([v, l]) => `<button type="button" data-v="${v}" aria-pressed="${v === on}">${esc(l)}</button>`).join('')}</div>`;
  // Colour and Solid share the mode's colour. Under the swatches, what each one shows.
  const swatches = (m) => (!['colour', 'solid'].includes(st[m]) ? '' : `<div class="sky-sw">${Object.entries(COLOURS).map(([c, name]) => `<button type="button" data-sky-colour="${m}" data-c="${c}" data-tip="${name}" aria-label="${name}" aria-pressed="${st[`${m}Colour`] === c}"></button>`).join('')}</div>`
    + `<p class="sky-note">${st[m] === 'colour' ? 'Shows the banner picture in shades of this colour.' : 'Shows a solid colour instead of the banner picture, with no animation.'} Holidays and weather are hidden.</p>`);
  const note = () => {
    if (!st.holidays) return 'Holiday banners are turned off.';
    const [on, then] = [onNow(), next()];
    return `${on ? `${on.name} is showing now, until ${day(on.to(today().getFullYear()))}.` : 'No holiday is showing now.'} Next: ${then.name}, ${day(then.from)}.`;
  };
  // What was typed in the ZIP box and not saved yet, and what the server said when a save failed.
  let zipDraft = null;
  let zipProblem = '';
  let saving = false;
  const ago = (iso) => {
    const min = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000));
    return min < 1 ? 'just now' : min === 1 ? 'a minute ago' : min < 60 ? `${min} minutes ago` : min < 120 ? 'an hour ago' : `${Math.round(min / 60)} hours ago`;
  };
  // Under Current weather: the lab's ZIP (an input for whoever can change the lab's look) and the last reading.
  const place = () => {
    if (!st.weather) return '';
    if (!wx) return '<p class="sky-note">Could not get the weather from the server.</p>';
    const r = wx.reading;
    const box = wx.canSet ? `<label class="sky-place"><span>Lab ZIP code</span><span class="sky-zip"><input class="ds-input" data-sky-zip inputmode="numeric" maxlength="5" autocomplete="off" spellcheck="false" placeholder="60601" value="${esc(zipDraft ?? wx.zip)}">`
      + `<button type="button" class="ds-btn" data-sky-zip-save${saving ? ' disabled' : ''}>${saving ? 'Checking' : 'Save'}</button></span></label>` : '';
    const line = zipProblem ? zipProblem
      : !wx.zip ? (wx.canSet ? 'Enter the lab’s ZIP code to show its weather. United States only.' : 'The lab’s ZIP code is not set. An admin who can change the lab’s appearance can set it here.')
        : r ? `${[says(r), r.windKph ? `wind ${wind(r.windKph)}` : ''].filter(Boolean).join(', ')}${r.place ? ` in ${r.place}` : ''}. Updated ${ago(r.at)}. The server checks every ${wx.every} minutes.`
          : wx.problem || 'Waiting for the first weather update.';
    return `${box}<p class="sky-note${zipProblem ? ' problem' : ''}">${esc(line)}</p><p class="sky-note">Weather from the US National Weather Service.</p>`;
  };
  // Overview's line of words and its quote of the day.
  const words = () => `<div class="sky-row"><span>Text position</span><div>${seg('line', [['top', 'Top'], ['bottom', 'Bottom']], st.line)}`
    + '<p class="sky-note">Where the lab name, the date, the time and the weather appear on the Overview banner.</p></div></div>'
    + `<div class="sky-row"><span>Quote of the day</span><div><label class="sky-switch"><input type="checkbox" class="switch" data-sky-quote ${st.quote ? 'checked' : ''}><span>Show the quote of the day</span></label>`
    + '<p class="sky-note">Appears on the Overview banner. Quotes come from the kind set for the sign-in page under Settings, Appearance.</p></div></div>';
  // inPage: in Settings > Banner, which has no Showing row (the dialog's preview of the other mode ends when it closes).
  const form = (inPage) => (inPage ? '' : `<div class="sky-row"><span>Showing</span>${seg('showing', [['dark', 'Dark mode'], ['light', 'Light mode']], mode())}</div>`)
    + `<div class="sky-row"><span>Dark mode</span><div>${seg('dark', TIMES, st.dark)}${swatches('dark')}</div></div>`
    + `<div class="sky-row"><span>Light mode</span><div>${seg('light', TIMES, st.light)}${swatches('light')}</div></div>`
    + `<div class="sky-row"><span>Holidays</span><div><label class="sky-switch"><input type="checkbox" class="switch" data-sky-holidays ${st.holidays ? 'checked' : ''}><span>Show holiday banners</span></label>`
    + `<p class="sky-note">${esc(note())}</p></div></div>`
    + `<div class="sky-row"><span>Weather</span><div>${seg('weather', [['off', 'Off'], ['on', 'Current weather']], st.weather ? 'on' : 'off')}${place()}</div></div>`;

  let dialog = null;
  // Where the options are rendered: Settings > Banner (its Overview text and Sky sections), and the dialog once opened, which has both.
  const places = [];
  const draw = () => places.forEach(({ el, part }) => {
    // The ZIP box keeps its place in the typing when the options are drawn again.
    const typing = el.contains(document.activeElement) && document.activeElement.matches('[data-sky-zip]') ? document.activeElement.selectionStart : null;
    el.innerHTML = part === 'words' ? words() : part === 'sky' ? form(true) : words() + form(false);
    // The page allows no style attributes, so each swatch's colour is set here.
    el.querySelectorAll('[data-c]').forEach((b) => b.style.setProperty('--c', b.dataset.c));
    if (typing !== null) { const z = el.querySelector('[data-sky-zip]'); z?.focus(); z?.setSelectionRange(typing, typing); }
  });
  // Showing looks at the other mode while the window is open; closing it puts the person's own theme back.
  const show = (m) => {
    const T = window.RabbidLabTheme;
    if (m === 'light') document.documentElement.dataset.theme = 'light';
    else if (T && T.shown !== 'light') { if (T.mine) T.set(T.picked); else T.follow(); return; }
    else delete document.documentElement.dataset.theme;
    window.dispatchEvent(new Event('rabbidlab:theme'));
  };
  const restore = () => { const T = window.RabbidLabTheme; if (!T) return; if (T.mine) T.set(T.picked); else T.follow(); };
  // Saves the lab's ZIP to the server, which looks up the weather at once and returns the reading or the reason it couldn't.
  const saveZip = async () => {
    if (saving) return;
    [saving, zipProblem] = [true, ''];
    draw();
    try {
      const r = await fetch('/api/settings/weather', { method: 'POST', headers, body: JSON.stringify({ zip: (zipDraft ?? wx?.zip ?? '').trim() }) });
      const j = await r.json().catch(() => ({}));
      if (r.ok) { [wx, zipDraft] = [j, null]; learn(); }
      else zipProblem = j.error || 'Could not save the ZIP code.';
    } catch {
      zipProblem = 'The server did not respond. Try again.';
    }
    saving = false;
    changed();
    draw();
  };
  // The options' own controls, wherever they are drawn. A pick is kept at once and every banner changes.
  const wire = (root) => {
    root.addEventListener('click', (e) => {
      const pick = e.target.closest('[data-sky-pick] > button');
      const colour = e.target.closest('[data-sky-colour]');
      if (pick) {
        const k = pick.parentElement.dataset.skyPick;
        if (k === 'showing') show(pick.dataset.v);
        else { st[k] = k === 'weather' ? pick.dataset.v === 'on' : pick.dataset.v; keep(); due(); }
      } else if (colour) {
        st[`${colour.dataset.skyColour}Colour`] = colour.dataset.c;
        keep();
      } else if (e.target.closest('[data-sky-zip-save]')) {
        saveZip();
        return;
      } else return;
      draw();
    });
    root.addEventListener('change', (e) => {
      if (e.target.matches('[data-sky-holidays]')) st.holidays = e.target.checked;
      else if (e.target.matches('[data-sky-quote]')) st.quote = e.target.checked;
      else return;
      keep();
      draw();
    });
    root.addEventListener('input', (e) => { if (e.target.matches('[data-sky-zip]')) [zipDraft, zipProblem] = [e.target.value, '']; });
    root.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-sky-zip]')) { e.preventDefault(); saveZip(); } });
  };
  const open = () => {
    if (!dialog) {
      document.body.insertAdjacentHTML('beforeend', '<dialog class="dialog sky-dialog" id="sky-dialog" aria-labelledby="sky-title"><h2 id="sky-title">Banner settings</h2>'
        + '<p class="dialog-lead">Saved in this browser only. Changes apply immediately. The text position and the quote apply to Overview, and the rest to the banner on every page. These settings and the monster settings are also under Settings, Banner.</p><div class="sky-form"></div>'
        + '<div class="dialog-foot"><button type="button" class="primary" data-sky-done>Done</button></div></dialog>');
      dialog = document.getElementById('sky-dialog');
      places.push({ el: dialog.querySelector('.sky-form'), part: 'all' });
      wire(dialog);
      dialog.addEventListener('click', (e) => { if (e.target.closest('[data-sky-done]')) dialog.close(); });
      dialog.addEventListener('close', restore);
    }
    [zipDraft, zipProblem] = [null, ''];
    draw();
    if (!dialog.open) dialog.showModal();
    ask();
  };
  document.addEventListener('click', (e) => { if (e.target.closest('[data-sky-open]')) open(); });
  // Settings, Banner: the same options on a page, in its two sections.
  [['set-words', 'words'], ['set-sky', 'sky']].forEach(([id, part]) => {
    const el = document.getElementById(id);
    if (!el) return;
    places.push({ el, part });
    wire(el);
  });
  draw();

  window.RabbidLabSky = {
    open,
    says,
    // Where the lab is, [latitude, longitude], or null when the server has no ZIP code for it.
    place: () => lab.spot,
    // Overview's words (ovinfo.js): the line at the top or at the bottom, and whether the quote of the day shows.
    words: () => ({ line: st.line, quote: st.quote }),
    // For Overview's text (ovinfo.js): a temperature as a number, the wind, and the hourly forecast while weather is shown.
    deg: (c) => (c === null || c === undefined ? '' : `${Math.round(imperial ? (c * 9) / 5 + 32 : c)}°`),
    wind,
    ahead: () => (!plain() && st.weather && !tried && wx?.reading ? wx.ahead || [] : []),
    // What the banners show now: the time of day picked for this mode ('clock' to follow it) and local weather if this person shows it and there is a reading; or the colour the drawing is in (colour), or the solid colour replacing it (solid), with the colour's name.
    now() {
      const m = mode();
      const c = st[`${m}Colour`];
      if (plain()) return { time: 'night', colour: st[m] === 'colour' ? c : null, solid: st[m] === 'solid' ? c : null, name: COLOURS[c], weather: null };
      return { time: st[m], colour: null, solid: null, weather: tried || (st.weather ? reading() : null) };
    },
    // Today's holiday key, or '' if none is on, this person turned holidays off, or a colour is shown.
    holiday() {
      if (plain()) return '';
      if (HOLIDAYS.some((h) => h.key === asked)) return asked;
      return (st.holidays && onNow()?.key) || '';
    },
  };
  // The server is only polled while this person shows the weather (or has the dialog open) and the tab is visible; a tab that becomes visible polls at once if its reading is 5 minutes old. Someone who hides the weather still needs the lab's location for the sun: fetched once a day.
  const EVERY = 300000;
  const due = () => { if (!document.hidden && (st.weather || dialog?.open || Date.now() - lab.at > 86400000) && Date.now() - askedAt >= EVERY - 5000) ask(); };
  due();
  setInterval(due, EVERY);
  document.addEventListener('visibilitychange', due);
})();
