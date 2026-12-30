// the flask on a row of the Sync page: it fills up, then turns into a tick or a cross
(() => {
  const R = window.RabbidLab;
  const { svg } = R;

  const INSIDE = 'M10 3.6v5.8L4.6 18.4A1.7 1.7 0 0 0 6.1 21h11.8a1.7 1.7 0 0 0 1.5-2.6L14 9.4V3.6z';
  const GLASS = 'M9 3h6M10 3v6.2L4.6 18.4A1.7 1.7 0 0 0 6.1 21h11.8a1.7 1.7 0 0 0 1.5-2.6L14 9.2V3';
  const CREEP = 0.12;
  const MOST_WAITING = 0.3;
  const MOST_RUNNING = 0.85;
  const FULL_FOR = 1000;

  const flaskHtml = (id) => `
    <span class="sy-ind">
      <svg class="fk-svg" viewBox="0 0 24 24">
        <defs><clipPath id="${id}"><path d="${INSIDE}"/></clipPath></defs>
        <g clip-path="url(#${id})">
          <rect class="fk-liq" x="0" y="0" width="24" height="24"/>
          <circle class="fk-b" cx="10.6" cy="19" r="1"/>
          <circle class="fk-b b2" cx="13.6" cy="19.4" r=".8"/>
        </g>
        <path class="fk-glass" d="${GLASS}"/>
      </svg>
      ${svg('check', 'sy-ok')}
      ${svg('x', 'sy-bad')}
    </span>`;

  function lineWidth(state, fill) {
    if (state === 'ok') {
      return 100;
    }
    return state === 'idle' ? 0 : fill * 100;
  }

  // it only ever runs forward, going back is a jump
  function show(row, state, fill) {
    const goesBack = fill < Number(row.dataset.f || 0) - 0.001 || (row.dataset.s === 'ok' && state !== 'ok');
    row.classList.toggle('snap', goesBack);
    row.dataset.s = state;
    row.dataset.f = String(fill);
    row.querySelector('.fk-liq').style.transform = `scaleY(${fill})`;
    row.querySelector('.sy-ln i').style.width = `${lineWidth(state, fill)}%`;
    if (goesBack) {
      requestAnimationFrame(() => requestAnimationFrame(() => row.classList.remove('snap')));
    }
  }

  // creeps up by itself, a sync can be done before we ask again
  function creepUp(row, state) {
    if (state !== 'wait' && state !== 'run') {
      return 0;
    }
    const most = state === 'run' ? MOST_RUNNING : MOST_WAITING;
    return Math.min(most, Number(row.dataset.creep || 0) + CREEP);
  }

  function fillOf(part, creep) {
    if (part.s === 'run') {
      return Math.max(part.f, creep);
    }
    return part.s === 'ok' || part.s === 'bad' ? part.f : creep;
  }

  function paint(row, part, label) {
    clearTimeout(Number(row.dataset.done || 0));
    const wasGoing = row.dataset.s === 'wait' || row.dataset.s === 'run';
    const creep = creepUp(row, part.s);
    row.dataset.creep = String(creep);
    row.querySelector('.sy-lab').textContent = label;
    if (part.s === 'ok' && wasGoing) {
      show(row, 'run', 1);
      row.dataset.done = String(setTimeout(() => show(row, 'ok', 1), FULL_FOR));
      return;
    }
    show(row, part.s, fillOf(part, creep));
  }

  R.sync.flask = { html: flaskHtml, paint };
})();
