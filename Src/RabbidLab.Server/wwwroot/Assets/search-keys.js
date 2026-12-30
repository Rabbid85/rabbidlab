// G and then a letter goes to a page, and Settings, Keyboard shortcuts where the letters are set
(() => {
  const R = window.RabbidLab;
  const S = R.search;
  const { $, esc, get, send, toast, say } = R;
  const { keyCap } = S;
  const hint = $('search-chord');
  const box = $('keys-list');
  const IN_HINT = 8;
  let isWaiting = false; // G was pressed
  let timer = 0;

  function hideHint() {
    clearTimeout(timer);
    isWaiting = false;
    hint.hidden = true;
  }

  function showHint() {
    const pages = S.pages().filter(S.letterOf);
    const names = pages.slice(0, IN_HINT).map((page) => `<b>${esc(S.letterOf(page).toUpperCase())}</b> ${esc(page.label)}`);
    hint.innerHTML = `${keyCap('G')}<span>then ${names.join(', ')}${pages.length > IN_HINT ? ', …' : ''}</span>`;
    hint.hidden = false;
    isWaiting = true;
    timer = setTimeout(hideHint, 1600);
  }

  // true when the key was ours
  S.letterPressed = (event) => {
    const letter = event.key?.toLowerCase();
    if (isWaiting) {
      hideHint();
      const page = S.pages().find((other) => S.letterOf(other) === letter);
      if (page) {
        event.preventDefault();
        location.hash = page.hash;
      }
      return true;
    }

    const isStart = letter === 'g' && !event.shiftKey;
    if (isStart) {
      showHint();
    }
    return isStart;
  };

  function defaultNote({ id, letter }) {
    const own = S.ownLetters()[id];
    if (!own || own === letter) {
      return '';
    }
    return ` · Default ${letter ? `G then ${letter.toUpperCase()}` : 'none'}`;
  }

  function pageRow(page) {
    return `
      <div class="ds-row">
        <div class="ds-l">
          <b>${esc(page.label)}</b>
          <span>${esc(page.where + defaultNote(page))}</span>
        </div>
        <div class="ds-r keys-r">
          ${keyCap('G')}
          <span class="keys-then">then</span>
          <input class="ds-input keys-in" data-key-page="${page.id}" value="${esc(S.letterOf(page).toUpperCase())}" maxlength="1"
            autocomplete="off" spellcheck="false" aria-label="Key after G for ${esc(page.label)}" placeholder="–">
        </div>
      </div>`;
  }

  // not while somebody is typing in one
  function draw() {
    if (!box.contains(document.activeElement)) {
      box.innerHTML = S.pages().map(pageRow).join('');
      $('keys-reset').disabled = !Object.keys(S.ownLetters()).length;
    }
  }

  // done gets nothing when it didn't work, the reason is on the page then
  async function saveLetters(path, body, done) {
    try {
      const { keys } = await send(path, body);
      S.setOwnLetters(keys);
      say('keys-problem', '');
      done();
    } catch (error) {
      if (!error.cancelled) {
        say('keys-problem', error.message);
      }
    }
    draw();
  }

  function letterTyped(input) {
    const page = S.PAGES.find(({ id }) => id === input.dataset.keyPage);
    const letter = input.value.trim().toLowerCase();
    const name = `G then ${letter.toUpperCase()}`;
    const taken = letter && S.PAGES.find((other) => other !== page && S.letterOf(other) === letter);
    if (taken && S.can(taken.can)) {
      say('keys-problem', `${name} already goes to ${taken.label}. Change that one first, or pick another letter.`);
      draw();
      return;
    }

    const keys = Object.fromEntries(S.PAGES.map((other) => [other.id, S.letterOf(other) || '-']));
    keys[page.id] = letter || '-';
    if (taken) {
      keys[taken.id] = '-'; // a page they can't open was sitting on it
    }
    saveLetters('/api/me/keys', { keys }, () => {
      toast('Shortcut saved.', letter ? `${name} goes to ${page.label}.` : `${page.label} has no shortcut.`);
    });
  }

  box.addEventListener('change', (event) => letterTyped(event.target));
  box.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.target.blur();
    }
  });
  box.addEventListener('focusout', () => setTimeout(draw, 0));

  $('keys-reset').addEventListener('click', () => {
    saveLetters('/api/me/keys/reset', {}, () => toast('Shortcuts reset.', 'Every page has its default letter again.'));
  });

  document.addEventListener('rabbidlab:me', () => {
    get('/api/me/keys').then(({ keys }) => {
      S.setOwnLetters(keys);
      draw();
    }).catch(() => {});
  });

  document.addEventListener('rabbidlab:show', ({ detail }) => {
    if (detail[0] === 'settings' && detail[1] === 'keys') {
      draw();
    }
  });
})();
