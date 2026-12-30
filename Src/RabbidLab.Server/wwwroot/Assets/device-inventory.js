// A computer's Software and Updates tabs, from the inventory its client sent.
(() => {
  const R = window.RabbidLab;
  const { esc, none, panel, section, svg, when } = R;
  const D = R.devices;
  const UPDATE_STATES = {
    missing: ['waiting', 'Missing'],
    definition: ['offline', 'Definitions'],
    installed: ['online', 'Installed'],
    failed: ['bad', 'Failed'],
    cancelled: ['offline', 'Cancelled'],
    pending: ['waiting', 'Pending'],
  };

  // null when Windows Update hasn't said yet. antivirus definitions come out every day, they don't count
  function missingUpdates(inventory) {
    return inventory?.missingChecked ? inventory.missing.filter((update) => !update.definition).length : null;
  }

  // 2026-11-08 as the client sends it is that day here too, a full time is the day it was here
  function dayText(text) {
    if (/^\d{4}-\d\d-\d\d$/.test(text || '')) {
      return R.day(`${text}T00:00:00`);
    }
    return /^\d{4}-\d\d-\d\dT/.test(text || '') ? R.day(text) : text || '';
  }

  function dayCell(text) {
    return `<span class="muted">${esc(dayText(text) || '-')}</span>`;
  }

  function softwareHtml({ answer, find }) {
    const { software } = answer.inventory;
    const table = `
      <label class="side-find seat-find">
        ${svg('search')}
        <input type="search" id="seat-sw-find" placeholder="Find software" aria-label="Find software"
          autocomplete="off" spellcheck="false" value="${esc(find)}">
      </label>
      <div class="table" id="seat-sw"></div>`;
    return section(`Installed software <small>${software.length}</small>`, software.length ? table : none('No software found.'));
  }

  function checkedHtml(inventory) {
    if (!inventory.missingChecked) {
      return none('Windows Update has not reported on this computer yet. Updates are checked once a day.');
    }
    return `
      <p class="dw-how">
        Last checked ${esc(when(inventory.missingChecked))}.
        Updates are checked once a day, or on demand with Actions &gt; Check for updates.
        Antivirus definitions are listed but not counted.
      </p>`;
  }

  function updatesHtml({ answer }) {
    const { inventory } = answer;
    const missing = missingUpdates(inventory);
    const hasOnlyNumbers = !inventory.history && inventory.updates.length;
    const note = 'Update names appear with client 1.1.203 or later. Earlier clients report KB numbers only.';
    return section(`Windows updates <small>${missing === null ? '' : `${missing} missing`}</small>`, `
      ${checkedHtml(inventory)}
      ${hasOnlyNumbers ? `<p class="dw-how">${note}</p>` : ''}
      <div class="table" id="seat-upd"></div>`);
  }

  function inventoryHtml(open) {
    const isSoftware = open.tab === 'software';
    if (!open.answer?.inventory) {
      return section(isSoftware ? 'Installed software' : 'Windows updates', D.waitingHtml(open));
    }
    return isSoftware ? softwareHtml(open) : updatesHtml(open);
  }

  const SOFTWARE_COLUMNS = [
    { key: 'name', label: 'Name', w: 180, fixed: true, get: (item) => item.name },
    { key: 'version', label: 'Version', w: 95, on: true, get: (item) => item.version || '' },
    { key: 'publisher', label: 'Publisher', w: 130, on: true, get: (item) => item.publisher || '' },
    {
      key: 'installed',
      label: 'Installed',
      w: 95,
      get: (item) => item.installed || '',
      text: (item) => item.installed || '',
      cell: (item) => dayCell(item.installed),
    },
  ];

  let shown = null;

  function drawSoftware() {
    const text = shown.find.trim().toLowerCase();
    const isFound = (item) => `${item.name} ${item.publisher || ''}`.toLowerCase().includes(text);
    R.grid({
      el: panel.body.querySelector('#seat-sw'),
      key: 'seat-software',
      cols: SOFTWARE_COLUMNS,
      headButton: true,
      sort: { key: 'name', dir: 1 },
      redraw: drawSoftware,
      empty: 'No matching software.',
    }).draw(shown.answer.inventory.software.filter(isFound));
  }

  function stateOf(update) {
    return UPDATE_STATES[update.state] || ['offline', update.state];
  }

  const UPDATE_COLUMNS = [
    { key: 'title', label: 'Update', w: 245, fixed: true, get: (update) => update.title },
    {
      key: 'state',
      label: 'State',
      w: 85,
      on: true,
      get: (update) => stateOf(update)[1],
      cell: (update) => `<span class="state ${stateOf(update)[0]}">${esc(stateOf(update)[1])}</span>`,
    },
    {
      key: 'date',
      label: 'Date',
      w: 90,
      on: true,
      // the missing ones have no date and stand with the newest
      get: (update) => (['missing', 'definition'].includes(update.state) ? '9999' : update.date || ''),
      text: (update) => update.date || '',
      cell: (update) => dayCell(update.date),
    },
    { key: 'kb', label: 'KB', w: 90, get: (update) => update.kb || '' },
  ];

  function missingRow(update) {
    return { title: update.title || update.kb, kb: update.kb, state: update.definition ? 'definition' : 'missing', date: null };
  }

  // clients before 1.1.203 only send the numbers
  function installedRows({ history, updates }) {
    if (history) {
      return history.map(({ title, kb, result, date }) => ({ title, kb, state: result, date }));
    }
    return updates.map(({ kind, kb, installed }) => ({
      title: [kind, kb].filter(Boolean).join(' '),
      kb,
      state: 'installed',
      date: installed,
    }));
  }

  function drawUpdates() {
    const { inventory } = shown.answer;
    const missing = inventory.missingChecked ? inventory.missing.map(missingRow) : [];
    R.grid({
      el: panel.body.querySelector('#seat-upd'),
      key: 'seat-updates',
      cols: UPDATE_COLUMNS,
      headButton: true,
      sort: { key: 'date', dir: -1 },
      redraw: drawUpdates,
      empty: 'No updates found.',
    }).draw([...missing, ...installedRows(inventory)]);
  }

  // the tables of the tab that was just drawn
  function drawInventory(open) {
    shown = open;
    if (panel.body.querySelector('#seat-sw')) {
      drawSoftware();
    }
    if (panel.body.querySelector('#seat-upd')) {
      drawUpdates();
    }
  }

  panel.body.addEventListener('input', (event) => {
    if (event.target.id === 'seat-sw-find') {
      shown.find = event.target.value;
      drawSoftware();
    }
  });

  Object.assign(D, { missingUpdates, inventoryHtml, drawInventory });
})();
