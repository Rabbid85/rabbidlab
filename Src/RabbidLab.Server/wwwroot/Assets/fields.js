// Fields on computers (Fields.cs): what a computer can't tell by itself, such as its asset tag or where it stands. The fields are made in Settings, Devices. A computer's values are on its Summary tab, changed where they are, and each field that is not secret is a column in Devices. Read when Devices or its settings open, and after a change here. Plugs into console.js through RabbidLab.devices.

(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, get, send, toast, sure, say, section, doing, day, muted } = R;
  const KINDS = [['text', 'Text', 'One line of text'], ['number', 'Number', 'Sorts as a number'], ['date', 'Date', 'Picked from a calendar'], ['list', 'List', 'One of the choices you give'],
    ['yesno', 'Yes or no', 'Yes, no or empty'], ['link', 'Link', 'An address that opens'], ['secret', 'Secret', 'Dots until Show']];
  const kindName = (k) => KINDS.find(([x]) => x === k)?.[1] || k;
  // The computers a field is on: every one, or the ones in a group and the groups inside it (groups.js).
  const onName = (o) => (o === 'all' ? 'Every computer' : R.groups?.name(o) || 'A deleted group');


  let data = null; // /api/devices/fields: { fields: [{ id, name, kind, on, options }], values: { clientId: { fieldId: value, or true for a secret that is filled in } } }
  const load = async () => { data = await get('/api/devices/fields'); };
  const again = async () => {
    await load().catch(() => {});
    D.draw();
    D.panelAgain();
    drawList();
  };
  const fieldsOn = (c) => (c.server || !c.approved ? [] : (data?.fields || []).filter((f) => f.on === 'all' || R.groups?.holds(f.on, c.group)));
  const valueOf = (c, f) => data?.values?.[c.id]?.[f.id] ?? '';
  // A value as it reads: a date as a day, yes or no as the word.
  const reads = (f, v) => (!v ? '' : f.kind === 'date' ? day(`${v}T12:00:00`) : f.kind === 'yesno' ? (v === 'yes' ? 'Yes' : 'No') : String(v));

  // --- On a computer: the Fields card on Summary. A value is words until it is selected, then a box; a list is a drop-down box; a secret is dots until Show ---
  let editing = ''; // computer|field whose value is a box now
  const shown = { key: '', value: '', timer: 0 }; // the secret being shown, for 30 seconds
  const hide = () => {
    clearTimeout(shown.timer);
    Object.assign(shown, { key: '', value: '' });
  };
  const value = (c, f) => {
    const v = valueOf(c, f);
    const key = `${c.id}|${f.id}`;
    const can = has('seats.fields') && D.reaches('seats.fields', c);
    const pen = can ? `<button type="button" class="icon fld-pen" data-fld-edit="${esc(f.id)}" data-tip="Change" aria-label="Change ${esc(f.name)}">${svg('edit')}</button>` : '';
    if (editing === key) {
      const type = f.kind === 'date' ? 'date' : f.kind === 'link' ? 'url' : 'text';
      return `<input class="fld-in" data-fld-in="${esc(f.id)}" type="${type}"${f.kind === 'number' ? ' inputmode="decimal"' : ''} value="${f.kind === 'secret' ? '' : esc(v)}" maxlength="200" autocomplete="off" spellcheck="false"`
        + ` aria-label="${esc(f.name)}"${f.kind === 'secret' ? ' placeholder="Type the new value"' : ''}>`;
    }
    if (f.kind === 'secret') {
      const see = has('seats.fields.secret') && D.reaches('seats.fields.secret', c);
      const clear = can ? `<button type="button" class="icon fld-pen" data-fld-clear="${esc(f.id)}" data-tip="Clear" aria-label="Clear ${esc(f.name)}">${svg('x')}</button>` : '';
      return !v ? muted('Empty') + pen : shown.key === key ? `<code class="fld-secret">${esc(shown.value)}</code><button type="button" class="small" data-fld-copy>${svg('copy')}Copy</button>${pen}${clear}`
        : `<span class="fld-dots" aria-label="Filled in">••••••••••••</span>${see ? `<button type="button" class="small" data-fld-show="${esc(f.id)}">${svg('eye')}Show</button>` : ''}${pen}${clear}`;
    }
    if (!can) return v ? (f.kind === 'link' ? `<a href="${esc(v)}" target="_blank" rel="noopener noreferrer">${esc(v)}</a>` : esc(reads(f, v))) : muted('Empty');
    if (f.kind === 'list' || f.kind === 'yesno') {
      const options = f.kind === 'yesno' ? [['yes', 'Yes'], ['no', 'No']] : [...new Set([...f.options, ...(v ? [v] : [])])].map((o) => [o, o]);
      return `<select class="fld-box" data-fld-set="${esc(f.id)}" aria-label="${esc(f.name)}"><option value="">Empty</option>${options.map(([k, t]) => `<option value="${esc(k)}"${k === v ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select>`;
    }
    return (v ? (f.kind === 'link' ? `<a href="${esc(v)}" target="_blank" rel="noopener noreferrer">${esc(v)}</a>` : `<span>${esc(reads(f, v))}</span>`) : muted('Empty')) + pen;
  };
  const card = (c) => {
    const list = fieldsOn(c);
    if (!list.length) return '';
    return section('Fields', `<div class="dw-facts fld-facts">${list.map((f) => `<div class="dw-fact"><span class="l">${f.kind === 'secret' ? svg('lock') : ''}${esc(f.name)}</span><span class="v fld-v">${value(c, f)}</span></div>`).join('')}</div>`);
  };
  // Under Details, over what groups.js adds.
  const cards = D.hooks.seatCards;
  D.hooks.seatCards = (c) => card(c) + (cards?.(c) || '');

  const open = () => D.computers().find((c) => R.panel.shows('seats', c.id));
  const save = async (c, f, typed) => {
    editing = '';
    // Nothing to save: the box turns back into words. A tick later, as the box may be losing its place because the panel is being drawn.
    const same = f.kind === 'secret' ? !String(typed).trim() && !!valueOf(c, f) : String(typed).trim() === String(valueOf(c, f)); // an empty box leaves a secret as it was: Clear takes it away
    if (same) setTimeout(() => D.panelAgain(), 0);
    else await put(c, f, typed);
  };
  const put = async (c, f, typed) => {
    try {
      await send(`/api/clients/${encodeURIComponent(c.id)}/fields`, { field: f.id, value: typed });
      if (shown.key === `${c.id}|${f.id}`) hide();
      toast(`${f.name} was saved.`, f.kind === 'secret' ? `${c.computer}: changed.` : `${c.computer}: ${reads(f, String(typed).trim()) || 'empty'}.`);
    } catch (err) {
      toast(`Could not save ${f.name}.`, err.message, { tone: 'warn' });
    }
    again();
  };
  R.panel.el.addEventListener('click', async (e) => {
    const c = open();
    if (!c) return;
    const on = (name) => e.target.closest(`[data-fld-${name}]`);
    const field = (id) => fieldsOn(c).find((f) => f.id === id);
    if (on('edit')) {
      editing = `${c.id}|${on('edit').dataset.fldEdit}`;
      D.panelAgain();
      setTimeout(() => R.panel.el.querySelector('[data-fld-in]')?.focus(), 0); // once the panel has put its parts in place: moving a box that has the keyboard takes it away again

    } else if (on('show')) {
      const f = field(on('show').dataset.fldShow);
      try {
        const got = await send(`/api/clients/${encodeURIComponent(c.id)}/fields/${encodeURIComponent(f.id)}/show`);
        hide();
        Object.assign(shown, { key: `${c.id}|${f.id}`, value: got.value, timer: setTimeout(() => { hide(); D.panelAgain(); }, 30000) });
        toast('It is shown for 30 seconds.', 'That you looked is in the activity log.');
      } catch (err) {
        toast(`Could not show ${f.name}.`, err.message, { tone: 'warn' });
      }
      D.panelAgain();
    } else if (on('clear')) {
      const f = field(on('clear').dataset.fldClear);
      sure(`Clear ${f.name} on ${c.computer}?`, 'Its value is deleted. It cannot be shown again afterwards.', 'Clear', () => put(c, f, ''));
    } else if (on('copy')) {
      try {
        await navigator.clipboard.writeText(shown.value);
        toast('Copied.');
      } catch {
        toast('Could not copy it.', 'Select the value and copy it.', { tone: 'warn' });
      }
    }
  });
  R.panel.el.addEventListener('change', (e) => {
    const box = e.target.closest('[data-fld-set]');
    const c = box && open();
    const f = c && fieldsOn(c).find((x) => x.id === box.dataset.fldSet);
    if (f) save(c, f, box.value);
  });
  R.panel.el.addEventListener('keydown', (e) => {
    const box = e.target.closest('[data-fld-in]');
    if (!box) return;
    if (e.key === 'Enter') box.blur();
    else if (e.key === 'Escape') {
      e.stopPropagation();
      editing = '';
      D.panelAgain();
    }
  });
  R.panel.el.addEventListener('focusout', (e) => {
    const box = e.target.closest('[data-fld-in]');
    const c = box && editing && open();
    const f = c && fieldsOn(c).find((x) => x.id === box.dataset.fldIn);
    if (f) save(c, f, box.value);
  });
  R.panel.el.addEventListener('close', () => { editing = ''; hide(); });

  // --- In Devices: a column for each field that is not secret, off until it is turned on under Columns ---
  D.hooks.fieldCols = () => (data?.fields || []).filter((f) => f.kind !== 'secret').map((f) => ({
    key: `field-${f.id}`, label: f.name, w: 150,
    get: (c) => (f.kind === 'number' ? (valueOf(c, f) === '' ? '' : Number(valueOf(c, f))) : valueOf(c, f)), text: (c) => reads(f, valueOf(c, f)),
    cell: (c) => (valueOf(c, f) ? `<span class="ell">${esc(reads(f, valueOf(c, f)))}</span>` : ''),
  }));

  // --- In Settings, Devices: the fields themselves ---
  const filled = (f) => Object.values(data?.values || {}).filter((v) => v[f.id]).length;
  let g = null;
  const grid = () => (g ||= R.grid({
    el: $('fld-table'), key: 'fields', sort: { key: 'name', dir: 1 }, headButton: false,
    cols: [
      { key: 'name', label: 'Field', w: 220, fixed: true, get: (f) => f.name, cell: (f) => `<div class="who"><span class="pic">${svg(f.kind === 'secret' ? 'lock' : 'tag')}</span><b class="ell">${esc(f.name)}</b></div>` },
      { key: 'kind', label: 'Kind', w: 130, on: true, get: (f) => kindName(f.kind) },
      { key: 'on', label: 'On', w: 150, on: true, get: (f) => onName(f.on) },
      { key: 'filled', label: 'Filled in', w: 130, on: true, get: filled, text: (f) => `${filled(f)} computers`, cell: (f) => `<span class="ell">${filled(f) === 1 ? '1 computer' : `${filled(f)} computers`}</span>` },
    ],
    row: (f) => ` data-fld-row="${esc(f.id)}" tabindex="0"`,
    empty: () => (data ? 'No fields yet. New field makes the first: an asset tag, a location, when the warranty ends.' : 'Could not load the fields.'), loading: () => !data,
    redraw: () => drawList(),
  }));
  function drawList() {
    if (!$('fld-table') || $('fld-table').offsetParent === null) return;
    grid().draw(data?.fields || []);
    grid().tools($('fld-tools'), $('fld-rows'));
  }

  // The window: a new field, or one to change. Its kind is chosen once.
  let dlg = null;
  let on = null; // the field being changed, or null for a new one
  const q = (id) => dlg.querySelector(`#fld-${id}`);
  const fit = () => {
    const kind = on ? on.kind : q('kind').value;
    q('options-row').hidden = kind !== 'list';
    q('note').hidden = kind !== 'secret';
    q('go').disabled = !q('name').value.trim() || (kind === 'list' && !q('options').value.trim());
  };
  const build = () => {
    dlg = document.createElement('dialog');
    dlg.className = 'dialog fld-dialog';
    dlg.setAttribute('aria-labelledby', 'fld-title');
    dlg.innerHTML = '<h2 id="fld-title"></h2><p class="dialog-lead" id="fld-lead"></p><div class="form">'
      + '<label for="fld-name">Name</label><input id="fld-name" maxlength="40" autocomplete="off" placeholder="Asset tag">'
      + `<label for="fld-kind">Kind</label><select id="fld-kind">${KINDS.map(([k, t]) => `<option value="${k}">${t}</option>`).join('')}</select>`
      + '<label for="fld-on">On</label><select id="fld-on"></select>'
      + '<div class="fld-options" id="fld-options-row" hidden><label for="fld-options">Choices</label><textarea id="fld-options" rows="5" spellcheck="false" placeholder="One on each line"></textarea></div></div>'
      + '<p class="hint" id="fld-note" hidden>Only roles with See secret fields can show its value, and each time is recorded in the activity log.</p><p class="hint problem" id="fld-problem" role="alert" hidden></p>'
      + '<div class="dialog-foot"><button type="button" class="danger" id="fld-delete" hidden>Delete field…</button><span class="grow"></span><button type="button" id="fld-cancel">Cancel</button><button type="button" class="primary" id="fld-go"></button></div>';
    document.body.append(dlg);
    dlg.addEventListener('input', fit);
    q('cancel').addEventListener('click', () => dlg.close());
    q('go').addEventListener('click', async () => {
      doing(q('go'), 'Saving');
      say('fld-problem', '');
      try {
        const name = q('name').value.trim();
        await send('/api/devices/fields', { id: on?.id || null, name, kind: on ? on.kind : q('kind').value, on: q('on').value, options: q('options').value.split('\n') });
        dlg.close();
        toast(on ? `${name} was saved.` : `${name} was made.`, on ? '' : `It is on ${q('on').value === 'all' ? 'every computer' : onName(q('on').value).toLowerCase()}, empty for now.`);
        again();
      } catch (err) {
        say('fld-problem', err.message);
      }
      doing(q('go'));
    });
    q('delete').addEventListener('click', () => {
      const f = on;
      const n = filled(f);
      dlg.close();
      sure(`Delete the field ${f.name}?`, n ? `Its value on ${n === 1 ? '1 computer' : `${n} computers`} is deleted with it.` : 'No computer has a value for it.', 'Delete', async () => {
        try {
          await send(`/api/devices/fields/${encodeURIComponent(f.id)}/delete`);
          toast(`${f.name} was deleted.`);
        } catch (err) {
          toast(`Could not delete ${f.name}.`, err.message, { tone: 'warn' });
        }
        again();
      });
    });
  };
  const edit = (f) => {
    if (!dlg) build();
    on = f;
    q('title').textContent = f ? f.name : 'New field';
    q('lead').textContent = f ? `${kindName(f.kind)}. A field's kind is chosen when it is made.` : 'It shows on every computer it is on, empty until it is filled in.';
    q('name').value = f?.name || '';
    q('kind').value = f?.kind || 'text';
    q('kind').disabled = !!f;
    q('on').innerHTML = `<option value="all">Every computer</option>${(R.groups?.list() || []).map((g) => `<option value="${esc(g.id)}">${g.parent ? '\u00a0\u00a0\u00a0' : ''}${esc(g.name)}</option>`).join('')}`;
    q('on').value = f?.on || 'all';
    q('options').value = (f?.options || []).join('\n');
    q('go').textContent = f ? 'Save' : 'Create field';
    q('delete').hidden = !f;
    say('fld-problem', '');
    fit();
    dlg.showModal();
    q('name').focus();
  };
  $('fld-new').addEventListener('click', () => edit(null));
  $('fld-table').addEventListener('click', (e) => {
    const f = (data?.fields || []).find((x) => x.id === e.target.closest('[data-fld-row]')?.dataset.fldRow);
    if (f) edit(f);
  });
  $('fld-table').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.matches('[data-fld-row]')) e.target.click(); });

  // Read when Devices or its settings open.
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, sub] = e.detail;
    if (has('seats.view') && (page === 'seats' || (page === 'settings' && sub === 'seats'))) again();
  });
})();
