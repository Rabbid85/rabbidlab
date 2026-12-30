// what moves behind the sign-in card, chosen under Settings > Appearance. the drawings are in backdrop-kinds.js.
// with reduced motion it's one still picture
(() => {
  const NAMES = [
    ['none', 'None'],
    ['squares', 'Squares'],
    ['bubbles', 'Bubbles'],
    ['glass', 'Glass'],
    ['net', 'Network'],
    ['fireflies', 'Fireflies'],
    ['fizz', 'Fizz'],
    ['lava', 'Lava lamp'],
    ['stars', 'Starfield'],
    ['embers', 'Embers'],
  ];
  const STILL_AT = 8; // the second a still picture is taken at

  const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
  const isStill = () => reducedMotion.matches;

  // --- the page's colours ---
  // one painted pixel turns any css colour into numbers, mixed ones come back as color(srgb ...)
  const pixel = document.createElement('canvas').getContext('2d', { willReadFrequently: true });

  function readColours() {
    const probe = document.createElement('i');
    probe.hidden = true;
    document.body.append(probe);

    function read(colour) {
      probe.style.color = colour;
      pixel.clearRect(0, 0, 1, 1);
      pixel.fillStyle = '#000';
      pixel.fillStyle = getComputedStyle(probe).color;
      pixel.fillRect(0, 0, 1, 1);
      return [...pixel.getImageData(0, 0, 1, 1).data.slice(0, 3)];
    }

    const tiles = window.RabbidLabColours?.tiles || ['var(--accent)'];
    const colours = {
      accent: read('var(--accent)'),
      line: read('var(--accent-line)'),
      tiles: tiles.map((tile) => `rgba(${read(tile).join(',')},1)`),
    };
    probe.remove();
    return colours;
  }

  // --- the same picture after a resize ---
  // random numbers in a fixed order while a drawing is set up, so dragging the window edge doesn't make it jump
  function makeChance() {
    const seed = Math.floor(Math.random() * 2147483646) + 1;
    let number = 0;
    let isSeeded = false;

    function chance() {
      if (!isSeeded) {
        return Math.random();
      }
      number = (number * 16807) % 2147483647;
      return number / 2147483647;
    }

    function repeat(work) {
      number = seed;
      isSeeded = true;
      try {
        work();
      } finally {
        isSeeded = false;
      }
    }
    return { chance, repeat };
  }

  // --- one drawing on one canvas ---
  // width: draw as if the canvas were that wide, for the small preview
  // fit: draw at 4K and scale it down, so smaller screens show the same detail
  // clear: gives the box on screen the drawing fades out around, or null
  // gives back a function that stops it, and its draw() draws it now
  function run(canvas, kind, { width = 0, fit = false, clear = null } = {}) {
    const pen = canvas.getContext('2d');
    const { chance, repeat } = makeChance();
    const stage = {
      pen,
      ...readColours(),
      width: 0,
      height: 0,
      zoom: 1,
      isStill,
      chance,
      between: (low, high) => low + chance() * (high - low),
    };
    const drawing = window.RabbidLabBackdropKinds[kind]?.(stage);
    // a timer waits between frames, or a 144 Hz screen would wake the page for every one
    const gap = 1000 / (drawing?.fps || 30) - 4;
    let isReady = false; // a hidden canvas has no size yet
    let isStopped = false;
    let isOnScreen = true;
    let frame = 0;
    let timer = 0;
    let lastFrame = performance.now();
    let cleared = 0;

    function zoomFor(shownWidth, ratio) {
      if (!shownWidth) {
        return 1;
      }
      if (width) {
        return shownWidth / width;
      }
      // never under 0.6 of a real pixel
      return fit ? Math.min(1, Math.max(shownWidth / 3840, 0.6 / ratio)) : 1;
    }

    function fitCanvas() {
      const ratio = Math.min(devicePixelRatio || 1, 2) * (drawing?.resolution || 1);
      const { clientWidth, clientHeight } = canvas;
      stage.zoom = zoomFor(clientWidth, ratio);
      stage.width = clientWidth / stage.zoom;
      stage.height = clientHeight / stage.zoom;
      canvas.width = Math.round(clientWidth * ratio);
      canvas.height = Math.round(clientHeight * ratio);
      pen.setTransform(ratio * stage.zoom, 0, 0, ratio * stage.zoom, 0, 0);
    }

    // rubbed out rather than painted over, that would show as faint rings
    function clearAround(step) {
      const box = clear();
      if (!box) {
        return;
      }

      cleared = isStill() ? 1 : Math.min(1, cleared + step * 2);
      const place = canvas.getBoundingClientRect();
      const x = (box.left + box.right) / 2 - place.left;
      const y = (box.top + box.bottom) / 2 - place.top;
      const fade = pen.createRadialGradient(0, 0, 0, 0, 0, 1);
      fade.addColorStop(0.55, `rgba(0,0,0,${cleared})`);
      fade.addColorStop(1, 'rgba(0,0,0,0)');
      pen.save();
      pen.translate(x / stage.zoom, y / stage.zoom);
      pen.scale((box.right - box.left) / 2 / stage.zoom, (box.bottom - box.top) / 2 / stage.zoom);
      pen.globalCompositeOperation = 'destination-out';
      pen.fillStyle = fade;
      pen.fillRect(-1, -1, 2, 2);
      pen.restore();
    }

    function draw(time, step, sinceLast) {
      pen.clearRect(0, 0, stage.width, stage.height);
      if (isReady) {
        drawing.frame(time, step, sinceLast);
      }
      if (clear) {
        clearAround(step);
      }
    }

    function setUp() {
      if (!drawing || !stage.width || !stage.height) {
        return false;
      }
      repeat(drawing.setup);
      isReady = true;
      return true;
    }

    function resize() {
      const { width: oldWidth, height: oldHeight } = stage;
      fitCanvas();
      if (drawing?.resize && isReady && oldWidth && oldHeight && stage.width && stage.height) {
        drawing.resize(oldWidth, oldHeight);
      } else if (!setUp()) {
        return;
      }
      draw(STILL_AT, 0, 16);
    }

    // --- moving ---
    function onFrame(now) {
      frame = 0;
      if (isStopped || !isOnScreen || isStill()) {
        return;
      }
      const sinceLast = now - lastFrame;
      lastFrame = now;
      draw(now / 1000, Math.min(0.05, sinceLast / 1000), sinceLast);
      timer = setTimeout(askForFrame, gap);
    }

    function askForFrame() {
      timer = 0;
      if (!isStopped && isOnScreen) {
        frame = requestAnimationFrame(onFrame);
      }
    }

    function move() {
      if (!drawing || !isOnScreen || isStill() || frame || timer) {
        return;
      }
      lastFrame = performance.now();
      frame = requestAnimationFrame(onFrame);
    }

    function onMotionChange() {
      if (isStill()) {
        draw(performance.now() / 1000, 0, 16);
      } else {
        move();
      }
    }

    fitCanvas();
    setUp();
    draw(STILL_AT, 0, 16);

    const sizeWatch = new ResizeObserver(resize);
    sizeWatch.observe(canvas);
    // one batch can hold several reports, the last one is where it is now
    const screenWatch = new IntersectionObserver((reports) => {
      isOnScreen = reports.at(-1).isIntersecting;
      move();
    });
    screenWatch.observe(canvas);
    reducedMotion.addEventListener('change', onMotionChange);
    move();

    function stop() {
      isStopped = true;
      reducedMotion.removeEventListener('change', onMotionChange);
      cancelAnimationFrame(frame);
      clearTimeout(timer);
      sizeWatch.disconnect();
      screenWatch.disconnect();
      pen.setTransform(1, 0, 0, 1, 0, 0);
      pen.clearRect(0, 0, canvas.width, canvas.height);
    }
    // for a page that just moved the box it fades out around
    stop.draw = () => draw(performance.now() / 1000, 0, 16);
    return stop;
  }

  // --- one drawing at a time ---
  // gives back show(kind). it swaps the drawing for another kind, and when the accent or the theme changed
  function on(canvas, options) {
    let stop = null;
    let shown = '';
    return function show(kind) {
      const page = document.documentElement;
      const accent = getComputedStyle(page).getPropertyValue('--accent');
      const wanted = `${kind}|${accent}|${page.dataset.theme || ''}`;
      if (wanted === shown) {
        return;
      }
      shown = wanted;
      stop?.();
      stop = run(canvas, kind, options);
    };
  }

  window.RabbidLabBackdrop = { KINDS: NAMES, run, on };
})();
