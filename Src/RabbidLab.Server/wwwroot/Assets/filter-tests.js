// filter conditions: what can be asked of a field, and the test for a row that comes out of it
(() => {
  const DAY = 86400000;
  const OPERATORS = {
    text: [
      ['contains', 'contains'],
      ['notContains', 'does not contain'],
      ['is', 'is'],
      ['isNot', 'is not'],
      ['starts', 'starts with'],
      ['ends', 'ends with'],
      ['empty', 'is empty'],
      ['set', 'is not empty'],
    ],
    choice: [['in', 'is any of'], ['notIn', 'is none of'], ['empty', 'is empty'], ['set', 'is not empty']],
    member: [['in', 'is any of'], ['notIn', 'is none of']],
    ou: [['under', 'is in or under'], ['in', 'is directly in']],
    days: [['olderThan', 'more than'], ['within', 'in the last'], ['empty', 'never'], ['set', 'is set']],
    until: [['next', 'in the next'], ['past', 'has passed'], ['empty', 'never'], ['set', 'is set']],
    number: [
      ['more', 'more than'],
      ['fewer', 'fewer than'],
      ['eq', 'exactly'],
      ['atLeast', 'at least'],
      ['atMost', 'at most'],
    ],
    yes: [['is', 'is'], ['isNot', 'is not']],
  };
  const NO_VALUE = ['empty', 'set', 'past'];

  function fieldOf(fields, key) {
    return fields.flatMap(([, items]) => items).find((field) => field.key === key);
  }

  // a saved condition has one value or a list
  function valuesIn(value) {
    return [value].flat().filter((one) => one != null && one !== '');
  }

  function lower(value) {
    return String(value ?? '').toLowerCase();
  }

  function isNo(value) {
    return String(value) === 'false';
  }

  // a blank is no number at all, not a zero
  function numberOf(value) {
    return value == null || value === '' ? NaN : Number(value);
  }

  function daysAgo(time) {
    return (Date.now() - new Date(time)) / DAY;
  }

  // every type gives a test for each of its operators. get reads the field from a row
  const TESTS = {
    text(get, [text]) {
      const wanted = lower(text);
      return {
        contains: (row) => lower(get(row)).includes(wanted),
        notContains: (row) => !lower(get(row)).includes(wanted),
        is: (row) => lower(get(row)) === wanted,
        isNot: (row) => lower(get(row)) !== wanted,
        starts: (row) => lower(get(row)).startsWith(wanted),
        ends: (row) => lower(get(row)).endsWith(wanted),
      };
    },

    choice(get, values) {
      const wanted = new Set(values.map(lower));
      return {
        in: (row) => wanted.has(lower(get(row))),
        notIn: (row) => !wanted.has(lower(get(row))),
      };
    },

    member(get, values) {
      const wanted = new Set(values.map(lower));
      const isIn = (row) => get(row).some((group) => wanted.has(lower(group)));
      return {
        in: isIn,
        notIn: (row) => !isIn(row),
      };
    },

    ou(get, values) {
      const wanted = values.map(lower);
      return {
        in: (row) => wanted.includes(lower(get(row))),
        under: (row) => wanted.some((ou) => `${lower(get(row))} / `.startsWith(`${ou} / `)),
      };
    },

    days(get, [days], { never }) {
      return {
        within: (row) => Boolean(get(row)) && daysAgo(get(row)) <= Number(days),
        olderThan: (row) => (get(row) ? daysAgo(get(row)) > Number(days) : Boolean(never)),
      };
    },

    until(get, [days]) {
      return {
        past: (row) => Boolean(get(row)) && daysAgo(get(row)) > 0,
        next: (row) => Boolean(get(row)) && daysAgo(get(row)) <= 0 && -daysAgo(get(row)) <= Number(days),
      };
    },

    number(get, [number]) {
      const wanted = Number(number);
      const numberIn = (row) => numberOf(get(row));
      return {
        more: (row) => numberIn(row) > wanted,
        fewer: (row) => numberIn(row) < wanted,
        eq: (row) => numberIn(row) === wanted,
        atLeast: (row) => numberIn(row) >= wanted,
        atMost: (row) => numberIn(row) <= wanted,
      };
    },

    yes(get, [value]) {
      const isWanted = (row) => Boolean(get(row)) !== isNo(value);
      return {
        is: isWanted,
        isNot: (row) => !isWanted(row),
      };
    },
  };

  function conditionTest(field, { op, value }) {
    const { get, type } = field;
    const tests = {
      empty: (row) => !get(row),
      set: (row) => Boolean(get(row)),
      ...TESTS[type](get, valuesIn(value), field),
    };
    return tests[op] || tests[OPERATORS[type][0][0]];
  }

  function allOf(tests) {
    return (row) => tests.every((isMatch) => isMatch(row));
  }

  // the ones that are filled in, each with its field
  function conditionsIn(fields, filter) {
    return (filter?.rules || [])
      .map((rule) => ({ ...rule, field: fieldOf(fields, rule.field) }))
      .filter(({ field, op, value }) => field && (NO_VALUE.includes(op) || valuesIn(value).length));
  }

  function count(fields, filter) {
    return conditionsIn(fields, filter).length;
  }

  function test(fields, filter) {
    const tests = conditionsIn(fields, filter).map((condition) => conditionTest(condition.field, condition));
    if (filter?.join === 'any' && tests.length) {
      return (row) => tests.some((isMatch) => isMatch(row));
    }
    return allOf(tests);
  }

  function conditionWords({ field, op, value }) {
    const operator = OPERATORS[field.type].find(([key]) => key === op)?.[1] || '';
    const values = valuesIn(value);
    const start = `${field.label} ${operator}`;
    if (field.type === 'yes') {
      return `${start} ${isNo(values[0]) ? 'no' : 'yes'}`;
    }
    if (NO_VALUE.includes(op)) {
      return start;
    }
    if (['days', 'until'].includes(field.type)) {
      return `${start} ${values[0]} days${op === 'olderThan' ? ' ago' : ''}`;
    }
    return `${start} ${values.join(', ')}`;
  }

  function words(fields, filter) {
    return conditionsIn(fields, filter).map(conditionWords).join(filter?.join === 'any' ? ' or ' : '; ');
  }

  window.RabbidLab.filter = {
    OPERATORS,
    NO_VALUE,
    fieldOf,
    valuesIn,
    isNo,
    conditionTest,
    conditionsIn,
    allOf,
    count,
    test,
    words,
  };
})();
