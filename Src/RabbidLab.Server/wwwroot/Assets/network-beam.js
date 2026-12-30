// Network: a scan on the strips, a beam that lights up what answers
(() => {
  const R = window.RabbidLab;
  const { $, count, toMs } = R;
  const N = R.network;
  const { toNumber, toText } = N.address;
  const { rowOf, spanOf } = N.strips;

  const SLOWEST = 9; // addresses a second
  const CATCH_UP = 1.5;
  const WAVE_STEP = 26; // ms between two ticks
  const WAVE_LONGEST = 1400;

  // by range: how far the beam got, and what each tick already did
  const beams = new Map();
  let answered = new Set(); // addresses that answered this scan, as numbers
  let frame = 0;
  let lastFrame = 0;

  const isScanned = (range) => !!N.data().scan?.ranges.includes(range.id);

  function beamOf(range) {
    const { started } = N.data().scan;
    if (beams.get(range.id)?.scan !== started) {
      beams.set(range.id, {
        scan: started,
        position: 0,
        ticksShown: 0,
        popped: new Set(),
        named: new Set(),
      });
    }
    return beams.get(range.id);
  }

  // how many addresses of a range the beam has passed
  function passed(range) {
    return Math.min(spanOf(range).addresses, Math.ceil(beamOf(range).position));
  }

  // --- in words ---
  // in one range, or in all of them
  function stillAsking(range) {
    const inRange = (address) => !range || N.address.contains(range.cidr, address);
    const names = N.data().scan.busy.filter(inRange).map((address) => {
      const device = N.devices().find((item) => item.ip === address);
      return device?.name ? `${device.name} (${address})` : address;
    });
    if (!names.length) {
      return range ? '' : 'Finishing up';
    }
    return `Identifying ${names.length > 2 ? count(names.length, 'device') : names.join(' and ')}`;
  }

  function progressText(range) {
    if (!isScanned(range)) {
      return '';
    }
    if (N.data().scan.identifying) {
      return stillAsking(range);
    }
    if (!range.at) {
      return 'Queued';
    }
    const { first, addresses } = spanOf(range);
    const done = passed(range);
    return done >= addresses ? 'Pinged' : toText(first + Math.max(1, done) - 1);
  }

  function scanText() {
    const { scan, ranges, lastScan } = N.data();
    if (!scan) {
      return lastScan ? `Last scan: ${N.words.ago(lastScan).replace('Just', 'just')}.` : 'Not scanned yet.';
    }

    const identified = `${scan.asked} of ${count(scan.found, 'device')} identified`;
    if (scan.identifying) {
      return `${stillAsking()} · ${identified}`;
    }
    const scanned = ranges.filter(isScanned);
    const total = scanned.reduce((sum, range) => sum + range.size, 0);
    const done = scanned.reduce((sum, range) => sum + passed(range), 0);
    const progress = `Scanning: ${done.toLocaleString()} of ${total.toLocaleString()} addresses`;
    return scan.found ? `${progress} · ${identified}` : progress;
  }

  function setText(element, text) {
    if (element.textContent !== text) {
      element.textContent = text;
    }
  }

  // --- what a tick does ---
  function play(tick, animation) {
    tick.classList.remove(animation);
    void tick.offsetWidth; // or it won't play twice
    tick.classList.add(animation);
  }

  function hasAnswered(from, perTick) {
    for (let number = from; number < from + perTick; number += 1) {
      if (answered.has(number)) {
        return true;
      }
    }
    return false;
  }

  function pop(tick, beam) {
    beam.popped.add(tick.dataset.n);
    tick.classList.remove('ahead');
    if (tick.classList.contains('free')) {
      tick.classList.add('found'); // we don't know what it is yet
    }
    play(tick, 'pop');
  }

  function clear(strip) {
    strip.querySelector('.net-beam').hidden = true;
    strip.querySelector('.net-track').hidden = true;
    for (const tick of strip.querySelectorAll('.ahead, .found')) {
      tick.classList.remove('ahead', 'found');
    }
  }

  function markTick(tick, { isReached, beam, perTick, since }) {
    const device = N.find(tick.dataset.netCell);
    const isUp = hasAnswered(Number(tick.dataset.n), perTick);
    const isNamed = !!device?.online && toMs(device.last) >= since;
    const isUnknown = !!device?.online && !isUp && !isNamed;

    tick.classList.toggle('ahead', !isReached || isUnknown);
    tick.classList.toggle('found', isReached && isUp && !device);
    // it answered after the beam went by
    if (isReached && isUp && !beam.popped.has(tick.dataset.n)) {
      pop(tick, beam);
    }
    if (isNamed && !beam.named.has(device.id)) {
      beam.named.add(device.id);
      if (isReached) {
        play(tick, 'lock');
      }
    }
  }

  // --- the beam ---
  function draw(ranges) {
    const { scan } = N.data();
    answered = new Set((scan?.up || []).map(toNumber));
    for (const range of ranges) {
      const row = rowOf(range.id);
      const strip = row.querySelector('.net-strip');
      setText(row.querySelector('.net-sprog'), progressText(range));
      if (!isScanned(range)) {
        clear(strip);
        continue;
      }
      const beam = beamOf(range);
      const { perTick } = spanOf(range);
      const since = toMs(scan.started);
      strip.querySelectorAll('[data-n]').forEach((tick, index) => {
        markTick(tick, { isReached: index < beam.ticksShown, beam, perTick, since });
      });
    }

    for (const button of document.querySelectorAll('[data-net-scanone]')) {
      button.disabled = !!scan || N.isActing();
    }
    if (scan && !frame) {
      lastFrame = performance.now();
      frame = requestAnimationFrame(glide);
    }
  }

  function reveal(tick, beam, perTick) {
    if (hasAnswered(Number(tick.dataset.n), perTick)) {
      pop(tick, beam);
    } else if (!N.find(tick.dataset.netCell)) {
      tick.classList.remove('ahead');
      play(tick, 'blip');
    }
  }

  function moveBeam(range, seconds) {
    const row = rowOf(range.id);
    if (!row) {
      return;
    }
    const { addresses, perTick } = spanOf(range);
    const beam = beamOf(range);
    const target = Math.min(range.at || 0, addresses);
    if (beam.position < target) {
      const speed = Math.max(SLOWEST, (target - beam.position) * CATCH_UP);
      beam.position = Math.min(target, beam.position + seconds * speed);
    }

    const strip = row.querySelector('.net-strip');
    const isGoing = !N.data().scan.identifying && beam.position > 0 && beam.position < addresses;
    strip.querySelector('.net-beam').hidden = !isGoing;
    strip.querySelector('.net-track').hidden = !isGoing;
    strip.style.setProperty('--x', `${((beam.position / addresses) * 100).toFixed(3)}%`);

    // the last tick may stand for fewer addresses
    const isAtEnd = beam.position >= addresses;
    const reached = isAtEnd ? Math.ceil(addresses / perTick) : Math.floor(beam.position / perTick);
    while (beam.ticksShown < reached) {
      reveal(strip.children[beam.ticksShown], beam, perTick);
      beam.ticksShown += 1;
    }
    setText(row.querySelector('.net-sprog'), progressText(range));
  }

  // the server says where the ping is once a second, in between the beam glides there
  function glide(now) {
    frame = 0;
    // nobody is looking, the next draw starts it again
    if (!N.data().scan || R.where()[0] !== 'network') {
      return;
    }
    const seconds = Math.min(0.1, (now - lastFrame) / 1000);
    lastFrame = now;
    for (const range of N.data().ranges.filter(isScanned)) {
      moveBeam(range, seconds);
    }
    setText($('net-when'), scanText());
    N.strips.followBeam();
    frame = requestAnimationFrame(glide);
  }

  // the scan is over, one wave across everything that answered
  function wave(scan) {
    for (const id of scan.ranges) {
      beams.delete(id);
      const ticks = rowOf(id)?.querySelectorAll('.net-u[data-net-cell]:not(.off)') || [];
      ticks.forEach((tick, index) => {
        tick.classList.remove('pop', 'lock');
        tick.style.setProperty('--w', `${Math.min(index * WAVE_STEP, WAVE_LONGEST)}ms`);
        play(tick, 'wave');
      });
    }
  }

  N.beam = { draw, wave, passed, progressText, scanText };
})();
