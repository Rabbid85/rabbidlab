// Jobs: what a step can do, the choices on a job, and all of it in words
(() => {
  const R = window.RabbidLab;
  const { count, daysFromToday, lowerFirst } = R;

  const KINDS = {
    script: { group: 'Scripts', icon: 'code', name: 'Run a script' },
    scan: {
      group: 'Network',
      icon: 'radar',
      name: 'Scan the network',
      about: 'Ranges you choose from this server’s networks and Active Directory sites, or type in. It runs on this server.',
    },
    updates: {
      group: 'Devices',
      icon: 'updates',
      name: 'Install Windows updates',
      about: 'Every missing update, antivirus definitions too. Feature updates and optional drivers stay out. It does not restart.',
    },
    restart: {
      group: 'Devices',
      icon: 'restart',
      name: 'Restart',
      about: 'Whoever is signed in gets 5 minutes’ warning.',
    },
    shutdown: {
      group: 'Devices',
      icon: 'power',
      name: 'Shut down',
      about: 'Whoever is signed in gets 5 minutes’ warning.',
    },
    install: {
      group: 'Devices',
      icon: 'box',
      name: 'Install software',
      about: 'A package from Software, for every user of the computer.',
    },
    swgroup: {
      group: 'Devices',
      icon: 'folder',
      name: 'Install a software group',
      about: 'The packages of a software group, in its order, for every user of the computer.',
    },
    gpupdate: {
      group: 'Devices',
      icon: 'policy',
      name: 'Refresh Group Policy',
      about: 'gpupdate /force for the computer and everyone signed in.',
    },
    message: {
      group: 'Devices',
      icon: 'message',
      name: 'Send a message',
      about: 'A message on the screen of everyone signed in, for up to an hour.',
    },
    wake: {
      group: 'Devices',
      icon: 'wake',
      name: 'Wake computers up',
      about: 'Wake-on-LAN, from this server or a computer on the same network. Put it before the steps the computers run.',
    },
    bitlocker: {
      group: 'Devices',
      icon: 'lock',
      name: 'Turn on BitLocker',
      about: 'Encrypts the system drive with its TPM. The recovery key is kept in Active Directory, on the computer object.',
    },
    power: {
      group: 'Devices',
      icon: 'plug',
      name: 'Set the power plan',
      about: 'Balanced and never sleeping while plugged in, or High performance.',
    },
    apps: {
      group: 'Devices',
      icon: 'trash',
      name: 'Remove built-in apps',
      about: 'Games and consumer apps, or everything but the Store and system apps, for every user.',
    },
    reimage: {
      group: 'Devices',
      icon: 'disk',
      name: 'Reimage',
      about: 'Erases the disk, puts Windows on it and runs a setup from Imaging.',
    },
  };

  // the server has these too, 0 is Sunday
  const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

  function ordinal(number) {
    const ending = { 1: 'st', 2: 'nd', 3: 'rd' }[number % 10];
    const isTeen = number > 10 && number < 14;
    return `${number}${ending && !isTeen ? ending : 'th'}`;
  }

  const CHOICES = {
    when: [
      ['hand', 'By hand, or when a workflow runs it'],
      ['now', 'Once, now'],
      ['once', 'Once, at a set time'],
      ['m5', 'Every 5 minutes'],
      ['m15', 'Every 15 minutes'],
      ['hour', 'Every hour'],
      ['day', 'Every day'],
      ['weekdays', 'Every weekday'],
      ['week', 'Every week'],
      ['month', 'Every month'],
    ],
    day: DAYS.map((day, index) => [String(index), day]),
    monthDay: [
      ...Array.from({ length: 28 }, (_, index) => [String(index + 1), `The ${ordinal(index + 1)}`]),
      ['last', 'The last day'],
      ['2tue', 'The second Tuesday'],
    ],
    ends: [
      ['never', 'Never'],
      ['date', 'On a date'],
      ['count', 'After a number of runs'],
    ],
    busy: [
      ['skip', 'Skip this run'],
      ['queue', 'Queue this run after it'],
    ],
    retry: [
      ['0', 'Do not try again'],
      ['1', 'Try again once, 5 minutes later'],
      ['3', 'Try again 3 times, 5 minutes apart'],
    ],
    fails: [
      ['stop', 'Stop there'],
      ['goon', 'Run the rest'],
    ],
    offline: [
      ['wait', 'Run it when it comes back online'],
      ['skip', 'Skip it this time'],
    ],
    alert: [
      ['yes', 'Send the alert “A job fails”'],
      ['no', 'Send no alert'],
    ],
    files: [
      ['copy', 'Copy them to a shared folder first'],
      ['erase', 'Erase them'],
    ],
    signedin: [
      ['warn', 'Warn them, then start in 15 minutes'],
      ['skip', 'Skip that computer'],
      ['now', 'Start right away'],
    ],
  };

  function choiceText(name, value) {
    return CHOICES[name].find(([key]) => key === String(value))?.[1] || '';
  }

  // --- what kind of job it is ---
  const repeats = (when) => !['hand', 'now', 'once'].includes(when);
  const reimageStep = (job) => job.steps.find((step) => step.kind === 'reimage');
  const onlyScans = (job) => job.steps.length > 0 && job.steps.every((step) => step.kind === 'scan');

  // no steps yet still counts, the page shows its computers right away
  const usesComputers = (job) => !onlyScans(job);

  // only a workflow can run one like that
  function hasNoComputers(job) {
    return !job.person && usesComputers(job) && !job.all && !job.groups.length && !job.clients.length;
  }

  // --- times ---
  function timeText(time) {
    const [hours, minutes] = (time || '00:00').split(':').map(Number);
    return R.clock(new Date(2000, 0, 1, hours, minutes));
  }

  const shortDate = (date) => date.toLocaleDateString([], { month: 'short', day: 'numeric' });
  // noon, so the time zone can't push it to the day before
  const dateText = (day) => (day ? shortDate(new Date(`${day}T12:00`)) : '');

  function byHandText(job) {
    if (job.workflows?.length || hasNoComputers(job)) {
      return 'When a workflow runs it';
    }
    return job.person ? 'Only when someone runs it' : 'Only when someone selects Run now';
  }

  function scheduleText(job) {
    const time = timeText(job.at);
    switch (job.when) {
      case 'hand':
        return byHandText(job);
      case 'now':
        return 'Once, as it was saved';
      case 'once':
        return `Once, ${dateText(job.date)} at ${time}`;
      case 'day':
      case 'weekdays':
        return `${choiceText('when', job.when)} at ${time}`;
      case 'week':
        return `Every ${DAYS[job.day]} at ${time}`;
      case 'month':
        return `Every month, on ${lowerFirst(choiceText('monthDay', job.monthDay))}, at ${time}`;
      default:
        return choiceText('when', job.when);
    }
  }

  function whenWords(job) {
    const text = scheduleText(job);
    if (!repeats(job.when) || job.ends === 'never') {
      return text;
    }
    return job.ends === 'date'
      ? `${text}, until ${dateText(job.until)}`
      : `${text}, ${count(job.times, 'time')}`;
  }

  // In 22 minutes, Tomorrow, 2:00 AM
  function nextWords(iso) {
    const date = new Date(iso);
    const minutes = Math.round((date - Date.now()) / 60000);
    if (minutes < 1) {
      return 'Now';
    }
    if (minutes < 60) {
      return `In ${count(minutes, 'minute')}`;
    }

    const days = daysFromToday(date);
    let day = shortDate(date);
    if (days < 7) {
      day = ['Today', 'Tomorrow'][days] || DAYS[date.getDay()];
    }
    return `${day}, ${R.clock(iso)}`;
  }

  function pastWords(iso) {
    const date = new Date(iso);
    const day = { 0: 'Today', '-1': 'Yesterday' }[daysFromToday(date)] || shortDate(date);
    return `${day}, ${R.clock(iso)}`;
  }

  function nextText(job) {
    if (!job.on) {
      return 'Turned off';
    }
    if (job.next) {
      return nextWords(job.next);
    }
    return job.when === 'hand' ? 'Not scheduled' : 'None';
  }

  // null runs until it's done, 0 is over right away
  function howLong(minutes) {
    if (minutes === null) {
      return 'until it finishes';
    }
    if (minutes === 0) {
      return 'at once';
    }
    if (minutes < 60) {
      return `up to ${count(minutes, 'minute')}`;
    }
    return `up to ${count(Math.round(minutes / 6) / 10, 'hour')}`;
  }

  // --- steps ---
  const stepsText = (job) => job.steps.map((step) => step.title).join(' → ');

  function erasedText(step) {
    if (!step.set?.files) {
      return 'Everything on the disk is erased: Windows, programs and user files.';
    }
    const folder = step.set.files[0].trim() || 'a shared folder';
    return `Windows and programs are erased. User files are copied to ${folder} first.`;
  }

  R.jobs = {
    KINDS,
    CHOICES,
    choiceText,
    repeats,
    reimageStep,
    onlyScans,
    usesComputers,
    hasNoComputers,
    timeText,
    whenWords,
    nextWords,
    pastWords,
    nextText,
    howLong,
    stepsText,
    erasedText,
    icon: (kind) => KINDS[kind]?.icon,
  };
})();
