// Active Directory's Attribute browser, at #attrs/<place>/<object>: the domain as a tree, and every attribute of what's picked
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, muted } = R;
  const { KIND_ICONS, parentOf, nameOf, isDomain, kindWord } = R.directory;
  const { column, monoCell } = R.directoryParts;

  let account = null; // the answer of /api/ad
  let place = null; // what's listed on the left
  let placeDn = ''; // as it was in the address, '' is the top of the domain
  let object = null;
  let showing = 0; // the latest click wins
  let search = ''; // what's in Find, over the tree
  let searching = 0;
  let searchTimer = null;

  const recent = R.recent('attrs');
  const placeLink = (dn) => `#attrs/${encodeURIComponent(dn)}`;

  // --- the tree ---
  // the folders down to it, without the domain
  function foldersTo(dn) {
    const folders = [];
    for (let at = dn; at && !isDomain(at); at = parentOf(at)) {
      folders.unshift(at);
    }
    return folders;
  }

  function drawPath() {
    const folders = foldersTo(place.dn);
    const domain = (folders.length ? parentOf(folders[0]) : place.dn).split(',').map((part) => part.slice(3)).join('.');
    $('at-crumbs').innerHTML = [
      `<a href="#attrs/">${esc(domain)}</a>`,
      ...folders.map((dn) => `<a href="${placeLink(dn)}">${esc(nameOf(dn))}</a>`),
    ].join('<span>/</span>');
  }

  function itemLink({ dn, kind }, link, name, end = '') {
    return `
      <a href="${link}" data-dn="${esc(dn)}">
        ${svg(KIND_ICONS[kind] || 'folder')}
        <span class="nm">${name}</span>
        ${end}
      </a>`;
  }

  function placeItem(item) {
    if (item.opens) {
      return itemLink(item, placeLink(item.dn), esc(item.name), svg('right'));
    }
    return itemLink(item, `${placeLink(place.dn)}/${encodeURIComponent(item.dn)}`, esc(item.name));
  }

  function drawPlace() {
    drawPath();
    $('at-items').innerHTML = place.items.map(placeItem).join('') || '<p class="side-sub">This container is empty.</p>';
    $('at-more').hidden = !place.more;
  }

  // the list itself stays, scrolled where it was
  function markPicked() {
    for (const link of $('at-items').querySelectorAll('a[data-dn]')) {
      if (link.dataset.dn === object?.dn) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
    }
  }

  // --- find, anything in the domain by name ---
  const isSearch = () => search.length >= 2;

  function foundWords(number) {
    if (!number) {
      return 'No results';
    }
    return `${number >= 60 ? '60 or more' : number} found`;
  }

  function drawFound(found) {
    $('at-crumbs').innerHTML = `<span class="at-found">${foundWords(found.length)}</span>`;
    $('at-items').innerHTML = found.map((item) => {
      const link = ['ou', 'container'].includes(item.kind) ? placeLink(item.dn) : R.attrs.href(item.dn);
      return itemLink(item, link, `${esc(item.name)}<small>${esc(item.where || '')}</small>`);
    }).join('') || '<p class="side-sub">No objects found.</p>';
    $('at-more').hidden = true;
    markPicked();
  }

  const findObjects = (text) => R.get(`/api/ad/object/find?q=${encodeURIComponent(text)}`);

  async function find() {
    searching += 1;
    const mine = searching;
    try {
      const found = await findObjects(search);
      if (mine === searching) {
        say('at-problem', '');
        drawFound(found);
      }
    } catch (error) {
      if (mine === searching) {
        say('at-problem', error.message);
      }
    }
  }

  $('at-obj').addEventListener('input', () => {
    clearTimeout(searchTimer);
    search = $('at-obj').value.trim();
    if (isSearch()) {
      searchTimer = setTimeout(find, 250);
      return;
    }

    searching += 1; // an answer still on its way is too late
    if (place) {
      say('at-problem', '');
      drawPlace();
      markPicked();
    }
  });

  // --- the picked object ---
  function valueCell({ set, hidden, values }) {
    return set ? R.ell(values.join(', '), hidden ? 'muted' : '') : muted('Not set');
  }

  function menuButton({ name }) {
    return `
      <button type="button" class="at-more" data-attr-menu="${esc(name)}" data-tip="More" aria-label="More for ${esc(name)}">
        ${svg('dots')}
      </button>`;
  }

  const grid = R.grid({
    el: $('at-table'),
    key: 'attrs',
    cols: [
      column('name', 'Attribute', 220, ({ name }) => name, { fixed: true, cell: ({ name }) => monoCell(name) }),
      column('value', 'Value', 420, ({ values }) => values.join(' '), { on: true, cell: valueCell }),
      column('type', 'Type', 150, ({ type }) => type, { on: true, cell: ({ type }) => R.ell(type, 'ty') }),
      column('count', 'Values', 80, ({ values }) => values.length, { on: true }),
    ],
    tail: { w: 30, cell: menuButton },
    row: ({ name }) => ` data-attr="${esc(name)}"`,
    rowClass: ({ set }) => (set ? '' : 'unset'),
    empty: () => ($('at-find').value.trim() ? 'No matching attributes.' : 'No attributes have a value.'),
    redraw: drawObject,
  });

  function drawObject() {
    const isShown = object !== null;
    $('at-find-row').hidden = !isShown;
    $('at-tools').hidden = !isShown;
    if (!isShown) {
      $('at-line').textContent = '';
      return;
    }

    const { name, attributes } = object;
    const text = $('at-find').value.trim().toLowerCase();
    const isMatch = (attribute) => [attribute.name, ...attribute.values].some((part) => part.toLowerCase().includes(text));
    const reason = R.attrs.locked(object);
    const withValue = attributes.filter((attribute) => attribute.set);
    const totals = `${attributes.length} attributes, ${withValue.length} with a value`;
    $('at-title').textContent = name;
    $('at-line').textContent = reason ? `${totals}. Read-only: ${reason}` : totals;
    grid.draw(($('at-empty').checked ? withValue : attributes).filter(isMatch));
  }

  const shown = {
    get: () => object,
    set: (changed) => {
      object = changed;
    },
    draw: drawObject,
  };

  $('at-table').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-attr-menu]');
    if (button) {
      const area = button.getBoundingClientRect();
      R.attrs.menu(button.dataset.attrMenu, area.right - 220, area.bottom + 6, shown);
    }
  });
  $('at-table').addEventListener('contextmenu', (event) => {
    const row = event.target.closest('.tr[data-attr]');
    if (row) {
      event.preventDefault();
      R.attrs.menu(row.dataset.attr, event.clientX, event.clientY, shown);
    }
  });
  $('at-find').addEventListener('input', drawObject);
  $('at-empty').addEventListener('change', drawObject);
  $('at-copy-dn').addEventListener('click', () => R.copyText(object.dn, 'the distinguished name'));
  $('at-export').addEventListener('click', () => R.attrs.export(object));

  // --- reading ---
  function fromAddress(text) {
    try {
      return decodeURIComponent(text || '');
    } catch {
      // somebody typed in the address bar
      return '';
    }
  }

  function showLoading() {
    if (!place) {
      $('at-title').textContent = 'Loading…';
      $('at-crumbs').innerHTML = '<i class="sk sk-text"></i>';
      R.skeleton($('at-items'), 'rows', 6);
    }
    R.skeleton($('at-table'), 'rows', 8);
  }

  function showFailed(error) {
    account = null;
    object = null;
    drawObject();
    $('at-lib').hidden = false;
    $('at-title').textContent = 'Could not load the object';
    R.skeleton($('at-items'), '');
    R.skeleton($('at-table'), '');
    if ($('at-crumbs').querySelector('.sk')) {
      $('at-crumbs').textContent = '';
    }
    say('at-problem', error.message);
  }

  async function show() {
    const [, , [placePart, objectPart]] = R.where();
    const wantedPlace = fromAddress(placePart);
    const wantedObject = fromAddress(objectPart) || wantedPlace;
    showing += 1;
    const mine = showing;
    say('at-problem', '');
    $('at-setup').hidden = true;
    showLoading();

    try {
      if (!account?.state) {
        account = await R.directory.readInfo();
      }
      if (mine !== showing) {
        return;
      }
      $('at-lib').hidden = !account.state;
      if (!account.state) {
        R.serviceAccount.showCard($('at-setup'), account);
        return;
      }

      const isSamePlace = place && placeDn === wantedPlace;
      const newPlace = isSamePlace ? place : await R.get(`/api/ad/browse${wantedPlace ? `?dn=${encodeURIComponent(wantedPlace)}` : ''}`);
      const newObject = await R.get(`/api/ad/object?dn=${encodeURIComponent(wantedObject || newPlace.dn)}`);
      if (mine !== showing) {
        return;
      }

      place = newPlace;
      placeDn = wantedPlace;
      object = newObject;
      if (wantedPlace) {
        const { dn, kind, name } = object;
        recent.add({ id: dn, kind, name, where: foldersTo(parentOf(dn)).map(nameOf).join('/') });
      }
      // what was found stays while there's something in Find
      if (!isSamePlace && !isSearch()) {
        drawPlace();
      }
      markPicked();
      drawObject();
    } catch (error) {
      if (mine === showing) {
        showFailed(error);
      }
    }
  }

  document.addEventListener('rabbidlab:show', ({ detail: [page] }) => {
    if (page === 'attrs') {
      show();
    } else {
      // it's read again when they come back
      place = null;
      showing += 1;
    }
  });
  document.addEventListener('rabbidlab:ad', () => {
    account = null;
    place = null;
    if (R.where()[0] === 'attrs') {
      show();
    }
  });

  // --- on Overview ---
  R.homePart('attrs', {
    group: 'Directory',
    page: 'Active Directory',
    title: 'Attribute browser',
    icon: 'columns',
    about: 'Look up the attributes of an object',
    can: () => R.has('ad.view') && !R.me()?.adScoped,
    open: ['Attribute browser', '#attrs'],
    cols: ['Object', 'Type', 'Where'],
    find: 'Name of an object',
    none: 'The objects you open are listed here.',
    now: () => recent.list(),
    search: async (text) => (await findObjects(text)).map(({ dn, kind, name, where }) => ({ id: dn, kind, name, where })),
    rows: (objects) => objects.map(({ id, name, kind, where }) => ({ id, name, v: [kindWord(kind), where] })),
    side: ({ v }) => [v.filter(Boolean).join(', ')],
    go: (dn) => {
      location.hash = R.attrs.href(dn);
    },
  });
})();
