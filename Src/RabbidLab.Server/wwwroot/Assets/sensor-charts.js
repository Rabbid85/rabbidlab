// The small line charts of a sensor. -1 is a check nobody answered, the line has a gap there
(() => {
  const R = window.RabbidLab;
  const { esc } = R;
  const S = R.sensors;

  const move = ([x, y]) => `${x.toFixed(1)} ${y.toFixed(1)}`;

  function splitAtGaps(points) {
    const runs = [[]];
    for (const point of points) {
      if (point[1] === null) {
        runs.push([]);
      } else {
        runs.at(-1).push(point);
      }
    }
    return runs;
  }

  // --- the last hour, in a row or in its window ---
  const lineBox = (path) => `
    <svg class="sn-line" viewBox="0 0 300 40" preserveAspectRatio="none" aria-hidden="true">${path}</svg>`;

  S.responseLine = ({ recent, status }) => {
    if (!recent.length || status === 'paused') {
      return `<div class="sn-chart">${lineBox('<path class="idle" d="M0 30H300"/>')}</div>`;
    }

    const top = Math.max(...recent, 1) * 1.25;
    const step = 300 / Math.max(recent.length - 1, 1);
    const points = recent.map((ms, i) => [i * step, ms < 0 ? null : 36 - (ms / top) * 30]);
    const path = splitAtGaps(points).flatMap((run) => run.map((point, i) => `${i ? 'L' : 'M'}${move(point)}`));

    // the line is replies, so it stays green while the sensor is down
    const color = status === 'down' || status === 'wait' ? 'up' : status;
    return `<div class="sn-chart s-${color}">${lineBox(`<path d="${path.join('')}"/>`)}</div>`;
  };

  // --- a thin line without numbers, null is a gap ---
  S.plainLine = (points) => {
    const numbers = points.filter((number) => number !== null);
    if (numbers.length < 2) {
      return '';
    }
    const low = Math.min(...numbers);
    const high = Math.max(...numbers);
    // or 2 to 3 % looks like a mountain
    const room = Math.max((high - low) * 0.2, high * 0.1, 0.5);
    const height = (number) => 38 - ((number - low + room) / (high - low + 2 * room)) * 36;
    const step = 300 / (points.length - 1);
    const runs = splitAtGaps(points.map((number, i) => [i * step, number === null ? null : height(number)]));
    const path = runs.filter((run) => run.length > 1).map((run) => `M${run.map(move).join('L')}`).join('');
    return `
      <svg class="sn-plain" viewBox="0 0 300 40" preserveAspectRatio="none" aria-hidden="true">
        <path d="${path}"/>
      </svg>`;
  };

  // --- the Charts view ---
  function filledRun(run) {
    const line = run.map((point) => move(point).replace(' ', ',')).join(' L');
    const [first] = run[0];
    const [last] = run.at(-1);
    return `
      <path class="a" d="M${first.toFixed(1)},40 L${line} L${last.toFixed(1)},40 Z"/>
      <path class="l" d="M${line}"/>`;
  }

  S.areaChart = ({ label, now, points, tone }) => {
    const numbers = points.filter((number) => number !== null);
    const low = Math.min(...numbers);
    const high = Math.max(...numbers);
    // some room above and below, or a reading that barely moves looks flat
    const room = (high - low) * 0.6 || high * 0.1 || 1;
    const bottom = Math.max(0, low - room);
    const top = high + room;

    const step = 160 / Math.max(points.length - 1, 1);
    const height = (number) => 38 - ((number - bottom) / (top - bottom)) * 34;
    const runs = splitAtGaps(points.map((number, i) => [i * step, number === null ? null : height(number)]));
    return `
      <div class="sn-area${tone ? ` ${tone}` : ''}">
        <span>${esc(label)} <b>${esc(now)}</b></span>
        <svg viewBox="0 0 160 40" preserveAspectRatio="none" aria-hidden="true">
          ${runs.filter((run) => run.length > 1).map(filledRun).join('')}
        </svg>
      </div>`;
  };
})();
