// what the activity summary, the printed report and Settings, Reports all draw the same way
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;

  const KINDS = R.activityKinds;
  const RESULTS = {
    ok: ['Completed', 'green'],
    warning: ['Warning', 'amber'],
    failed: ['Failed', 'red'],
  };

  const number = (value) => Number(value || 0).toLocaleString();
  const numberCell = (value) => R.ell(number(value));
  const resultWord = (result) => (RESULTS[result] || RESULTS.failed)[0];
  const kindName = (kind) => KINDS[kind][0];

  function selectedWords(selected, shown) {
    return selected ? `${number(selected)} of ${R.count(shown, 'item')} selected` : R.count(shown, 'item');
  }

  function resultBadge(result) {
    return R.badge(...(RESULTS[result] || RESULTS.failed));
  }

  function kindPicture(kind, look = 'al-ic') {
    const [, icon, colour] = KINDS[kind];
    return `<span class="${look}" data-color="${colour}">${svg(icon)}</span>`;
  }

  // the app itself, a client or somebody not signed in has no initials
  function personPicture(name, look = '') {
    if (name.startsWith('The client on ')) {
      return `<span class="pic ${look}">${svg('laptop')}</span>`;
    }
    if (name.startsWith(R.app()) || name.startsWith('Unknown user from ')) {
      return `<span class="pic ${look}">${svg('server')}</span>`;
    }
    return `<span class="pic user ${look}">${esc(R.initials(name))}</span>`;
  }

  R.activity = {
    KINDS,
    number,
    numberCell,
    selectedWords,
    resultWord,
    resultBadge,
    kindName,
    kindPicture,
    personPicture,
  };
})();
