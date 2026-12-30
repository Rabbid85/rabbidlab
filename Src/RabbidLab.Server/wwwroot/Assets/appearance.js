// Settings, Appearance: how the page looks for you, or the lab's look for somebody who picked nothing.
(() => {
  const R = window.RabbidLab;
  const { $, has, save, send, store, stored, toast } = R;
  const Brand = window.RabbidLabBrand;
  const Theme = window.RabbidLabTheme;
  const LAYOUT = 'rabbidlab.layout';
  const OPENING = 'rabbidlab.opening';
  const TOAST = 'rabbidlab.toast';
  const NAME = 'rabbidlab.name';

  function layoutNow() {
    return stored(LAYOUT) || Brand.now.look?.layout || 'wide';
  }

  function drawLayout() {
    const isWide = layoutNow() !== 'centered';
    document.body.classList.toggle('layout-wide', isWide);
    $('set-layout').value = isWide ? 'wide' : 'centered';
  }

  function split(left, right, at = 50) {
    return `linear-gradient(90deg, ${left} 0 ${at}%, ${right} ${at}%)`;
  }

  function findTheme(name) {
    return Theme.THEMES.find(([each]) => each === name);
  }

  // System is Light on the left and Dark on the right, the cards split on the same line
  function tileColors([name, , page, side, card]) {
    if (name !== 'system') {
      return { page, side, wide: card, narrow: card };
    }

    const [, , lightPage, lightSide, lightCard] = findTheme('light');
    const [, , darkPage, , darkCard] = findTheme('dark');
    return {
      page: split(lightPage, darkPage),
      side: lightSide,
      wide: split(lightCard, darkCard, 27.6),
      narrow: split(lightCard, darkCard, 44.4),
    };
  }

  // the colors are set here, in the style sheet a theme would change them
  function themeTile(theme) {
    const [name, label] = theme;
    const tile = document.createElement('button');
    tile.type = 'button';
    tile.className = 'ap-th';
    tile.dataset.pick = name; // data-theme would put the theme's rules on the tile
    tile.setAttribute('role', 'radio');
    tile.setAttribute('aria-checked', String(Theme.picked === name));
    tile.innerHTML = `
      <span class="ap-sw">
        <i class="s"></i>
        <i class="d"></i>
        <i class="c1"></i>
        <i class="c2"></i>
      </span>
      <span>${label}</span>`;

    const colors = tileColors(theme);
    tile.querySelector('.ap-sw').style.background = colors.page;
    tile.querySelector('.s').style.background = colors.side;
    tile.querySelector('.c1').style.background = colors.wide;
    tile.querySelector('.c2').style.background = colors.narrow;
    return tile;
  }

  function drawThemes() {
    $('set-theme').replaceChildren(...Theme.THEMES.map(themeTile));
  }

  function drawName() {
    const isShown = stored(NAME) !== 'hidden';
    document.body.classList.toggle('hide-name', !isShown);
    $('acc-showname').checked = isShown;
  }

  function drawOpening() {
    const settings = R.opening.settings();
    $('open-kind').value = settings.kind;
    $('open-when').value = settings.when;
    $('open-note').value = settings.note;
    $('open-reset').disabled = !stored(OPENING);
  }

  function drawToasts() {
    const settings = R.toasts.settings();
    $('toast-type').value = settings.type;
    $('toast-at').value = settings.at;
    $('toast-secs').value = String(settings.secs);
    $('toast-errors').checked = settings.errors;
    $('toast-reset').disabled = !stored(TOAST);
  }

  // following the lab's look, or anything picked by yourself
  function drawSystem() {
    const isOwn = Theme.mine || [LAYOUT, OPENING, TOAST].some((key) => !!stored(key));
    $('look-system').disabled = !isOwn;
    $('look-system-help').textContent = isOwn
      ? "Uses the lab's theme, layout, opening screen and toasts, saved on the server, and follows them when they change."
      : "In use. Your theme, layout, opening screen and toasts are the lab's, and follow them when they change.";
    $('look-save-row').hidden = !has('appearance.brand');
  }

  function draw() {
    drawLayout();
    drawThemes();
    drawOpening();
    drawToasts();
    R.toasts.settle();
    drawSystem();
  }

  function pickLayout() {
    store(LAYOUT, $('set-layout').value);
    drawLayout();
    drawSystem();
  }

  function pickTheme(event) {
    const tile = event.target.closest('[data-pick]');
    if (!tile) {
      return;
    }

    Theme.set(tile.dataset.pick);
    drawThemes();
    drawSystem();
  }

  function showName(event) {
    if (event.target.checked) {
      save(NAME, null);
    } else {
      store(NAME, 'hidden');
    }
    drawName();
  }

  // no change goes back to the lab's
  function changeOpening(change) {
    save(OPENING, change && { ...R.opening.settings(), ...change });
    drawOpening();
    drawSystem();
  }

  function changeToasts(change) {
    save(TOAST, change && { ...R.toasts.settings(), ...change });
    drawToasts();
    drawSystem();
    R.toasts.settle();
    sampleToast('Toast settings saved.', 'New toasts look like this one.');
  }

  function sampleToast(title, text) {
    toast(title, text, { action: { label: 'Details', href: '#settings/appearance' } });
  }

  function testToast() {
    const { secs } = R.toasts.settings();
    sampleToast('This is a test toast.', secs ? `It closes after ${secs} seconds.` : 'It stays until you close it.');
  }

  function followLab() {
    Theme.follow();
    for (const key of [LAYOUT, OPENING, TOAST]) {
      save(key, null);
    }
    draw();
    toast('Now using System.', "Your theme, layout, opening screen and toasts are the lab's.");
  }

  async function saveAsLab() {
    const look = { theme: Theme.picked, layout: layoutNow(), opening: R.opening.settings(), toast: R.toasts.settings() };
    try {
      Brand.apply(await send('/api/brand', { look }));
      toast("Saved as the lab's look.", 'Everyone on System gets it.');
    } catch (error) {
      toast("Could not save the lab's look.", error.message, { tone: 'warn' });
    }
    drawSystem();
  }

  function onChange(id, run) {
    $(id).addEventListener('change', () => run($(id)));
  }

  $('set-layout').addEventListener('change', pickLayout);
  $('set-theme').addEventListener('click', pickTheme);
  $('acc-showname').addEventListener('change', showName);

  onChange('open-kind', (box) => {
    changeOpening({ kind: box.value });
    R.opening.preview();
  });
  onChange('open-when', (box) => changeOpening({ when: box.value }));
  onChange('open-note', (box) => changeOpening({ note: box.value }));
  $('open-reset').addEventListener('click', () => changeOpening(null));
  $('open-test').addEventListener('click', () => R.opening.preview());

  onChange('toast-type', (box) => changeToasts({ type: box.value }));
  onChange('toast-at', (box) => changeToasts({ at: box.value }));
  onChange('toast-secs', (box) => changeToasts({ secs: Number(box.value) }));
  onChange('toast-errors', (box) => changeToasts({ errors: box.checked }));
  $('toast-reset').addEventListener('click', () => changeToasts(null));
  $('toast-test').addEventListener('click', testToast);

  $('look-system').addEventListener('click', followLab);
  $('look-save').addEventListener('click', saveAsLab);

  window.addEventListener('rabbidlab:brand', draw);

  drawName();
  draw();
})();
