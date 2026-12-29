// one computer on Deploy the client: is the client on it, and what its install log says
(() => {
  const R = window.RabbidLab;
  const { deploy, esc, svg, panel, toast, day, stamp, head, section, strip } = R;

  const wholeLogs = {}; // the server only keeps the last lines, so Download needs these

  const say = (text) => `<p class="dp-say">${esc(text)}</p>`;

  function readButton(computer, label) {
    if (!deploy.canDeploy()) {
      return '';
    }
    return `
      <button type="button" class="ds-btn" data-deploy-log="${esc(computer.name)}">${svg('refresh')}${label}</button>`;
  }

  function clientSection(computer) {
    if (computer.state === 'pending') {
      return section('Client', say('The client is installed and waiting for approval. Approve this computer under Computers.'));
    }

    const seen = computer.online ? 'This computer is online.' : `It last checked in ${stamp(computer.seen)}.`;
    return section('Client', say(`The client is installed and approved. ${seen}`));
  }

  function noLogSection(computer) {
    const text = computer.log
      ? 'There is no install log on this computer, so the installer has not run there. Computers run it at a Group Policy refresh after the GPO changes.'
      : 'Read the install log from this computer to see whether the installer ran and what it reported. The computer must be turned on.';
    const button = readButton(computer, computer.log ? 'Read again' : 'Get install log');
    return section('Install log', `${say(text)}<div class="dp-log-acts">${button}</div>`);
  }

  function logSections(computer) {
    const { log, advice } = computer;
    const lines = log.tail || '';
    const parts = [];

    if (log.status === 0) {
      parts.push(section('Result', say('The installer finished successfully, but the client has not connected to this server yet.')));
    } else {
      parts.push(log.reason ? section('Error', say(log.reason)) : '');
      parts.push(advice ? section('Recommended action', say(advice)) : '');
    }

    parts.push(section('Install log', `
      <pre class="code-box dp-log">${esc(lines)}</pre>
      <div class="dp-log-acts">
        <button type="button" class="ds-btn" data-deploy-copy="${esc(lines)}">${svg('copy')}Copy</button>
        <button type="button" class="ds-btn" data-deploy-save="${esc(computer.name)}">${svg('download')}Download</button>
        ${readButton(computer, 'Read again')}
      </div>`));
    return parts.join('');
  }

  function body(computer) {
    if (['installed', 'pending'].includes(computer.state)) {
      return clientSection(computer);
    }
    return computer.log?.written ? logSections(computer) : noLogSection(computer);
  }

  function resultText(status) {
    if (status === 0) {
      return 'Installed (0)';
    }
    return status ? `Failed (${status})` : 'Not finished';
  }

  function facts(computer) {
    const { log, version, lastSignIn } = computer;
    const rows = [['Status', deploy.STATES[computer.state].label]];
    if (version) {
      rows.push(['Client', esc(version)]);
    }

    if (log?.written) {
      rows.push(['Result', resultText(log.status)]);
      rows.push(['Installer', esc(log.version || '')]);
      rows.push(['Log written', stamp(log.written)]);
    }

    if (log) {
      rows.push(['Log read', `${stamp(log.read)} by ${esc(log.by)}`]);
    } else {
      rows.push(['Last sign-in', lastSignIn ? day(lastSignIn) : 'Never']);
    }
    return strip(rows);
  }

  const installerBar = () => `
    <div class="dw-bar">
      <a class="dw-qa" href="/api/clients/download" download>${svg('download')}<span>Download the installer</span></a>
    </div>`;

  function draw() {
    if (!panel.is('deploy')) {
      return;
    }

    const computer = deploy.find(panel.key);
    if (!computer) {
      panel.close();
      return;
    }

    const isServer = computer.controller || /server/i.test(computer.os || '');
    const about = [computer.os, deploy.STATES[computer.state].label].filter(Boolean).join(' · ');
    panel.body.innerHTML = head(isServer ? 'server' : 'monitor', computer.name, about)
      + facts(computer)
      + body(computer)
      + (deploy.hasInstaller() ? installerBar() : '');
  }

  function toggle(name) {
    if (panel.shows('deploy', name)) {
      panel.close();
      return;
    }
    panel.open('deploy', name);
    draw();
  }

  function sayRead(computer) {
    const { name, log } = computer;
    if (!log.written) {
      toast(`No install log on ${name}.`, 'The installer has not run on this computer.');
    } else if (log.status === 0) {
      toast(`The install on ${name} succeeded.`);
    } else {
      toast(`Read the install log from ${name}.`, log.status ? `Windows Installer result ${log.status}.` : '');
    }
  }

  async function readLog(name) {
    try {
      const { computer, text } = await R.gpoChange('/api/gpo/client/log', { computer: name }, panel.body, 'Reading the install log');
      deploy.replace(computer);
      if (text) {
        wholeLogs[computer.name] = text;
      }
      sayRead(computer);
    } catch (error) {
      if (!error.cancelled) {
        toast('Could not read the install log.', error.message, { tone: 'warn' });
      }
    }
    deploy.draw();
    draw();
  }

  function saveLog(name) {
    const text = wholeLogs[name] || deploy.find(name).log.tail || '';
    R.saveFile(`${name}-RabbidLab-Client-install.log`, [text.replace(/\r?\n/g, '\r\n')], 'text/plain');
  }

  panel.body.addEventListener('click', (event) => {
    const read = event.target.closest('[data-deploy-log]');
    const save = event.target.closest('[data-deploy-save]');
    const copy = event.target.closest('[data-deploy-copy]');

    if (read) {
      readLog(read.dataset.deployLog);
    } else if (save) {
      saveLog(save.dataset.deploySave);
    } else if (copy) {
      R.copyText(copy.dataset.deployCopy, 'to the clipboard');
    }
  });

  // unmarks its row
  panel.el.addEventListener('close', deploy.draw);

  window.addEventListener('hashchange', () => {
    const [page, , rest] = R.where();
    if (panel.is('deploy') && (page !== 'seats' || rest[0] !== 'deploy')) {
      panel.close();
    }
  });

  R.deployPanel = { draw, toggle, shows: (name) => panel.shows('deploy', name) };
})();
