// the window you pick users, groups or computers in: everything in one list, a search box, and a tick on each
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, badge, count, say } = R;
  const dialog = $('gp-dialog');
  const find = $('gp-find');
  const list = $('gp-list');

  const ICONS = { user: 'user', group: 'users', computer: 'laptop' };
  const KIND_WORDS = { user: 'User', group: 'Group', computer: 'Computer' };

  let options = null; // what it was opened with
  let rows = [];
  let picked = new Set(); // DNs
  let findTimer = null;

  const isPicked = (row) => picked.has(row.dn);

  function shownRows() {
    const text = find.value.trim().toLowerCase();
    return rows.filter((row) => `${row.name} ${row.sub}`.toLowerCase().includes(text));
  }

  function rowHtml(row) {
    const kind = options.hasKinds ? KIND_WORDS[row.kind] : '';
    return `
      <label class="pk-row">
        <input type="checkbox" data-pk="${esc(row.dn)}"${isPicked(row) ? ' checked' : ''}>
        <span class="pic">${svg(ICONS[row.kind] || 'user')}</span>
        <span class="pk-text"><b>${esc(row.name)}</b>${row.sub ? `<small>${esc(row.sub)}</small>` : ''}</span>
        ${kind ? badge(kind, 'grey') : ''}
      </label>`;
  }

  function emptyWords() {
    const [, many] = options.nouns;
    if (!rows.length) {
      return { icon: 'users', title: options.none || `No ${many} available` };
    }
    return {
      icon: 'search',
      title: `No ${many} match “${find.value.trim()}”`,
      text: `Check the spelling, or clear the search to show all ${count(rows.length, ...options.nouns)}.`,
      isSearch: true,
    };
  }

  function emptyHtml() {
    const { icon, title, text, isSearch } = emptyWords();
    const bits = [0, 1, 2, 3, 4, 5].map((number) => `<i class="pk-bit b${number}"></i>`).join('');
    return `
      <div class="pk-empty">
        <div class="pk-art">
          <span class="big-ic ember">${svg(icon)}</span>
          <span class="pk-ghosts"><i></i><i></i><i></i></span>
          <span class="pk-glass">${bits}<span class="pk-lens">${svg(icon)}</span></span>
        </div>
        <b>${esc(title)}</b>
        ${text ? `<small>${esc(text)}</small>` : ''}
        ${isSearch ? '<button type="button" class="small" data-pk-clear>Clear search</button>' : ''}
      </div>`;
  }

  function drawCount() {
    $('gp-count').textContent = picked.size ? `${count(picked.size, ...options.nouns)} selected` : '';
    $('gp-save').disabled = !picked.size;
  }

  function draw() {
    const shown = shownRows();
    list.innerHTML = shown.length ? shown.map(rowHtml).join('') : emptyHtml();
    $('gp-all').hidden = Boolean(options.isSingle);
    $('gp-all').disabled = !shown.length;
    drawCount();
  }

  // rows is a promise. nouns is one and many. pick gets the rows that were ticked
  async function open(what) {
    options = { nouns: ['item', 'items'], ...what };
    rows = [];
    picked = new Set();

    $('gp-title').textContent = options.title;
    $('gp-lead').textContent = options.lead;
    $('gp-save').textContent = options.button;
    $('gp-all').hidden = true;
    find.value = '';
    say('gp-problem', '');
    drawCount();
    R.skeleton(list, 'rows', 6);
    dialog.showModal();
    find.focus();

    let answer = [];
    let problem = '';
    try {
      answer = await what.rows;
    } catch (error) {
      problem = error.message;
    }
    // closed and opened for something else while this was read
    if (options.rows !== what.rows) {
      return;
    }
    rows = answer;
    say('gp-problem', problem);
    R.skeleton(list, '');
    draw();
  }

  function tick(box) {
    if (options.isSingle) {
      picked.clear();
      for (const other of list.querySelectorAll('[data-pk]')) {
        other.checked = other === box && box.checked;
      }
    }
    if (box.checked) {
      picked.add(box.dataset.pk);
    } else {
      picked.delete(box.dataset.pk);
    }
    drawCount();
  }

  list.addEventListener('change', ({ target }) => {
    if (target.dataset.pk !== undefined) {
      tick(target);
    }
  });

  list.addEventListener('click', (event) => {
    if (event.target.closest('[data-pk-clear]')) {
      find.value = '';
      draw();
      find.focus();
    }
  });

  find.addEventListener('input', () => {
    clearTimeout(findTimer);
    findTimer = setTimeout(draw, 80);
  });

  $('gp-all').addEventListener('click', () => {
    for (const row of shownRows()) {
      picked.add(row.dn);
    }
    draw();
  });

  $('gp-cancel').addEventListener('click', () => dialog.close());
  $('gp-save').addEventListener('click', () => {
    dialog.close();
    options.pick(rows.filter(isPicked));
  });

  R.objectPicker = { open };
})();
