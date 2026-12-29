// Devices, the window that adds or changes a watched program
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, toast, say, oops, options } = R;

  const MAX_WAYS = 12;
  const dialog = $('wp-dialog');

  // the installer carries this file, so an example can't be one of the texts the preset list looks for
  const WAYS = {
    name: {
      example: 'mimikatz*.exe',
      about: 'The name of the file on the computer, with * and ?. A copy under another name does not match.',
    },
    inside: {
      example: 'mimikatz*',
      about: 'The original name, internal name or product name in the file\'s properties, with * and ?. A renamed copy still matches.',
    },
    publisher: {
      example: 'AnyDesk Software GmbH',
      about: 'Who signed the file, or the company in its properties, with * and ?.',
    },
    text: {
      example: 'kerberos::golden',
      about: 'Text anywhere inside a program file (.exe, .dll, .sys), 6 characters or more. '
        + 'A renamed copy with its properties removed still matches.',
    },
    hash: {
      example: '64 characters, 0 to 9 and A to F',
      about: 'The SHA-256 of one exact file. Any change to the file gives another hash.',
    },
    cmd: {
      example: 'privilege::debug',
      about: 'Text in the command line the program is started with, whatever the file is called.',
    },
    product: {
      example: 'AnyDesk*',
      about: 'Its name under Installed apps, with * and ?. Seen when it is installed.',
    },
  };

  const CHECKBOXES = ['start', 'install', 'arrive', 'end', 'block'];
  const NEW_PROGRAM = {
    name: '',
    matches: [{ by: 'inside', value: '' }],
    start: true,
    install: true,
    arrive: true,
    end: false,
    block: false,
  };

  let editing = null; // its id, nothing for a new one
  let matches = [];

  function matchHtml(match, index) {
    const choices = Object.keys(WAYS).map((way) => [way, D.watch.matchName(way)]);
    const disabled = matches.length === 1 ? ' disabled' : '';

    return `
      <div class="wp-way">
        <select data-wp-by="${index}" aria-label="Match by">${options(choices, match.by)}</select>
        <input data-wp-val="${index}" value="${esc(match.value)}" maxlength="200" autocomplete="off" spellcheck="false"
          placeholder="${esc(WAYS[match.by].example)}" aria-label="Value">
        <button type="button" class="icon" data-wp-x="${index}"
          data-tip="Remove" aria-label="Remove this match"${disabled}>${svg('x')}</button>
      </div>`;
  }

  function showAbout(index) {
    $('wp-about').textContent = WAYS[matches[index].by].about;
  }

  function drawMatches(focusOn) {
    $('wp-ways').innerHTML = matches.map(matchHtml).join('');
    $('wp-add-way').hidden = matches.length >= MAX_WAYS;
    showAbout(focusOn || 0);
    $('wp-ways').querySelector(`[data-wp-val="${focusOn}"]`)?.focus();
  }

  function groupChoices() {
    const groups = R.groups.list().map((group) => [group.id, `${group.parent ? '\u00a0\u00a0\u00a0' : ''}${group.name}`]);
    return [['', 'All computers'], ...groups];
  }

  function alertNote(program) {
    if (program) {
      return `Its alert is sent to ${program.sendTo.join(', ') || 'nobody'}. To change that, open its alert from its panel.`;
    }
    const sendTo = D.watch.data().sendTo || [];
    return `Its alert goes where the alert for watched programs is sent: ${sendTo.join(', ') || 'nobody yet'}. `
      + 'To send this one somewhere else, give it an alert of its own on the Alerts page.';
  }

  function clearProblem() {
    say('wp-problem', '');
  }

  async function open(program) {
    if (!D.watch.data()) {
      try {
        await D.watch.load();
      } catch (error) {
        oops(error);
        return;
      }
    }

    const values = program || NEW_PROGRAM;
    editing = program?.id || null;
    matches = values.matches.map((match) => ({ by: match.by, value: match.value }));

    $('wp-title').textContent = program ? `Edit ${program.name}` : 'New program';
    $('wp-save').textContent = program ? 'Save' : 'Add';
    $('wp-alert-note').textContent = alertNote(program);
    $('wp-name').value = values.name;
    $('wp-group').innerHTML = options(groupChoices(), values.group || '');
    for (const key of CHECKBOXES) {
      $(`wp-${key}`).checked = values[key];
    }

    clearProblem();
    drawMatches();
    dialog.showModal();
    $('wp-name').focus();
  }

  async function save() {
    const program = {
      id: editing,
      name: $('wp-name').value.trim(),
      matches: matches.map((match) => ({ by: match.by, value: match.value.trim() })),
      group: $('wp-group').value || null,
    };
    for (const key of CHECKBOXES) {
      program[key] = $(`wp-${key}`).checked;
    }

    R.doing($('wp-save'), 'Saving');
    try {
      const { id } = await send('/api/devices/watch', program);
      dialog.close();
      await D.watch.load();
      D.draw();
      D.watch.reopen(id);

      const who = program.group ? `Every computer in ${R.groups.name(program.group) || 'that group'}` : 'Every computer';
      const title = program.id ? 'Program saved.' : `${program.name} is watched.`;
      toast(title, `${who} looks for it from its next check-in, within 5 minutes.`);
    } catch (error) {
      if (!error.cancelled) {
        say('wp-problem', error.message);
      }
    }
    R.doing($('wp-save'));
  }

  // --- clicks ---
  $('wp-ways').addEventListener('input', (event) => {
    const box = event.target.closest('[data-wp-val]');
    if (box) {
      matches[box.dataset.wpVal].value = box.value;
    }
    clearProblem();
  });

  $('wp-ways').addEventListener('change', (event) => {
    const picker = event.target.closest('[data-wp-by]');
    if (picker) {
      const index = Number(picker.dataset.wpBy);
      matches[index].by = picker.value;
      drawMatches(index);
    }
  });

  $('wp-ways').addEventListener('focusin', (event) => {
    const box = event.target.closest('[data-wp-val], [data-wp-by]');
    if (box) {
      showAbout(box.dataset.wpVal ?? box.dataset.wpBy);
    }
  });

  $('wp-ways').addEventListener('click', (event) => {
    const button = event.target.closest('[data-wp-x]');
    if (button) {
      matches.splice(Number(button.dataset.wpX), 1);
      drawMatches();
    }
  });

  $('wp-add-way').addEventListener('click', () => {
    const unused = Object.keys(WAYS).find((way) => !matches.some((match) => match.by === way));
    matches.push({ by: unused || 'name', value: '' });
    drawMatches(matches.length - 1);
  });

  $('wp-name').addEventListener('input', clearProblem);
  $('wp-save').addEventListener('click', save);
  $('wp-cancel').addEventListener('click', () => dialog.close());

  D.watch.edit = open;
  D.hooks.addWatch = () => open(null);
})();
