// Imaging, a setup's own page: what its steps are, how long they may take, and the timeline at the side
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { esc, svg } = R;

  // the restart itself, on top of what the steps may take
  const RESTART_MINUTES = 8;

  const KINDS = {
    updates: {
      group: 'Windows',
      icon: 'updates',
      name: 'Install Windows updates',
      about: 'Every missing update, antivirus definitions too. It does not restart.',
    },
    restart: {
      group: 'Windows',
      icon: 'restart',
      name: 'Restart',
      about: 'The steps after it wait for the computer to start again.',
      first: 'always',
      choices: [['pending', 'Only if a restart is pending'], ['always', 'Always']],
    },
    apps: {
      group: 'Windows',
      icon: 'trash',
      name: 'Remove built-in apps',
      about: 'Games and consumer apps, or everything but the Store and system apps.',
      first: 'consumer',
      choices: [['consumer', 'Games and consumer apps'], ['all', 'Everything but the Store and system apps']],
    },
    bitlocker: {
      group: 'Windows',
      icon: 'lock',
      name: 'Turn on BitLocker',
      about: 'Encrypts the system drive. The recovery key is kept in Active Directory.',
      first: 'ad',
    },
    power: {
      group: 'Windows',
      icon: 'plug',
      name: 'Set the power plan',
      about: 'Balanced and never sleeping while plugged in, or High performance.',
      first: 'balanced',
      choices: [['balanced', 'Balanced, never sleep on power'], ['high', 'High performance']],
    },
    gpupdate: {
      group: 'Windows',
      icon: 'policy',
      name: 'Refresh Group Policy',
      about: 'gpupdate /force for the computer.',
    },
    install: {
      group: 'Software',
      icon: 'box',
      name: 'Install software',
      about: 'Packages from Software, one after another.',
    },
    script: {
      group: 'Run something',
      icon: 'code',
      name: 'Run a script',
      about: 'A script from the library.',
    },
    message: {
      group: 'Run something',
      icon: 'message',
      name: 'Send a message',
      about: 'A message on the screen of everyone signed in.',
      first: '',
    },
  };

  const kindOf = (row) => KINDS[row.kind] || { icon: 'list', name: row.kind, about: '' };
  const findScript = (id) => I.catalog.scripts.find((script) => script.id === id);
  const findPackage = (id) => I.catalog.apps.find((item) => item.id === id);
  const packageName = (id) => findPackage(id)?.name || '(deleted package)';

  // --- rows on the page, steps on the server ---
  function rowOf({ kind, pick, set }) {
    return {
      kind,
      pick: pick ?? null,
      set: kind === 'script' ? R.scriptOpts.start(findScript(pick), set) : null,
    };
  }

  // installs one after another are a single row with all their packages
  function rowsOf(steps) {
    const rows = [];
    for (const step of steps) {
      const last = rows[rows.length - 1];
      if (step.kind !== 'install') {
        rows.push(rowOf(step));
      } else if (last?.kind === 'install') {
        last.packages.push(step.pick);
      } else {
        rows.push({ kind: 'install', packages: [step.pick] });
      }
    }
    return rows;
  }

  function stepsIn(row) {
    return row.kind === 'install'
      ? row.packages.map((pick) => ({ kind: 'install', pick }))
      : [{ kind: row.kind, pick: row.pick, set: row.set }];
  }

  const stepsOf = (rows) => rows.flatMap(stepsIn);

  function newRow(kind) {
    if (kind === 'install') {
      return { kind, packages: [I.catalog.apps[0].id] };
    }
    return rowOf({ kind, pick: kind === 'script' ? I.catalog.scripts[0].id : KINDS[kind].first });
  }

  // --- how long ---
  // null when it can't be known
  function limitOf({ kind, pick, set }) {
    switch (kind) {
      case 'script':
        return R.scriptOpts.minutes(findScript(pick), set);
      case 'install':
        return findPackage(pick)?.minutes ?? null;
      default:
        return I.catalog.limits[kind] ?? null;
    }
  }

  const sum = (numbers) => numbers.reduce((total, number) => total + number, 0);
  const minutesText = (minutes) => (minutes < 60 ? `${minutes} min` : `${Math.round(minutes / 6) / 10} h`);

  function rowLimitText(row) {
    const limits = stepsIn(row).map(limitOf);
    return limits.includes(null) ? '' : `up to ${minutesText(sum(limits))}`;
  }

  const timelineLine = (name, note) => `
    <li>
      <b>${esc(name)}</b>
      <small>${esc(note)}</small>
    </li>`;

  function timeline({ setup, blocks }) {
    const rows = blocks.flatMap((block) => block.rows);
    if (!rows.length) {
      return '<p class="jb-more">Add a block with steps to see a computer set up with it.</p>';
    }

    const image = I.imageOf(setup);
    const lines = rows.map((row) => {
      const name = row.kind === 'install' ? `Install software (${row.packages.length})` : kindOf(row).name;
      return timelineLine(name, rowLimitText(row));
    });
    const restarts = rows.filter((row) => row.kind === 'restart').length;
    const most = sum(stepsOf(rows).map((step) => limitOf(step) || 0)) + restarts * RESTART_MINUTES;
    return `
      <ol class="im-tl">
        ${image ? timelineLine(`Install ${image.name}`, 'new or reimaged') : ''}
        ${lines.join('')}
      </ol>
      <p class="im-done">${svg('check')}${esc(`Done within ${minutesText(most)} at the most`)}</p>`;
  }

  I.steps = {
    KINDS,
    kindOf,
    findScript,
    packageName,
    rowsOf,
    stepsOf,
    newRow,
    minutesText,
    timeline,
  };
})();
