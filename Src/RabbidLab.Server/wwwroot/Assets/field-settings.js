// Settings, Devices: making, changing and deleting the fields
(() => {
  const R = window.RabbidLab;
  const F = R.devices.fields;
  const { $, send, toast, sure, say, nameCell, ell, many, options } = R;

  const KINDS = {
    text: 'Text',
    number: 'Number',
    date: 'Date',
    list: 'List',
    yesno: 'Yes or no',
    link: 'Link',
    secret: 'Secret',
  };
  const NO_FIELDS = 'No fields yet. New field makes the first: an asset tag, a location, when the warranty ends.';

  const whereWord = (on) => (on === 'all' ? 'Every computer' : R.groups.name(on) || 'A deleted group');
  const filledInWord = (field) => many(F.filledIn(field));

  // --- the list ---
  const COLUMNS = [
    {
      key: 'name',
      label: 'Field',
      w: 220,
      fixed: true,
      get: (field) => field.name,
      cell: (field) => nameCell(field.kind === 'secret' ? 'lock' : 'tag', field.name),
    },
    {
      key: 'kind',
      label: 'Kind',
      w: 130,
      on: true,
      get: (field) => KINDS[field.kind],
    },
    {
      key: 'on',
      label: 'On',
      w: 150,
      on: true,
      get: (field) => whereWord(field.on),
    },
    {
      key: 'filled',
      label: 'Filled in',
      w: 130,
      on: true,
      get: F.filledIn,
      text: filledInWord,
      cell: (field) => ell(filledInWord(field)),
    },
  ];

  let fieldGrid = null;
  function grid() {
    fieldGrid ||= R.grid({
      el: $('fld-table'),
      key: 'fields',
      sort: { key: 'name', dir: 1 },
      headButton: false,
      cols: COLUMNS,
      row: (field) => ` data-fld-row="${R.esc(field.id)}" tabindex="0"`,
      empty: () => (F.isFailed() ? 'Could not load the fields.' : NO_FIELDS),
      loading: F.isLoading,
      redraw: drawList,
    });
    return fieldGrid;
  }

  function drawList() {
    if ($('fld-table').offsetParent === null) {
      return;
    }
    grid().draw(F.list());
    grid().tools($('fld-tools'), $('fld-rows'));
  }

  $('fld-new').addEventListener('click', () => openWindow(null));
  $('fld-table').addEventListener('click', (event) => {
    const id = event.target.closest('[data-fld-row]')?.dataset.fldRow;
    const field = F.list().find((f) => f.id === id);
    if (field) {
      openWindow(field);
    }
  });
  $('fld-table').addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && event.target.matches('[data-fld-row]')) {
      event.target.click();
    }
  });

  // groups too, the list and the window name them
  document.addEventListener('rabbidlab:fields', drawList);
  document.addEventListener('rabbidlab:groups', drawList);

  // --- the window ---
  let changing = null; // null while it's a new one

  const dialog = document.createElement('dialog');
  dialog.className = 'dialog fld-dialog';
  dialog.setAttribute('aria-labelledby', 'fld-title');
  dialog.innerHTML = `
    <h2 id="fld-title"></h2>
    <p class="dialog-lead" id="fld-lead"></p>
    <div class="form">
      <label for="fld-name">Name</label>
      <input id="fld-name" maxlength="40" autocomplete="off" placeholder="Asset tag">
      <label for="fld-kind">Kind</label>
      <select id="fld-kind">${options(Object.entries(KINDS))}</select>
      <label for="fld-on">On</label>
      <select id="fld-on"></select>
      <div class="fld-options" id="fld-options-row" hidden>
        <label for="fld-options">Choices</label>
        <textarea id="fld-options" rows="5" spellcheck="false" placeholder="One on each line"></textarea>
      </div>
    </div>
    <p class="hint" id="fld-note" hidden>
      Only roles with See secret fields can show its value, and each time is recorded in the activity log.
    </p>
    <p class="hint problem" id="fld-problem" role="alert" hidden></p>
    <div class="dialog-foot">
      <button type="button" class="danger" id="fld-delete" hidden>Delete field…</button>
      <span class="grow"></span>
      <button type="button" id="fld-cancel">Cancel</button>
      <button type="button" class="primary" id="fld-go"></button>
    </div>`;
  document.body.append(dialog);

  function drawWindow() {
    const kind = $('fld-kind').value;
    const needsChoices = kind === 'list' && !$('fld-options').value.trim();
    $('fld-options-row').hidden = kind !== 'list';
    $('fld-note').hidden = kind !== 'secret';
    $('fld-go').disabled = !$('fld-name').value.trim() || needsChoices;
  }

  function openWindow(field) {
    changing = field;

    $('fld-title').textContent = field ? field.name : 'New field';
    $('fld-lead').textContent = field
      ? `${KINDS[field.kind]}. A field's kind is chosen when it is made.`
      : 'It shows on every computer it is on, empty until it is filled in.';
    $('fld-name').value = field ? field.name : '';
    $('fld-kind').value = field ? field.kind : 'text';
    $('fld-kind').disabled = !!field;
    $('fld-on').innerHTML = options([['all', 'Every computer'], ...R.groups.options()], field ? field.on : 'all');
    $('fld-options').value = field?.options?.join('\n') || '';
    $('fld-go').textContent = field ? 'Save' : 'Create field';
    $('fld-delete').hidden = !field;
    say('fld-problem', '');

    drawWindow();
    dialog.showModal();
    $('fld-name').focus();
  }

  async function save() {
    const name = $('fld-name').value.trim();
    const on = $('fld-on').value;

    R.doing($('fld-go'), 'Saving');
    say('fld-problem', '');
    try {
      await send('/api/devices/fields', {
        id: changing?.id || null,
        name,
        kind: $('fld-kind').value,
        on,
        options: $('fld-options').value.split('\n'),
      });
      dialog.close();
      if (changing) {
        toast(`${name} was saved.`);
      } else {
        toast(`${name} was made.`, `It is on ${on === 'all' ? 'every computer' : whereWord(on)}, empty for now.`);
      }
      F.reload();
    } catch (error) {
      if (!error.cancelled) {
        say('fld-problem', error.message);
      }
    }
    R.doing($('fld-go'));
  }

  function askDelete(field) {
    const lead = F.filledIn(field) ? `Its value on ${filledInWord(field)} is deleted with it.` : 'No computer has a value for it.';
    sure(`Delete the field ${field.name}?`, lead, 'Delete', async () => {
      try {
        await send(`/api/devices/fields/${encodeURIComponent(field.id)}/delete`);
        toast(`${field.name} was deleted.`);
      } catch (error) {
        if (!error.cancelled) {
          toast(`Could not delete ${field.name}.`, error.message, { tone: 'warn' });
        }
      }
      F.reload();
    });
  }

  dialog.addEventListener('input', drawWindow);
  $('fld-cancel').addEventListener('click', () => dialog.close());
  $('fld-go').addEventListener('click', save);
  $('fld-delete').addEventListener('click', () => {
    dialog.close();
    askDelete(changing);
  });
})();
