// the History tab: what changed on one user, group or computer, newest first
(() => {
  const R = window.RabbidLab;
  const { esc, svg, clock, dayWord, muted } = R;
  const { displayName } = R.directoryParts;
  const { changeBadge, groupByOperation, mainChange, valuesCell, whyNoEvent, keepWords, NOT_RECORDED, NOT_READ } = R.directoryAudit;

  const ONE_MINUTE = 60000;
  const EMPTY = { dn: '', operations: null, changes: {}, keep: 90, problem: '', readAt: 0, text: '' };

  let history = { ...EMPTY };

  function read(dn) {
    if (history.dn !== dn) {
      history = { ...EMPTY, dn };
    }
    history.readAt = Date.now();
    const asked = history;

    R.get(`/api/ad/history?dn=${encodeURIComponent(dn)}`).then((answer) => {
      const text = JSON.stringify([answer.rows, answer.changes]);
      if (asked.text === text) {
        return false;
      }
      Object.assign(asked, {
        operations: [...groupByOperation(answer.rows).values()],
        changes: answer.changes || {},
        keep: answer.keep,
        problem: '',
        text,
      });
      return true;
    }).catch((error) => {
      // what was read before stays
      if (asked.operations) {
        return false;
      }
      asked.problem = error.message;
      return true;
    }).then((isChanged) => {
      // another row can be open by now
      if (isChanged && asked === history) {
        R.directoryPanel.draw();
      }
    });
  }

  // read as the panel opens, for the number on the tab
  function count(row) {
    if (history.dn !== row.dn || Date.now() - history.readAt > ONE_MINUTE) {
      read(row.dn);
    }
    return history.operations?.length ?? null;
  }

  function undoButton(id) {
    const change = history.changes[id];
    if (change?.undone) {
      return muted(`Undone by ${R.personName(change.undone.by)}`);
    }
    return change?.undo ? `<button type="button" class="dw-link" data-dwh-undo="${esc(id)}">${svg('restart')}Undo</button>` : '';
  }

  function changeRow(change) {
    return `
      <span class="a ell">${esc(change.label)}</span>
      <span class="o">${valuesCell(change.old, NOT_RECORDED)}</span>
      ${svg('arrow')}
      <span class="n">${valuesCell(change.new, NOT_READ)}</span>`;
  }

  function operationHtml(changes) {
    const [first] = changes;
    const ids = new Set(changes.map((change) => change.change).filter(Boolean));
    const undo = [...ids].map(undoButton).join('');
    return `
      <div class="dir-tl-ev">
        <div class="dir-tl-head">
          <b>${esc(clock(first.at))}</b>
          <span class="ell">${first.by ? esc(R.personName(first.by)) : muted('Unknown')}</span>
          ${first.dc ? muted(first.dc) : ''}
          <span class="grow"></span>
          ${changeBadge(mainChange(changes))}
        </div>
        <div class="dir-tl-rows">${changes.map(changeRow).join('')}</div>
        ${first.event ? '' : `<p class="dir-tl-why">${esc(whyNoEvent(first))}</p>`}
        ${undo ? `<div class="dir-tl-do">${undo}</div>` : ''}
      </div>`;
  }

  function timeline(operations) {
    let lastDay = '';
    return operations.map((changes) => {
      const day = dayWord(changes[0].at);
      const heading = day === lastDay ? '' : `<p class="dir-tl-day">${esc(day)}</p>`;
      lastDay = day;
      return heading + operationHtml(changes);
    }).join('');
  }

  function pane(row) {
    const { operations, problem, keep } = history;
    if (problem) {
      return R.section('History', `<p class="hint problem">${esc(problem)}</p>`);
    }
    if (!operations) {
      return R.section('History', '<div data-skel="rows:4"></div>');
    }

    const title = `History <small>${operations.length.toLocaleString()}</small>`;
    const name = displayName(row);
    if (!operations.length) {
      return R.section(title, R.none(`No changes to ${name} in the last ${keepWords(keep)}.`));
    }

    const lead = `Changes to ${name} in the last ${keepWords(keep)}, read from the Security logs of the domain controllers.`;
    return R.section(title, `
      <p class="hint dir-tl-lead">${esc(lead)}</p>
      <div class="dir-tl">${timeline(operations)}</div>`);
  }

  function click(event) {
    const undo = event.target.closest('[data-dwh-undo]');
    if (undo) {
      R.undo(undo.dataset.dwhUndo);
    }
  }

  function readAgain() {
    if (history.dn) {
      read(history.dn);
    }
  }

  R.directoryHistory = { count, pane, click, readAgain };
})();
