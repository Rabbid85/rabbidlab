// a box that lists what matches while you type, to add things one at a time
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;

  const MOST_SHOWN = 8;
  const NO_MATCH = 9;

  const list = document.createElement('div');
  list.className = 'fadd-drop';
  list.id = 'fadd-drop';
  list.setAttribute('role', 'listbox');
  list.setAttribute('popover', 'manual');
  document.body.append(list);

  let opened = null; // { input, options, hits, marked }

  // --- what matches ---
  // the start of the name first, then the start of a word, then anywhere
  function rank(text, find) {
    const name = String(text || '').toLowerCase();
    if (name.startsWith(find)) {
      return 0;
    }
    if (name.split(/[\s.+_-]+/).some((word) => word.startsWith(find))) {
      return 1;
    }
    return name.includes(find) ? 2 : NO_MATCH;
  }

  function matching(items, typed) {
    const find = typed.toLowerCase();
    return items
      .map((item) => ({ item, place: Math.min(rank(item.name, find), rank(item.also, find) + 3) }))
      .filter((match) => match.place < NO_MATCH)
      .sort((a, b) => a.place - b.place || a.item.name.localeCompare(b.item.name))
      .map((match) => match.item);
  }

  // --- the list ---
  function close() {
    if (opened) {
      opened.input.setAttribute('aria-expanded', 'false');
      opened.input.closest('.fadd')?.classList.remove('open');
      opened = null;
      list.hidePopover();
    }
  }

  function place() {
    if (opened) {
      const box = opened.input.closest('.fadd').getBoundingClientRect();
      list.style.top = `${box.bottom - 1}px`;
      list.style.left = `${box.left}px`;
      list.style.width = `${Math.max(box.width, 420)}px`;
    }
  }

  function mark(index) {
    opened.marked = index;
    for (const button of list.querySelectorAll('[data-fadd]')) {
      button.classList.toggle('hi', Number(button.dataset.fadd) === index);
    }
  }

  function hitHtml(item, index) {
    return `
      <button type="button" class="fadd-hit" role="option" data-fadd="${index}"${item.off ? ' disabled' : ''}>
        ${svg(item.icon)}
        <b>${esc(item.name)}</b>
        <span>${esc(item.off || item.sub || '')}</span>
      </button>`;
  }

  const note = (text) => `<p class="fadd-note">${esc(text)}</p>`;

  function open(input, options) {
    const typed = input.value.trim();
    if (!typed) {
      close();
      return;
    }

    const found = matching(options.items(), typed);
    const hits = found.slice(0, MOST_SHOWN);
    const more = found.length - hits.length;
    list.innerHTML = `
      ${hits.map(hitHtml).join('') || note(options.none(typed))}
      ${more ? note(`${more} more. Keep typing to narrow the list.`) : ''}`;

    // nothing outside an open window can be clicked
    const host = input.closest('dialog') || document.body;
    if (list.parentNode !== host) {
      host.append(list);
    }

    opened = { input, options, hits };
    mark(hits.findIndex((item) => !item.off));
    input.setAttribute('aria-expanded', 'true');
    input.closest('.fadd').classList.add('open');
    place();
    list.showPopover();
  }

  // the next one up or down that can be added
  function step(by) {
    const { hits, marked } = opened;
    let index = marked;
    for (let tries = 0; tries < hits.length; tries += 1) {
      index = (index + by + hits.length) % hits.length;
      if (!hits[index].off) {
        mark(index);
        return;
      }
    }
  }

  function choose(item) {
    if (!item || item.off) {
      return;
    }
    const { input, options } = opened;
    const root = input.closest('[data-fadd-root]');
    const selector = input.dataset.faddSel;
    close();
    options.pick(item);

    // the page may have drawn the box again
    const box = root?.querySelector(selector) || input;
    box.value = '';
    box.focus();
  }

  const buttonOf = (event) => event.target.closest('[data-fadd]:not(:disabled)');

  // the box keeps the focus
  list.addEventListener('pointerdown', (event) => event.preventDefault());

  list.addEventListener('click', (event) => {
    const button = buttonOf(event);
    if (button) {
      choose(opened.hits[Number(button.dataset.fadd)]);
    }
  });

  list.addEventListener('pointermove', (event) => {
    const button = buttonOf(event);
    if (button) {
      mark(Number(button.dataset.fadd));
    }
  });

  addEventListener('resize', place);
  addEventListener('scroll', place, true);

  // --- the box ---
  function box(attributes, placeholder) {
    return `
      <label class="fadd">
        ${svg('search')}
        <input ${attributes} placeholder="${esc(placeholder)}" aria-label="${esc(placeholder)}" autocomplete="off" spellcheck="false"
          role="combobox" aria-autocomplete="list" aria-controls="fadd-drop" aria-expanded="false">
      </label>`;
  }

  function onKey(event) {
    switch (event.key) {
      case 'ArrowDown':
        step(1);
        break;
      case 'ArrowUp':
        step(-1);
        break;
      case 'Enter':
        choose(opened.hits[opened.marked]);
        break;
      case 'Escape':
        // the window it's in stays open
        event.stopPropagation();
        close();
        break;
      default:
        return;
    }
    event.preventDefault();
  }

  // makes the boxes under root work. options: { items, pick, none }, an item is { id, icon, name, sub, also, off }
  function on(root, selector, options) {
    root.dataset.faddRoot = '';

    function openFor(event) {
      if (event.target.matches(selector)) {
        event.target.dataset.faddSel = selector;
        open(event.target, options);
      }
    }

    root.addEventListener('input', openFor);
    root.addEventListener('focusin', openFor);
    root.addEventListener('focusout', (event) => {
      if (opened?.input === event.target) {
        close();
      }
    });
    root.addEventListener('keydown', (event) => {
      if (opened?.input === event.target && event.target.matches(selector)) {
        onKey(event);
      }
    });
  }

  R.findadd = { box, on, shut: close };
})();
