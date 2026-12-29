// alert types: how long to wait, reminders and where it goes, by a name sensors and links pick. And the window that edits one
(() => {
  const R = window.RabbidLab;
  const { $, esc, get, send, say, count, listed, options, settingRow } = R;
  const { DELAYS, REMINDERS } = R.builtInAlerts;

  // /api/alerts: the built-in alerts, the types, quiet hours and grouping
  let settings = null;
  const types = () => settings?.now.types || [];
  const find = (id) => types().find((type) => type.id === id);
  const path = (id) => `/api/alerts/types/${encodeURIComponent(id)}`;

  async function load() {
    settings = await get('/api/alerts');
  }

  function take(answer) {
    settings = answer;
    document.dispatchEvent(new CustomEvent('rabbidlab:alert-settings'));
  }

  function usedBy(id) {
    const { sensors, links } = settings.counts.types[id];
    return listed([sensors && count(sensors, 'sensor'), links && count(links, 'link')].filter(Boolean));
  }

  // for a window that has the boxes itself
  async function make(type) {
    const answer = await send('/api/alerts/types', type);
    take(answer);
    return answer.id;
  }

  // --- the window ---
  let editing = null;

  function switchRow(field, name, about, isOn) {
    return settingRow(name, about, `
      <input type="checkbox" class="switch" data-ty="${field}" role="switch" aria-label="${name}"${isOn ? ' checked' : ''}>`);
  }

  function listRow(field, name, about, choices, value) {
    return settingRow(name, about, `<select data-ty="${field}" aria-label="${name}">${options(choices, value)}</select>`);
  }

  function drawWindow() {
    const { after, again, back, start, to } = editing.type;
    $('ty-rows').innerHTML = `
      ${listRow('after', 'Alert after down for', 'Counted from the first failed check.', DELAYS, after)}
      ${listRow('again', 'Reminders', 'Repeat while the sensor is down.', REMINDERS, again)}
      ${switchRow('back', 'Recovery alert', 'Sent when back up, only after a down alert was sent.', back)}
      ${settingRow('Send to', 'Notification channels to send this alert to.', '<div class="np" id="ty-send"></div>')}
      ${switchRow('start', 'Default for new sensors and links', 'Each sensor or link can use a different alert type.', start)}`;
    R.channels.picker($('ty-send'), { picked: to });
  }

  // done gets the id, or null when it was deleted
  async function open(id = '', done = null) {
    await Promise.all([
      R.channels.list() || R.channels.load(),
      settings || load().catch(R.oops),
    ]);
    if (!settings) {
      return;
    }

    const type = find(id);
    editing = {
      id: type?.id,
      done,
      type: {
        after: type ? type.after : 5,
        again: type ? type.again : 0,
        back: type ? type.back : true,
        to: type ? [...type.to] : [],
        start: Boolean(type) && type.id === settings.now.startType,
      },
    };
    $('ty-title').textContent = type ? `Edit ${type.name}` : 'New alert type';
    $('ty-name').value = type ? type.name : '';
    $('ty-delete').hidden = !type;
    $('ty-save').textContent = type ? 'Save' : 'Add alert type';
    say('ty-problem', '');
    drawWindow();
    $('type-dialog').showModal();
    $('ty-name').focus();
  }

  $('ty-rows').addEventListener('change', ({ target }) => {
    const field = target.dataset.ty;
    if (field) {
      editing.type[field] = target.type === 'checkbox' ? target.checked : Number(target.value);
    }
  });

  $('ty-save').addEventListener('click', async () => {
    const { id, type, done } = editing;
    R.doing($('ty-save'), 'Saving');
    try {
      const answer = await send(id ? path(id) : '/api/alerts/types', { name: $('ty-name').value, ...type });
      take(answer);
      $('type-dialog').close();
      done?.(answer.id);
    } catch (error) {
      say('ty-problem', error.message);
    }
    R.doing($('ty-save'));
  });

  $('ty-delete').addEventListener('click', () => {
    const { id, done } = editing;
    const used = usedBy(id);
    const others = types().filter((type) => type.id !== id);
    // deleting the default makes the first one left the default
    const next = others.find((type) => type.id === settings.now.startType) || others[0];
    const lead = used
      ? `Used by ${used}. These move to ${next?.name || 'the default alert type'}.`
      : 'This alert type is not in use.';

    R.sure(`Delete ${find(id).name}?`, lead, 'Delete', async () => {
      try {
        take(await send(`${path(id)}/delete`));
        $('type-dialog').close();
        done?.(null);
      } catch (error) {
        say('ty-problem', error.message);
      }
    });
  });
  $('ty-cancel').addEventListener('click', () => $('type-dialog').close());

  R.alertTypes = {
    settings: () => settings,
    load,
    take,
    list: types,
    find,
    usedBy,
    make,
    open,
  };
})();
