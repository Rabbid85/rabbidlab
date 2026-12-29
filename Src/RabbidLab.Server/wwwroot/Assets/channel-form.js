// the window that adds or edits a notification channel
(() => {
  const R = window.RabbidLab;
  const C = R.channels;
  const { $, esc, svg, say, send, toast } = R;

  const ABOUT_KIND = {
    email: 'Gmail or a mail server',
    discord: 'A channel webhook',
    teams: 'A Workflows webhook',
    slack: 'An incoming webhook',
    ntfy: 'Push to your phone',
    webhook: 'JSON to any URL',
  };
  const WEBHOOKS = {
    discord: {
      label: 'Webhook URL',
      example: 'https://discord.com/api/webhooks/…',
      help: 'In Discord, go to channel settings > Integrations > Webhooks > New Webhook, then select Copy Webhook URL.',
    },
    teams: {
      label: 'Webhook URL',
      example: 'https://…',
      help: 'In Teams, open the channel menu > Workflows > Post to a channel when a webhook request is received. Copy the generated URL.',
    },
    slack: {
      label: 'Webhook URL',
      example: 'https://hooks.slack.com/services/…',
      help: 'In Slack, add the Incoming Webhooks app to a channel and copy the Webhook URL.',
    },
    ntfy: {
      label: 'Topic URL',
      example: 'https://ntfy.sh/lab-alerts',
      help: 'The ntfy server and topic. Subscribe to the same topic in the ntfy app on your phone. Anyone who knows the topic name can read it, so use a name that is hard to guess.',
    },
    webhook: {
      label: 'URL',
      example: 'https://example.com/hooks/lab',
      help: 'Alerts are posted as JSON: event (down, up, warn), subject, facts, sentBy and at.',
    },
  };
  const PROVIDERS = {
    gmail: {
      name: 'Gmail',
      about: 'With an app password',
      logo: `
        <svg viewBox="0 0 24 24">
          <path fill="#4285F4" d="M3 7v11a1.5 1.5 0 0 0 1.5 1.5H7v-9z"/>
          <path fill="#34A853" d="M17 10.5v9h2.5A1.5 1.5 0 0 0 21 18V7z"/>
          <path fill="#EA4335" d="M3 7l9 6.5L21 7V6a1.5 1.5 0 0 0-2.4-1.2L12 9.6 5.4 4.8A1.5 1.5 0 0 0 3 6z"/>
        </svg>`,
    },
    m365: {
      name: 'Microsoft 365',
      about: 'Uses Microsoft Graph',
      logo: `
        <svg viewBox="0 0 24 24">
          <rect x="3" y="3" width="8.5" height="8.5" fill="#F25022"/>
          <rect x="12.5" y="3" width="8.5" height="8.5" fill="#7FBA00"/>
          <rect x="3" y="12.5" width="8.5" height="8.5" fill="#00A4EF"/>
          <rect x="12.5" y="12.5" width="8.5" height="8.5" fill="#FFB900"/>
        </svg>`,
    },
    smtp: { name: 'Other mail server', about: 'Any SMTP server', logo: svg('server') },
  };
  const PORTS = { starttls: 587, ssl: 465, none: 25 };

  const body = $('notify-dialog').querySelector('.nf-body');
  let channel = null; // null while adding one
  let kind = 'email';
  let provider = 'gmail';
  let security = 'starttls';
  let addresses = [];
  let whenAdded = null;

  // --- drawing it ---
  function choiceCard({ attr, value, isOn, picture, name, about }) {
    return `
      <button type="button" class="chan${isOn ? ' on' : ''}" ${attr}="${value}" aria-pressed="${isOn}">
        ${picture}
        <span><b>${name}</b><small>${about}</small></span>
        <i class="chan-tick">${svg('check')}</i>
      </button>`;
  }

  function drawKinds() {
    $('nf-kinds').hidden = Boolean(channel);
    $('nf-kinds').innerHTML = Object.keys(ABOUT_KIND).map((value) => choiceCard({
      attr: 'data-nf-kind',
      value,
      isOn: value === kind,
      picture: C.picture(value),
      name: C.KINDS[value],
      about: ABOUT_KIND[value],
    })).join('');

    const isMail = kind === 'email';
    $('nf-hook').hidden = isMail;
    $('nf-mail').hidden = !isMail;
    if (isMail) {
      drawMail();
      return;
    }

    const { label, example, help } = WEBHOOKS[kind];
    $('nf-url-label').textContent = label;
    $('nf-url').placeholder = channel ? 'Leave blank to keep the saved URL' : example;
    $('nf-url-help').textContent = help;
  }

  function drawMail() {
    $('nf-provs').innerHTML = Object.entries(PROVIDERS).map(([value, { name, about, logo }]) => choiceCard({
      attr: 'data-nf-prov',
      value,
      isOn: value === provider,
      picture: `<span class="chan-ic nf-p ${value}">${logo}</span>`,
      name,
      about,
    })).join('');
    for (const field of $('nf-mail').querySelectorAll('[data-for]')) {
      field.hidden = !field.dataset.for.split(' ').includes(provider);
    }
    R.press($('nf-sec'), 'sec', security);

    const saved = channel?.mail?.provider === provider ? channel.mail : {};
    const keptNote = 'Stored encrypted. Enter a new value to change it.';
    $('nf-gpass').placeholder = saved.hasPassword ? keptNote : '';
    $('nf-pass').placeholder = saved.hasPassword ? keptNote : '';
    $('nf-secret').placeholder = saved.hasSecret ? keptNote : '';
    drawAddresses();
  }

  function drawAddresses() {
    const chips = addresses.map((address, index) => `
      <span class="np-chip addr">
        ${esc(address)}
        <button type="button" class="np-x" data-to-x="${index}" aria-label="Remove ${esc(address)}">${svg('x')}</button>
      </span>`);
    $('nf-to').innerHTML = `
      ${chips.join('')}
      <input id="nf-to-in" placeholder="Add an address" aria-label="Add an address" autocomplete="off" spellcheck="false"
        data-1p-ignore data-lpignore="true" data-bwignore>`;
  }

  // --- who the emails go to ---
  function addTyped() {
    const typed = $('nf-to-in').value.split(/[,;\s]+/).filter(Boolean);
    if (!typed.length) {
      return;
    }
    for (const address of typed) {
      if (!addresses.some((added) => R.sameText(added, address))) {
        addresses.push(address);
      }
    }
    drawAddresses();
  }

  function addAndGoOn() {
    addTyped();
    $('nf-to-in').focus();
  }

  $('nf-to').addEventListener('click', ({ target }) => {
    const remove = target.closest('[data-to-x]');
    if (remove) {
      addresses.splice(Number(remove.dataset.toX), 1);
      drawAddresses();
    }
    $('nf-to-in').focus();
  });
  $('nf-to').addEventListener('keydown', (event) => {
    if (['Enter', ',', ';', ' '].includes(event.key)) {
      event.preventDefault();
      addAndGoOn();
    } else if (event.key === 'Backspace' && !event.target.value && addresses.length) {
      addresses.pop();
      drawAddresses();
      $('nf-to-in').focus();
    }
  });
  $('nf-to').addEventListener('focusout', ({ target }) => {
    // redrawing takes the old box out, which counts as leaving it
    if (target.id === 'nf-to-in' && target.isConnected) {
      addTyped();
    }
  });
  // the box is still empty while the paste event runs
  $('nf-to').addEventListener('paste', () => setTimeout(addAndGoOn, 0));

  // --- picking ---
  $('nf-kinds').addEventListener('click', ({ target }) => {
    const card = target.closest('[data-nf-kind]');
    if (card) {
      kind = card.dataset.nfKind;
      say('nf-problem', '');
      drawKinds();
    }
  });
  $('nf-provs').addEventListener('click', ({ target }) => {
    const card = target.closest('[data-nf-prov]');
    if (card) {
      provider = card.dataset.nfProv;
      drawMail();
    }
  });
  $('nf-sec').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-sec]');
    if (!button) {
      return;
    }
    // leave a port they typed themselves
    const port = Number($('nf-port').value);
    if (!port || Object.values(PORTS).includes(port)) {
      $('nf-port').value = PORTS[button.dataset.sec];
    }
    security = button.dataset.sec;
    drawMail();
  });

  // --- opening it ---
  function fill() {
    const mail = channel?.mail || {};
    const from = (name, value) => (mail.provider === name && value) || '';

    $('nf-name').value = channel?.name || '';
    $('nf-url').value = '';
    $('nf-gmail').value = from('gmail', mail.username);
    $('nf-gpass').value = '';
    $('nf-host').value = from('smtp', mail.host);
    $('nf-port').value = from('smtp', mail.port) || PORTS.starttls;
    $('nf-user').value = from('smtp', mail.username);
    $('nf-pass').value = '';
    $('nf-from').value = from('smtp', mail.from) || from('m365', mail.from);
    $('nf-tenant').value = mail.tenant || '';
    $('nf-client').value = mail.clientId || '';
    $('nf-secret').value = '';
  }

  async function open(id = '', added = null) {
    if (!C.list()) {
      await C.load();
    }
    channel = C.find(id) || null;
    whenAdded = added;
    kind = channel?.kind || 'email';
    provider = channel?.mail?.provider || 'gmail';
    security = channel?.mail?.security || 'starttls';
    addresses = [...(channel?.mail?.to || [])];

    $('nf-title').textContent = channel ? `Edit ${channel.name}` : 'Add a notification channel';
    $('nf-save').textContent = channel ? 'Save' : 'Add channel';
    $('nf-delete').hidden = !channel;
    say('nf-done', '');
    say('nf-problem', '');
    fill();
    drawKinds();
    $('notify-dialog').showModal();
    $('nf-name').focus();
  }

  // --- testing, saving and deleting ---
  function mailForm() {
    const to = [...addresses];
    if (provider === 'gmail') {
      return { provider, username: $('nf-gmail').value, password: $('nf-gpass').value, to };
    }

    const from = $('nf-from').value;
    if (provider === 'm365') {
      return {
        provider,
        tenant: $('nf-tenant').value,
        clientId: $('nf-client').value,
        clientSecret: $('nf-secret').value,
        from,
        to,
      };
    }
    return {
      provider,
      host: $('nf-host').value,
      port: Number($('nf-port').value) || PORTS[security],
      security,
      username: $('nf-user').value,
      password: $('nf-pass').value,
      from,
      to,
    };
  }

  function readForm() {
    const form = { kind, name: $('nf-name').value, url: $('nf-url').value };
    if (kind === 'email') {
      addTyped();
      form.mail = mailForm();
    }
    return form;
  }

  $('nf-test').addEventListener('click', async () => {
    say('nf-done', '');
    say('nf-problem', '');
    R.doing($('nf-test'), 'Sending');
    R.busy(body, 'Sending a test…');
    try {
      await send('/api/channels/test', { id: channel?.id || null, form: readForm() });
      const isMail = kind === 'email';
      say('nf-done', isMail
        ? `Test message sent to ${addresses.join(', ')}. Check the inbox and the junk folder.`
        : 'Test message sent. Check the channel.');
    } catch (error) {
      say('nf-problem', error.message);
    }
    R.busy(body, '');
    R.doing($('nf-test'));
  });

  $('nf-save').addEventListener('click', async () => {
    const name = $('nf-name').value.trim();
    R.doing($('nf-save'), 'Saving');
    try {
      if (channel) {
        C.take(await send(C.path(channel.id), readForm()));
        toast(`${name} saved.`);
      } else {
        const { id, now } = await send('/api/channels', readForm());
        C.take(now);
        whenAdded?.(id);
        toast(`${name} added.`, 'Select it in an alert rule, or under Send to on a sensor or link.');
      }
      $('notify-dialog').close();
    } catch (error) {
      say('nf-problem', error.message);
    }
    R.doing($('nf-save'));
  });

  $('nf-delete').addEventListener('click', () => {
    R.sure(`Delete ${channel.name}?`, C.deleteWarning([channel]), 'Delete', async () => {
      try {
        C.take(await send(`${C.path(channel.id)}/delete`));
        $('notify-dialog').close();
      } catch (error) {
        say('nf-problem', error.message);
      }
    });
  });
  $('nf-cancel').addEventListener('click', () => $('notify-dialog').close());

  C.open = open;
})();
