// Settings, Alert history: every alert, where it went and whether it got there
(() => {
  const R = window.RabbidLab;
  const built = R.builtInAlerts;
  const { $, esc, get, say, has } = R;

  const OUTCOMES = {
    sent: ['ok', 'Sent'],
    partial: ['held', 'Partially sent'],
    failed: ['bad', 'Failed'],
    held: ['held', 'Held (quiet hours)'],
  };

  const isShown = () => R.where()[0] === 'settings' && R.where()[1] === 'history' && has('sensors.alerts');
  let days = 7;
  let onlyFailed = false;
  let shown = null; // { url, alerts }

  function historyUrl() {
    const find = encodeURIComponent($('ah-find').value.trim());
    return onlyFailed
      ? `/api/alerts/history?days=30&failed=true&find=${find}`
      : `/api/alerts/history?days=${days}&find=${find}`;
  }

  async function read() {
    const url = historyUrl();
    return { url, alerts: await get(url) };
  }

  function rowHtml(sent) {
    const alert = built.find(sent.rule);
    const [look, outcome] = OUTCOMES[sent.outcome];
    const about = `${alert ? alert.name : 'Alert'} · to ${sent.to.join(', ') || 'no channels'}`;
    return `
      <div class="hrow">
        <time>${esc(R.clock(sent.at))}</time>
        ${built.picture(alert || built.find('sensor.down'), '')}
        <span class="w">
          <b>${esc(sent.title)}</b>
          <span>${esc(about)}</span>
          ${sent.why ? `<small>${esc(sent.why)}</small>` : ''}
        </span>
        <span class="${look}">${outcome}</span>
      </div>`;
  }

  function draw(answer) {
    // they picked something else meanwhile
    if (answer.url !== historyUrl()) {
      return;
    }
    shown = answer;
    say('ah-problem', '');

    const byDay = Map.groupBy(answer.alerts, (sent) => R.dayWord(sent.at));
    const lists = [...byDay].map(([day, alerts]) => `
      <p class="hday">${esc(day)}</p>
      <div class="hrows">${alerts.map(rowHtml).join('')}</div>`);
    const none = onlyFailed ? 'No failed alerts in the last 30 days.' : 'No alerts in this period.';
    $('ah-list').innerHTML = lists.join('') || `<p class="hint">${none}</p>`;
  }

  async function load() {
    for (const button of $('ah-range').querySelectorAll('button')) {
      const isOn = button.dataset.days ? !onlyFailed && Number(button.dataset.days) === days : onlyFailed;
      button.setAttribute('aria-pressed', String(isOn));
    }

    try {
      draw(await read());
    } catch (error) {
      shown = null;
      say('ah-problem', error.message);
      R.skeleton($('ah-list'), '');
    }
  }

  $('ah-range').addEventListener('click', ({ target }) => {
    const button = target.closest('button');
    if (!button) {
      return;
    }
    onlyFailed = !button.dataset.days;
    days = Number(button.dataset.days) || days;
    load();
  });

  let typing = 0;
  $('ah-find').addEventListener('input', () => {
    clearTimeout(typing);
    typing = setTimeout(load, 250);
  });

  document.addEventListener('rabbidlab:show', () => {
    if (isShown()) {
      load();
    }
  });
  R.live({
    page: isShown,
    every: 10000,
    read,
    now: () => shown,
    draw,
  });
})();
