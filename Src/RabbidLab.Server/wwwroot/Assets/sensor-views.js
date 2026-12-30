// The Map and Charts views of the Sensors page, and the small pictures in its View list
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, options } = R;
  const S = R.sensors;

  const COLOR_KEY = 'rabbidlab.sensors.colour';

  const lastNumber = (sensor, key) => sensor.series[key]?.at(-1) ?? null;
  const between = (number) => Math.max(0, Math.min(100, number));

  // what the map can be coloured by, heat goes from 0 to 100
  const COLORINGS = [
    {
      key: 'ms',
      name: 'Response time',
      valueOf: (sensor) => (S.isTimed(sensor) ? sensor.ms : null),
      heat: (ms) => between((Math.log10(ms + 1) / 3) * 100),
      text: S.milliseconds,
      cold: 'Fast',
      hot: 'Slow',
    },
    {
      key: 'temps',
      name: 'Temperature',
      valueOf: (sensor) => lastNumber(sensor, 'temps'),
      heat: (degrees) => between(((degrees - 20) / 60) * 100),
      text: (degrees) => `${Math.round(degrees)} °C`,
      cold: 'Cool',
      hot: 'Hot',
    },
    {
      key: 'space',
      name: 'Free space',
      valueOf: (sensor) => lastNumber(sensor, 'space'),
      heat: (free) => 100 - free,
      text: (free) => `${Math.round(free)}% free`,
      cold: 'Most free',
      hot: 'Least free',
    },
    {
      key: 'cpu',
      name: 'CPU',
      valueOf: (sensor) => lastNumber(sensor, 'cpu'),
      heat: between,
      text: (used) => `${Math.round(used)}%`,
      cold: 'Idle',
      hot: 'Busy',
    },
    {
      key: 'battery',
      name: 'Battery',
      valueOf: (sensor) => lastNumber(sensor, 'battery'),
      heat: (charge) => 100 - charge,
      text: (charge) => `${Math.round(charge)}%`,
      cold: 'Full',
      hot: 'Empty',
    },
  ];
  let colorBy = R.stored(COLOR_KEY) || 'state';

  // --- map ---
  const heatColor = (heat) => `hsl(${Math.round(140 - heat * 1.35)} 62% ${Math.round(34 + heat * 0.08)}%)`;

  function hexagonLook(sensor) {
    const coloring = COLORINGS.find(({ key }) => key === colorBy);
    if (!coloring) {
      return { look: `s-${sensor.status}`, text: S.statusName(sensor), heat: '' };
    }
    if (!S.answers(sensor)) {
      return { look: 'none', text: 'No reading', heat: '' };
    }

    const value = coloring.valueOf(sensor);
    if (value === null) {
      return { look: 'none', text: 'Not reported', heat: '' };
    }
    return { look: 'heat', text: coloring.text(value), heat: ` data-heat="${heatColor(coloring.heat(value))}"` };
  }

  function hexagon(sensor) {
    const { look, text, heat } = hexagonLook(sensor);
    return `
      <button type="button" class="sn-hex ${look}" data-open="${esc(sensor.id)}"${heat} data-tip="${esc(sensor.name)}">
        <span>
          <b>${esc(sensor.name)}</b>
          <small>${esc(text)}</small>
        </span>
      </button>`;
  }

  const STATE_LEGEND = `
    <i class="s-up"></i>Up
    <i class="s-warn"></i>Warning
    <i class="s-down"></i>Down
    <i class="none"></i>Paused or pending`;

  let drawnBar = '';

  S.drawMapBar = (isShown) => {
    const bar = $('sn-mapbar');
    bar.hidden = !isShown;
    if (!isShown) {
      return;
    }

    const reported = COLORINGS.filter(({ valueOf }) => S.all.some((sensor) => valueOf(sensor) !== null));
    const coloring = reported.find(({ key }) => key === colorBy);
    if (!coloring) {
      colorBy = 'state';
    }

    const choices = [['state', 'State'], ...reported.map(({ key, name }) => [key, name])];
    const legend = coloring
      ? `${coloring.cold}<i class="ramp"></i>${coloring.hot}<i class="none"></i>Not reported`
      : STATE_LEGEND;
    const html = `
      <label for="sn-colour">Colour by</label>
      <select id="sn-colour">${options(choices, colorBy)}</select>
      <span class="sn-legend">${legend}</span>`;
    // drawing it again would shut the open list
    if (html !== drawnBar) {
      bar.innerHTML = html;
      drawnBar = html;
    }
  };

  $('sn-mapbar').addEventListener('change', (e) => {
    colorBy = e.target.value;
    R.store(COLOR_KEY, colorBy);
    S.draw();
  });

  // --- charts ---
  S.quiet = (text) => `<span class="sn-quiet">${esc(text)}</span>`;

  const face = (sensor) => `
    <span class="sn-face${S.linkIcons[sensor.id] ? '' : ' glyph'}">
      ${S.picture(sensor)}
      <i class="sn-badge">${svg(S.STATUSES[sensor.status].icon)}</i>
    </span>`;

  const title = (sensor) => `
    <span class="sn-title">
      <b>${esc(sensor.name)}</b>
      ${sensor.status === 'up' ? '' : `<em>${S.statusName(sensor)}</em>`}
    </span>`;

  const TONES = { bad: 'bad', warn: 'warn' };

  function responseChart(sensor) {
    const isDown = sensor.status === 'down';
    return S.areaChart({
      label: 'Response',
      now: isDown || sensor.ms === null ? 'No reply' : S.milliseconds(sensor.ms),
      points: sensor.recent.map((ms) => (ms < 0 ? null : ms)),
      tone: isDown ? 'bad' : TONES[sensor.status],
    });
  }

  function readingChart(sensor, { key, name }) {
    const points = sensor.series[key] || [];
    if (points.length < 2) {
      return '';
    }
    const part = (sensor.parts || []).find((other) => other.key === key);
    return S.areaChart({
      label: name,
      now: `${Math.round(points.at(-1))}${key === 'temps' ? ' °C' : '%'}`,
      points,
      tone: TONES[part?.state],
    });
  }

  function charts(sensor) {
    const numbers = COLORINGS.filter(({ key }) => key !== 'ms').map((coloring) => readingChart(sensor, coloring));
    const hasReplies = S.isTimed(sensor) && sensor.recent.filter((ms) => ms >= 0).length > 1;
    const drawn = (hasReplies ? responseChart(sensor) : '') + numbers.join('');
    if (drawn || !sensor.parts?.length) {
      return drawn || S.quiet(S.reading(sensor));
    }

    return S.quiet(sensor.parts.map(({ name, now }) => `${name}: ${now}`).join(', '));
  }

  const chartRow = (sensor) => `
    <div class="sn-crow s-${sensor.status}" data-open="${esc(sensor.id)}">
      <button type="button" class="sn-cname" aria-label="${esc(sensor.name)}">
        ${face(sensor)}
        <span class="sn-main">
          ${title(sensor)}
          <small>${esc(`${S.checkName(sensor)} · ${S.address(sensor)}`)}</small>
        </span>
      </button>
      <span class="sn-areas">${charts(sensor)}</span>
    </div>`;

  // --- a group's sensors in one of the views, or its devices ---
  S.inView = (view, items) => {
    switch (view) {
      case 'map':
        return `<div class="sn-hexes">${items.map(hexagon).join('')}</div>`;
      case 'charts':
        return `<div class="sn-crows">${items.map(chartRow).join('')}</div>`;
      case 'grid':
        return S.grid.table(items);
      default:
        return `<div class="sn-devs">${items.map(S.deviceView).join('')}</div>`;
    }
  };

  const smallRow = (sensor) => `
    <div class="s-${sensor.status}">
      <b>${esc(sensor.name)}</b>
      <span>${esc(S.checkName(sensor))}</span>
      <span>${esc(S.statusName(sensor))}</span>
    </div>`;

  // your own biggest group, drawn small
  S.smallView = (view) => {
    if (view === 'devices') {
      const devices = S.devices().toSorted((a, b) => Number(b.hasReading) - Number(a.hasReading));
      return `<div class="sn-scale wide">${S.inView(view, devices.slice(0, 3))}</div>`;
    }

    const groups = [...S.groups, ''].map((group) => S.all.filter((sensor) => (sensor.group || '') === group));
    const biggest = groups.reduce((best, sensors) => (sensors.length > best.length ? sensors : best), []);
    const shown = biggest.slice(0, view === 'charts' ? 4 : 8);
    // the grid stays out of it, it only knows one table
    const html = view === 'grid' ? `<div class="sn-minirows">${shown.map(smallRow).join('')}</div>` : S.inView(view, shown);
    return `<div class="sn-scale">${html}</div>`;
  };
})();
