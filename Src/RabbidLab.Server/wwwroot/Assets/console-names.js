// Settings, Console address: the window that adds a name for the console or removes one, with its record in DNS and its certificate.
(() => {
  const R = window.RabbidLab;
  const { $, busy, doing, esc, say, send, svg } = R;
  const dialog = $('name-dialog');
  const ICONS = { ok: 'check', bad: 'alert', info: 'info', warn: 'alert' };

  // mode is add, remove or done, state is what's known about the typed name
  let mode = 'add';
  let removed = null;
  let fullName = '';
  let isInDns = true;
  let state = { tone: '', text: '' };
  let timer = null;

  function domain() {
    return R.consoleAddress.now().domain;
  }

  function line(tone, text) {
    return `<p class="nm-say ${tone}">${svg(ICONS[tone])}<span>${esc(text)}</span></p>`;
  }

  function dnsRow(name, about) {
    const box = `<input type="checkbox" class="switch" id="nm-dns-on" role="switch" aria-label="${name}"${isInDns ? ' checked' : ''}>`;
    return R.settingRow(name, about, box);
  }

  function drawName() {
    const isAdding = mode === 'add';
    const { text, tone } = state;
    const mark = tone === 'wait' ? '<i class="nm-spin"></i>' : ICONS[tone] && svg(ICONS[tone]);
    $('nm-name-wrap').hidden = !isAdding;
    $('nm-name-wrap').classList.toggle('wide', !domain());
    $('nm-full-wrap').hidden = !isAdding || !domain();
    $('nm-full').className = `nm-full ${tone}`;
    $('nm-full').innerHTML = `<span>${esc(fullName || (domain() ? `name.${domain()}` : ''))}</span>${mark || ''}`;
    // without a domain there's no full name, the name's own box is green or red
    $('nm-name').classList.toggle('ok', !domain() && tone === 'ok');
    $('nm-name').classList.toggle('bad', !domain() && tone === 'bad');
    $('nm-look').hidden = !isAdding;
    $('nm-look').innerHTML = text ? line(tone, text) : '';
  }

  // the record people add themselves where there's no domain
  function recordText() {
    const hosts = R.consoleAddress.now().addresses.map(({ url }) => new URL(url).hostname);
    const own = hosts.find((host) => /^\d+\.\d+\.\d+\.\d+$/.test(host)) || 'this computer\'s IP address';
    return `${fullName || 'lab.home.arpa'}   A   ${own}`;
  }

  function dnsHtml() {
    if (mode === 'add' && !domain()) {
      return line('warn', 'This computer is not joined to a domain. Add the record below to the DNS server for your network, '
        + 'such as your router, Pi-hole or AdGuard Home.');
    }
    if (mode === 'add') {
      return dnsRow('Add to DNS', `Creates a CNAME record for ${esc(fullName || `name.${domain()}`)} that points to this computer, `
        + 'on a domain controller. Removing the address deletes the record.');
    }
    if (domain() && removed?.dns) {
      const where = esc(removed.dns.replace(/^an alias in DNS /, ''));
      return dnsRow('Remove from DNS', `The CNAME record that ${esc(R.app())} added ${where}. Keep it if something else uses this name.`);
    }
    return '';
  }

  function drawDns() {
    const html = dnsHtml();
    const needsLogin = !!html && !!domain() && isInDns;
    const isByHand = mode === 'add' && !domain();
    $('nm-form').querySelector('.sd-div').hidden = !html;
    $('nm-dns').hidden = !html;
    $('nm-dns').innerHTML = html;
    $('nm-rec').hidden = !isByHand;
    $('nm-rec-text').textContent = recordText();
    $('nm-rec-copy').dataset.copy = recordText();
    for (const id of ['nm-user-wrap', 'nm-pw-wrap', 'nm-lock']) {
      $(id).hidden = !needsLogin;
    }
  }

  // added names have a certificate of their own, the console's is the one the clients trust
  function drawCertificate() {
    const isHttps = R.consoleAddress.now().scheme === 'https';
    $('nm-cert-head').hidden = !isHttps;
    $('nm-cert').hidden = !isHttps;
    $('nm-cert').querySelector('span').textContent = mode === 'add'
      ? `Added addresses get their own certificate, so this computer does not show a warning for ${fullName || 'the name'}. `
        + 'The console certificate does not change. To trust the new certificate on other computers, download it afterwards.'
      : 'The certificate for added addresses is recreated without this name.';
  }

  function drawButtons() {
    const { namesCertificate, scheme } = R.consoleAddress.now();
    const isDone = mode === 'done';
    $('nm-check').hidden = mode !== 'add';
    $('nm-check').textContent = domain() ? 'Check' : 'Check now';
    $('nm-download').hidden = !isDone || scheme !== 'https' || !namesCertificate;
    $('nm-cancel').textContent = isDone ? 'Close' : 'Cancel';
    $('nm-go').className = mode === 'remove' ? 'danger' : 'primary';
    if (isDone) {
      $('nm-go').textContent = removed ? 'Done' : `Open ${fullName}`;
    } else {
      $('nm-go').textContent = mode === 'add' ? 'Add address' : 'Remove';
    }
  }

  function draw() {
    const isDone = mode === 'done';
    $('nm-form').hidden = isDone;
    $('nm-steps').hidden = !isDone;
    if (!isDone) {
      drawName();
      drawDns();
      drawCertificate();
    }
    drawButtons();
  }

  function show(tone, text = '') {
    state = { tone, text };
    draw();
  }

  function typedName() {
    return $('nm-name').value.trim();
  }

  function showWhereItLeads({ full, leads, problem, where }) {
    fullName = full;
    if (problem) {
      show('bad', problem);
    } else if (leads === 'here') {
      show('ok', 'Already resolves to this computer. Adding it creates a certificate for it.');
    } else if (leads === 'elsewhere') {
      show('bad', `Currently resolves to ${where}. Choose another name, or change that record first.`);
    } else if (domain()) {
      show('ok', 'This name does not resolve yet. Click Check to look it up in DNS with the account below.');
    } else {
      show('info', 'This name does not resolve yet. Add the record below, then click Check now to test it.');
    }
  }

  // while it's typed: its full name, and where it leads from this computer now
  async function lookUp() {
    clearTimeout(timer);
    say('nm-problem', '');
    const name = typedName();
    if (!name) {
      fullName = '';
      show('');
      return;
    }

    show('wait');
    try {
      const answer = await send('/api/console/names/look', { name });
      if (typedName() === name) {
        showWhereItLeads(answer);
      }
    } catch (error) {
      if (typedName() === name) {
        say('nm-problem', error.message);
        show('');
      }
    }
  }

  function request() {
    return {
      name: removed?.name || typedName(),
      dns: !!domain() && isInDns,
      username: $('nm-user').value.trim(),
      password: $('nm-pw').value,
    };
  }

  // asks the domain's DNS with the typed account
  async function checkDns() {
    say('nm-problem', '');
    const name = typedName();
    doing($('nm-check'), 'Checking');
    try {
      const answer = await send('/api/console/names/check', request());
      if (typedName() === name) {
        show(answer.ok ? 'ok' : 'bad', answer.message);
      }
    } catch (error) {
      if (typedName() === name) {
        say('nm-problem', error.message);
      }
    }
    doing($('nm-check'));
  }

  function stepHtml({ ok, text, title }) {
    return `
      <div class="row still nm-step${ok ? '' : ' warn'}">
        <span class="nm-ic">${svg(ok ? 'check' : 'alert')}</span>
        <span class="t">
          <b>${esc(title)}</b>
          <span>${esc(text)}</span>
        </span>
      </div>`;
  }

  function openAddress() {
    const { port, scheme } = R.consoleAddress.now();
    return `${scheme}://${fullName}:${port}`;
  }

  async function save() {
    const isAdding = mode === 'add';
    say('nm-problem', '');
    $('nm-go').disabled = true;
    busy(dialog, isAdding ? 'Adding the address…' : 'Removing the address…');
    try {
      const { full, steps } = await send(isAdding ? '/api/console/names' : '/api/console/names/remove', request());
      fullName = full;
      mode = 'done';
      $('nm-title').textContent = `${full} ${isAdding ? 'added' : 'removed'}`;
      $('nm-lead').textContent = isAdding
        ? `Open the console at ${openAddress()} once the name resolves.`
        : 'The console no longer opens at this address.';
      $('nm-steps').innerHTML = steps.map(stepHtml).join('');
      $('nm-pw').value = '';
      await R.consoleAddress.read();
      draw();
    } catch (error) {
      say('nm-problem', error.message);
    }
    busy(dialog, '');
    $('nm-go').disabled = false;
  }

  function open(address = null) {
    mode = address ? 'remove' : 'add';
    removed = address;
    fullName = '';
    isInDns = true;
    state = { tone: '', text: '' };
    $('nm-name').value = '';
    $('nm-pw').value = '';
    say('nm-problem', '');
    $('nm-title').textContent = address ? `Remove ${new URL(address.url).hostname}` : 'Add an address';
    $('nm-lead').textContent = address
      ? 'The console will no longer open at this address. You can also remove its CNAME record from DNS.'
      : 'A custom name for opening the console, such as lab or monitor.';
    draw();
    dialog.showModal();
    (address ? $('nm-user') : $('nm-name')).focus();
  }

  $('ca-add').addEventListener('click', () => open());
  $('ca-list').addEventListener('click', (event) => {
    const button = event.target.closest('[data-name-remove]');
    if (button) {
      open(R.consoleAddress.now().addresses.find(({ name }) => name === button.dataset.nameRemove));
    }
  });
  $('nm-name').addEventListener('input', () => {
    clearTimeout(timer);
    timer = setTimeout(lookUp, 350);
  });
  dialog.addEventListener('change', (event) => {
    if (event.target.id === 'nm-dns-on') {
      isInDns = event.target.checked;
      draw();
    }
  });
  $('nm-check').addEventListener('click', () => (domain() ? checkDns() : lookUp()));
  $('nm-go').addEventListener('click', () => {
    if (mode !== 'done') {
      save();
      return;
    }
    if (!removed) {
      window.open(`${openAddress()}/`, '_blank', 'noopener');
    }
    dialog.close();
  });
  $('nm-cancel').addEventListener('click', () => dialog.close());
  $('nm-download').addEventListener('click', () => {
    location.href = '/api/console/certificate?names=true';
  });
  dialog.addEventListener('close', () => {
    $('nm-pw').value = '';
  });
})();
