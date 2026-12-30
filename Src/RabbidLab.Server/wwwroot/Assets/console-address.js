// Settings, Console address: where the console opens, its certificates, the port and the firewall.
(() => {
  const R = window.RabbidLab;
  const { $, copyButton, esc, get, has, listed, lowerFirst, say, send, sure, svg, toast } = R;

  let address = null; // /api/console as the page shows it

  function row(icon, name, help, right, { tone = '', look = '' } = {}) {
    return `
      <div class="ca-row">
        <span class="ca-ic ${tone}">${svg(icon)}</span>
        <div class="t">
          <b>${name}</b>
          ${help ? `<span class="${look}">${help}</span>` : ''}
        </div>
        ${right}
      </div>`;
  }

  function pair(...buttons) {
    return `<span class="ds-pair">${buttons.join('')}</span>`;
  }

  function value(text) {
    return `<span class="ds-v">${text}</span>`;
  }

  function downloadButton(kind = '') {
    const label = 'aria-label="Download the certificate"';
    return `
      <a class="ds-btn ds-ibtn" href="/api/console/certificate${kind}" download data-tip="Download .cer" ${label}>
        ${svg('download')}
      </a>`;
  }

  function expires({ expires: iso }) {
    const date = new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
    return value(`Expires ${esc(date)}`);
  }

  function hostOf({ url }) {
    return new URL(url).hostname;
  }

  const ICONS = [
    [/^IP/, 'server'],
    [/^(Full|Its full)/, 'globe'],
    [/^Computer/, 'monitor'],
    [/^(Added|Host)/, 'tag'],
    [/./, 'browser'],
  ];

  function iconOf({ what }) {
    return ICONS.find(([words]) => words.test(what))[1];
  }

  // Docker doesn't know its own addresses
  function addressesOf({ addresses, docker }) {
    if (addresses.length) {
      return addresses;
    }
    const what = docker ? 'This page. In Docker, use the host address and the port you published.' : 'This page';
    return [{ url: location.origin, what }];
  }

  // an added name is deleted, one of this computer's own is only taken off the list
  function removeButton({ name, hide }) {
    const act = name ? `data-name-remove="${esc(name)}"` : `data-addr-hide="${esc(hide)}"`;
    const label = name ? `Remove ${esc(name)}` : `Remove ${esc(hide)} from the list`;
    return `<button type="button" class="ds-btn ds-ibtn" ${act} data-tip="Remove" aria-label="${label}">${svg('trash')}</button>`;
  }

  function addressRow(each) {
    const here = each.url.toLowerCase() === location.origin.toLowerCase() ? '<small class="ds-scope">This page</small>' : '';
    const canRemove = has('console.address') && (each.name || each.hide);
    const copy = copyButton(each.url);
    return row(iconOf(each), esc(each.url) + here, esc(each.what), canRemove ? pair(removeButton(each), copy) : copy);
  }

  function hiddenRow(hidden) {
    if (!hidden?.length || !has('console.address')) {
      return '';
    }

    const isOne = hidden.length === 1;
    const where = isOne ? 'this address' : 'these addresses';
    const help = `${hidden.map(hostOf).join(', ')}. The console is still reachable at ${where}.`;
    const button = `<button type="button" class="ds-btn" data-addr-show>${isOne ? 'Show' : 'Show all'}</button>`;
    return row('eye', `${isOne ? '1 address' : `${hidden.length} addresses`} hidden`, esc(help), button);
  }

  function redirectNames() {
    return (address.redirectNames || []).filter((name) => name.works).map(({ name }) => `http://${name}`);
  }

  function redirectWords() {
    const names = redirectNames();
    return `${listed(names)} ${names.length > 1 ? 'redirect' : 'redirects'}`;
  }

  function drawRedirect() {
    const { redirectPort, redirectTaken } = address;
    const isShown = redirectPort === 80 && (!redirectTaken || redirectNames().length > 0);
    $('ca-redirect').hidden = !isShown;
    if (isShown) {
      $('ca-redirect').querySelector('span').textContent = redirectTaken
        ? `Port 80 is shared with another web server, and ${redirectWords()} here without a port number.`
        : `Port 80 redirects here, so http://${hostOf(addressesOf(address)[0])} works without a port number.`;
    }
  }

  function portText() {
    const { redirectNames: names, redirectPort: port, redirectTaken, scheme } = address;
    if (!port) {
      return `${scheme.toUpperCase()} on all addresses above.`;
    }
    if (!redirectTaken) {
      return `Requests to port ${port} are redirected here.`;
    }
    if (redirectNames().length) {
      return `Port ${port} is shared with another web server. ${redirectWords()} here.`;
    }

    const refused = (names || []).find((name) => !name.works);
    const why = refused
      ? lowerFirst(refused.problem)
      : `another program is using port ${port}. Add a dedicated host name to redirect only that name.`;
    return `Port ${port} redirect is enabled, but ${why}`;
  }

  function certificateRow(certificate) {
    if (certificate.selfSigned) {
      return row(
        'shield',
        `${esc(certificate.subject)}<span class="ca-tag warn">Self-signed</span>`,
        'Other computers show a certificate warning until the certificate is trusted. '
          + 'Deploy it to Trusted Root Certification Authorities with Group Policy.',
        expires(certificate),
        { tone: 'warn' },
      );
    }
    return row('shield', esc(certificate.subject), `Issued by ${esc(certificate.issuer)}.`, expires(certificate), { tone: 'ok' });
  }

  function fingerprintRow({ fingerprint }) {
    const text = fingerprint.match(/../g).join(':');
    return row('key', 'SHA-256 fingerprint', text, pair(downloadButton(), copyButton(text)), { look: 'ds-code' });
  }

  // in a domain added addresses get one from this server's own authority, other computers trust that once
  function authorityRows({ authority, signed }) {
    if (!authority) {
      return '';
    }

    const issued = signed ? `Issued the certificate for ${esc(signed.names.join(', '))}. ` : '';
    const about = `Can issue certificates only for names in ${esc(authority.limitedTo[0] || 'this domain')}. Trusted on this computer. `
      + 'Other computers open these addresses without a warning after it is added to their Trusted Root Certification Authorities.';
    const command = `certutil -dspublish -f "${authority.file}" RootCA`;
    const how = `Download it, then run this once on a domain controller as an Enterprise Admin: ${esc(command)}. `
      + 'Computers trust it after their next Group Policy refresh.';
    return row('shield', 'Certificate authority', issued + about, expires(authority) + downloadButton('?authority=true'), { tone: 'ok' })
      + row('monitor', 'All domain computers', how, copyButton(command));
  }

  // short names and names outside the domain
  function ownNamesRow({ authority, local }) {
    if (!local) {
      return '';
    }

    const title = authority ? 'For the other added addresses' : 'For the addresses added here';
    const about = authority
      ? `Self-signed, for ${esc(local.names.join(', '))}. Trusted on this computer only. From other computers, use the full name.`
      : 'Recreated when an address is added or removed, and deleted with the last one. Trust it on other computers as described above.';
    return row('shield', title, about, expires(local) + downloadButton('?names=true'), { tone: 'warn' });
  }

  function certificatesHtml() {
    const { certificate, scheme } = address;
    if (scheme !== 'https') {
      const help = 'The console is served over HTTP, so traffic to it isn\'t encrypted. Run Setup again to add a certificate.';
      return row('alert', 'Not using HTTPS', help, '', { tone: 'warn' });
    }
    if (!certificate) {
      const help = 'The certificate in console.json isn\'t in the certificate store, or it has expired.';
      return row('alert', 'Certificate not found', help, '', { tone: 'bad' });
    }
    return certificateRow(certificate) + fingerprintRow(certificate) + authorityRows(address) + ownNamesRow(address);
  }

  function secondPortText({ port, taken, listening }) {
    if (taken) {
      return `Enabled, but another program on this server is using port ${port}, so the console is not listening on it.`;
    }

    // a full name when there is one, that's what people type
    const list = addressesOf(address);
    const host = hostOf(list.find((each) => /^[a-z].*\./i.test(hostOf(each))) || list[0]);
    if (listening) {
      return `Enabled. The console also opens at https://${host} without a port number. `
        + `Computers in Devices continue to use port ${address.port}.`;
    }
    return `Enable this to open the console at https://${host} without a port number. Port ${address.port} continues to work.`;
  }

  function secondPortRow({ also }) {
    if (!also?.can) {
      return '';
    }

    const state = `${also.wanted ? ' checked' : ''}${has('console.address') ? '' : ' disabled'}`;
    const label = `aria-label="Also listen on port ${also.port}"`;
    const box = `<input type="checkbox" class="switch" id="ca-443" role="switch" ${label}${state}>`;
    return row('plug', `Port ${also.port}`, esc(secondPortText(also)), box, { tone: also.taken ? 'warn' : '' });
  }

  function firewallRow({ also, firewall, port }) {
    if (firewall == null) {
      return '';
    }

    const ports = also?.can && also.listening ? `${port} and ${also.port}` : port;
    const help = firewall
      ? `Inbound on port ${ports}, Domain and Private profiles.`
      : `Setup did not add a firewall rule. Other computers can connect only if a rule allows port ${ports}.`;
    return row('lock', 'Windows Firewall', help, value(firewall ? 'Allowed' : 'No rule'), { tone: firewall ? 'ok' : 'warn' });
  }

  function draw() {
    $('ca-list').innerHTML = addressesOf(address).map(addressRow).join('') + hiddenRow(address.hidden);
    $('ca-add').hidden = !address.canAdd || !has('console.address');
    drawRedirect();
    $('ca-cert').innerHTML = certificatesHtml();
    $('ca-net').innerHTML = row('plug', 'Port', esc(portText()), value(address.port))
      + secondPortRow(address)
      + firewallRow(address);
    $('ca-setup').hidden = !address.installed;
  }

  async function read() {
    try {
      address = await get('/api/console');
    } catch (error) {
      say('ca-problem', error.message);
      for (const id of ['ca-list', 'ca-cert', 'ca-net']) {
        R.skeleton($(id), '');
      }
      return;
    }
    say('ca-problem', '');
    draw();
  }

  function askHide(name) {
    const lead = 'The console remains reachable at this address. To restore it, click Show at the bottom of the list.';
    sure(`Remove ${name} from the list?`, lead, 'Remove', async () => {
      try {
        await send('/api/console/names/hide', { name });
        await read();
      } catch (error) {
        toast('Could not remove the address from the list.', error.message, { tone: 'warn' });
      }
    });
  }

  async function showHidden() {
    try {
      await send('/api/console/names/show');
      await read();
    } catch (error) {
      toast('Could not show the hidden addresses.', error.message, { tone: 'warn' });
    }
  }

  $('ca-list').addEventListener('click', (event) => {
    const hide = event.target.closest('[data-addr-hide]');
    if (hide) {
      askHide(hide.dataset.addrHide);
    } else if (event.target.closest('[data-addr-show]')) {
      showHidden();
    }
  });
  document.addEventListener('rabbidlab:show', ({ detail: [page, name] }) => {
    if (page === 'settings' && name === 'address') {
      read();
    }
  });

  R.consoleAddress = { now: () => address, read };
})();
