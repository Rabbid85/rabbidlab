// One entry of the activity log in the side panel: who, when, from where, and for a change the values before and after.
(() => {
  const R = window.RabbidLab;
  const { $, closeX, esc, get, panel, svg, when } = R;
  const Log = R.activityLog;
  const OBJECTS = {
    user: 'User',
    group: 'Group',
    computer: 'Computer',
    ou: 'Organizational unit',
    domain: 'Domain',
    container: 'Container',
  };

  let entry = null;
  let details = null; // the change with its values, once the server answered
  let summary = '';

  function isOpen() {
    return panel.is('activity') && !!entry;
  }

  function whyNoChange() {
    if (entry.area === 'sign-in') {
      return 'Sign-ins cannot be undone.';
    }
    if (entry.area === 'users' && entry.action.startsWith('ad.')) {
      return `This change was made before ${R.app()} recorded the values before and after a change, so it cannot be undone.`;
    }
    return 'Only Active Directory changes can be undone.';
  }

  function whyNotUndone(change) {
    if (!entry.change) {
      return whyNoChange();
    }

    const undone = undoneBy(change);
    if (undone) {
      return `Undone by ${undone.by}, ${when(undone.at)}.`;
    }
    if (change?.error) {
      return change.error;
    }

    const known = change || Log.changeOf(entry);
    if (!known) {
      return 'This change is more than 30 days old. Changes can be undone for 30 days.';
    }
    return known.undo ? '' : known.why || '';
  }

  // the list knows it before the details are here
  function undoneBy(change) {
    return change?.undone || Log.changeOf(entry)?.undone;
  }

  function undoState(change, canUndo) {
    if (undoneBy(change)) {
      return R.badge('Undone', 'grey');
    }
    return canUndo ? R.badge('Available', 'green') : R.badge('Not available', 'grey');
  }

  function fact(label, value, look = '') {
    if (!value) {
      return '';
    }
    return `
      <div class="dw-fact">
        <span class="l">${esc(label)}</span>
        <span class="v${look}">${esc(value)}</span>
      </div>`;
  }

  function valueCell(values) {
    return values.length ? esc(values.join(', ')) : '<span class="muted">Not set</span>';
  }

  function stepRow(step) {
    return `
      <tr>
        <td>${esc(step.label)}</td>
        <td class="was">${valueCell(step.before)}</td>
        <td class="now">${valueCell(step.after)}</td>
      </tr>`;
  }

  function valuesSection(change) {
    if (entry.change && !change) {
      return R.section('Before and after', R.skeleton.html('rows', 2));
    }

    const steps = change?.steps || [];
    if (!steps.length) {
      return '';
    }
    return R.section(`Before and after <small>${steps.length}</small>`, `
      <table class="al-diff">
        <thead>
          <tr>
            <th>Attribute</th>
            <th>Before</th>
            <th>After</th>
          </tr>
        </thead>
        <tbody>${steps.map(stepRow).join('')}</tbody>
      </table>`);
  }

  function detailsSection(change) {
    const object = change?.object;
    return R.section('Details', `
      <div class="dw-facts">
        ${fact('Object', object?.name)}
        ${fact('Object type', OBJECTS[object?.kind])}
        ${fact('Category', R.activityKinds[R.activityKind(entry.area)][0])}
        ${fact('Details', entry.detail)}
        ${fact('Permission required to undo', change?.permissionName)}
        ${fact("Confirm it's you", change?.confirm ? 'Required to undo' : '')}
        ${fact('Distinguished name', object?.dn, ' mono')}
      </div>`);
  }

  function draw() {
    const change = details?.id === entry.change ? details : null;
    const why = whyNotUndone(change);
    const canUndo = !!entry.change && !why && !!(change || Log.changeOf(entry)).undo;
    const [, kindIcon] = R.activityKinds[R.activityKind(entry.area)];
    const about = [change?.object?.name, when(entry.at)].filter(Boolean).join(' · ');
    const facts = [
      ['Result', R.activity.resultBadge(entry.result)],
      ['By', esc(entry.by)],
      ['When', esc(when(entry.at))],
      entry.from && ['From', esc(entry.from)],
      entry.change && ['Undo', undoState(change, canUndo)],
    ].filter(Boolean);
    const note = `
      <p class="hint dw-note al-why">
        ${svg(undoneBy(change) ? 'check' : 'info')}
        <span>${esc(why)}</span>
      </p>`;

    panel.body.innerHTML = `
      <div class="dw-head">
        <span class="pic dw-pic">${svg(entry.change ? 'history' : kindIcon)}</span>
        <div class="dw-name">
          <h2 id="dw-title">${esc(entry.title)}</h2>
          <p>${esc(about)}</p>
        </div>
        <div class="dw-do">${canUndo ? `<button type="button" class="primary" data-al-undo>${svg('history')}Undo</button>` : ''}</div>
        ${closeX}
      </div>
      ${R.strip(facts)}
      ${why ? note : ''}
      ${valuesSection(change)}
      ${detailsSection(change)}`;
  }

  async function readDetails() {
    const mine = entry;
    let change;
    try {
      change = await get(`/api/changes/${encodeURIComponent(mine.change)}`);
    } catch (error) {
      // what is already there is better than an error
      if (details) {
        return;
      }
      change = { id: mine.change, error: error.message };
    }

    if (entry === mine && isOpen()) {
      details = change;
      draw();
    }
  }

  function openEntry(picked) {
    entry = picked;
    summary = JSON.stringify(Log.changeOf(entry));
    if (details?.id !== entry.change) {
      details = null;
    }
    draw();
    panel.open('activity', Log.entryKey(entry));
    for (const row of $('activity-list').querySelectorAll('[data-al-at]')) {
      row.classList.toggle('dw-on', Log.entriesAt(row)[0] === entry);
    }

    if (entry.change && !details) {
      readDetails();
    }
  }

  // undone somewhere else, or it can't be any more
  document.addEventListener('rabbidlab:activity', () => {
    const newest = entry && JSON.stringify(Log.changeOf(entry));
    if (isOpen() && entry.change && newest !== summary) {
      summary = newest;
      readDetails();
    }
  });
  document.addEventListener('rabbidlab:undone', (event) => {
    if (isOpen() && event.detail?.ids?.includes(entry.change)) {
      readDetails();
    }
  });
  panel.body.addEventListener('click', (event) => {
    if (event.target.closest('[data-al-undo]')) {
      R.undo(entry.change, { host: panel.body });
    }
  });

  Log.openEntry = openEntry;
})();
