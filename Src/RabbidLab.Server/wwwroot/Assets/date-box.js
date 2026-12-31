// The app's own date and time boxes. The day is in a hidden input, so a page reads it like any other box
(() => {
  const R = window.RabbidLab;
  const { esc, svg, ymd, plusDays } = R;

  const WEEKDAYS = ['Su', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa'];
  const ARROWS = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
  const FAR_AWAY = 300 * 86400000; // from here a day needs its year
  const EDGE = 8; // from the side of the window
  const SAME_CLICK = 350;

  const calendar = document.createElement('div');
  calendar.className = 'calendar';
  calendar.setAttribute('popover', 'auto');
  document.body.append(calendar);

  let opened = null; // { box, button, input, first, last, today, month, isYear }
  let closed = { button: null, at: 0 };

  // without the time it would be read as UTC
  const parse = (text) => new Date(`${text}T00:00`);
  const monthStart = (date, months = 0) => new Date(date.getFullYear(), date.getMonth() + months, 1);

  function dayText(text) {
    const date = parse(text);
    const isFar = Math.abs(date - Date.now()) > FAR_AWAY;
    return date.toLocaleDateString([], { weekday: 'short', month: 'short', day: 'numeric', year: isFar ? 'numeric' : undefined });
  }

  // --- the boxes ---
  // attributes go on the input that has the day. today is the server's, when that is the one that counts
  function dateBox({ attributes, value = '', label, min = '', max = '', today = '', canClear = false, isOff = false }) {
    const text = value ? dayText(value) : 'Select a date';
    const limits = `data-first="${min}" data-last="${max}" data-today="${today}"${canClear ? ' data-clear' : ''}`;
    const state = `class="${value ? '' : 'empty'}"${isOff ? ' disabled' : ''}`;
    return `
      <span class="datebox" data-label="${esc(label)}" ${limits}>
        <button type="button" ${state} data-date-open aria-haspopup="dialog" aria-label="${esc(`${label}: ${text}`)}">
          <span>${esc(text)}</span>
          ${svg('calendar')}
        </button>
        <input type="hidden" ${attributes} value="${esc(value)}">
      </span>`;
  }

  // every half hour. another time that was saved before stays in the list, and what is over can't be picked
  function timeBox({ attributes, value, label, over = '', isOff = false }) {
    const times = [...R.halfHours];
    if (!times.some(([time]) => time === value)) {
      times.push([value, R.clock(`2000-01-01T${value}`)]);
      times.sort(([a], [b]) => a.localeCompare(b));
    }
    const options = times.map(([time, text]) => {
      const state = `${time === value ? ' selected' : ''}${over && time <= over ? ' disabled' : ''}`;
      return `<option value="${time}"${state}>${text}</option>`;
    });
    return `<select ${attributes} aria-label="${esc(label)}"${isOff ? ' disabled' : ''}>${options.join('')}</select>`;
  }

  // --- the calendar ---
  const canPick = (day) => (!opened.first || day >= opened.first) && (!opened.last || day <= opened.last);

  // none of the days in these months can be picked
  function isOut(start, months) {
    const end = plusDays(monthStart(start, months), -1);
    return (opened.first && ymd(end) < opened.first) || (opened.last && ymd(start) > opened.last);
  }

  function stepButton(months, label) {
    const { month, isYear } = opened;
    const isOff = isYear ? isOut(new Date(month.getFullYear() + months / 12, 0, 1), 12) : isOut(monthStart(month, months), 1);
    const names = `calendar-step${months < 0 ? ' back' : ''}`;
    const attributes = `data-date-step="${months}" data-tip="${label}" aria-label="${label}"${isOff ? ' disabled' : ''}`;
    return `
      <button type="button" class="${names}" ${attributes}>
        ${svg('right')}
      </button>`;
  }

  function headHtml(title, months, unit) {
    return `
      <header>
        <button type="button" class="calendar-title" data-date-title aria-expanded="${opened.isYear}">${esc(title)}</button>
        ${stepButton(-months, `Previous ${unit}`)}
        ${stepButton(months, `Next ${unit}`)}
      </header>`;
  }

  function dayButton(date) {
    if (date.getMonth() !== opened.month.getMonth()) {
      return '<span></span>';
    }
    const day = ymd(date);
    const names = [day === opened.input.value && 'on', day === opened.today && 'today'].filter(Boolean).join(' ');
    return `
      <button type="button" class="${names}" data-date-day="${day}" aria-label="${esc(dayText(day))}"${canPick(day) ? '' : ' disabled'}>
        ${date.getDate()}
      </button>`;
  }

  function monthHtml() {
    const { month } = opened;
    const daysInMonth = plusDays(monthStart(month, 1), -1).getDate();
    const weeks = Math.ceil((month.getDay() + daysInMonth) / 7);
    const cells = Array.from({ length: weeks * 7 }, (_, index) => dayButton(plusDays(month, index - month.getDay())));
    const title = month.toLocaleDateString([], { month: 'long', year: 'numeric' });
    return `
      ${headHtml(title, 1, 'month')}
      <div class="calendar-week">${WEEKDAYS.map((day) => `<span>${day}</span>`).join('')}</div>
      <div class="calendar-days">${cells.join('')}</div>`;
  }

  function monthButton(index) {
    const start = new Date(opened.month.getFullYear(), index, 1);
    const isOn = opened.input.value.startsWith(ymd(start).slice(0, 7));
    return `
      <button type="button" class="${isOn ? 'on' : ''}" data-date-month="${index}"${isOut(start, 1) ? ' disabled' : ''}>
        ${esc(start.toLocaleDateString([], { month: 'short' }))}
      </button>`;
  }

  function yearHtml() {
    const months = Array.from({ length: 12 }, (_, index) => monthButton(index));
    return `
      ${headHtml(String(opened.month.getFullYear()), 12, 'year')}
      <div class="calendar-months">${months.join('')}</div>`;
  }

  // joined to its box, and above it when there's no room below
  function place() {
    const button = opened.button.getBoundingClientRect();
    const { offsetWidth: width, offsetHeight: height } = calendar;
    const isAbove = button.bottom + height > innerHeight - EDGE && button.top - height > EDGE;
    const top = isAbove ? button.top - height + 1 : button.bottom - 1;
    calendar.style.setProperty('left', `${Math.max(EDGE, Math.min(button.left, innerWidth - width - EDGE))}px`);
    calendar.style.setProperty('top', `${top}px`);
    calendar.classList.toggle('above', isAbove);
    opened.box.classList.toggle('above', isAbove);
  }

  // focus is the button that has the keyboard afterwards
  function draw(focus) {
    const canClear = opened.box.dataset.clear !== undefined && opened.input.value;
    calendar.innerHTML = `
      ${opened.isYear ? yearHtml() : monthHtml()}
      ${canClear ? '<button type="button" class="calendar-clear" data-date-day="">Clear date</button>' : ''}`;
    place();
    calendar.querySelector(focus)?.focus({ preventScroll: true });
  }

  function open(button) {
    // this click is the one that just closed it
    if (closed.button === button && performance.now() - closed.at < SAME_CLICK) {
      return;
    }

    const box = button.closest('.datebox');
    const input = box.querySelector('input');
    const { first, last } = box.dataset;
    const today = box.dataset.today || ymd(new Date());
    let day = input.value || today;
    if (!input.value && first && day < first) {
      day = first;
    }
    opened = { box, button, input, first, last, today, month: monthStart(parse(day)), isYear: false };

    // a window only takes clicks inside itself, and a menu closes when they are outside of it
    const home = button.closest('[popover], dialog') || document.body;
    if (calendar.parentNode !== home) {
      home.append(calendar);
    }
    calendar.showPopover();
    box.classList.add('open');
    draw(`[data-date-day="${day}"]`);
  }

  function close() {
    if (opened) {
      calendar.hidePopover();
    }
  }

  calendar.addEventListener('beforetoggle', ({ newState }) => {
    if (newState === 'closed' && opened) {
      closed = { button: opened.button, at: performance.now() };
      opened.box.classList.remove('open', 'above');
      opened = null;
    }
  });

  function choose(day) {
    const { box, button, input } = opened;
    const text = day ? dayText(day) : 'Select a date';
    calendar.hidePopover();
    input.value = day;
    button.classList.toggle('empty', !day);
    button.querySelector('span').textContent = text;
    button.setAttribute('aria-label', `${box.dataset.label}: ${text}`);
    button.focus({ preventScroll: true });
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }

  calendar.addEventListener('click', ({ target }) => {
    const { dateDay, dateMonth, dateStep } = target.closest('button')?.dataset || {};
    if (dateDay !== undefined) {
      choose(dateDay);
    } else if (dateMonth) {
      opened.month = new Date(opened.month.getFullYear(), Number(dateMonth), 1);
      opened.isYear = false;
      draw('[data-date-title]');
    } else if (dateStep) {
      opened.month = monthStart(opened.month, Number(dateStep));
      draw(`[data-date-step="${dateStep}"]`);
    } else if (target.closest('[data-date-title]')) {
      opened.isYear = !opened.isYear;
      draw('[data-date-title]');
    }
  });

  calendar.addEventListener('keydown', (event) => {
    const { dateDay } = event.target.dataset;
    if (!dateDay || !ARROWS[event.key]) {
      return;
    }

    event.preventDefault();
    const day = plusDays(parse(dateDay), ARROWS[event.key]);
    if (canPick(ymd(day))) {
      opened.month = monthStart(day);
      draw(`[data-date-day="${ymd(day)}"]`);
    }
  });

  document.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-date-open]');
    if (button) {
      open(button);
    }
  });
  addEventListener('scroll', close, { capture: true, passive: true });
  addEventListener('resize', close);

  Object.assign(R, {
    dateBox,
    timeBox,
    // input is the hidden one of a date box
    openDate: (input) => open(input.closest('.datebox').querySelector('button')),
  });
})();
