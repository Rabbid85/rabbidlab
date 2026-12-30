// the Advanced filter window: conditions, all of them or any
(() => {
  const R = window.RabbidLab;
  const F = R.filter;
  const { $, esc, svg, options, sameText } = R;
  const { OPERATORS, NO_VALUE, fieldOf, valuesIn } = F;
  const rulesBox = $('flt-rules');
  let draft = null; // { fields, rows, noun, apply, join, rules }

  function newRule() {
    return { field: '', op: '', value: '' };
  }

  // everything the list has in that field, to suggest
  function choicesFor(field) {
    const values = draft.rows().flatMap((row) => valuesIn(field.get(row))).map(String);
    return [...new Set(values)].sort((a, b) => a.localeCompare(b));
  }

  function yesNoBox(index, value) {
    const chosen = value === undefined ? '' : String(!F.isNo(value));
    const ask = chosen ? '' : '<option value="" selected disabled>Select a value</option>';
    return `
      <select data-r-val="${index}" aria-label="Value">
        ${ask}
        ${options([['true', 'Yes'], ['false', 'No']], chosen)}
      </select>`;
  }

  function unitOf({ type, never }, op) {
    if (type === 'number') {
      return '';
    }
    if (type === 'until' || op !== 'olderThan') {
      return 'days';
    }
    return `days ago${never ? ', or never' : ''}`;
  }

  function numberBox(index, value = '', unit = '') {
    const limits = unit ? 'min="0" max="3650" ' : '';
    return `
      <span class="flt-num">
        ${R.stepper(`${limits}data-r-val="${index}" value="${esc(value)}" aria-label="Number"`)}
        ${unit ? `<span>${unit}</span>` : ''}
      </span>`;
  }

  function textBox(index, value = '') {
    return `
      <input type="text" data-r-val="${index}" value="${esc(value)}" aria-label="Value" placeholder="Text"
        autocomplete="off" spellcheck="false">`;
  }

  function pickedChip(index, value, place) {
    return `
      <span class="gchip">
        ${esc(value)}
        <button type="button" class="chip-x" data-r-unpick="${index}" data-r-place="${place}" aria-label="Remove ${esc(value)}">
          ${svg('x')}
        </button>
      </span>`;
  }

  // chips for what's picked, and a box to add more
  function pickBox(index, values, field) {
    const others = choicesFor(field).filter((choice) => !values.includes(choice));
    return `
      <span class="flt-tokens">
        ${values.map((value, place) => pickedChip(index, value, place)).join('')}
        <input type="text" list="flt-dl-${index}" data-r-pick="${index}" placeholder="${values.length ? 'Add another' : 'Type or select'}"
          autocomplete="off" spellcheck="false" aria-label="Add a value">
        <datalist id="flt-dl-${index}">${others.map((choice) => `<option value="${esc(choice)}">`).join('')}</datalist>
      </span>`;
  }

  function valueBox({ op, value }, field, index) {
    const values = valuesIn(value);
    if (field?.type === 'yes') {
      return yesNoBox(index, values[0]);
    }
    if (!field || NO_VALUE.includes(op)) {
      return '<span class="flt-none"></span>';
    }
    if (['days', 'until', 'number'].includes(field.type)) {
      return numberBox(index, values[0], unitOf(field, op));
    }
    return field.type === 'text' ? textBox(index, values[0]) : pickBox(index, values, field);
  }

  function ruleRow(rule, index) {
    const field = fieldOf(draft.fields, rule.field);
    const groups = draft.fields.map(([label, items]) => `
      <optgroup label="${esc(label)}">${options(items.map((item) => [item.key, item.label]), field?.key)}</optgroup>`);
    const operators = field ? options(OPERATORS[field.type], rule.op) : '<option value="" selected>Operator</option>';
    return `
      <div class="flt-row">
        <select data-r-field="${index}" aria-label="Field">
          ${field ? '' : '<option value="" selected disabled>Select a field</option>'}
          ${groups.join('')}
        </select>
        <select data-r-op="${index}" aria-label="Operator"${field ? '' : ' disabled'}>${operators}</select>
        <div class="flt-val">${valueBox(rule, field, index)}</div>
        <button type="button" class="at-more flt-x" data-r-del="${index}" data-tip="Remove" aria-label="Remove this condition">
          ${svg('x')}
        </button>
      </div>`;
  }

  function draw() {
    $('flt-join').value = draft.join;
    rulesBox.innerHTML = draft.rules.map(ruleRow).join('')
      || '<p class="muted flt-empty">No conditions. Add a condition to filter the list.</p>';
    drawCount();
  }

  function drawCount() {
    const rows = draft.rows();
    const matching = rows.filter(F.test(draft.fields, draft)).length;
    $('flt-count').textContent = `${matching.toLocaleString()} of ${rows.length.toLocaleString()} ${draft.noun} match`;
  }

  function focusOn(selector) {
    rulesBox.querySelector(selector)?.focus();
  }

  // now: the filter in use. apply gets the new one, or null
  F.open = ({ title, fields, rows, noun, now, apply }) => {
    draft = {
      fields,
      rows,
      noun,
      apply,
      join: now?.join || 'all',
      rules: now?.rules.length ? structuredClone(now.rules) : [newRule()],
    };
    $('flt-title').textContent = title;
    draw();
    $('flt-dialog').showModal();
    focusOn('[data-r-val], [data-r-pick], [data-r-field]');
  };

  function addValue(input) {
    const index = input.dataset.rPick;
    const rule = draft.rules[index];
    const values = valuesIn(rule.value);
    const value = input.value.trim();
    if (!value || values.some((other) => sameText(other, value))) {
      return;
    }

    rule.value = [...values, value];
    draw();
    focusOn(`[data-r-pick="${index}"]`);
  }

  rulesBox.addEventListener('change', ({ target }) => {
    const { rField, rOp, rVal, rPick } = target.dataset;
    if (rField) {
      const field = fieldOf(draft.fields, target.value);
      draft.rules[rField] = { field: field.key, op: OPERATORS[field.type][0][0], value: '' };
      draw();
    } else if (rOp) {
      draft.rules[rOp].op = target.value;
      draw();
    } else if (rVal && target.matches('select')) {
      draft.rules[rVal].value = target.value === 'true';
      target.querySelector('option[value=""]')?.remove();
      drawCount();
    } else if (rPick) {
      addValue(target);
    }
  });

  rulesBox.addEventListener('input', ({ target }) => {
    const { rVal, rPick } = target.dataset;
    if (rVal && target.matches('input')) {
      draft.rules[rVal].value = target.value;
      drawCount();
    }

    // picked from the suggestions
    if (rPick && [...target.list.options].some((option) => option.value === target.value)) {
      addValue(target);
    }
  });

  rulesBox.addEventListener('keydown', (event) => {
    if (event.key !== 'Enter' || event.target.matches('button')) {
      return;
    }

    event.preventDefault();
    if (event.target.dataset.rPick) {
      addValue(event.target);
    } else {
      $('flt-apply').click();
    }
  });

  rulesBox.addEventListener('click', (event) => {
    const { rDel, rUnpick, rPlace } = event.target.closest('button')?.dataset || {};
    if (rDel) {
      draft.rules.splice(rDel, 1);
      draw();
    } else if (rUnpick) {
      const rule = draft.rules[rUnpick];
      rule.value = valuesIn(rule.value).toSpliced(rPlace, 1);
      draw();
    }
  });

  $('flt-join').addEventListener('change', () => {
    draft.join = $('flt-join').value;
    drawCount();
  });

  $('flt-add').addEventListener('click', () => {
    draft.rules.push(newRule());
    draw();
    focusOn(`[data-r-field="${draft.rules.length - 1}"]`);
  });

  $('flt-clear').addEventListener('click', () => {
    draft.rules = [];
    draw();
  });

  $('flt-cancel').addEventListener('click', () => $('flt-dialog').close());

  $('flt-apply').addEventListener('click', () => {
    const filled = draft.rules.filter((rule) => F.count(draft.fields, { rules: [rule] }));
    $('flt-dialog').close();
    draft.apply(filled.length ? { join: draft.join, rules: filled } : null);
  });
})();
