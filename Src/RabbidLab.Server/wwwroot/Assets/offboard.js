// Offboarding on the Users page: the column in the list and the tab in the side panel
(() => {
  const R = window.RabbidLab;
  const P = R.person;
  const { $, esc, svg, listed, panel, toast, sure, send, get } = R;

  const READ_EVERY = 30000;
  const ACTIVE = ['scheduled', 'running', 'failed'];
  const ICONS = { failed: 'alert', done: 'check' };

  // by logon name in lower case: a line for the list, and the whole plan for the tab
  const summaries = new Map();
  const tabs = new Map();
  let redraw = () => {};

  const keyOf = (username) => String(username || '').toLowerCase();
  const summaryOf = (username) => summaries.get(keyOf(username));
  const planOf = (username) => tabs.get(keyOf(username))?.plan;
  const isActive = (username) => ACTIVE.includes(summaryOf(username)?.state);
  const leavingUrl = (username) => `/api/people/leaving/${encodeURIComponent(username)}`;

  // --- the column ---
  async function load() {
    let people;
    try {
      people = await get('/api/people/leaving');
    } catch {
      // the column keeps what it had
      return;
    }

    const read = people.map((summary) => [keyOf(summary.username), summary]);
    if (JSON.stringify(read) === JSON.stringify([...summaries])) {
      return;
    }
    summaries.clear();
    for (const [key, summary] of read) {
      summaries.set(key, summary);
    }
    for (const tab of tabs.values()) {
      tab.readAt = 0;
    }
    redraw();
  }

  function cell(username) {
    const summary = summaryOf(username);
    if (!summary) {
      return '<span class="muted">-</span>';
    }
    return `
      <span class="prun-due ${summary.state}">
        ${svg(ICONS[summary.state] || 'clock')}
        <span class="ell">${esc(summary.status)}</span>
      </span>`;
  }

  // the next one first, then the finished ones, then everyone else
  function sortOf(username) {
    const summary = summaryOf(username);
    if (!summary) {
      return Number.MAX_SAFE_INTEGER;
    }
    return summary.next ? Date.parse(summary.next) : Number.MAX_SAFE_INTEGER - 1;
  }

  // --- the tab ---
  async function readTab(username) {
    const key = keyOf(username);
    const tab = tabs.get(key) || {};
    tabs.set(key, tab);
    tab.readAt = Date.now();

    try {
      const { plan } = await get(leavingUrl(username));
      if (JSON.stringify(plan) === JSON.stringify(tab.plan)) {
        return;
      }
      tab.plan = plan;
    } catch (error) {
      // better the old one than an error
      if (tab.plan !== undefined) {
        return;
      }
      tab.plan = { error: error.message };
    }
    redraw();
  }

  function actionButton(action, icon, label) {
    return `<button type="button" class="small" data-prun-do="${action}">${svg(icon)}${label}</button>`;
  }

  function stageButtons({ state }) {
    if (state === 'running') {
      return '';
    }
    const buttons = state === 'failed'
      ? actionButton('run', 'restart', 'Retry') + actionButton('resolve', 'check', 'Mark as resolved')
      : actionButton('run', 'play', 'Run now');
    return `<p class="prun-acts">${buttons}</p>`;
  }

  const LINKS = `
    <button type="button" class="dw-link" data-prun-do="edit">${svg('edit')}Edit</button>
    <button type="button" class="dw-link" data-prun-do="cancel">${svg('x')}Cancel the rest</button>`;

  function tabBody(plan, name) {
    if (plan === undefined) {
      return '<div data-skel="timeline:3"></div>';
    }
    if (!plan) {
      return `<p class="muted dw-empty">${esc(name)} has no offboarding.</p>`;
    }
    if (plan.error) {
      return `<p class="hint problem">${esc(plan.error)}</p>`;
    }
    return `
      ${P.timeline(plan, plan.canChange ? stageButtons : undefined)}
      <p class="hint">${esc(`Scheduled by ${plan.by}. It runs with their permissions at that time.`)}</p>`;
  }

  function pane({ username, name }) {
    const tab = tabs.get(keyOf(username));
    if (!tab || Date.now() - tab.readAt > READ_EVERY) {
      readTab(username);
    }

    const plan = tab?.plan;
    const canChange = plan?.canChange && P.nextStage(plan);
    return `
      <section class="dw-sec" data-prun-user="${esc(username)}">
        <div class="dw-sec-head">
          <h3>Offboarding</h3>
          <div class="dw-links">${canChange ? LINKS : ''}</div>
        </div>
        ${tabBody(plan, name || username)}
      </section>`;
  }

  // --- after something ran, was scheduled or changed ---
  function changed(usernames, hasRun) {
    // a tab that was open shows it right away
    for (const username of usernames) {
      if (tabs.has(keyOf(username))) {
        readTab(username);
      }
    }
    load();
    if (hasRun) {
      R.forget();
      // the Users list reads again
      document.dispatchEvent(new CustomEvent('rabbidlab:undone'));
    }
    document.dispatchEvent(new CustomEvent('rabbidlab:offboarded', { detail: { users: usernames } }));
    document.dispatchEvent(new CustomEvent('rabbidlab:queue'));
  }

  const openInQueue = (plan, stage) => ({ label: 'Queue', run: () => R.queue.open(`person:${plan.id}~${stage.n}`) });

  function sayFailed(plan, stage) {
    const failed = stage.steps.find((step) => step.state === 'failed');
    const why = failed ? `${failed.label}: ${failed.detail}` : stage.problem || '';
    toast(`${stage.name} failed for ${plan.name}.`, why, { tone: 'warn', action: openInQueue(plan, stage) });
  }

  function sayCompleted(plan, stage) {
    const next = P.nextStage(plan) ? ` Next: ${plan.status}.` : '';
    const canUndo = stage.changes.length > 0 && !stage.created;
    const undo = {
      label: 'Undo',
      run: () => R.undo([...stage.changes].reverse()),
      changes: stage.changes,
    };
    toast(`${stage.name} completed.`, `For ${plan.name}.${next}`, { action: canUndo ? undo : null });
  }

  function sayRan(plan, stage) {
    if (stage.state === 'failed') {
      sayFailed(plan, stage);
    } else {
      sayCompleted(plan, stage);
    }
  }

  // --- the buttons on the tab ---
  async function runNow(plan, stage) {
    const body = $('dw-body');
    R.busy(body, `Running ${stage.name}`, plan.name);
    try {
      const { plan: ran } = await send(`/api/people/plans/${plan.id}/run`);
      sayRan(ran, ran.stages.find(({ n }) => n === stage.n));
      changed([plan.username], true);
    } catch (error) {
      R.oops(error);
    } finally {
      R.busy(body, '');
    }
  }

  async function resolve(plan, stage) {
    try {
      const { plan: resolved } = await send(`/api/people/plans/${plan.id}/resolve`);
      toast(`${stage.name} was marked as resolved.`, P.nextStage(resolved) ? `Next: ${resolved.status}.` : '');
      changed([plan.username], false);
    } catch (error) {
      R.oops(error);
    }
  }

  function askCancel(plan, stage) {
    const left = plan.stages.filter((other) => other === stage || other.state === 'scheduled');
    const lead = `${listed(left.map(({ name }) => name))} will not run for ${plan.name}. What has already been done stays as it is.`;
    sure('Cancel the rest of the offboarding?', lead, 'Cancel the rest', async () => {
      try {
        await send(`/api/people/plans/${plan.id}/cancel`);
        toast('The rest was cancelled.', `No more jobs run for ${plan.name}.`);
        changed([plan.username], false);
      } catch (error) {
        R.oops(error);
      }
    });
  }

  const ACTIONS = {
    edit: (plan) => R.personRun.open({ plan: plan.id }),
    run: runNow,
    resolve,
    cancel: askCancel,
  };

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-prun-do]');
    const plan = button && planOf(button.closest('[data-prun-user]').dataset.prunUser);
    if (plan?.id) {
      ACTIONS[button.dataset.prunDo](plan, P.nextStage(plan));
    }
  });

  // someone already being offboarded opens what is left of it
  async function planLeft(username) {
    let plan = planOf(username);
    if (!plan?.id) {
      try {
        ({ plan } = await get(leavingUrl(username)));
      } catch {
        return null;
      }
    }
    return plan?.canChange && P.nextStage(plan) ? plan : null;
  }

  async function open(usernames) {
    const plan = usernames.length === 1 && isActive(usernames[0]) ? await planLeft(usernames[0]) : null;
    if (plan) {
      R.personRun.open({ plan: plan.id });
    } else {
      R.personRun.offboard(usernames);
    }
  }

  R.offboard = {
    open,
    load,
    cell,
    sortOf,
    status: (username) => summaryOf(username)?.status || '',
    has: (username) => !!summaryOf(username),
    active: isActive,
    pane,
    changed,
    sayRan,
    openInQueue,
    onChange: (draw) => {
      redraw = draw;
    },
  };
})();
