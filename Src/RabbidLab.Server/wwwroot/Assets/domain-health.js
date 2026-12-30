// Domain health, Checks: the list, a check in the side panel, changing its setting and fixing what it found
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, badge, count, nameCell, say } = R;
  const { directory } = R;
  const { lists, KIND_PAGES } = directory;
  const { mutedCell, picture, column } = R.directoryParts;

  // in the order the list has them
  const AREA_ICONS = {
    'Passwords and lockout': 'lock',
    'Privileged accounts': 'crown',
    'Kerberos and delegation': 'ticket',
    'Stale objects': 'hourglass',
    'Domain and forest': 'tree',
    'Domain controllers': 'server',
    'Certificates (AD CS)': 'certificate',
    Trusts: 'link',
    DNS: 'signpost',
  };
  const AREAS = Object.keys(AREA_ICONS);
  const RESULTS = {
    bad: badge('Failed', 'red'),
    warn: badge('Warning', 'amber'),
    info: badge('Info', 'grey'),
    unknown: badge('Unknown', 'grey'),
    good: badge('Passed', 'green'),
  };
  const RESULT_ORDER = Object.keys(RESULTS);
  const FOUND_ICONS = { cert: 'certificate', trust: 'link', zone: 'signpost' };
  const POLICY_SETTINGS = ['length', 'complex', 'reversible', 'history', 'maxage', 'minage', 'lockout', 'duration'];
  const MOST_FOUND = 50; // the server sends no more than this

  let adminName = ''; // stays in the box while you change a few settings

  const foundNames = (check) => (check.found || []).map((found) => found.name);
  const iconOf = (check) => AREA_ICONS[check.area] || 'shield';
  const areaKey = (area) => area.toLowerCase().replace(/[^a-z]+/g, '-').replace(/-$/, '');
  const hasResult = (tone) => (check) => check.tone === tone;

  // --- what fixes a check, run on each account it found ---
  const flagFix = (flag, on = false) => (found) => R.directoryChanges.requests.flag(found, flag, on);
  const FIXES = {
    'notreq-off': { label: 'Require a password', doing: 'Requiring a password', icon: 'lock', request: flagFix('notreq') },
    'noexpiry-off': {
      label: 'Set passwords to expire',
      doing: 'Setting passwords to expire',
      icon: 'calendar',
      request: flagFix('noexpiry'),
    },
    'reversible-off': {
      label: 'Disable reversible encryption',
      doing: 'Disabling reversible encryption',
      icon: 'lock',
      request: flagFix('reversible'),
    },
    'sensitive-on': { label: 'Mark as sensitive', doing: 'Marking as sensitive', icon: 'shield', request: flagFix('sensitive', true) },
    'preauth-on': {
      label: 'Require preauthentication',
      doing: 'Requiring preauthentication',
      icon: 'ticket',
      request: flagFix('preauth'),
    },
    'des-off': { label: 'Disable DES', doing: 'Disabling DES', icon: 'ticket', request: flagFix('des') },
    disable: {
      label: 'Disable',
      doing: 'Disabling',
      icon: 'user-off',
      asksFirst: true,
      permission: 'ad.enable',
      request(found) {
        const isComputer = found.kind === 'computer';
        const row = isComputer ? { name: found.username || found.name } : found;
        return R.directoryChanges.requests.enable(isComputer ? 'computers' : 'users', row, false);
      },
    },
  };

  function fixFor(check) {
    const fix = FIXES[check.act];
    return fix && R.has(fix.permission || 'ad.change') ? fix : null;
  }

  function canFix(check, found) {
    return found.kind === 'user' || (check.act === 'disable' && found.kind === 'computer');
  }

  // --- the side panel ---
  function foundRow(check, found, index, hasTicks) {
    const face = FOUND_ICONS[found.kind]
      ? `<span class="pic small">${svg(FOUND_ICONS[found.kind])}</span>`
      : picture(found.kind, found.name, 'small');
    const box = `<input type="checkbox" data-dwf-tick="${index}" checked aria-label="Select ${esc(found.name)}">`;
    const tick = canFix(check, found) ? `<label class="tk">${box}</label>` : '<span class="tk"></span>';
    const open = `
      <button type="button" class="at-more dwf-open" data-dwf-open="${index}" data-tip="Open" aria-label="Open ${esc(found.name)}">
        ${svg('right')}
      </button>`;
    return `
      <div class="mrow">
        ${hasTicks ? tick : ''}
        ${face}
        <div class="two"><b>${esc(found.name)}</b><small>${esc(found.where || '')}</small></div>
        ${found.kind in KIND_PAGES ? open : ''}
      </div>`;
  }

  function foundSection(check) {
    const found = check.found || [];
    if (!found.length) {
      return '';
    }

    const fix = fixFor(check);
    const hasTicks = Boolean(fix) && found.some((one) => canFix(check, one));
    const button = hasTicks ? `<button type="button" class="small" data-dwf-act>${svg(fix.icon)}${esc(fix.label)}</button>` : '';
    const cut = `<p class="hint">Showing the first ${MOST_FOUND}. The CSV export contains the same ${MOST_FOUND}.</p>`;
    return R.section(`Affected objects <small>${found.length}</small>`, `
      <div class="dw-list">${found.map((one, index) => foundRow(check, one, index, hasTicks)).join('')}</div>
      ${found.length >= MOST_FOUND ? cut : ''}
      <p class="hint problem" id="dwf-problem" hidden></p>`, button);
  }

  function howToLink(check) {
    if (check.key === 'recycle') {
      return `<a class="dw-link" href="#ad/recycle">${svg('trash')}Recycle Bin</a>`;
    }
    if (check.key === 'admins') {
      return `<button type="button" class="dw-link" data-dws-admins>${svg('users')}Open Domain Admins</button>`;
    }
    return '';
  }

  function valueBox(check) {
    if (check.edit === 'switch') {
      const choices = [[1, 'Enabled'], [0, 'Disabled']].map(([value, label]) => {
        const isOn = Number(check.value) === value;
        return `<button type="button" role="radio" data-dws-v="${value}" aria-pressed="${isOn}" aria-checked="${isOn}">${label}</button>`;
      });
      return `
        <label>New value</label>
        <div class="seg dws-seg" id="dws-value" role="radiogroup" aria-label="New value">${choices.join('')}</div>`;
    }
    const attributes = `id="dws-value" min="${check.min}" max="${check.max}" value="${check.value ?? ''}"`;
    return `
      <label for="dws-value">New value</label>
      <span class="dws-num">${R.stepper(attributes)}<span>${esc(check.unit || '')}</span></span>
      <small class="hint">Between ${check.min} and ${check.max}.</small>`;
  }

  function changeSection(check) {
    if (!check.edit || !R.has('ad.connect')) {
      const links = `<div class="dw-links">${howToLink(check)}</div>`;
      return check.how ? R.section('Change setting', `<p class="dw-how">${esc(check.how)}</p>`, links) : '';
    }

    const isPolicy = POLICY_SETTINGS.includes(check.key);
    return R.section('Change setting', `
      <div class="form dws-form">
        ${valueBox(check)}
        <label for="dws-user">Domain admin</label>
        <input id="dws-user" autocomplete="off" spellcheck="false" placeholder="CONTOSO\\administrator" value="${esc(adminName)}">
        <label for="dws-pass">Password</label>
        <input type="password" id="dws-pass" autocomplete="new-password">
        <small class="hint">
          ${isPolicy ? 'Saved in the Default Domain Policy and applied to the domain immediately.' : ''}
          These credentials are used once and are not stored.
        </small>
      </div>
      <p class="hint problem" id="dws-problem" hidden></p>
      <div class="dws-foot"><button type="button" class="primary" data-dws-save>Save</button></div>`);
  }

  function drawPanel(check) {
    const { fact } = R;
    const { facts } = R.directoryPanel;
    return `
      ${R.head(iconOf(check), check.name, check.area)}
      <div class="dw-status">${RESULTS[check.tone] || ''}</div>
      ${facts('Check', [
        fact('Current', esc(check.now)),
        fact('Recommended', esc(check.recommended)),
        fact('Details', esc(check.about), true),
      ])}
      ${foundSection(check)}
      ${check.fix ? R.section('Recommended action', `<p class="dw-how">${esc(check.fix)}</p>`) : ''}
      ${changeSection(check)}
      ${check.source ? `<p class="dw-src">Source: ${esc(check.source)}</p>` : ''}`;
  }

  // --- saving and fixing ---
  async function saveSetting(check) {
    const box = $('dws-value');
    const isOn = box.querySelector('[aria-pressed="true"]')?.dataset.dwsV === '1';
    const value = check.edit === 'switch' ? String(isOn) : box.value.trim();
    const password = $('dws-pass').value;
    adminName = $('dws-user').value.trim();

    say('dws-problem', '');
    if (!adminName || !password) {
      say('dws-problem', 'Enter domain admin credentials to change this setting.');
      return;
    }

    R.busy($('dw-body'), `Changing ${check.name}…`);
    try {
      const path = `/api/ad/domain/${encodeURIComponent(check.key)}`;
      R.domainChecks.note(await R.send(path, { value, username: adminName, password }));
      R.busy($('dw-body'), '');
      directory.draw();
      R.directoryPanel.draw();
      R.toast(`${check.name} changed.`, directory.find('domain', check.key)?.now || '');
    } catch (error) {
      R.busy($('dw-body'), '');
      say('dws-problem', error.message);
    }
  }

  async function runFix(check, fix, accounts) {
    const failed = [];
    const undoable = [];
    for (const [index, account] of accounts.entries()) {
      const place = accounts.length > 1 ? `${index + 1} of ${accounts.length}: ` : '';
      R.busy($('dw-body'), `${fix.doing}…`, place + account.name);
      try {
        const answer = await R.send(...fix.request(account));
        if (answer?.change?.undo) {
          undoable.push(answer.change.id);
        }
      } catch (error) {
        failed.push(`${account.name}: ${error.message}`);
      }
    }

    delete lists.users;
    delete lists.computers;
    try {
      await R.domainChecks.read();
    } catch {
      // the list stays as it was
    }
    R.busy($('dw-body'), '');
    directory.draw();
    R.directoryPanel.draw();

    const done = accounts.length - failed.length;
    if (done) {
      R.toast(`Fixed ${count(done, 'account')}.`, check.name, { action: R.directoryChanges.undoAction(undoable) });
    }
    if (failed.length) {
      say($('dwf-problem') ? 'dwf-problem' : 'dir-problem', failed.join(' '));
    }
  }

  function fixTicked(check) {
    const fix = fixFor(check);
    const ticks = [...$('dw-body').querySelectorAll('[data-dwf-tick]:checked')];
    const accounts = ticks.map((tick) => check.found[Number(tick.dataset.dwfTick)]);
    if (!fix || !accounts.length) {
      return;
    }
    if (!fix.asksFirst) {
      runFix(check, fix, accounts);
      return;
    }

    const names = accounts.slice(0, 5).map((account) => account.name).join(', ');
    const others = accounts.length > 5 ? ` and ${accounts.length - 5} more` : '';
    R.sure(
      `${fix.label} ${count(accounts.length, 'account')}?`,
      `${names}${others}. They can be enabled again later.`,
      fix.label,
      () => runFix(check, fix, accounts),
    );
  }

  function clickPanel(event, check) {
    const on = (selector) => event.target.closest(selector);
    const choice = on('[data-dws-v]');
    const open = on('[data-dwf-open]');
    if (choice) {
      for (const button of choice.parentElement.children) {
        button.setAttribute('aria-pressed', String(button === choice));
        button.setAttribute('aria-checked', String(button === choice));
      }
    } else if (open) {
      directory.openChanged(check.found[Number(open.dataset.dwfOpen)]);
    } else if (on('[data-dws-save]')) {
      saveSetting(check);
    } else if (on('[data-dws-admins]')) {
      directory.openWhenRead('groups', (group) => /^Domain Admins$/i.test(group.name));
    } else if (on('[data-dwf-act]')) {
      fixTicked(check);
    }
  }

  directory.pages.domain = {
    title: 'Domain health',
    icon: 'shield',
    nouns: ['check', 'checks'],
    every: 5 * 60000,
    stats: ['all', 'off', 'look', 'notes'],
    key: (check) => check.key,
    load: () => R.get('/api/ad/domain'),
    find: (check) => [check.name, check.area, check.now, check.about, check.source, ...foundNames(check)],
    views: [
      ['View', [
        { key: 'all', label: 'All checks' },
        { key: 'off', label: 'Failed', tone: 'red', where: hasResult('bad') },
        { key: 'look', label: 'Warning', tone: 'amber', where: hasResult('warn') },
        { key: 'notes', label: 'Info', quiet: true, where: hasResult('info') },
        { key: 'unread', label: 'Unknown', quiet: true, where: hasResult('unknown') },
      ]],
      ['Area', AREAS.map((area) => ({ key: areaKey(area), label: area, where: (check) => check.area === area }))],
    ],
    csv: [
      ['Area', (check) => check.area],
      ['Check', (check) => check.name],
      ['Current', (check) => check.now],
      ['Recommended', (check) => check.recommended],
      ['Result', (check) => check.tone],
      ['Details', (check) => check.about],
      ['Found', (check) => foundNames(check).join('; ')],
      ['Source', (check) => check.source],
    ],
    cols: [
      column('name', 'Check', 300, (check) => check.name, { fixed: true, cell: (check) => nameCell(iconOf(check), check.name) }),
      column('area', 'Area', 170, (check) => AREAS.indexOf(check.area), { cell: (check) => esc(check.area) }),
      column('now', 'Current', 200, (check) => check.now, { on: true }),
      column('recommended', 'Recommended', 210, (check) => check.recommended, {
        on: true,
        cell: (check) => mutedCell(check.recommended),
      }),
      column('result', 'Result', 170, (check) => RESULT_ORDER.indexOf(check.tone), {
        on: true,
        filter: true,
        cell: (check) => RESULTS[check.tone] || '',
      }),
      column('about', 'Details', 320, (check) => check.about),
      column('source', 'Source', 240, (check) => check.source || '', { cell: (check) => mutedCell(check.source || '') }),
    ],
    drawn: () => {
      if (lists.domain) {
        R.domainChecks.note(lists.domain);
      }
    },
    drawPanel,
    clickPanel,
  };
})();
