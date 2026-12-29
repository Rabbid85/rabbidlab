// How your links are doing: the words beside the page's name, and the checks under the groups
(() => {
  const R = window.RabbidLab;
  const { $, esc, clock, count, toast } = R;
  const L = R.links;

  const groupList = $('ln-nav');
  let isChecking = false;

  function tally() {
    const web = L.mine().filter(L.isChecked);
    const withStatus = (status) => web.filter((link) => L.status(link) === status);
    return { web, up: withStatus('up'), down: withStatus('down'), late: withStatus('late'), waiting: withStatus('wait') };
  }

  function namesOf(links) {
    const names = links.slice(0, 3).map(({ name }) => name).join(', ');
    return `${names}${links.length > 3 ? ` and ${links.length - 3} more` : ''} ${links.length > 1 ? 'are' : 'is'}`;
  }

  L.drawTop = () => {
    const { web, down, late, waiting } = tally();
    const state = $('ln-state');
    if (!web.length) {
      R.topState(state, '');
    } else if (down.length) {
      R.topState(state, `${down.length} down`, 'bad', `${namesOf(down)} down`);
    } else if (late.length) {
      const limit = L.duration(L.checks.downAfter);
      R.topState(state, `${late.length} not responding`, 'warn', `${namesOf(late)} not responding. Marked down after ${limit} without a response.`);
    } else if (waiting.length) {
      R.topState(state, 'Checking');
    } else {
      R.topState(state, 'All up', 'ok');
    }
  };

  // --- under the groups ---
  const RING = 2 * Math.PI * 8;

  function stateHtml({ web, up, down, late, waiting }) {
    const upText = `${up.length} of ${web.length} up`;
    if (down.length || late.length) {
      const text = down.length ? `${namesOf(down)} down` : `${namesOf(late)} not responding`;
      return `<span class="ln-wstate ${down.length ? 'bad' : 'warn'}"><b>${esc(text)}</b><em>${upText}</em></span>`;
    }
    if (waiting.length === web.length) {
      return '<span class="ln-wstate wait"><b>Not checked yet</b></span>';
    }
    return `<span class="ln-wstate"><b>${upText}</b></span>`;
  }

  function buttonText(web) {
    if (isChecking) {
      return `Checking ${count(web.length, 'link')}`;
    }
    return L.round.due ? 'Next check in <b data-ln-left></b>' : 'Checking soon';
  }

  L.checksHtml = () => {
    const links = tally();
    if (!links.web.length) {
      return '';
    }
    const { checked, took } = L.round;
    return `
      <div class="ln-when">
        ${stateHtml(links)}
        <button type="button" class="ln-wbtn${isChecking ? ' busy' : ''}" id="ln-check"${isChecking ? ' aria-disabled="true"' : ''}>
          <svg class="ln-ring" viewBox="0 0 20 20" aria-hidden="true">
            <circle cx="10" cy="10" r="8"/>
            <circle class="v" cx="10" cy="10" r="8" stroke-dasharray="${RING.toFixed(2)}" stroke-dashoffset="0"/>
          </svg>
          <span class="ln-wleft">${buttonText(links.web)}</span>
          <span class="ln-wgo">Check now</span>
        </button>
        <p class="ln-wdim"${checked ? '' : ' hidden'}>Last check <b data-ln-ago></b>, took ${(took / 1000).toFixed(1)} s</p>
      </div>`;
  };

  L.takeRound = ({ checked, took, due }) => {
    L.round = { checked, took: took || 0, due };
  };

  // --- once a second ---
  let timer = 0;
  let askedFor = '';

  function checkedAgo(iso) {
    const seconds = Math.max(0, Math.round((Date.now() - Date.parse(iso)) / 1000));
    if (seconds < 60) {
      return `${seconds} s ago`;
    }
    return seconds < 3600 ? `${Math.floor(seconds / 60)} min ago` : `at ${clock(iso)}`;
  }

  function drawCountdown(text) {
    const { checked, due } = L.round;
    const dueAt = Date.parse(due);
    const left = Math.max(0, dueAt - Date.now());
    const seconds = Math.ceil(left / 1000);
    const whole = Math.max(1, dueAt - Date.parse(checked || due));
    const gone = 1 - Math.min(1, left / whole);

    text.textContent = `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
    groupList.querySelector('.ln-ring .v').setAttribute('stroke-dashoffset', (RING * gone).toFixed(2));

    // asking is what makes the server check them
    if (!seconds && askedFor !== due) {
      askedFor = due;
      L.live.now();
    }
  }

  L.startClock = () => {
    clearTimeout(timer);
    if (!L.isOpen() || document.hidden) {
      return;
    }

    const countdown = groupList.querySelector('[data-ln-left]');
    const lastCheck = groupList.querySelector('[data-ln-ago]');
    if (countdown) {
      drawCountdown(countdown);
    }
    if (lastCheck && L.round.checked) {
      lastCheck.textContent = checkedAgo(L.round.checked);
    }
    timer = setTimeout(L.startClock, 1020 - (Date.now() % 1000));
  };
  document.addEventListener('rabbidlab:show', L.startClock);
  document.addEventListener('visibilitychange', L.startClock);

  // --- Check now ---
  async function checkNow() {
    if (isChecking) {
      return;
    }
    isChecking = true;
    L.draw();
    try {
      const answer = await R.send('/api/links/check');
      L.states = answer.states;
      L.takeRound(answer);
    } catch (err) {
      toast('The links were not checked.', err.message, { tone: 'warn' });
    }
    isChecking = false;
    L.draw();
  }

  groupList.addEventListener('click', (e) => {
    if (e.target.closest('#ln-check')) {
      checkNow();
    }
  });
})();
