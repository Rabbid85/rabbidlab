// Network: each range as a strip of its addresses, one tick each
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, panel, count } = R;
  const N = R.network;
  const { toNumber, toText, readRange } = N.address;
  const { KINDS, colorOf, kindsIn, cellAttributes, answering } = N.words;

  const STORE_KEY = 'rabbidlab.network.strips';
  const MOST_TICKS = 1022; // a bigger range shares them
  const MANY_TICKS = 254; // more than this and there's no room between them
  const ARRIVE_MS = 1900;
  const FLAG_MS = 2600;

  const box = $('net-strips');
  const flagged = new Set(); // devices that already had New over their tick

  let isOpen = R.stored(STORE_KEY) === 'open';
  let devices = []; // what the list shows, for when the beam asks for a draw
  let aloneId = ''; // closed, a scan shows only the range it's at
  let endedScan = null; // its wave still has to be drawn

  // what's on the page now, so only what changed is drawn again
  let drawnRows = null;
  let drawnKey = '';
  let drawnTicks = new Map();

  // --- a range and its ticks ---
  function spanOf(range) {
    const { first, count: addresses } = readRange(range.cidr);
    return { first, addresses, perTick: Math.ceil(addresses / MOST_TICKS) };
  }

  const rowOf = (id) => box.querySelector(`[data-net-range="${CSS.escape(id)}"]`);

  function firstDevice(from, to, byNumber) {
    for (let number = from; number <= to; number += 1) {
      if (byNumber.has(number)) {
        return byNumber.get(number);
      }
    }
    return null;
  }

  function freeTick(from, to) {
    const addresses = from === to ? toText(from) : `${toText(from)} to .${to % 256}`;
    return `<i class="net-u free" data-n="${from}" data-tip="${addresses} · No reply"></i>`;
  }

  function deviceTick(from, device, isListed) {
    const classes = ['net-u'];
    if (!device.online) {
      classes.push('off');
    }
    if (panel.shows('network', device.id)) {
      classes.push('on');
    }
    if (!isListed) {
      classes.push('dim');
    }
    return `<button type="button" class="${classes.join(' ')}" data-n="${from}" ${cellAttributes(device)}></button>`;
  }

  function ticksOf(range, byNumber, listed) {
    const { first, addresses, perTick } = spanOf(range);
    const last = first + addresses - 1;
    const ticks = [];
    for (let from = first; from <= last; from += perTick) {
      const to = Math.min(last, from + perTick - 1);
      const device = firstDevice(from, to, byNumber);
      ticks.push(device ? deviceTick(from, device, listed.has(device.id)) : freeTick(from, to));
    }
    return ticks;
  }

  // --- the rows ---
  function scannedRanges() {
    const { ranges, scan } = N.data();
    return scan ? ranges.filter((range) => scan.ranges.includes(range.id)) : [];
  }

  function rangeAtBeam() {
    const ranges = scannedRanges();
    return ranges.find((range) => N.beam.passed(range) < spanOf(range).addresses) || ranges.at(-1) || null;
  }

  function placeText(range) {
    const ranges = scannedRanges();
    return `Range ${ranges.indexOf(range) + 1} of ${ranges.length}`;
  }

  function rowEnd(range, isAlone) {
    if (isAlone) {
      return `<span class="net-nth">${scannedRanges().length > 1 ? placeText(range) : ''}</span>`;
    }
    if (!N.canScan()) {
      return '<span></span>';
    }
    const label = esc(`Scan ${range.name}`);
    return `
      <button type="button" class="gcols" data-net-scanone="${esc(range.id)}" data-tip="${label}" aria-label="${label}">
        ${svg('refresh')}
      </button>`;
  }

  function rangeRow(range, tickCount, isAlone) {
    return `
      <div class="net-srow${isAlone ? ' alone' : ''}" data-net-range="${esc(range.id)}">
        <div class="net-slabel">
          <b>${esc(range.name)}</b>
          <span class="mono">${esc(range.cidr)}</span>
        </div>
        <div class="net-strip${tickCount > MANY_TICKS ? ' fine' : ''}" data-ticks="${tickCount}"></div>
        <div class="net-sside">
          <small></small>
          <span class="net-sprog"></span>
        </div>
        ${rowEnd(range, isAlone)}
      </div>`;
  }

  function noRangesText() {
    return `No ranges are chosen.${N.canScan() ? ' Select Scan now to choose what to scan.' : ''}`;
  }

  // --- drawing ---
  // one that showed up while the page is open grows in, a new one says so
  function showArrival(strip, tick) {
    const id = tick.dataset.netCell;
    const arrived = N.arrivals.get(id);
    if (!arrived || Date.now() - arrived >= ARRIVE_MS) {
      return;
    }
    tick.style.setProperty('--arrive-at', `${arrived - Date.now()}ms`);
    tick.classList.add('arrive');
    if (!N.find(id)?.isNew || flagged.has(id)) {
      return;
    }

    flagged.add(id);
    strip.insertAdjacentHTML('beforeend', '<span class="net-flag">New</span>');
    const flag = strip.lastElementChild;
    const half = flag.offsetWidth / 2;
    const middle = tick.offsetLeft + tick.offsetWidth / 2;
    flag.style.setProperty('left', `${Math.max(half, Math.min(middle, strip.clientWidth - half))}px`);
    setTimeout(() => flag.remove(), FLAG_MS);
  }

  function drawTicks(range, ticks) {
    const strip = rowOf(range.id).querySelector('.net-strip');
    const drawn = drawnTicks.get(range.id);
    drawnTicks.set(range.id, ticks);
    if (!drawn) {
      strip.innerHTML = `${ticks.join('')}<i class="net-beam" hidden></i><i class="net-track" hidden><b></b></i>`;
      strip.querySelectorAll('[data-net-cell]').forEach((tick) => showArrival(strip, tick));
      return;
    }

    ticks.forEach((html, index) => {
      if (html !== drawn[index]) {
        strip.children[index].outerHTML = html;
        showArrival(strip, strip.children[index]);
      }
    });
  }

  function drawKey() {
    const kinds = kindsIn(N.devices()).map((kind) => `<span ${colorOf(kind)}><i></i>${esc(KINDS[kind][0])}</span>`).join('');
    if (kinds !== drawnKey) {
      $('net-key').innerHTML = kinds;
      drawnKey = kinds;
    }
  }

  function drawFold() {
    const total = N.data().ranges.length;
    const fold = $('net-fold');
    fold.hidden = !total;
    fold.setAttribute('aria-expanded', String(isOpen));
    fold.querySelector('span').textContent = isOpen ? 'Hide ranges' : `Show ${count(total, 'range')}`;
  }

  function drawRows(html) {
    if (html === drawnRows) {
      return;
    }
    R.skeleton(box, '');
    box.innerHTML = html;
    drawnRows = html;
    drawnTicks = new Map();
    for (const strip of box.querySelectorAll('[data-ticks]')) {
      strip.style.setProperty('--n', strip.dataset.ticks);
    }
  }

  function draw(shown) {
    const data = N.data();
    if (!data) {
      if (!N.problem() && drawnRows === null && isOpen) {
        R.skeleton(box, 'rows', 3);
      }
      return;
    }

    devices = shown;
    drawKey();
    drawFold();
    if (!data.ranges.length) {
      drawRows(`<p class="net-none">${noRangesText()}</p>`);
      return;
    }

    const alone = isOpen ? null : rangeAtBeam();
    aloneId = alone?.id || '';
    const ranges = isOpen ? data.ranges : [alone].filter(Boolean);
    const listed = new Set((N.list.isFiltered() ? shown : data.devices).map((device) => device.id));
    const byNumber = new Map(data.devices.map((device) => [toNumber(device.ip), device]));
    const ticks = new Map(ranges.map((range) => [range.id, ticksOf(range, byNumber, listed)]));

    drawRows(ranges.map((range) => rangeRow(range, ticks.get(range.id).length, !!alone)).join(''));
    for (const range of ranges) {
      drawTicks(range, ticks.get(range.id));
      const side = rowOf(range.id).querySelector('.net-sside small');
      side.textContent = alone ? placeText(range) : answering(range, data.devices);
    }

    N.beam.draw(ranges);
    if (endedScan) {
      N.beam.wave(endedScan);
      endedScan = null;
    }
  }

  // --- clicks ---
  $('net-fold').addEventListener('click', () => {
    isOpen = !isOpen;
    R.store(STORE_KEY, isOpen ? 'open' : 'shut');
    draw(devices);
  });

  box.addEventListener('click', (event) => {
    const button = event.target.closest('[data-net-scanone]');
    const tick = event.target.closest('[data-net-cell]');
    if (button) {
      N.scanRange(button.dataset.netScanone);
    } else if (tick) {
      N.panel.toggle(tick.dataset.netCell);
    }
  });

  N.strips = {
    draw,
    rowOf,
    spanOf,
    noRangesText,
    // closed, and the beam went on to the next range
    followBeam() {
      if (!isOpen && (rangeAtBeam()?.id || '') !== aloneId) {
        draw(devices);
      }
    },
    waveNext(scan) {
      endedScan = scan;
    },
  };
})();
