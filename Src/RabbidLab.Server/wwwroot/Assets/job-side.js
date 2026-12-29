// A job's own page, at the side: the computers it runs on, and a run step by step
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { esc, svg, count, listed } = R;

  // a reimage never touches a server
  const erasedBy = (job) => J.places.on(job).filter((computer) => !computer.never);
  const isMissingComputers = (job) => J.usesComputers(job) && !J.places.of(job).length;

  // --- Runs on ---
  function note(text, isWarning) {
    return `
      <p class="jb-note${isWarning ? ' warn' : ''}">
        ${svg(isWarning ? 'alert' : 'info')}
        <span>${esc(text)}</span>
      </p>`;
  }

  function noComputersText(job) {
    if (job.all) {
      return 'There are no approved computers yet.';
    }
    if (job.if !== 'always') {
      return 'No computer matches yet.';
    }
    return `No approved computers are in ${job.groups.length > 1 ? 'these groups' : 'this group'} yet.`;
  }

  function emptyNote(job) {
    if (!isMissingComputers(job)) {
      return note(noComputersText(job), true);
    }
    const text = job.when === 'hand'
      ? 'It has no computers of its own. A workflow can run it on the computer that starts the workflow.'
      : 'Add computers to see them here.';
    return `<p class="jb-more">${text}</p>`;
  }

  function offNote(job, computers) {
    const off = computers.filter((computer) => !computer.online).length;
    if (!off) {
      return '';
    }
    const what = J.choiceText('offline', job.offline).toLowerCase();
    return note(`The ${off} that ${off === 1 ? 'is' : 'are'} off: ${what}.`);
  }

  function warningNote(job, computers) {
    const warns = job.steps.some((step) => step.kind === 'restart' || step.kind === 'shutdown');
    const people = computers.filter((computer) => computer.online && computer.user).length;
    if (!warns || !people) {
      return '';
    }
    const who = count(people, 'person is', 'people are');
    return note(`${who} signed in now. Each gets 5 minutes’ warning before a restart or shut down.`, true);
  }

  function serversNote(servers) {
    if (!servers.length) {
      return '';
    }
    const who = servers.length < 3
      ? listed(servers.map((computer) => computer.never))
      : `${servers.length} are servers`;
    return note(`${who}, and ${servers.length === 1 ? 'is' : 'are'} not reimaged.`);
  }

  function eraseNotes(step) {
    const noBootImage = 'The boot image has not been made for this version of Rabbid Lab. Download it under Imaging, Boot media, before this runs.';
    return note(J.erasedText(step), true) + (J.catalog.bootReady ? '' : note(noBootImage, true));
  }

  function computersCard(job) {
    if (!J.usesComputers(job)) {
      return `
        <p class="jb-wsum">
          <b>${esc(`${J.catalog.server}, this server`)}</b>
          <span>Online</span>
        </p>`;
    }

    const reimage = J.reimageStep(job);
    const all = J.places.on(job);
    const servers = reimage ? all.filter((computer) => computer.never) : [];
    const computers = reimage ? erasedBy(job) : all;
    return [
      J.places.card(computers),
      all.length ? '' : emptyNote(job),
      offNote(job, computers),
      serversNote(servers),
      reimage && computers.length ? eraseNotes(reimage) : '',
      warningNote(job, computers),
    ].join('');
  }

  // --- Timeline ---
  function reimageLines({ pick, set }) {
    const setup = J.findSetup(pick);
    const restartNotes = {
      warn: '15 minutes after a warning if someone is signed in',
      now: 'without a warning',
      skip: '',
    };
    const lines = [
      {
        name: 'Restart into the imaging tool',
        limit: null,
        icon: 'restart',
        note: restartNotes[set.signedin[0]],
      },
      {
        name: `Install ${setup?.image?.name || 'Windows'}`,
        limit: null,
        icon: 'disk',
        note: 'erases the disk first',
      },
      ...(setup?.steps || []).map((step) => ({
        name: step.title,
        limit: J.limitOf(step),
        icon: J.icon(step.kind) || 'history',
        onComputer: true,
      })),
    ];
    if (set.files) {
      lines.unshift({ name: 'Copy user files', limit: null, icon: 'save', onComputer: true });
    }
    return lines;
  }

  function linesOf(job, form) {
    if (form.timeline) {
      return form.timeline(job);
    }
    return job.steps.flatMap((step) => (step.kind === 'reimage' ? reimageLines(step) : {
      name: J.stepName(step),
      limit: J.limitOf(step),
      icon: form.stepIcon(step),
      onComputer: !['scan', 'wake'].includes(step.kind),
    }));
  }

  function endText(job, lines) {
    if (lines.some((line) => line.limit === null)) {
      return 'When its last step finishes';
    }

    const total = lines.reduce((sum, line) => sum + line.limit, 0);
    if (!J.hasTime(job)) {
      return `Done within ${J.howLong(total).replace('up to ', '')}`;
    }
    const [hours, minutes] = (job.at || '00:00').split(':').map(Number);
    return `Done by ${R.clock(new Date(2000, 0, 1, hours, minutes + total))} at the latest`;
  }

  function timelineRow({ time = '', name, note = '', icon = '', style = '' }) {
    return `
      <li class="${style}">
        <span class="jb-tt">${esc(time)}</span>
        <b>${esc(name)}</b>
        ${note ? `<small>${esc(note)}</small>` : ''}
        ${icon ? svg(icon) : ''}
      </li>`;
  }

  function stepRow(line, time) {
    const howLong = `${J.howLong(line.limit)}${line.onComputer ? '' : ', on this server'}`;
    return timelineRow({ time, name: line.name, note: line.note ?? howLong, icon: line.icon });
  }

  function timelineCard(job, form) {
    if (!job.steps.length) {
      return `<p class="jb-more">${form.steps.noTimeline}</p>`;
    }

    const lines = linesOf(job, form);
    const most = form.timelineMax || (J.reimageStep(job) ? 12 : lines.length);
    const left = lines.length - most;
    const start = J.hasTime(job) ? J.timeText(job.at) : 'Start';
    return `
      <ol class="jb-tl">
        ${lines.slice(0, most).map((line, index) => stepRow(line, index ? 'then' : start)).join('')}
        ${left > 0 ? timelineRow({ name: `and ${count(left, form.timelineMore || 'more step')}`, style: 'jb-gap' }) : ''}
        ${timelineRow({ name: endText(job, lines) })}
      </ol>`;
  }

  Object.assign(J, { note, timelineRow, erasedBy, isMissingComputers, computersCard, timelineCard });
})();
