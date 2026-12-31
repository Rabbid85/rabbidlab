// Dates and times as every page writes them. No date is empty text, and "never" where somebody would ask.
(() => {
  const R = window.RabbidLab;
  const MINUTES_IN_A_DAY = 1440;

  function toMs(iso) {
    return iso ? new Date(iso).getTime() : 0;
  }

  function day(iso) {
    return iso ? new Date(iso).toLocaleDateString([], { dateStyle: 'medium' }) : '';
  }

  function clock(iso) {
    return iso ? new Date(iso).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : '';
  }

  function stamp(iso) {
    return iso ? new Date(iso).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : '';
  }

  function when(iso) {
    return stamp(iso) || 'never';
  }

  // what a date box wants
  function ymd(date) {
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const dayOfMonth = String(date.getDate()).padStart(2, '0');
    return `${date.getFullYear()}-${month}-${dayOfMonth}`;
  }

  function plusDays(date, days) {
    const later = new Date(date);
    later.setDate(later.getDate() + days);
    return later;
  }

  function midnight(date) {
    return new Date(date).setHours(0, 0, 0, 0);
  }

  // -1 is yesterday, 0 today, 1 tomorrow
  function daysFromToday(date) {
    return Math.round((midnight(date) - midnight(Date.now())) / 86400000);
  }

  // Nov 3
  function shortDate(date) {
    return new Date(date).toLocaleDateString([], { month: 'short', day: 'numeric' });
  }

  // Today, Yesterday or Nov 3
  function dayWord(iso) {
    const date = new Date(iso);
    const isThisYear = date.getFullYear() === new Date().getFullYear();
    const written = { month: 'short', day: 'numeric', year: isThisYear ? undefined : 'numeric' };
    return { 0: 'Today', '-1': 'Yesterday' }[daysFromToday(date)] || date.toLocaleDateString([], written);
  }

  function dayAndTime(iso) {
    return `${dayWord(iso)} ${clock(iso)}`;
  }

  function minutesSince(iso) {
    return Math.max(0, Math.round((Date.now() - toMs(iso)) / 60000));
  }

  function amount(number, unit) {
    return `${number} ${unit}${number === 1 ? '' : 's'}`;
  }

  // 5 min ago, 3 hours ago, Yesterday, 12 days ago
  function since(iso) {
    if (!iso) {
      return '';
    }

    const minutes = minutesSince(iso);
    if (minutes < 1) {
      return 'Just now';
    }
    if (minutes < 60) {
      return `${minutes} min ago`;
    }
    if (minutes < MINUTES_IN_A_DAY) {
      return `${amount(Math.round(minutes / 60), 'hour')} ago`;
    }

    const days = -daysFromToday(iso);
    return days === 1 ? 'Yesterday' : `${days} days ago`;
  }

  // Today, Yesterday, 12 days ago, then the date
  function daysAgo(iso, never = 'Never') {
    if (!iso) {
      return never;
    }

    const days = -daysFromToday(iso);
    if (days < 1) {
      return 'Today';
    }
    if (days === 1) {
      return 'Yesterday';
    }
    return days < 60 ? `${days} days ago` : day(iso);
  }

  // Now, 5 min ago, 3:40 PM, then the date with its time
  function shortAgo(iso) {
    const seconds = Math.round((Date.now() - toMs(iso)) / 1000);
    if (seconds < 60) {
      return 'Now';
    }
    if (seconds < 3600) {
      return `${Math.floor(seconds / 60)} min ago`;
    }
    return daysFromToday(iso) === 0 ? clock(iso) : when(iso);
  }

  // 5 hours, 3 days
  function howLong(iso) {
    const minutes = minutesSince(iso);
    if (minutes < 60) {
      return amount(minutes, 'minute');
    }
    if (minutes < 2 * MINUTES_IN_A_DAY) {
      return amount(Math.round(minutes / 60), 'hour');
    }
    return amount(Math.round(minutes / MINUTES_IN_A_DAY), 'day');
  }

  Object.assign(R, {
    toMs,
    day,
    clock,
    stamp,
    when,
    ymd,
    plusDays,
    daysFromToday,
    shortDate,
    dayWord,
    dayAndTime,
    since,
    daysAgo,
    shortAgo,
    howLong,
  });
})();
