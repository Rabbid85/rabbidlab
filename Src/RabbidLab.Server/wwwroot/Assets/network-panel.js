// Network: a device in the side panel, and the window that renames it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, panel, toast, send, section, qa, facts, strip } = R;
  const N = R.network;
  const { KINDS, SERVICES, kindName, kindOf, nameOf, colorOf } = N.words;
  const { lacksClient, statusOf, pingText, ttlText, ago, waysInto, webPage } = N.words;

  const dialog = $('net-edit');
  const nameBox = $('net-edit-name');
  const kindBox = $('net-edit-kind');
  let editedId = null;

  const mono = (text) => `<span class="mono">${esc(text)}</span>`;
  const time = (iso) => esc(R.stamp(iso) || 'Never');

  // --- the top ---
  function buttons(device) {
    const canScan = N.canScan();
    const actions = [
      device.client && has('seats.view') && qa('data-net-pc', 'monitor', 'Open in Devices'),
      lacksClient(device) && has('seats.add') && qa('data-net-client', 'download', 'Install the client'),
      device.online && webPage(device) && qa('data-net-web', 'browser', 'Open web page'),
      device.isNew && canScan && qa('data-net-known', 'check', 'Mark as known'),
      canScan && qa('data-net-again', 'refresh', 'Scan again'),
      canScan && qa('data-net-forget', 'trash', 'Remove from list'),
    ];
    const edit = R.editButton('data-net-edit', canScan ? '' : 'Your role does not include changing Network.');
    return `<div class="dw-bar">${edit}${actions.filter(Boolean).join('')}</div>`;
  }

  function managementText(device) {
    if (device.managed) {
      return '<span class="state">Managed</span>';
    }
    return lacksClient(device) ? '<span class="state waiting">Unmanaged</span>' : 'Unmanaged';
  }

  function summary(device) {
    return strip([
      ['IP address', mono(device.ip)],
      ['Type', esc(kindOf(device)[0])],
      ['Ping', esc(pingText(device))],
      ['Status', device.isNew ? '<span class="ubadge net-new">New</span>' : statusOf(device)],
      ['Management', managementText(device)],
      ['Last seen', esc(ago(device.last))],
    ]);
  }

  // --- what we know about it ---
  function managementPart(device) {
    if (!lacksClient(device)) {
      return '';
    }
    return section('Management', `
      <p class="dw-how">
        ${esc(device.os || 'A Windows computer')}, without the <span data-app>Rabbid Lab</span> client.
        Install the client to see it under Devices with its hardware, software and updates.
      </p>`);
  }

  function rangeText(device) {
    const range = N.rangeOf(device);
    if (!range) {
      return `${mono(device.range)} <span class="muted">Not scanned now</span>`;
    }
    return `${esc(range.name)} <span class="muted mono">${esc(range.cidr)}</span>`;
  }

  function whyText(device) {
    const reasons = [device.why];
    if (device.custom && device.kind !== device.detected) {
      reasons.push(`The scan detected ${kindName(device.detected).toLowerCase()}; the type was changed with Edit.`);
    }
    reasons.push('The vendor comes from the first half of the MAC address.');
    return `<p class="dw-how">${esc(reasons.filter(Boolean).join(' '))}</p>`;
  }

  function detailsPart(device) {
    const { custom, reported, name } = device;
    const isRenamed = custom && reported !== name;
    return section('Details', facts([
      ['Name', esc(nameOf(device))],
      isRenamed && reported && ['Reported name', esc(reported)],
      ['Name from', esc(isRenamed ? 'Edit' : device.nameFrom || 'No name found')],
      ['IP address', mono(device.ip)],
      ['MAC address', device.mac ? mono(device.mac) : 'Not found'],
      ['Vendor', esc(device.vendor || 'Unknown')],
      ['Type', esc(kindOf(device)[0])],
      ['Ping', esc(pingText(device))],
      device.ttl && ['TTL', `${device.ttl} <span class="muted">(${ttlText(device.ttl)})</span>`],
      device.os && ['Operating system', esc(device.os)],
      device.snmp && ['SNMP', esc(device.snmp)],
      ['Range', rangeText(device)],
      ['First seen', time(device.first)],
      ['Last seen', time(device.last)],
    ]) + whyText(device));
  }

  // what it says about itself, when a scan asked
  function answersPart({ product, page, certificate, ssh }) {
    if (!product && !page && !certificate && !ssh) {
      return '';
    }
    return section('Device details', facts([
      product && ['Product', esc(product)],
      page && ['Web page', esc(page)],
      certificate && ['Certificate', esc(certificate)],
      ssh && ['SSH', mono(ssh)],
    ]));
  }

  // --- open ports ---
  function openButton(way, index) {
    return `<button type="button" class="small" data-net-use="${index}">${way.how === 'copy' ? 'Copy' : 'Open'}</button>`;
  }

  function portRow(port, name, address, button) {
    return `
      <div class="net-way">
        <span class="mono net-pnum">${port}</span>
        <b>${esc(name)}</b>
        ${address}
        ${button || '<span></span>'}
      </div>`;
  }

  // one row for each way in, so SSH has two
  function portRows(device) {
    const ways = waysInto(device);
    return device.ports.flatMap((port) => {
      const inThisPort = ways.filter((way) => way.port === port);
      if (!inThisPort.length) {
        return portRow(port, SERVICES[port] || 'Unknown service', '<span class="muted">Nothing to open</span>');
      }
      return inThisPort.map((way) => {
        const address = `<span class="mono net-opens">${esc(way.address)}</span>`;
        return portRow(port, way.name, address, device.online && openButton(way, ways.indexOf(way)));
      });
    });
  }

  function portsPart(device) {
    const title = `Open ports <small>${device.ports.length}</small>`;
    if (!device.ports.length) {
      return section(title, R.none(device.online
        ? 'None of the common ports checked are open.'
        : 'Not checked: the device did not answer the last scan.'));
    }
    return section(title, `
      <div class="net-ways">
        <div class="net-way th">
          <span>Port</span>
          <span>Service</span>
          <span>Opens</span>
          <span></span>
        </div>
        ${portRows(device).join('')}
      </div>`);
  }

  // --- the panel ---
  function fill(device) {
    const [kind, icon] = kindOf(device);
    const picture = `<span class="pic dw-pic net-pic" ${colorOf(device.kind)}>${svg(icon)}</span>`;
    panel.body.innerHTML = [
      R.pictureHead(picture, nameOf(device), [kind, device.vendor].filter(Boolean).join(' · ')),
      buttons(device),
      summary(device),
      managementPart(device),
      detailsPart(device),
      answersPart(device),
      device.supplies?.length ? section('Supplies', R.supplyBars(device.supplies)) : '',
      portsPart(device),
    ].join('');
  }

  function open(device) {
    if (!device) {
      return;
    }
    fill(device);
    panel.open('network', device.id);
    N.mark();
  }

  // clicking it again closes it
  function toggle(id) {
    if (panel.shows('network', id)) {
      panel.close();
    } else {
      open(N.find(id));
    }
  }

  function refresh() {
    if (!panel.is('network')) {
      return;
    }
    const device = N.find(panel.key);
    if (device) {
      fill(device);
      N.mark();
    } else {
      panel.close();
    }
  }

  function openComputer(id) {
    const isListed = () => R.devices.computers().some((computer) => computer.id === id);
    R.after('#seats', isListed, () => R.devices.open(id));
  }

  const CLICKS = {
    'data-net-edit': edit,
    'data-net-known': (device) => N.markKnown([device]),
    'data-net-again': (device) => N.scanAgain([device]),
    'data-net-forget': (device) => N.forget([device]),
    'data-net-pc': (device) => openComputer(device.client),
    'data-net-client': () => { location.hash = '#seats/deploy'; },
    'data-net-web': (device) => N.words.openWay(device, webPage(device)),
    'data-net-use': (device, button) => N.words.openWay(device, waysInto(device)[Number(button.dataset.netUse)]),
  };

  panel.el.addEventListener('click', (event) => {
    const device = panel.is('network') && N.find(panel.key);
    const attribute = Object.keys(CLICKS).find((name) => event.target.closest(`[${name}]`));
    if (device && attribute) {
      CLICKS[attribute](device, event.target.closest(`[${attribute}]`));
    }
  });
  panel.el.addEventListener('close', () => N.mark());

  // --- the edit window ---
  function edit(device) {
    editedId = device.id;
    $('net-edit-title').textContent = `Edit ${nameOf(device)}`;
    nameBox.value = device.name || '';
    nameBox.placeholder = device.reported || device.ip;
    const kinds = Object.keys(KINDS).map((kind) => [kind, `${kindName(kind)}${kind === device.detected ? ' (detected)' : ''}`]);
    kindBox.innerHTML = R.options(kinds, device.kind);
    R.say('net-edit-problem', '');
    dialog.showModal();
    nameBox.select();
  }

  async function saveEdit() {
    const button = $('net-edit-save');
    R.doing(button, 'Saving');
    try {
      const form = { name: nameBox.value.trim(), kind: kindBox.value };
      N.take(await send(`/api/network/devices/${encodeURIComponent(editedId)}`, form));
      dialog.close();
      const saved = N.find(editedId);
      toast('Device saved.', `${nameOf(saved)}: ${kindOf(saved)[0]}.`);
      N.draw();
      refresh();
    } catch (error) {
      if (!error.cancelled) {
        R.say('net-edit-problem', error.message);
      }
    }
    R.doing(button);
  }

  $('net-edit-cancel').addEventListener('click', () => dialog.close());
  $('net-edit-save').addEventListener('click', saveEdit);
  nameBox.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      $('net-edit-save').click();
    }
  });

  N.panel = { open, toggle, refresh, edit };
})();
