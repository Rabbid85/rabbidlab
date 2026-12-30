// one to pick from a list: a drop-down's lines, names with a line under them, or groups with what's in them
(() => {
  const R = window.RabbidLab;
  const { esc, svg, picker } = R;
  const { box } = picker;
  const FIND_FROM = 9; // a shorter list doesn't need a find box

  function setExpanded(anchor, isOpen) {
    anchor.setAttribute('aria-expanded', String(isOpen));
  }

  // the arrow keys go round. from the find box, down is the first line and up the last
  function moveFocus(event, lines) {
    const step = { ArrowDown: 1, ArrowUp: -1 }[event.key];
    if (!step) {
      return;
    }

    event.preventDefault();
    const at = lines.indexOf(document.activeElement);
    const next = at < 0 && step < 0 ? -1 : at + step;
    lines.at(next % lines.length)?.focus();
  }

  function dropDownLine({ key, label, head, add, tick, on, off, tip }) {
    if (head) {
      return `<p class="xch-head">${esc(head)}</p>`;
    }
    if (add) {
      return `<button type="button" class="xch xch-add" data-choose="${esc(key)}">${svg('plus')}<span>${esc(add)}</span></button>`;
    }

    const isOn = Boolean(on);
    const role = tick ? `role="menuitemcheckbox" aria-checked="${isOn}" data-tick` : `role="option" aria-selected="${isOn}"`;
    const hint = tip ? ` data-tip="${esc(tip)}"` : '';
    return `
      <button type="button" class="xch" ${role} data-choose="${esc(key)}"${off ? ' disabled' : ''}${hint}>
        <span>${esc(label)}</span>
        ${svg('check')}
      </button>`;
  }

  // items() gives { key, label, on, tick, off, tip }, { head } or { key, add }. a tick keeps the list open
  picker.choose = (anchor, { key, items, pick }) => {
    if (!picker.canOpen(key)) {
      return;
    }

    const lines = () => [...box.querySelectorAll('.xch:not(:disabled)')];
    const draw = () => {
      box.innerHTML = items().map(dropDownLine).join('');
    };

    picker.show(anchor, {
      kind: 'xpick-choose',
      html: '',
      wide: true,
      handlers: {
        key,
        draw,
        shut: () => setExpanded(anchor, false),
        keydown: (event) => moveFocus(event, lines()),
        click: (event) => {
          const line = event.target.closest('[data-choose]');
          if (!line) {
            return;
          }

          const { choose, tick } = line.dataset;
          if (tick === undefined) {
            picker.close();
            pick(choose);
            return;
          }

          pick(choose);
          draw();
          box.querySelector(`[data-choose="${CSS.escape(choose)}"]`)?.focus();
        },
      },
    });

    setExpanded(anchor, true);
    (box.querySelector('.xch[aria-selected="true"]:not(:disabled)') || lines()[0])?.focus();
  };

  function namedLine({ key, name, sub, on }) {
    return `
      <button type="button" class="xfind-row" role="option" aria-selected="${Boolean(on)}" data-find="${esc(key)}">
        <span>
          <b>${esc(name)}</b>
          ${sub ? `<small>${esc(sub)}</small>` : ''}
        </span>
        ${on ? svg('check') : ''}
      </button>`;
  }

  function newLine({ key, add }) {
    return `<button type="button" class="xfind-row xfind-add" data-find="${esc(key)}">${svg('plus')}<b>${esc(add)}</b></button>`;
  }

  function none(text) {
    return `<p class="xpick-none">${esc(text)}</p>`;
  }

  // what a list with a find box does with clicks and keys. Enter in the box takes the first line found
  function finding(anchor, { key, draw, pick, lines, first }) {
    return {
      key,
      draw,
      input: draw,
      shut: () => setExpanded(anchor, false),
      click: (event) => {
        const line = event.target.closest('[data-find]');
        if (line) {
          picker.close();
          pick(line.dataset.find);
        }
      },
      keydown: (event) => {
        if (event.key === 'Enter' && event.target.matches('input')) {
          event.preventDefault();
          box.querySelector(first)?.click();
          return;
        }
        moveFocus(event, [...box.querySelectorAll(lines)]);
      },
    };
  }

  // items: { key, name, sub, on, of }, of is the heading it goes under. what says what they are, for the find box
  picker.find = (anchor, { key, top = [], items, what, none: noItems, pick }) => {
    if (!picker.canOpen(key)) {
      return;
    }

    function draw() {
      const text = (box.querySelector('input')?.value || '').trim().toLowerCase();
      const found = items.filter((item) => `${item.name} ${item.sub || ''}`.toLowerCase().includes(text));
      const lines = found.map((item, index) => {
        const isNewHeading = item.of && item.of !== found[index - 1]?.of;
        return (isNewHeading ? `<p class="xfind-of">${esc(item.of)}</p>` : '') + namedLine(item);
      });
      const empty = items.length || !noItems ? `No ${what} match.` : noItems;
      box.querySelector('.xfind-rows').innerHTML = lines.join('') || none(empty);
    }

    const newLines = `<div class="xfind-top">${top.map(newLine).join('')}</div>`;
    picker.show(anchor, {
      kind: 'xpick-find-one',
      right: true,
      html: `
        ${top.length ? newLines : ''}
        ${items.length >= FIND_FROM ? picker.findBox('xfind-box', 'Search', `Search ${what}`) : ''}
        <div class="xfind-rows" role="listbox"></div>`,
      handlers: finding(anchor, {
        key,
        draw,
        pick,
        lines: '.xfind-row',
        first: '.xfind-rows .xfind-row',
      }),
    });

    setExpanded(anchor, true);
    const chosen = box.querySelector('[aria-selected="true"]');
    (box.querySelector('input') || chosen || box.querySelector('.xfind-row'))?.focus();
    chosen?.scrollIntoView({ block: 'nearest' });
  };

  // groups at the left, what's in the open one at the right with the group itself on top. the find box looks in all of them
  // items: { key, name, sub, found, also, in, on }. found is the line under it while searching, also is searched but not shown
  picker.sides = (anchor, { key, hint, groups, itself, items, none: noItems, pick }) => {
    if (!picker.canOpen(key)) {
      return;
    }

    const isIn = (group) => (item) => item.in.includes(group.key);
    const withChosen = groups.find((group) => items.some((item) => item.on && isIn(group)(item)));
    let openGroup = groups.find((group) => group.on) || withChosen || groups[0];

    function groupButton(group, index) {
      return `
        <button type="button" class="xfind-row" data-side="${index}">
          <b>${esc(group.name)}</b>
          <small>${items.filter(isIn(group)).length.toLocaleString()}</small>
          ${svg('right')}
        </button>`;
    }

    function groupLines() {
      const lines = items.filter(isIn(openGroup)).map(namedLine);
      return `
        <div class="xfind-top">${namedLine({ ...openGroup, sub: itself })}</div>
        <div class="xfind-rows">${lines.join('') || none(noItems)}</div>`;
    }

    function foundLines(text) {
      const found = items.filter((item) => `${item.name}\n${item.also || ''}`.toLowerCase().includes(text));
      const lines = found.map((item) => namedLine({ ...item, sub: item.found }));
      return `<div class="xfind-rows">${lines.join('') || none('No matches.')}</div>`;
    }

    function draw() {
      const text = box.querySelector('input').value.trim().toLowerCase();
      box.querySelectorAll('[data-side]').forEach((button, index) => {
        button.setAttribute('aria-pressed', !text && groups[index] === openGroup);
      });
      box.querySelector('.xsides-items').innerHTML = text ? foundLines(text) : groupLines();
    }

    const handlers = finding(anchor, {
      key,
      draw,
      pick,
      lines: '.xsides-items .xfind-row',
      first: '.xsides-items .xfind-row',
    });
    const lineClicked = handlers.click;
    handlers.click = (event) => {
      const side = event.target.closest('[data-side]');
      if (!side) {
        lineClicked(event);
        return;
      }
      openGroup = groups[side.dataset.side];
      box.querySelector('input').value = '';
      draw();
    };

    // as tall as the room under the button or over it
    const { top, bottom } = anchor.getBoundingClientRect();
    box.style.setProperty('--room', `${Math.max(innerHeight - bottom, top) - 70}px`);
    picker.show(anchor, {
      kind: 'xpick-sides',
      right: true,
      html: `
        ${picker.findBox('xfind-box', hint)}
        <div class="xsides">
          <div class="xsides-groups">${groups.map(groupButton).join('')}</div>
          <div class="xsides-items" role="listbox"></div>
        </div>`,
      handlers,
    });

    setExpanded(anchor, true);
    box.querySelector('input').focus();
    box.querySelectorAll('[aria-pressed="true"], [aria-selected="true"]').forEach((line) => line.scrollIntoView({ block: 'nearest' }));
  };
})();
