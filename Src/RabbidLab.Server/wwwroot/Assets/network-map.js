// Network: the map, every address of every range by its last number
(() => {
  const R = window.RabbidLab;
  const { $, esc, panel, count, toMs } = R;
  const N = R.network;
  const { toNumber, toText, readRange } = N.address;
  const { KINDS, colorOf, kindsIn, cellAttributes, answering } = N.words;

  const BLOCK = 256;
  const ARRIVE_MS = 1900;

  const box = $('net-maps');
  const waiting = new Set(); // devices the scan has yet to ask, by id
  let kindShown = ''; // the others are dimmed
  let drawn = '';

  // --- the key ---
  function kindButton(kind, devices) {
    const isOn = kindShown === kind;
    const isDim = kindShown && !isOn;
    const total = devices.filter((device) => device.kind === kind).length;
    return `
      <button type="button" class="net-k${isOn ? ' on' : ''}${isDim ? ' dim' : ''}"
        data-net-hl="${kind}" ${colorOf(kind)} aria-pressed="${isOn}">
        <i></i>${esc(KINDS[kind][0])}<small>${total}</small>
      </button>`;
  }

  function keyRow(devices) {
    return `
      <div class="net-mkey">
        ${kindsIn(devices).map((kind) => kindButton(kind, devices)).join('')}
        <span class="grow"></span>
        <span class="net-k2"><i class="off"></i>No reply</span>
        <span class="net-k2"><i class="new"></i>New</span>
      </div>`;
  }

  // --- a range ---
  // one block for each /24 in it, as [first, last]
  function blocksOf(range) {
    const { start, first, count: addresses } = readRange(range.cidr);
    const last = first + addresses - 1;
    const blocks = [];
    for (let from = Math.floor(start / BLOCK) * BLOCK; from <= last; from += BLOCK) {
      blocks.push([Math.max(first, from), Math.min(last, from + BLOCK - 1)]);
    }
    return blocks;
  }

  function cell(number, device, listed) {
    if (!device) {
      return `<i class="net-n free" data-n="${number}" data-tip="${toText(number)} · No reply">${number % BLOCK}</i>`;
    }
    const classes = ['net-n'];
    if (!device.online) {
      classes.push('off');
    }
    if (device.isNew) {
      classes.push('new');
    }
    if (panel.shows('network', device.id)) {
      classes.push('on');
    }
    if (!listed.has(device.id) || (kindShown && kindShown !== device.kind)) {
      classes.push('dim');
    }
    return `<button type="button" class="${classes.join(' ')}" data-n="${number}" ${cellAttributes(device)}>${number % BLOCK}</button>`;
  }

  function blockGrid([first, last], isOnly, byNumber, listed) {
    const cells = [];
    for (let number = first; number <= last; number += 1) {
      cells.push(cell(number, byNumber.get(number), listed));
    }
    const name = toText(first).replace(/\.\d+$/, '.x');
    return `
      ${isOnly ? '' : `<p class="net-block mono">${name}</p>`}
      <div class="net-grid">${cells.join('')}</div>`;
  }

  // a range of one block shows even when nothing answers there
  function rangePart(range, byNumber, listed) {
    const blocks = blocksOf(range);
    const numbers = [...byNumber.keys()];
    const hasAnswer = ([first, last]) => numbers.some((number) => number >= first && number <= last);
    const shown = blocks.length === 1 ? blocks : blocks.filter(hasAnswer);
    const hidden = blocks.length - shown.length;
    return `
      <div class="net-range" data-net-range="${esc(range.id)}">
        <div class="net-rhead">
          <b>${esc(range.name)}</b>
          <span class="mono">${esc(range.cidr)}</span>
          <small>${answering(range, N.devices())}</small>
          ${hidden ? `<small>${count(hidden, 'block')} with nothing that answers not shown</small>` : ''}
          <span class="net-rprog"></span>
        </div>
        ${shown.map((block) => blockGrid(block, blocks.length === 1, byNumber, listed)).join('')}
      </div>`;
  }

  // --- a scan on the map ---
  // it's dim until the ping gets there, and while we don't know what it is
  function markCells(section, range) {
    const { scan } = N.data();
    const isScanned = !!scan?.ranges.includes(range.id);
    const isIdentifying = isScanned && scan.identifying;
    const since = scan ? toMs(scan.started) : 0;
    const busy = new Set((scan?.busy || []).map(toNumber));
    const { first, count: addresses } = readRange(range.cidr);
    const pinged = Math.min(range.at || 0, addresses);

    section.querySelectorAll('[data-n]').forEach((item, index) => {
      const number = Number(item.dataset.n);
      const device = N.find(item.dataset.netCell);
      const isAhead = isScanned && !isIdentifying && number - first >= pinged;
      const isWaiting = isScanned && !isAhead && !!device?.online && toMs(device.last) < since;
      // a hundred addresses are pinged at once, only one with a device should pulse
      const isAsked = !isAhead && busy.has(number) && (!!device || isIdentifying);

      item.classList.toggle('ahead', isAhead);
      item.classList.toggle('waiting', isWaiting);
      item.classList.toggle('asking', isAsked);
      if (isAsked) {
        item.style.setProperty('--d', `${-((index * 0.37) % 2.4).toFixed(2)}s`);
      }
      if (device) {
        settle(item, device.id, isWaiting);
      }
    });
  }

  // brightens once when we know what it is
  function settle(item, id, isWaiting) {
    if (isWaiting) {
      waiting.add(id);
      return;
    }
    if (waiting.delete(id)) {
      item.classList.remove('settle');
      void item.offsetWidth; // or it won't play twice
      item.classList.add('settle');
    }
  }

  function showArrivals() {
    for (const item of box.querySelectorAll('[data-net-cell]')) {
      const arrived = N.arrivals.get(item.dataset.netCell);
      if (arrived && Date.now() - arrived < ARRIVE_MS) {
        item.style.setProperty('--arrive-at', `${arrived - Date.now()}ms`);
        item.classList.add('arrive');
      }
    }
  }

  function mapHtml(devices) {
    const { ranges } = N.data();
    if (!ranges.length) {
      return `<p class="net-none">${N.strips.noRangesText()}</p>`;
    }
    const listed = new Set(devices.map((device) => device.id));
    const byNumber = new Map(N.devices().map((device) => [toNumber(device.ip), device]));
    return keyRow(devices) + ranges.map((range) => rangePart(range, byNumber, listed)).join('');
  }

  function draw(devices) {
    if (!N.data()) {
      return;
    }
    // drawing it again would stop what's moving on it
    const html = mapHtml(devices);
    if (html !== drawn) {
      box.innerHTML = html;
      drawn = html;
      showArrivals();
    }

    for (const range of N.data().ranges) {
      const section = box.querySelector(`[data-net-range="${CSS.escape(range.id)}"]`);
      section.querySelector('.net-rprog').textContent = N.beam.progressText(range);
      markCells(section, range);
    }
  }

  box.addEventListener('click', (event) => {
    const button = event.target.closest('[data-net-hl]');
    const item = event.target.closest('[data-net-cell]');
    if (button) {
      const kind = button.dataset.netHl;
      kindShown = kindShown === kind ? '' : kind;
      N.draw();
    } else if (item) {
      N.panel.toggle(item.dataset.netCell);
    }
  });

  N.map = { draw };
})();
