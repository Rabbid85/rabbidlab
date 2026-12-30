// what the printed report and Settings, Reports both show of the activity log
(() => {
  const R = window.RabbidLab;

  // an icon for Overview, and which areas of the log count as it
  const KINDS = {
    signins: { name: 'Sign-ins', icon: 'user', areas: ['sign-in'] },
    accounts: { name: 'People and accounts', icon: 'users', areas: ['access', 'users'] },
    lab: { name: 'Links and sensors', icon: 'link', areas: ['links', 'sensors'] },
    seats: { name: 'Devices', icon: 'monitor', areas: ['clients'] },
    admin: { name: 'Updates and settings', icon: 'updates', areas: ['admin'] },
  };

  const RESULTS = {
    ok: ['Completed', 'green'],
    warning: ['Warning', 'amber'],
    failed: ['Failed', 'red'],
  };

  function kindOf(area) {
    return Object.keys(KINDS).find((kind) => KINDS[kind].areas.includes(area)) || 'admin';
  }

  const number = (value) => Number(value || 0).toLocaleString();
  const numberCell = (value) => R.ell(number(value));
  const resultWord = (result) => (RESULTS[result] || RESULTS.failed)[0];

  function selectedWords(selected, shown) {
    return selected ? `${number(selected)} of ${R.count(shown, 'item')} selected` : R.count(shown, 'item');
  }

  R.activity = {
    KINDS,
    kindOf,
    number,
    numberCell,
    selectedWords,
    resultWord,
  };
})();
