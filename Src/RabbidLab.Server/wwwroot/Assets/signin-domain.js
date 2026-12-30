// the domain an account signs in from and the controller that checks its password
(() => {
  const { $, getJson, makeCombo } = window.RabbidLabSignIn;
  const AUTOMATIC = 'Automatic';

  // the answer of /api/signin
  let lab = null;
  let domainBox = null;
  let serverBox = null;
  let changedByHand = null;

  let domains = [];
  let shortNames = {};
  let domainsRead = null;

  let controllers = [];
  // empty is Automatic
  let server = '';
  let appliedDomain = '';
  let allowedDomain = '';
  let isStarted = false;

  // why no controller answers, when the server can tell
  let warning = null;
  let isWarningWanted = false;
  let lastRead = 0;
  let retry = 0;

  function typedDomain() {
    return $('ad-domain').value.trim();
  }

  function shortServer(name) {
    return name.split('.')[0].toUpperCase();
  }

  function whereError(text) {
    $('where-error').textContent = text;
    $('where-error').hidden = !text;
  }

  // mark goes in the box, line under the Sign in button
  function serverWords() {
    if (server) {
      const chosen = controllers.find((controller) => controller.name === server);
      const isOff = !!chosen && !chosen.online;
      const answers = isOff ? 'unreachable' : 'online';
      return {
        mark: chosen ? answers : '',
        line: `${shortServer(server)}${isOff ? ' (unreachable)' : ''}`,
        isOff,
      };
    }

    // the server sorts them, the fastest is first
    const nearest = controllers.find((controller) => controller.online);
    if (nearest) {
      const name = shortServer(nearest.name);
      return { mark: `using ${name}`, line: name, isOff: false };
    }
    if (controllers.length) {
      return { mark: 'none reachable', line: 'a domain controller (none reachable)', isOff: true };
    }
    return { mark: '', line: 'the fastest domain controller', isOff: false };
  }

  function drawServer() {
    const { mark, line, isOff } = serverWords();
    $('server-now').textContent = mark;
    $('server-now').hidden = !mark;
    $('server-now').classList.toggle('off', isOff);

    $('ad-context-dc').textContent = line;
    $('ad-context-dc').classList.toggle('off', isOff);
    $('ad-context-dc').classList.toggle('unknown', !controllers.length);
  }

  function drawWarning() {
    const isShown = lab.setUp && isWarningWanted && !!warning;
    $('net-note').hidden = !isShown;
    if (isShown) {
      $('net-head').textContent = warning.title;
      $('net-text').textContent = warning.text;
    }
  }

  // quiet is the same question again, the box doesn't go blank for that
  async function readControllers(isQuiet = false) {
    lastRead += 1;
    const mine = lastRead;
    clearTimeout(retry);
    if (!isQuiet) {
      controllers = [];
      drawServer();
    }

    const domain = typedDomain();
    if (!domain) {
      return;
    }

    const path = lab.setUp ? '/api/signin/controllers' : '/api/setup/directory/controllers';
    const answer = await getJson(`${path}?domain=${encodeURIComponent(domain)}`).catch(() => null);
    // another domain by now
    if (mine !== lastRead) {
      return;
    }

    const isOther = domain.toLowerCase() !== allowedDomain;
    if (lab.setUp && isOther && answer && !answer.ok && answer.body.error) {
      whereError(answer.body.error);
      $('ad-domain').value = allowedDomain;
      applyDomain();
      return;
    }

    if (answer?.ok) {
      allowedDomain = domain.toLowerCase();
      controllers = answer.body.controllers;
      warning = answer.body.why;
    } else {
      controllers = [];
      warning = null;
    }
    drawServer();
    drawWarning();
    serverBox.refresh();

    // the warning goes by itself once the VPN is off
    if (warning) {
      retry = setTimeout(() => readControllers(true), 10000);
    }
  }

  function applyDomain() {
    const domain = typedDomain();
    if (domain.toLowerCase() === appliedDomain) {
      return;
    }

    appliedDomain = domain.toLowerCase();
    // only the lab's own domain has a controller picked in Settings
    server = (domain === lab.domain && lab.server) || '';
    $('ad-server').value = server || AUTOMATIC;
    $('ad-context-domain').textContent = domain;
    readControllers();
  }

  function useTypedDomain() {
    whereError('');
    changedByHand();
    if (lab.setUp) {
      $('ad-domain').value = typedDomain().toLowerCase() || allowedDomain;
    }
    applyDomain();
  }

  // Enter on a row already picked that row
  function useDomainOnEnter(event) {
    if (event.key === 'Enter' && !event.defaultPrevented) {
      domainBox.close();
      useTypedDomain();
    }
  }

  function pickDomain() {
    whereError('');
    changedByHand();
    applyDomain();
  }

  function pickServer(row) {
    changedByHand();
    server = row.name;
    drawServer();
  }

  function serverRows() {
    const nearest = controllers.find((controller) => controller.online);
    const automatic = {
      name: '',
      label: AUTOMATIC,
      note: nearest ? `Currently ${shortServer(nearest.name)}` : '',
    };
    const others = controllers.map(({ name, online, ms }) => ({
      name,
      label: name,
      note: online ? `${ms} ms` : 'Unreachable',
      tone: online ? 'ok' : 'bad',
    }));
    return [automatic, ...others];
  }

  function noDomains() {
    return lab.setUp
      ? 'No domain in the list matches. Press Enter to use the one you typed.'
      : 'No domains found from this computer. Enter the domain name.';
  }

  // where they can sign in from, only asked once somebody needs it
  async function readDomains() {
    const answer = await getJson('/api/signin/domains').catch(() => null);
    if (!answer?.ok) {
      setTimeout(() => {
        domainsRead = null;
      }, 10000);
      return;
    }

    domains = answer.body.domains;
    shortNames = answer.body.shortNames;
    domainBox.refresh();
  }

  function needDomains() {
    domainsRead ??= readDomains();
    return domainsRead;
  }

  function hasAskedDomains() {
    return !!domainsRead;
  }

  // LAB\name has the short name, name@lab.contoso.com never does
  function findDomain(text, canBeShort) {
    return domains.find((name) => name === text || (canBeShort && shortNames[name]?.toLowerCase() === text));
  }

  async function findDomainsHere() {
    if (lab.thisDomain) {
      $('ad-domain').value = lab.thisDomain;
    }

    const answer = await getJson('/api/setup/directory/domains').catch(() => null);
    domains = answer?.ok ? answer.body.domains : [];
    if (!typedDomain() && domains.length) {
      $('ad-domain').value = domains[0];
    }
    domainBox.refresh();
  }

  async function startDirectory() {
    if (isStarted) {
      return;
    }

    isStarted = true;
    if (lab.setUp) {
      $('ad-domain').value = lab.domain;
      $('ad-context-domain').textContent = lab.domain;
    } else {
      await findDomainsHere();
    }

    if (typedDomain()) {
      applyDomain();
    }
  }

  // nothing is asked of the domain before its form shows
  function showDirectory(isShown) {
    isWarningWanted = isShown;
    drawWarning();
    if (isShown) {
      startDirectory();
    }
  }

  function where() {
    return { domain: typedDomain(), server };
  }

  // for a name typed with its domain, a server only comes along on the way back
  function goToDomain(domain, wantedServer) {
    if (!isStarted || domain === typedDomain().toLowerCase()) {
      return;
    }

    whereError('');
    $('ad-domain').value = domain;
    applyDomain();
    if (wantedServer !== undefined) {
      server = wantedServer;
      $('ad-server').value = server || AUTOMATIC;
    }
  }

  function startDomain(answer, whenChangedByHand) {
    lab = answer;
    changedByHand = whenChangedByHand;
    if (lab.setUp) {
      domains = [lab.domain];
      server = lab.server || '';
      allowedDomain = lab.domain;
    }

    domainBox = makeCombo({
      input: 'ad-domain',
      list: 'domain-list',
      arrow: 'domain-open',
      rows: () => domains.map((name) => ({ label: name })),
      empty: noDomains,
      pick: pickDomain,
      canType: true,
    });
    serverBox = makeCombo({
      input: 'ad-server',
      list: 'server-list',
      arrow: 'server-open',
      rows: serverRows,
      empty: () => 'Enter the domain first.',
      pick: pickServer,
      canType: false,
    });
    $('ad-server').value = server || AUTOMATIC;

    $('ad-domain').addEventListener('change', useTypedDomain);
    if (lab.setUp) {
      $('ad-domain').addEventListener('keydown', useDomainOnEnter);
    }
  }

  Object.assign(window.RabbidLabSignIn, {
    startDomain,
    showDirectory,
    whereError,
    needDomains,
    hasAskedDomains,
    findDomain,
    where,
    goToDomain,
  });
})();
