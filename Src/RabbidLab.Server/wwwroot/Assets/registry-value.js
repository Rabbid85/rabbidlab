// Tools, Registry: the types of value there are, and the window that changes one
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, svg } = R;

  const TYPES = {
    REG_SZ: 'String',
    REG_EXPAND_SZ: 'Expandable string',
    REG_DWORD: 'DWORD (32-bit)',
    REG_QWORD: 'QWORD (64-bit)',
    REG_MULTI_SZ: 'Multi-string',
    REG_BINARY: 'Binary',
  };
  const LARGEST = {
    REG_DWORD: ['DWORD', 2n ** 32n - 1n],
    REG_QWORD: ['QWORD', 2n ** 64n - 1n],
  };
  const LABELS = {
    REG_MULTI_SZ: 'Value data, one per line',
    REG_BINARY: 'Value data, in hexadecimal bytes',
  };

  const isNumber = (type) => type in LARGEST;

  // the way regedit shows it
  function dataText({ type, data }) {
    if (data === null) {
      return '(value not set)';
    }
    if (isNumber(type)) {
      const number = BigInt(data || '0');
      return `0x${number.toString(16).padStart(type === 'REG_DWORD' ? 8 : 16, '0')} (${number})`;
    }
    return type === 'REG_MULTI_SZ' ? data.replaceAll('\n', ' ') : data;
  }

  function boxHtml(type) {
    if (isNumber(type)) {
      return `
        <div class="reg-num">
          <input class="ds-input" id="reg-data" autocomplete="off" spellcheck="false">
          <div class="seg" role="group" aria-label="Base">
            <button type="button" data-base="16" aria-pressed="true">Hexadecimal</button>
            <button type="button" data-base="10" aria-pressed="false">Decimal</button>
          </div>
        </div>`;
    }
    if (type === 'REG_MULTI_SZ' || type === 'REG_BINARY') {
      return `<textarea class="ds-input reg-area" id="reg-data" rows="${type === 'REG_BINARY' ? 4 : 6}" spellcheck="false"></textarea>`;
    }
    return '<input class="ds-input" id="reg-data" autocomplete="off" spellcheck="false">';
  }

  // both give { data } or { problem }
  function readNumber(typed, type, base) {
    const digits = typed.replace(/^0x/i, '');
    const isRight = base === 16 ? /^[0-9a-f]{1,16}$/i : /^\d{1,20}$/;
    if (!isRight.test(digits)) {
      return { problem: `Type a whole number in ${base === 16 ? 'hexadecimal' : 'decimal'}.` };
    }

    const number = BigInt(base === 16 ? `0x${digits}` : digits);
    const [name, largest] = LARGEST[type];
    return number > largest ? { problem: `The largest ${name} is ${largest}.` } : { data: String(number) };
  }

  function readBytes(typed) {
    if (!/^([0-9a-f]{2}[\s,]*)*$/i.test(typed)) {
      return { problem: 'Type bytes in hexadecimal, such as 0a 1f 00.' };
    }
    const bytes = typed.toLowerCase().match(/[0-9a-f]{2}/g) || [];
    return { data: bytes.join(' ') };
  }

  // name is only for a new value. gives { name, data }, or null when cancelled
  function askValue({ title, lead, type, data, name = null, button }) {
    let base = 16;

    function readData() {
      const typed = $('reg-data').value;
      if (isNumber(type)) {
        return readNumber(typed.trim(), type, base);
      }
      return type === 'REG_BINARY' ? readBytes(typed.trim()) : { data: typed };
    }

    function changeBase(to) {
      const { data: number } = readData();
      base = to;
      if (number !== undefined) {
        $('reg-data').value = BigInt(number).toString(base);
      }
    }

    const nameField = `
      <div class="form-in">
        <label for="reg-name">Name</label>
        <input class="ds-input" id="reg-name" autocomplete="off" spellcheck="false" maxlength="255">
      </div>`;

    return T.ask({
      title,
      lead,
      button,
      look: 'reg-win',
      fields: `
        ${name === null ? '' : nameField}
        <div class="form-in">
          <label for="reg-data">${LABELS[type] || 'Value data'}</label>
          ${boxHtml(type)}
        </div>
        <p class="reg-keep">${svg('history')}The old value is kept in the activity log, and Undo in the toast puts it back.</p>
        <p class="hint problem" id="reg-problem" role="alert" hidden></p>`,
      ready: (dialog) => {
        $('reg-data').value = isNumber(type) ? BigInt(data || '0').toString(16) : data;
        if (name !== null) {
          $('reg-name').value = name;
        }
        dialog.addEventListener('click', (event) => {
          const chosen = event.target.closest('[data-base]');
          if (chosen) {
            changeBase(Number(chosen.dataset.base));
            R.press(dialog, 'base', base);
          }
        });
      },
      read: () => {
        const typedName = name === null ? null : $('reg-name').value.trim();
        const { data: typed, problem } = readData();
        const wrong = typedName === '' ? 'Type a name.' : problem;
        if (wrong) {
          R.say('reg-problem', wrong);
          return undefined;
        }
        return { name: typedName, data: typed };
      },
    });
  }

  T.registry = { TYPES, isNumber, dataText, askValue };
})();
