// A job's own page: when it runs, and the next few times
(() => {
  const R = window.RabbidLab;
  const J = R.jobs;
  const { esc } = R;

  const EVERY = { m5: 5, m15: 15, hour: 60 };
  const DAILY = ['day', 'weekdays', 'week', 'month'];
  const SHOWN = 3;
  // far enough to find any day of the month
  const DAYS_AHEAD = 400;

  // --- the next times, the same way JobSchedule.cs works them out ---
  function everyFewMinutes(job, now) {
    const every = EVERY[job.when];
    const midnight = new Date(now).setHours(0, 0, 0, 0);
    const today = now.getHours() * 60 + now.getMinutes();
    const first = (Math.floor(today / every) + 1) * every;
    return Array.from({ length: SHOWN }, (_, index) => new Date(midnight + (first + index * every) * 60000));
  }

  function fitsMonthDay(job, date) {
    if (job.monthDay === 'last') {
      const tomorrow = new Date(date.getFullYear(), date.getMonth(), date.getDate() + 1);
      return tomorrow.getDate() === 1;
    }
    if (job.monthDay === '2tue') {
      return date.getDay() === 2 && date.getDate() >= 8 && date.getDate() <= 14;
    }
    return date.getDate() === Number(job.monthDay);
  }

  function fitsDay(job, date) {
    switch (job.when) {
      case 'weekdays':
        return date.getDay() > 0 && date.getDay() < 6;
      case 'week':
        return date.getDay() === Number(job.day);
      case 'month':
        return fitsMonthDay(job, date);
      default:
        return true;
    }
  }

  function onDays(job, now) {
    const [hours, minutes] = (job.at || '00:00').split(':').map(Number);
    const times = [];
    for (let day = 0; times.length < SHOWN && day < DAYS_AHEAD; day += 1) {
      const date = new Date(now.getFullYear(), now.getMonth(), now.getDate() + day, hours, minutes);
      if (date > now && fitsDay(job, date)) {
        times.push(date);
      }
    }
    return times;
  }

  function nextTimes(job) {
    const now = new Date();
    if (job.when === 'once') {
      const date = new Date(`${job.date}T${job.at}`);
      return date > now ? [date] : [];
    }

    let times = [];
    if (EVERY[job.when]) {
      times = everyFewMinutes(job, now);
    } else if (DAILY.includes(job.when)) {
      times = onDays(job, now);
    }

    if (job.ends === 'date') {
      return times.filter((date) => R.ymd(date) <= job.until);
    }
    if (job.ends === 'count') {
      return times.slice(0, job.times);
    }
    return times;
  }

  // --- the form, boxes inside a sentence ---
  function dropdown(name, job, label, choices = J.CHOICES[name]) {
    return J.dropdown(name, choices, job[name], label);
  }

  function dateBox(name, job, label) {
    return R.dateBox({ attributes: `data-jb-f="${name}"`, value: job[name], label, min: R.ymd(new Date()) });
  }

  const word = (text) => `<span>${text}</span>`;

  function dayBoxes(job) {
    switch (job.when) {
      case 'once':
        return [word('on'), dateBox('date', job, 'Day')];
      case 'week':
        return [word('on'), dropdown('day', job, 'Day of the week')];
      case 'month':
        return [word('on'), dropdown('monthDay', job, 'Day of the month')];
      default:
        return [];
    }
  }

  function endBoxes(job) {
    if (!J.repeats(job.when)) {
      return [];
    }

    const boxes = [word('and it ends'), dropdown('ends', job, 'When it stops')];
    if (job.ends === 'date') {
      boxes.push(dateBox('until', job, 'Last day'));
    }
    if (job.ends === 'count') {
      boxes.push(
        `<input type="number" data-jb-f="times" value="${esc(job.times)}" min="1" max="9999" class="jb-times" aria-label="Runs">`,
        word('runs'));
    }
    return boxes;
  }

  const timeOf = (date) => date.toTimeString().slice(0, 5);

  function timeBox(job) {
    if (job.when !== 'once' && !DAILY.includes(job.when)) {
      return [];
    }
    const now = new Date();
    const isToday = job.when === 'once' && job.date === R.ymd(now);
    const over = isToday ? timeOf(now) : '';
    return [word('at'), R.timeBox({ attributes: 'data-jb-f="at"', value: job.at, label: 'Time', over })];
  }

  function shortTime(date) {
    return date.toLocaleString([], {
      weekday: 'short',
      month: 'short',
      day: 'numeric',
      hour: 'numeric',
      minute: '2-digit',
    });
  }

  function nextRuns(job, form) {
    if (job.when === 'now') {
      return `<span>Runs</span><b>${form.runsWhen}</b>`;
    }
    if (job.when === 'hand') {
      return '<span>Runs</span><b>When someone selects Run now, or a workflow runs it</b>';
    }

    const times = nextTimes(job);
    if (!times.length) {
      return '<span>Runs</span><b>Not again: pick a time to come</b>';
    }
    return `<span>Next runs</span>${times.map((date) => `<b>${esc(shortTime(date))}</b>`).join('')}`;
  }

  // --- once: now, at a time that fits, or one they pick ---
  function startBoxes(job) {
    const choices = R.runTimes.choices('hand').map(({ key, label }) => [key, label]);
    const isListed = choices.some(([key]) => key === job.start);
    const start = job.when === 'now' ? 'now' : (isListed && job.start) || 'pick';
    const list = J.dropdown('start', choices, start, 'Schedule');
    return start === 'pick' ? [list, ...dayBoxes(job), ...timeBox(job)] : [list];
  }

  // start is only for the list, the server gets the date and the time
  function changeStart(job, start) {
    job.start = start;
    job.when = start === 'now' ? 'now' : 'once';
    const { date } = R.runTimes.choices('hand').find(({ key }) => key === start);
    if (date) {
      job.date = R.ymd(date);
      job.at = timeOf(date);
    }
  }

  function schedulePart(job, form) {
    const boxes = form.onlyOnce ? startBoxes(job) : [
      dropdown('when', job, 'Schedule'),
      ...dayBoxes(job),
      ...timeBox(job),
      ...endBoxes(job),
    ];
    return `
      <div class="jb-sentence">${boxes.join('')}</div>
      <div class="jb-next">${nextRuns(job, form)}</div>`;
  }

  Object.assign(J, {
    schedulePart,
    changeStart,
    hasTime: (job) => job.when === 'once' || DAILY.includes(job.when),
  });
})();
