// The days in the run window. They are the server's time, so a Date here only carries the numbers
(() => {
  const P = window.RabbidLab.person;

  const START_HOUR = 7;
  const END_HOUR = 17;
  const FRIDAY = 5;

  const twoDigits = (number) => String(number).padStart(2, '0');
  // no time zone in it, so it's read as it's written
  const parse = (text) => new Date(text);

  function boxText(date) {
    const day = [date.getFullYear(), twoDigits(date.getMonth() + 1), twoDigits(date.getDate())].join('-');
    return `${day}T${twoDigits(date.getHours())}:${twoDigits(date.getMinutes())}`;
  }

  function plusDays(date, days) {
    const later = new Date(date);
    later.setDate(later.getDate() + days);
    return later;
  }

  const longDay = (date) => date.toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' });

  function dayAndTime(date) {
    const day = date.toLocaleDateString('en-US', { weekday: 'long', month: 'short', day: 'numeric' });
    // chrome puts a narrow space before AM
    const time = date.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' }).replace(/\s/, ' ');
    return `${day} at ${time}`;
  }

  // --- the days to choose from ---
  function atHour(date, hour) {
    return new Date(date.getFullYear(), date.getMonth(), date.getDate(), hour);
  }

  function nextWeekday(now, weekday, hour) {
    const day = atHour(plusDays(now, (weekday - now.getDay() + 7) % 7), hour);
    return day > now ? day : plusDays(day, 7);
  }

  function lastWorkday(year, month) {
    const day = new Date(year, month + 1, 0, END_HOUR);
    while (day.getDay() % 6 === 0) {
      day.setDate(day.getDate() - 1);
    }
    return day;
  }

  function endOfMonth(now) {
    const day = lastWorkday(now.getFullYear(), now.getMonth());
    return day > now ? day : lastWorkday(now.getFullYear(), now.getMonth() + 1);
  }

  const NOW = { key: 'now', label: 'Now', date: null };
  const PICK = { key: 'pick', label: 'Another date and time', date: null };

  function startDays(now) {
    return [
      NOW,
      { key: 'a', label: 'Tomorrow at 7:00 AM', date: atHour(plusDays(now, 1), START_HOUR) },
      { key: 'b', label: 'Monday at 7:00 AM', date: nextWeekday(now, 1, START_HOUR) },
      PICK,
    ];
  }

  function lastDays(now) {
    const today = atHour(now, END_HOUR);
    const isTodayLeft = today > now;
    const isFriday = now.getDay() === FRIDAY;
    return [
      NOW,
      isTodayLeft && { key: 'a', label: 'Today at 5:00 PM', date: today },
      // on a friday that's today
      !(isFriday && isTodayLeft) && { key: 'b', label: 'Friday at 5:00 PM', date: nextWeekday(now, FRIDAY, END_HOUR) },
      { key: 'c', label: 'Last working day of the month', date: endOfMonth(now) },
      PICK,
    ].filter(Boolean);
  }

  P.days = {
    parse,
    boxText,
    plusDays,
    longDay,
    dayAndTime,
    choices: (start, now) => (start === 'first' ? startDays(now) : lastDays(now)),
  };
})();
