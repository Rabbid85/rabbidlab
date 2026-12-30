// Overview: puts the parts on the page as this person arranged them, and draws them again when something changes
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const { $, has, get } = R;
  const { parts } = O;

  const START = { left: ['run', 'news'], mid: ['pcs', 'servers'], right: ['needs', 'next'] };
  const START_WITH_LINKS = { left: [], mid: ['links'], right: [] };
  // these change what's in a part, not which parts there are
  const INSIDE_PARTS = ['sensors.view', 'jobs.view', 'ad.password'];

  const page = $('hm');
  let builtFor = ''; // what the roles allowed when it was built
  let width = 0;

  const allowedIds = () => Object.keys(parts).filter((id) => parts[id].can());

  function startLayout() {
    const isAnyAllowed = Object.values(START).flat().some((id) => parts[id].can());
    return isAnyAllowed ? START : START_WITH_LINKS;
  }

  function partHtml(id) {
    const { title, open, html } = parts[id];
    if (html) {
      return html();
    }
    return O.section(title, `<div data-hm="${id}"></div>`, open ? O.openLink(open) : '');
  }

  function drawAll() {
    for (const [id, part] of Object.entries(parts)) {
      // the computers draw What needs you with them
      if (id !== 'needs') {
        part.draw();
      }
    }
  }

  function readShown() {
    const readers = Object.keys(parts).filter(O.isShown).map((id) => parts[id].reader);
    new Set(readers.filter(Boolean)).forEach((reader) => reader.resume());
  }

  // the lists follow the room they have
  const widths = new ResizeObserver(([entry]) => {
    const next = Math.round(entry.contentRect.width);
    if (!next || next === width) {
      return;
    }
    width = next;
    requestAnimationFrame(() => {
      if (isReady()) {
        drawAll();
        O.refillWaiting();
      }
    });
  });

  const dashboards = R.dashboards({
    board: () => O.board,
    onPage: O.onPage,
    showNote: O.showNote,
  });

  O.board = R.board({
    body: page,
    heading: page.parentElement.querySelector('.ptop'),
    edit: $('hm-edit'),
    actions: $('hm-acts'),
    shelf: $('hm-shelf'),
    parts,
    start: startLayout,
    html: partHtml,
    built() {
      O.makeLists();
      widths.disconnect();
      widths.observe(page.querySelector('.bd-mid'));
    },
    changed() {
      drawAll();
      readShown();
    },
    looked: readShown,
    editing: dashboards.editing,
    cancelled: dashboards.cancelled,
    save: dashboards.save,
  });

  const isReady = () => O.onPage() && O.board.isBuilt();

  async function show() {
    if (!O.onPage()) {
      return;
    }
    O.openedAt = Date.now();
    if (!O.board.isBuilt()) {
      R.skeleton(page, 'rows', 8);
    }

    // without an answer it stays as it was, or as everyone starts
    const answer = await get('/api/me/dashboard').catch(() => null);
    if (!O.onPage() || O.board.isEditing()) {
      return;
    }

    const layout = answer && dashboards.take(answer);
    const allowed = [...allowedIds(), ...INSIDE_PARTS.filter(has)].join();
    if (allowed !== builtFor || (answer && !O.board.isShowing(layout))) {
      O.board.build(layout);
      builtFor = allowed;
    } else {
      drawAll();
      readShown();
    }

    if (has('seats.view') && !R.groups.list().length) {
      R.groups.load().then(parts.pcs.draw, () => {});
    }
  }

  document.addEventListener('rabbidlab:show', show);
  for (const change of ['computers', 'groups']) {
    document.addEventListener(`rabbidlab:${change}`, () => {
      if (isReady()) {
        parts.pcs.draw();
        parts.servers.draw();
      }
    });
  }
  for (const change of ['alerts', 'domain', 'network']) {
    document.addEventListener(`rabbidlab:${change}`, () => {
      if (isReady()) {
        O.drawWaiting();
      }
    });
  }

  // --- clicks ---
  const attributeOf = (name) => `[data-${name.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`)}]`;
  const CLICKABLE = Object.keys(O.clicks).map(attributeOf).join();

  page.addEventListener('click', (event) => {
    const element = event.target.closest(CLICKABLE);
    if (!element || event.target.closest('.tk')) {
      return;
    }
    const name = Object.keys(O.clicks).find((key) => key in element.dataset);
    O.clicks[name](element.dataset[name], element);
  });
  page.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('.tr:is([data-hm-row], [data-hm-pc], [data-hm-user])')) {
      event.target.click();
    }
  });
})();
