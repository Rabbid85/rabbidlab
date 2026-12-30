// Showing that something is being worked on: the flask over a part of the page, and a button that says what it does.
(() => {
  const R = window.RabbidLab;
  const { esc, wait } = R;
  const GLASS = 'M26.5 21V30L12.5 48.5Q9 55 16 55H48Q55 55 51.5 48.5L37.5 30V21Z';
  const WAVE = 'M0 41Q8 37 16 41T32 41T48 41T64 41T80 41T96 41';
  const FLASK = `
    <svg class="flask" viewBox="0 0 64 64" aria-hidden="true">
      <defs>
        <linearGradient id="flask-ember" gradientUnits="userSpaceOnUse" x1="0" y1="21" x2="0" y2="55">
          <stop offset="0" class="flask-a"/>
          <stop offset="1" class="flask-b"/>
        </linearGradient>
        <clipPath id="flask-glass"><path d="${GLASS}"/></clipPath>
      </defs>
      <path fill="#F2F3FA" d="${GLASS}"/>
      <rect x="24" y="17" width="16" height="5" rx="2.5" fill="#F2F3FA"/>
      <g clip-path="url(#flask-glass)">
        <path class="flask-wave" fill="url(#flask-ember)" d="${WAVE}V64H0Z"/>
        <g class="flask-fizz" fill="#F2BE6B">
          <circle cx="25" cy="48" r="2.4"/>
          <circle cx="37" cy="46" r="1.7"/>
          <circle cx="31" cy="50" r="1.3"/>
        </g>
      </g>
      <g class="flask-foam" fill="#F2BE6B">
        <circle cx="28.5" cy="15.5" r="5.5"/>
        <circle cx="34.5" cy="12.5" r="6.2"/>
        <circle cx="40.5" cy="16.5" r="4.5"/>
      </g>
      <g class="flask-pop" fill="#F2BE6B">
        <circle cx="46" cy="9.5" r="2.2"/>
        <circle cx="21.5" cy="10" r="1.7"/>
      </g>
    </svg>`;

  // the opening screen's, its liquid rises
  const RISING_FLASK = FLASK.replace(/<path class="flask-wave"[^>]*\/>/, (wave) => (
    `<g class="boot-level">${wave.replace('V64', 'V96')}</g>`
  ));

  function coverOf(host) {
    return host.querySelector(':scope > .busy-cover');
  }

  function addCover(host) {
    const cover = document.createElement('span');
    cover.className = 'busy-cover';
    cover.setAttribute('role', 'status');
    cover.innerHTML = `${FLASK}<b></b><small></small>`;
    host.append(cover);
    host.classList.add('busy-host');
    return cover;
  }

  // no text takes the flask away again
  function busy(host, text, detail = '') {
    if (!text) {
      coverOf(host)?.remove();
      host.classList.remove('busy-host');
      return;
    }

    const cover = coverOf(host) || addCover(host);
    cover.querySelector('b').textContent = text;
    cover.querySelector('small').textContent = detail;
  }

  // a list's Refresh, long enough to see that something happened
  async function refresh(button, host, text, work) {
    if (button.classList.contains('turning')) {
      return;
    }

    button.classList.add('turning');
    busy(host, text);
    const longEnough = wait(700);
    try {
      await work();
    } finally {
      await longEnough;
      busy(host, '');
      button.classList.remove('turning');
    }
  }

  function putLabelBack(button) {
    const word = button.querySelector(':scope > .btn-doing');
    if (!word) {
      return;
    }

    const label = word.previousElementSibling;
    label.replaceWith(...label.childNodes);
    word.remove();
  }

  // a button that is "Saving", no word puts its own label back
  function doing(button, word) {
    putLabelBack(button);
    button.style.minWidth = '';
    button.disabled = !!word;
    if (!word) {
      return;
    }

    // the buttons beside it stay put
    const { width } = button.getBoundingClientRect();
    if (width) {
      button.style.minWidth = `${width}px`;
    }

    const label = document.createElement('span');
    label.className = 'btn-own';
    label.append(...button.childNodes);
    const work = document.createElement('span');
    work.className = 'btn-doing';
    work.innerHTML = `<i></i>${esc(word)}`;
    button.append(label, work);
  }

  // first loads show grey placeholders, the page says where
  const skeleton = window.RabbidSkeleton;
  skeleton.scan(document);

  Object.assign(R, {
    busy,
    refresh,
    doing,
    skeleton,
    risingFlask: RISING_FLASK,
  });
})();
