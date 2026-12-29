// Devices, fields: things a computer can't tell by itself, like its asset tag. Filled in on its Summary tab, made in Settings, Devices
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, has, get, send, toast, sure, section, day, muted, ell, panel, options } = R;

  const SHOW_SECRET_FOR = 30000;

  let data = null; // { fields, values: { computer id: { field id: value } } }, a filled in secret is just true
  let isFailed = false;
  const fields = () => data?.fields || [];
  const valueOf = (computer, field) => data.values[computer.id]?.[field.id] ?? '';

  async function reload() {
    try {
      data = await get('/api/devices/fields');
      isFailed = false;
    } catch {
      isFailed = true;
    }
    D.draw();
    D.panelAgain();
    document.dispatchEvent(new CustomEvent('rabbidlab:fields'));
  }

  function fieldsOf(computer) {
    if (computer.server || !computer.approved) {
      return [];
    }
    return fields().filter((field) => field.on === 'all' || R.groups.holds(field.on, computer.group));
  }

  function valueText(field, value) {
    if (value && field.kind === 'date') {
      return day(`${value}T12:00:00`); // noon, so no time zone moves it a day
    }
    if (value && field.kind === 'yesno') {
      return value === 'yes' ? 'Yes' : 'No';
    }
    return String(value);
  }

  // --- the Fields card on a computer's Summary tab ---
  let editing = ''; // computer|field, that one is a text box now
  let secret = { key: '', value: '', timer: 0 }; // the one being shown

  const keyOf = (computer, field) => `${computer.id}|${field.id}`;
  const canChange = (computer) => has('seats.fields') && D.reaches('seats.fields', computer);
  const canSeeSecrets = (computer) => has('seats.fields.secret') && D.reaches('seats.fields.secret', computer);

  function hideSecret() {
    clearTimeout(secret.timer);
    secret = { key: '', value: '', timer: 0 };
  }

  function iconButton(action, icon, label, field) {
    return `
      <button type="button" class="icon fld-pen" data-fld-${action}="${esc(field.id)}" data-tip="${label}"
        aria-label="${label} ${esc(field.name)}">${svg(icon)}</button>`;
  }

  function boxHtml(field, value) {
    const isSecret = field.kind === 'secret';
    const type = { date: 'date', link: 'url' }[field.kind] || 'text';
    return `
      <input class="fld-in" data-fld-in="${esc(field.id)}" type="${type}" aria-label="${esc(field.name)}"
        ${field.kind === 'number' ? 'inputmode="decimal"' : ''}
        ${isSecret ? 'placeholder="Type the new value"' : ''}
        value="${isSecret ? '' : esc(value)}"
        maxlength="200" autocomplete="off" spellcheck="false">`;
  }

  function secretHtml(computer, field) {
    const change = canChange(computer) ? iconButton('edit', 'edit', 'Change', field) : '';
    if (!valueOf(computer, field)) {
      return muted('Empty') + change;
    }

    const clear = canChange(computer) ? iconButton('clear', 'x', 'Clear', field) : '';
    if (secret.key === keyOf(computer, field)) {
      return `
        <code class="fld-secret">${esc(secret.value)}</code>
        <button type="button" class="small" data-fld-copy>${svg('copy')}Copy</button>
        ${change}
        ${clear}`;
    }

    const show = `<button type="button" class="small" data-fld-show="${esc(field.id)}">${svg('eye')}Show</button>`;
    return `
      <span class="fld-dots" aria-label="Filled in">••••••••••••</span>
      ${canSeeSecrets(computer) ? show : ''}
      ${change}
      ${clear}`;
  }

  function listHtml(field, value) {
    let choices = [['yes', 'Yes'], ['no', 'No']];
    if (field.kind === 'list') {
      // a choice taken off the list since stays on the computers that have it
      const names = new Set([...field.options, value].filter(Boolean));
      choices = [...names].map((name) => [name, name]);
    }
    return `
      <select class="fld-box" data-fld-set="${esc(field.id)}" aria-label="${esc(field.name)}">
        ${options([['', 'Empty'], ...choices], value)}
      </select>`;
  }

  function plainHtml(field, value) {
    if (!value) {
      return muted('Empty');
    }
    return field.kind === 'link'
      ? `<a class="golink" href="${esc(value)}" target="_blank" rel="noopener noreferrer">${esc(value)}</a>`
      : `<span>${esc(valueText(field, value))}</span>`;
  }

  function valueHtml(computer, field) {
    const value = valueOf(computer, field);
    if (editing === keyOf(computer, field)) {
      return boxHtml(field, value);
    }
    if (field.kind === 'secret') {
      return secretHtml(computer, field);
    }
    if (!canChange(computer)) {
      return plainHtml(field, value);
    }
    if (field.kind === 'list' || field.kind === 'yesno') {
      return listHtml(field, value);
    }
    return plainHtml(field, value) + iconButton('edit', 'edit', 'Change', field);
  }

  function rowHtml(computer, field) {
    return `
      <div class="dw-fact">
        <span class="l">${field.kind === 'secret' ? svg('lock') : ''}${esc(field.name)}</span>
        <span class="v fld-v">${valueHtml(computer, field)}</span>
      </div>`;
  }

  D.addCard((computer) => {
    const rows = fieldsOf(computer).map((field) => rowHtml(computer, field));
    return rows.length ? section('Fields', `<div class="dw-facts fld-facts">${rows.join('')}</div>`) : '';
  });

  // --- changing a value ---
  async function sendValue(computer, field, value) {
    try {
      await send(`/api/clients/${encodeURIComponent(computer.id)}/fields`, { field: field.id, value });
      if (secret.key === keyOf(computer, field)) {
        hideSecret();
      }
      const now = field.kind === 'secret' ? 'changed' : valueText(field, value) || 'empty';
      toast(`${field.name} was saved.`, `${computer.computer}: ${now}.`);
    } catch (error) {
      if (!error.cancelled) {
        toast(`Could not save ${field.name}.`, error.message, { tone: 'warn' });
      }
    }
    reload();
  }

  function save(computer, field, typed) {
    const value = typed.trim();
    editing = '';

    // an empty box leaves a secret alone, Clear is what empties it
    const isSame = field.kind === 'secret' ? !value : value === String(valueOf(computer, field));
    if (isSame) {
      setTimeout(D.panelAgain, 0); // we can be in the middle of a redraw here
      return;
    }
    sendValue(computer, field, value);
  }

  function edit(computer, field) {
    editing = keyOf(computer, field);
    D.panelAgain();
    // the panel moves its parts around right after a redraw, and that drops the focus
    setTimeout(() => panel.el.querySelector('[data-fld-in]')?.focus(), 0);
  }

  async function showSecret(computer, field) {
    try {
      const path = `/api/clients/${encodeURIComponent(computer.id)}/fields/${encodeURIComponent(field.id)}/show`;
      const { value } = await send(path);
      hideSecret();
      const timer = setTimeout(() => {
        hideSecret();
        D.panelAgain();
      }, SHOW_SECRET_FOR);
      secret = { key: keyOf(computer, field), value, timer };
      toast('It is shown for 30 seconds.', 'That you looked is in the activity log.');
    } catch (error) {
      if (!error.cancelled) {
        toast(`Could not show ${field.name}.`, error.message, { tone: 'warn' });
      }
    }
    D.panelAgain();
  }

  async function copySecret() {
    try {
      await navigator.clipboard.writeText(secret.value);
      toast('Copied.');
    } catch {
      toast('Could not copy it.', 'Select the value and copy it.', { tone: 'warn' });
    }
  }

  function askClear(computer, field) {
    const lead = 'Its value is deleted. It cannot be shown again afterwards.';
    sure(`Clear ${field.name} on ${computer.computer}?`, lead, 'Clear', () => sendValue(computer, field, ''));
  }

  // the computer in the panel, and the field with this id on it
  function findField(id) {
    const computer = D.computerInPanel();
    const field = computer && fieldsOf(computer).find((f) => f.id === id);
    return field ? { computer, field } : null;
  }

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-fld-edit], [data-fld-show], [data-fld-clear], [data-fld-copy]');
    if (!button) {
      return;
    }
    if ('fldCopy' in button.dataset) {
      copySecret();
      return;
    }

    const { fldEdit, fldShow, fldClear } = button.dataset;
    const found = findField(fldEdit || fldShow || fldClear);
    if (!found) {
      return;
    }
    if (fldEdit) {
      edit(found.computer, found.field);
    } else if (fldShow) {
      showSecret(found.computer, found.field);
    } else {
      askClear(found.computer, found.field);
    }
  });

  panel.el.addEventListener('change', (event) => {
    const list = event.target.closest('[data-fld-set]');
    const found = list && findField(list.dataset.fldSet);
    if (found) {
      save(found.computer, found.field, list.value);
    }
  });

  panel.el.addEventListener('keydown', (event) => {
    const box = event.target.closest('[data-fld-in]');
    if (!box) {
      return;
    }
    if (event.key === 'Enter') {
      box.blur();
    } else if (event.key === 'Escape') {
      event.stopPropagation();
      editing = '';
      D.panelAgain();
    }
  });

  panel.el.addEventListener('focusout', (event) => {
    const box = event.target.closest('[data-fld-in]');
    const found = box && editing && findField(box.dataset.fldIn);
    if (found) {
      save(found.computer, found.field, box.value);
    }
  });

  panel.el.addEventListener('close', () => {
    editing = '';
    hideSecret();
  });

  // --- a column in Devices for each field that isn't secret ---
  function sortValue(field, value) {
    return field.kind === 'number' && value !== '' ? Number(value) : value;
  }

  D.hooks.fieldCols = () => fields().filter((field) => field.kind !== 'secret').map((field) => ({
    key: `field-${field.id}`,
    label: field.name,
    w: 150,
    get: (computer) => sortValue(field, valueOf(computer, field)),
    text: (computer) => valueText(field, valueOf(computer, field)),
    cell: (computer) => {
      const value = valueOf(computer, field);
      return value ? ell(valueText(field, value)) : '';
    },
  }));

  D.fields = {
    list: fields,
    filledIn: (field) => Object.values(data.values).filter((values) => values[field.id]).length,
    isLoading: () => !data && !isFailed,
    isFailed: () => !data && isFailed,
    reload,
  };

  document.addEventListener('rabbidlab:show', (event) => {
    const [page, tab] = event.detail;
    if (has('seats.view') && (page === 'seats' || (page === 'settings' && tab === 'seats'))) {
      reload();
    }
  });
})();
