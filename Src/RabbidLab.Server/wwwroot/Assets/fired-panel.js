// one alert that fired, in the side panel
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const { esc, svg, panel, section, strip, qa, badge } = R;

  function workflowPart(fired) {
    if (!fired.approval) {
      return '';
    }
    if (fired.approval !== 'waiting') {
      const word = fired.approval === 'approved' ? 'Approved and run' : 'Dismissed';
      return section('Workflow', `<p class="ea-ask">${word} by ${esc(R.personName(fired.approvalBy))}.</p>`);
    }

    const workflow = A.workflowOf(fired);
    const question = workflow
      ? `Run ${workflow.name} on ${fired.subjectName || fired.subject}?`
      : 'The workflow for this alert was deleted or turned off.';
    const approve = `<button type="button" class="primary small" data-ea-approve>${svg('play')}Approve and run</button>`;
    return section('Workflow waiting', `
      <p class="ea-ask">${esc(question)}</p>
      <div class="ea-ask-do">
        ${workflow ? approve : ''}
        <button type="button" class="small" data-ea-dismiss>Dismiss</button>
      </div>`);
  }

  function draw(fired) {
    const rule = A.ruleOf(fired.rule);
    const isNew = fired.state === 'new';
    const facts = [
      ['State', isNew ? badge('New', 'amber') : badge('Acknowledged', 'grey')],
      ['Severity', A.severityBadge(fired.severity)],
      ['Sent', A.SENT[fired.sent]],
      ['When', esc(R.when(fired.at))],
    ];
    if (fired.ackBy) {
      facts.push(['Acknowledged by', esc(fired.ackBy)]);
    }

    const name = rule ? A.nameOf(rule) : A.eventName(fired.event);
    panel.body.innerHTML = `
      ${R.pictureHead(A.severityPicture(fired.severity, 'pic dw-pic'), fired.title, `${R.when(fired.at)} · ${name}`)}
      <div class="dw-bar">
        ${rule ? R.editButton('data-ea-edit', '') : ''}
        ${isNew ? qa('data-ea-acknowledge', 'check', 'Acknowledge') : ''}
        ${rule ? qa('data-ea-open', 'bell', 'Open the alert') : ''}
      </div>
      ${strip(facts)}
      ${workflowPart(fired)}
      ${section('What happened', `
        <p class="ea-text">${esc(fired.text || fired.title)}</p>
        ${fired.why ? `<p class="ea-text muted">${esc(fired.why)}</p>` : ''}
        ${rule ? `<p class="ea-say">${esc(A.sentence(rule))}</p>` : ''}`)}`;
  }

  A.openFired = (id) => {
    draw(A.firedOf(id));
    panel.open('fired-alert', id);
  };

  document.addEventListener('rabbidlab:alerts', () => {
    if (!panel.is('fired-alert')) {
      return;
    }
    const fired = A.firedOf(panel.key);
    if (fired) {
      draw(fired);
    } else {
      panel.close();
    }
  });

  panel.el.addEventListener('click', ({ target }) => {
    const fired = panel.is('fired-alert') && A.firedOf(panel.key);
    if (!fired) {
      return;
    }
    if (target.closest('[data-ea-edit]')) {
      A.edit(fired.rule);
    } else if (target.closest('[data-ea-acknowledge]')) {
      A.acknowledge([fired.id]);
    } else if (target.closest('[data-ea-open]')) {
      A.showTab('rules');
      A.open(fired.rule);
    } else if (target.closest('[data-ea-approve]')) {
      A.approveWorkflow(fired);
    } else if (target.closest('[data-ea-dismiss]')) {
      A.dismissWorkflow(fired);
    }
  });
})();
