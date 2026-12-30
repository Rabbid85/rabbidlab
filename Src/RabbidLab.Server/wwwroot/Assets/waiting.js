// the window for alerts, failed checks and new devices when Overview doesn't have its computers in the middle
(() => {
  const R = window.RabbidLab;
  const { $, panel } = R;
  const { lists, makeList } = R.waiting;

  const FEW = 10; // up to this many rows the window is only as tall as they are
  const OPENED_FROM_IT = ['fix-dialog', 'run-dialog'];

  const dialog = $('wait-dialog');
  const table = $('wait-table');

  // { id, ticked, from (the one it was opened from), scrollTop } while the window is open
  let open = null;

  const rows = makeList({
    table,
    filterBar: $('wait-fbar'),
    tools: $('wait-tools'),
    count: $('wait-rows'),
    button: $('wait-go'),
    store: 'rabbidlab.wait',
    which: () => open?.id,
    ticked: () => open.ticked,
    openOther: (id) => openList(id, open),
    openRow,
    emptied: draw,
  });

  function draw(isForced = false) {
    if (!open) {
      return;
    }
    if (rows.draw(isForced)) {
      $('wait-title').textContent = lists[open.id].title(rows.size());
    } else if (open.from) {
      goBack();
    } else {
      dialog.close();
    }
  }

  // rows that leave don't make it smaller
  function keepHeight() {
    dialog.style.height = '';
    if (rows.size() <= FEW) {
      dialog.style.height = `${dialog.offsetHeight}px`;
    }
  }

  function show(next, isNew) {
    open = next;
    const list = lists[open.id];
    const number = list.rows().length;
    if (!number) {
      open = null;
      if (dialog.open) {
        dialog.close();
      }
      return;
    }

    dialog.classList.toggle('few', number <= FEW);
    $('wait-sub').textContent = list.about;
    $('wait-page').firstElementChild.textContent = list.page[0];
    R.wayBack('wait-dialog', open.from && lists[open.from.id].noun, goBack);
    for (const id of OPENED_FROM_IT) {
      R.wayBack(id, list.noun, () => $(id).close());
    }

    if (!dialog.open) {
      dialog.showModal();
    }
    if (isNew) {
      rows.reset();
    }
    draw(true);
    keepHeight();
    table.scrollTop = open.scrollTop;
  }

  function openList(id, from = null) {
    if (from) {
      from.scrollTop = table.scrollTop;
    }
    show({ id, ticked: new Set(), from, scrollTop: 0 }, true);
  }

  function goBack() {
    show(open.from, false);
  }

  // the way back in the side panel opens the window again as it was
  function openRow(row) {
    const left = open;
    const list = lists[left.id];
    left.scrollTop = table.scrollTop;
    dialog.close();
    panel.backTo(`Back to ${list.noun}`, () => {
      if (R.where()[0] !== 'overview') {
        location.hash = '#overview';
      }
      show(left, false);
    });
    list.openRow(row);
  }

  $('wait-page').addEventListener('click', () => {
    const [, openPage] = lists[open.id].page;
    dialog.close();
    openPage();
  });
  $('wait-close').addEventListener('click', () => dialog.close());
  dialog.addEventListener('cancel', (event) => {
    if (event.target === dialog && open?.from) {
      event.preventDefault();
      goBack();
    }
  });
  dialog.addEventListener('close', () => {
    open = null;
    OPENED_FROM_IT.forEach((id) => R.wayBack(id));
  });
  addEventListener('resize', () => {
    if (open) {
      keepHeight();
    }
  });
  addEventListener('hashchange', () => {
    if (open && R.where()[0] !== 'overview') {
      dialog.close();
    }
  });

  Object.assign(R.waiting, {
    open: (id) => openList(id),
    draw: () => draw(),
    on: () => dialog.open,
  });
})();
