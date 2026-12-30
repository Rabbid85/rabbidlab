// Overview: What needs you, a line for everything that's wrong or waiting
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const D = R.devices;
  const { ISSUES, middle } = O;
  const { esc, svg, has, listed } = R;

  const seesComputers = () => has('seats.view');

  // names(): what's waiting, empty or nothing when there's none or it isn't read yet
  const AREAS = {
    alerts: {
      icon: 'bell',
      tone: 'bad',
      can: () => R.alerts.canSee(),
      names: () => R.alerts.waiting()?.map((alert) => alert.kind.name),
    },
    domain: {
      icon: 'shield',
      tone: 'bad',
      can: () => has('ad.view'),
      names: () => R.domainChecks.failed()?.map((check) => check.name),
    },
    network: {
      icon: 'radar',
      tone: 'warn',
      can: () => has('network.view'),
      names: () => R.networkNow()?.devices.filter((device) => device.isNew).map(R.networkParts.name),
    },
  };

  // --- computers ---
  function line({ attributes, name, icon, tone, sub, count, fix = null, isOn }) {
    const pressed = isOn === undefined ? '' : ` aria-pressed="${isOn}"`;
    return O.line({
      className: isOn ? 'on' : '',
      attributes: attributes + pressed,
      picture: fix?.isRunning ? O.spinner : '',
      icon,
      tone,
      name,
      sub: fix?.progress || sub,
      end: `<em>${count}</em>`,
    });
  }

  const seenIssues = () => Object.keys(ISSUES).filter((key) => key !== 'failed' || R.queue.canSee());
  const issuesNow = () => seenIssues().filter((key) => O.withIssue(key).length);
  const namesWith = (key) => O.namesOf(O.withIssue(key).map((computer) => computer.computer));

  // without the computers in the middle a line opens what fixes it
  function whatOpens(key, fix) {
    if (key === 'failed') {
      return 'data-hm-queue';
    }
    if (fix?.computers) {
      const ids = fix.computers.map((computer) => computer.id);
      return `data-hm-fix="${key}" data-on="${esc(ids.join())}"`;
    }
    return fix ? 'disabled' : 'data-hm-seats';
  }

  function issueLine(key, isInMiddle) {
    const computers = O.withIssue(key);
    const fix = O.fixOf(key, computers);
    return line({
      ...ISSUES[key],
      attributes: isInMiddle ? `data-hm-pick="${key}"` : whatOpens(key, fix),
      sub: namesWith(key),
      count: computers.length,
      fix,
      isOn: isInMiddle ? middle.issue === key : undefined,
    });
  }

  function fineWords(wrong) {
    const fine = seenIssues().filter((key) => !wrong.includes(key)).map((key) => ISSUES[key].none);
    return O.computers.length && fine.length ? `No ${listed(fine, 'or')}.` : '';
  }

  // --- alerts, checks and devices ---
  const areasNow = () => Object.keys(AREAS).filter((id) => AREAS[id].can() && AREAS[id].names()?.length);

  function areaLine(id, isInMiddle) {
    const { icon, tone, names } = AREAS[id];
    return line({
      attributes: isInMiddle ? `data-hm-look="${id}"` : `data-hm-area="${id}"`,
      icon,
      tone,
      name: R.waiting.lists[id].name,
      sub: O.namesOf([...new Set(names())]),
      count: names().length,
      isOn: isInMiddle ? middle.waiting === id : undefined,
    });
  }

  function allLine() {
    return line({
      attributes: 'data-hm-every',
      icon: 'monitor',
      name: 'All computers',
      sub: 'The worst first',
      count: O.computers.length,
      isOn: !middle.waiting && !middle.issue,
    });
  }

  function draw() {
    const place = O.find('needs');
    if (!place) {
      return;
    }
    const { element } = place;
    if (seesComputers() && D.reading()) {
      if (!element.firstChild) {
        R.skeleton(element, 'rows', 4);
      }
      return;
    }

    const isInMiddle = !!O.find('pcs')?.isWide;
    const wrong = seesComputers() ? issuesNow() : [];
    const lines = [
      ...wrong.map((key) => issueLine(key, isInMiddle)),
      ...areasNow().map((id) => areaLine(id, isInMiddle)),
    ];
    const fine = (seesComputers() && fineWords(wrong)) || 'Nothing else is waiting.';
    O.write(element, `
      ${isInMiddle && O.computers.length ? allLine() : ''}
      ${lines.join('')}
      <p class="hm-fine">
        <i>${svg('check')}</i>
        <span>${lines.length ? fine : 'Nothing needs doing.'}</span>
      </p>`);
  }

  // --- the shelf ---
  function peek() {
    if (seesComputers() && D.reading()) {
      return undefined;
    }
    const issues = seesComputers() ? issuesNow() : [];
    return O.firstThree([
      ...issues.map((key) => [ISSUES[key].tone, ISSUES[key].name, namesWith(key)]),
      ...areasNow().map((id) => [AREAS[id].tone, R.waiting.lists[id].name, String(AREAS[id].names().length)]),
    ], (line) => line, 'Nothing needs doing.');
  }

  Object.assign(O.clicks, {
    hmFix: (key, element) => O.fixComputers(key, element.dataset.on.split(',')),
    hmQueue() {
      location.hash = '#queue';
    },
    hmSeats() {
      location.hash = '#seats';
    },
    hmArea: (id) => R.waiting.open(id),
  });

  O.parts.needs = {
    title: 'What needs you',
    icon: 'alert',
    about: 'Problems, alerts and new devices',
    group: 'Overview',
    can: () => seesComputers() || Object.values(AREAS).some((area) => area.can()),
    draw,
    peek,
  };
})();
