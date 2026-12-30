// Ctrl+K: one window that finds pages, people, computers, links and things to do
(() => {
  const R = window.RabbidLab;
  const S = R.search;
  const { $, esc, svg } = R;
  const layer = $('search');
  const input = $('search-q');
  const list = $('search-list');
  const preview = $('search-prev');
  let isOpen = false;
  let items = [];
  let at = 0; // the highlighted one
  let sideAt = -1; // the same in the preview, -1 while the keys are in the list
  let actions = [];
  let previewed = '';

  function keyCap(text) {
    return `<kbd class="kbd">${esc(text)}</kbd>`;
  }

  // the longest word that was typed, in what it matched
  function marked(label, text) {
    const [word] = S.wordsOf(text).sort((a, b) => b.length - a.length);
    const start = word ? label.toLowerCase().indexOf(word) : -1;
    if (start < 0) {
      return esc(label);
    }

    const end = start + word.length;
    return `${esc(label.slice(0, start))}<mark>${esc(label.slice(start, end))}</mark>${esc(label.slice(end))}`;
  }

  function itemRow(item, index, text) {
    const isNewGroup = item.group !== items[index - 1]?.group;
    const hint = item.group === 'Recent' ? S.kindOf(item.go) : item.hint;
    return `
      ${isNewGroup ? `<p class="srch-g">${esc(item.group)}</p>` : ''}
      <div class="srch-it" data-si="${index}" role="option" id="srch-${index}">
        <span class="pic small">${svg(item.icon)}</span>
        <span class="srch-l">${marked(item.label, text)}</span>
        <span class="srch-h">${esc(hint || '')}</span>
        <span class="srch-keys">${item.letter ? keyCap('G') + keyCap(item.letter.toUpperCase()) : ''}</span>
      </div>`;
  }

  function nothingFound(text) {
    return `<p class="srch-none">No results for <b>${esc(text)}</b>. Try a name, a computer, an address or a page.</p>`;
  }

  function draw() {
    if (!isOpen) {
      return;
    }

    const text = input.value.trim();
    const highlighted = at ? items[at]?.ref : '';
    S.askDirectory(text.toLowerCase(), draw);
    items = S.itemsFor(text);
    // when more comes in, the same one stays highlighted
    at = highlighted ? Math.max(0, items.findIndex((item) => item.ref === highlighted)) : 0;

    const isAsking = Boolean(text) && S.isAsking(text.toLowerCase());
    const rows = items.map((item, index) => itemRow(item, index, text)).join('');
    const waiting = isAsking ? '<p class="srch-wait">Searching Active Directory…</p>' : '';
    list.innerHTML = (rows || (isAsking ? '' : nothingFound(text))) + waiting;
    highlight();
  }

  function highlight() {
    list.querySelectorAll('[data-si]').forEach((row, index) => {
      row.classList.toggle('on', index === at);
      row.setAttribute('aria-selected', String(index === at));
    });

    const row = $(`srch-${at}`);
    if (row) {
      row.scrollIntoView({ block: 'nearest' });
      input.setAttribute('aria-activedescendant', row.id);
    }
    drawPreview();
  }

  function actionRow({ label, icon }, index) {
    return `
      <div class="srch-do" data-sp="${index}">
        ${svg(icon)}
        <span>${esc(label)}</span>
        <span class="srch-ent">${keyCap('Enter')}</span>
      </div>`;
  }

  function previewHtml({ item, kind, facts, rows, more }) {
    const factList = `<dl class="srch-facts">${facts.map(([name, value]) => `<dt>${esc(name)}</dt><dd>${esc(value)}</dd>`).join('')}</dl>`;
    const moreButton = `
      <button type="button" class="small srch-more" data-sp="${rows.length}">Actions${svg('chevron-down', 'chev')}</button>`;
    return `
      <div class="srch-ph">
        <span class="pic">${svg(item.icon)}</span>
        <div>
          <b>${esc(item.label)}</b>
          <small>${esc(kind)}</small>
        </div>
      </div>
      ${facts.length ? factList : ''}
      <div class="srch-dos">
        <div class="srch-doh">
          <p>What you can do</p>
          ${more ? moreButton : ''}
        </div>
        ${rows.map(actionRow).join('')}
      </div>`;
  }

  function drawPreview() {
    if (!items.length) {
      preview.innerHTML = '';
      previewed = '';
      actions = [];
      sideAt = -1;
      return;
    }

    const shown = S.preview(items[at]);
    const html = previewHtml(shown);
    const isSame = previewed === items[at].ref + html;
    actions = [...shown.rows.map((row) => row.run), shown.more].filter(Boolean);
    if (!isSame) {
      preview.innerHTML = html;
      previewed = items[at].ref + html;
      sideAt = -1;
    }
    highlightAction();
  }

  // Enter runs the first one while the keys are still in the list, so that one says so
  function highlightAction() {
    preview.querySelectorAll('[data-sp]').forEach((row) => {
      const index = Number(row.dataset.sp);
      row.classList.toggle('on', index === sideAt);
      row.classList.toggle('ent', index === Math.max(0, sideAt));
    });
    preview.querySelector('[data-sp].on')?.scrollIntoView({ block: 'nearest' });
  }

  function open() {
    if (!R.me()) {
      return;
    }
    isOpen = true;
    layer.hidden = false;
    input.value = '';
    at = 0;
    S.forgetDirectory();
    S.readMore(draw);
    draw();
    input.focus();
  }

  function close() {
    isOpen = false;
    layer.hidden = true;
    input.blur();
  }

  function openItem(index) {
    const item = items[index];
    if (item) {
      close();
      S.remember(item);
      S.open(item.go);
    }
  }

  function runAction(index) {
    const run = actions[index];
    close();
    S.remember(items[at]);
    run();
  }

  // up and down go round, in the list or in the preview once the right arrow went there
  function moveHighlight(step) {
    const isInPreview = sideAt >= 0;
    const total = isInPreview ? actions.length : items.length;
    if (!total) {
      return;
    }

    if (isInPreview) {
      sideAt = (sideAt + step + total) % total;
      highlightAction();
    } else {
      at = (at + step + total) % total;
      highlight();
    }
  }

  function setInPreview(isIn) {
    sideAt = isIn ? 0 : -1;
    highlightAction();
  }

  function useHighlighted() {
    if (sideAt >= 0) {
      runAction(sideAt);
    } else {
      openItem(at);
    }
  }

  function keyInSearch(event) {
    const canGoRight = sideAt < 0 && actions.length > 0 && Boolean(preview.offsetParent)
      && input.selectionStart === input.value.length;
    const keys = {
      ArrowDown: () => moveHighlight(1),
      ArrowUp: () => moveHighlight(-1),
      ArrowRight: canGoRight && (() => setInPreview(true)),
      ArrowLeft: sideAt >= 0 && (() => setInPreview(false)),
      Enter: useHighlighted,
      Escape: close,
      Tab: () => {}, // focus stays in the box
    };
    const press = keys[event.key];
    if (!press) {
      return;
    }

    event.preventDefault();
    if (event.key === 'Escape') {
      event.stopPropagation(); // the side panel closes on it too
    }
    press();
  }

  window.addEventListener('keydown', (event) => {
    const isShortcut = (event.ctrlKey || event.metaKey) && !event.altKey && !event.shiftKey && event.key?.toLowerCase() === 'k';
    const isBlocked = !R.me() || document.querySelector('dialog[open]:modal');
    if (isShortcut && !isBlocked) {
      event.preventDefault();
      (isOpen ? close : open)();
      return;
    }
    if (isOpen && !isShortcut) {
      keyInSearch(event);
      return;
    }

    const isTyping = event.target instanceof Element
      && event.target.closest('input, textarea, select, [contenteditable="true"], [contenteditable=""]');
    if (isTyping || isBlocked || event.ctrlKey || event.metaKey || event.altKey || S.letterPressed(event)) {
      return;
    }
    if (event.key === '/') {
      event.preventDefault();
      open();
    }
  }, true);

  input.addEventListener('input', () => {
    at = 0;
    draw();
  });

  list.addEventListener('click', (event) => {
    const row = event.target.closest('[data-si]');
    if (row) {
      openItem(Number(row.dataset.si));
    }
  });

  list.addEventListener('mousemove', (event) => {
    const index = Number(event.target.closest('[data-si]')?.dataset.si ?? at);
    if (index !== at) {
      at = index;
      highlight();
    }
  });

  preview.addEventListener('click', (event) => {
    const row = event.target.closest('[data-sp]');
    if (row) {
      runAction(Number(row.dataset.sp));
    }
  });

  preview.addEventListener('mousemove', (event) => {
    const index = Number(event.target.closest('[data-sp]')?.dataset.sp ?? sideAt);
    if (index !== sideAt) {
      sideAt = index;
      highlightAction();
    }
  });

  layer.querySelector('[data-search-shut]').addEventListener('click', close);
  $('top-search').addEventListener('click', open);

  S.keyCap = keyCap;
})();
