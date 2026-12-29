// The alert type of a sensor or a watched link. links.js uses R.watchLink for both of its windows
(() => {
  const R = window.RabbidLab;
  const { $, has, mins, settingRow, options, esc } = R;
  const S = R.sensors;

  const NEW_TYPE = ' new';
  const REMINDERS = { 60: 'hour', 360: '6 hours', 1440: 'day' };

  // --- in words ---
  function alertWords({ after, again, back, to }) {
    if (!to.length) {
      return 'No notification channels are set, so nobody is told when it goes down.';
    }
    const channels = has('sensors.alerts') && R.channels.list() ? R.channels.names(to) : '';
    const wait = after ? `After ${mins(after)} down` : 'As soon as it is down';
    const sent = channels ? `goes to ${channels}` : 'is sent';
    const reminder = again ? `, and again every ${REMINDERS[again]} until it is back up` : '';
    return `${wait}, an alert ${sent}${reminder}.${back ? ' Another is sent when it is back up.' : ''}`;
  }

  function typeWords(id) {
    const type = S.findType(id);
    return type ? alertWords(type) : 'No alerts. Status is shown on this page only.';
  }

  // --- choosing one ---
  S.alertTypeRow = (id) => {
    const choices = [
      ...S.types.map((type) => [type.id, type.name]),
      ['none', 'No alert'],
    ];
    const makeNew = has('sensors.alerts') ? R.newChoice(NEW_TYPE, 'New alert type…') : '';
    return settingRow('Alert type', esc(typeWords(id)), `
      <select data-al="type" aria-label="Alert type">${makeNew}${options(choices, id)}</select>`);
  };

  S.pickAlertType = (select, current, pick) => {
    if (select.value !== NEW_TYPE) {
      pick(select.value);
      return;
    }

    // the old one stays until the new one is saved
    select.value = current;
    R.alertTypes.open('', async (id) => {
      await S.read();
      pick(id);
    });
  };

  // --- Alert when down, in Add a link ---
  let watching = null;

  // typed without http:// it still is one
  const isWebAddress = (url) => !url || /^https?:\/\//i.test(url) || !/^[a-z][a-z0-9+.-]*:\/\//i.test(url);

  function watchOf(link) {
    const sensor = link?.sensor && S.find(link.sensor);
    return { on: Boolean(sensor), type: sensor ? sensor.type : S.startType };
  }

  function drawWatch() {
    const isWeb = isWebAddress($('ln-url').value.trim());
    if (!isWeb) {
      watching.on = false;
    }
    const about = isWeb
      ? 'Checked every minute from this server. Also listed under Sensors.'
      : 'Only web addresses (http:// or https://) can be checked.';
    const state = `${watching.on ? ' checked' : ''}${isWeb ? '' : ' disabled'}`;
    const row = settingRow('Alert when down', about, `
      <input type="checkbox" class="switch" data-al="on" role="switch" aria-label="Alert when down"${state}>`);
    $('ln-watch').innerHTML = row + (watching.on ? S.alertTypeRow(watching.type) : '');
  }

  $('ln-watch').addEventListener('change', ({ target }) => {
    if (target.dataset.al === 'on') {
      watching.on = target.checked;
      drawWatch();
      return;
    }
    S.pickAlertType(target, watching.type, (id) => {
      watching.type = id;
      drawWatch();
    });
  });

  $('ln-url').addEventListener('input', () => {
    if (watching) {
      drawWatch();
    }
  });

  async function readWatch(link) {
    watching = null;
    if (!has('sensors.edit')) {
      return null;
    }
    try {
      await Promise.all([
        has('sensors.view') && S.read(),
        R.channels.load(),
      ]);
    } catch {
      return null;
    }
    watching = watchOf(link);
    return watching;
  }

  R.watchLink = {
    open: async () => {
      $('ln-alerts').hidden = true;
      if (await readWatch(null)) {
        $('ln-alerts').hidden = false;
        drawWatch();
      }
    },
    read: readWatch,
    // before the read is back
    known: (link) => (has('sensors.edit') ? watchOf(link) : null),
    // null leaves the link's sensor alone
    form: () => watching && { on: watching.on, type: watching.type },
    web: isWebAddress,
    words: typeWords,
    says: alertWords,
    again: async () => {
      if (has('sensors.view')) {
        await S.read();
      }
    },
    types: () => S.types,
    start: () => S.startType,
  };
})();
