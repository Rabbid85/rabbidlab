// The lab's weather as the server last read it (/api/weather), for Overview (ovinfo.js), and its settings on Appearance. Whether it shows is each person's own, in this browser; the ZIP code is the lab's.
(() => {
  const KEY = 'rabbidlab.weather';
  const $ = (id) => document.getElementById(id);
  let on = true;
  try {
    // Until 1.1.607 this was one of the banner's settings.
    const old = JSON.parse(localStorage.getItem('rabbidlab.sky') || 'null');
    if (old?.weather === false) localStorage.setItem(KEY, 'off');
    ['rabbidlab.sky', 'rabbidlab.sky.place'].forEach((k) => localStorage.removeItem(k));
    on = localStorage.getItem(KEY) !== 'off';
  } catch {
    // It shows, this visit.
  }
  let wx = null; // { zip, reading, ahead, problem, every, canSet }
  let asking = false;
  let askedAt = 0;

  // Fahrenheit and mph where they are used (the weather service is US-only), Celsius and km/h elsewhere.
  const imperial = (() => {
    try {
      const region = new Intl.Locale(navigator.language).maximize().region;
      return !region || ['US', 'LR', 'MM', 'BS', 'BZ', 'KY', 'PW'].includes(region);
    } catch {
      return true;
    }
  })();
  const deg = (c) => (c === null || c === undefined ? '' : `${Math.round(imperial ? (c * 9) / 5 + 32 : c)}°`);
  const wind = (kph) => (imperial ? `${Math.round(kph / 1.609)} mph` : `${Math.round(kph)} km/h`);
  const ago = (iso) => {
    const min = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000));
    return min < 1 ? 'just now' : min === 1 ? 'a minute ago' : min < 60 ? `${min} minutes ago` : min < 120 ? 'an hour ago' : `${Math.round(min / 60)} hours ago`;
  };

  // --- Settings, Appearance ---
  // Under the ZIP code: what it is for, or the last reading, or why there is none.
  const note = () => {
    const r = wx.reading;
    if (!wx.zip) return 'The weather is read for this ZIP code. Leave it empty for no weather.';
    return r ? `${[r.says, deg(r.tempC)].filter(Boolean).join(', ')}${r.place ? ` in ${r.place}` : ''}. Updated ${ago(r.at)}. The server checks every ${wx.every} minutes.` : wx.problem || 'Waiting for the first weather update.';
  };
  const draw = (problem = '') => {
    $('wx-on').checked = on;
    $('wx-place').hidden = !wx?.canSet;
    if (!wx) return;
    if (document.activeElement !== $('wx-zip')) $('wx-zip').value = wx.zip;
    $('wx-note').textContent = problem || note();
    $('wx-note').classList.toggle('bad', !!problem);
  };
  const changed = () => window.dispatchEvent(new Event('rabbidlab:weather'));
  const take = (j) => { wx = j; changed(); };

  const ask = async () => {
    if (asking) return;
    asking = true;
    askedAt = Date.now();
    try {
      const r = await fetch('/api/weather', { headers: { Accept: 'application/json' } });
      if (r.ok) take(await r.json());
      draw();
    } catch {
      // No weather until the server answers.
    } finally {
      asking = false;
    }
  };
  // The server looks the ZIP code up at once and answers with a reading, or why it couldn't.
  const save = async () => {
    if ($('wx-save').disabled) return;
    $('wx-save').disabled = true;
    $('wx-save').textContent = 'Checking';
    let problem = '';
    try {
      const r = await fetch('/api/settings/weather', { method: 'POST', headers: { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify({ zip: $('wx-zip').value.trim() }) });
      const j = await r.json().catch(() => ({}));
      if (r.ok) take(j);
      else problem = j.error || 'Could not save the ZIP code.';
    } catch {
      problem = 'The server did not respond. Try again.';
    }
    $('wx-save').disabled = false;
    $('wx-save').textContent = 'Save';
    draw(problem);
  };
  $('wx-save').addEventListener('click', save);
  $('wx-zip').addEventListener('keydown', (e) => { if (e.key === 'Enter') save(); });
  $('wx-on').addEventListener('change', () => {
    on = $('wx-on').checked;
    try {
      localStorage.setItem(KEY, on ? 'on' : 'off');
    } catch {
      // This visit only.
    }
    changed();
    due();
  });

  window.RabbidLabWeather = { now: () => (on && wx?.reading) || null, ahead: () => (on && wx?.reading && wx.ahead) || [], deg, wind };

  // Read again every 5 minutes, only while the tab is seen and the weather shows or its settings are open.
  const EVERY = 300000;
  const due = () => { if (!document.hidden && (on || location.hash.startsWith('#settings/appearance')) && Date.now() - askedAt >= EVERY - 5000) ask(); };
  draw();
  due();
  setInterval(due, EVERY);
  document.addEventListener('visibilitychange', due);
  document.addEventListener('rabbidlab:show', due);
})();
