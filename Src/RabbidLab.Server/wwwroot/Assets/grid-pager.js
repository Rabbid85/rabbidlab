// the pager under a list: 25, 50 or 100 rows at a time
(() => {
  const R = window.RabbidLab;
  const G = R.gridParts;
  const { options } = R;
  const drawn = new WeakMap(); // pager -> the grid it belongs to and its html

  // enough to know a page's first row again
  function signOf(place, shown) {
    if (!place) {
      return '';
    }
    return place.row ? shown.slice(0, 3).map((column) => String(column.get(place.row) ?? '')).join('\u0001') : `\u0002${place.id}`;
  }

  // the page moves along with its first row. when that row is gone or far away, it's page one again
  function pageNow(before, places, shown, size) {
    if (!before) {
      return 0;
    }
    if (before.isTurned) {
      return before.page;
    }

    const at = before.page ? places.findIndex((place) => signOf(place, shown) === before.first) : -1;
    const isNear = at >= 0 && Math.abs(at - before.page * before.size) < before.size;
    return isNear ? Math.floor(at / size) : 0;
  }

  function pageOf(grid, places, shown) {
    const size = G.rowsPerPage();
    const pages = Math.max(1, Math.ceil(places.length / size));
    const page = Math.max(0, Math.min(pageNow(grid.pageOn.get(grid.key()), places, shown, size), pages - 1));
    const from = page * size;

    grid.pageOn.set(grid.key(), { page, size, first: signOf(places[from], shown) });
    return {
      page,
      pages,
      size,
      from,
      to: Math.min(places.length, from + size),
      total: places.length,
    };
  }

  // 1 2 … 9 10 11 … 39 40
  function numbersFor(page, pages) {
    const all = [...Array(pages).keys()];
    return pages <= 7 ? all : all.filter((number) => number < 2 || number > pages - 3 || Math.abs(number - page) < 2);
  }

  function numberButton(number, page, before) {
    const gap = number - before > 1 ? '<span class="gp-gap">…</span>' : '';
    const current = number === page ? ' aria-current="page"' : '';
    return `${gap}<button type="button" data-grid-page="${number}"${current}>${(number + 1).toLocaleString()}</button>`;
  }

  function pagerHtml({ page, pages, size, from, to, total }) {
    const numbers = numbersFor(page, pages);
    const sizes = G.PAGE_SIZES.map((number) => [number, number]);
    return `
      <span class="gp-at">${(from + 1).toLocaleString()} to ${to.toLocaleString()} of ${total.toLocaleString()}</span>
      <label class="gp-per">Rows per page<select data-grid-per aria-label="Rows per page">${options(sizes, size)}</select></label>
      <span class="grow"></span>
      <nav class="gp-pages" aria-label="Pages">
        <button type="button" data-grid-page="${page - 1}"${page ? '' : ' disabled'}>Previous</button>
        ${numbers.map((number, index) => numberButton(number, page, numbers[index - 1] ?? -1)).join('')}
        <button type="button" data-grid-page="${page + 1}"${page < pages - 1 ? '' : ' disabled'}>Next</button>
      </nav>`;
  }

  function makePager(table) {
    const pager = document.createElement('div');
    pager.className = 'gpager';
    table.after(pager);

    pager.addEventListener('click', (event) => {
      const button = event.target.closest('[data-grid-page]');
      if (button) {
        drawn.get(pager).grid.turn(Number(button.dataset.gridPage));
      }
    });
    pager.addEventListener('change', (event) => {
      if (event.target.matches('[data-grid-per]')) {
        G.setRowsPerPage(Number(event.target.value));
        drawn.get(pager).grid.options.redraw();
      }
    });
    return pager;
  }

  // Next stays under the keyboard until it is off on the last page
  function keepButton(pager, draw) {
    const label = pager.querySelector(':focus-visible')?.textContent;
    draw();

    if (label !== undefined) {
      const same = [...pager.querySelectorAll('select, button:not(:disabled)')].find((control) => control.textContent === label);
      (same || pager.querySelector('[aria-current]')).focus({ preventScroll: true });
    }
  }

  function drawPager(grid, table, page) {
    const isNeeded = page.total > G.PAGE_SIZES[0];
    const next = table.nextElementSibling;
    const existing = next?.classList.contains('gpager') ? next : null;
    if (!existing && !isNeeded) {
      return;
    }

    const pager = existing || makePager(table);
    const html = isNeeded ? pagerHtml(page) : '';
    pager.hidden = !isNeeded;

    // left alone when nothing changed, its list may be open
    if (isNeeded && drawn.get(pager)?.html !== html) {
      keepButton(pager, () => {
        pager.innerHTML = html;
      });
    }
    drawn.set(pager, { grid, html });
  }

  // back to the top of the list, when that has scrolled out of sight
  function scrollToTop(table) {
    const main = document.querySelector('.main');
    const card = table.closest('.gcard') || table;
    if (!main.contains(card)) {
      return;
    }

    const above = card.getBoundingClientRect().top - main.getBoundingClientRect().top;
    if (above < 0) {
      main.scrollTop += above - 12;
    }
  }

  function turn(grid, page) {
    grid.pageOn.set(grid.key(), { page: Math.max(0, page), isTurned: true });
    grid.options.redraw();
    scrollToTop(grid.element());
  }

  Object.assign(G, { pageOf, drawPager, turn });
})();
