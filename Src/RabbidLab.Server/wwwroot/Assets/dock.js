// once a page's command bar scrolls away, a pill at the top keeps its view, Refresh and Add in reach
(() => {
  const { esc } = window.RabbidLab;

  const TOP_BAR = 52;
  const main = document.querySelector('.main');

  // a button of the bar this person can use
  function usable(id) {
    const button = document.getElementById(id);
    return button.hidden || button.classList.contains('cant') ? null : button;
  }

  const iconOf = (button) => button.querySelector('svg')?.outerHTML || '';
  const labelOf = (button) => esc(button.querySelector('span').textContent.trim());

  function iconButton(button) {
    return `
      <button type="button" class="dock-btn" data-for="${button.id}" aria-label="${labelOf(button)}" data-tip="${labelOf(button)}">
        ${iconOf(button)}
      </button>`;
  }

  function mainButton(button) {
    return `
      <button type="button" class="primary dock-main" data-for="${button.id}">
        ${iconOf(button)}
        <span>${labelOf(button)}</span>
      </button>`;
  }

  function pairHtml(button) {
    return `
      <div class="dock-pair">
        ${mainButton(button)}
        <button type="button" class="primary dock-arrow" aria-haspopup="menu" aria-expanded="false" aria-label="More options"
          data-tip="More options">
          <svg class="chev"><use href="#i-chevron-down"/></svg>
        </button>
      </div>`;
  }

  function menuLine(button) {
    return `<button type="button" class="am-link" role="menuitem" data-for="${button.id}">${iconOf(button)}${labelOf(button)}</button>`;
  }

  // data-dock="ln-view ln-refresh ln-add+ln-newgroup": the last one is the main button, what follows its + is in the menu beside it.
  // Without the right to add there is no main button
  function createDock(bar) {
    const ids = bar.dataset.dock.split(' ');
    const [mainId, ...moreIds] = ids.pop().split('+');

    const dock = document.createElement('div');
    dock.className = 'dock';
    dock.setAttribute('role', 'toolbar');
    dock.setAttribute('aria-label', `${bar.getAttribute('aria-label')} tools`);
    dock.hidden = true;

    const menu = document.createElement('div');
    menu.className = 'gear-menu dock-menu';
    menu.setAttribute('role', 'menu');
    menu.popover = 'auto';
    document.body.append(dock, menu);

    let drawn = '';

    function draw() {
      const buttons = ids.map(usable).filter(Boolean);
      const add = usable(mainId);
      const more = moreIds.map(usable).filter(Boolean);
      const html = [
        buttons.map(iconButton).join(''),
        add && (more.length ? pairHtml(add) : mainButton(add)),
      ].filter(Boolean).join('<i class="dock-sep"></i>');

      // the page redraws its bar now and then, an open menu hangs on the arrow
      if (html !== drawn) {
        drawn = html;
        dock.innerHTML = html;
        menu.innerHTML = `<div class="am-links">${more.map(menuLine).join('')}</div>`;
      }
    }

    function place() {
      const { left, width } = main.getBoundingClientRect();
      dock.style.left = `${left + width / 2}px`;
    }

    function update() {
      const isGone = bar.offsetParent !== null && bar.getBoundingClientRect().bottom < TOP_BAR;
      if (isGone && dock.hidden) {
        draw();
        place();
      }
      dock.hidden = !isGone;
    }

    function openMenu() {
      menu.togglePopover();
      if (menu.matches(':popover-open')) {
        const { bottom, right } = dock.querySelector('.dock-arrow').getBoundingClientRect();
        Object.assign(menu.style, {
          position: 'fixed',
          inset: 'auto',
          margin: '0',
          top: `${bottom + 8}px`,
          left: `${Math.max(8, right - menu.offsetWidth)}px`,
        });
      }
    }

    menu.addEventListener('toggle', (event) => {
      dock.querySelector('.dock-arrow')?.setAttribute('aria-expanded', String(event.newState === 'open'));
    });

    menu.addEventListener('click', (event) => {
      const button = event.target.closest('[data-for]');
      if (button) {
        menu.hidePopover();
        document.getElementById(button.dataset.for).click();
      }
    });

    dock.addEventListener('click', (event) => {
      if (event.target.closest('.dock-arrow')) {
        openMenu();
        return;
      }
      const button = event.target.closest('[data-for]');
      if (button) {
        document.getElementById(button.dataset.for).click();
      }
    });

    // another view was picked, or a button came or went
    new MutationObserver(() => {
      if (!dock.hidden) {
        draw();
      }
    }).observe(bar, { subtree: true, childList: true, characterData: true, attributeFilter: ['class', 'hidden'] });

    return { update, place };
  }

  const docks = [...document.querySelectorAll('.cmdbar[data-dock]')].map(createDock);
  let nextFrame = 0;

  function updateSoon() {
    nextFrame ||= requestAnimationFrame(() => {
      nextFrame = 0;
      docks.forEach((dock) => dock.update());
    });
  }

  document.addEventListener('scroll', updateSoon, { passive: true, capture: true });
  document.addEventListener('rabbidlab:show', updateSoon);
  window.addEventListener('hashchange', updateSoon);
  window.addEventListener('resize', () => docks.forEach((dock) => dock.place()));
})();
