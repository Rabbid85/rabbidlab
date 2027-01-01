// the right side of the window for picking from Active Directory: what was clicked, and what's in it
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;
  const { KINDS, keyOf, isContainer } = R.placePicker;
  const { isDomain, KIND_ICONS } = R.directory;

  const KIND_WORDS = Object.fromEntries(KINDS.map(({ key, one }) => [key, R.upperFirst(one)]));

  function placeWord(dn) {
    if (isDomain(dn)) {
      return 'Domain';
    }
    return isContainer(dn) ? 'Container' : 'Organizational unit';
  }

  // go: one of the lines was clicked. contentsOf reads what's in an OU, for when the tree has only the OUs
  function makeAbout(host, { go, contentsOf }) {
    let state = null;
    let dn = '';
    const answers = new Map(); // what was read, by key: {} while it's being read, { problem } or { items, more }

    const toItem = (item) => ({ name: item.name, about: item.about, icon: KIND_ICONS[item.kind || 'ou'], key: keyOf(item.dn) });

    async function read(key, work) {
      answers.set(key, {});
      const answer = await work.catch((error) => ({ problem: error.message }));
      answers.set(key, answer);
      if (state.at === key) {
        draw();
      }
    }

    async function readMembers(group) {
      const members = await R.directoryMembership.read(group);
      return { items: members.map((member) => ({ ...member, about: member.sub })) };
    }

    async function readContents(place) {
      const { items, more } = await contentsOf(place.dn);
      return { items: items.map((item) => ({ ...item, about: item.description })), more };
    }

    // what's known already, or nothing while it has to be read first
    function rowsOf(place, thing) {
      if (thing && thing.kind !== 'group') {
        return { items: thing.row.groups.map((group) => ({ ...group, kind: 'group' })) };
      }
      if (!thing && state.isMany) {
        return { items: [...state.placesUnder(state.at), ...state.thingsUnder(state.at)] };
      }
      if (!answers.has(state.at)) {
        read(state.at, thing ? readMembers(thing) : readContents(place));
      }
      return answers.get(state.at);
    }

    function rowHtml({ name, about, icon, key }) {
      const isKnown = Boolean(state.placeOf(key) || state.thingOf(key));
      const inside = `${svg(icon)}<b>${esc(name)}</b><small>${esc(about || '')}</small>`;
      return isKnown
        ? `<button type="button" class="place-item" data-place-go="${esc(key)}">${inside}</button>`
        : `<div class="place-item">${inside}</div>`;
    }

    function listHtml({ items, problem }, none) {
      if (problem) {
        return `<p class="hint problem">${esc(problem)}</p>`;
      }
      if (!items) {
        return '<i class="sk place-sk"></i>'.repeat(4);
      }
      return items.length ? `<div class="place-list">${items.map(toItem).map(rowHtml).join('')}</div>` : `<p>${none}</p>`;
    }

    // the heading over the list, and what it says when there's nothing in it
    function wordsFor(thing) {
      if (!thing) {
        return ['Contents', 'Empty'];
      }
      return thing.kind === 'group' ? ['Members', 'No members'] : ['Member of', 'Not a member of any groups'];
    }

    function draw() {
      const thing = state.thingOf(state.at);
      const place = state.placeOf(state.at);
      const clicked = thing || place;
      if (!clicked) {
        host.innerHTML = '';
        return;
      }

      ({ dn } = clicked);
      const what = thing ? [KIND_WORDS[thing.kind], thing.about].filter(Boolean).join(', ') : placeWord(dn);
      const [head, none] = wordsFor(thing);
      const rows = rowsOf(place, thing);
      const number = rows.items?.length ? `${rows.items.length.toLocaleString()}${rows.more ? '+' : ''}` : '';
      const isFixed = !state.isMany && place.fixed;
      host.innerHTML = `
        <h3>${esc(clicked.name)}</h3>
        <p>${esc(what)}</p>
        <button type="button" class="place-dn" data-place-dn data-tip="Click to copy">${esc(dn)}</button>
        ${isFixed ? `<p class="place-fixed">${svg('lock')}<span>${esc(place.fixed)}</span></p>` : ''}
        <h4>${head}<small>${number}</small></h4>
        ${listHtml(rows, none)}`;
    }

    host.addEventListener('click', ({ target }) => {
      const line = target.closest('[data-place-go]');
      if (line) {
        go(line.dataset.placeGo);
      } else if (target.closest('[data-place-dn]')) {
        R.copyText(dn, 'the distinguished name');
      }
    });

    function open(newState) {
      state = newState;
      answers.clear();
      draw();
    }

    return { open, draw };
  }

  R.placePicker.makeAbout = makeAbout;
})();
