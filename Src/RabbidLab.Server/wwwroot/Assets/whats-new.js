// What's new: a card for every version, the newest first. The notes themselves are in release-notes.js.
(() => {
  const R = window.RabbidLab;
  const { $, count, esc, svg } = R;
  const KINDS = {
    feature: ['Feature', 'new'],
    fix: ['Fix', 'wrench'],
    update: ['Update', 'refresh'],
  };

  let wanted = '';

  function dateText(date) {
    return date ? R.day(`${date}T12:00:00`) : '';
  }

  function kindTag(kind) {
    if (!KINDS[kind]) {
      return '';
    }
    const [name, icon] = KINDS[kind];
    return `<span class="nw-tag" data-k="${kind}">${svg(icon)}${name}</span>`;
  }

  function card([version, notes]) {
    const [date, kind, title] = RELEASE_INFO[version] || [];
    const app = R.app();
    return `
      <div class="nw-tli">
        <div class="nw-tlw">
          <b>${esc(dateText(date))}</b>
          <small>${count(notes.length, 'change')}</small>
        </div>
        <article class="nw-card nw-tlc" id="wn-${esc(version)}">
          <div class="nw-tlh">
            ${kindTag(kind)}
            <h2>${esc(title ? `${version}: ${title}` : `${app} ${version}`)}</h2>
          </div>
          <ul class="nw-ul">${notes.map((note) => `<li>${esc(note)}</li>`).join('')}</ul>
          <div class="nw-foot">
            <span class="nw-by">
              <span class="nw-av" aria-hidden="true">${esc(app.charAt(0))}</span>
              ${esc(app)}
            </span>
          </div>
        </article>
      </div>`;
  }

  function flash(version) {
    const shown = $(`wn-${version}`);
    if (!shown) {
      return;
    }

    requestAnimationFrame(() => {
      shown.scrollIntoView({ block: 'center' });
      shown.classList.remove('nw-flash');
      void shown.offsetWidth;
      shown.classList.add('nw-flash');
    });
  }

  document.addEventListener('rabbidlab:show', ({ detail: [page] }) => {
    if (page === 'whats-new') {
      // hundreds of versions, only drawn for somebody who opens it
      if (!$('notes').firstElementChild) {
        $('notes').innerHTML = RELEASE_NOTES.map(card).join('');
      }
      flash(wanted);
    }
    wanted = '';
  });

  // Settings, Updates has the newest one's first note
  const [[newest, [firstNote]]] = RELEASE_NOTES;
  $('upd-new-title').textContent = `What's new in ${newest}`;
  $('upd-new-text').textContent = firstNote;

  R.showRelease = (version) => {
    wanted = version;
    location.hash = '#whats-new';
  };
})();
