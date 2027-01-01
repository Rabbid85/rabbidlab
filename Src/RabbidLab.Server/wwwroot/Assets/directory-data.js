// what the Active Directory scripts share: the domain, the lists read so far, and words for what's in it
(() => {
  const R = window.RabbidLab;
  const { $, esc, say, sameText } = R;

  const NINETY_DAYS = 90 * 86400000;
  const KIND_ICONS = { user: 'user', group: 'users', computer: 'laptop', ou: 'folder', container: 'folder', other: 'folder' };
  const KIND_PAGES = { user: 'users', group: 'groups', computer: 'computers' };
  const CHANGE_WORDS = { made: 'Created', changed: 'Modified', moved: 'Moved', deleted: 'Deleted', restored: 'Restored' };

  const pages = {}; // what each list is made of. directory-users.js, directory-groups.js and the others fill it
  const lists = {}; // what was read last, by page
  const more = {}; // by page, true when AD had more than it sent
  const totals = {}; // by page, how many it had when it was last read
  const ticked = { users: new Set(), groups: new Set(), computers: new Set(), audit: new Set() }; // by page, the keys
  const open = { page: 'users', view: 'all', tab: '', problem: '' }; // problem is why it couldn't be read
  let places = null;
  let infoAsked = null;

  async function askInfo() {
    const info = await R.get('/api/ad');
    if (!info.state && info.reading) {
      return { ...info, state: info.reading };
    }
    return info;
  }

  // a few pages ask at the same moment, they get one answer
  function readInfo() {
    infoAsked ||= askInfo().finally(() => {
      infoAsked = null;
    });
    return infoAsked;
  }

  // null in read-only mode too, but not while its sign-in fails
  function account() {
    const state = directory.info?.state;
    if (!state || (state.readOnly && !state.problem)) {
      return null;
    }
    return state;
  }

  function forgetLists() {
    for (const page of Object.keys(lists)) {
      delete lists[page];
    }
  }

  // set up, switched, disconnected or read-only: everything read with the old account is stale
  async function accountChanged() {
    places = null;
    infoAsked = null;
    forgetLists();
    R.forget();

    try {
      directory.info = await readInfo();
    } catch {
      // the open page asks again and says why
      directory.info = null;
    }
    document.dispatchEvent(new CustomEvent('rabbidlab:ad'));
  }

  async function readPlaces() {
    places ??= await R.get('/api/ad/places');
    return places;
  }

  // one that was just made
  function addPlace(place) {
    places?.push(place);
    places?.sort((a, b) => a.path.localeCompare(b.path));
  }

  const contentsOf = (dn) => R.get(`/api/ad/browse?dn=${encodeURIComponent(dn)}`);

  function placeOption(place, selected) {
    const isSelected = place.dn === selected ? ' selected' : '';
    // Builtin and the like are listed as in ADUC, but nothing goes in them
    const fixed = place.fixed ? ` disabled data-fixed="${esc(place.fixed)}"` : '';
    return `<option value="${esc(place.dn)}"${isSelected}${fixed}>${esc(place.path || place.name)}</option>`;
  }

  async function fillPlaces(select, selected, problemId) {
    try {
      await readPlaces();
    } catch (error) {
      places = [];
      say(problemId, error.message);
    }
    select.innerHTML = places.map((place) => placeOption(place, selected)).join('');
  }

  function placePath(dn) {
    const place = (places || []).find((one) => sameText(one.dn, dn));
    return place?.path || directory.info.state.domain;
  }

  // right under the domain, AD gives no folder
  const whereOf = (row) => row.where || directory.info.state.domain;

  const keyOf = (page, row) => String(pages[page].key(row));

  function find(page, key) {
    return (lists[page] || []).find((row) => sameText(keyOf(page, row), key));
  }

  // names in a DN can hold a comma, written as \,
  function parentOf(dn) {
    return String(dn).match(/^(?:[^,\\]|\\.)*,(.*)$/)?.[1] || '';
  }

  function nameOf(dn) {
    const first = String(dn).match(/^(?:[^,\\]|\\.)*/)[0];
    return first.slice(first.indexOf('=') + 1).replace(/\\(.)/g, '$1');
  }

  const isDomain = (dn) => /^DC=/i.test(dn);

  function kindWord(kind) {
    if (kind === 'ou') {
      return 'OU';
    }
    return kind ? R.upperFirst(kind) : '';
  }

  function isInactive(lastSignIn) {
    return !lastSignIn || Date.now() - new Date(lastSignIn) > NINETY_DAYS;
  }

  // the domain admin boxes start with your own name when you signed in with an AD account
  function myName() {
    const me = R.me();
    return me?.source === 'ad' ? me.username : '';
  }

  const directory = {
    info: null, // the answer of /api/ad, state is the account
    pages,
    lists,
    more,
    totals,
    ticked,
    open,
    KIND_ICONS,
    KIND_PAGES,
    CHANGE_WORDS,
    readInfo,
    account,
    forgetLists,
    accountChanged,
    readPlaces,
    addPlace,
    contentsOf,
    fillPlaces,
    placePath,
    whereOf,
    keyOf,
    find,
    parentOf,
    nameOf,
    isDomain,
    kindWord,
    isInactive,
    myName,
  };
  R.directory = directory;

  $('dir-settings').addEventListener('click', () => {
    location.hash = '#settings/ad';
  });
})();
