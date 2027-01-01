// what the window for picking from Active Directory works with: the OUs as a tree, what's in them, and what's ticked
(() => {
  const R = window.RabbidLab;
  const { nameOf, parentOf, isDomain } = R.directory;

  const KINDS = [
    { key: 'user', one: 'user', many: 'Users', icon: 'user' },
    { key: 'group', one: 'group', many: 'Groups', icon: 'users' },
    { key: 'computer', one: 'computer', many: 'Computers', icon: 'laptop' },
  ];
  const FEW_LEFT_OUT = 2; // an OU is still named as a whole with this many left out of it
  const NOTHING = { all: 0, on: 0, there: 0 };

  // AD doesn't care about capitals, so neither do the keys
  const keyOf = (dn) => dn.toLowerCase();
  const byName = (a, b) => a.name.localeCompare(b.name);
  const isContainer = (dn) => /^CN=/i.test(dn);

  // Berlin, or contoso.com for the domain
  function placeName(dn) {
    return isDomain(dn) ? dn.split(',').map((part) => part.slice(3)).join('.') : nameOf(dn);
  }

  // the place itself and every one over it, the domain first
  function chainOf(dn) {
    const chain = [dn];
    while (!isDomain(chain[0])) {
      chain.unshift(parentOf(chain[0]));
    }
    return chain;
  }

  // 225 users, 3 groups
  function counted(things) {
    return KINDS
      .map(({ key, one }) => [things.filter((thing) => thing.kind === key).length, one])
      .filter(([number]) => number)
      .map(([number, one]) => R.count(number, one))
      .join(', ');
  }

  // places: { dn, name, fixed }, to pick one of them. things: { dn, name, kind, about, row }, to tick as many as you want
  // there are the DNs of the things that are ticked already and stay that way, and on the ones that start with a tick
  // at is the line it opens on. A thing's note is the small text at the end of its line
  function makeState({ places = [], things = null, there = [], on = [], at = '' }) {
    const isMany = Boolean(things);
    const allPlaces = new Map();
    const allThings = new Map((things || []).toSorted(byName).map((thing) => [keyOf(thing.dn), thing]));
    const already = new Set(there.map(keyOf));
    const kinds = KINDS.filter(({ key }) => things?.some((thing) => thing.kind === key));
    const shown = new Set(kinds.map(({ key }) => key));
    const picked = new Set(on.map(keyOf));
    const unfolded = new Set();
    const [first] = isMany ? allThings.values() : places;
    const domain = first ? chainOf(first.dn)[0] : '';
    let placesIn = new Map(); // by the key of the place they're in
    let thingsIn = new Map();

    // the places over the ones we got are drawn too, they just can't be picked
    function addPlace(place) {
      for (const dn of chainOf(place.dn)) {
        if (!allPlaces.has(keyOf(dn))) {
          const what = isDomain(dn) ? 'The domain' : 'This OU';
          allPlaces.set(keyOf(dn), { dn, name: placeName(dn), fixed: `${what} cannot be selected here. Select an OU in it.` });
        }
      }
      allPlaces.set(keyOf(place.dn), { ...place, name: placeName(place.dn) });
    }

    function read() {
      const items = [...allThings.values()].filter((thing) => shown.has(thing.kind));
      thingsIn = Map.groupBy(items, (thing) => keyOf(parentOf(thing.dn)));
      if (isMany) {
        allPlaces.clear();
        addPlace({ dn: domain });
        for (const [{ dn }] of thingsIn.values()) {
          addPlace({ dn: parentOf(dn) });
        }
      }
      const inAnother = [...allPlaces.values()].filter((place) => !isDomain(place.dn)).sort(byName);
      placesIn = Map.groupBy(inAnother, (place) => keyOf(parentOf(place.dn)));
    }

    const placesUnder = (key) => placesIn.get(key) || [];
    const thingsUnder = (key) => thingsIn.get(key) || [];
    const isAlready = (thing) => already.has(keyOf(thing.dn));
    const isPicked = (thing) => picked.has(keyOf(thing.dn));

    function everythingUnder(key) {
      return [...thingsUnder(key), ...placesUnder(key).flatMap((place) => everythingUnder(keyOf(place.dn)))];
    }

    // for every place: how many are in it, how many of those are ticked, and how many were there already
    function countAll() {
      const counts = new Map();
      for (const list of thingsIn.values()) {
        const there = list.filter(isAlready).length;
        const on = list.filter(isPicked).length;
        for (const dn of chainOf(parentOf(list[0].dn))) {
          const before = counts.get(keyOf(dn)) || NOTHING;
          counts.set(keyOf(dn), { all: before.all + list.length, on: before.on + on, there: before.there + there });
        }
      }
      return counts;
    }

    // a place takes everything in it, or lets go of it when all of it was ticked
    function tick(key) {
      const list = allThings.has(key) ? [allThings.get(key)] : everythingUnder(key);
      const free = list.filter((thing) => !isAlready(thing));
      const isAllOn = free.every(isPicked);
      for (const thing of free) {
        if (isAllOn) {
          picked.delete(keyOf(thing.dn));
        } else {
          picked.add(keyOf(thing.dn));
        }
      }
    }

    // what's ticked, by name. An OU that's ticked as a whole goes by its own name, with who was left out of it. OUs come first
    function names() {
      const counts = countAll();
      const whole = [];
      const single = [];

      function visit(key) {
        const { all, on, there } = counts.get(key) || NOTHING;
        if (!on) {
          return;
        }

        const left = all - there - on;
        const place = allPlaces.get(key);
        const isWhole = !left || (left <= FEW_LEFT_OUT && on >= left * 5);
        if (isWhole && on > 1 && !isDomain(place.dn)) {
          const out = left ? everythingUnder(key).filter((thing) => !isPicked(thing) && !isAlready(thing)) : [];
          whole.push(place.name + (left ? ` except ${out.map((thing) => thing.name).join(' and ')}` : ''));
          return;
        }
        placesUnder(key).forEach((child) => visit(keyOf(child.dn)));
        single.push(...thingsUnder(key).filter(isPicked).map((thing) => thing.name));
      }

      visit(state.top);
      return [...whole, ...single];
    }

    function unfold(dn) {
      chainOf(dn).forEach((one) => unfolded.add(keyOf(one)));
    }

    function show(kind, isOn) {
      const { dn } = allThings.get(state.at) || allPlaces.get(state.at);
      if (isOn) {
        shown.add(kind);
      } else {
        shown.delete(kind);
      }
      read();
      const left = chainOf(dn).map(keyOf).findLast((key) => allPlaces.has(key));
      state.at = shown.has(allThings.get(state.at)?.kind) ? state.at : left;
    }

    // the place a line stands for, or the one it's in
    function placeAt() {
      const thing = allThings.get(state.at);
      return allPlaces.get(thing ? keyOf(parentOf(thing.dn)) : state.at);
    }

    const state = {
      isMany,
      kinds,
      picked,
      unfolded,
      at: '', // the key of the line that was clicked
      text: '', // what's typed in Find
      namingIn: '', // the key of the place a new OU is being named in
      top: keyOf(domain),
      read,
      show,
      addPlace,
      placeOf: (key) => allPlaces.get(key),
      thingOf: (key) => allThings.get(key),
      placesUnder,
      thingsUnder,
      isAlready,
      isPicked,
      countAll,
      tick,
      names,
      unfold,
      placeAt,
      things: () => [...allThings.values()],
      pickedThings: () => [...picked].map((key) => allThings.get(key)),
    };

    if (domain) {
      places.forEach(addPlace);
      read();
      state.at = allPlaces.has(keyOf(at)) ? keyOf(at) : state.top;
      unfold(allPlaces.get(state.at).dn);
    }
    return state;
  }

  R.placePicker = { KINDS, keyOf, placeName, chainOf, isContainer, counted, makeState };
})();
