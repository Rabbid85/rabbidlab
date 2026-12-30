// the left side of the card: the time, the day so far and a quote
(() => {
  const { $ } = window.RabbidLabSignIn;
  const Quotes = window.RabbidLabQuotes;

  const ink = document.createElement('canvas').getContext('2d');

  let quotes = [];
  let quoteAt = -1;
  let quoteSettings = '';

  function drawTime(now) {
    const parts = new Intl.DateTimeFormat([], { hour: 'numeric', minute: '2-digit' }).formatToParts(now);
    const time = $('side-time');
    time.textContent = parts
      .filter((part) => part.type !== 'dayPeriod')
      .map((part) => part.value)
      .join('')
      .trim();

    // big digits have air on their left, a 2 more than a 1, without this it isn't in line with the date
    const style = getComputedStyle(time);
    ink.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
    const air = ink.measureText(time.textContent[0] || '0').actualBoundingBoxLeft;
    time.style.marginLeft = `${Math.min(0, air)}px`;
  }

  function drawClock() {
    const now = new Date();
    drawTime(now);
    $('side-date').textContent = now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });

    const minutes = now.getHours() * 60 + now.getMinutes();
    const percent = Math.round((minutes / 1440) * 100);
    $('side-day-fill').style.width = `${percent}%`;
    $('side-day-text').textContent = `${now.toLocaleDateString([], { weekday: 'long' })} · ${percent}% of the day elapsed`;

    setTimeout(drawClock, 60000 - (Date.now() % 60000) + 50);
  }

  function putQuote(index) {
    const figure = $('side-quote');
    quoteAt = index;
    figure.hidden = index < 0;
    if (index < 0) {
      return;
    }

    const [text, by] = quotes[index];
    $('quote-text').textContent = text;
    $('quote-by').textContent = by || '';
    figure.classList.remove('swap');
  }

  function showNextQuote() {
    const next = Quotes.pick(quotes, 'visit', quoteAt);
    $('side-quote').classList.add('swap');
    setTimeout(() => putQuote(next), 200);
  }

  // the server mostly says the same as the browser kept, then the quote on screen stays
  function showQuotes(brand) {
    const settings = JSON.stringify([brand.quote, brand.quoteKind, brand.quotes]);
    if (settings === quoteSettings) {
      return;
    }

    quoteSettings = settings;
    quotes = brand.quote === 'off' ? [] : Quotes.list(brand.quoteKind, brand.quotes);
    putQuote(Quotes.pick(quotes, brand.quote));
  }

  function startSide() {
    drawClock();
    $('quote-next').addEventListener('click', showNextQuote);
  }

  Object.assign(window.RabbidLabSignIn, { startSide, showQuotes });
})();
