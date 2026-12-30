// Connected apps: Review changes, everything the rules would change in each app, ticked for what happens now
(() => {
  const R = window.RabbidLab;
  const A = R.connectedApps;
  const { $, esc, send, toast, count } = R;

  const dialog = $('ap-review-d');
  const body = $('ap-review-body');
  const KIND_WORDS = { create: 'to make', add: 'to give', drift: 'given by hand', blocked: 'blocked' };

  let changes = [];
  const ticked = new Set();

  function changeHtml(change) {
    const box = `<input type="checkbox" data-ap-key="${esc(change.key)}"${ticked.has(change.key) ? ' checked' : ''}>`;
    return `
      <label class="ap-ritem">
        ${change.kind === 'blocked' ? '<span></span>' : box}
        ${A.changeSign(change)}
        <span class="two">
          <b>${esc(change.text)}</b>
          <small>${esc(change.why)}</small>
        </span>
      </label>`;
  }

  function appHtml(id) {
    const mine = changes.filter((change) => change.app === id);
    const summary = Object.entries(KIND_WORDS)
      .map(([kind, words]) => [mine.filter((change) => change.kind === kind).length, words])
      .filter(([number]) => number)
      .map(([number, words]) => `${number} ${words}`);
    return `
      <section class="ap-rapp">
        <h3>${esc(mine[0].appName)} <small>${esc(summary.join(' · '))}</small></h3>
        ${mine.map(changeHtml).join('')}
      </section>`;
  }

  function drawFoot() {
    const number = ticked.size;
    $('ap-review-sum').textContent = number ? `${count(number, 'change')} selected` : 'Nothing selected';
    $('ap-review-go').disabled = !number || !A.canManage();
    $('ap-review-go').textContent = number ? `Apply ${count(number, 'change')}` : 'Apply';
  }

  // which ones, everything when left out, and whose they are for the title
  A.openReview = (isMine = () => true, name = '') => {
    changes = A.data().plan.filter(isMine);
    ticked.clear();
    // taking something away is never ticked for them
    for (const change of changes) {
      if (change.kind === 'create' || change.kind === 'add') {
        ticked.add(change.key);
      }
    }

    const apps = [...new Set(changes.map((change) => change.app))];
    $('ap-review-title').textContent = name ? `Changes waiting for ${name}` : 'Changes waiting';
    R.say('ap-review-problem', '');
    body.innerHTML = apps.map(appHtml).join('')
      || '<p class="muted">Everyone has what the rules give, and nobody else has it.</p>';
    drawFoot();
    dialog.showModal();
  };

  body.addEventListener('change', ({ target }) => {
    const key = target.dataset.apKey;
    if (target.checked) {
      ticked.add(key);
    } else {
      ticked.delete(key);
    }
    drawFoot();
  });

  async function apply() {
    const keys = [...ticked];
    R.busy(dialog, `Applying ${count(keys.length, 'change')}`, 'Accounts first, then groups and roles…');
    try {
      const { done, failed } = await send('/api/apps/apply', { keys });
      dialog.close();
      await A.load();
      if (failed) {
        const text = `${done} made. Each app's Activity says why the rest failed.`;
        toast(`${count(failed, 'change')} failed.`, text, { tone: 'warn' });
      } else {
        toast('Changes applied.', `${count(done, 'change')} made in the apps.`);
      }
    } catch (error) {
      if (!error.cancelled) {
        R.say('ap-review-problem', error.message);
      }
    } finally {
      R.busy(dialog, '');
    }
  }

  $('ap-review-cancel').addEventListener('click', () => dialog.close());
  $('ap-review-go').addEventListener('click', apply);
})();
