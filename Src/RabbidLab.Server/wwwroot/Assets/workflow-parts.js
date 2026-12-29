// What is drawn on the page of one workflow. Its jobs decide if it is for computers or for people
(() => {
  const R = window.RabbidLab;
  const { esc, svg, has, count, options } = R;

  const KINDS = {
    computers: {
      icon: 'monitor',
      name: 'Computers',
      jobsHeading: 'For computers',
      newJob: 'New job for computers…',
      jobPermission: 'jobs.manage',
    },
    people: {
      icon: 'user',
      name: 'People',
      jobsHeading: 'For a person',
      newJob: 'New job for a person…',
      jobPermission: 'ad.workflows',
    },
  };
  // what can start one for people
  const PEOPLE_TRIGGERS = ['last', 'first', 'hand'];

  // the page that is open: the workflow, its old name and which list is open
  const W = { page: null, catalog: null };
  W.places = R.places(() => W.catalog);
  R.workflowPage = W;

  const isForPeople = () => PEOPLE_TRIGGERS.includes(W.page.workflow.when);

  // --- its jobs ---
  const computerJobs = () => (W.catalog?.jobs || []).map((job) => ({ ...job, kind: 'computers' }));

  function peopleJobs() {
    const jobs = (has('ad.workflows') && R.personJobs.listed()) || [];
    return jobs.map((job) => ({
      ...job,
      kind: 'people',
      steps: job.steps.map(({ kind, label }) => ({ kind, title: label })),
    }));
  }

  const jobsOfKind = (kind) => (kind === 'people' ? peopleJobs() : computerJobs());
  const findJob = (id) => [...computerJobs(), ...peopleJobs()].find((job) => job.id === id);
  // without the deleted ones
  const knownJobs = () => W.page.workflow.jobs.map(({ id }) => findJob(id)).filter(Boolean);
  const hasJob = (id) => W.page.workflow.jobs.some((job) => job.id === id);
  const erasingJobs = () => knownJobs().filter((job) => job.reimages);
  const stepNames = (job) => job.steps.map(({ title }) => title).join(' → ');

  // an empty new one can still go either way
  function possibleKinds() {
    const { id, jobs } = W.page.workflow;
    if (id || jobs.length) {
      return [isForPeople() ? 'people' : 'computers'];
    }
    return [
      has('seats.workflows') && 'computers',
      has('ad.workflows') && 'people',
    ].filter(Boolean);
  }

  // --- what's still missing ---
  function peopleProblem({ jobs, when }) {
    const creating = knownJobs().filter((job) => job.makes);
    if (creating.length > 1) {
      return 'Only one of its jobs can create the user.';
    }
    if (creating.length && creating[0].id !== jobs[0].id) {
      return `${creating[0].name} creates the user, so it has to be the first job.`;
    }
    return !creating.length && when === 'first' ? 'Its first job has to create the user.' : '';
  }

  function computersProblem(workflow) {
    const erasing = erasingJobs();
    if (erasing.length > 1) {
      return 'Only one of its jobs can reimage computers.';
    }
    if (erasing.length && workflow.when !== 'approved') {
      return `${erasing[0].name} can only start when a computer is approved.`;
    }
    return W.places.unmet(workflow) || (W.places.of(workflow).length ? '' : 'Add computers or groups.');
  }

  // an empty list already says so itself, so nothing here about that
  function missingText() {
    const { workflow } = W.page;
    if (!workflow.jobs.length) {
      return '';
    }
    if (knownJobs().length < workflow.jobs.length) {
      return 'Remove the deleted job.';
    }
    return isForPeople() ? peopleProblem(workflow) : computersProblem(workflow);
  }

  function triggerOptions(kind) {
    const { when, jobs } = W.page.workflow;
    if (kind === 'computers') {
      return options(R.workflows.TRIGGERS, when);
    }

    // only one that makes the user can start with a new user, and it can't start any other way
    const creates = knownJobs().some((job) => job.makes);
    return PEOPLE_TRIGGERS.map((trigger) => {
      const isOff = jobs.length > 0 && creates !== (trigger === 'first');
      return `
        <option value="${trigger}"${trigger === when ? ' selected' : ''}${isOff ? ' disabled' : ''}>
          ${esc(R.personJobs.START[trigger].text)}
        </option>`;
    }).join('');
  }

  function startPart({ when, below }) {
    const kinds = possibleKinds();
    const groups = kinds.map((kind) => `<optgroup label="${KINDS[kind].name}">${triggerOptions(kind)}</optgroup>`);
    const choices = kinds.length > 1 ? groups.join('') : triggerOptions(kinds[0]);
    const space = when !== 'disk' ? '' : `
      <span>below</span>
      <input type="number" data-wp-f="below" class="jb-times" value="${esc(below)}" min="1" max="90" aria-label="Percent free">
      <span>% free</span>`;
    return `
      <div class="jb-sentence">
        <select data-wp-f="when" aria-label="Starts when">${choices}</select>
        ${space}
      </div>`;
  }

  // two jobs asking for the same field only ask once
  function asksPart({ jobs }) {
    const fields = knownJobs().flatMap((job) => job.fields);
    const labels = new Map(fields.map(({ label }) => [label.toLowerCase(), label]));
    if (!labels.size) {
      return `<p class="jb-none">${jobs.length ? 'Nothing but the user.' : 'Add a job to see what it asks for.'}</p>`;
    }
    const names = [...labels.values()].map((label) => `<b>${esc(label)}</b>`);
    return `<div class="jb-next wp-asks">${names.join('')}</div>`;
  }

  function dayPicker(days, index) {
    const { DAYS, dayWords } = R.personJobs;
    const choices = [...new Set([...DAYS, days])]
      .sort((a, b) => a - b)
      .map((day) => [day, dayWords(day, W.page.workflow.when)]);
    return `<select data-wp-day="${index}" aria-label="Day">${options(choices, days)}</select>`;
  }

  function moveButton(direction, index, canMove) {
    return `
      <button type="button" data-wp-${direction}="${index}" aria-label="Move ${direction}" data-tip="Move ${direction}"${canMove ? '' : ' disabled'}>
        ${svg(`arrow-${direction}`)}
      </button>`;
  }

  function jobRow({ id, days }, index, jobs) {
    const job = findJob(id);
    const name = job?.name || 'This job was deleted, or your roles cannot run it';
    const hasDays = isForPeople();
    const canOpen = job && has(KINDS[job.kind].jobPermission);
    // it only trades places with one on the same day
    const canSwap = (other) => !!other && (!hasDays || other.days === days);

    return `
      <li class="jb-step wp-job${hasDays ? ' wp-day' : ''}">
        <span class="jb-n">${index + 1}</span>
        <span class="jb-sic">${svg('history')}</span>
        <div class="wp-jb">
          <b>${esc(name)}</b>
          <small>${job ? esc(stepNames(job)) : ''}</small>
        </div>
        ${hasDays ? dayPicker(days, index) : ''}
        ${canOpen ? `<button type="button" class="small" data-wp-open="${esc(id)}">Open job</button>` : '<i></i>'}
        <span class="jb-mv">
          ${moveButton('up', index, canSwap(jobs[index - 1]))}
          ${moveButton('down', index, canSwap(jobs[index + 1]))}
        </span>
        <button type="button" class="icon" data-wp-x="${index}" aria-label="Remove ${esc(name)}" data-tip="Remove">${svg('x')}</button>
      </li>`;
  }

  // --- the list under Add a job ---
  function newJobOffer(kind, hasBoth) {
    return `
      <button type="button" class="jb-ci" data-wp-new="${kind}">
        ${svg('plus')}
        <span>
          <b>${hasBoth ? KINDS[kind].newJob : 'New job…'}</b>
          <small>Make one now, then come back here.</small>
        </span>
        <i></i>
      </button>`;
  }

  function jobOffer(job) {
    const isAdded = hasJob(job.id);
    return `
      <button type="button" class="jb-ci${isAdded ? ' in' : ''}" data-wp-add="${esc(job.id)}">
        ${svg(KINDS[job.kind].icon)}
        <span>
          <b>${esc(job.name)}</b>
          <small>${esc(stepNames(job))}</small>
        </span>
        ${isAdded ? svg('check', 'jb-cck') : '<i></i>'}
      </button>`;
  }

  function jobOffers(text) {
    const typed = text.trim().toLowerCase();
    const kinds = possibleKinds();
    const hasBoth = kinds.length > 1;
    const matches = (job) => `${job.name} ${job.about || ''} ${stepNames(job)}`.toLowerCase().includes(typed);

    const makeNew = typed ? [] : kinds.filter((kind) => has(KINDS[kind].jobPermission)).map((kind) => newJobOffer(kind, hasBoth));
    const found = kinds.map((kind) => {
      const jobs = jobsOfKind(kind).filter(matches).sort((a, b) => a.name.localeCompare(b.name));
      const heading = hasBoth && jobs.length ? `<p class="jb-cg">${KINDS[kind].jobsHeading}</p>` : '';
      return heading + jobs.map(jobOffer).join('');
    }).join('');

    const none = typed ? `No jobs match “${esc(text.trim())}”.` : 'There are no jobs your roles can run yet.';
    return makeNew.join('') + (found || `<p class="jb-cnone">${none}</p>`);
  }

  // --- at the side ---
  function computersCard(workflow) {
    const { note } = R.jobs;
    const isErasing = erasingJobs().length > 0;
    const matching = W.places.on(workflow);
    const computers = isErasing ? matching.filter((computer) => !computer.never) : matching;
    const servers = matching.length - computers.length;
    const emptyText = W.places.of(workflow).length ? 'No computer matches yet.' : 'Add computers to see them here.';

    return [
      W.places.card(computers),
      !computers.length && `<p class="jb-more">${emptyText}</p>`,
      workflow.when === 'approved' && note('Computers approved from now on start it. The ones listed only run it with Run now.'),
      servers && note(`${count(servers, 'server is', 'servers are')} not reimaged.`),
      isErasing && note('Their disks are erased each time it starts.', true),
    ].filter(Boolean).join('');
  }

  function peopleCard({ when }) {
    return `<p class="jb-more">${when === 'first' ? 'A new user, made by its first job.' : 'A user, selected when it starts.'}</p>`;
  }

  const whoCard = (workflow) => (isForPeople() ? peopleCard(workflow) : computersCard(workflow));

  function dateIn(days) {
    const date = new Date();
    date.setDate(date.getDate() + days);
    return date.toLocaleDateString([], { month: 'short', day: 'numeric' });
  }

  function peopleRows({ jobs, when }) {
    return jobs.map(({ id, days }) => R.jobs.timelineRow({
      time: days ? dateIn(days) : 'Today',
      name: findJob(id)?.name || '(deleted job)',
      note: R.personJobs.dayWords(days, when),
    }));
  }

  function computerRows(workflow) {
    const steps = knownJobs().flatMap((job) => job.steps);
    return [
      R.jobs.timelineRow({ time: 'Start', name: R.workflows.whenText(workflow) }),
      ...steps.map(({ title, minutes, kind }) => R.jobs.timelineRow({
        time: 'then',
        name: title,
        note: R.jobs.howLong(minutes),
        icon: R.jobs.icon(kind) || 'history',
      })),
      R.jobs.timelineRow({ name: 'Done' }),
    ];
  }

  function timelineCard(workflow) {
    if (!knownJobs().length) {
      return '<p class="jb-more">Add a job to see a run.</p>';
    }
    const lines = isForPeople() ? peopleRows(workflow) : computerRows(workflow);
    return `<ol class="jb-tl">${lines.join('')}</ol>`;
  }

  Object.assign(W, {
    isForPeople,
    findJob,
    hasJob,
    knownJobs,
    erasingJobs,
    missingText,
    startPart,
    asksPart,
    jobRow,
    jobOffers,
    whoCard,
    timelineCard,
  });
})();
