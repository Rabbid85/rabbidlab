// Days in the run window and in plans. They are the server's time, so a Date here only carries the numbers
(() => {
  const R = window.RabbidLab;

  // no time zone in it, so it's read as it's written
  const parse = (text) => new Date(text);

  function boxText(date) {
    const hours = String(date.getHours()).padStart(2, '0');
    const minutes = String(date.getMinutes()).padStart(2, '0');
    return `${R.ymd(date)}T${hours}:${minutes}`;
  }

  const longDay = (date) => date.toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' });

  R.person.days = { parse, boxText, longDay };
})();
