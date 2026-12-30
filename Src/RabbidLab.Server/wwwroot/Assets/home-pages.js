// Overview: draws the parts the pages add with R.homePart. a list in the middle, lines at a side and a few rows on the shelf
// a part is { group, page (when its title isn't the page's name), title, icon, about, can(), open: [name, address], none }
// cols are the names of its columns, second the width of the second one, go(id, row) opens a line
// with every and read(), or now() and on (the events that change it), and rows(what was read): { id, tone, icon, name, v }
// v has a value for each column after the name: text, { at } for a time, or { text, n } to sort by n
// find and search(text) give it a search box. side(row) is for a line that doesn't say its first and last value
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const { esc, svg, ell, clock, daysFromToday } = R;

  const SIDE_ROWS = 8;
  const SEARCH_AFTER = 250;

  // --- values ---
  function timeWords(iso) {
    const isOnlyDay = iso.endsWith('T00:00');
    return daysFromToday(iso) === 0 && !isOnlyDay ? clock(iso) : R.dayWord(iso);
  }

  function wordsOf(value) {
    if (value === null || value === undefined) {
      return '';
    }
    if (typeof value !== 'object') {
      return String(value);
    }
    if ('at' in value) {
      return value.at ? timeWords(value.at) : '';
    }
    return value.text;
  }

  function orderOf(value) {
    if (value === null || value === undefined) {
      return '';
    }
    if (typeof value !== 'object') {
      return value;
    }
    return 'at' in value ? Date.parse(value.at) || '' : value.n;
  }

  // what a line says under the name, and at its end
  function sideWords(page, row) {
    const firstAndLast = row.v.length > 1 ? [row.v[0], row.v.at(-1)] : row.v;
    const [under = '', end = ''] = (page.side ? page.side(row) : firstAndLast).map(wordsOf);
    return { under, end };
  }

  // --- the list's columns ---
  function columnsOf(page) {
    const iconOf = (row) => svg(row.icon || page.icon);
    const [nameLabel, ...labels] = page.cols;
    const nameColumn = {
      key: 'name',
      label: nameLabel,
      w: 250,
      fixed: true,
      nogroup: true,
      get: (row) => row.name,
      cell: (row) => `<span class="hm-kind"><i class="${row.tone || ''}">${iconOf(row)}</i><b class="ell">${esc(row.name)}</b></span>`,
    };
    const others = labels.map((label, index) => ({
      key: `c${index + 1}`,
      label,
      w: index ? 140 : page.second || 190,
      on: true,
      nogroup: true,
      get: (row) => orderOf(row.v[index]),
      text: (row) => wordsOf(row.v[index]),
      cell: (row) => ell(wordsOf(row.v[index]) || '-', index ? 'muted' : ''),
    }));
    return [nameColumn, ...others];
  }

  function makePart(id, page) {
    let typed = ''; // in its search box
    let result = null; // what that found, { rows } or { problem }
    let searchTimer = 0;
    let drawn = ''; // its rows as an event last drew them

    const reader = page.read ? O.makeReader({ ids: [id], read: page.read, every: page.every, draw }) : null;

    function answer() {
      if (reader) {
        return reader;
      }
      const found = page.now();
      return found?.problem ? found : { found };
    }

    function ownRows() {
      const { found } = answer();
      return found ? page.rows(found) : [];
    }

    const nothing = () => (typeof page.none === 'function' ? page.none(answer().found) : page.none);
    const shownRows = () => (typed && result?.rows ? page.rows(result.rows) : ownRows());
    const emptyText = () => (typed ? result?.problem || 'No matches.' : nothing());
    const attributesOf = (row) => `data-hm-row="${esc(`${id}|${row.id}`)}"`;

    const columns = columnsOf(page);
    const drawList = O.makeList({
      key: id,
      sort: { key: '', dir: 1 },
      columns: () => columns,
      less: page.cols.length > 3 ? ['c2'] : [],
      rows: shownRows,
      empty: emptyText,
      row: (row) => ` ${attributesOf(row)} tabindex="0"`,
    });

    function sideLine(row) {
      const { under, end } = sideWords(page, row);
      return O.line({
        attributes: attributesOf(row),
        icon: row.icon || page.icon,
        tone: row.tone,
        name: row.name,
        sub: under,
        end: end ? `<time>${esc(end)}</time>` : '',
      });
    }

    async function search(text) {
      typed = text;
      let next = null;
      if (text) {
        try {
          next = { rows: await page.search(text) };
        } catch (error) {
          next = { rows: [], problem: error.message };
        }
      }
      // typed on while it was looking
      if (typed === text) {
        result = next;
        draw();
      }
    }

    function addSearchBox(element) {
      element.removeAttribute('aria-busy');
      element.innerHTML = `
        <label class="bd-find">
          ${svg('search')}
          <input type="search" placeholder="${esc(page.find)}" aria-label="${esc(page.find)}" autocomplete="off" spellcheck="false">
        </label>
        <div class="hm-found"></div>`;
      const input = element.querySelector('input');
      input.value = typed;
      input.addEventListener('input', () => {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(() => search(input.value.trim()), SEARCH_AFTER);
      });
    }

    function draw() {
      const place = O.readyPlace(id, answer());
      if (!place) {
        return;
      }
      let { element } = place;
      if (page.find) {
        if (!element.querySelector('.hm-found')) {
          addSearchBox(element);
        }
        element = element.querySelector('.hm-found');
      }

      if (place.isWide) {
        drawList(element);
      } else {
        O.write(element, shownRows().slice(0, SIDE_ROWS).map(sideLine).join('') || O.none(emptyText()));
      }
    }

    // words such as Yesterday change with the day
    function drawChanged() {
      if (!O.isShown(id)) {
        return;
      }
      const next = JSON.stringify([ownRows(), new Date().toDateString()]);
      if (next !== drawn) {
        drawn = next;
        draw();
        O.redrawShelf(id);
      }
    }
    for (const event of page.on || []) {
      document.addEventListener(`rabbidlab:${event}`, drawChanged);
    }

    return {
      ...page,
      draw,
      reader,
      peek() {
        const { found, problem } = answer();
        const toLine = (row) => [row.tone, row.name, sideWords(page, row).under];
        return found ? O.firstThree(ownRows(), toLine, nothing()) : problem;
      },
      openRow(key) {
        const row = shownRows().find((other) => String(other.id) === key);
        if (row) {
          page.go(key, row);
        }
      },
    };
  }

  O.clicks.hmRow = (partAndRow) => {
    const [id] = partAndRow.split('|', 1);
    O.parts[id].openRow(partAndRow.slice(id.length + 1));
  };

  for (const [id, page] of Object.entries(R.pageParts)) {
    O.parts[id] = makePart(id, page);
  }
})();
