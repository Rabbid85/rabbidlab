// Devices > Deploy the client, with one GPO for the whole domain or by hand
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, get, toast, sure, day, badge } = R;

  const ABOUT = [
    {
      icon: 'policy',
      title: 'One GPO',
      text: 'Rabbid Lab Client, linked at the domain level. Includes domain controllers.',
    },
    {
      icon: 'download',
      title: 'Installer in SYSVOL',
      text: 'All domain computers can read it from SYSVOL.',
    },
    {
      icon: 'clock',
      title: 'Installs at the next refresh',
      text: 'Within about 90 minutes. No restart required.',
    },
    {
      icon: 'eye-off',
      title: 'No installer window',
      text: 'The installation shows nothing. The tray icon shows when it is done.',
    },
    {
      icon: 'shield',
      title: 'Allowed in Defender',
      text: 'Excluded from attack surface reduction rules until the client is code-signed.',
    },
    {
      icon: 'check',
      title: 'Approval required',
      text: 'New computers appear under Computers as Pending approval.',
    },
  ];
  const STATES = {
    installed: { label: 'Installed', color: 'green' },
    pending: { label: 'Pending approval', color: 'amber' },
    failed: { label: 'Install failed', color: 'red' },
    none: { label: 'Not installed', color: 'grey' },
  };
  const SHOWS = [
    { key: 'all', label: 'All', has: () => true },
    { key: 'failed', label: 'Install failed', has: (computer) => computer.state === 'failed' },
    { key: 'none', label: 'Not installed', has: (computer) => computer.state === 'none' },
    { key: 'installed', label: 'Installed', has: (computer) => ['installed', 'pending'].includes(computer.state) },
  ];

  let deployment = null;
  let problem = '';
  let addresses = [];
  let computers = null;
  let computersProblem = '';
  let installer = null; // its version and this server's fingerprint
  let showing = 'all';
  let reads = 0;
  let drawn = '';

  const canDeploy = () => has('seats.add') && has('gpo.change');
  const isOpen = () => D.at() === 'deploy';

  // --- reading ---
  // full names work everywhere, short ones need the DNS suffix and an IP breaks with DHCP
  function addressRank(address) {
    const { hostname } = new URL(address);
    if (/^\d+\.\d+\.\d+\.\d+$/.test(hostname)) {
      return 2;
    }
    return hostname.includes('.') ? 0 : 1;
  }

  async function readDeployment(isOld) {
    let answer;
    let failed = '';
    try {
      answer = await Promise.all([get('/api/gpo/client'), get('/api/console')]);
    } catch (error) {
      failed = error.message;
    }

    if (isOld()) {
      return;
    }

    problem = failed;
    if (answer) {
      const [state, server] = answer;
      deployment = state;
      addresses = [...new Set((server.addresses || []).map((a) => a.url))].sort((a, b) => addressRank(a) - addressRank(b));
    }
    draw();
  }

  async function readComputers(isOld) {
    let answer;
    let failed = '';
    try {
      answer = await get('/api/gpo/client/computers');
    } catch (error) {
      failed = error.message;
    }

    if (isOld()) {
      return;
    }

    computersProblem = failed;
    computers = answer || computers;
    draw();
    R.deployPanel.draw();
  }

  async function readInstaller() {
    if (installer) {
      return;
    }

    try {
      installer = await get('/api/clients/settings');
    } catch {
      return; // the rest of the page works without it
    }
    draw();
  }

  async function load() {
    reads += 1;
    const turn = reads;
    const isOld = () => turn !== reads;
    await Promise.all([readDeployment(isOld), readComputers(isOld), readInstaller()]);
  }

  // --- the page ---
  function card({ icon, title, text, beside = '', body }) {
    return `
      <section class="card dp-card">
        <div class="dp-head">
          <span class="big-ic ember">${svg(icon)}</span>
          <div class="dp-title">
            <b>${title}</b>
            <span>${text}</span>
          </div>
          ${beside}
        </div>
        ${body}
      </section>`;
  }

  function copyBox(text) {
    return `
      <div class="dp-copy">
        <code>${esc(text)}</code>
        <button type="button" class="ds-btn ds-ibtn" data-deploy-copy="${esc(text)}" data-tip="Copy" aria-label="Copy">
          ${svg('copy')}
        </button>
      </div>`;
  }

  function pickedAddress() {
    const wanted = [$('deploy-server')?.value, deployment.server];
    return wanted.find((address) => address && addresses.includes(address)) || addresses[0] || '';
  }

  function gpmcNote() {
    if (deployment.gpmc) {
      return '';
    }

    if (R.gpmcWaiting()) {
      return `
        <div class="dp-note">
          ${svg('alert')}
          <span>Group Policy Management is installed. Restart this server to finish the installation, then deploy.</span>
        </div>`;
    }

    return `
      <div class="dp-note">
        ${svg('alert')}
        <span>Group Policy Management is not installed on this server. It is required to create the GPO.</span>
        ${has('gpo.change') ? '<button type="button" class="ds-btn" data-install-gpmc>Install…</button>' : ''}
      </div>`;
  }

  function deployButtons() {
    if (!canDeploy()) {
      return '';
    }

    const stop = '<button type="button" class="ds-btn" data-deploy-stop>Stop deploying</button>';
    const isReady = deployment.gpmc && addresses.length;
    return `
      <span class="dp-acts">
        ${deployment.linked ? stop : ''}
        <button type="button" class="primary" data-deploy-go${isReady ? '' : ' disabled'}>
          ${svg('policy')}${deployment.gpo ? 'Deploy again' : 'Deploy to all computers'}
        </button>
      </span>`;
  }

  function smallPrint() {
    if (!canDeploy()) {
      return 'Deploying requires the Add computers and Create and edit GPOs permissions.';
    }
    if (!deployment.gpo) {
      return 'You will be asked to confirm your identity. The deployment is recorded in Activity.';
    }

    const { version, thisVersion, server, by, at } = deployment;
    const deployed = `Client ${version}, connecting to ${server}. Deployed by ${R.personName(by)} on ${R.stamp(at)}.`;
    if (version === thisVersion) {
      return deployed;
    }
    return `${deployed} This server has client ${thisVersion}. Click Deploy again to update the installer in the GPO.`;
  }

  function deploymentBadge() {
    if (!deployment.gpo) {
      return badge('Not deployed', 'grey');
    }
    return deployment.linked ? badge('Deployed', 'green') : badge('Not linked', 'amber');
  }

  function groupPolicyCard(picked) {
    const about = ABOUT.map((item) => `
      <li>
        ${svg(item.icon)}
        <b>${item.title}</b>
        <span>${item.text}</span>
      </li>`);
    const options = addresses.map((address) => `<option${address === picked ? ' selected' : ''}>${esc(address)}</option>`);

    return card({
      icon: 'policy',
      title: 'Deploy with Group Policy',
      text: `One GPO installs the client on every computer in ${esc(deployment.domain || 'the domain')}. The installation is silent.`,
      beside: deploymentBadge(),
      body: `
        <ul class="dp-does">${about.join('')}</ul>
        ${gpmcNote()}
        <div class="dp-foot">
          <label class="dp-addr">
            <span>Server address</span>
            <select id="deploy-server"${canDeploy() ? '' : ' disabled'}>${options.join('')}</select>
          </label>
          ${deployButtons()}
        </div>
        <p class="dp-fine">${esc(smallPrint())}</p>`,
    });
  }

  function lineAbout(computer) {
    const client = `Client ${computer.version || ''}.`;
    if (computer.state === 'installed') {
      return `${client} ${computer.online ? 'Online' : `Last seen ${R.stamp(computer.seen)}`}`;
    }
    if (computer.state === 'pending') {
      return `${client} Approve it under Computers.`;
    }
    if (computer.state === 'failed') {
      const { written, reason, status } = computer.log;
      return `Tried ${R.stamp(written)}. ${reason || `Windows Installer result ${status}`}`;
    }
    if (computer.log && !computer.log.written) {
      return 'No install log on this computer';
    }
    return computer.lastSignIn ? `Last sign-in to the domain: ${day(computer.lastSignIn)}` : 'Never signed in to the domain';
  }

  function computerRow(computer) {
    const state = STATES[computer.state];
    const current = R.deployPanel.shows(computer.name) ? ' aria-current="true"' : '';
    return `
      <button type="button" class="dp-row" data-deploy-computer="${esc(computer.name)}"${current}>
        <b>${esc(computer.name)}</b>
        <span>${esc(computer.os || '')}</span>
        ${badge(state.label, state.color)}
        <span class="dp-more">${esc(lineAbout(computer))}</span>
        ${svg('right')}
      </button>`;
  }

  function showButton(show) {
    const count = computers.filter(show.has).length.toLocaleString();
    return `
      <button type="button" data-deploy-show="${show.key}" aria-pressed="${show.key === showing}">${show.label} ${count}</button>`;
  }

  function computerList() {
    if (!computers) {
      const text = computersProblem || 'Reading computers from Active Directory';
      return `<p class="hint${computersProblem ? ' problem' : ''}">${esc(text)}</p>`;
    }

    const shown = computers.filter(SHOWS.find((show) => show.key === showing).has);
    return `
      <div class="seg dp-seg" role="group" aria-label="Show">${SHOWS.map(showButton).join('')}</div>
      <div class="dp-rows">${shown.map(computerRow).join('') || '<p class="hint">No computers to show.</p>'}</div>`;
  }

  function computersCard() {
    const domain = esc(deployment.domain || 'the domain');
    return card({
      icon: 'monitor',
      title: 'Computers',
      text: `Every enabled computer in ${domain}. A computer where the install failed tries again when you click Deploy again.`,
      body: computerList(),
    });
  }

  function byHandCard(server) {
    if (!installer?.msi) {
      return '';
    }

    const fingerprint = installer.fingerprint ? ` FINGERPRINT=${installer.fingerprint}` : '';
    const command = `msiexec /i RabbidLab-Client-${installer.version}.msi /qn SERVER=${server || location.origin}${fingerprint}`;
    return card({
      icon: 'download',
      title: 'Install on one computer',
      text: 'Download the installer and run it on the computer. It already knows this server. For a silent install, run the command as an administrator.',
      beside: `
        <a class="ds-btn dp-get" href="/api/clients/download" download>${svg('download')}Download the installer</a>`,
      body: copyBox(command),
    });
  }

  function draw() {
    const box = $('dv-deploy');
    if (!isOpen()) {
      return;
    }

    if (!deployment) {
      drawn = '';
      if (problem) {
        box.innerHTML = `<p class="hint problem">${esc(problem)}</p>`;
      } else {
        R.skeleton(box, 'rows', 4);
      }
      return;
    }

    const picked = pickedAddress();
    const html = `
      <div class="deploy">
        ${groupPolicyCard(picked)}
        ${computersCard()}
        ${byHandCard(picked)}
        ${card({
          icon: 'shield',
          title: 'Using Intune for Defender?',
          text: 'Add both paths to your attack surface reduction policy, under Attack Surface Reduction Only Exclusions.',
          body: deployment.clientPaths.map(copyBox).join(''),
        })}
      </div>`;

    // a redraw would close an open drop-down
    if (html !== drawn || !box.querySelector(':scope > .deploy')) {
      drawn = html;
      box.innerHTML = html;
    }
  }

  // --- deploy and stop ---
  async function change({ path, body, done, failed }) {
    try {
      await R.gpoChange(path, body, $('dv-deploy'));
      toast(...done);
    } catch (error) {
      if (!error.cancelled) {
        toast(failed, error.message, { tone: 'warn' });
      }
    }
    deployment = null;
    load();
  }

  function askDeploy() {
    const server = $('deploy-server').value;
    const title = deployment.gpo ? 'Deploy the client again?' : 'Deploy the client to all computers?';
    const lead = `All computers in the domain install the client at the next Group Policy refresh and connect to ${server}.`;
    sure(title, lead, 'Deploy', () => change({
      path: '/api/gpo/client',
      body: { server },
      done: ['Client deployed.', 'Computers install it at the next Group Policy refresh, within about 90 minutes.'],
      failed: 'Could not deploy the client.',
    }));
  }

  function askStop() {
    const lead = 'The GPO no longer applies to the domain, so no new computers install the client. Computers that already have it keep it.';
    sure('Stop deploying the client?', lead, 'Stop deploying', () => change({
      path: '/api/gpo/client/stop',
      body: {},
      done: ['Client deployment stopped.'],
      failed: 'Could not stop deploying the client.',
    }));
  }

  $('dv-deploy').addEventListener('click', (event) => {
    const show = event.target.closest('[data-deploy-show]');
    const row = event.target.closest('[data-deploy-computer]');
    const copy = event.target.closest('[data-deploy-copy]');

    if (show) {
      showing = show.dataset.deployShow;
      draw();
    } else if (row) {
      R.deployPanel.toggle(row.dataset.deployComputer);
      draw();
    } else if (copy) {
      R.copyText(copy.dataset.deployCopy, 'to the clipboard');
    } else if (event.target.closest('[data-deploy-go]')) {
      askDeploy();
    } else if (event.target.closest('[data-deploy-stop]')) {
      askStop();
    }
  });

  // --- Devices ---
  D.lists.deploy = ['Deploy the client', 'download', 'Install the client on all computers with one GPO, plus the Intune exclusions.'];
  D.more.deploy = {
    table: 'dv-deploy',
    rows: () => [],
    count: () => '',
    can: () => has('seats.add') && has('gpo.view'),
    noun: 'settings',
    grid: () => ({ draw }),
    load,
    empty: () => '',
    every: 60000, // it all comes from AD
  };

  // gpo-gpmc.js just installed it
  document.addEventListener('rabbidlab:gpmc', () => {
    if (deployment || isOpen()) {
      deployment = null;
      load();
    }
  });

  R.deploy = {
    STATES,
    draw,
    canDeploy,
    hasInstaller: () => !!installer?.msi,
    find: (name) => computers?.find((computer) => computer.name === name),
    replace(computer) {
      computers = computers.map((c) => (c.name === computer.name ? computer : c));
    },
  };
})();
