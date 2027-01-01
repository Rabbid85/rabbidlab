// the window for picking from Active Directory: users, groups and computers with ticks, or one OU
(() => {
  const R = window.RabbidLab;
  const { $, say, sameText, toast } = R;
  const { KINDS, keyOf, placeName, chainOf, isContainer, counted, makeState, makeTree, makeAbout } = R.placePicker;

  const MOST_NAMED = 3;
  const dialog = $('place-dialog');
  const find = $('place-find');

  let options = null; // what it was opened with
  let state = null;

  // --- the foot: what's picked, and the button that takes it ---
  function drawMany() {
    const number = state.picked.size;
    const names = state.names();
    const more = names.length - MOST_NAMED;
    const words = names.slice(0, MOST_NAMED).join(', ') + (more > 0 ? ` and ${more.toLocaleString()} more` : '');
    $('place-names').textContent = number ? words : 'Nothing is selected.';
    $('place-names').classList.toggle('blank', !number);
    $('place-count').textContent = counted(state.pickedThings());
    $('place-clear').hidden = !number;
    $('place-use').textContent = options.button(number);
    $('place-use').disabled = !number;
  }

  function drawOne() {
    const place = state.placeAt();
    const isFine = Boolean(place) && !place.fixed;
    $('place-names').textContent = isFine ? chainOf(place.dn).map(placeName).join(' / ') : 'Click an OU to select it.';
    $('place-names').classList.toggle('blank', !isFine);
    $('place-use').textContent = options.button(isFine ? place.name : '');
    $('place-use').disabled = !isFine || sameText(place.dn, options.notHere || '');
    $('place-make').disabled = !place || isContainer(place.dn);
  }

  const drawFoot = () => (state.isMany ? drawMany() : drawOne());

  // --- what the tree and the details do ---
  function moved() {
    about.draw();
    drawFoot();
  }

  function use() {
    if ($('place-use').disabled) {
      return;
    }
    dialog.close();
    options.pick(state.isMany ? state.pickedThings() : state.placeAt());
  }

  async function create(name, dn) {
    say('place-problem', '');
    try {
      const place = await R.send('/api/ad/ous', { name, in: dn });
      R.directory.addPlace(place);
      state.addPlace(place);
      state.read();
      toast('OU created.', place.path);
      return place.dn;
    } catch (error) {
      if (!error.cancelled) {
        say('place-problem', error.message);
      }
      return '';
    }
  }

  const tree = makeTree($('place-tree'), find, { moved, ticked: drawFoot, use, create });
  const about = makeAbout($('place-about'), { go: tree.go, contentsOf: (dn) => options.contentsOf(dn) });

  // --- opening ---
  function drawKinds() {
    const box = ({ key, many }) => `<label><input type="checkbox" data-place-kind="${key}" checked>${many}</label>`;
    $('place-kinds').innerHTML = state.kinds.length > 1 ? `<span>Show</span>${state.kinds.map(box).join('')}` : '';
  }

  function show(what, hint) {
    options = what;
    state = null;
    $('place-title').textContent = what.title;
    $('place-lead').textContent = what.lead;
    $('place-count').textContent = '';
    $('place-clear').hidden = true;
    $('place-make').hidden = !what.canMake;
    $('place-kinds').innerHTML = '';
    $('place-note').hidden = true;
    say('place-problem', '');
    find.value = '';
    find.placeholder = hint;
    find.setAttribute('aria-label', hint);
    dialog.showModal();
    find.focus();
  }

  function start(newState) {
    state = newState;
    tree.open(state);
    about.open(state);
    drawFoot();
  }

  // places: { dn, fixed }, at is the one that's picked now, and notHere the one that can't be picked again
  // button gets the name of the place for its words, pick gets the place, and contentsOf reads what's in one
  function openOne(what) {
    show(what, 'Find an OU');
    start(makeState({ places: what.places, at: what.at }));
  }

  function findHint(kinds) {
    const words = KINDS.filter(({ key }) => kinds.includes(key)).map(({ one }) => one);
    return `Find a ${words.join(', ')} or OU`;
  }

  // answer is a promise of { things, there, on, note }. button gets how many are ticked for its words, pick gets those
  async function openMany(what) {
    show(what, findHint(what.kinds));
    $('place-names').textContent = '';
    $('place-use').textContent = what.button(0);
    $('place-use').disabled = true;
    $('place-about').innerHTML = '';
    R.skeleton($('place-tree'), 'rows', 6);

    let answer = { things: [] };
    try {
      answer = await what.answer;
    } catch (error) {
      say('place-problem', error.message);
    }
    // closed, or opened for something else while this was read
    if (!dialog.open || options !== what) {
      return;
    }
    R.skeleton($('place-tree'), '');
    start(makeState(answer));
    drawKinds();
    $('place-note').textContent = answer.note || '';
    $('place-note').hidden = !answer.note;
  }

  // --- the window's own controls ---
  $('place-kinds').addEventListener('change', ({ target }) => {
    state.show(target.dataset.placeKind, target.checked);
    tree.draw();
    moved();
  });

  $('place-clear').addEventListener('click', () => {
    state.picked.clear();
    tree.draw();
    drawFoot();
  });

  $('place-make').addEventListener('click', tree.startNaming);
  $('place-use').addEventListener('click', use);
  $('place-cancel').addEventListener('click', () => dialog.close());

  Object.assign(R.placePicker, { openOne, openMany });
})();
