// the page's scroll bar, drawn over its right edge so nothing moves when it comes. The browser's own is hidden in scroll-bars.css
(() => {
  const MARGIN = 6;
  const SHORTEST = 32;

  const main = document.querySelector('.main');
  const bar = document.createElement('div');
  bar.className = 'sbar';
  bar.hidden = true;
  bar.setAttribute('aria-hidden', 'true');
  bar.innerHTML = '<i></i>';
  document.body.append(bar);
  const thumb = bar.firstElementChild;

  let nextFrame = 0;

  function draw() {
    nextFrame = 0;
    const { clientHeight, scrollHeight, scrollTop } = main;
    bar.hidden = scrollHeight <= clientHeight + 1;
    if (bar.hidden) {
      return;
    }

    const { top, right, height } = main.getBoundingClientRect();
    const track = height - MARGIN;
    const length = Math.max(SHORTEST, (clientHeight / scrollHeight) * track);
    const part = scrollTop / (scrollHeight - clientHeight);
    bar.style.top = `${top}px`;
    bar.style.left = `${right - 12}px`;
    bar.style.height = `${height}px`;
    thumb.style.height = `${length}px`;
    thumb.style.transform = `translateY(${part * (track - length)}px)`;
  }

  function drawSoon() {
    nextFrame ||= requestAnimationFrame(draw);
  }

  main.addEventListener('scroll', drawSoon, { passive: true });
  addEventListener('resize', drawSoon);
  document.addEventListener('rabbidlab:show', drawSoon);

  // a page gets longer when its data comes in
  const sizes = new ResizeObserver(drawSoon);
  sizes.observe(main);
  for (const child of main.children) {
    sizes.observe(child);
  }

  thumb.addEventListener('pointerdown', (down) => {
    down.preventDefault();
    thumb.setPointerCapture(down.pointerId);
    bar.classList.add('drag');

    const start = main.scrollTop;
    const room = Math.max(1, bar.clientHeight - MARGIN - thumb.offsetHeight);
    const perPixel = (main.scrollHeight - main.clientHeight) / room;

    function move({ clientY }) {
      main.scrollTop = start + (clientY - down.clientY) * perPixel;
    }

    function letGo() {
      bar.classList.remove('drag');
      thumb.removeEventListener('pointermove', move);
      thumb.removeEventListener('pointerup', letGo);
      thumb.removeEventListener('pointercancel', letGo);
    }

    thumb.addEventListener('pointermove', move);
    thumb.addEventListener('pointerup', letGo);
    thumb.addEventListener('pointercancel', letGo);
  });

  // above or under the thumb moves nearly a screen
  bar.addEventListener('pointerdown', ({ target, clientY }) => {
    if (target === bar) {
      const isAbove = clientY < thumb.getBoundingClientRect().top;
      main.scrollBy({ top: (isAbove ? -0.9 : 0.9) * main.clientHeight, behavior: 'smooth' });
    }
  });
})();
