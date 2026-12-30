// the org chart as a picture: SVG, or PNG at twice the size
(() => {
  const R = window.RabbidLab;
  const { $ } = R;

  const SVG = 'http://www.w3.org/2000/svg';
  const LOOKS = [
    'fill',
    'stroke',
    'stroke-width',
    'stroke-dasharray',
    'opacity',
    'font-family',
    'font-size',
    'font-weight',
    'paint-order',
    'stroke-linejoin',
  ];
  const PAGE_ONLY = ['class', 'data-org-node', 'data-org-toggle', 'tabindex', 'id'];
  const LONGEST_SIDE = 8000; // browsers give up on much bigger pictures

  // the file has no style sheet, so every shape takes its colors along
  function keepLook(shape, copy) {
    const style = getComputedStyle(shape);
    for (const name of LOOKS) {
      const value = style.getPropertyValue(name);
      const isPaint = name === 'fill' || name === 'stroke';
      if (isPaint || (value !== 'none' && value !== 'normal')) {
        copy.setAttribute(name, value);
      }
    }
    for (const name of PAGE_ONLY) {
      copy.removeAttribute(name);
    }
  }

  function setAll(element, attributes) {
    for (const [name, value] of Object.entries(attributes)) {
      element.setAttribute(name, value);
    }
  }

  function drawingText(bounds) {
    const drawing = $('org-svg');
    const copy = drawing.cloneNode(true);
    const copies = [copy, ...copy.querySelectorAll('*')];
    [drawing, ...drawing.querySelectorAll('*')].forEach((shape, index) => keepLook(shape, copies[index]));

    const [x, y, width, height] = [bounds.x, bounds.y, bounds.width, bounds.height].map((side) => side.toFixed(0));
    copy.firstElementChild.removeAttribute('transform');
    setAll(copy, { xmlns: SVG, viewBox: `${x} ${y} ${width} ${height}`, width, height });
    const background = document.createElementNS(SVG, 'rect');
    setAll(background, { x, y, width, height, fill: getComputedStyle(document.body).getPropertyValue('--night').trim() });
    copy.prepend(background);
    return new XMLSerializer().serializeToString(copy);
  }

  function savePng(name, text, { width, height }) {
    const failed = () => R.toast('Could not create the image.', 'The SVG download is still available.', { tone: 'warn' });
    const image = new Image();
    image.onload = () => {
      const scale = Math.min(2, LONGEST_SIDE / Math.max(width, height));
      const canvas = document.createElement('canvas');
      canvas.width = Math.round(width * scale);
      canvas.height = Math.round(height * scale);
      const context = canvas.getContext('2d');
      context.scale(scale, scale);
      context.drawImage(image, 0, 0, width, height);
      canvas.toBlob((png) => (png ? R.saveFile(name, [png], 'image/png') : failed()), 'image/png');
    };
    image.onerror = failed;
    image.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(text)}`;
  }

  R.orgExport = (kind, scene, isByDepartment) => {
    if (!scene?.nodes.length) {
      return;
    }
    const name = `Org chart ${isByDepartment ? 'by department ' : ''}${R.ymd(new Date())}`;
    const bounds = R.orgLayout.boundsOf(scene);
    const text = drawingText(bounds);
    if (kind === 'svg') {
      R.saveFile(`${name}.svg`, [text], 'image/svg+xml');
    } else {
      savePng(`${name}.png`, text, bounds);
    }
  };
})();
