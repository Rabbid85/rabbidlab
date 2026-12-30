// A computer in the side panel: its name and what can be done with it, its tabs, and its inventory once the server sent it.
(() => {
  const R = window.RabbidLab;
  const { esc, get, has, panel, sure, svg } = R;
  const D = R.devices;

  // the computer it shows, the open tab, its inventory once it's read and its uninstall code once somebody asked for it
  let open = null;
  let drawn = { html: '', head: null };

  function isShown(mine) {
    return mine === open && panel.shows('seats', mine.computer.id);
  }

  function newest(id) {
    return D.rows().find((computer) => computer.id === id);
  }

  function markRow() {
    for (const row of document.querySelectorAll('#page-seats [data-client]')) {
      row.classList.toggle('dw-on', panel.shows('seats', row.dataset.client));
    }
  }

  function button(act, look, icon, label) {
    return `<button type="button" class="small${look}" data-seat-do="${act}">${svg(icon)}${label}</button>`;
  }

  // letting it in, then what every computer has under Actions
  function buttonsHtml(computer) {
    const state = D.stateOf(computer);
    return [
      state === 'waiting' && has('seats.approve') && button('approve', ' primary', 'check', 'Approve'),
      state === 'waiting' && has('seats.reject') && button('reject', '', 'x', 'Reject…'),
      state === 'rejected' && has('seats.reject') && button('allow', '', 'refresh', 'Allow again'),
      D.hooks.seatBar(computer),
    ].filter(Boolean).join('');
  }

  // a grey pill while it's read, so the row of tabs never moves
  function tabCount(count) {
    if (count === '') {
      return '';
    }
    if (count === null) {
      return ' <small class="tab-wait" aria-hidden="true"><i class="sk"></i></small>';
    }
    return ` <small${count === 0 || count === '–' ? ' class="zero"' : ''}>${count}</small>`;
  }

  function inventoryTabs({ answer }) {
    if (!answer) {
      return [['software', 'Software', null], ['updates', 'Updates', null]];
    }
    const { inventory } = answer;
    return [
      ['software', 'Software', inventory ? inventory.software.length : '–'],
      ['updates', 'Updates', D.missingUpdates(inventory) ?? '–'],
    ];
  }

  function tabsHtml() {
    const { computer, tab } = open;
    if (D.stateOf(computer) === 'waiting') {
      return '';
    }

    const tabs = [
      ['summary', 'Summary', ''],
      ...(computer.server ? [] : inventoryTabs(open)),
      ...D.hooks.seatTabs(computer),
    ];
    const links = tabs.map(([key, label, count]) => {
      const current = key === tab ? ' aria-current="true"' : '';
      return `<a role="tab" data-seat-tab="${key}"${current}>${label}${tabCount(count)}</a>`;
    });
    return `<div class="tabs2 dw-tabs" role="tablist">${links.join('')}</div>`;
  }

  function stateHtml(computer) {
    return computer.server ? `<span class="state ${D.stateOf(computer)}">This server</span>` : D.stateHtml(computer);
  }

  function updatesText(missing) {
    return missing ? `<span class="state waiting">${missing} missing</span>` : '<span class="state">Up to date</span>';
  }

  // what people look for first, right under its name
  function firstFacts() {
    const { computer, answer } = open;
    const system = ['Operating system', esc(computer.os || 'Unknown')];
    if (computer.server) {
      return [['State', stateHtml(computer)], system];
    }

    const group = D.groupName(computer);
    const missing = D.missingUpdates(answer?.inventory);
    return [
      ['State', stateHtml(computer)],
      ['Signed in', computer.user ? esc(computer.user) : R.muted('None')],
      system,
      group && ['Group', esc(group)],
      missing !== null && ['Updates', updatesText(missing)],
      ['Last seen', esc(R.shortAgo(computer.lastSeen))],
    ].filter(Boolean);
  }

  // another script's tab, or null
  function addedPane() {
    return D.stateOf(open.computer) === 'waiting' ? null : D.hooks.seatPane(open.computer, open.tab);
  }

  function ownPane() {
    const isWaiting = D.stateOf(open.computer) === 'waiting';
    return isWaiting || open.tab === 'summary' ? D.summaryHtml(open) : D.inventoryHtml(open);
  }

  function panelHtml() {
    const { computer, answer } = open;
    const model = [answer?.inventory?.manufacturer, answer?.inventory?.model].filter(Boolean).join(' ');
    const buttons = buttonsHtml(computer);
    return `
      <div class="dw-head">
        <span class="pic dw-pic">${svg(computer.server ? 'server' : 'monitor')}</span>
        <div class="dw-name">
          <h2 id="dw-title">${esc(computer.computer)}</h2>
          ${model ? `<p>${esc(model)}</p>` : ''}
        </div>
        ${buttons ? `<div class="dw-do">${buttons}</div>` : ''}
        ${R.closeX}
      </div>
      ${R.strip(firstFacts())}
      ${D.hooks.seatNote(computer)}
      ${tabsHtml()}
      ${addedPane() ?? ownPane()}`;
  }

  function draw(isLive = false) {
    const html = panelHtml();
    // read again with nothing new, the panel stays as it is
    if (isLive && html === drawn.html && panel.body.contains(drawn.head)) {
      return;
    }

    panel.body.innerHTML = html;
    drawn = { html, head: panel.body.querySelector('.dw-head') };
    for (const place of panel.body.querySelectorAll('[data-seat-skel]')) {
      R.skeleton(place, 'rows', 3);
    }
    D.drawInventory(open);
  }

  async function readInventory(mine) {
    const { computer } = mine;
    mine.sentAt = computer.inventory?.received;
    const answer = await get(`/api/clients/${encodeURIComponent(computer.id)}/inventory`)
      .catch((error) => ({ inventory: null, error: error.message }));

    // what was read before is still better than an error
    if (mine !== open || (answer.error && mine.answer)) {
      return;
    }

    mine.answer = answer;
    D.hooks.seatInventory(computer, answer);
    if (isShown(mine)) {
      draw();
    }
  }

  function show(computer) {
    if (open?.computer.id !== computer.id) {
      open = { computer, tab: 'summary', answer: null, sentAt: '', code: null, find: '' };
    }
    open.computer = computer;
    draw();
    panel.open('seats', computer.id);
    markRow();
    D.hooks.seatOpened(computer);
    if (!computer.server) {
      readInventory(open);
    }
  }

  function openTab(tab) {
    open.tab = tab;
    draw();
  }

  // the list was read again: the open computer as it is now, or nothing when it's gone
  function drawPanel(isLive = false) {
    if (!panel.is('seats')) {
      return;
    }

    const computer = newest(panel.key);
    if (!computer) {
      panel.close();
      return;
    }

    open.computer = computer;
    draw(isLive);
    markRow();
    if (!computer.server && computer.inventory?.received !== open.sentAt) {
      readInventory(open);
    }
  }

  async function setRemoval(mine, body) {
    const answer = await D.change(mine.computer, 'removal', body);
    // read again meanwhile, it's another object by now
    const computer = newest(mine.computer.id);
    if (answer && computer) {
      Object.assign(computer, answer);
    }
    D.draw();
  }

  function askUninstall(mine) {
    const lead = 'The client is uninstalled from the computer within a minute.';
    sure(`Uninstall the client on ${mine.computer.computer}?`, lead, 'Uninstall', () => setRemoval(mine, { allow: true, now: true }));
  }

  async function showCode(mine) {
    mine.code = await D.change(mine.computer, 'code') || mine.code;
    if (isShown(mine)) {
      draw();
    }
  }

  async function clearErrors(mine) {
    if (await D.change(mine.computer, 'problems/clear')) {
      mine.computer.problems = [];
    }
    if (isShown(mine)) {
      draw();
    }
    D.reload();
  }

  const ACTS = {
    approve: (mine) => D.approveOne(mine.computer),
    reject: (mine) => D.askReject(mine.computer),
    allow: (mine) => D.allowAgain(mine.computer),
    clear: clearErrors,
    lock: (mine) => setRemoval(mine, { allow: !mine.computer.removalUntil }),
    uninstall: askUninstall,
    code: showCode,
  };

  // after what every page does with a click in its panel
  document.addEventListener('DOMContentLoaded', () => {
    panel.el.addEventListener('close', markRow);
    panel.el.addEventListener('click', ({ target }) => {
      if (!panel.is('seats')) {
        return;
      }

      const tab = target.closest('[data-seat-tab]');
      const act = target.closest('[data-seat-do]');
      if (tab) {
        openTab(tab.dataset.seatTab);
      } else if (act) {
        ACTS[act.dataset.seatDo](open);
      }
    });
  });

  Object.assign(D, {
    show,
    drawPanel,
    panelAgain: () => drawPanel(),
    open: (id, tab = 'summary') => {
      const computer = newest(id);
      if (computer) {
        show(computer);
        openTab(tab);
      }
    },
  });
})();
