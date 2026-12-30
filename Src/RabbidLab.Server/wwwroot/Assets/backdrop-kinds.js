// what moves behind the sign-in card. each kind gets the stage from backdrop.js and gives back setup() and frame()
// time and step are in seconds, gap is the ms since the last frame. resolution and fps are for the slow ones
(() => {
  const BLUE = [61, 127, 230];
  const VIOLET = [142, 82, 214];
  const PALE = [242, 243, 250];
  const CIRCLE = Math.PI * 2;

  const rgba = ([red, green, blue], alpha) => `rgba(${red},${green},${blue},${alpha})`;
  const make = (count, create) => Array.from({ length: count }, (_, index) => create(index));

  function fillCircle(pen, x, y, radius) {
    pen.beginPath();
    pen.arc(x, y, radius, 0, CIRCLE);
    pen.fill();
  }

  function strokeCircle(pen, x, y, radius) {
    pen.beginPath();
    pen.arc(x, y, radius, 0, CIRCLE);
    pen.stroke();
  }

  // --- tiles in the lab's colours, drifting slowly ---
  function squares(stage) {
    const { pen, tiles: colours } = stage;
    const AREA = 260 * 260; // about one on every
    const FEWEST = 20;
    let tiles = [];
    let most = 200;
    let slowFrames = 0;
    let startedAt = 0;
    let scale = 1;

    function kindOfTile() {
      if (stage.chance() < 0.18) {
        return 'dot';
      }
      return stage.chance() < 0.32 ? 'outline' : 'fill';
    }

    function makeTile(x, y) {
      // 0 is far away, 1 is near: bigger, brighter and faster
      const depth = stage.chance();
      const angle = stage.between(0, CIRCLE);
      const speed = 12 + depth * 22;
      return {
        x,
        y,
        base: 8 + depth * 18,
        kind: kindOfTile(),
        colour: colours[Math.floor(stage.chance() * colours.length)],
        speedX: Math.cos(angle) * speed,
        speedY: Math.sin(angle) * speed - 4,
        turn: stage.between(-0.6, 0.6),
        rotation: stage.between(0, CIRCLE),
        bob: stage.between(0, CIRCLE),
        alpha: 0.7 + depth * 0.3,
      };
    }

    // as many as fit, spread over a loose grid
    function fill() {
      const { width, height } = stage;
      scale = Math.min(1.8, Math.max(0.85, Math.min(width, height) / 900));
      const count = Math.min(most, Math.max(5, Math.round((width * height) / (AREA * scale))));
      const missing = count - tiles.length;
      if (missing <= 0) {
        tiles.length = count;
        return;
      }

      const columns = Math.max(1, Math.round(Math.sqrt((missing * width) / height)));
      const rows = Math.max(1, Math.ceil(missing / columns));
      const cells = [...Array(columns * rows).keys()].sort(() => stage.chance() - 0.5).slice(0, missing);
      for (const cell of cells) {
        const x = ((cell % columns) + stage.chance()) * (width / columns);
        const y = (Math.floor(cell / columns) + stage.chance()) * (height / rows);
        tiles.push(makeTile(x, y));
      }
    }

    // at 30 a second frames are about 33 ms apart
    function dropSomeWhenSlow(gap) {
      slowFrames = gap > 60 && gap < 250 ? slowFrames + 1 : Math.max(0, slowFrames - 1);
      if (slowFrames > 90 && tiles.length > FEWEST) {
        most = Math.max(FEWEST, Math.round(tiles.length * 0.8));
        tiles.length = most;
        slowFrames = 0;
      }
    }

    function wrap(value, end, margin) {
      if (value < -margin) {
        return end + margin;
      }
      return value > end + margin ? -margin : value;
    }

    function move(tile, size, step) {
      tile.x = wrap(tile.x + tile.speedX * scale * step, stage.width, size * 2);
      tile.y = wrap(tile.y + tile.speedY * scale * step, stage.height, size * 2);
      tile.rotation += tile.turn * step;
      tile.bob += step * 1.2;
    }

    function drawTile(tile, size, fade) {
      pen.save();
      pen.translate(tile.x, tile.y + Math.sin(tile.bob) * 5 * scale);
      pen.rotate(tile.rotation);
      pen.globalAlpha = tile.alpha * fade;
      pen.fillStyle = tile.colour;
      if (tile.kind === 'dot') {
        fillCircle(pen, 0, 0, size * 0.22);
        pen.restore();
        return;
      }

      pen.beginPath();
      pen.roundRect(-size / 2, -size / 2, size, size, size * 0.24);
      if (tile.kind === 'outline') {
        pen.lineWidth = 1.5;
        pen.strokeStyle = tile.colour;
        pen.stroke();
      } else {
        pen.fill();
      }
      pen.restore();
    }

    return {
      setup() {
        tiles = [];
        most = 200;
        slowFrames = 0;
        startedAt = performance.now();
        fill();
      },
      resize(oldWidth, oldHeight) {
        for (const tile of tiles) {
          tile.x *= stage.width / oldWidth;
          tile.y *= stage.height / oldHeight;
        }
        fill();
      },
      frame(time, step, gap) {
        dropSomeWhenSlow(gap);
        const isStill = stage.isStill();
        const fade = isStill ? 1 : Math.min(1, (performance.now() - startedAt) / 1200);
        for (const tile of tiles) {
          const size = tile.base * scale;
          if (!isStill) {
            move(tile, size, step);
          }
          drawTile(tile, size, fade);
        }
      },
    };
  }

  // --- the flask's bubbles, rising from the bottom ---
  function bubbles(stage) {
    const { pen, accent, line } = stage;
    let all = [];

    return {
      setup() {
        all = make(Math.max(8, Math.round(stage.width / 48)), () => ({
          x: stage.between(0, stage.width),
          y: stage.between(0, stage.height),
          radius: stage.between(3, 16),
          speed: stage.between(10, 40),
          phase: stage.between(0, 6),
          colour: stage.chance() < 0.25 ? line : accent,
          isOutline: stage.chance() < 0.4,
        }));
      },
      frame(time, step) {
        for (const bubble of all) {
          if (!stage.isStill()) {
            bubble.y -= bubble.speed * step;
            if (bubble.y < -20) {
              bubble.y = stage.height + 20;
              bubble.x = stage.between(0, stage.width);
            }
          }

          const x = bubble.x + Math.sin(time * 1.3 + bubble.phase) * 6;
          const alpha = 0.15 + 0.5 * (bubble.y / stage.height);
          if (bubble.isOutline) {
            pen.strokeStyle = rgba(bubble.colour, alpha);
            pen.lineWidth = 1.5;
            strokeCircle(pen, x, bubble.y, bubble.radius);
          } else {
            pen.fillStyle = rgba(bubble.colour, alpha * 0.6);
            fillCircle(pen, x, bubble.y, bubble.radius);
          }
        }
      },
    };
  }

  // --- big soft lights ---
  function glass(stage) {
    const { pen, accent, line } = stage;
    let lights = [];

    return {
      // soft all over, a quarter of the pixels is enough
      resolution: 0.25,
      fps: 12,
      setup() {
        lights = [accent, BLUE, VIOLET, line, accent].map((colour, index) => ({
          colour,
          x: stage.between(0, stage.width),
          y: stage.between(0, stage.height),
          radius: stage.between(0.28, 0.45) * Math.max(stage.width, stage.height),
          swayX: stage.between(-1, 1),
          swayY: stage.between(-1, 1),
          phase: index,
        }));
      },
      frame(time) {
        const { width, height } = stage;
        pen.globalCompositeOperation = 'lighter';
        for (const light of lights) {
          const x = light.x + Math.sin(time * 0.05 + light.phase) * width * 0.18 * light.swayX;
          const y = light.y + Math.cos(time * 0.04 + light.phase * 2) * height * 0.18 * light.swayY;
          const glow = pen.createRadialGradient(x, y, 0, x, y, light.radius);
          glow.addColorStop(0, rgba(light.colour, 0.22));
          glow.addColorStop(1, rgba(light.colour, 0));
          pen.fillStyle = glow;
          pen.fillRect(0, 0, width, height);
        }
        pen.globalCompositeOperation = 'source-over';
      },
    };
  }

  // --- points that link up when they're near, with a pulse along a link now and then ---
  function net(stage) {
    const { pen, accent, line } = stage;
    const NEAR = 150;
    let points = [];
    let pulses = [];

    function move(point, step) {
      point.x = (point.x + point.speedX * step * 60 + stage.width) % stage.width;
      point.y = (point.y + point.speedY * step * 60 + stage.height) % stage.height;
    }

    function drawLink(from, to) {
      const x = from.x - to.x;
      const y = from.y - to.y;
      // the square root is the slow part
      if (Math.abs(x) > NEAR || Math.abs(y) > NEAR) {
        return;
      }
      const distance = Math.sqrt(x * x + y * y);
      if (distance > NEAR) {
        return;
      }

      pen.strokeStyle = rgba(accent, (1 - distance / NEAR) * 0.22);
      pen.beginPath();
      pen.moveTo(from.x, from.y);
      pen.lineTo(to.x, to.y);
      pen.stroke();
      if (!stage.isStill() && stage.chance() < 0.0004) {
        pulses.push({ from, to, done: 0 });
      }
    }

    function drawPulse({ from, to, done }) {
      pen.fillStyle = rgba(line, 1 - done * 0.6);
      fillCircle(pen, from.x + (to.x - from.x) * done, from.y + (to.y - from.y) * done, 2.5);
    }

    function drawPoint(point) {
      pen.fillStyle = rgba(point.colour, 0.7);
      pen.beginPath();
      pen.roundRect(point.x - 2.5, point.y - 2.5, 5, 5, 1.5);
      pen.fill();
    }

    return {
      setup() {
        points = make(Math.max(8, Math.round((stage.width * stage.height) / 26000)), () => ({
          x: stage.between(0, stage.width),
          y: stage.between(0, stage.height),
          speedX: stage.between(-0.15, 0.15),
          speedY: stage.between(-0.15, 0.15),
          colour: stage.chance() < 0.2 ? BLUE : accent,
        }));
        pulses = [];
      },
      frame(time, step) {
        if (!stage.isStill()) {
          points.forEach((point) => move(point, step));
        }

        pen.lineWidth = 1;
        for (let first = 0; first < points.length; first += 1) {
          for (let second = first + 1; second < points.length; second += 1) {
            drawLink(points[first], points[second]);
          }
        }

        for (const pulse of pulses) {
          pulse.done += step * 0.8;
        }
        pulses = pulses.filter((pulse) => pulse.done < 1);
        pulses.forEach(drawPulse);
        points.forEach(drawPoint);
      },
    };
  }

  // --- soft dots, drifting and blinking ---
  function fireflies(stage) {
    const { pen, accent, line } = stage;
    const SIZE = 72;
    let flies = [];

    // each colour's glow is drawn once and stamped from then on
    function makeGlow(colour) {
      const canvas = document.createElement('canvas');
      canvas.width = SIZE;
      canvas.height = SIZE;
      const glowPen = canvas.getContext('2d');
      const middle = SIZE / 2;
      const glow = glowPen.createRadialGradient(middle, middle, 0, middle, middle, middle);
      glow.addColorStop(0, rgba(colour, 0.55));
      glow.addColorStop(1, rgba(colour, 0));
      glowPen.fillStyle = glow;
      glowPen.fillRect(0, 0, SIZE, SIZE);
      return canvas;
    }
    const glows = { blue: makeGlow(BLUE), line: makeGlow(line), accent: makeGlow(accent) };

    function pickGlow() {
      if (stage.chance() < 0.25) {
        return glows.blue;
      }
      return stage.chance() < 0.5 ? glows.line : glows.accent;
    }

    function move(fly, time, step) {
      fly.angle += Math.sin(time * 0.3 + fly.phase) * step * 0.8;
      fly.x = (fly.x + Math.cos(fly.angle) * fly.speed * step * 30 + stage.width) % stage.width;
      fly.y = (fly.y + Math.sin(fly.angle) * fly.speed * step * 30 + stage.height) % stage.height;
    }

    return {
      setup() {
        flies = make(Math.max(8, Math.round((stage.width * stage.height) / 30000)), () => ({
          x: stage.between(0, stage.width),
          y: stage.between(0, stage.height),
          angle: stage.between(0, 6),
          speed: stage.between(0.2, 0.6),
          phase: stage.between(0, 6),
          glow: pickGlow(),
        }));
      },
      frame(time, step) {
        pen.globalCompositeOperation = 'lighter';
        for (const fly of flies) {
          if (!stage.isStill()) {
            move(fly, time, step);
          }
          pen.globalAlpha = 0.25 + 0.75 * Math.max(0, Math.sin(time * 0.8 + fly.phase));
          pen.drawImage(fly.glow, fly.x - 18, fly.y - 18, 36, 36);
        }
        pen.globalAlpha = 1;
        pen.globalCompositeOperation = 'source-over';
      },
    };
  }

  // --- thin streams of small bubbles ---
  function fizz(stage) {
    const { pen, accent, line } = stage;
    let streams = [];
    let drops = [];

    function makeDrop(stream, y) {
      return {
        x: stream.x + stage.between(-2, 2),
        y,
        speedX: stage.between(-9, 9),
        radius: stage.chance() < 0.05 ? stage.between(3.5, 6) : stage.between(1.2, 2.6),
        speed: stage.between(60, 120),
        phase: stage.between(0, 6),
        colour: stage.chance() < 0.5 ? line : accent,
      };
    }

    // already on its way up, so the first frame isn't empty
    function makeRisenDrop(stream) {
      const drop = makeDrop(stream, stage.between(0, stage.height));
      drop.x += drop.speedX * ((stage.height - drop.y) / drop.speed);
      return drop;
    }

    function pour(stream, time, step) {
      stream.x = stream.home + Math.sin(time * 0.07 + stream.phase) * 40;
      stream.due += stream.rate * step;
      while (stream.due > 1) {
        stream.due -= 1;
        drops.push(makeDrop(stream, stage.height + 4));
      }
    }

    return {
      setup() {
        const count = Math.max(3, Math.round(stage.width / 180));
        streams = make(count, (index) => {
          const x = ((index + stage.between(0.25, 0.75)) * stage.width) / count;
          return { x, home: x, rate: stage.between(0.8, 2), due: 0, phase: stage.between(0, 6) };
        });
        drops = streams.flatMap((stream) => make(Math.round(stream.rate * 9), () => makeRisenDrop(stream)));
      },
      frame(time, step) {
        const isStill = stage.isStill();
        if (!isStill) {
          streams.forEach((stream) => pour(stream, time, step));
        }

        pen.lineWidth = 1.2;
        for (const drop of drops) {
          if (!isStill) {
            drop.y -= drop.speed * step * (1 + drop.radius * 0.05);
            drop.x += drop.speedX * step;
          }
          pen.strokeStyle = rgba(drop.colour, Math.min(1, drop.y / stage.height) * 0.75);
          strokeCircle(pen, drop.x + Math.sin(time * 2.4 + drop.phase) * 3, drop.y, drop.radius);
        }
        drops = drops.filter((drop) => drop.y > -10);
      },
    };
  }

  // --- blobs of liquid, rising, sinking and running into each other ---
  function lava(stage) {
    const { pen, accent } = stage;
    const QUARTER = 0.25;
    let blobs = [];

    return {
      // blurred anyway
      resolution: QUARTER,
      fps: 20,
      setup() {
        blobs = make(9, (index) => ({
          x: stage.between(0.1, 0.9),
          y: stage.between(0, 1),
          radius: stage.between(0.07, 0.14),
          speed: stage.between(0.015, 0.04) * (index % 2 ? 1 : -1),
          phase: stage.between(0, 6),
          colour: [BLUE, accent, VIOLET][index % 3],
        }));
      },
      frame(time) {
        const { width, height } = stage;
        pen.save();
        // in canvas pixels, and there's only a quarter of them
        pen.filter = `blur(${(26 * stage.zoom * QUARTER).toFixed(1)}px)`;
        for (const blob of blobs) {
          const x = blob.x + Math.sin(time * 0.2 + blob.phase) * 0.05;
          const y = (((blob.y + time * blob.speed) % 1.3) + 1.3) % 1.3 - 0.15;
          const radius = blob.radius * Math.min(width, height) * (1 + Math.sin(time * 0.5 + blob.phase) * 0.15);
          pen.fillStyle = rgba(blob.colour, 0.55);
          fillCircle(pen, x * width, y * height, radius);
        }
        pen.restore();
      },
    };
  }

  // --- stars, and a shooting star once in a while ---
  function stars(stage) {
    const { pen, line } = stage;
    const TAIL = 180;
    const SHOT_TIME = 0.9;
    let all = [];
    let shot = null;
    let nextShot = 0;

    function pickColour() {
      if (stage.chance() < 0.15) {
        return line;
      }
      return stage.chance() < 0.2 ? BLUE : PALE;
    }

    function move(star, step) {
      star.x -= (2 + star.depth * 9) * step;
      if (star.x < -2) {
        star.x = stage.width + 2;
        star.y = stage.between(0, stage.height);
      }
    }

    function drawStar(star, time) {
      const twinkle = 0.55 + 0.45 * Math.sin(time * (0.8 + star.depth * 2) + star.phase);
      pen.globalAlpha = Math.min(1, (0.4 + 0.6 * star.depth) * twinkle);
      pen.fillStyle = star.colour;
      fillCircle(pen, star.x, star.y, 0.8 + star.depth * 1.6);
    }

    function drawShot() {
      const distance = shot.age * 900;
      const x = shot.x + Math.cos(shot.angle) * distance;
      const y = shot.y + Math.sin(shot.angle) * distance;
      const endX = x - Math.cos(shot.angle) * TAIL;
      const endY = y - Math.sin(shot.angle) * TAIL;
      const fade = Math.max(0, 1 - shot.age / SHOT_TIME);

      const tail = pen.createLinearGradient(x, y, endX, endY);
      tail.addColorStop(0, rgba(PALE, 0.9 * fade));
      tail.addColorStop(0.3, rgba(line, 0.5 * fade));
      tail.addColorStop(1, rgba(line, 0));
      pen.strokeStyle = tail;
      pen.lineWidth = 2;
      pen.lineCap = 'round';
      pen.beginPath();
      pen.moveTo(x, y);
      pen.lineTo(endX, endY);
      pen.stroke();
    }

    function shoot(step) {
      nextShot -= step;
      if (!shot && nextShot <= 0) {
        shot = {
          x: stage.between(stage.width * 0.35, stage.width * 0.95),
          y: stage.between(0, stage.height * 0.35),
          age: 0,
          angle: stage.between(2.45, 2.75),
        };
      }
      if (!shot) {
        return;
      }
      shot.age += step;
      drawShot();
      if (shot.age > SHOT_TIME) {
        shot = null;
        nextShot = stage.between(12, 22);
      }
    }

    return {
      setup() {
        all = make(Math.max(24, Math.round((stage.width * stage.height) / 20000)), () => ({
          x: stage.between(0, stage.width),
          y: stage.between(0, stage.height),
          depth: stage.chance(),
          phase: stage.between(0, 6),
          colour: rgba(pickColour(), 1),
        }));
        shot = null;
        nextShot = stage.between(4, 8);
      },
      frame(time, step) {
        const isStill = stage.isStill();
        for (const star of all) {
          if (!isStill) {
            move(star, step);
          }
          drawStar(star, time);
        }
        pen.globalAlpha = 1;
        if (!isStill) {
          shoot(step);
        }
      },
    };
  }

  // --- sparks off the flask's burner ---
  function embers(stage) {
    const { pen, accent, line } = stage;
    let sparks = [];

    function makeSpark(y) {
      return {
        x: stage.between(0, stage.width),
        y,
        speed: stage.between(25, 75),
        drift: stage.between(-14, 14),
        phase: stage.between(0, 6),
        radius: stage.between(1, 2.6),
        colour: rgba(stage.chance() < 0.5 ? line : accent, 1),
      };
    }

    function move(spark, time, step) {
      spark.y -= spark.speed * step;
      spark.x += (spark.drift + Math.sin(time * 1.7 + spark.phase) * 12) * step;
      if (spark.y < -10) {
        Object.assign(spark, makeSpark(stage.height + stage.between(0, 40)));
      }
    }

    return {
      setup() {
        sparks = make(Math.round(stage.width / 9), () => makeSpark(stage.between(0, stage.height)));
      },
      frame(time, step) {
        pen.globalCompositeOperation = 'lighter';
        for (const spark of sparks) {
          if (!stage.isStill()) {
            move(spark, time, step);
          }
          const flicker = 0.6 + 0.4 * Math.sin(time * 9 + spark.phase * 3);
          const alpha = Math.min(1, Math.max(0, spark.y / stage.height) ** 0.8) * flicker;
          pen.globalAlpha = alpha * 0.22;
          pen.fillStyle = spark.colour;
          fillCircle(pen, spark.x, spark.y, spark.radius * 4);
          pen.globalAlpha = alpha * 0.9;
          pen.fillStyle = '#FFECE2';
          fillCircle(pen, spark.x, spark.y, spark.radius);
        }
        pen.globalAlpha = 1;
        pen.globalCompositeOperation = 'source-over';
      },
    };
  }

  window.RabbidLabBackdropKinds = {
    squares,
    bubbles,
    glass,
    net,
    fireflies,
    fizz,
    lava,
    stars,
    embers,
  };
})();
