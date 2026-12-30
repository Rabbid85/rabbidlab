// Overview: what its parts share. every part has a script that adds it to O.parts, and home.js puts them on the page
(() => {
  const R = window.RabbidLab;
  const { esc, svg, live } = R;

  const NARROW = 640; // a list this wide leaves some columns out
  const MINUTE = 60000;

  // parts: id to { title, icon, about, group, page, can(), open, html(), draw(), reader, peek() }
  // open is the link in its heading, [what, address, permission]
  // clicks: what a click on a data- attribute does, by its name in dataset. board is made in home.js
  const O = { parts: {}, clicks: {}, board: null, openedAt: 0 };
  R.overview = O;

  // --- where a part is ---
  O.onPage = () => R.where()[0] === 'overview';

  O.find = (id) => {
    // home.js comes last
    const place = O.board && O.onPage() ? O.board.placeOf(id) : '';
    if (!place) {
      return null;
    }
    return { element: document.querySelector(`#hm [data-hm="${id}"]`), isWide: place === 'mid' };
  };

  const isLookedAt = (id) => !!O.board && O.onPage() && O.board.isLookedAt(id);
  O.isShown = (id) => !!O.find(id) || isLookedAt(id);

  O.redrawShelf = (id) => {
    if (isLookedAt(id)) {
      O.board.drawDetails();
    }
  };

  // --- what they're made of ---
  O.none = (text) => `<p class="hm-none">${esc(text)}</p>`;
  O.monthAndDay = (iso) => new Date(iso).toLocaleDateString([], { month: 'short', day: 'numeric' });
  O.spinner = '<i class="hm-spin"></i>';

  O.section = (title, body, end = '') => `
    <section class="hm-sec">
      <header>
        <h2>${title}</h2>
        ${end}
      </header>
      ${body}
    </section>`;

  O.openLink = ([label, address, permission]) => {
    if (permission && !R.has(permission)) {
      return '';
    }
    return `<span class="grow"></span><a class="golink" href="${address}">Open ${label}${svg('right')}</a>`;
  };

  // tag is div for one with nothing to click
  O.line = ({ tag = 'button', attributes = '', className = '', picture, icon, tone = '', name, sub, end = '' }) => `
    <${tag}${tag === 'button' ? ' type="button"' : ''} class="hm-near ${className}" ${attributes}>
      ${picture || `<i class="${tone}">${svg(icon)}</i>`}
      <span>
        <b>${esc(name)}</b>
        <small>${esc(sub)}</small>
      </span>
      ${end}
    </${tag}>`;

  // for the shelf, or why there are none
  O.firstThree = (rows, toLine, nothing) => (rows.length ? rows.slice(0, 3).map(toLine) : nothing);

  // leaves an element alone when it already says this, and the keyboard where it was
  const written = new WeakMap();
  O.write = (element, html) => {
    if (written.get(element) === html && element.firstChild) {
      return;
    }
    const focused = [...element.querySelectorAll('button, a')].indexOf(document.activeElement);
    element.removeAttribute('aria-busy');
    element.innerHTML = html;
    written.set(element, html);
    if (focused >= 0) {
      element.querySelectorAll('button, a')[focused]?.focus();
    }
  };

  // --- lists ---
  // shares out the width. less: the columns a narrow list leaves out
  O.fitColumns = (columns, width, { hasTicks = false, less = [] } = {}) => {
    if (!width) {
      return columns;
    }
    const isLeftOut = (column) => !column.on || (width < NARROW && less.includes(column.key));
    const shown = columns.filter((column) => column.fixed || !isLeftOut(column));
    const room = width - (hasTicks ? 104 : 66) - 20 * shown.length;
    const share = Math.max(0.85, room / shown.reduce((sum, column) => sum + column.w, 0));
    return columns.map((column) => (shown.includes(column)
      ? { ...column, w: Math.floor(column.w * share) }
      : { ...column, on: false }));
  };

  // options: key, sort, columns(), less, rows(), empty, row(row) for its attributes, drawn(table)
  O.makeList = (options) => {
    let table = null;
    let grid = null;
    let columns = [];

    function fill(width) {
      columns = O.fitColumns(options.columns(), width, { less: options.less });
      grid.draw(options.rows());
      options.drawn?.(table);
    }

    return function draw(element) {
      if (!table || !element.contains(table)) {
        element.removeAttribute('aria-busy');
        element.innerHTML = '<div class="gcard"><div class="table adt drows"></div></div>';
        table = element.querySelector('.table');
        grid = R.grid({
          el: table,
          key: `overview-${options.key}`,
          sort: options.sort,
          cols: () => columns,
          row: options.row,
          empty: options.empty,
          redraw: () => draw(element),
        });
      }

      const width = table.clientWidth;
      fill(width);
      // the rows brought a scroll bar
      if (table.clientWidth < width) {
        fill(table.clientWidth);
      }
    };
  };

  // --- reading ---
  // reads while one of the parts in ids is on the page or pointed at on the shelf
  // problem is why the first try failed. after that the last answer stays
  O.makeReader = ({ ids, read, every, draw }) => {
    const reader = { found: undefined, problem: undefined };
    let isReading = false;
    let readAt = 0;
    let drawnAt = 0;

    async function readAnswer() {
      isReading = true;
      try {
        return { found: await read() };
      } catch (error) {
        if (reader.found) {
          throw error;
        }
        return { problem: error.message };
      } finally {
        isReading = false;
      }
    }

    const reading = live({
      page: () => ids.some(O.isShown),
      every,
      async read() {
        const answer = await readAnswer();
        if (ids.some(O.isShown)) {
          readAt = Date.now();
        }
        return answer;
      },
      // "5 min ago" gets old, so nothing stays longer than a minute
      now: () => (Date.now() - drawnAt < MINUTE ? { found: reader.found, problem: reader.problem } : null),
      draw(answer) {
        reader.found = answer.found;
        reader.problem = answer.problem;
        drawnAt = Date.now();
        draw();
        ids.forEach(O.redrawShelf);
      },
    });

    reader.readNow = reading.now;
    // its timer stops when nothing shows it
    reader.resume = () => {
      const wait = typeof every === 'function' ? every() : every;
      const isOld = readAt < O.openedAt || Date.now() - readAt >= wait;
      if (isOld && !isReading) {
        reading.now();
      }
    };
    return reader;
  };

  // null while the part isn't on the page or has nothing to show yet
  O.readyPlace = (id, reader = null, waitingRows = 3) => {
    const place = O.find(id);
    if (!place) {
      return null;
    }
    const { element, isWide } = place;
    if (element.dataset.wide !== String(isWide)) {
      element.dataset.wide = isWide;
      element.replaceChildren();
    }

    if (!reader || reader.found) {
      return place;
    }
    if (reader.problem) {
      O.write(element, O.none(reader.problem));
    } else if (!element.firstChild) {
      R.skeleton(element, 'rows', waitingRows);
    }
    return null;
  };
})();
