// The date and the time at the top right of Overview.
(() => {
  const block = () => document.querySelector('.page:not([hidden]) [data-ovw-end]');
  const say = (b, name, text) => { const el = b.querySelector(`[data-ovw="${name}"]`); if (el.textContent !== text) el.textContent = text; };

  // The clock ticks on the minute while a page with it is shown and the tab is visible, and catches up when either returns.
  let timer = 0;
  const tick = () => {
    clearTimeout(timer);
    const b = block();
    if (!b || document.hidden) return;
    const now = new Date();
    say(b, 'time', now.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }));
    say(b, 'date', now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' }));
    timer = setTimeout(tick, 60000 - (Date.now() % 60000) + 50);
  };
  ['rabbidlab:show', 'visibilitychange'].forEach((t) => document.addEventListener(t, tick));
  tick();
})();
