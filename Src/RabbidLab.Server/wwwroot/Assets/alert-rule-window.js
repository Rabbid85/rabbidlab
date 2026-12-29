// the window that changes when a built-in alert goes out. Where it goes is its alert type
(() => {
  const R = window.RabbidLab;
  const T = R.alertTypes;
  const built = R.builtInAlerts;
  const { $, say, send, options, settingRow } = R;

  let editing = null;

  function listRow(field, name, about, choices) {
    return settingRow(name, about, `
      <select data-rl="${field}" aria-label="${name}">${options(choices, editing.settings[field])}</select>`);
  }

  const reminderRow = (about, choices = built.REMINDERS) => listRow('again', 'Reminders', about, choices);

  const ROWS = {
    'sensor.cert': () => {
      const days = [14, 21, 30, 60].map((number) => [number, `${number} days`]);
      const reminders = [[0, 'Alert once'], [1440, 'Repeat every day'], [10080, 'Repeat every week']];
      return listRow('limit', 'Warn before expiry', 'Default for new certificate sensors. Each sensor can override it.', days)
        + reminderRow('Repeat until the certificate is renewed.', reminders);
    },
    'sensor.space': () => {
      const free = [5, 10, 20].map((percent) => [percent, `${percent}% free`]);
      return listRow('limit', 'Warn below', 'Default for new drive sensors. Each sensor can override it.', free)
        + reminderRow('Repeat until free space recovers.');
    },
    'sensor.hardware': () => reminderRow('Repeat until the fault is cleared.'),
    'seat.offline': () => {
      const about = 'Set in each device policy, so servers can alert sooner than workstations and laptops not at all.';
      const link = '<a class="ds-btn" href="#seats/policies">Open Device policies</a>';
      const state = editing.settings.back ? ' checked' : '';
      const recovery = `<input type="checkbox" class="switch" data-rl="back" role="switch" aria-label="Recovery alert"${state}>`;
      return settingRow('Alert after no check-in for', about, link)
        + settingRow('Recovery alert', 'Sent when the computer checks in again, only after an alert was sent.', recovery);
    },
    'signin.failing': () => {
      const failed = [3, 5, 10].map((number) => [number, `${number} failed`]);
      return listRow('limit', 'Alert after', 'Failed sign-ins for one account within 10 minutes.', failed);
    },
  };

  function open(key) {
    editing = { key, settings: { ...T.settings().now.rules[key] } };
    $('rl-title').textContent = built.find(key).name;
    $('rl-lead').textContent = key.startsWith('sensor.')
      ? 'Warnings: the sensor is up, but something needs attention soon. Where it goes is its alert type.'
      : 'When this alert is sent. Where it goes is its alert type.';
    $('rl-rows').innerHTML = ROWS[key]();
    say('rl-problem', '');
    $('rule-dialog').showModal();
  }

  $('rl-rows').addEventListener('change', ({ target }) => {
    editing.settings[target.dataset.rl] = target.type === 'checkbox' ? target.checked : Number(target.value);
  });
  $('rl-rows').addEventListener('click', ({ target }) => {
    if (target.closest('a')) {
      $('rule-dialog').close();
    }
  });
  $('rl-cancel').addEventListener('click', () => $('rule-dialog').close());
  $('rl-save').addEventListener('click', async () => {
    const { key, settings: { after, again, back, limit } } = editing;
    try {
      T.take(await send(`/api/alerts/rules/${key}`, { after, again, back, limit }));
      $('rule-dialog').close();
    } catch (error) {
      say('rl-problem', error.message);
    }
  });

  R.alertRuleWindow = { open, canEdit: (key) => key in ROWS };
})();
