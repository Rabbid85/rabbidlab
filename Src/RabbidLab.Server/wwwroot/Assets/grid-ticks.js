// ticks on the rows of a list. attr is the boxes' data name, gpoTick for data-gpo-tick
(() => {
  const R = window.RabbidLab;
  const { esc } = R;
  const lastTicked = new WeakMap(); // list -> the key ticked last, Shift goes on from there

  function dataName(attr) {
    return `data-${attr.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`)}`;
  }

  function boxesIn(table, attr) {
    return [...table.querySelectorAll(`[${dataName(attr)}]`)];
  }

  function tickBox(attributes, label) {
    return `<label class="tk"><input type="checkbox" ${attributes} aria-label="${esc(label)}"></label>`;
  }

  R.grid.tickColumn = (attr, nameOf = (row) => row.name || row.computer, keyOf = (row) => row.id) => ({
    w: 18,
    head: tickBox(`${dataName(attr)}-all`, 'Select all'),
    cell: (row) => tickBox(`${dataName(attr)}="${esc(keyOf(row))}" data-name="${esc(nameOf(row))}"`, `Select ${nameOf(row)}`),
  });

  // shows what is in picked, a Set of keys
  R.grid.ticks = (table, attr, picked) => {
    const boxes = boxesIn(table, attr);
    boxes.forEach((box) => {
      box.checked = picked.has(box.dataset[attr]);
      box.closest('.tr')?.classList.toggle('picked', box.checked);
    });

    const [all] = boxesIn(table, `${attr}All`);
    if (all) {
      const ticked = boxes.filter((box) => box.checked).length;
      all.checked = ticked > 0 && ticked === boxes.length;
      all.indeterminate = ticked > 0 && ticked < boxes.length;
    }
  };

  function boxesUpTo(box, boxes, attr, lastKey) {
    const place = boxes.indexOf(box);
    const last = boxes.findIndex((other) => other.dataset[attr] === lastKey);
    return last < 0 ? [box] : boxes.slice(Math.min(place, last), Math.max(place, last) + 1);
  }

  // null: not on a tick. false: on the label, the box gets a click of its own. true: picked changed
  R.grid.tick = (event, table, attr, picked) => {
    const box = event.target.closest('.tk')?.querySelector('input');
    if (!box) {
      return null;
    }
    if (event.target !== box) {
      return false;
    }

    const boxes = boxesIn(table, attr);
    const isAll = `${attr}All` in box.dataset;
    const changed = isAll ? boxes : boxesUpTo(box, boxes, attr, event.shiftKey ? lastTicked.get(table) : null);
    if (!isAll) {
      lastTicked.set(table, box.dataset[attr]);
    }

    for (const { dataset } of changed) {
      if (box.checked) {
        picked.add(dataset[attr]);
      } else {
        picked.delete(dataset[attr]);
      }
    }
    return true;
  };

  // a right-click opens the list's Actions menu at the pointer. On a ticked row it's for everything ticked, on any other just for that row
  // open gets the place for the menu and the keys it's for
  R.grid.rightClick = (table, attr, picked, open) => table.addEventListener('contextmenu', (event) => {
    const row = event.target.closest('.tr');
    const box = row?.querySelector(`[${dataName(attr)}]`);
    if (!box) {
      return;
    }

    event.preventDefault();
    const { [attr]: key, name } = box.dataset;
    const ticked = picked();
    const keys = ticked.has(key) ? ticked : new Set([key]);
    const title = keys.size === 1 ? name : `${keys.size.toLocaleString()} selected`;
    // from the keyboard there's no pointer
    const { left, bottom } = row.getBoundingClientRect();
    open({ x: event.clientX || left + 40, y: event.clientY || bottom, row, title }, keys);
  });

  // the Actions button over a list, with how many are ticked
  R.grid.actions = (button, number, tip) => {
    const counter = button.querySelector('.cnt');
    button.disabled = !number;
    button.dataset.tip = number ? '' : tip;
    counter.hidden = !number;
    counter.textContent = number.toLocaleString();
  };
})();
