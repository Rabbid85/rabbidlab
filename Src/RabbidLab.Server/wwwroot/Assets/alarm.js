// Alert banners (Banners.cs): an alert sent to the console banner shows on every page under the top bar, for people who can see alert banners, until one acknowledges it. Long-polls the server for changes. Paused while the tab is hidden.
(() => {
  const R = window.RabbidLab;
  const { $, esc } = R;
  const bar = $('alarm');
  const SIREN = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 18v-5a5 5 0 0 1 10 0v5M4 21h16M12 3v2M4.4 6.4l1.4 1.4M19.6 6.4l-1.4 1.4"/></svg>';
  let items = [];
  let version = 0;
  let waiting = false; // a request is waiting on the server
  let known = new Set(); // the ones already shown, so only a new one sounds

  // A two-tone siren, quiet. The browser plays it only once the page has been clicked or typed in.
  let audio = null;
  const blare = (times) => {
    try {
      audio = audio || new (window.AudioContext || window.webkitAudioContext)();
      if (audio.state === 'suspended') audio.resume().catch(() => {});
      for (let i = 0; i < times; i++) {
        const [tone, gain, at] = [audio.createOscillator(), audio.createGain(), audio.currentTime + i * 0.5];
        tone.type = 'square';
        tone.frequency.setValueAtTime(880, at);
        tone.frequency.setValueAtTime(660, at + 0.25);
        gain.gain.setValueAtTime(0.04, at);
        gain.gain.setValueAtTime(0, at + 0.48);
        tone.connect(gain).connect(audio.destination);
        tone.start(at);
        tone.stop(at + 0.5);
      }
    } catch { /* no sound on this browser: the row still shows */ }
  };
  // While one is up it sounds again every nine seconds, in a tab that can be seen.
  setInterval(() => { if (items.length && !document.hidden) blare(2); }, 9000);

  const draw = () => {
    document.body.classList.toggle('has-alarm', items.length > 0);
    bar.hidden = !items.length;
    if (!items.length) { bar.innerHTML = ''; return; }
    const a = items[0];
    const more = items.length > 1 ? ` · 1 of ${items.length} not acknowledged` : '';
    bar.innerHTML = `<div class="alarm-in"><span class="alarm-mark">${SIREN}</span><div><b>${esc(a.title)}</b><span>${esc(`${a.text}${more}`)}</span></div>`
      + `${items.length > 1 ? '<button type="button" data-alarm-ack="">Acknowledge all</button>' : ''}<button type="button" class="alarm-ack" data-alarm-ack="${esc(a.id)}">Acknowledge</button></div>`;
  };
  const take = (j) => {
    version = j.version;
    items = j.items || [];
    const fresh = items.some((i) => !known.has(i.id));
    known = new Set(items.map((i) => i.id));
    draw();
    R.needs?.look(); // alerts not acknowledged are among what needs you (needs.js)
    if (fresh) blare(4);
  };
  // For what needs you: the alerts on the bar now, and acknowledging one (or all, with no id).
  R.alarms = { now: () => items, ack: async (id) => take(await R.send('/api/banners/acknowledge', { id })) };
  // Asks, then waits on the server for the next change, for as long as the tab can be seen.
  const watch = async () => {
    if (waiting || document.hidden || !R.has('alerts.banner')) return;
    waiting = true;
    let wait = 0;
    try {
      take(await R.get(`/api/banners${version ? `?since=${version}` : ''}`, { held: Boolean(version) }));
    } catch {
      wait = 5000; // the server is restarting or out of reach: again in a while
    }
    waiting = false;
    setTimeout(watch, wait);
  };
  bar.addEventListener('click', async (e) => {
    const b = e.target.closest('[data-alarm-ack]');
    if (!b) return;
    R.doing(b, 'Acknowledging');
    try {
      take(await R.send('/api/banners/acknowledge', { id: b.dataset.alarmAck }));
    } catch (err) {
      R.doing(b);
      R.toast('Could not acknowledge the alert.', err.message, { tone: 'warn' });
    }
  });
  document.addEventListener('rabbidlab:me', watch);
  document.addEventListener('visibilitychange', watch);
  watch();
})();
