// a box with a list under it, the domain and the domain controller each have one
(() => {
  const { $, element, icon } = window.RabbidLabSignIn;
  const MOST = 200;

  function typedText(combo) {
    return combo.input.value.trim().toLowerCase();
  }

  // everything while a row is picked, or only what fits the half typed name
  function matchingRows(combo) {
    const rows = combo.rows();
    const text = typedText(combo);
    const isPicked = rows.some((row) => row.label.toLowerCase() === text);
    if (!combo.canType || isPicked || !text) {
      return rows.slice(0, MOST);
    }
    return rows.filter((row) => row.label.toLowerCase().includes(text)).slice(0, MOST);
  }

  function choose(combo, row) {
    combo.input.value = row.label;
    close(combo);
    combo.pick(row);
  }

  function option(combo, row, index) {
    const item = document.createElement('li');
    item.id = `${combo.list.id}-${index}`;
    item.setAttribute('role', 'option');
    item.setAttribute('aria-selected', String(row.label.toLowerCase() === typedText(combo)));
    item.classList.toggle('active', index === combo.active);
    // the first ten come in one after another, the rest with the tenth
    item.style.setProperty('--i', String(Math.min(index, 9)));

    item.append(element('b', row.label));
    if (row.note) {
      item.append(element('small', row.note, row.tone));
    }
    item.insertAdjacentHTML('beforeend', icon('check'));

    // a click is too late, the list closes when the box loses focus
    item.addEventListener('mousedown', (event) => {
      event.preventDefault();
      choose(combo, row);
    });
    return item;
  }

  // scrollIntoView would take the page along
  function scrollToActive({ list, active }, isOpening) {
    const item = list.children[active];
    if (!item) {
      return;
    }

    if (isOpening) {
      const before = item.previousElementSibling;
      list.scrollTop = before ? before.offsetTop - 4 : 0;
      return;
    }

    const bottom = item.offsetTop + item.offsetHeight;
    if (item.offsetTop < list.scrollTop) {
      list.scrollTop = item.offsetTop;
    } else if (bottom > list.scrollTop + list.clientHeight) {
      list.scrollTop = bottom - list.clientHeight;
    }
  }

  function draw(combo, isOpening) {
    // only a list that just opened comes in row by row, not on every arrow key
    if (!isOpening) {
      combo.list.classList.remove('fresh');
    }

    if (!combo.shown.length) {
      combo.list.replaceChildren(element('li', combo.empty(), 'empty'));
      return;
    }
    combo.list.replaceChildren(...combo.shown.map((row, index) => option(combo, row, index)));
    scrollToActive(combo, isOpening);
  }

  function open(combo) {
    clearTimeout(combo.closing);
    const text = typedText(combo);
    combo.shown = matchingRows(combo);
    combo.active = combo.shown.findIndex((row) => row.label.toLowerCase() === text);

    combo.list.classList.toggle('fresh', combo.list.hidden);
    // a hidden list can't be scrolled
    combo.list.hidden = false;
    combo.input.setAttribute('aria-expanded', 'true');
    draw(combo, true);
  }

  function close(combo) {
    combo.list.hidden = true;
    combo.input.setAttribute('aria-expanded', 'false');
  }

  function openIfClosed(combo) {
    if (combo.list.hidden) {
      open(combo);
    }
  }

  function move(combo, by) {
    openIfClosed(combo);
    combo.active = Math.max(0, Math.min(combo.shown.length - 1, combo.active + by));
    draw(combo, false);
  }

  function useKey(combo, event) {
    const by = { ArrowDown: 1, ArrowUp: -1 }[event.key];
    if (by) {
      event.preventDefault();
      move(combo, by);
      return;
    }

    if (event.key === 'Escape') {
      close(combo);
      return;
    }

    const row = combo.shown[combo.active];
    if (event.key === 'Enter' && !combo.list.hidden && row) {
      event.preventDefault();
      choose(combo, row);
    }
  }

  function toggle(combo) {
    if (!combo.list.hidden) {
      close(combo);
    } else if (document.activeElement === combo.input) {
      open(combo);
    } else {
      combo.input.focus();
    }
  }

  // rows() gives { label, note, tone }, pick(row) gets the one they took
  function makeCombo({ input, list, arrow, rows, empty, pick, canType }) {
    const combo = {
      input: $(input),
      list: $(list),
      rows,
      empty,
      pick,
      canType,
      shown: [],
      active: -1,
      closing: 0,
    };

    combo.input.addEventListener('focus', () => open(combo));
    combo.input.addEventListener('click', () => openIfClosed(combo));
    combo.input.addEventListener('input', () => open(combo));
    combo.input.addEventListener('keydown', (event) => useKey(combo, event));
    combo.input.addEventListener('blur', () => {
      combo.closing = setTimeout(() => close(combo), 120);
    });

    // the box keeps its focus, or the list closes under the click
    $(arrow).addEventListener('mousedown', (event) => event.preventDefault());
    $(arrow).addEventListener('click', () => toggle(combo));

    return {
      close: () => close(combo),
      refresh: () => {
        if (!combo.list.hidden) {
          open(combo);
        }
      },
    };
  }

  Object.assign(window.RabbidLabSignIn, { makeCombo });
})();
