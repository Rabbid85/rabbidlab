// The side panel every page shares: a row opens its details at the right while the page stays usable. The page that opened it last owns it.
(() => {
  const R = window.RabbidLab;
  const { $, esc, save, saved, svg, where } = R;
  const WIDTH = 'rabbidlab.panel.width2';
  const CONTROLS = 'button, a, input, select, label';

  // a line on top of what opens next, leading back to where it was opened from
  let nextBack = null;

  const panel = {
    el: $('side-panel'),
    body: $('dw-body'),
    owner: '',
    page: '',
    key: '',
    tucked: false,

    // key is the row it shows, so a click on that row again closes it
    open(owner, key = '') {
      if (!panel.shows(owner, key)) {
        drawBack(nextBack);
        nextBack = null;
      }
      panel.key = key;
      panel.owner = owner;
      [panel.page] = where();

      if (panel.tucked) {
        tuck(false);
      }
      if (!panel.el.open) {
        setWidth(saved(WIDTH));
        panel.el.show();
      }
    },

    close() {
      if (panel.el.open) {
        panel.el.close();
      }
    },

    is(owner) {
      return panel.el.open && panel.owner === owner;
    },

    shows(owner, key) {
      return panel.is(owner) && panel.key === key;
    },

    backTo(label, run) {
      nextBack = { label, run };
    },
  };

  function drawBack(back) {
    const line = $('dw-from');
    line.hidden = !back;
    line.lastElementChild.textContent = back?.label || '';
    line.onclick = back && (() => {
      panel.close();
      back.run();
    });
  }

  // tucked, only a strip with the name is left at the edge
  function tuck(isTucked) {
    panel.tucked = isTucked && panel.el.open;
    panel.el.classList.toggle('tucked', panel.tucked);

    const button = panel.el.querySelector('.dw-hide');
    const hint = panel.tucked ? 'Show panel' : 'Hide panel';
    button.dataset.tip = hint;
    button.setAttribute('aria-label', hint);
    panel.el.querySelector('.dw-tab').textContent = panel.tucked ? ($('dw-title')?.textContent || '').trim() : '';
    if (panel.tucked && panel.body.contains(document.activeElement)) {
      button.focus();
    }
  }

  panel.el.addEventListener('click', (event) => {
    if (event.target.closest('.dw-hide')) {
      tuck(!panel.tucked);
    } else if (panel.tucked) {
      tuck(false);
    } else if (event.target.closest('[data-dw-close]')) {
      panel.close();
    }
  });
  panel.el.addEventListener('close', () => {
    tuck(false);
    drawBack(null);
  });

  // a list redrawn under the pointer or a fast double click on a row can select the whole panel
  let isPressedOutside = false;

  function unselect() {
    const selection = getSelection();
    if (!selection.isCollapsed && selection.containsNode(panel.body, true)) {
      selection.removeAllRanges();
    }
  }

  document.addEventListener('pointerdown', (event) => {
    isPressedOutside = !panel.el.contains(event.target);
  }, true);
  document.addEventListener('pointerup', () => {
    if (isPressedOutside && panel.el.open) {
      setTimeout(unselect);
    }
  }, true);
  panel.el.addEventListener('toggle', () => {
    if (panel.el.open) {
      unselect();
    }
  });

  // a click on the row it shows tucks it, and the page never sees that click
  document.addEventListener('click', (event) => {
    const isOnRow = event.target.closest('.dw-on') && !event.target.closest(CONTROLS);
    if (!panel.el.open || panel.el.contains(event.target) || !isOnRow) {
      return;
    }
    event.stopPropagation();
    event.preventDefault();
    tuck(!panel.tucked);
  }, true);

  // the left edge makes it wider or narrower, a double click there puts it back
  function setWidth(width) {
    if (width) {
      panel.el.style.width = `${Math.round(Math.min(Math.max(width, 480), innerWidth - 240))}px`;
    } else {
      panel.el.style.width = '';
    }
  }

  function currentWidth() {
    return panel.el.getBoundingClientRect().width;
  }

  function keepWidth() {
    save(WIDTH, Math.round(currentWidth()));
  }

  function dragEdge(event) {
    if (event.button !== 0) {
      return;
    }

    event.preventDefault();
    edge.setPointerCapture(event.pointerId);
    document.body.classList.add('dw-sizing');
    const dragging = new AbortController();
    const { signal } = dragging;
    const finish = () => {
      dragging.abort();
      document.body.classList.remove('dw-sizing');
      keepWidth();
    };
    edge.addEventListener('pointermove', (move) => setWidth(innerWidth - move.clientX), { signal });
    edge.addEventListener('pointerup', finish, { signal });
    edge.addEventListener('pointercancel', finish, { signal });
  }

  const edge = panel.el.querySelector('.dw-grip');
  edge.addEventListener('pointerdown', dragEdge);
  edge.addEventListener('dblclick', () => {
    setWidth(0);
    save(WIDTH, null);
  });
  edge.addEventListener('keydown', (event) => {
    const step = { ArrowLeft: 40, ArrowRight: -40 }[event.key];
    if (step) {
      event.preventDefault();
      setWidth(currentWidth() + step);
      keepWidth();
    }
  });

  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !document.querySelector('dialog[open]:modal, :popover-open:not(.tipbox)')) {
      panel.close();
    }
  });
  document.addEventListener('rabbidlab:show', () => {
    if (where()[0] !== panel.page) {
      panel.close();
    }
  });

  const closeX = `<button type="button" class="icon dw-close" data-dw-close aria-label="Close">${svg('x')}</button>`;

  // with a reason it stands there greyed out and says why
  function editButton(attributes, reason = '') {
    const rest = reason ? `aria-disabled="true" data-tip="${esc(reason)}"` : attributes;
    return `<button type="button" class="primary dw-edit" ${rest}>${svg('edit')}<span>Edit</span></button>`;
  }

  Object.assign(R, { panel, closeX, editButton });
})();
