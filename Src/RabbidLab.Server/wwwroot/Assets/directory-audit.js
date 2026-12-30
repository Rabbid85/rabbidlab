// AD audit: one row per attribute that changed, grouped by the operation it was part of
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, badge, listed, muted, toMs } = R;
  const { directory } = R;
  const { lists, KIND_PAGES, CHANGE_WORDS, kindWord, whereOf } = directory;
  const { DAY, picture, column, monoColumn } = R.directoryParts;

  const TONES = { made: 'green', changed: 'grey', moved: 'grey', deleted: 'red', restored: 'amber' };
  const EVENTS = {
    5136: 'A directory service object was modified.',
    5137: 'A directory service object was created.',
    5138: 'A directory service object was undeleted.',
    5139: 'A directory service object was moved.',
    5141: 'A directory service object was deleted.',
  };
  const KEEP_CHOICES = [[30, '30 days'], [90, '90 days'], [365, '1 year']];
  const EASE_IN_MS = 2400;

  const UNKNOWN = muted('Unknown');
  const NOT_RECORDED = 'Not recorded';
  const NOT_READ = 'Not read';

  const changeBadge = (what) => badge(CHANGE_WORDS[what], TONES[what]);
  const canOpen = (change) => change.kind in KIND_PAGES && change.what !== 'deleted';
  const keepWords = (days) => KEEP_CHOICES.find(([choice]) => choice === days)?.[1] || `${days} days`;
  const oldText = (change) => change.old?.join('; ') ?? NOT_RECORDED;
  const newText = (change) => change.new?.join('; ') ?? NOT_READ;

  // --- one operation: a single request to AD, and every attribute it changed ---
  function groupByOperation(changes) {
    return Map.groupBy(changes, (change) => change.op);
  }

  let grouped = { list: null, operations: null };

  function operationOf(change) {
    if (grouped.list !== lists.audit) {
      grouped = { list: lists.audit, operations: groupByOperation(lists.audit || []) };
    }
    return grouped.operations.get(change.op) || [change];
  }

  // deleting something changes attributes too, what counts is that it's gone
  function mainChange(changes) {
    const order = ['made', 'deleted', 'restored', 'moved'];
    return order.find((what) => changes.some((change) => change.what === what)) || 'changed';
  }

  function firstOf(values) {
    return values.length > 1 ? `${values[0]} and ${values.length - 1} more` : values[0];
  }

  // Priya Nair modified 4 attributes on Greg Sutton, with who and what marked as names
  function sentenceParts(changes) {
    const [first] = changes;
    const who = { name: R.personName(first.by) || 'Unknown user', isUnknown: !first.by };
    const target = { name: first.name };
    const kind = first.kind === 'ou' ? 'OU' : first.kind;
    const only = changes.length === 1 ? first : null;

    const what = mainChange(changes);
    if (what === 'moved') {
      const isRename = changes.find((change) => change.what === 'moved').label === 'Name';
      return [who, isRename ? ' renamed ' : ' moved ', target];
    }
    if (what !== 'changed') {
      return [who, ` ${CHANGE_WORDS[what].toLowerCase()} ${kind} `, target];
    }

    if (only?.label === 'Member added' && only.new?.length) {
      return [who, ` added ${firstOf(only.new)} to `, target];
    }
    if (only?.label === 'Member removed' && only.old?.length) {
      return [who, ` removed ${firstOf(only.old)} from `, target];
    }
    return [who, ` modified ${only ? only.label : `${changes.length} attributes`} on `, target];
  }

  const sentence = (changes) => sentenceParts(changes).map((part) => part.name ?? part).join('');

  function sentenceHtml(changes) {
    return sentenceParts(changes).map((part) => {
      if (typeof part === 'string') {
        return esc(part);
      }
      return `<b${part.isUnknown ? ' class="dir-op-nobody"' : ''}>${esc(part.name)}</b>`;
    }).join('');
  }

  // null: nobody recorded or read it. an empty list: it had no value
  function valuesCell(values, missing) {
    if (!values) {
      return muted(missing);
    }
    return values.length ? R.ell(values.join('; ')) : muted('-');
  }

  // why there's no event, and what nobody knows because of it
  function whyNoEvent(change) {
    const unknown = [
      change.old ? '' : 'the old value',
      change.by ? '' : 'who made it',
    ].filter(Boolean);
    const unknownWords = unknown.length ? `, so ${unknown.join(' and ')} ${unknown.length > 1 ? 'are' : 'is'} not known` : '';
    const where = change.dc
      ? `${change.dc} did not record this change in its Security log`
      : 'No Security log recorded this change';
    return `${where}${unknownWords}.${change.new ? ' The new value was read from Active Directory.' : ''}`;
  }

  // --- rows that arrive while the page is open ease in once ---
  const arrived = new Map(); // change id to when it came in
  let knownIds = null;

  function noteArrivals(changes) {
    const ids = new Set(changes.map((change) => change.id));
    if (knownIds) {
      for (const id of ids.difference(knownIds)) {
        arrived.set(id, Date.now());
      }
    }
    knownIds = ids;
    for (const [id, time] of arrived) {
      if (Date.now() - time > EASE_IN_MS) {
        arrived.delete(id);
      }
    }
  }

  const ageOf = (change) => Date.now() - (arrived.get(change.id) ?? 0);
  const isNew = (change) => ageOf(change) < EASE_IN_MS;

  // a redraw half way through carries on, it doesn't start over
  function carryOnEasing(rows) {
    for (const row of $('dir-table').querySelectorAll('.tr.dir-audit-in[data-i]')) {
      row.style.setProperty('animation-delay', `-${ageOf(rows[Number(row.dataset.i)])}ms`);
    }
  }

  // --- the list ---
  async function load(isFresh) {
    const answer = await R.get(`/api/ad/audit${isFresh ? '?again=true' : ''}`);
    directory.more.audit = answer.more;
    const { rows, dcs, keep, windows, account } = answer;
    rows.info = { dcs, keep, windows, account };
    noteArrivals(rows);
    return rows;
  }

  const wasLast = (time) => (change) => Date.now() - new Date(change.at) < time;
  const isWhat = (what) => (change) => change.what === what;
  const isKind = (kind) => (change) => change.kind === kind;

  const views = [
    ['When', [
      { key: 'all', label: 'All changes' },
      { key: 'week', label: 'Last 7 days', where: wasLast(7 * DAY) },
      { key: 'day', label: 'Last 24 hours', where: wasLast(DAY) },
    ]],
    ['Change', [
      { key: 'made', label: 'Created', where: isWhat('made') },
      { key: 'changed', label: 'Modified', where: isWhat('changed') },
      { key: 'moved', label: 'Moved or renamed', quiet: true, where: isWhat('moved') },
      { key: 'deleted', label: 'Deleted', tone: 'red', where: isWhat('deleted') },
      { key: 'restored', label: 'Restored', quiet: true, where: isWhat('restored') },
    ]],
    ['Type', [
      { key: 'users', label: 'Users', where: isKind('user') },
      { key: 'groups', label: 'Groups', where: isKind('group') },
      { key: 'computers', label: 'Computers', where: isKind('computer') },
      { key: 'ous', label: 'OUs', quiet: true, where: isKind('ou') },
    ]],
    ['Recorded', [
      { key: 'unrecorded', label: 'Not in a Security log', tone: 'amber', quiet: true, where: (change) => !change.event },
    ]],
  ];

  const csv = [
    ['When', (change) => change.at],
    ['Modified by', (change) => R.personName(change.by)],
    ['Account', (change) => change.account],
    ['Object', (change) => change.name],
    ['Type', (change) => change.kind],
    ['Location', (change) => change.where],
    ['Change', (change) => change.what],
    ['Attribute', (change) => change.label],
    ['LDAP name', (change) => change.attribute],
    ['Old value', oldText],
    ['New value', newText],
    ['Originating DC', (change) => change.dc],
    ['Event ID', (change) => change.event],
    ['Operation', (change) => change.op],
    ['Distinguished name', (change) => change.dn],
  ];

  function operationHead(changes) {
    const { by } = changes[0];
    const face = by ? picture('user', by, 'small') : `<span class="pic small">${svg('server')}</span>`;
    return `${face}<span class="ell dir-op-say">${sentenceHtml(changes)}</span>`;
  }

  function operationSide(changes) {
    const { at, dc } = changes[0];
    return `
      <span class="dir-op-side"><span>${esc(R.dayAndTime(at))}</span>${dc ? `<span class="dir-op-dc">${esc(dc)}</span>` : ''}</span>`;
  }

  const cols = [
    column('when', 'When', 112, (change) => toMs(change.at), { on: true, cell: (change) => esc(R.dayAndTime(change.at)) }),
    column('by', 'Modified by', 104, (change) => R.personName(change.by), {
      on: true,
      filter: true,
      cell: (change) => (change.by ? R.ell(R.personName(change.by)) : UNKNOWN),
    }),
    column('name', 'Object', 132, (change) => change.name, {
      fixed: true,
      filter: true,
      cell: (change) => R.pictureCell(picture(change.kind, change.name), change.name),
    }),
    column('label', 'Attribute', 104, (change) => change.label, { on: true, filter: true }),
    column('old', 'Old value', 104, oldText, {
      on: true,
      nofilter: true,
      cell: (change) => `<span class="dir-old">${valuesCell(change.old, NOT_RECORDED)}</span>`,
      text: oldText,
    }),
    column('new', 'New value', 104, newText, {
      on: true,
      nofilter: true,
      cell: (change) => valuesCell(change.new, NOT_READ),
      text: newText,
    }),
    column('dc', 'Originating DC', 112, (change) => change.dc || '', { on: true, filter: true }),
    column('what', 'Change', 110, (change) => change.what, { cell: (change) => changeBadge(change.what) }),
    column('kind', 'Type', 100, (change) => change.kind, { cell: (change) => esc(kindWord(change.kind)) }),
    column('where', 'Location', 180, whereOf),
    column('account', 'Account', 170, (change) => change.account || ''),
    monoColumn('attribute', 'LDAP name', 170, (change) => change.attribute),
    column('event', 'Event ID', 100, (change) => change.event || 0, {
      cell: (change) => (change.event ? String(change.event) : muted('None')),
      text: (change) => change.event || '',
    }),
    column('op', 'Operation', 280, (change) => toMs(change.at), {
      nofilter: true,
      nosort: true,
      cell: (change) => R.ell(sentence(operationOf(change))),
      text: (change) => sentence(operationOf(change)),
      group: {
        key: (change) => change.op,
        rank: (change) => -toMs(change.at),
        head: operationHead,
        side: operationSide,
        cls: (changes) => `dir-op${changes.some(isNew) ? ' dir-audit-in' : ''}`,
      },
    }),
    monoColumn('dn', 'Distinguished name', 320, (change) => change.dn),
  ];

  // --- the line over the list: whose logs are read, and what's missing ---
  function keepBox(keep) {
    if (!R.has('ad.connect')) {
      return '';
    }
    return `
      <label class="dir-keep">
        <span>Keep changes for</span>
        <select data-banner="keep" aria-label="Keep changes for">${R.options(KEEP_CHOICES, keep)}</select>
      </label>`;
  }

  function bannerWords({ dcs = [], windows, account }) {
    const inState = (...states) => dcs.filter((dc) => states.includes(dc.state)).map((dc) => dc.name);
    const silent = inState('silent', 'denied');
    const reading = inState('recording');
    const down = inState('unreachable', 'error');
    const logs = (names) => `Security ${names.length === 1 ? 'log' : 'logs'} of ${listed(names)}`;
    const newOnly = 'changes show the new value read from Active Directory, without Modified by or the old value.';

    if (!windows) {
      return { icon: 'alert', title: `Security logs are read only when ${R.app()} runs on Windows.`, text: R.upperFirst(newOnly) };
    }
    if (!account) {
      return { icon: 'alert', title: 'Security logs are read as the service account.', text: `Until it is set up, ${newOnly}` };
    }
    if (silent.length) {
      const isOne = silent.length === 1;
      return {
        icon: 'alert',
        title: `${listed(silent)} ${isOne ? 'does' : 'do'} not record directory changes in ${isOne ? 'its' : 'their'} Security log.`,
        text: 'To fix this, turn on Audit Directory Service Changes (Success) in the Default Domain Controllers Policy '
          + `and add ${directory.info.state.account} to the Event Log Readers group.`,
        isFix: true,
      };
    }
    if (reading.length) {
      return { icon: 'check', title: `Changes are read from the ${logs(reading)}.` };
    }
    if (down.length) {
      return { icon: 'alert', title: `The ${logs(down)} could not be read.` };
    }
    return {
      icon: 'history',
      title: 'Reading the domain controllers\' Security logs.',
      text: 'Changes with their old values appear here within a few minutes.',
    };
  }

  function banner() {
    const info = lists.audit?.info;
    if (!info) {
      return '';
    }

    const { icon, title, text, isFix } = bannerWords(info);
    // whoever can change it has the box for it
    const kept = R.has('ad.connect') || isFix ? '' : `Changes are kept for ${keepWords(info.keep)}.`;
    const problems = (info.dcs || [])
      .filter((dc) => dc.state === 'unreachable' || dc.state === 'error')
      .map((dc) => `<span class="warn">${esc(dc.problem || `The Security log of ${dc.name} could not be read.`)}</span>`);

    return `
      ${svg(icon)}<span><b>${esc(title)}</b> ${esc([text, kept].filter(Boolean).join(' '))}</span>
      ${keepBox(info.keep)}
      ${problems.join('')}`;
  }

  async function saveKeep(days) {
    const before = lists.audit?.info?.keep || 90;
    try {
      const { keep } = await R.send('/api/ad/audit/keep', { days });
      lists.audit = await load();
      const removed = keep < before ? `Changes older than ${keepWords(keep)} were removed.` : '';
      R.toast(`Changes are now kept for ${keepWords(keep)}.`, removed);
    } catch (error) {
      R.toast('Could not change how long changes are kept.', error.message, { tone: 'warn' });
    }
    if (directory.open.page === 'audit') {
      directory.draw();
    }
  }

  $('dir-banner').addEventListener('change', (event) => {
    const box = event.target.closest('[data-banner="keep"]');
    if (!box) {
      return;
    }

    const days = Number(box.value);
    if (days >= (lists.audit?.info?.keep || 90)) {
      saveKeep(days);
      return;
    }

    const words = keepWords(days);
    R.sure(
      `Keep changes for ${words}?`,
      `Changes older than ${words} are removed from the AD audit. This cannot be undone.`,
      `Keep for ${words}`,
      () => saveKeep(days),
    );
    // cancelled, so the box goes back
    $('sure-dialog').addEventListener('close', () => {
      if (directory.open.page === 'audit') {
        directory.drawBanner();
      }
    }, { once: true });
  });

  // --- the side panel of one change ---
  function valueBox(label, values, missing, look) {
    let shown = muted(missing);
    if (values) {
      shown = values.map((value) => `<span>${esc(value)}</span>`).join('') || muted('Not set');
    }
    return `
      <div class="dir-ba ${look}">
        <span class="l">${label}</span>
        <div class="v">${shown}</div>
      </div>`;
  }

  function sameOperation(change, changes) {
    if (changes.length === 1) {
      return '';
    }
    const rows = changes.map((other) => `
      <div class="dir-mini-r${other.id === change.id ? ' on' : ''}" data-dwa-row="${esc(other.id)}">
        <span class="ell">${esc(other.label)}</span>
        <span class="dir-old">${valuesCell(other.old, NOT_RECORDED)}</span>
        <span>${valuesCell(other.new, NOT_READ)}</span>
      </div>`);
    return R.section(`Same operation <small>${changes.length}</small>`, `
      <p class="dw-how">${sentenceHtml(changes)}.</p>
      <div class="dir-mini">
        <div class="dir-mini-h"><span>Attribute</span><span>Old value</span><span>New value</span></div>
        ${rows.join('')}
      </div>`);
  }

  function eventFacts(change) {
    const { fact } = R;
    return `
      <div class="dw-facts">
        ${fact('Event', esc(`${change.event}: ${EVENTS[change.event] || ''}`), true)}
        ${fact('Log', esc(`Security on ${change.dc}`))}
        ${fact('Account', esc(change.account || ''))}
        ${change.app ? fact('Made in', esc(`${R.app()}, by ${R.personName(change.by)}`), true) : ''}
        ${fact('Correlation ID', `<span class="mono">${esc(change.op)}</span>`, true)}
      </div>`;
  }

  function drawPanel(change) {
    const { name, label, by, dc, event } = change;
    const byWords = by ? ` by ${R.personName(by)}` : '';
    const openButton = `<div class="dw-bar">${R.qa('data-dwa-open', 'right', `Open ${name}`)}</div>`;
    return `
      ${R.pictureHead(picture(change.kind, name, 'dw-pic'), name, `${label}: ${CHANGE_WORDS[change.what].toLowerCase()}${byWords}`)}
      ${R.directoryPanel.path(change)}
      ${R.strip([
        ['When', esc(R.dayAndTime(change.at))],
        ['Modified by', by ? esc(by) : UNKNOWN],
        ['Originating DC', dc ? esc(dc) : UNKNOWN],
        ['Event ID', event ? String(event) : muted('None')],
      ])}
      ${canOpen(change) ? openButton : ''}
      ${R.section(esc(label), `
        <div class="dir-bas">
          ${valueBox('Old value', change.old, NOT_RECORDED, 'old')}
          ${valueBox('New value', change.new, 'Not read. Open the object to see its value now.', 'new')}
        </div>`)}
      ${sameOperation(change, operationOf(change))}
      ${R.section('Security event', event ? eventFacts(change) : `<p class="dw-how">${esc(whyNoEvent(change))}</p>`)}
      <p class="dw-src">${esc(change.dn)}</p>`;
  }

  function clickPanel(event, change) {
    if (event.target.closest('[data-dwa-open]')) {
      directory.openChanged(change);
      return;
    }

    const id = event.target.closest('[data-dwa-row]')?.dataset.dwaRow;
    const other = id && id !== change.id && directory.find('audit', id);
    if (other) {
      R.directoryPanel.open('audit', other);
    }
  }

  directory.pages.audit = {
    title: 'AD audit',
    icon: 'history',
    nouns: ['change', 'changes'],
    every: 60000,
    hasTicks: true,
    stats: ['all', 'week', 'day', 'deleted'],
    refreshing: 'Reading Security logs…',
    cutShort: 'Only the newest 2,000 changes are shown.',
    key: (change) => change.id,
    load,
    find: (change) => [
      change.name, change.where, change.label, change.attribute, R.personName(change.by), change.account, change.dc,
      ...(change.old || []),
      ...(change.new || []),
    ],
    sort: { key: 'when', dir: -1 },
    group: { on: true, keys: ['op'] },
    views,
    csv,
    cols,
    rowClass: (change) => (isNew(change) ? 'dir-audit-in' : ''),
    banner,
    drawn: carryOnEasing,
    drawPanel,
    clickPanel,
  };

  R.directoryAudit = { changeBadge, groupByOperation, mainChange, valuesCell, whyNoEvent, keepWords, canOpen, NOT_RECORDED, NOT_READ };
})();
