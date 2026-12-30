// One entry of Activity that is no job in the side panel: who, when, from where, and for a change the values before and after.
(() => {
  const R = window.RabbidLab;
  const A = R.activity;
  const { closeX, esc, get, panel, svg, when, personName } = R;
  const OBJECT_TYPES = ['User', 'Group', 'Computer', 'Organizational unit', 'Domain', 'Container', 'Object'];
  const DAYS_TO_UNDO = 30;
  const COLORS = { done: 'green', up: 'green', online: 'green', warning: 'amber', failed: 'red', down: 'red' };

  let entry = null;
  let details = null; // the change with its values, once the server answered

  const isOpen = () => panel.is('activity') && !!entry;

  // only something that was done to an object could have been undone
  function whyNoChange() {
    const isOfObject = entry.category === 'Active Directory' && OBJECT_TYPES.includes(entry.type);
    if (!isOfObject || entry.state !== 'done') {
      return '';
    }
    return R.daysFromToday(entry.at) < -DAYS_TO_UNDO
      ? `This change is more than ${DAYS_TO_UNDO} days old. Changes can be undone for ${DAYS_TO_UNDO} days.`
      : 'This change cannot be undone. The values before it were not recorded.';
  }

  function whyNotUndone(change) {
    if (!change) {
      return whyNoChange();
    }
    if (change.undone) {
      return `Undone by ${personName(change.undone.by)}, ${when(change.undone.at)}.`;
    }
    if (change.error) {
      return change.error;
    }
    return change.undo ? '' : change.why || '';
  }

  function undoState(change, canUndo) {
    if (change.undone) {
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

  function valuesSection() {
    if (entry.change && !details) {
      return R.section('Before and after', R.skeleton.html('rows', 2));
    }

    const steps = details?.steps || [];
    if (!steps.length) {
      return '';
    }
    return R.section(`Before and after <small>${steps.length}</small>`, `
      <table class="act-diff">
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

  function detailsSection() {
    const object = details?.object;
    return R.section('Details', `
      <div class="dw-facts">
        ${fact('Target', object?.name || entry.target)}
        ${fact('Category', entry.category)}
        ${fact('Type', entry.type)}
        ${fact('Details', entry.detail)}
        ${fact('Permission required to undo', details?.permissionName)}
        ${fact("Confirm it's you", details?.confirm ? 'Required to undo' : '')}
        ${fact('Distinguished name', object?.dn, ' mono')}
      </div>`);
  }

  function draw() {
    // the list knows most of it before the details are here
    const change = details || entry.change;
    const why = whyNotUndone(change);
    const canUndo = !!change && !why;
    const about = [entry.target, when(entry.at)].filter(Boolean).join(' · ');
    const facts = [
      ['Status', R.badge(A.rows.stateWord(entry.state), COLORS[entry.state] || 'grey')],
      ['User', esc(entry.by)],
      ['When', esc(when(entry.at))],
      entry.from && ['From', esc(entry.from)],
      change && ['Undo', undoState(change, canUndo)],
    ].filter(Boolean);
    const note = `
      <p class="hint dw-note act-why">
        ${svg(change?.undone ? 'check' : 'info')}
        <span>${esc(why)}</span>
      </p>`;

    panel.body.innerHTML = `
      <div class="dw-head">
        <span class="pic dw-pic">${svg(entry.icon)}</span>
        <div class="dw-name">
          <h2 id="dw-title">${esc(entry.name)}</h2>
          <p>${esc(about)}</p>
        </div>
        <div class="dw-do">${canUndo ? `<button type="button" class="primary" data-act-undo>${svg('history')}Undo</button>` : ''}</div>
        ${closeX}
      </div>
      ${R.strip(facts)}
      ${why ? note : ''}
      ${valuesSection()}
      ${detailsSection()}
      ${A.relatedHtml(entry)}`;
  }

  async function readDetails() {
    const mine = entry;
    let change;
    try {
      change = await get(`/api/changes/${encodeURIComponent(mine.change.id)}`);
    } catch (error) {
      // what is already there is better than an error
      if (details) {
        return;
      }
      change = { ...mine.change, error: error.message };
    }

    if (entry === mine && isOpen()) {
      details = change;
      draw();
    }
  }

  function toggle(row) {
    if (panel.shows('activity', row.id)) {
      panel.close();
      return;
    }

    entry = row;
    details = null;
    draw();
    panel.body.scrollTop = 0;
    panel.open('activity', row.id);
    A.markOpenRow();
    if (entry.change) {
      readDetails();
    }
  }

  // undone somewhere else, or it can't be any more
  function follow(rows) {
    const newest = isOpen() && entry.change && rows.find((row) => row.id === entry.id);
    if (newest && JSON.stringify(newest.change) !== JSON.stringify(entry.change)) {
      entry = newest;
      draw();
      readDetails();
    }
  }

  panel.body.addEventListener('click', (event) => {
    if (event.target.closest('[data-act-undo]')) {
      R.undo(entry.change.id, { host: panel.body });
    }
  });

  A.entry = { toggle, follow };
})();
