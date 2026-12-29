// A reload shows the top bar, the sidebar and grey boxes where the page was, right away. The first visit in a tab gets the loading screen
(() => {
  const KEY = 'rabbidlab.reload';
  // nobody waits longer than this for a page that never comes, then it's the loading screen
  const TOO_LONG = 4000;
  const MOST_BOXES = 400;
  const LOOKS = ['rail-small', 'layout-wide', 'hide-name', 'is-dev', 'has-alarm'];
  const { body } = document;
  const boxArea = document.getElementById('reload-boxes');
  let isForgotten = false;

  // drawn after sign-in is checked, so their room is kept
  const topRight = ['needs', 'account'].map((id) => document.getElementById(id));

  // no names in here, the next person at this tab could see them
  const barParts = () => document.querySelectorAll('.rail > *, .rail small, .top-links > *, #top-version, #top-updates-text, #rail-collapse-text');

  function readSaved() {
    try {
      // these two get the opening screen
      const isFresh = sessionStorage.getItem('rabbidlab.signedin') || sessionStorage.getItem('rabbidlab.updated');
      return isFresh ? null : JSON.parse(sessionStorage.getItem(KEY));
    } catch {
      return null;
    }
  }

  // --- on the way out ---
  function hasText(element) {
    return [...element.childNodes].some((node) => node.nodeType === Node.TEXT_NODE && node.data.trim());
  }

  // a wide button is a list row, that one is drawn by what's in it
  function isSolid(element) {
    const isRow = element?.matches('button') && element.offsetWidth > 260 && element.childElementCount > 1;
    return Boolean(element?.matches('input, select, textarea, button, svg, img, canvas')) && !isRow;
  }

  // a paragraph is as wide as the page, its words aren't
  function textArea(element) {
    const range = document.createRange();
    range.selectNodeContents(element);
    const area = range.getBoundingClientRect();
    return new DOMRect(area.left, area.top + 2, area.width, area.height - 4);
  }

  function boxOf(element, area) {
    if (isSolid(element)) {
      return ['part', area];
    }
    if (hasText(element)) {
      return ['part', textArea(element)];
    }
    const isCard = area.width > 120 && area.height > 40 && parseFloat(getComputedStyle(element).borderTopWidth) > 0;
    return isCard ? ['card', area] : null;
  }

  function boxesIn(root, scrolled) {
    const boxes = [];
    for (const element of root.querySelectorAll('*')) {
      const whole = element.getBoundingClientRect();
      const isSeen = whole.width > 6 && whole.height > 6 && whole.top + scrolled < innerHeight
        && !isSolid(element.parentElement.closest('svg, button, select'))
        && element.checkVisibility({ visibilityProperty: true });
      const box = isSeen && boxOf(element, whole);
      if (box) {
        const [kind, area] = box;
        boxes.push([kind, ...[area.left, area.top + scrolled, area.width, area.height].map(Math.round)]);
      }
      if (boxes.length === MOST_BOXES) {
        break;
      }
    }
    return boxes;
  }

  function save() {
    if (isForgotten || body.classList.contains('booting')) {
      return;
    }
    const bar = [...barParts()].map((part) => ({
      hidden: part.hidden,
      classes: part.className,
      current: part.getAttribute('aria-current'),
      text: part.children.length ? null : part.textContent,
    }));
    const main = document.querySelector('.main');
    const page = main.querySelector('.page:not([hidden])');
    const boxes = [
      ...topRight.flatMap((part) => boxesIn(part, 0)),
      ...boxesIn(page, main.scrollTop),
    ];
    try {
      const room = topRight.map((part) => part.offsetWidth);
      sessionStorage.setItem(KEY, JSON.stringify({ looks: body.className, bar, boxes, room }));
    } catch {
      // full or private, then it's the loading screen
    }
  }

  // --- on the way in ---
  function drawBar(bar) {
    const parts = [...barParts()];
    if (parts.length !== bar.length) {
      return false;
    }
    parts.forEach((part, i) => {
      part.hidden = bar[i].hidden;
      part.className = bar[i].classes;
      if (bar[i].current) {
        part.setAttribute('aria-current', bar[i].current);
      }
      if (bar[i].text !== null) {
        part.textContent = bar[i].text;
      }
    });
    return true;
  }

  function drawBoxes(boxes) {
    boxArea.append(...boxes.map(([kind, left, top, width, height]) => {
      const box = document.createElement('i');
      box.className = kind === 'card' ? 'card' : 'sk';
      Object.assign(box.style, { left: `${left}px`, top: `${top}px`, width: `${width}px`, height: `${height}px` });
      return box;
    }));
  }

  const saved = readSaved();
  if (saved && drawBar(saved.bar)) {
    drawBoxes(saved.boxes);
    topRight.forEach((part, i) => {
      part.hidden = !saved.room[i];
      part.style.width = `${saved.room[i]}px`;
    });
    for (const look of LOOKS) {
      body.classList.toggle(look, saved.looks.split(' ').includes(look));
    }
    // red row and all, or everything jumps down when it comes back
    document.getElementById('alarm').hidden = !body.classList.contains('has-alarm');
    body.classList.add('reloading');
    setTimeout(() => body.classList.remove('reloading'), TOO_LONG);
  }

  addEventListener('pagehide', save);

  window.RabbidLabReload = {
    done: () => {
      body.classList.remove('reloading');
      boxArea.remove();
      for (const part of topRight) {
        part.style.width = '';
      }
    },
    // signed out, or someone else's view
    forget: () => {
      isForgotten = true;
      sessionStorage.removeItem(KEY);
    },
  };
})();
