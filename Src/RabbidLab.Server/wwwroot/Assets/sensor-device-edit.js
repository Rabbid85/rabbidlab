// Edit for a device: its name, group, what it shows and which sensors are part of it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, options } = R;
  const S = R.sensors;

  // no group has a name that starts with a space
  const NEW_GROUP = ' new';
  const COLUMNS = 4;
  // saved after the four columns
  const OFF = COLUMNS;

  const dialog = $('device-dialog');
  const board = $('de-board');
  const offList = $('de-off');
  const sensorList = $('de-sensors');
  const addList = $('de-add');

  // what they changed so far, nothing is saved before Save
  let headId = '';
  let shows = null;
  let takenOut = [];
  let putIn = [];

  // --- the device as it would be ---
  function membersOf(head) {
    const current = S.all.filter(({ device }) => device === head.device || putIn.includes(device));
    return current.filter(({ id }) => id !== head.id && !takenOut.includes(id));
  }

  function currentDevice() {
    const head = S.find(headId);
    return S.makeDevice({ ...head, shows }, [head, ...membersOf(head)]);
  }

  const keysOf = (parts) => parts.map(({ key }) => key);

  function currentKeys() {
    const { columns, off } = S.layoutOf(currentDevice());
    return [...columns.map(keysOf), keysOf(off)];
  }

  // parts it doesn't have right now keep their place, a NAS that is down gets its pools back later
  function keepMissing(keys) {
    const placed = keys.flat();
    return keys.map((column, i) => [...column, ...(shows?.[i] || []).filter((key) => !placed.includes(key))]);
  }

  function movePart(key, to, index) {
    const keys = currentKeys().map((column) => column.filter((other) => other !== key));
    keys[to].splice(index, 0, key);
    shows = keepMissing(keys);
    draw();
  }

  // --- what it shows ---
  const partBox = (part, device) => `
    <section class="sn-part de-part" data-part="${part.key}" tabindex="0" aria-label="${esc(part.name(device))}">
      <button type="button" class="icon de-x" data-off="${part.key}" aria-label="Take off ${esc(part.name(device))}" data-tip="Take off">
        ${svg('x')}
      </button>
      ${S.partBody(part, device)}
    </section>`;

  const offButton = (part, device) => `
    <button type="button" class="de-chip" data-part="${part.key}" data-on="${part.key}">
      ${svg('plus')}<span>${esc(part.name(device))}</span>
    </button>`;

  function drawParts(device) {
    const { columns, off } = S.layoutOf(device);
    board.innerHTML = columns.map((parts, i) => `
      <div class="de-column" data-column="${i}">
        ${parts.map((part) => partBox(part, device)).join('') || '<p class="hint">Empty</p>'}
      </div>`).join('');
    offList.innerHTML = off.map((part) => offButton(part, device)).join('')
      || '<p class="hint">Everything it reports is shown.</p>';
    S.paint(board);
    $('de-usual').disabled = !shows;
  }

  const SAME_NAMES = {
    nas: 'NAS',
    vmware: 'VMware device',
    unifi: 'UniFi console',
    hw: 'server',
    web: 'web page',
  };

  function drawSame(device) {
    const kind = S.deviceKind(device);
    const others = S.devices().filter((other) => other.id !== headId && S.deviceKind(other) === kind);
    $('de-same-row').hidden = !others.length;
    if (!others.length) {
      $('de-same').checked = false;
    }
    $('de-same-text').textContent = `Same for every ${SAME_NAMES[kind] || `${S.KINDS[kind].name} sensor`}`;
  }

  // --- its sensors ---
  function sensorRow(sensor) {
    const isHead = sensor.id === headId;
    return `
      <div class="de-sensor">
        <b>${esc(S.checkName(sensor))}</b>
        <span>${esc(S.address(sensor))}</span>
        <em class="${sensor.status}">${esc(S.statusName(sensor))}</em>
        <button type="button" class="link" data-change="${esc(sensor.id)}">Edit</button>
        ${isHead ? '<i></i>' : `<button type="button" class="link" data-out="${esc(sensor.id)}">Take out</button>`}
      </div>`;
  }

  const SIGN_INS = [
    ['nas:truenas', 'TrueNAS'],
    ['nas:synology', 'Synology'],
    ['vmware', 'VMware ESXi or vCenter'],
    ['hw', 'iDRAC, iLO or Supermicro'],
    ['unifi', 'UniFi'],
  ];

  function otherDevices(device) {
    const mine = device.sensors.map(({ id }) => id);
    const heads = S.all.filter(({ id, device: head }) => (id === head || takenOut.includes(id)) && !mine.includes(id));
    return heads.map((sensor) => [`put:${sensor.id}`, `${sensor.name} · ${S.checkName(sensor)} · ${S.address(sensor)}`]);
  }

  function drawSensors(device) {
    const others = otherDevices(device);
    sensorList.innerHTML = device.sensors.map(sensorRow).join('');
    addList.innerHTML = `
      <option value="" hidden>Add a sensor…</option>
      <optgroup label="Sign in to">${options(SIGN_INS)}</optgroup>
      <optgroup label="Another check">${options([['ping', 'New sensor…']])}</optgroup>
      ${others.length ? `<optgroup label="Already on the page">${options(others)}</optgroup>` : ''}`;
  }

  function draw() {
    const device = currentDevice();
    drawParts(device);
    drawSame(device);
    drawSensors(device);
  }

  // --- opening it ---
  S.editDevice = (id) => {
    const { head, name, group } = S.deviceOf(S.find(id));
    headId = head.id;
    shows = head.shows;
    takenOut = [];
    putIn = [];

    $('de-title').textContent = `Edit ${name}`;
    $('de-name').value = name;
    const groups = [['', S.NO_GROUP], ...S.groups.map((other) => [other, other])];
    $('de-group').innerHTML = R.newChoice(NEW_GROUP, 'New group…') + options(groups, group);
    $('de-group-new').value = '';
    $('de-group-new-row').hidden = true;
    $('de-same').checked = false;
    say('de-problem', '');
    draw();
    dialog.showModal();
    $('de-pane').scrollTop = 0;
  };

  $('de-group').addEventListener('change', ({ target }) => {
    const isNew = target.value === NEW_GROUP;
    $('de-group-new-row').hidden = !isNew;
    if (isNew) {
      $('de-group-new').focus();
    }
  });

  $('de-usual').addEventListener('click', () => {
    shows = null;
    draw();
  });

  // --- adding and taking out ---
  addList.addEventListener('change', () => {
    const [kind, detail] = addList.value.split(':');
    addList.value = '';
    if (kind === 'put') {
      takenOut = takenOut.filter((id) => id !== detail);
      if (S.find(detail).device !== S.find(headId).device) {
        putIn.push(detail);
      }
      draw();
      return;
    }

    const device = currentDevice();
    const prefill = S.signInPrefill(device, kind, detail);
    if (kind === 'hw') {
      // an iDRAC has an address of its own
      prefill.values.target = '';
      prefill.name = `${device.name} iDRAC`;
    }
    S.edit(null, device.group, prefill);
  });

  function takeOut(id) {
    const { device } = S.find(id);
    if (putIn.includes(device)) {
      putIn = putIn.filter((other) => other !== device);
    } else {
      takenOut.push(id);
    }
    draw();
  }

  sensorList.addEventListener('click', ({ target }) => {
    const { change, out } = target.dataset;
    if (change) {
      S.edit(S.find(change));
    } else if (out) {
      takeOut(out);
    }
  });

  // Add and Edit open on top of this window
  $('sensor-dialog').addEventListener('close', () => {
    if (!dialog.open) {
      return;
    }
    takenOut = takenOut.filter(S.find);
    putIn = putIn.filter(S.find);
    if (S.find(headId)) {
      draw();
    } else {
      // they deleted the one it hangs on
      dialog.close();
    }
  });

  // --- moving parts with the keyboard ---
  const focusPart = (key) => dialog.querySelector(`[data-part="${key}"]`)?.focus();

  function takeOff(key) {
    movePart(key, OFF, currentKeys()[OFF].length);
    focusPart(key);
  }

  function putOn(key) {
    const { column } = S.PARTS.find((part) => part.key === key);
    movePart(key, column, currentKeys()[column].length);
    focusPart(key);
  }

  const STEPS = {
    ArrowUp: [0, -1],
    ArrowDown: [0, 1],
    ArrowLeft: [-1, 0],
    ArrowRight: [1, 0],
  };

  board.addEventListener('keydown', (e) => {
    const { part } = e.target.dataset;
    if (!part) {
      return;
    }
    if (e.key === 'Delete') {
      takeOff(part);
      return;
    }
    if (!STEPS[e.key]) {
      return;
    }

    e.preventDefault();
    const [across, down] = STEPS[e.key];
    const keys = currentKeys();
    const from = keys.findIndex((column) => column.includes(part));
    const to = from + across;
    const index = keys[from].indexOf(part) + down;
    const isInside = to >= 0 && to < COLUMNS && index >= 0 && (across || index < keys[from].length);
    if (isInside) {
      movePart(part, to, index);
      focusPart(part);
    }
  });

  // --- dragging them ---
  const STARTS_AT = 5;
  const EDGE = 40;
  let drag = null;
  // the click that ends a drag isn't one on the part
  let hasDragged = false;

  function clearMarks() {
    for (const marked of dialog.querySelectorAll('.drop-into, .drop-before, .drop-after')) {
      marked.classList.remove('drop-into', 'drop-before', 'drop-after');
    }
  }

  function markPlace(x, y) {
    clearMarks();
    const column = document.elementFromPoint(x, y)?.closest('[data-column]');
    drag.place = null;
    if (!column || !dialog.contains(column)) {
      return;
    }

    const to = Number(column.dataset.column);
    const others = [...column.querySelectorAll('[data-part]')].filter(({ dataset }) => dataset.part !== drag.key);
    if (to === OFF || !others.length) {
      column.classList.add('drop-into');
      drag.place = { to, index: others.length };
      return;
    }

    const below = others.findIndex((part) => {
      const box = part.getBoundingClientRect();
      return y < box.top + box.height / 2;
    });
    const index = below < 0 ? others.length : below;
    if (index < others.length) {
      others[index].classList.add('drop-before');
    } else {
      others.at(-1).classList.add('drop-after');
    }
    drag.place = { to, index };
  }

  function startDrag() {
    drag.isMoving = true;
    drag.box.classList.add('dragged');
    dialog.classList.add('de-dragging');
    drag.label = document.createElement('div');
    drag.label.className = 'de-carried';
    drag.label.textContent = S.PARTS.find(({ key }) => key === drag.key).name(currentDevice());
    dialog.append(drag.label);
  }

  function endDrag() {
    clearMarks();
    drag.label?.remove();
    drag.box.classList.remove('dragged');
    dialog.classList.remove('de-dragging');
    drag = null;
  }

  function scrollAtEdge(y) {
    const pane = $('de-pane');
    const { top, bottom } = pane.getBoundingClientRect();
    if (y < top + EDGE) {
      pane.scrollTop -= 12;
    } else if (y > bottom - EDGE) {
      pane.scrollTop += 12;
    }
  }

  dialog.addEventListener('pointerdown', (e) => {
    hasDragged = false;
    const box = e.target.closest('[data-part]');
    if (box && e.button === 0 && !e.target.closest('.de-x')) {
      drag = { key: box.dataset.part, box, x: e.clientX, y: e.clientY };
    }
  });

  dialog.addEventListener('pointermove', (e) => {
    if (!drag) {
      return;
    }
    if (!drag.isMoving) {
      if (Math.hypot(e.clientX - drag.x, e.clientY - drag.y) < STARTS_AT) {
        return;
      }
      dialog.setPointerCapture(e.pointerId);
      startDrag();
    }
    drag.label.style.translate = `${e.clientX + 12}px ${e.clientY + 12}px`;
    scrollAtEdge(e.clientY);
    markPlace(e.clientX, e.clientY);
  });

  dialog.addEventListener('pointerup', () => {
    if (!drag) {
      return;
    }
    const { key, place, isMoving } = drag;
    endDrag();
    hasDragged = Boolean(isMoving);
    if (isMoving && place) {
      movePart(key, place.to, place.index);
      focusPart(key);
    }
  });
  dialog.addEventListener('pointercancel', () => {
    if (drag) {
      endDrag();
    }
  });

  dialog.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && drag?.isMoving) {
      // only the drag, the window stays
      e.preventDefault();
      endDrag();
    }
  });

  dialog.addEventListener('click', ({ target }) => {
    const off = target.closest('[data-off]');
    const on = target.closest('[data-on]');
    if (off) {
      takeOff(off.dataset.off);
    } else if (on && !hasDragged) {
      putOn(on.dataset.on);
    }
  });

  // --- saving ---
  const addressOf = (id, action) => `/api/sensors/${encodeURIComponent(id)}/${action}`;

  async function saveDevice() {
    while (takenOut.length) {
      S.take(await R.send(addressOf(takenOut[0], 'partof'), { device: null }));
      takenOut.shift();
    }
    while (putIn.length) {
      S.take(await R.send(addressOf(putIn[0], 'partof'), { device: headId }));
      putIn.shift();
    }

    const group = $('de-group').value;
    S.take(await R.send(addressOf(headId, 'device'), {
      name: $('de-name').value,
      group: group === NEW_GROUP ? $('de-group-new').value : group,
      columns: shows,
      same: $('de-same').checked,
    }));
  }

  $('de-save').addEventListener('click', async () => {
    R.doing($('de-save'), 'Saving');
    try {
      await saveDevice();
      dialog.close();
    } catch (err) {
      say('de-problem', err.message);
    } finally {
      R.doing($('de-save'));
      S.draw();
    }
  });
  $('de-cancel').addEventListener('click', () => dialog.close());
})();
