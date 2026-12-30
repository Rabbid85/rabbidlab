// a row that just came in glows for a moment, and a number that went up bumps
(() => {
  const R = window.RabbidLab;
  const EASE = 'cubic-bezier(.22, 1, .36, 1)';
  const GLOW = 2800; // as long as tr-arrive in row-arrive.css

  function openSpace(row) {
    const height = `${row.offsetHeight}px`;
    row.style.overflow = 'hidden';
    const opening = row.animate([
      { height: '0px', minHeight: '0px', opacity: 0 },
      { height, minHeight: '0px', opacity: 1 },
    ], { duration: 420, easing: EASE });

    opening.finished.then(() => {
      row.style.overflow = '';
    }, () => {}); // the row was drawn again meanwhile
  }

  function slideIn(cell, index) {
    cell.animate([
      { opacity: 0, transform: 'translateX(-14px)' },
      { opacity: 1, transform: 'none' },
    ], {
      duration: 460,
      delay: 140 + index * 28,
      easing: EASE,
      fill: 'backwards',
    });
  }

  // since: when it came in, so a list that is drawn again goes on with the glow
  R.arrive = (row, since = Date.now()) => {
    const age = Date.now() - since;
    if (!row || age >= GLOW) {
      return;
    }

    row.style.setProperty('--arrive-at', `${-age}ms`);
    row.classList.add('arrive');
    setTimeout(() => row.classList.remove('arrive'), GLOW - age);

    const isNew = age <= 150;
    if (isNew && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
      openSpace(row);
      [...row.children].forEach(slideIn);
    }
  };

  R.bump = (number) => {
    if (!number) {
      return;
    }
    number.classList.remove('bump');
    void number.offsetWidth; // or the animation doesn't start over
    number.classList.add('bump');
  };
})();
