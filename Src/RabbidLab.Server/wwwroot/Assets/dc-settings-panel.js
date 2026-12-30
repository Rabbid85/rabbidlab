// Domain health, On each computer: the side panel of one setting, with every computer's value and how to fix it
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, badge, section, dcSettings } = R;
  const { KIND_WORDS, isRead, resultOf, applies, computersOf, current, mark } = dcSettings;

  const DC_GPO = 'Default Domain Controllers Policy';
  const DC_GPO_ID = '{6AC1786C-016F-11D2-945F-00C04FB984F9}';
  const TYPES = { dc: 'Domain controller', server: 'Server', pc: 'PC' };

  let shownKey = '';
  let search = '';
  let isGrouped = false;

  // --- its computers ---
  // AD site for DCs, there's nothing to tell servers or PCs apart by
  const canGroup = (kind) => kind === 'dc' || kind === 'all';
  const placeOf = (computer, kind) => (kind === 'dc' ? computer.site || 'No site' : TYPES[computer.kind]);

  function statusBadge({ ok, problem }) {
    if (ok === true) {
      return badge('Compliant', 'green');
    }
    if (ok === false) {
      return badge('Not compliant', 'red');
    }
    return `<span class="ubadge grey"${problem ? ` data-tip="${esc(problem)}"` : ''}>Could not be read</span>`;
  }

  // the time when it was today, else the day
  function readCell(iso) {
    if (!iso) {
      return '<span>Never</span>';
    }
    return `<span data-tip="${esc(R.when(iso))}">${esc(R.daysFromToday(iso) ? R.dayWord(iso) : R.clock(iso))}</span>`;
  }

  function computerRow(computer, value, kind) {
    return `
      <div class="dcs-mini-r">
        <span>${svg(computer.kind === 'pc' ? 'laptop' : 'server')}${esc(computer.name)}</span>
        <span>${esc(placeOf(computer, kind))}</span>
        <span${value.problem ? ` data-tip="${esc(value.problem)}"` : ''}>${esc(value.value)}</span>
        <span>${statusBadge(value)}</span>
        ${readCell(computer.at)}
      </div>`;
  }

  function groupHeading(name, computers, values, kind) {
    const good = computers.filter((computer) => values[computer.name].ok === true).length;
    return `
      <div class="dcs-mini-g">
        ${svg(kind === 'dc' ? 'globe' : 'server')}
        <b>${esc(name)}</b>
        ${mark(good === computers.length ? 'green' : 'red', `${good} of ${computers.length} compliant`)}
      </div>`;
  }

  // the wrong ones first, then the unread ones
  function rank(value) {
    if (!isRead(value)) {
      return 1;
    }
    return value.ok ? 2 : 0;
  }

  function computerTable({ values }, settings, kind) {
    const wanted = search.trim().toLowerCase();
    const all = computersOf(settings, kind)
      .filter(({ name }) => values[name])
      .sort((a, b) => rank(values[a.name]) - rank(values[b.name]) || a.name.localeCompare(b.name));
    const wordsIn = (computer) => [computer.name, placeOf(computer, kind), values[computer.name].value].join(' ').toLowerCase();
    const isMatch = (computer) => wordsIn(computer).includes(wanted);
    const rows = (computers) => computers.map((computer) => computerRow(computer, values[computer.name], kind)).join('');

    let body = rows(all.filter(isMatch));
    if (isGrouped && canGroup(kind)) {
      const places = [...new Set(all.map((computer) => placeOf(computer, kind)))].sort();
      body = places.map((place) => {
        const mine = all.filter((computer) => placeOf(computer, kind) === place);
        const matches = mine.filter(isMatch);
        return matches.length ? groupHeading(place, mine, values, kind) + rows(matches) : '';
      }).join('');
    }
    return `
      <div class="dcs-mini">
        <div class="dcs-mini-h">
          <span>Computer</span>
          <span>${kind === 'dc' ? 'Site' : 'Type'}</span>
          <span>Value</span>
          <span>Status</span>
          <span>Last read</span>
        </div>
        ${body || '<p class="dcs-none">No computer matches the search.</p>'}
      </div>`;
  }

  function searchBar(kind) {
    const group = `
      <label class="dwa-all">
        <input type="checkbox" id="dcs-group"${isGrouped ? ' checked' : ''}>${kind === 'dc' ? 'Group by site' : 'Group by type'}
      </label>`;
    return `
      <div class="dwa-bar">
        <label class="side-find">
          ${svg('search')}
          <input type="search" id="dcs-find" placeholder="Find a computer or value" aria-label="Find a computer or value"
            autocomplete="off" spellcheck="false" value="${esc(search)}">
        </label>
        ${canGroup(kind) ? group : ''}
      </div>`;
  }

  // --- the top ---
  function topBadge(setting, kind) {
    const { off, unread, total } = resultOf(setting, kind);
    const [, many] = KIND_WORDS[kind];
    const who = (names) => (names.length <= 3 ? R.listed(names) : `${names.length} of ${total} ${many}`);
    if (!total) {
      return badge('Not read yet', 'grey');
    }
    if (off.length) {
      return badge(`Not compliant on ${who(off)}`, 'red');
    }
    if (unread.length) {
      return badge(`Could not be read on ${who(unread)}`, 'grey');
    }
    if (total === 1) {
      return badge('Compliant', 'green');
    }
    return badge(total === 2 ? `Compliant on both ${many}` : `Compliant on all ${total} ${many}`, 'green');
  }

  const isDcGpo = ({ gpo }, kind) => gpo === DC_GPO || (!gpo && kind === 'dc');

  function buttons(setting, kind) {
    const openGpo = R.qa('data-dcs-gpo', 'policy', isDcGpo(setting, kind) ? 'Open GPO' : 'Open Group Policy');
    return `
      <div class="dw-bar">
        ${R.qa('data-dcs-recheck', 'refresh', 'Re-check')}
        ${R.has('gpo.view') ? openGpo : ''}
        ${R.qa('data-dcs-copy', 'copy', 'Copy path')}
      </div>`;
  }

  // the network for DCs, their own client for the rest
  function readFrom({ readFrom: source, kinds }, kind, isShort) {
    const network = isShort ? source.split(':')[0] : source;
    if (!applies({ kinds }, 'dc') || kind === 'server' || kind === 'pc') {
      return `The ${R.app()} client`;
    }
    if (kind === 'dc' || kinds.length === 1) {
      return network;
    }
    return isShort ? `${network} and the client` : `${network} on domain controllers, and the ${R.app()} client on servers and PCs`;
  }

  // --- the fix ---
  function gpoWords({ gpo }, kind) {
    const members = 'GPO linked to the servers’ and PCs’ OUs';
    const byKind = { dc: DC_GPO, all: `${DC_GPO} for the DCs, and a ${members}` };
    return gpo || byKind[kind] || `A ${members}`;
  }

  function fix(setting, kind) {
    const rows = [
      ['GPO', esc(gpoWords(setting, kind))],
      ['Path', esc(setting.path)],
      ['Policy setting', esc(setting.policy)],
      ['Value', `<b>${esc(setting.setTo)}</b>`],
    ].map(([label, value]) => `
      <div>
        <span class="l">${label}</span>
        <span class="v">${value}</span>
      </div>`);
    return section('Recommended action', `
      <div class="dcs-fix">${rows.join('')}</div>
      <p class="dw-how">Computers apply the change at their next Group Policy refresh (within 5 minutes on DCs, 90 minutes on others), or run gpupdate /force on each one. Then select Re-check.</p>`);
  }

  dcSettings.panel = (setting, settings, kind) => {
    if (shownKey !== setting.key) {
      shownKey = setting.key;
      search = '';
    }

    const { good, off, total } = resultOf(setting, kind);
    const kindNames = setting.kinds.map((one) => R.upperFirst(KIND_WORDS[one][1]));
    const kinds = kindNames.length === 3 ? 'Every computer' : kindNames.join(' and ');
    return `
      ${R.head('shield', setting.name, `${kinds} · Severity: ${setting.severity}`)}
      <div class="dw-status">${topBadge(setting, kind)}</div>
      ${buttons(setting, kind)}
      ${R.strip([
        ['Current', esc(current(setting, kind) || '-')],
        ['Recommended', esc(setting.recommended)],
        ['Compliant on', total ? `${good.length} of ${total}` : '-'],
        ['Read from', esc(readFrom(setting, kind, true))],
      ])}
      ${section(`On each ${KIND_WORDS[kind][0]} <small>${total}</small>`, `
        ${total > 6 ? searchBar(kind) : ''}
        <div data-dcs-rows>${computerTable(setting, settings, kind)}</div>
        <p class="dw-src">Read from: ${esc(readFrom(setting, kind, false))}</p>`)}
      ${section('Description', `<p class="dw-how">${esc(setting.about)}</p>`)}
      ${off.length ? fix(setting, kind) : ''}`;
  };

  // --- its buttons ---
  // servers and PCs can't be asked, they send theirs
  function checkAgain(setting, settings, kind, readAgain) {
    const { off, unread } = resultOf(setting, kind);
    const computers = computersOf(settings, kind);
    const dcs = computers.filter((computer) => computer.kind === 'dc' && setting.values[computer.name]).map(({ name }) => name);
    const wrong = dcs.filter((name) => off.includes(name) || unread.includes(name));
    if (dcs.length) {
      readAgain(wrong.length ? wrong : dcs);
    }
    if (computers.some((computer) => computer.kind !== 'dc')) {
      R.toast('Servers and PCs send their settings through the client.', 'With their inventory: once a day, and after a job runs on them.');
    }
  }

  dcSettings.click = ({ target }, setting, settings, readAgain, kind) => {
    if (target.closest('[data-dcs-recheck]')) {
      checkAgain(setting, settings, kind, readAgain);
    } else if (target.closest('[data-dcs-gpo]')) {
      if (isDcGpo(setting, kind)) {
        R.openGpo(DC_GPO_ID);
      } else {
        location.hash = '#gpo';
      }
    } else if (target.closest('[data-dcs-copy]')) {
      R.copyText(`${setting.path} › ${setting.policy}: ${setting.setTo}`, 'the policy path and setting');
    }
  };

  dcSettings.input = ({ target }, setting, settings, kind) => {
    if (target.id === 'dcs-find') {
      search = target.value;
    } else if (target.id === 'dcs-group') {
      isGrouped = target.checked;
    } else {
      return;
    }
    $('dw-body').querySelector('[data-dcs-rows]').innerHTML = computerTable(setting, settings, kind);
  };
})();
