// Toasts: what an action came to, in one spot of the page. Type, place and how long are each person's own, or the lab's.
(() => {
  const R = window.RabbidLab;
  const { $, esc, saved, svg } = R;
  const STANDARD = { type: 'stack', at: 'tc', secs: 8, errors: true };
  const MOST = { stack: 3, cards: 4, deck: 6 }; // shown at once
  const PLACES = ['tl', 'tc', 'tr', 'bl', 'bc', 'br'];
  const TIMES = [3, 5, 8, 15, 0];
  const SHOWN = '.tst:not(.out)';
  const ICONS = { ok: 'check', bad: 'x', warn: 'alert' };
  const FLASK = `
    <svg class="all-flask" viewBox="0 0 24 24" aria-hidden="true">
      <path class="liquid" d="M6.6 15.2h10.8l2 3.2A1.7 1.7 0 0 1 17.9 21H6.1a1.7 1.7 0 0 1-1.5-2.6z"/>
      <path d="M9 3h6M10 3v6.2L4.6 18.4A1.7 1.7 0 0 0 6.1 21h11.8a1.7 1.7 0 0 0 1.5-2.6L14 9.2V3"/>
    </svg>`;

  let box = null;
  let placing = 0;
  const toasts = new WeakMap(); // element -> { key, run, changes, seconds, left, at }

  function settings() {
    const own = saved('rabbidlab.toast') || {};
    // older versions kept a style instead
    if (own.style && !own.type) {
      own.type = own.style === 'card' ? 'cards' : 'stack';
    }

    const { type, at, secs, errors } = { ...STANDARD, ...window.RabbidLabBrand.now.look?.toast, ...own };
    return {
      type: type in MOST ? type : STANDARD.type,
      at: PLACES.includes(at) ? at : STANDARD.at,
      secs: TIMES.includes(Number(secs)) ? Number(secs) : STANDARD.secs,
      errors: errors !== false,
    };
  }

  function shown() {
    return box ? [...box.querySelectorAll(SHOWN)] : [];
  }

  // in the middle of the page, not of the window with the sidebar
  function place() {
    const page = document.querySelector('.main').getBoundingClientRect();
    const offer = $('herebar');
    const top = offer.hidden ? page.top : offer.getBoundingClientRect().bottom;
    box.style.setProperty('--toast-l', `${page.left + 24}px`);
    box.style.setProperty('--toast-m', `${page.left + page.width / 2}px`);
    box.style.setProperty('--toast-t', `${top + 16}px`);
  }

  function placeSoon() {
    if (placing || !box.firstElementChild) {
      return;
    }

    placing = requestAnimationFrame(() => {
      placing = 0;
      place();
    });
  }

  function close(element) {
    if (!element.isConnected || element.classList.contains('out')) {
      return;
    }

    element.classList.add('out');
    setTimeout(() => {
      element.remove();
      arrange();
    }, 220);
  }

  function clickBox(event) {
    if (event.target.closest('.tst-more')) {
      box.querySelectorAll('.tst-hide').forEach(close);
      return;
    }

    const element = event.target.closest('.tst');
    const isAction = !!event.target.closest('.tst-act');
    if (!element || (!isAction && !event.target.closest('.tst-x'))) {
      return;
    }

    const { run } = toasts.get(element);
    if (isAction && run) {
      event.preventDefault();
      run();
    }
    close(element);
  }

  function makeBox() {
    box = document.createElement('div');
    box.setAttribute('aria-label', 'Notifications');
    box.addEventListener('click', clickBox);
    document.body.append(box);
    document.addEventListener('visibilitychange', () => {
      if (document.hidden) {
        wasAway = true;
      } else {
        countDown();
      }
    });
    new ResizeObserver(placeSoon).observe(document.querySelector('.main'));
    window.addEventListener('resize', placeSoon);
  }

  function prepareBox() {
    if (!box) {
      makeBox();
    }
    const { type, at } = settings();
    box.className = `toasts t-${type} at-${at}${at[0] === 'b' ? ' up' : ''}`;
    place();
  }

  // the newest in front, two behind it, and "+2" for the rest
  function arrangeDeck(elements) {
    const deck = elements.slice(0, MOST.deck);
    elements.slice(MOST.deck).forEach(close);

    const front = deck[0]?.offsetHeight || 48;
    let top = 0;
    deck.forEach((element, index) => {
      element.style.setProperty('--i', String(index));
      element.style.setProperty('--y', `${top}px`);
      element.classList.toggle('back', index > 0);
      top += Math.max(element.offsetHeight, element.scrollHeight) + 8;
    });
    box.style.setProperty('--tst-fh', `${front}px`);
    box.style.setProperty('--tst-h', `${front + Math.min(deck.length - 1, 2) * 10}px`);
    box.style.setProperty('--tst-open', `${top}px`);

    const behind = deck.length - 1;
    if (behind > 0) {
      deck[0].querySelector('.tst-x').insertAdjacentHTML('beforebegin', `
        <span class="tst-n" data-tip="${behind} more. Point at the toast to see them.">+${behind}</span>`);
    }
  }

  function arrangeStack(elements, most) {
    elements.forEach((element, index) => {
      element.classList.remove('back');
      element.classList.toggle('tst-hide', index >= most);
    });

    const hidden = elements.length - most;
    if (hidden > 0) {
      box.insertAdjacentHTML('beforeend', `<button type="button" class="tst-more">${hidden} more · Clear</button>`);
    }
  }

  function arrange() {
    const { type } = settings();
    for (const old of box.querySelectorAll('.tst-n, .tst-more')) {
      old.remove();
    }

    if (type === 'deck') {
      arrangeDeck(shown());
    } else {
      arrangeStack(shown(), MOST[type]);
    }
  }

  // the line along the foot is the clock. It stops while the tab is in the background, and catches up after
  let clock = 0;
  let wasAway = false;

  function countDown() {
    const now = Date.now();
    const timed = shown().filter((element) => element.classList.contains('timed'));
    const isAway = document.hidden || wasAway;
    const isDeckHeld = box.matches('.t-deck:hover');
    for (const element of timed) {
      const toast = toasts.get(element);
      const line = element.querySelector('.tst-bar i').getAnimations()[0];
      if (line && !isAway) {
        toast.left = toast.seconds * 1000 - (line.currentTime || 0);
      } else if (isAway || !(isDeckHeld || element.matches(':hover'))) {
        toast.left -= now - toast.at;
      }
      toast.at = now;

      if (toast.left <= 0) {
        close(element);
      } else if (line && isAway) {
        line.currentTime = toast.seconds * 1000 - toast.left;
      }
    }

    wasAway = document.hidden;
    if (!timed.length) {
      clearInterval(clock);
      clock = 0;
    }
  }

  function toneOf({ tone, stay }) {
    if (tone === 'warn' || tone === 'bad') {
      return tone;
    }
    return stay ? 'work' : 'ok';
  }

  function actionHtml(action) {
    return `
      <span class="tst-acts">
        <a class="tst-act" href="${esc(action.href || '#')}">${esc(action.label)}</a>
      </span>`;
  }

  // what is still being worked on stays, and errors too for whoever wants that
  function secondsFor(tone) {
    const { secs, errors } = settings();
    const stays = tone === 'work' || (tone !== 'ok' && errors);
    return stays ? 0 : secs;
  }

  function draw(element, { title, text, action, key, ...look }) {
    const tone = toneOf(look);
    const seconds = secondsFor(tone);
    element.dataset.tone = tone;
    element.setAttribute('role', tone === 'warn' || tone === 'bad' ? 'alert' : 'status');
    element.innerHTML = `
      <span class="tst-ic">${tone === 'work' ? FLASK : svg(ICONS[tone])}</span>
      <span class="tst-tx">
        ${title ? `<b>${esc(title)}</b>` : ''}
        ${text ? `<span>${esc(text)}</span>` : ''}
      </span>
      ${action ? actionHtml(action) : ''}
      <button type="button" class="tst-x" aria-label="Close">${svg('x')}</button>
      <span class="tst-bar"><i></i></span>`;
    element.classList.toggle('timed', seconds > 0);
    toasts.set(element, {
      key,
      run: action?.run,
      changes: action?.changes, // an Undo goes once they're undone somewhere else
      seconds,
      left: seconds * 1000,
      at: Date.now(),
    });

    if (seconds) {
      element.style.setProperty('--toast-s', `${seconds}s`);
      clock ||= setInterval(countDown, 500);
      element.querySelector('.tst-bar i').addEventListener('animationend', () => close(element), { once: true });
    }
  }

  function working() {
    return shown().find((element) => element.dataset.tone === 'work');
  }

  // the end of long work takes the place of its toast, and the same words again only renew the one that's there
  function toast(title, text = '', { stay = false, tone = '', action = null } = {}) {
    prepareBox();
    const key = `${tone}\n${title}\n${text}`;
    const inWork = working();
    const same = inWork ? null : shown().find((element) => toasts.get(element).key === key);
    const element = inWork || same || document.createElement('div');
    draw(element, { title, text, action, key, tone, stay });

    if (element.isConnected) {
      element.className = `tst${element.classList.contains('timed') ? ' timed' : ''}`;
    } else {
      element.classList.add('tst');
    }
    if (!inWork) {
      box.prepend(element);
    }
    if (!stay && (inWork || same)) {
      // starts the flash again when it's still flashing
      void element.offsetWidth;
      element.classList.add('flash');
    }
    arrange();
  }

  // cancelled, so there's nothing to say
  function closeWorking() {
    const element = working();
    if (element) {
      close(element);
    }
  }

  // the settings changed, toasts already up follow
  function settle() {
    if (box) {
      prepareBox();
      arrange();
    }
  }

  document.addEventListener('rabbidlab:undone', (event) => {
    const undone = event.detail?.ids || [];
    for (const element of shown()) {
      const { changes } = toasts.get(element);
      if (changes?.every((id) => undone.includes(id))) {
        element.querySelector('.tst-acts')?.remove();
      }
    }
  });

  Object.assign(R, {
    toast,
    toasts: {
      settings,
      settle,
      closeWorking,
    },
  });
})();
