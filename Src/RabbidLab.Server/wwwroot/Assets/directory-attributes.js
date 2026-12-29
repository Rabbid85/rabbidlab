// the Attributes tab: everything AD has on one object. The Attribute browser is directory.js
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, muted } = R;
  const { directory } = R;

  let object = null; // the answer of /api/ad/object, or { problem }
  let objectDn = '';
  let search = '';
  let showsEmpty = false;

  function read(dn) {
    objectDn = dn;
    object = null;
    R.get(`/api/ad/object?dn=${encodeURIComponent(dn)}`)
      .catch((error) => ({ problem: error.message }))
      .then((answer) => {
        // another row can be open by now
        if (objectDn === dn) {
          object = answer;
          R.directoryPanel.draw();
        }
      });
  }

  // read as the panel opens, for the number on the tab
  function count(row) {
    if (objectDn !== row.dn) {
      read(row.dn);
    }
    return object?.attributes ? object.attributes.filter((attribute) => attribute.set).length : null;
  }

  function pane(row) {
    if (!object) {
      return R.section('Attributes', '<div data-skel="rows:6"></div>');
    }
    if (object.problem) {
      return R.section('Attributes', `<p class="hint problem">${esc(object.problem)}</p>`);
    }

    const locked = R.attrs.locked(object);
    const buttons = `
      <span class="dw-sec-do">
        <button type="button" class="small" data-dwa-export>${svg('download')}Export</button>
        <button type="button" class="small" data-dwa-open>${svg('list')}Attribute browser</button>
      </span>`;
    return R.section(`Attributes <small>${count(row)} of ${object.attributes.length} set</small>`, `
      ${locked ? `<p class="dw-how">Read-only: ${esc(locked)}</p>` : ''}
      <div class="dwa-bar">
        <label class="side-find">
          ${svg('search')}
          <input type="search" id="dwa-find" placeholder="Search attributes and values" aria-label="Search attributes and values"
            autocomplete="off" spellcheck="false" value="${esc(search)}">
        </label>
        <label class="dwa-all"><input type="checkbox" id="dwa-all"${showsEmpty ? ' checked' : ''}>Show empty</label>
      </div>
      <div class="table attrs" id="dwa-table"></div>`, buttons);
  }

  // --- the table ---
  function valueCell(attribute) {
    if (!attribute.set) {
      return muted('Not set');
    }
    const look = attribute.hidden ? ' muted' : '';
    return `<span class="ell${look}" title="${esc(attribute.values.join('\n'))}">${esc(attribute.values.join(', '))}</span>`;
  }

  const cols = [
    {
      key: 'name',
      label: 'Attribute',
      w: 190,
      fixed: true,
      get: (attribute) => attribute.name,
      cell: (attribute) => `<span class="mono ell">${esc(attribute.name)}</span>`,
    },
    { key: 'value', label: 'Value', w: 300, on: true, get: (attribute) => attribute.values.join(' '), cell: valueCell },
    {
      key: 'type',
      label: 'Type',
      w: 130,
      get: (attribute) => attribute.type,
      cell: (attribute) => `<span class="ty ell">${esc(attribute.type)}</span>`,
    },
  ];

  function menuButton(attribute) {
    const name = esc(attribute.name);
    return `
      <button type="button" class="at-more dwa-more" data-dwa-menu="${name}" data-tip="More" aria-label="More for ${name}">
        ${svg('dots')}
      </button>`;
  }

  function drawTable() {
    const table = $('dwa-table');
    if (!table) {
      return;
    }

    const text = search.trim().toLowerCase();
    const isFound = ({ name, values }) => [name, ...values].some((part) => part.toLowerCase().includes(text));
    R.grid({
      el: table,
      key: 'dw-attrs',
      headButton: true,
      sort: { key: 'name', dir: 1 },
      redraw: drawTable,
      empty: text ? 'No matching attributes.' : 'No attributes have a value.',
      cols,
      tail: { w: 30, cell: menuButton },
      row: (attribute) => ` data-dwa="${esc(attribute.name)}"`,
      rowClass: (attribute) => (attribute.set ? '' : 'unset'),
    }).draw(object.attributes.filter((attribute) => (showsEmpty || attribute.set) && isFound(attribute)));
  }

  // --- a row's menu, which directory.js has: Copy, Edit and Clear ---
  function openMenu(name, x, y, page, row) {
    R.attrs.menu(name, x, y, {
      get: () => object,
      set: (changed) => {
        object = changed;
      },
      // the other tabs and the list show the change too
      draw: async () => {
        drawTable();
        try {
          await R.directoryChanges.readAgain(page, row);
        } catch {
          // the table already shows it
        }
        directory.draw();
        R.directoryPanel.draw();
      },
    });
  }

  function click(event, page, row) {
    const menu = event.target.closest('[data-dwa-menu]');
    if (menu) {
      const area = menu.getBoundingClientRect();
      openMenu(menu.dataset.dwaMenu, area.right - 220, area.bottom + 6, page, row);
    } else if (event.target.closest('[data-dwa-export]')) {
      R.attrs.export(object);
    } else if (event.target.closest('[data-dwa-open]')) {
      location.hash = R.attrs.href(row.dn);
    }
  }

  R.panel.el.addEventListener('contextmenu', (event) => {
    const line = R.panel.is('ad') && event.target.closest('.tr[data-dwa]');
    if (line) {
      const { page, row } = R.directoryPanel.current();
      event.preventDefault();
      openMenu(line.dataset.dwa, event.clientX, event.clientY, page, row);
    }
  });

  // only the table is drawn again, or the box would lose the keyboard
  R.panel.el.addEventListener('input', ({ target }) => {
    if (target.id === 'dwa-find') {
      search = target.value;
      drawTable();
    } else if (target.id === 'dwa-all') {
      showsEmpty = target.checked;
      drawTable();
    }
  });

  function forget() {
    objectDn = '';
  }

  R.directoryAttributes = { count, pane, drawTable, click, forget };
})();
