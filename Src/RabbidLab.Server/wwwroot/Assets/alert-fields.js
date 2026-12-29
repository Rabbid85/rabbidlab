// the boxes that set up an alert: how often, only when, severity and where it goes. In New alert and in an alert's side panel
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const { esc, svg, options } = R;

  const EXAMPLES = {
    hour: '0 to 23',
    day: 'Monday',
    seen: 'Started, Installed or Arrived',
    session: 'in or out',
    program: 'A program on the watch list',
  };
  const VALUE_HINTS = {
    oneof: 'Values, separated by commas',
    noneof: 'Values, separated by commas',
    between: 'Hours, such as 9-17',
  };
  const SUGGESTIONS = { group: 'ea-groups', program: 'ea-programs' };

  function select(field, name, choices, value) {
    return `<select data-ea-field="${field}" aria-label="${name}">${options(choices, value)}</select>`;
  }

  function numberBox(field, name, value, min, max) {
    return `
      <input class="ds-input" type="number" min="${min}" max="${max}" value="${value}" data-ea-field="${field}" aria-label="${name}">`;
  }

  // an address is as good as a computer here
  function canCount(event, by) {
    return event.fields.includes(by) || (by === 'computer' && event.fields.includes('address'));
  }

  function howOften(rule, event) {
    const isCounted = rule.times > 1;
    const buttons = `
      <div class="seg ea-oftenseg" role="group" aria-label="How often">
        <button type="button" data-ea-often="once" aria-pressed="${!isCounted}">Each time</button>
        <button type="button" data-ea-often="counted" aria-pressed="${isCounted}">More than once</button>
      </div>`;
    if (!isCounted) {
      return buttons;
    }

    const counted = Object.entries(A.COUNTED).filter(([by]) => !by || canCount(event, by));
    const per = Object.entries(A.PER).filter(([by]) => by === 'all' || canCount(event, by));
    return `${buttons}
      <p class="ea-often">
        At least ${numberBox('times', 'How many', rule.times, 2, 1000)}
        ${select('distinct', 'What to count', counted, rule.distinct || '')}
        in ${numberBox('minutes', 'Minutes', rule.minutes, 1, 1440)}
        minutes, for each ${select('per', 'Counted for each', per, rule.per)}
      </p>`;
  }

  const LIMITS = {
    computers: {
      name: 'Computers',
      about: 'The computers it watches.',
      choices: Object.entries(A.COMPUTERS),
    },
    after: {
      name: 'For more than',
      about: 'How long it lasts before it alerts.',
      choices: [5, 15, 30, 60].map((minutes) => [minutes, `${minutes} minutes`]),
    },
    percent: {
      name: 'When it is',
      about: 'How full it is before it alerts.',
      choices: [80, 90, 95].map((percent) => [percent, `${percent}% full`]),
    },
  };

  // [{ name, about, control }] for the limits this event has
  function limits(rule, event) {
    return Object.entries(LIMITS)
      .filter(([field]) => event.fixed.includes(field))
      .map(([field, { name, about, choices }]) => ({ name, about, control: select(field, name, choices, rule[field]) }));
  }

  function conditionRow({ field, op, value }, index, event) {
    const fields = event.fields.map((name) => [name, A.FIELDS[name] || name]);
    const comparisons = Object.entries(A.COMPARISONS).filter(([name]) => name !== 'between' || field === 'hour');
    const hint = VALUE_HINTS[op] || EXAMPLES[field] || 'Value';
    const suggestions = SUGGESTIONS[field] ? ` list="${SUGGESTIONS[field]}"` : '';
    return `
      <div class="ea-cond" data-ea-condition="${index}">
        <select data-ea-part="field" aria-label="Field">${options(fields, field)}</select>
        <select data-ea-part="op" aria-label="How to compare">${options(comparisons, op)}</select>
        <input class="ds-input" data-ea-part="value" value="${esc(value)}" placeholder="${esc(hint)}"${suggestions}
          autocomplete="off" spellcheck="false" aria-label="Value">
        <button type="button" class="icon" data-ea-remove data-tip="Remove" aria-label="Remove condition">${svg('x')}</button>
      </div>`;
  }

  function conditions(list, event) {
    const add = `<button type="button" class="small ea-cadd" data-ea-add>${svg('plus')}Add a condition</button>`;
    return `
      <div class="ea-clist">${list.map((condition, index) => conditionRow(condition, index, event)).join('')}</div>
      ${event.fields.length ? add : ''}`;
  }

  const areFilled = (list) => list.every((condition) => condition.value.trim());

  function severity(value) {
    const buttons = Object.entries(A.SEVERITIES).map(([name, [word]]) => `
      <button type="button" data-ea-severity="${name}" aria-pressed="${name === value}">${word}</button>`);
    return `<div class="seg" role="group" aria-label="Severity">${buttons.join('')}</div>`;
  }

  function workflow(rule, none, name) {
    const choices = A.data().workflows.map((flow) => [flow.id, name(flow)]);
    return select('workflow', 'Also run a workflow', [['', none], ...choices], rule.workflow || '');
  }

  const sendTo = '<div class="np" data-ea-send></div>';

  // the picker comes after, it needs the box on the page
  async function addPicker(root, { to, getSeverity, changed, isOpen }) {
    const host = root.querySelector('[data-ea-send]');
    if (!R.channels.list()) {
      await R.channels.load();
    }
    const always = () => ({
      ids: A.getsSeverity(getSeverity()),
      why: `gets every ${A.severityWord(getSeverity())} alert`,
    });
    R.channels.picker(host, { picked: to, changed, always });

    // the side panel moves new content into its scroller, which closes an open list
    if (isOpen) {
      setTimeout(() => host.querySelector('.np-menu')?.showPopover(), 0);
    }
  }

  // --- reading them back ---
  // what a changed box means for the alert, or null when it's not one of these
  function readChange(target) {
    const field = target.dataset.eaField;
    if (!field) {
      return null;
    }
    if (target.type === 'checkbox') {
      return { [field]: target.checked };
    }
    if (['times', 'minutes', 'after', 'percent'].includes(field)) {
      return { [field]: Math.max(1, Number(target.value) || 1) };
    }
    return { [field]: target.value };
  }

  function readClick(target, rule) {
    const severityButton = target.closest('[data-ea-severity]');
    if (severityButton) {
      return { severity: severityButton.dataset.eaSeverity };
    }

    const oftenButton = target.closest('[data-ea-often]');
    if (!oftenButton) {
      return null;
    }
    if (oftenButton.dataset.eaOften === 'once') {
      return { times: 1 };
    }
    if (rule.times > 1) {
      return {};
    }
    const { times, minutes, per, distinct } = A.eventOf(rule.event);
    return { times: Math.max(2, times), minutes: minutes || 10, per, distinct };
  }

  // changes the list in place. True when something changed
  function clickCondition(target, list, event) {
    if (target.closest('[data-ea-add]')) {
      list.push({ field: event.fields[0], op: 'is', value: '' });
      return true;
    }
    if (target.closest('[data-ea-remove]')) {
      list.splice(Number(target.closest('[data-ea-condition]').dataset.eaCondition), 1);
      return true;
    }
    return false;
  }

  function changeCondition(target, list) {
    const part = target.dataset.eaPart;
    if (!part) {
      return false;
    }
    const condition = list[target.closest('[data-ea-condition]').dataset.eaCondition];
    condition[part] = target.value;
    // only hours have a between
    if (condition.op === 'between' && condition.field !== 'hour') {
      condition.op = 'is';
    }
    return true;
  }

  A.fields = {
    howOften,
    limits,
    conditions,
    areFilled,
    severity,
    workflow,
    sendTo,
    addPicker,
    readChange,
    readClick,
    clickCondition,
    changeCondition,
  };
})();
