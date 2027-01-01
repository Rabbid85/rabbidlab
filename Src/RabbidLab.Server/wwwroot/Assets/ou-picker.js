// Browse, next to a list of OUs: the list's own options are what you pick from
(() => {
  const R = window.RabbidLab;
  const { $, sameText } = R;

  const LEADS = {
    'dset-scope': 'The service account gets Full Control over users, groups and computers in this OU.',
    'new-ou': 'Select the OU for the new user.',
    'grp-ou': 'Select the OU for the new group.',
    'pcnew-ou': 'Select the OU for the new computer account.',
    'adset-ou': 'Default OU for new users.',
    'adset-gou': 'Default OU for new groups.',
    'adset-cou': 'Default OU for new computers.',
    'adset-lou': 'OU for offboarded users.',
    'gpo-f-ou': 'Select the domain or the OU to link the GPO to.',
    'gv-ou': 'The role works in this OU and its child OUs.',
  };

  function use(list, { dn, path }) {
    if (sameText(list.value, dn)) {
      return;
    }

    let option = [...list.options].find(({ value }) => sameText(value, dn));
    if (!option) {
      // one that was just made in the window
      option = new Option(path, dn);
      list.add(option);
    }
    list.value = option.value;
    list.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // an OU that was just made for another list isn't in this one's options yet
  async function placesFor(list, canMake) {
    if (canMake) {
      return R.directory.readPlaces();
    }
    // "Not set" and the like have no dn
    return [...list.options]
      .filter(({ value }) => value.includes('='))
      .map(({ value, dataset }) => ({ dn: value, fixed: dataset.fixed || '' }));
  }

  async function open(list) {
    const canMake = list.dataset.canMake !== undefined && R.has('ad.create');
    let places = [];
    try {
      places = await placesFor(list, canMake);
    } catch (error) {
      R.oops(error);
      return;
    }

    // no account to read with during its own setup, so the sign-in typed there is used
    const isSetup = list.id.startsWith('dset-');

    R.placePicker.openOne({
      title: 'Select an OU',
      lead: LEADS[list.id] || list.dataset.ouLead || '',
      places,
      at: list.value,
      canMake,
      contentsOf: (dn) => (isSetup
        ? R.send('/api/ad/look/browse', { ...R.serviceAccount.signIn(), dn })
        : R.directory.contentsOf(dn)),
      button: (name) => (name ? `Select ${name}` : 'Select'),
      pick: (place) => use(list, place),
    });
  }

  document.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-browse-ou]');
    if (button) {
      open($(button.dataset.browseOu));
    }
  });
})();
