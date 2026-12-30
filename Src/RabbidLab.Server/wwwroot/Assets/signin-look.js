// the background behind the card, and the pill that changes it and the theme for this browser
(() => {
  const { $, tryStorage, element } = window.RabbidLabSignIn;
  const Backdrop = window.RabbidLabBackdrop;
  const Theme = window.RabbidLabTheme;
  const KEY = 'rabbidlab.backdrop';

  let labKind = 'squares';
  // empty follows the lab
  let pickedKind = '';
  let showKind = null;
  let stopTiles = [];

  function isKnown(kind) {
    return Backdrop.KINDS.some(([known]) => known === kind);
  }

  function shownKind() {
    return pickedKind || labKind;
  }

  function drawBackground() {
    showKind(shownKind());
    const shown = Backdrop.KINDS.find(([kind]) => kind === shownKind());
    $('look-name').textContent = shown ? shown[1] : 'Squares';
  }

  function showLabBackground(kind) {
    labKind = kind || 'squares';
    drawBackground();
  }

  function radio(className, name, isPicked, picture) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = className;
    button.setAttribute('role', 'radio');
    button.setAttribute('aria-checked', String(isPicked));
    button.append(picture, element('span', name));
    return button;
  }

  function backgroundTile([kind, name]) {
    const canvas = document.createElement('canvas');
    canvas.setAttribute('aria-hidden', 'true');
    const tile = radio('look-bg', name, kind === shownKind(), canvas);
    tile.dataset.kind = kind;
    return tile;
  }

  function themeColours([kind, , page, , card]) {
    if (kind !== 'system') {
      return [page, card];
    }

    // System is either of the two, so it gets a half of each
    return ['light', 'dark'].map((half) => Theme.THEMES.find(([theme]) => theme === half)[2]);
  }

  function themeChip(theme) {
    const [kind, name] = theme;
    const [first, second] = themeColours(theme);
    const dot = document.createElement('i');
    dot.style.background = `linear-gradient(135deg, ${first} 0 50%, ${second} 50%)`;

    // not data-theme, themes.css would dress the button in that theme
    const chip = radio('look-th', name, Theme.picked === kind, dot);
    chip.dataset.pick = kind;
    return chip;
  }

  function stopDrawingTiles() {
    stopTiles.forEach((stop) => stop());
    stopTiles = [];
  }

  function drawPanel() {
    stopDrawingTiles();
    const tiles = Backdrop.KINDS.map(backgroundTile);
    $('look-bgs').replaceChildren(...tiles);
    stopTiles = tiles.map((tile) => Backdrop.run(tile.querySelector('canvas'), tile.dataset.kind, { width: 240 }));
    $('look-themes').replaceChildren(...Theme.THEMES.map(themeChip));
  }

  function isOpen() {
    return !$('look-pop').hidden;
  }

  function openPanel() {
    $('look-pop').hidden = false;
    $('look-open').setAttribute('aria-expanded', 'true');
    drawPanel();
  }

  function closePanel() {
    $('look-pop').hidden = true;
    $('look-open').setAttribute('aria-expanded', 'false');
    stopDrawingTiles();
  }

  function togglePanel() {
    if (isOpen()) {
      closePanel();
    } else {
      openPanel();
    }
  }

  function closeFromOutside(event) {
    if (isOpen() && !$('look').contains(event.target)) {
      closePanel();
    }
  }

  function closeWithEscape(event) {
    if (event.key === 'Escape' && isOpen()) {
      closePanel();
      $('look-open').focus();
    }
  }

  function pickBackground(event) {
    const picked = event.target.closest('.look-bg');
    if (!picked) {
      return;
    }

    const kind = picked.dataset.kind;
    if (kind === labKind) {
      pickedKind = '';
      tryStorage(() => localStorage.removeItem(KEY));
    } else {
      pickedKind = kind;
      tryStorage(() => localStorage.setItem(KEY, kind));
    }

    for (const tile of $('look-bgs').children) {
      tile.setAttribute('aria-checked', String(tile === picked));
    }
    drawBackground();
  }

  function pickTheme(event) {
    const chip = event.target.closest('.look-th');
    if (chip) {
      Theme.set(chip.dataset.pick);
    }
  }

  function redrawInTheme() {
    drawBackground();
    if (isOpen()) {
      drawPanel();
    }
  }

  function startLook() {
    showKind = Backdrop.on(document.querySelector('canvas.backdrop'), { fit: true });
    const kept = tryStorage(() => localStorage.getItem(KEY));
    pickedKind = isKnown(kept) ? kept : '';

    $('look-open').addEventListener('click', togglePanel);
    $('look-bgs').addEventListener('click', pickBackground);
    $('look-themes').addEventListener('click', pickTheme);
    document.addEventListener('pointerdown', closeFromOutside);
    document.addEventListener('keydown', closeWithEscape);
    window.addEventListener('rabbidlab:theme', redrawInTheme);
  }

  Object.assign(window.RabbidLabSignIn, { startLook, showLabBackground });
})();
