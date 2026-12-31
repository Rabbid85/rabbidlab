// When something runs: now, a few times that fit what it is, or one they pick themselves
(() => {
  const R = window.RabbidLab;
  const { ymd, plusDays } = R;

  const MONDAY = 1;
  const FRIDAY = 5;
  const SATURDAY = 6;
  const START_OF_WORK = 8;
  const END_OF_WORK = 17;
  const EARLY = 6;
  const NIGHT = 22;
  const HOUR = 3600000;

  const atHour = (date, hour) => new Date(date.getFullYear(), date.getMonth(), date.getDate(), hour);
  const isWeekend = (date) => date.getDay() % 6 === 0;

  // today counts when it's that day
  const nextWeekday = (date, weekday) => plusDays(date, (weekday - date.getDay() + 7) % 7);

  function firstWorkday(year, month) {
    let day = new Date(year, month, 1);
    while (isWeekend(day)) {
      day = plusDays(day, 1);
    }
    return day;
  }

  function lastWorkday(year, month) {
    let day = new Date(year, month + 1, 0);
    while (isWeekend(day)) {
      day = plusDays(day, -1);
    }
    return day;
  }

  // chrome puts a narrow space before AM
  const clock = (date) => date.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' }).replace(/\s/, ' ');

  function dayAndTime(date) {
    const day = date.toLocaleDateString('en-US', { weekday: 'long', month: 'short', day: 'numeric' });
    return `${day} at ${clock(date)}`;
  }

  function label(date, now) {
    if (ymd(date) === ymd(now)) {
      return `${date.getHours() > END_OF_WORK ? 'Tonight' : 'Today'} at ${clock(date)}`;
    }
    return ymd(date) === ymd(plusDays(now, 1)) ? `Tomorrow at ${clock(date)}` : dayAndTime(date);
  }

  // first is somebody's start date, last their last day, hand is a job someone runs
  function timesFor(kind, now) {
    const tomorrow = plusDays(now, 1);
    const year = now.getFullYear();
    const month = now.getMonth();
    if (kind === 'first') {
      return [tomorrow, nextWeekday(tomorrow, MONDAY), firstWorkday(year, month + 1)].map((day) => atHour(day, START_OF_WORK));
    }
    if (kind === 'last') {
      return [now, tomorrow, nextWeekday(now, FRIDAY), lastWorkday(year, month)].map((day) => atHour(day, END_OF_WORK));
    }
    return [atHour(now, NIGHT), atHour(tomorrow, EARLY), atHour(nextWeekday(tomorrow, SATURDAY), NIGHT)];
  }

  function choices(kind, now = new Date()) {
    const times = new Map();
    for (const date of timesFor(kind, now).filter((time) => time > now).sort((a, b) => a - b)) {
      times.set(date.getTime(), { key: `${ymd(date)} ${date.getHours()}`, label: label(date, now), date });
    }
    const soon = kind === 'hand' ? [{ key: 'hour', label: 'In 1 hour', date: new Date(now.getTime() + HOUR) }] : [];
    return [
      { key: 'now', label: 'Now', date: null },
      ...soon,
      ...times.values(),
      { key: 'pick', label: 'Pick a date and time', date: null },
    ];
  }

  // the half hour it is, or the next one
  function halfHour(date) {
    const minutes = Math.ceil(date.getMinutes() / 30) * 30;
    return new Date(date.getFullYear(), date.getMonth(), date.getDate(), date.getHours(), minutes);
  }

  R.runTimes = { choices, dayAndTime, halfHour };
})();
