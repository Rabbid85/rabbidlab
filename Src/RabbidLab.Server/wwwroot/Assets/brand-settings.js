// Settings, Appearance: the lab's name, icon, accent and sign-in page, the same for everyone.
(() => {
  const R = window.RabbidLab;
  const { $, esc, has, paint, say, send } = R;
  const Brand = window.RabbidLabBrand;
  const Backdrop = window.RabbidLabBackdrop;
  const MAX_ICON = 256 * 1024;
  const LOOKS = {
    'br-bg': ['background', 'squares'],
    'br-card': ['card', 'whole'],
    'br-size': ['size', 'larger'],
    'br-quote': ['quote', 'visit'],
    'br-qkind': ['quoteKind', 'motivational'],
  };
  const TEXTS = { 'br-name': 'name', 'br-client': 'clientName', 'br-tag': 'tagline' };

  // where the cursor last was in the tagline, a tag goes there
  let tagPlace = null;

  $('br-bg').innerHTML = Backdrop.KINDS.map(([kind, label]) => `<option value="${kind}">${label}</option>`).join('');
  const preview = Backdrop.on($('br-bg-preview'), { width: 760 });

  function drawPreview() {
    preview(Brand.now.background || 'squares');
  }

  function accentTile([name, , main], chosen, mayEdit) {
    // Ember is what no accent looks like
    const value = name === 'Ember' ? '' : main;
    return `
      <button type="button" class="ap-accent" data-accent="${value}" aria-pressed="${name === chosen}" ${mayEdit ? '' : 'disabled'}>
        <i data-color="${main}"></i>${name}
      </button>`;
  }

  function drawAccents(mayEdit) {
    const accent = Brand.findAccent(Brand.now.accent);
    const color = Brand.now.accent || '#E8542F';
    const tiles = Brand.ACCENTS.map((each) => accentTile(each, accent?.[0], mayEdit)).join('');

    $('br-accents').innerHTML = `
      ${tiles}
      <label class="ap-accent${mayEdit ? '' : ' off'}" aria-pressed="${!accent}">
        <i ${accent ? 'class="any"' : `data-color="${esc(color)}"`}></i>Custom
        <input type="color" value="${esc(color)}" aria-label="Custom color" ${mayEdit ? '' : 'disabled'}>
      </label>`;
    paint($('br-accents'));
  }

  // what is being typed stays
  function fill(id, text) {
    if (document.activeElement !== $(id)) {
      $(id).value = text;
    }
  }

  function writeQuote(quote) {
    return quote.by ? `${quote.text} - ${quote.by}` : quote.text;
  }

  // who said it comes after the last dash
  function readQuote(line) {
    const parts = line.match(/^(.*\S)\s+[-–—]\s+(\S.*)$/);
    return parts ? { text: parts[1], by: parts[2] } : { text: line, by: null };
  }

  function readQuotes() {
    const lines = $('br-quotes').value.split('\n').map((line) => line.trim());
    return lines.filter(Boolean).map(readQuote);
  }

  function drawIcon(icon) {
    $('br-icon').innerHTML = icon ? '<img alt="">' : R.lab.markHtml();
    if (icon) {
      $('br-icon').querySelector('img').src = icon;
    }
  }

  function draw() {
    const brand = Brand.now;
    const mayEdit = has('appearance.brand');
    for (const [id, name] of Object.entries(TEXTS)) {
      fill(id, brand[name] || '');
      $(id).disabled = !mayEdit;
      $(`${id}-reset`).disabled = !brand[name];
    }
    $('br-client').placeholder = brand.name || 'Rabbid Lab'; // left empty, computers show the lab's name
    fill('br-quotes', brand.quotes.map(writeQuote).join('\n'));
    $('br-quotes').disabled = !mayEdit;

    for (const [id, [name, standard]] of Object.entries(LOOKS)) {
      $(id).value = brand[name] || standard;
      $(id).disabled = !mayEdit;
    }
    drawPreview();
    drawIcon(brand.icon);
    $('br-reset').disabled = !brand.icon;
    drawAccents(mayEdit);

    for (const button of document.querySelectorAll('.br-tag')) {
      button.disabled = !mayEdit;
    }
    for (const button of document.querySelectorAll('.br-edit')) {
      button.classList.toggle('cant', !mayEdit);
    }
    $('br-cant').hidden = mayEdit;
  }

  // a change that failed puts back what is saved
  async function save(change) {
    try {
      Brand.apply(await send('/api/brand', change));
      say('br-problem', '');
    } catch (error) {
      say('br-problem', error.message);
      draw();
    }
  }

  function insertTag(event) {
    const tag = event.target.closest('[data-tag]');
    if (!tag) {
      return;
    }

    const box = $('br-tag');
    const [start, end] = tagPlace || [box.value.length, box.value.length];
    const before = box.value.slice(0, start);
    const space = before && !/\s$/.test(before) ? ' ' : '';
    const text = `${space}{${tag.dataset.tag}}`;
    box.value = before + text + box.value.slice(end);
    tagPlace = [start + text.length, start + text.length];
    save({ tagline: box.value });
  }

  function uploadIcon() {
    const file = $('br-file').files[0];
    $('br-file').value = '';
    if (!file) {
      return;
    }
    if (file.size > MAX_ICON) {
      say('br-problem', 'The icon must be smaller than 256 KB.');
      return;
    }

    const reader = new FileReader();
    reader.onload = () => save({ icon: reader.result });
    reader.readAsDataURL(file);
  }

  for (const [id, name] of Object.entries(TEXTS)) {
    const box = $(id);
    box.addEventListener('change', () => save({ [name]: box.value }));
    box.addEventListener('keydown', (event) => {
      if (event.key === 'Enter') {
        box.blur();
      }
    });
    $(`${id}-reset`).addEventListener('click', () => {
      box.value = '';
      save({ [name]: '' });
    });
  }
  for (const [id, [name]] of Object.entries(LOOKS)) {
    $(id).addEventListener('change', () => save({ [name]: $(id).value }));
  }
  for (const type of ['keyup', 'click', 'select', 'input']) {
    $('br-tag').addEventListener(type, () => {
      tagPlace = [$('br-tag').selectionStart, $('br-tag').selectionEnd];
    });
  }

  $('br-quotes').addEventListener('change', () => save({ quotes: readQuotes() }));
  $('br-tags').addEventListener('click', insertTag);
  $('br-tag-reset').addEventListener('click', () => {
    tagPlace = null;
  });
  $('br-accents').addEventListener('click', (event) => {
    const tile = event.target.closest('[data-accent]');
    if (tile) {
      save({ accent: tile.dataset.accent });
    }
  });
  $('br-accents').addEventListener('change', (event) => save({ accent: event.target.value }));
  $('br-file').addEventListener('change', uploadIcon);
  $('br-reset').addEventListener('click', () => save({ icon: '' }));

  window.addEventListener('rabbidlab:theme', drawPreview);
  // signing in brings the lab's look too, so nothing is drawn before we know who may change it
  window.addEventListener('rabbidlab:brand', draw);
})();
