// Domain health, On each computer: the settings read from every DC, server and PC, how many are compliant, and the list's cells
(() => {
  const R = window.RabbidLab;
  const { esc, muted, count } = R;

  // [one, many]
  const KIND_WORDS = {
    all: ['computer', 'computers'],
    dc: ['domain controller', 'domain controllers'],
    server: ['server', 'servers'],
    pc: ['PC', 'PCs'],
  };
  const SEVERITIES = ['High', 'Medium', 'Low'];

  const isRead = (value) => (value.ok ?? null) !== null;
  const computerCount = (number, kind) => count(number, ...KIND_WORDS[kind]);

  // --- reading them ---
  // the names of the compliant, not compliant and unread ones of a kind
  function resultsFor(values, kind, kindOf) {
    const mine = Object.entries(values).filter(([name]) => kind === 'all' || kindOf[name] === kind);
    const namesWhere = (test) => mine
      .filter(([, value]) => test(value))
      .map(([name]) => name)
      .sort((a, b) => a.localeCompare(b));
    return {
      good: namesWhere((value) => value.ok === true),
      off: namesWhere((value) => value.ok === false),
      unread: namesWhere((value) => !isRead(value)),
      total: mine.length,
    };
  }

  async function load(isAgain = false, names = []) {
    const only = names.length ? `&dc=${encodeURIComponent(names.join(','))}` : '';
    const answer = await R.get(`/api/ad/dcs${isAgain ? `?again=true${only}` : ''}`);
    const kindOf = Object.fromEntries(answer.computers.map(({ name, kind }) => [name, kind]));
    const settings = answer.settings.map((setting) => ({
      ...setting,
      kindOf,
      results: Object.fromEntries(Object.keys(KIND_WORDS).map((kind) => [kind, resultsFor(setting.values, kind, kindOf)])),
    }));
    // a list like the other pages have, with the rest of the answer on it
    settings.info = answer;
    return settings;
  }

  const resultOf = (setting, kind) => setting.results[kind];
  const applies = (setting, kind) => kind === 'all' || setting.kinds.includes(kind);
  const settingsFor = (settings, kind) => settings.filter((setting) => applies(setting, kind));
  const computersOf = (settings, kind) => (settings?.info.computers || []).filter((computer) => kind === 'all' || computer.kind === kind);
  const offCount = (settings, kind) => settingsFor(settings, kind).filter((setting) => resultOf(setting, kind).off.length).length;

  // the numbers at the top, null until they're read
  function stats(settings, kind) {
    const labels = ['Settings', 'Not compliant', R.upperFirst(KIND_WORDS[kind][1]), 'Could not be read'];
    if (!settings) {
      return labels.map((label) => [null, label]);
    }

    const computers = computersOf(settings, kind);
    const hasUnread = ({ name }) => settings.some(({ values }) => values[name] && !isRead(values[name]));
    const numbers = [
      settingsFor(settings, kind).length,
      offCount(settings, kind),
      computers.length,
      computers.filter(hasUnread).length,
    ];
    return labels.map((label, index) => [numbers[index], label]);
  }

  // one value when they all agree, else each with how many have it, the wrong ones first
  function current(setting, kind) {
    const found = new Map();
    for (const [name, value] of Object.entries(setting.values)) {
      if (isRead(value) && (kind === 'all' || setting.kindOf[name] === kind)) {
        const same = found.get(value.value) || { text: value.value, ok: value.ok, number: 0 };
        same.number += 1;
        found.set(value.value, same);
      }
    }
    if (!found.size) {
      return resultOf(setting, kind).total ? 'Could not be read' : '';
    }

    const values = [...found.values()].sort((a, b) => Number(a.ok) - Number(b.ok) || b.number - a.number);
    return values.length === 1 ? values[0].text : values.map(({ text, number }) => `${text} on ${number}`).join(', ');
  }

  // --- cells ---
  const mark = (tone, text) => `
    <span class="dcs-v"><span class="ubadge ${tone}"><span class="dcs-t">${esc(text)}</span></span></span>`;

  function countCell(setting, kind) {
    const { good, off, total } = resultOf(setting, kind);
    if (!total) {
      return muted('Not read yet');
    }
    const tone = good.length ? 'green' : 'grey';
    return mark(off.length ? 'red' : tone, `${good.length} of ${total}`);
  }

  // DC01, DC02 +5 more
  function namesCell(names) {
    if (!names.length) {
      return muted('None');
    }
    const shown = names.length > 3 ? names.slice(0, 2) : names;
    const rest = names.length - shown.length;
    return `<span class="ell">${esc(shown.join(', '))}${rest ? ` ${muted(`+${rest} more`)}` : ''}</span>`;
  }

  function currentCell(setting, kind) {
    const text = current(setting, kind);
    return text ? `<span class="ell" data-tip="${esc(text)}">${esc(text)}</span>` : muted('Not read yet');
  }

  const severityCell = ({ severity }) => `<span class="dcs-sev ${esc(severity.toLowerCase())}">${esc(severity)}</span>`;
  const severityOrder = ({ severity }) => SEVERITIES.indexOf(severity);

  function readAt(iso) {
    if (!iso) {
      return 'Never';
    }
    return R.daysFromToday(iso) === 0 ? R.clock(iso) : R.when(iso);
  }

  R.dcSettings = {
    KIND_WORDS,
    isRead,
    computerCount,
    load,
    resultOf,
    applies,
    settingsFor,
    computersOf,
    offCount,
    stats,
    current,
    mark,
    countCell,
    namesCell,
    currentCell,
    severityCell,
    severityOrder,
    readAt,
  };
})();
