// the search box in a filter bar: any column, or one column with tests that fit what's in it
(() => {
  const R = window.RabbidLab;
  const F = R.filter;
  const { OPERATORS, fieldOf } = F;
  const TESTS = {
    any: [['contains', 'contains'], ['notContains', 'does not contain'], ['is', 'is'], ['starts', 'starts with']],
    text: OPERATORS.text,
    number: [
      ['more', 'more than'],
      ['fewer', 'less than'],
      ['eq', 'exactly'],
      ['atLeast', 'at least'],
      ['atMost', 'at most'],
    ],
    days: [['within', 'in the last'], ['olderThan', 'more than'], ['empty', 'never'], ['set', 'is set']],
    until: OPERATORS.until,
    yes: [['yes', 'is yes'], ['no', 'is no']],
  };
  const NOTHING_TO_TYPE = [...F.NO_VALUE, 'yes', 'no'];
  const UNITS = { within: ' days', olderThan: ' days ago', next: ' days' };
  const ENOUGH = 200; // rows to look at to know what a column holds

  // milliseconds, 0 when it isn't one. a job that never runs again has a number no date can be
  function timeIn(value) {
    if (typeof value === 'number') {
      return value > 1e11 ? value : 0;
    }
    return /^\d{4}-\d\d-\d\dT/.test(value) ? Date.parse(value) || 0 : 0;
  }

  function kindOfValue(value) {
    if (typeof value === 'boolean') {
      return 'yes';
    }
    if (value === 0) {
      return 'zero';
    }

    const time = timeIn(value);
    if (time) {
      return time > Date.now() ? 'future' : 'past';
    }
    return Number.isFinite(value) ? 'number' : 'text';
  }

  // a 0 is a count of none, or a date that never was
  function kindOfColumn(column, rows) {
    const seen = { yes: 0, zero: 0, future: 0, past: 0, number: 0, text: 0 };
    let total = 0;
    for (const row of rows) {
      const value = column.get(row);
      if (value == null || value === '') {
        continue;
      }
      seen[kindOfValue(value)] += 1;
      total += 1;
      if (total === ENOUGH) {
        break;
      }
    }

    const times = seen.future + seen.past;
    if (!total) {
      return '';
    }
    if (seen.yes === total) {
      return 'yes';
    }
    if (times && times + seen.zero === total) {
      return seen.future > times / 2 ? 'until' : 'days';
    }
    return seen.number + seen.zero === total ? 'number' : 'text';
  }

  // the page's own type for that column, or else what its values look like
  function kindOf(bar, column) {
    if (!column) {
      return 'any';
    }

    const type = fieldOf(bar.fields(), column.key)?.type;
    if (type) {
      return TESTS[type] ? type : 'text';
    }

    // an empty list says nothing, so it stays what it was
    const { kinds } = bar.state();
    kinds[column.key] = kindOfColumn(column, bar.rows()) || kinds[column.key] || 'text';
    return kinds[column.key];
  }

  function fittingTest(kind, op) {
    return TESTS[kind].some(([key]) => key === op) ? op : TESTS[kind][0][0];
  }

  // what the box asks for right now
  function searchOf(bar) {
    const state = bar.state();
    const column = bar.columnOf(state.col);
    const kind = kindOf(bar, column);
    const op = fittingTest(kind, state.op);
    const text = state.text.trim();
    const hasInput = !NOTHING_TO_TYPE.includes(op);
    return {
      column,
      kind,
      op,
      text,
      hasInput,
      isOn: !hasInput || Boolean(text),
    };
  }

  function anyColumnTest(bar, op, text) {
    const { find } = bar.options;
    const grid = bar.grid();
    const columns = grid.cols();
    const isNot = op === 'notContains';
    const isMatch = F.conditionTest({ type: 'text', get: (value) => value }, { op: isNot ? 'contains' : op, value: text });

    return (row) => {
      const isFound = find ? find(row).some(isMatch) : columns.some((column) => isMatch(grid.text(column, row)));
      return isFound !== isNot;
    };
  }

  function searchTest(bar, { column, kind, op, text }) {
    if (kind === 'any') {
      return anyColumnTest(bar, op, text);
    }
    if (kind === 'yes') {
      return (row) => Boolean(column.get(row)) === (op === 'yes');
    }

    const { text: textIn } = bar.grid();
    const get = kind === 'text' ? (row) => textIn(column, row) : column.get;
    const never = fieldOf(bar.fields(), column.key)?.never;
    return F.conditionTest({ type: kind, get, never }, { op, value: text });
  }

  function searchWords({ column, kind, op, text, hasInput }) {
    const [, test] = TESTS[kind].find(([key]) => key === op);
    const start = `${column?.label || 'Any column'} ${test}`;
    if (!hasInput) {
      return start;
    }
    return ['any', 'text'].includes(kind) ? `${start} "${text}"` : `${start} ${text}${UNITS[op] || ''}`;
  }

  Object.assign(F, {
    SEARCH_TESTS: TESTS,
    searchOf,
    searchTest,
    searchWords,
  });
})();
