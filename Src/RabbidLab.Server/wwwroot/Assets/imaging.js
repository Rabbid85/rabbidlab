// Imaging: what its pages share, and which list down the left is open
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, get, panel } = R;

  const LISTS = ['setups', 'computers', 'images', 'boot'];
  const GB = 2 ** 30;
  const MB = 2 ** 20;

  const I = {
    // the setups with their blocks, and what this person may put in one
    data: null,
    catalog: null,
    // null on a setup's own page
    list: null,
    canManage: () => has('jobs.manage'),
    canSee: () => has('jobs.view') || has('jobs.manage'),
  };
  R.imaging = I;

  I.load = async () => {
    I.data = await get('/api/imaging');
  };

  I.loadCatalog = async () => {
    I.catalog = await get('/api/jobs/catalog');
  };

  I.findBlock = (id) => I.data?.blocks.find((block) => block.id === id);
  I.findSetup = (id) => I.data?.setups.find((setup) => setup.id === id);
  I.imageOf = (setup) => I.data?.images.find((image) => image.id === setup.image);

  // --- words and pieces ---
  I.megabytes = (bytes) => `${Math.round(bytes / MB).toLocaleString()} MB`;
  I.sizeText = (bytes) => (bytes >= 1e9 ? `${(bytes / GB).toFixed(1)} GB` : `${Math.max(1, Math.round(bytes / MB))} MB`);
  I.memoryText = (bytes) => `${Math.round(bytes / GB)} GB`;

  I.stateMark = ([tone, text], hint = '') => {
    const tip = hint ? ` data-tip="${esc(hint)}"` : '';
    return `<span class="state ${tone}"${tip}>${esc(text)}</span>`;
  };

  I.factList = (facts) => {
    const rows = facts.map(([label, value]) => `
      <div>
        <dt>${label}</dt>
        <dd>${esc(value)}</dd>
      </div>`);
    return `<dl class="im-facts">${rows.join('')}</dl>`;
  };

  // --- the side panel ---
  let drawn = '';

  function markOpenRow(table, owner) {
    table.querySelectorAll('[data-row]').forEach((row) => {
      row.classList.toggle('dw-on', panel.shows(owner, row.dataset.row));
    });
  }

  I.openPanel = (table, owner, id, html) => {
    drawn = html;
    panel.body.innerHTML = html;
    panel.open(owner, id);
    markOpenRow(table, owner);
  };

  // it's being read, so nothing moves unless something changed
  I.redrawPanel = (html) => {
    if (html === drawn) {
      return;
    }
    const scroll = panel.body.scrollTop;
    drawn = html;
    panel.body.innerHTML = html;
    panel.body.scrollTop = scroll;
  };

  I.rowClass = (owner) => (row) => (panel.shows(owner, row.id) ? 'dw-on' : '');

  // clicking the row that's open closes it
  I.toggle = (owner, find, open) => (id) => {
    const row = find(id);
    if (panel.shows(owner, id)) {
      panel.close();
    } else if (row) {
      open(row);
    }
  };

  // --- the lists down the left ---
  function showList() {
    for (const list of LISTS) {
      $(`im-${list}`).hidden = list !== I.list;
      const link = document.querySelector(`#im-nav [data-im-list="${list}"]`);
      if (list === I.list) {
        link.setAttribute('aria-current', 'page');
      } else {
        link.removeAttribute('aria-current');
      }
    }
  }

  document.addEventListener('rabbidlab:show', ({ detail: [page, , rest] }) => {
    const wanted = rest?.[0] || 'setups';
    I.list = page === 'imaging' && LISTS.includes(wanted) ? wanted : null;
    if (I.list) {
      showList();
    }
  });
})();
