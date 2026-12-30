// a span of days for a list: ready ones, a number of days, or two dates
(() => {
  const R = window.RabbidLab;
  const { picker } = R;

  function midnight(daysBack = 0) {
    const day = new Date();
    day.setHours(0, 0, 0, 0);
    day.setDate(day.getDate() - daysBack);
    return day;
  }

  // until is the first moment after it, null is up to now
  picker.days = (number) => ({
    label: number === 1 ? 'Today' : `Last ${number} days`,
    since: midnight(number - 1),
    until: null,
  });

  function readySpans(most) {
    const yesterday = { label: 'Yesterday', since: midnight(1), until: midnight() };
    const longer = [...new Set([7, 30, most])].filter((number) => number <= most);
    return [picker.days(1), yesterday, ...longer.map(picker.days)];
  }

  function twoDates(from, to) {
    const short = (day) => day.toLocaleDateString([], { month: 'short', day: 'numeric' });
    const until = new Date(to);
    until.setDate(until.getDate() + 1);
    return {
      label: from.getTime() === to.getTime() ? short(from) : `${short(from)} to ${short(to)}`,
      since: from,
      until,
    };
  }

  // what a date box wants, in local time
  function dateValue(day) {
    const two = (number) => String(number).padStart(2, '0');
    return `${day.getFullYear()}-${two(day.getMonth() + 1)}-${two(day.getDate())}`;
  }

  function dateIn(input) {
    return input.value ? new Date(`${input.value}T00:00`) : null;
  }

  function spanHtml(spans, chosen, most) {
    const limits = `min="${dateValue(midnight(most))}" max="${dateValue(midnight())}"`;
    const days = /^Last (\d+) days$/.exec(chosen)?.[1] || 10;
    const span = ({ label }, index) => `
      <button type="button" class="am-link${label === chosen ? ' on' : ''}" data-range="${index}">
        <span class="ell">${label}</span>
      </button>`;
    return `
      <div class="am-links">${spans.map(span).join('')}</div>
      <div class="xpick-typed">
        <label>Last<input type="number" min="1" max="${most}" value="${days}" data-range-days aria-label="Number of days">days</label>
        <button type="button" class="small" data-range-go="days">Apply</button>
      </div>
      <div class="xpick-typed">
        <label>From<input type="date" ${limits} value="${dateValue(midnight(6))}" data-range-from aria-label="From"></label>
        <label>to<input type="date" ${limits} value="${dateValue(midnight())}" data-range-to aria-label="To"></label>
        <button type="button" class="small" data-range-go="dates">Apply</button>
      </div>`;
  }

  // now: the label in use. most: how many days back there is anything
  picker.range = (anchor, { key, now = '', most = 365, pick, right }) => {
    if (!picker.canOpen(key)) {
      return;
    }

    const { box } = picker;
    const spans = readySpans(most);

    function choose(span) {
      picker.close();
      pick(span);
    }

    function useDays() {
      const number = Math.round(Number(box.querySelector('[data-range-days]').value));
      if (number >= 1) {
        choose(picker.days(Math.min(most, number)));
      }
    }

    function useDates() {
      const from = dateIn(box.querySelector('[data-range-from]'));
      const to = dateIn(box.querySelector('[data-range-to]'));
      if (from && to) {
        choose(from <= to ? twoDates(from, to) : twoDates(to, from));
      }
    }

    picker.show(anchor, {
      kind: 'xpick-range',
      right,
      html: spanHtml(spans, now, most),
      handlers: {
        key,
        click: (event) => {
          const { range, rangeGo } = event.target.closest('button')?.dataset || {};
          if (range) {
            choose(spans[range]);
          } else if (rangeGo) {
            (rangeGo === 'days' ? useDays : useDates)();
          }
        },
        keydown: (event) => {
          if (event.key === 'Enter' && event.target.matches('input')) {
            event.preventDefault();
            (event.target.matches('[data-range-days]') ? useDays : useDates)();
          }
        },
      },
    });
  };
})();
