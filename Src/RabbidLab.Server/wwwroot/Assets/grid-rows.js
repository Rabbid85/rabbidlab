// what is inside a list: the headings, and the rows sorted, grouped and cut to one page
(() => {
  const R = window.RabbidLab;
  const G = R.gridParts;
  const { esc, svg, ell } = R;
  const { valueOf } = G;
  const BLANK = '<span class="muted">-</span>';
  const ENTITIES = {
    '&amp;': '&',
    '&lt;': '<',
    '&gt;': '>',
    '&quot;': '"',
    '&#39;': "'",
  };

  function plain(html) {
    return String(html).replace(/<[^>]*>/g, '').replace(/&(amp|lt|gt|quot|#39);/g, (entity) => ENTITIES[entity]).trim();
  }

  function valueIn(column, row) {
    if (column.word) {
      return column.word(row);
    }
    return column.cell ? plain(column.cell(row)) : column.get(row);
  }

  // what a cell says, without its markup
  function text(column, row) {
    const value = valueIn(column, row);
    return value == null || value === '-' ? '' : String(value);
  }

  function sortKey(value) {
    return typeof value === 'number' ? value : String(value ?? '').toLowerCase();
  }

  function compare(a, b) {
    if (a < b) {
      return -1;
    }
    return a > b ? 1 : 0;
  }

  // blanks go last either way
  function compareKeys(key, other, direction) {
    if (key === '' || other === '') {
      return (key === '') - (other === '');
    }
    return compare(key, other) * direction;
  }

  function sorted(grid, rows) {
    const sort = grid.layout.sortBy();
    const column = sort && grid.layout.columnOf(sort.key);
    if (!column) {
      return rows;
    }

    return rows
      .map((row) => ({ row, key: sortKey(column.get(row)) }))
      .sort((a, b) => compareKeys(a.key, b.key, sort.dir))
      .map(({ row }) => row);
  }

  function groupsIn(column, rows) {
    const { key, rank = column.get } = column.group || {};
    const valueFor = key || ((row) => text(column, row) || 'None');

    return [...Map.groupBy(rows, valueFor)]
      .map(([value, members]) => ({ value, members, rank: sortKey(rank(members[0])) }))
      .sort((a, b) => compare(a.rank, b.rank));
  }

  // every row and group heading from top to bottom. a closed group stands for its rows
  function entriesOf(grid, rows) {
    const { on, columns } = grid.layout.grouping();
    const entries = [];

    function add(part, depth, path) {
      const column = on && columns[depth];
      if (!column) {
        part.forEach((row) => entries.push({ row }));
        return;
      }

      for (const { value, members } of groupsIn(column, part)) {
        const id = `${path}/${value}`;
        const isClosed = grid.closed.has(id);
        entries.push({ id, column, value, members, depth, isClosed });
        if (!isClosed) {
          add(members, depth + 1, id);
        }
      }
    }

    add(rows, 0, grid.key());
    return entries;
  }

  function groupHeading({ id, column, value, members, depth, isClosed }) {
    const { head, side, cls } = column.group || {};
    const names = ['tr grp', isClosed && 'shut', cls?.(members)].filter(Boolean).join(' ');
    return `
      <div class="${names}" data-grid-group="${esc(id)}" data-depth="${Math.min(depth, 3)}" tabindex="0">
        <div class="grp-cell">
          ${svg('chevron-down', 'grp-chev')}
          ${head ? head(members) : ell(`${column.label}: ${value}`)}
          <small>${members.length.toLocaleString()}</small>
        </div>
        ${side ? side(members) : ''}
      </div>`;
  }

  // the csp blocks style attributes, so a pinned cell only says its number and the offsets are on the table
  function pinsOf(grid, shown) {
    const pinned = grid.layout.pins();
    const hasLead = Boolean(valueOf(grid.options.lead));
    const leftCount = shown.filter(({ key }) => pinned[key] === 'left').length;
    const firstRight = shown.length - shown.filter(({ key }) => pinned[key] === 'right').length;

    function pinOf(place) {
      if (place < leftCount) {
        const edges = `${place === leftCount - 1 ? ' last' : ''}${place === 0 && !hasLead ? ' edge-l' : ''}`;
        return { names: `pin pin-l${edges}`, number: ` data-gpl="${place}"` };
      }
      if (place >= firstRight) {
        return { names: `pin pin-r${place === firstRight ? ' first' : ''}`, number: ` data-gpr="${place}"` };
      }
      return null;
    }

    return {
      cells: shown.map((column, place) => pinOf(place)),
      lead: leftCount ? ' pin pin-l edge-l' : '',
      tail: firstRight < shown.length ? ' pin pin-r edge-r' : '',
    };
  }

  function sortButton(column, sort) {
    const isOn = sort?.key === column.key;
    const arrow = isOn ? svg(sort.dir > 0 ? 'arrow-up' : 'arrow-down', 'arr') : '';
    return `
      <button type="button" class="th-sort${isOn ? ' on' : ''}" data-grid-sort="${esc(column.key)}" title="${esc(column.label)}">
        <span class="lbl">${esc(column.label)}</span>
        ${arrow}
      </button>`;
  }

  function headingCell(column, sort, pin) {
    const key = esc(column.key);
    const label = esc(column.label);
    return `
      <div class="th-cell${pin ? ` ${pin.names}` : ''}" data-grid-col="${key}"${pin ? pin.number : ''}>
        ${column.nosort ? `<span class="th-sort still"><span class="lbl">${label}</span></span>` : sortButton(column, sort)}
        <button type="button" class="th-menu" data-grid-menu="${key}" aria-label="${label} column options">${svg('dots')}</button>
        <i class="th-grip" data-grid-grip="${key}" data-tip="Drag to resize"></i>
      </div>`;
  }

  function headingRow(grid, shown, pins) {
    const { lead, headButton } = grid.options;
    const sort = grid.layout.sortBy();
    const first = valueOf(lead);
    const columnsButton = `
      <button type="button" class="gcols" data-grid-cols data-tip="Columns" aria-label="Columns">${svg('columns')}</button>`;
    return `
      <div class="tr th">
        ${first ? `<div class="lead${pins.lead}">${first.head || ''}</div>` : ''}
        ${shown.map((column, place) => headingCell(column, sort, pins.cells[place])).join('')}
        <div class="tr-tail${pins.tail}">${headButton === false ? '' : columnsButton}</div>
      </div>`;
  }

  function cell(column, row, pin) {
    const value = column.cell ? column.cell(row) : column.get(row);
    const isBlank = value == null || value === '';
    const plainCell = isBlank ? BLANK : ell(value);
    return `<div${pin ? ` class="${pin.names}"${pin.number}` : ''}>${column.cell ? value : plainCell}</div>`;
  }

  // on one line: a list has thousands of these and the spaces would all become text nodes
  function rowMaker(grid, shown, pins) {
    const { row: attributes, rowClass } = grid.options;
    const lead = valueOf(grid.options.lead);
    const tail = valueOf(grid.options.tail);

    return (row, index) => {
      const names = `tr${rowClass ? ` ${rowClass(row)}` : ''}`;
      const first = lead ? `<div class="lead${pins.lead}">${lead.cell(row, index)}</div>` : '';
      const cells = shown.map((column, place) => cell(column, row, pins.cells[place])).join('');
      const last = `<div class="tr-tail${pins.tail}">${tail?.cell ? tail.cell(row, index) : ''}</div>`;
      return `<div class="${names}"${attributes ? attributes(row, index) : ''}>${first}${cells}${last}</div>`;
    };
  }

  // rows is what ends up on the page, in that order. a closed group's rows are in it too, so Select all counts them
  function linesOf(entries, page, makeRow) {
    const lines = [];
    const rows = [];
    const headings = []; // of the open groups we're in, drawn once a row of theirs is on this page
    let place = -1;

    for (const entry of entries) {
      if (entry.members) {
        headings.length = entry.depth;
      }
      if (entry.members && !entry.isClosed) {
        headings.push(entry);
        continue;
      }

      place += 1;
      if (place < page.from || place >= page.to) {
        continue;
      }

      for (const heading of headings.filter(({ isDrawn }) => !isDrawn)) {
        lines.push(groupHeading(heading));
        heading.isDrawn = true;
      }
      if (entry.isClosed) {
        lines.push(groupHeading(entry));
        rows.push(...entry.members);
      } else {
        lines.push(makeRow(entry.row, rows.length));
        rows.push(entry.row);
      }
    }
    return { rows, lines };
  }

  // pageOf picks the part to show, a table without a pager shows it all
  function tableParts(grid, list, pageOf = (places) => ({ from: 0, to: places.length })) {
    const shown = grid.layout.shown();
    const pins = pinsOf(grid, shown);
    const entries = entriesOf(grid, sorted(grid, list));
    const places = entries.filter(({ row, isClosed }) => row || isClosed);
    const { rows, lines } = linesOf(entries, pageOf(places, shown), rowMaker(grid, shown, pins));
    return {
      rows,
      headings: headingRow(grid, shown, pins),
      body: lines.join('') || `<div class="empty">${valueOf(grid.options.empty) || 'No items.'}</div>`,
    };
  }

  Object.assign(G, { text, sorted, tableParts });
})();
