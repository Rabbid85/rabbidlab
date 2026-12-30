// The lab's own name, icon and tagline in the top bar. Colors and the tab's icon are brand.js's.
(() => {
  const R = window.RabbidLab;
  const { $, esc } = R;
  const Brand = window.RabbidLabBrand;
  const FADE = 110; // the background stays this far from what stands on it

  let productName = 'Rabbid Lab';
  let tagValues = {};

  function labName() {
    return Brand.now.name || productName;
  }

  function draw() {
    const { icon, tagline } = Brand.now;
    $('brand-name').textContent = labName();
    $('brand-tag').textContent = Brand.fill(tagline, tagValues) || Brand.TAG;
    $('brand-img').hidden = !icon;
    document.querySelector('.brand svg.mark').classList.toggle('gone', !!icon);
    if (icon) {
      $('brand-img').src = icon;
    }
    R.pages.setTitle();
  }

  // the DEV tag in the top bar already says it's Dev
  function setProduct(name) {
    productName = name.replace(/ Dev$/, '');
    for (const word of document.querySelectorAll('[data-app]')) {
      word.textContent = productName;
    }
  }

  // {name} and the others in the tagline, drawn with the next look from the server
  function setTagValues(values) {
    tagValues = values;
  }

  function markHtml() {
    return document.querySelector('.brand svg.mark').outerHTML
      .replace(/class="[^"]*"/, 'class="mark"')
      .replace(' data-brand-mark', '');
  }

  function icon() {
    return Brand.now.icon ? `<img class="mark" alt="" src="${esc(Brand.now.icon)}">` : markHtml();
  }

  function areaOf(parts) {
    if (!parts.length) {
      return null;
    }

    const boxes = parts.map((part) => part.getBoundingClientRect());
    return {
      left: Math.min(...boxes.map((box) => box.left)) - FADE,
      top: Math.min(...boxes.map((box) => box.top)) - FADE,
      right: Math.max(...boxes.map((box) => box.right)) + FADE,
      bottom: Math.max(...boxes.map((box) => box.bottom)) + FADE,
    };
  }

  // the sign-in page's background behind a full screen, returns what stops it
  function background(host, around) {
    host.insertAdjacentHTML('afterbegin', '<canvas class="boot-bg" aria-hidden="true"></canvas>');
    const kind = R.stored('rabbidlab.backdrop') || Brand.now.background || 'squares';
    return window.RabbidLabBackdrop.run(host.querySelector('.boot-bg'), kind, {
      fit: true,
      clear: () => areaOf([...host.querySelectorAll(around)]),
    });
  }

  window.addEventListener('rabbidlab:brand', draw);

  Object.assign(R, {
    app: () => productName,
    lab: {
      name: labName,
      icon,
      markHtml,
      background,
      setProduct,
      setTagValues,
    },
  });
})();
