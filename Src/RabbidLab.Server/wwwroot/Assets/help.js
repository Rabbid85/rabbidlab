// Settings > Help requests: where Ask IT for help goes and what goes with it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, has, toast, listed } = R;

  const ICONS = {
    email: 'message',
    teams: 'users',
    slack: 'message',
    discord: 'message',
    ntfy: 'bell',
    webhook: 'link',
  };
  const USUAL_SUBJECT = 'Help request: {title} on {computer}';

  let settings = null;

  // one that was deleted under Notifications drops out
  const chosen = () => settings.to
    .map((id) => settings.notifications.find((notification) => notification.id === id))
    .filter(Boolean);

  // --- the settings ---
  function chipHtml({ id, kind, name, where }) {
    return `
      <span class="hr-chip">
        ${svg(ICONS[kind] || 'bell')}
        <b>${esc(name)}</b>
        <small>${esc(where)}</small>
        <button type="button" data-hr-x="${esc(id)}" aria-label="Remove ${esc(name)}">${svg('x')}</button>
      </span>`;
  }

  // not under someone's cursor
  function fill(input, text) {
    if (document.activeElement !== input) {
      input.value = text || '';
    }
  }

  function draw() {
    $('hr-alert').checked = settings.alert;
    $('hr-details').checked = settings.details;
    fill($('hr-text'), settings.text);
    fill($('hr-subject'), settings.subject);
    $('hr-chips').innerHTML = chosen().map(chipHtml).join('') || '<span class="hr-none">Nowhere yet: add where requests go.</span>';
  }

  // nothing here works until they're read
  async function load() {
    $('hr-page').inert = !settings;
    try {
      settings = await R.get('/api/help-requests');
      R.say('hr-problem', '');
      draw();
    } catch (error) {
      R.say('hr-problem', `Could not read the help request settings. ${error.message}`);
    }
    $('hr-page').inert = !settings;
  }

  async function save(change, done) {
    try {
      settings = await R.send('/api/help-requests', change);
      R.say('hr-problem', '');
      if (done) {
        toast(done);
      }
    } catch (error) {
      toast('Could not save the help request settings.', error.message, { tone: 'warn' });
    }
    draw();
  }

  $('hr-alert').addEventListener('change', () => save({ alert: $('hr-alert').checked }));
  $('hr-details').addEventListener('change', () => save({ details: $('hr-details').checked }));
  $('hr-text').addEventListener('change', () => save({ text: $('hr-text').value }, 'How to reach IT saved.'));
  $('hr-subject').addEventListener('change', () => save({ subject: $('hr-subject').value }, 'Subject saved.'));

  // --- where they go ---
  function openAdd() {
    const left = settings.notifications.filter((notification) => !settings.to.includes(notification.id));
    R.picker.find($('hr-add'), {
      key: 'help.to',
      what: 'notifications',
      top: [{ key: 'new', add: 'New notification' }],
      items: left.map(({ id, name, where }) => ({ key: id, name, sub: where })),
      none: 'Every notification is added.',
      pick: (key) => {
        if (key === 'new') {
          location.hash = '#settings/notifications';
        } else {
          save({ to: [...settings.to, key] });
        }
      },
    });
  }

  function removeChip(event) {
    const button = event.target.closest('[data-hr-x]');
    if (button) {
      save({ to: settings.to.filter((id) => id !== button.dataset.hrX) });
    }
  }

  async function sendTest() {
    const button = $('hr-test');
    R.doing(button, 'Sending');
    try {
      await R.send('/api/help-requests/test');
      toast('Sent a test help request.', `To ${listed(chosen().map((notification) => notification.name))}.`);
    } catch (error) {
      toast('Could not send the test.', error.message, { tone: 'warn' });
    }
    R.doing(button);
  }

  $('hr-add').addEventListener('click', openAdd);
  $('hr-chips').addEventListener('click', removeChip);
  $('hr-test').addEventListener('click', sendTest);

  // --- the email as it arrives, with a made-up request ---
  const EXAMPLE = {
    title: "The printer won't print",
    user: 'CONTOSO\\jsmith',
    computer: 'DESKTOP-4F7K2Q',
    text: "It says it's printing but nothing comes out.",
  };
  const DETAILS = [
    ['Signed-in user', EXAMPLE.user],
    ['IP address', '192.168.1.42'],
    ['Make and model', 'Dell Latitude 7440'],
    ['Serial number', '7HX2QK3'],
    ['Windows', 'Windows 11 Pro 24H2, build 26300'],
    ['Client version', '1.1.405'],
  ];

  function listHtml(look, rows) {
    const lines = rows.map(([label, value]) => `
      <dt>${esc(label)}</dt>
      <dd>${esc(value)}</dd>`);
    return `<dl class="${look}">${lines.join('')}</dl>`;
  }

  function pictureHtml(number) {
    return `
      <span class="hr-att">
        <i class="hr-thumb s${number}"><b></b></i>
        <span>
          <b>Screen ${number}.png</b>
          <small>Attached</small>
        </span>
      </span>`;
  }

  function openPreview() {
    const addresses = chosen()
      .filter((notification) => notification.kind === 'email')
      .map((notification) => notification.where);
    const subject = (settings.subject || USUAL_SUBJECT)
      .replaceAll('{title}', EXAMPLE.title)
      .replaceAll('{computer}', EXAMPLE.computer)
      .replaceAll('{user}', EXAMPLE.user);

    const top = listHtml('hr-mhead', [
      ['From', R.app()],
      ['To', addresses.join(', ') || 'Your help desk'],
      ['Subject', subject],
    ]);
    const request = listHtml('hr-facts', [
      ['Title', EXAMPLE.title],
      ['Asked by', EXAMPLE.user],
      ['Computer', EXAMPLE.computer],
      ['What they wrote', EXAMPLE.text],
      ...(settings.details ? DETAILS : []),
      ['Pictures', '2 screens, attached'],
    ]);
    $('hr-mail').innerHTML = `
      ${top}
      ${request}
      <div class="hr-atts">${pictureHtml(1)}${pictureHtml(2)}</div>`;
    $('hr-dialog').showModal();
  }

  $('hr-preview').addEventListener('click', openPreview);
  $('hr-dialog-close').addEventListener('click', () => $('hr-dialog').close());

  document.addEventListener('rabbidlab:show', (event) => {
    const [page, part] = event.detail;
    if (page === 'settings' && part === 'help' && has('seats.settings')) {
      load();
    }
  });
})();
