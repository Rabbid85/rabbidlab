// Overview: the jobs that are running, and the next scheduled ones
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const { $, esc, svg, has, get, many } = R;

  const NO_JOBS = { running: [], failed: [], work: [] };
  const MOST_JOBS = 6;
  const STATES = { done: 'Done', running: 'Running', queued: 'Queued', failed: 'Failed' };
  const AROUND = 2 * Math.PI * 52; // the ring's circles have a radius of 52
  const GAP = 2;

  // running, the computers a job failed on, and the work still open
  O.jobs = NO_JOBS;

  const sizeOf = (job) => job.done + job.running + job.queued + job.failed;
  const sumOf = (state) => O.jobs.running.reduce((sum, job) => sum + job[state], 0);

  const jobs = O.makeReader({
    // the computers and What needs you show what a job is on already
    ids: ['run', 'pcs', 'needs'],
    read: async () => (R.queue.canSee() ? get('/api/queue/now') : NO_JOBS),
    every: () => (O.jobs.running.length ? 4000 : 15000),
    draw() {
      O.jobs = jobs.found || NO_JOBS;
      O.noteJobs();
      drawRunning();
      O.parts.pcs.draw();
    },
  });

  // what was just sent shows right away
  for (const id of ['run-dialog', 'fix-dialog']) {
    $(id).addEventListener('close', () => jobs.readNow());
  }

  // --- running now ---
  function ringHtml() {
    const states = Object.entries(STATES);
    return `
      <div class="hm-ring">
        <div>
          <svg viewBox="0 0 130 130" aria-hidden="true">
            ${states.map(([state]) => `<circle class="${state}" cx="65" cy="65" r="52"/>`).join('')}
          </svg>
          <p>
            <b></b>
            <span>done</span>
          </p>
        </div>
        <ul>
          ${states.map(([state, name]) => `<li class="${state}"><i></i><span>${name}</span><b></b></li>`).join('')}
        </ul>
      </div>
      <div class="hm-jobs"></div>`;
  }

  // one arc for each state, over every computer of every job
  function fillRing(ring) {
    const all = O.jobs.running.reduce((sum, job) => sum + sizeOf(job), 0);
    let start = 0;
    for (const state of Object.keys(STATES)) {
      const number = sumOf(state);
      const length = (number / all) * AROUND;
      const gap = number && number < all ? GAP : 0;
      const arc = ring.querySelector(`circle.${state}`);
      arc.style.setProperty('stroke-dasharray', `${Math.max(0, length - gap)} ${AROUND}`);
      arc.style.setProperty('stroke-dashoffset', -start);
      arc.style.setProperty('opacity', number ? 1 : 0);
      ring.querySelector(`li.${state} b`).textContent = number;
      start += length;
    }
    ring.querySelector('p b').textContent = `${sumOf('done')} of ${all}`;
  }

  function jobButton(job) {
    return `
      <button type="button" data-hm-job="${esc(job.id)}">
        ${O.spinner}
        <span>${esc(job.name)}</span>
        <b>${job.done} of ${sizeOf(job)}</b>
      </button>`;
  }

  function drawRunning() {
    const place = O.find('run');
    if (!place) {
      return;
    }
    const { element } = place;
    const { running } = O.jobs;
    $('hm').querySelector('[data-hm="run-says"]').textContent = jobs.found && !running.length ? 'No jobs are running' : '';
    if (jobs.problem) {
      O.write(element, O.none(jobs.problem));
      return;
    }
    if (!running.length) {
      element.replaceChildren();
      return;
    }

    if (!element.querySelector('.hm-ring')) {
      element.innerHTML = ringHtml();
    }
    fillRing(element.querySelector('.hm-ring'));
    const more = running.length - MOST_JOBS;
    O.write(element.querySelector('.hm-jobs'), `
      ${running.slice(0, MOST_JOBS).map(jobButton).join('')}
      ${more > 0 ? `<a href="#activity">${many(more, 'more job')}</a>` : ''}`);
  }

  // --- coming up ---
  const nextText = (row) => R.jobs.nextText({ on: true, next: row.at });

  const scheduled = O.makeReader({
    ids: ['next'],
    read: () => get('/api/queue/next'),
    every: 30000,
    draw: drawScheduled,
  });

  function scheduledLine(row) {
    return O.line({
      attributes: `data-hm-next="${esc(row.id)}"`,
      icon: R.queue.icon(row),
      name: row.name,
      sub: row.on,
      end: `<time>${esc(nextText(row))}</time>`,
    });
  }

  function drawScheduled() {
    const place = O.readyPlace('next', scheduled);
    if (place) {
      const { rows } = scheduled.found;
      O.write(place.element, rows.map(scheduledLine).join('') || O.none('Nothing is scheduled.'));
    }
  }

  function openScheduled(id) {
    const row = scheduled.found.rows.find((other) => other.id === id);
    if (row.job && (has('jobs.view') || has('jobs.manage'))) {
      R.jobs.show(row.job);
    } else {
      R.queue.open(row.id);
    }
  }

  O.clicks.hmJob = (id) => R.queue.open(id);
  O.clicks.hmNext = openScheduled;

  O.parts.run = {
    title: 'Running now',
    icon: 'play',
    about: 'Jobs that are running and how far they are',
    group: 'Automation',
    can: R.queue.canSee,
    html: () => O.section('Running now', '<div data-hm="run"></div>', `
      <span class="grow"></span>
      <span class="hm-says" data-hm="run-says"></span>`),
    draw: drawRunning,
    reader: jobs,
    peek() {
      const toLine = (job) => ['', job.name, `${job.done} of ${sizeOf(job)}`];
      return jobs.found ? O.firstThree(O.jobs.running, toLine, 'No jobs are running.') : jobs.problem;
    },
  };

  O.parts.next = {
    title: 'Coming up',
    icon: 'calendar',
    about: 'The next scheduled jobs',
    group: 'Automation',
    can: R.queue.canSee,
    open: ['Jobs', '#jobs', 'jobs.view'],
    draw: drawScheduled,
    reader: scheduled,
    peek() {
      const toLine = (row) => ['', row.name, nextText(row)];
      return scheduled.found ? O.firstThree(scheduled.found.rows, toLine, 'Nothing is scheduled.') : scheduled.problem;
    },
  };

  O.parts.pcs.reader = jobs;
  O.parts.needs.reader = jobs;
})();
