// Overview: the links, the ones that are down first, and the certificates that expire
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const { esc, has, get, count } = R;

  const SIDE_ROWS = 8;
  const WIDE_ROWS = 12;
  const WRONG = { down: 'Down', late: 'Not responding' };
  const SOON = 30;
  const VERY_SOON = 14;

  // --- links ---
  function stateText(link) {
    switch (link.tone) {
      case 'up':
        return `Up, ${link.ms} ms`;
      case 'wait':
        return 'Checking';
      default:
        return WRONG[link.tone] || link.host;
    }
  }

  // then the ones opened last
  function downFirst() {
    return [...R.links.answers()].sort((a, b) => (b.tone === 'down') - (a.tone === 'down')
      || (b.last || '').localeCompare(a.last || ''));
  }

  function linkTile(link) {
    return `
      <a href="${esc(link.url)}" target="_blank" rel="noopener noreferrer" data-hm-link="${esc(link.id)}">
        ${link.face}
        <span>
          <b>${esc(link.name)}</b>
          <small class="${WRONG[link.tone] ? 'bad' : ''}">${esc(stateText(link))}</small>
        </span>
      </a>`;
  }

  function drawLinks() {
    const place = O.readyPlace('links');
    if (!place) {
      return;
    }
    const { element, isWide } = place;
    if (!R.links.answers()) {
      if (!element.firstChild) {
        R.skeleton(element, 'rows', 3);
      }
      return;
    }

    const tiles = downFirst().slice(0, isWide ? WIDE_ROWS : SIDE_ROWS).map(linkTile).join('');
    O.write(element, tiles ? `<div class="hm-links">${tiles}</div>` : O.none('No links yet.'));
    R.paint(element);
  }

  document.addEventListener('rabbidlab:links', () => {
    drawLinks();
    O.redrawShelf('links');
  });
  O.clicks.hmLink = (id) => R.links.noteOpened(id);

  O.parts.links = {
    title: 'Links',
    icon: 'link',
    about: 'Your links, up or down',
    group: 'Lab',
    can: () => has('links.view'),
    open: ['Links', '#links', 'links.view'],
    draw: drawLinks,
    peek() {
      const toLine = (link) => [WRONG[link.tone] ? 'bad' : '', link.name, stateText(link)];
      return R.links.answers() ? O.firstThree(downFirst(), toLine, 'No links yet.') : undefined;
    },
  };

  // --- certificates ---
  const certificates = O.makeReader({
    ids: ['certs'],
    read: () => get('/api/dashboard/certificates'),
    every: 600000,
    draw: drawCertificates,
  });

  function toneOf({ days }) {
    if (days < VERY_SOON) {
      return 'bad';
    }
    return days < SOON ? 'warn' : '';
  }

  function timeLeft({ days }) {
    if (days < 0) {
      return 'Expired';
    }
    return days ? `In ${count(days, 'day')}` : 'Today';
  }

  function certificateLine(certificate) {
    return O.line({
      tag: 'div',
      icon: 'certificate',
      tone: toneOf(certificate),
      name: certificate.name,
      sub: certificate.by,
      end: `<time>${timeLeft(certificate)}</time>`,
    });
  }

  const NO_CERTIFICATES = 'No certificates have been read yet.';

  function drawCertificates() {
    const place = O.readyPlace('certs', certificates);
    if (place) {
      const shown = certificates.found.slice(0, place.isWide ? WIDE_ROWS : SIDE_ROWS);
      O.write(place.element, shown.map(certificateLine).join('') || O.none(NO_CERTIFICATES));
    }
  }

  O.parts.certs = {
    title: 'Certificates',
    icon: 'certificate',
    about: 'The ones that expire first',
    group: 'Lab',
    can: () => has('links.view') || has('sensors.view'),
    open: ['Sensors', '#sensors', 'sensors.view'],
    draw: drawCertificates,
    reader: certificates,
    peek() {
      const toLine = (certificate) => [toneOf(certificate), certificate.name, timeLeft(certificate)];
      return certificates.found ? O.firstThree(certificates.found, toLine, NO_CERTIFICATES) : certificates.problem;
    },
  };
})();
