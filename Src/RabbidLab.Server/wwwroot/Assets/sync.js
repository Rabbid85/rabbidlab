// the Sync page's data: reading it, starting a sync and saying how it went
(() => {
  const R = window.RabbidLab;
  const { $, esc, get, send, toast, where } = R;

  const WHILE_RUNNING = 1000;
  const OTHERWISE = 8000;
  const AFTER_A_PROBLEM = 30000;

  let timer = null;
  let reads = 0;
  let wasRunning = false;
  let drawn = '';

  const sync = {
    data: null, // the answer of /api/sync
    type: 'delta',
    filter: 'all',
    canSee: () => R.has('ad.view') && !R.me()?.adScoped,
    canSync: () => R.has('ad.change') && sync.data.canSync,
    dcNames: () => sync.data.dcs.map((dc) => dc.name),
    // what some DC doesn't have yet
    waiting: () => sync.data.changes.filter((change) => sync.dcNames().some((name) => change.places[name] === 'pending')),
  };

  sync.stop = () => {
    clearTimeout(timer);
    timer = null;
  };

  function readLater(wait) {
    sync.stop();
    if (where()[0] === 'sync' && !document.hidden) {
      timer = setTimeout(sync.read, wait);
    }
  }

  function showProblem(error) {
    R.skeleton($('sync-body'), '');
    $('sync-body').innerHTML = `<div class="gcard sy-card"><p class="sy-problem">${esc(error.message)}</p></div>`;
    R.topState($('sync-state'), 'Unable to read Active Directory', 'bad');
    if (!sync.data) {
      for (const id of ['sync-n-waiting', 'sync-n-dcs', 'sync-n-m365']) {
        $(id).textContent = '—';
      }
    }
  }

  function sayFinished() {
    const { dcs, m365, problem, what, copied } = sync.data;
    if (problem) {
      toast('Sync failed.', problem, { tone: 'warn' });
      return;
    }
    const failed = dcs.filter((dc) => dc.s === 'bad').map((dc) => dc.name);
    if (m365?.s === 'bad') {
      failed.push('Microsoft 365');
    }
    if (failed.length) {
      toast('Sync completed with errors.', `${failed.join(', ')} did not sync. Select a row for details.`, { tone: 'warn' });
    } else if (what === 'm365') {
      toast('Sync complete.', 'Microsoft 365 synced.');
    } else if (copied) {
      toast('Sync complete.', 'All domain controllers are in sync.');
    } else {
      const cloudToo = what === 'all' && m365?.s === 'ok' ? ' Microsoft 365 synced.' : '';
      toast('Sync complete.', `All domain controllers were already in sync.${cloudToo}`);
    }
  }

  function take(answer) {
    sync.data = answer;
    const text = JSON.stringify(answer);
    if (text !== drawn || answer.running || !$('sy-rows')) {
      drawn = text;
      sync.draw();
    }
    if (wasRunning && !answer.running) {
      sayFinished();
    }
    wasRunning = answer.running;
  }

  // an answer from before the last question is old news
  async function readNow(url, isOpening) {
    sync.stop();
    reads += 1;
    const read = reads;
    try {
      const answer = await get(url);
      if (read === reads) {
        take(answer);
        readLater(answer.running ? WHILE_RUNNING : OTHERWISE);
      }
    } catch (error) {
      if (read !== reads) {
        return;
      }
      if (isOpening || !sync.data) {
        showProblem(error);
      }
      readLater(AFTER_A_PROBLEM);
    }
  }

  sync.read = () => readNow('/api/sync', false);
  sync.open = () => readNow('/api/sync?fresh=true', true);

  sync.run = async (what) => {
    try {
      const answer = await send('/api/sync', { what, full: sync.type === 'full' });
      reads += 1;
      sync.data = answer;
      wasRunning = true;
      sync.draw();
      readLater(800);
    } catch (error) {
      toast('Sync could not start.', error.message, { tone: 'warn' });
    }
  };

  R.sync = sync;
})();
