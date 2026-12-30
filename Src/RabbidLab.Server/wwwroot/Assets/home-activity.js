// Overview: what was done last, and by whom
(() => {
  const R = window.RabbidLab;
  const O = R.overview;
  const A = R.activity;
  const { esc, svg, has, get, clock, daysFromToday, shortDate } = R;

  const TONES = { ok: '', warning: 'warn' };

  const news = O.makeReader({
    ids: ['news'],
    read: async () => (await get('/api/activity/find?count=6')).entries,
    every: 30000,
    draw,
  });

  const toneOf = (entry) => TONES[entry.result] ?? 'bad';
  const timeOf = (entry) => (daysFromToday(entry.at) === 0 ? clock(entry.at) : shortDate(entry.at));

  function entryLine(entry) {
    const { icon } = A.KINDS[A.kindOf(entry.area)];
    return `
      <a class="hm-news" href="#activity">
        <i class="${toneOf(entry)}">${svg(icon)}</i>
        <span>
          <b>${esc(entry.title)}</b>
          <small>${esc(R.personName(entry.by))}</small>
        </span>
        <time>${esc(timeOf(entry))}</time>
      </a>`;
  }

  function draw() {
    const place = O.readyPlace('news', news, 5);
    if (place) {
      O.write(place.element, news.found.map(entryLine).join('') || O.none('No activity yet.'));
    }
  }

  O.parts.news = {
    title: 'Recent activity',
    icon: 'activity',
    about: 'What was done last, and by whom',
    group: 'Activity',
    can: () => has('activity.view'),
    draw,
    reader: news,
    peek() {
      const toLine = (entry) => [toneOf(entry), entry.title, timeOf(entry)];
      return news.found ? O.firstThree(news.found, toLine, 'No activity yet.') : news.problem;
    },
  };
})();
