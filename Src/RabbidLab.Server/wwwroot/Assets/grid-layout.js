// how each list looks, kept in this browser: column order, widths, pins, sort, grouping, row size
(() => {
  const R = window.RabbidLab;
  const { saved, save } = R;
  const ROW_SIZE = 'rabbidlab.ad.density'; // every list has the same one
  const PER_PAGE = 'rabbidlab.grid.per';
  const PAGE_SIZES = [25, 50, 100];
  const GAP = 20; // between two columns, as in grid.css
  const ROW_PADDING = 16;
  const COLUMN_WIDTH = 150;
  const KEPT = ['cols', 'widths', 'sort', 'order', 'group', 'pins'];
  const MOST_PINS = 48;

  // where each pinned cell sticks, a rule for each place in the row. the page blocks style attributes in html
  const pinRules = new CSSStyleSheet();
  pinRules.replaceSync([...Array(MOST_PINS).keys()].map((place) => `
    .table.dgrid .tr > .pin[data-gpl="${place}"] { left: var(--gpin${place}); }
    .table.dgrid .tr > .pin[data-gpr="${place}"] { right: var(--gpin${place}); }`).join(''));
  document.adoptedStyleSheets.push(pinRules);

  function valueOf(option) {
    return typeof option === 'function' ? option() : option;
  }

  function rowSize() {
    return saved(ROW_SIZE) === 'relaxed' ? 'relaxed' : 'compact';
  }

  function rowsPerPage() {
    const size = Number(saved(PER_PAGE));
    return PAGE_SIZES.includes(size) ? size : PAGE_SIZES[0];
  }

  function layoutOf(options) {
    const nameOf = (what) => `${options.store || 'rabbidlab.grid'}.${what}.${valueOf(options.key)}`;
    const read = (what) => saved(nameOf(what));
    const write = (what, value) => save(nameOf(what), value);

    // new columns go after the ones that were dragged around
    function columns() {
      const all = valueOf(options.cols) || [];
      const order = read('order');
      if (!order) {
        return all;
      }

      const placeOf = (column) => {
        const place = order.indexOf(column.key);
        return place < 0 ? order.length + all.indexOf(column) : place;
      };
      return [...all].sort((a, b) => placeOf(a) - placeOf(b));
    }

    function columnOf(key) {
      return columns().find((column) => column.key === key);
    }

    function pins() {
      return read('pins') || {};
    }

    function pin(key, side) {
      const pinned = { ...pins(), [key]: side };
      if (!side) {
        delete pinned[key];
      }
      write('pins', Object.keys(pinned).length ? pinned : null);
    }

    function shown() {
      const chosen = read('cols');
      const pinned = pins();
      const sideOf = ({ key }) => ({ left: 0, right: 2 })[pinned[key]] ?? 1;

      return columns()
        .filter((column) => column.fixed || (chosen ? chosen.includes(column.key) : column.on))
        .sort((a, b) => sideOf(a) - sideOf(b));
    }

    function sortBy() {
      const sort = read('sort');
      const column = sort && columnOf(sort.key);
      return column && !column.nosort ? sort : valueOf(options.sort) || null;
    }

    // the columns it groups by, outermost first. a column that is gone doesn't count
    function grouping() {
      const { on, keys = [] } = read('group') ?? valueOf(options.group) ?? {};
      const all = columns();
      const grouped = keys.map((key) => all.find((column) => column.key === key && !column.nogroup)).filter(Boolean);
      return { on: Boolean(on), columns: grouped, keys: grouped.map((column) => column.key) };
    }

    function widths() {
      return read('widths') || {};
    }

    function widthOf(column, changed = widths()) {
      return changed[column.key] || column.w || COLUMN_WIDTH;
    }

    function leadWidth() {
      const lead = valueOf(options.lead);
      return lead ? lead.w + GAP : 0;
    }

    // the Columns button sits in the tail, so it needs room there
    function tailWidth() {
      return Math.max(valueOf(options.tail)?.w || 8, options.headButton === false ? 0 : 30);
    }

    function tracks(sizes) {
      const lead = valueOf(options.lead);
      return `${lead ? `${lead.w}px ` : ''}${sizes.join(' ')} minmax(${tailWidth()}px, 1fr)`;
    }

    // a pinned cell reaches half way into the gap, so nothing shows through next to it
    function setPinOffsets(table, shownColumns, sizes) {
      const pinned = pins();
      const setOffset = (place, offset) => table.style.setProperty(`--gpin${place}`, `${offset}px`);

      let left = ROW_PADDING + leadWidth();
      shownColumns.forEach((column, place) => {
        if (pinned[column.key] === 'left') {
          setOffset(place, left === ROW_PADDING ? 0 : left - GAP / 2);
        }
        left += sizes[place] + GAP;
      });

      let right = ROW_PADDING + tailWidth() + GAP;
      for (let place = shownColumns.length - 1; pinned[shownColumns[place]?.key] === 'right'; place -= 1) {
        setOffset(place, right - GAP / 2);
        right += sizes[place] + GAP;
      }
    }

    function setTracks(table, changed = widths()) {
      const shownColumns = shown();
      const sizes = shownColumns.map((column) => widthOf(column, changed));
      const total = sizes.reduce((sum, size) => sum + size + GAP, leadWidth() + tailWidth() + ROW_PADDING * 2);

      table.style.setProperty('--cols', tracks(sizes.map((size) => `${size}px`)));
      table.style.setProperty('--minw', `${total}px`);
      setPinOffsets(table, shownColumns, sizes);
    }

    function reset() {
      KEPT.forEach((what) => write(what, null));
    }

    return {
      nameOf,
      write,
      columns,
      columnOf,
      pins,
      pin,
      shown,
      sortBy,
      grouping,
      widths,
      widthOf,
      tracks,
      setTracks,
      reset,
    };
  }

  R.gridParts = {
    GAP,
    PAGE_SIZES,
    valueOf,
    layoutOf,
    rowSize,
    setRowSize: (size) => save(ROW_SIZE, size),
    rowsPerPage,
    setRowsPerPage: (size) => save(PER_PAGE, size),
  };
})();
