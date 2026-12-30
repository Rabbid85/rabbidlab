// the Microsoft cloud side panel: a row of a list, or the connection itself
(() => {
  const R = window.RabbidLab;
  const {
    esc, svg, has, send, toast, sure, panel, head, badge, muted, facts, section, stamp, strip, since,
  } = R;
  const { cloud } = R;
  const { monoCell, subscriptions } = cloud.parts;

  const CONNECTION = 'connection';
  let open = null; // { service, list, key }, or null for the connection
  let tab = 'details';

  const panelKey = ({ service, list, key }) => `${service}:${list}:${key}`;
  const valueOf = (column, row) => (column.cell ? column.cell(row) : esc(String(column.get(row) ?? '')));

  function openList() {
    return cloud.services[open.service].lists[open.list];
  }

  const openedRow = () => cloud.findRow(openList(), open.key);

  // --- a row ---
  function tabHtml(key, label, number) {
    const current = tab === key ? ' aria-current="true"' : '';
    const count = number ? ` <small>${number}</small>` : '';
    return `<a role="tab" data-cl-tab="${key}"${current}>${esc(label)}${count}</a>`;
  }

  function tabsHtml(list, row) {
    const extra = list.tab ? tabHtml(list.tab.key, list.tab.label, list.tab.count(row)) : '';
    return `<div class="tabs2 dw-tabs" role="tablist">${tabHtml('details', 'Details')}${extra}</div>`;
  }

  function detailsHtml(list, row, name) {
    const [, ...others] = list.cols;
    return section('Details', facts([
      [list.cols[0].label, esc(name)],
      ...others.map((column) => [column.label, valueOf(column, row) || muted('None')]),
    ]));
  }

  function rowHtml(list, row) {
    const service = cloud.services[open.service];
    const name = list.cols[0].get(row) || '(No name)';
    const facing = list.cols.slice(1).filter((column) => column.on).slice(0, 4);
    const read = since(new Date(cloud.lists[list.path].at).toISOString()).toLowerCase();
    return `
      ${head(list.icon, name, `${list.one} · ${service.name}`)}
      <div class="dw-bar">
        <button type="button" class="small dw-acts" data-cl-menu aria-haspopup="menu">
          ${svg('menu')}Actions${svg('chevron-down', 'chev')}
        </button>
      </div>
      ${strip(facing.map((column) => [column.label, valueOf(column, row)]))}
      ${tabsHtml(list, row)}
      ${tab === list.tab?.key ? section(esc(list.tab.label), list.tab.body(row)) : detailsHtml(list, row, name)}
      <p class="dw-how">Read from Microsoft ${esc(read)}. Changes come in a later version; until then, make them in Microsoft’s admin center.</p>`;
  }

  function openMenu(button) {
    const list = openList();
    const row = openedRow();
    const portal = list.portal || cloud.services[open.service].portal;
    R.actions.open(button, {
      items: [
        { act: 'open', label: `Open in ${portal}` },
        row.id && { act: 'copy', label: 'Copy ID' },
      ].filter(Boolean),
      pick: (act) => {
        if (act === 'open') {
          window.open(list.link(row, cloud.connection), '_blank', 'noopener');
        } else {
          R.copyText(row.id, 'the ID');
        }
      },
    });
  }

  // --- the connection ---
  function connectionFacts(connection) {
    const azure = connection.subscriptions ? esc(subscriptions(connection.subscriptions)) : muted('None');
    return facts([
      ['Tenant', esc(connection.tenant || '')],
      ['Default domain', esc(connection.domain || '')],
      ['Tenant ID', monoCell(connection.tenantId)],
      ['App registration', monoCell(connection.app)],
      ['Connected', esc(`${stamp(connection.since)} by ${R.personName(connection.by) || 'unknown'}`)],
      ['Set up', connection.manual ? 'By hand, with the script' : 'By signing in at Microsoft'],
      [`${connection.role} role`, connection.exchange ? badge('Given', 'green') : badge('Not given', 'amber')],
      ['Azure Reader', azure],
    ]);
  }

  function notesHtml({ notes }) {
    if (!notes.length) {
      return '';
    }
    const items = notes.map((note) => `<li>${svg('alert')}<span>${esc(note)}</span></li>`);
    return section('Needs a look', `<ul class="cl-notes">${items.join('')}</ul>`);
  }

  function permissionsHtml({ permissions }) {
    const items = permissions.map((permission) => `<li class="mono">${esc(permission)}</li>`);
    return section(`Microsoft Graph permissions <small>${permissions.length}</small>`, `
      <p class="dw-how">What Rabbid Lab’s app registration is allowed in the tenant. What each person can do here is set by their role, under Settings › Roles and people.</p>
      <ul class="cl-perms">${items.join('')}</ul>`);
  }

  function disconnectHtml({ tenant }) {
    if (!has('cloud.connect')) {
      return '';
    }
    return section('Disconnect', `
      <p class="dw-how">Deletes Rabbid Lab’s app registration in ${esc(tenant || 'the tenant')}, which removes its permissions and roles there. The Microsoft cloud pages stay empty until someone connects again.</p>
      <button type="button" class="danger" data-cl-disconnect>Disconnect…</button>`);
  }

  function connectionHtml(connection) {
    const azure = connection.subscriptions ? esc(subscriptions(connection.subscriptions)) : badge('None', 'amber');
    return `
      ${head('cloud', connection.tenant || 'Microsoft cloud', connection.domain || '')}
      ${strip([
        ['Tenant', esc(connection.tenant || '')],
        ['Exchange', connection.exchange ? badge('Connected', 'green') : badge('No role', 'amber')],
        ['Azure', azure],
        ['Connected', esc(since(connection.since))],
      ])}
      ${section('Connection', connectionFacts(connection))}
      ${notesHtml(connection)}
      ${permissionsHtml(connection)}
      ${disconnectHtml(connection)}`;
  }

  async function disconnect() {
    try {
      const { problem } = await send('/api/cloud/disconnect');
      panel.close();
      cloud.forget();
      await cloud.readConnection();
      cloud.draw();
      if (problem) {
        toast('Microsoft cloud is disconnected, with a problem.', problem, { tone: 'warn', stay: true });
      } else {
        toast('Microsoft cloud is disconnected.', 'Its app registration was deleted.');
      }
    } catch (error) {
      if (!error.cancelled) {
        toast('Could not disconnect.', error.message, { tone: 'warn' });
      }
    }
  }

  function askToDisconnect() {
    const tenant = cloud.connection.tenant || 'the tenant';
    sure(
      'Disconnect Microsoft cloud?',
      `Rabbid Lab deletes its app registration in ${tenant}. Entra ID, Exchange, Microsoft 365 and Azure stay empty until someone connects again.`,
      'Disconnect',
      disconnect,
    );
  }

  // --- opening and drawing ---
  // empty when what it showed is gone
  function currentHtml() {
    if (!open) {
      return cloud.isConnected() ? connectionHtml(cloud.connection) : '';
    }
    const row = openedRow();
    return row ? rowHtml(openList(), row) : '';
  }

  function draw() {
    const html = currentHtml();
    if (html) {
      panel.body.innerHTML = html;
    } else if (panel.is('cloud')) {
      panel.close();
    }
    return Boolean(html);
  }

  // the same row again closes it
  function show(next) {
    const key = next ? panelKey(next) : CONNECTION;
    if (panel.shows('cloud', key)) {
      panel.close();
      return;
    }
    open = next;
    tab = 'details';
    if (draw()) {
      panel.open('cloud', key);
      cloud.drawPage();
    }
  }

  panel.el.addEventListener('close', () => cloud.drawPage());
  panel.el.addEventListener('click', (event) => {
    if (!panel.is('cloud')) {
      return;
    }
    const clickedTab = event.target.closest('[data-cl-tab]');
    const menu = event.target.closest('[data-cl-menu]');
    if (clickedTab) {
      tab = clickedTab.dataset.clTab;
      draw();
    } else if (menu) {
      openMenu(menu);
    } else if (event.target.closest('[data-cl-disconnect]')) {
      askToDisconnect();
    }
  });

  cloud.panel = {
    draw,
    openRow: (service, list, key) => show({ service, list, key }),
    openConnection: () => show(null),
    isOpen: (service, list, key) => panel.shows('cloud', panelKey({ service, list, key })),
  };
})();
