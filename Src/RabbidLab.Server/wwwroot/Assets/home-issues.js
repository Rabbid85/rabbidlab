// Overview: what's wrong with a computer, and what fixes it
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const D = R.devices;
  const { has, listed } = R;

  const MOST_NAMED = 4;

  const isOffline = (computer) => D.stateOf(computer) === 'offline';
  // the same rule as the view on the Devices page
  const inView = (key) => D.views.find((view) => view?.[0] === key)[2];

  // one: its name when it's about one computer. none: for the line that says what's fine
  // fix: its button, the permission it takes, and the job that shows on the button while it runs
  const ISSUES = {
    down: {
      tone: 'bad',
      icon: 'server',
      name: 'Servers offline',
      one: 'Server offline',
      none: 'servers offline',
      isOn: (computer) => computer.winServer && isOffline(computer),
      fix: { label: 'Wake', permission: 'seats.actions', run: (computers, done) => D.wake(computers).then(done) },
    },
    disk: {
      tone: 'bad',
      icon: 'disk',
      name: 'Disks almost full',
      one: 'Disk almost full',
      none: 'full disks',
      isOn: inView('disk'),
      fix: {
        label: 'Clear temp files…',
        permission: 'seats.scripts.run',
        run: (computers) => D.run('script', computers, 'builtin-clear-temp'),
        job: 'script',
        script: 'builtin-clear-temp',
      },
    },
    antivirus: {
      tone: 'bad',
      icon: 'shield',
      name: 'Antivirus off',
      none: 'computers with antivirus off',
      isOn: (computer) => computer.inventory?.antivirus === false,
    },
    failed: {
      tone: 'bad',
      icon: 'alert',
      name: 'Jobs failed',
      one: 'Job failed',
      none: 'failed jobs',
      isOn: (computer) => O.jobs.failed.includes(computer.id),
    },
    updates: {
      tone: 'warn',
      icon: 'download',
      name: 'Updates missing',
      none: 'missing updates',
      isOn: inView('updates'),
      fix: {
        label: 'Install updates…',
        permission: 'seats.actions',
        run: (computers) => D.run('updates', computers),
        job: 'updates',
      },
    },
    restart: {
      tone: 'warn',
      icon: 'restart',
      name: 'Restart needed',
      none: 'computers that need a restart',
      isOn: inView('restart'),
      fix: {
        label: 'Restart…',
        permission: 'seats.actions',
        run: (computers) => D.run('restart', computers),
        job: 'restart',
      },
    },
    bitlocker: {
      tone: 'warn',
      icon: 'lock',
      name: 'BitLocker off',
      none: 'computers with BitLocker off',
      isOn: (computer) => !computer.winServer && computer.inventory?.bitLocker === false,
      fix: {
        label: 'Turn on BitLocker…',
        permission: 'seats.actions',
        alsoNeeds: 'jobs.manage',
        run: (computers) => D.run('bitlocker', computers),
        job: 'bitlocker',
      },
    },
    waiting: {
      tone: 'warn',
      icon: 'user-check',
      name: 'Waiting for approval',
      none: 'computers waiting for approval',
      isOn: (computer) => D.stateOf(computer) === 'waiting',
      fix: { label: 'Approve…', permission: 'seats.approve', run: approve },
    },
  };
  const KEYS = Object.keys(ISSUES);

  const STATES = { bad: 'Problem', warn: 'Needs attention', ok: 'Healthy', off: 'Offline' };

  // --- how the computers are ---
  function toneOf(computer, issues) {
    if (issues.some((key) => ISSUES[key].tone === 'bad')) {
      return 'bad';
    }
    if (issues.length) {
      return 'warn';
    }
    return isOffline(computer) ? 'off' : 'ok';
  }

  function check(computer) {
    // nothing else is known about one that isn't approved
    const issues = computer.approved ? KEYS.filter((key) => ISSUES[key].isOn(computer)) : ['waiting'];
    return { id: computer.id, computer, issues, tone: toneOf(computer, issues) };
  }

  O.computers = []; // { id, computer, issues, tone }
  O.checkComputers = () => {
    O.computers = D.computers().filter((computer) => D.stateOf(computer) !== 'rejected').map(check);
  };

  const withIssue = (key) => O.computers.filter((row) => row.issues.includes(key)).map((row) => row.computer);
  const issueWords = (row) => row.issues.map((key) => ISSUES[key].one || ISSUES[key].name).join(', ');

  function namesOf(words) {
    if (words.length <= MOST_NAMED) {
      return listed(words);
    }
    return `${words.slice(0, 3).join(', ')} and ${words.length - 3} more`;
  }

  // --- what fixes it ---
  function approve(computers, done) {
    const isOne = computers.length === 1;
    const names = computers.map((computer) => computer.computer);
    const title = isOne ? `Approve ${names[0]}?` : `Approve ${computers.length} computers?`;
    const about = `Approve only computers you recognize. Rabbid Lab can run jobs on ${isOne ? 'it' : 'them'} from then on.`;
    R.sure(title, isOne ? about : `${namesOf(names)}. ${about}`, 'Approve', () => D.approve(computers).then(done), { safe: true });
  }

  // the ones this person's roles let them fix
  function fixable(key, computers) {
    const { fix } = ISSUES[key];
    if (!fix || (fix.alsoNeeds && !has(fix.alsoNeeds))) {
      return [];
    }
    const mayFix = (computer) => (key === 'waiting' ? has(fix.permission) : D.reaches(fix.permission, computer));
    return computers.filter((computer) => !computer.server && mayFix(computer));
  }

  function progressOf(key, jobs) {
    const done = jobs.reduce((sum, job) => sum + job.done, 0);
    const all = jobs.reduce((sum, job) => sum + job.of, 0);
    const isRunning = key === 'down' || jobs.some((job) => job.running);
    if (key === 'down') {
      return { progress: 'Waking', isRunning };
    }
    return { progress: isRunning || done ? `${done} of ${all} done` : 'Queued', isRunning };
  }

  // { label, computers }, or { progress, isRunning } while a job is on all of them. null when this person can't
  function fixOf(key, computers) {
    const { fix } = ISSUES[key];
    const able = fixable(key, computers);
    if (!able.length) {
      return null;
    }

    const jobs = O.jobs.work.filter((job) => fix.job && job.kind === fix.job && (!fix.script || job.pick === fix.script));
    const isBusy = (computer) => jobs.some((job) => job.left.includes(computer.id));
    const isWaking = (computer) => key === 'down' && D.hooks.waking(computer);
    const idle = able.filter((computer) => !isBusy(computer) && !isWaking(computer));
    if (idle.length) {
      return { label: fix.label, computers: idle };
    }
    return progressOf(key, jobs.filter((job) => able.some((computer) => job.left.includes(computer.id))));
  }

  // --- for the alerts window ---
  const stillWith = (key, ids) => withIssue(key).filter((computer) => ids.includes(computer.id));

  function computerOf(alert) {
    const words = alert.title.split(' ');
    return D.computers().find((computer) => words.includes(computer.computer));
  }

  Object.assign(O, {
    ISSUES,
    STATES,
    isOffline,
    withIssue,
    issueWords,
    namesOf,
    fixable,
    fixOf,
    computerOf,
    stillWith,
  });
})();
