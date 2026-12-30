// the date and the time at the top right of Overview
(() => {
  let timer = 0;

  function write(clock, name, text) {
    const element = clock.querySelector(`[data-ovw="${name}"]`);
    if (element.textContent !== text) {
      element.textContent = text;
    }
  }

  // on the minute, and only while someone sees it
  function draw() {
    clearTimeout(timer);
    const clock = document.querySelector('.page:not([hidden]) [data-ovw-end]');
    if (!clock || document.hidden) {
      return;
    }
    const now = new Date();
    write(clock, 'time', now.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }));
    write(clock, 'date', now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' }));
    timer = setTimeout(draw, 60000 - (Date.now() % 60000) + 50);
  }

  document.addEventListener('rabbidlab:show', draw);
  document.addEventListener('visibilitychange', draw);
  draw();
})();
