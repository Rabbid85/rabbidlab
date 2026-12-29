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

  // --- the last hour on a card, as a curve ---
  function curve(points) {
    return points.map((point, i) => {
      if (i === 0) {
        return `M${move(point)}`;
      }
      const before = points[i - 1];
      const twoBefore = points[i - 2] || before;
      const after = points[i + 1] || point;
      const leave = [before[0] + (point[0] - twoBefore[0]) / 6, before[1] + (point[1] - twoBefore[1]) / 6];
      const arrive = [point[0] - (after[0] - before[0]) / 6, point[1] - (after[1] - before[1]) / 6];
      return `C${move(leave)} ${move(arrive)} ${move(point)}`;
    }).join('');
  }

  S.responseCurve = (recent) => {
    const replies = recent.filter((ms) => ms >= 0);
    const top = Math.max(...replies, 1) * 1.15;
    const bottom = replies.length ? Math.min(...replies) * 0.55 : 0;
    const step = 300 / (recent.length - 1);
    const height = (ms) => 31 - ((ms - bottom) / (top - bottom || 1)) * 25;

    const points = recent.map((ms, i) => [i * step, ms < 0 ? null : height(ms)]);
    const path = splitAtGaps(points).filter((run) => run.length > 1).map(curve).join('');
    return `
      <svg class="sn-trace" viewBox="0 0 300 34" preserveAspectRatio="none" aria-hidden="true">
        ${path ? `<path d="${path}"/>` : ''}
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
