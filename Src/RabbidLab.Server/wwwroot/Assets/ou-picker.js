// Pick an OU, opened by Browse next to an OU list. The list's own options are what you pick from.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, sameText, ouTree } = R;
  const { nameOf, parentOf, isDomain } = R.directory;

  const LEADS = {
    'dset-scope': 'The service account gets Full Control over users, groups and computers in this OU.',
    'new-ou': 'Select the OU for the new user.',
    'grp-ou': 'Select the OU for the new group.',
    'pcnew-ou': 'Select the OU for the new computer account.',
    'adset-ou': 'Default OU for new users.',
    'adset-gou': 'Default OU for new groups.',
    'adset-cou': 'Default OU for new computers.',
    'adset-lou': 'OU for offboarded users.',
    'role-scope-add': 'An OU in the role scope. Child OUs are included.',
  };
  // icon, one, many
  const KINDS = {
    user: ['user', 'user', 'users'],
    group: ['users', 'group', 'groups'],
    computer: ['laptop', 'computer', 'computers'],
    ou: ['folder', 'OU', 'OUs'],
    container: ['folder', 'container', 'containers'],
    other: ['folder', 'other object', 'other objects'],
  };

  const dialog = $('oupick-dialog');
  const list = $('oupick-list');
  const find = $('oupick-find');
  const contents = new Map(); // by lowercase dn: { isLoading }, { problem } or { items, more }

  let select = null;
  let selected = '';
  let ous = [];
  let wholeDomain = null;
  let domainName = '';

  // --- the list on the left ---
  function foundHtml(text) {
    const found = ous.filter((ou) => ou.path.toLowerCase().includes(text));
    const rows = found.map((ou) => {
      const above = ou.path.split(' / ').slice(0, -1).join(' / ');
      return ouTree.row(ou, selected, svg('folder'), ou.name, above);
    });
    return `
      <p class="rail-label">${found.length ? `${found.length} found` : 'No OUs found'}</p>
      ${rows.join('')}`;
  }

  function treeHtml() {
    return `
      <p class="rail-label">${esc(domainName)}</p>
      ${wholeDomain ? ouTree.row(wholeDomain, selected, svg('globe'), 'Entire domain') : ''}
      ${ouTree.html(ous, selected)}`;
  }

  function drawList() {
    if (!ous.length && !wholeDomain) {
      list.innerHTML = '<p class="ds-empty oupick-none">No OUs available.</p>';
      return;
    }

    const text = find.value.trim().toLowerCase();
    list.innerHTML = text ? foundHtml(text) : treeHtml();
  }

  // --- the selected OU on the right ---
  function askContents(dn) {
    // no account to read with during its own setup, so the sign-in typed there is used
    if (select.id.startsWith('dset-')) {
      return R.send('/api/ad/look/browse', { ...R.serviceAccount.signIn(), dn });
    }
    return R.get(`/api/ad/browse?dn=${encodeURIComponent(dn)}`);
  }

  async function readContents(dn) {
    const key = dn.toLowerCase();
    contents.set(key, { isLoading: true });

    try {
      const { items, more } = await askContents(dn);
      contents.set(key, { items, more });
    } catch (error) {
      contents.set(key, { problem: error.message });
    }

    if (dialog.open && sameText(selected, dn)) {
      drawPage();
    }
  }

  function countWords({ items, more }) {
    const words = [];
    for (const [kind, [, one, many]] of Object.entries(KINDS)) {
      const amount = items.filter((item) => item.kind === kind).length;
      if (amount) {
        words.push(`${amount}${more ? '+' : ''} ${amount === 1 ? one : many}`);
      }
    }
    return R.listed(words) || 'Empty';
  }

  function itemHtml(item) {
    const [icon] = KINDS[item.kind] || KINDS.other;
    return `
      <div class="op-item" title="${esc(item.dn)}">
        ${svg(icon)}
        <b>${esc(item.name)}</b>
        ${item.description ? `<small>${esc(item.description)}</small>` : ''}
      </div>`;
  }

  function contentsHtml(dn) {
    const key = dn.toLowerCase();
    if (!contents.has(key)) {
      readContents(dn);
    }

    const read = contents.get(key);
    if (read.isLoading) {
      return `<div class="op-items">${'<i class="sk op-sk"></i>'.repeat(5)}</div>`;
    }
    if (read.problem) {
      return `<p class="hint problem">${esc(read.problem)}</p>`;
    }
    return `
      <p class="op-count">${esc(countWords(read))}</p>
      ${read.items.length ? `<div class="op-items">${read.items.map(itemHtml).join('')}</div>` : ''}`;
  }

  function pageHead(title, about) {
    return `
      <header class="sub-head">
        <h2>${esc(title)}</h2>
        <p>${esc(about)}</p>
      </header>`;
  }

  function drawPage() {
    const isWhole = !!wholeDomain && sameText(wholeDomain.dn, selected);
    const ou = isWhole ? wholeDomain : ous.find((one) => sameText(one.dn, selected));
    $('oupick-use').disabled = !ou || !!ou.fixed;

    if (!ou) {
      $('oupick-page').innerHTML = pageHead('Select an OU', 'Select an OU on the left, or search by name.');
      return;
    }

    const head = isWhole ? pageHead(domainName, 'Entire domain') : pageHead(ou.name, `${domainName} / ${ou.path}`);
    const fixed = ou.fixed ? `<p class="op-fixed">${svg('lock')}<span>${esc(ou.fixed)}</span></p>` : '';
    $('oupick-page').innerHTML = `
      ${head}
      ${fixed}
      <h3 class="op-h">Contents</h3>
      ${contentsHtml(ou.dn)}
      <div class="ds-row op-dn">
        <div class="ds-l">
          <b>Distinguished name</b>
          <span class="ds-code">${esc(ou.dn)}</span>
        </div>
      </div>`;
  }

  function draw() {
    drawList();
    drawPage();
  }

  // --- opening and picking ---
  function readOption(option) {
    return {
      dn: option.value,
      path: option.textContent,
      name: nameOf(option.value),
      parent: parentOf(option.value),
      fixed: option.dataset.fixed || '',
    };
  }

  function nameDomain(dn) {
    const parts = dn.split(/(?<!\\),/).filter(isDomain);
    return parts.map((part) => part.slice(3)).join('.');
  }

  function open(ouSelect, lead) {
    // "Not set" and the like have no dn
    const places = [...ouSelect.options].filter((option) => option.value.includes('=')).map(readOption);
    select = ouSelect;
    selected = ouSelect.value;
    wholeDomain = places.find((place) => isDomain(place.dn)) || null;
    ous = places.filter((place) => !isDomain(place.dn));
    domainName = nameDomain(places[0]?.dn || '');
    contents.clear();

    $('oupick-lead').textContent = lead || LEADS[select.id] || select.dataset.ouLead || '';
    find.value = '';
    draw();

    dialog.showModal();
    list.querySelector('[aria-current]')?.scrollIntoView({ block: 'nearest' });
    find.focus();
  }

  function choose() {
    const option = [...select.options].find((one) => sameText(one.value, selected));
    if (!option || $('oupick-use').disabled) {
      return;
    }

    dialog.close();
    // Move takes the same OU again, the rest only a new one
    if (select.value !== option.value || select.dataset.always !== undefined) {
      select.value = option.value;
      select.dispatchEvent(new Event('change', { bubbles: true }));
    }
  }

  function selectRow(event) {
    const row = event.target.closest('[data-ou]');
    if (!row) {
      return false;
    }

    selected = row.dataset.ou;
    find.value = '';
    draw();
    list.querySelector('[aria-current]')?.focus();
    return true;
  }

  document.addEventListener('click', (event) => {
    const button = event.target.closest('[data-browse-ou]');
    if (button) {
      open($(button.dataset.browseOu));
    }
  });

  list.addEventListener('click', selectRow);
  list.addEventListener('dblclick', (event) => {
    if (selectRow(event)) {
      choose();
    }
  });
  list.addEventListener('keydown', (event) => {
    if (event.key !== 'Enter' && event.key !== ' ') {
      return;
    }

    event.preventDefault();
    const row = event.target.closest('[data-ou]');
    if (event.key === 'Enter' && row && sameText(row.dataset.ou, selected)) {
      choose();
    } else {
      selectRow(event);
    }
  });

  find.addEventListener('input', drawList);
  $('oupick-use').addEventListener('click', choose);
  $('oupick-cancel').addEventListener('click', () => dialog.close());
  $('oupick-x').addEventListener('click', () => dialog.close());

  R.ouPicker = { open };
})();
