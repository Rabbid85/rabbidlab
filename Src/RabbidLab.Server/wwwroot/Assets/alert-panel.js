// an alert in the side panel. Everything in it saves by itself
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const { esc, panel, section, strip, qa, none, badge, count, oops, toast } = R;

  const LEARNED = ['ad.signin.new', 'ad.signin.hours'];

  // a condition without a value yet isn't saved, so it waits here
  let edited = { id: '', conditions: [] };

  function conditionsOf(rule) {
    if (edited.id !== rule.id) {
      edited = { id: rule.id, conditions: structuredClone(rule.conditions) };
    }
    return edited.conditions;
  }

  function whatHappens(rule, event) {
    const about = rule.aboutName || rule.about;
    const facts = [event.area, about && `Only for ${about}`, event.note].filter(Boolean).join(' · ');
    return `
      <div class="mrow ea-what">
        ${A.areaPicture(event.area)}
        <div class="two"><b>${esc(event.name)}</b><small>${esc(facts)}</small></div>
      </div>
      <label class="ea-name">
        <span>Name</span>
        <input class="ds-input" data-ea-field="name" value="${esc(rule.name)}" placeholder="${esc(event.name)}"
          maxlength="60" autocomplete="off">
      </label>`;
  }

  function onlyWhen(rule, event) {
    const limits = A.fields.limits(rule, event).map(({ name, control }) => `<label><span>${name}</span>${control}</label>`);
    const boxes = limits.length ? `<div class="ea-conds">${limits.join('')}</div>` : '';
    if (!boxes && !event.fields.length) {
      return none('It alerts each time this happens.');
    }
    return boxes + A.fields.conditions(conditionsOf(rule), event);
  }

  function learning() {
    const { days, accounts, since, learned } = A.data().learning;
    const buttons = [7, 14, 30].map((number) => `
      <button type="button" data-ea-learn="${number}" aria-pressed="${days === number}">${number} days</button>`);
    const known = `${count(accounts, 'account')} known${since ? ` since ${R.day(since)}` : ''}, ${learned} learned for ${days} days. `
      + 'An account alerts once it has been learned for the whole period.';
    return `
      <div class="ea-then">
        <span>Learning period</span>
        <div class="seg" role="group" aria-label="Learning period">${buttons.join('')}</div>
      </div>
      <p class="ea-text muted">
        ${accounts ? esc(known) : 'Nothing learned yet. Sign-ins are learned as the Security logs are read.'}
      </p>`;
  }

  function then(rule, event) {
    const workflow = `
      <span>Also</span>
      ${A.fields.workflow(rule, 'Do nothing else', (flow) => `Run ${flow.name} on the user, after someone approves`)}`;
    return `
      <div class="ea-then">
        <span>Severity</span>${A.fields.severity(rule.severity)}
        <span>Send to</span>${A.fields.sendTo}
        <span>Quiet hours</span>
        <label class="ea-sw">
          <input type="checkbox" class="switch" data-ea-field="quiet"${rule.quiet ? ' checked' : ''}>
          <span>${rule.quiet ? 'Sends even in quiet hours' : 'Waits until quiet hours end'}</span>
        </label>
        ${event.user ? workflow : ''}
      </div>`;
  }

  function firedRow(fired) {
    const facts = [R.when(fired.at), A.SENT[fired.sent], fired.state === 'new' && 'New'].filter(Boolean).join(' · ');
    return `
      <div class="mrow">
        ${A.severityPicture(fired.severity)}
        <div class="two"><b>${esc(fired.title)}</b><small>${esc(facts)}</small></div>
      </div>`;
  }

  function draw(rule) {
    const event = A.eventOf(rule.event);
    const conditions = conditionsOf(rule).length;
    const number = conditions ? ` <small>${conditions}</small>` : '';
    const fired = A.data().fired.filter((one) => one.rule === rule.id).slice(0, 10);

    panel.body.innerHTML = `
      ${R.pictureHead(A.areaPicture(event.area, 'pic dw-pic'), A.nameOf(rule), A.sentence(rule))}
      <div class="dw-bar">
        ${R.editButton('data-ea-edit', '')}
        ${qa('data-ea-test', 'bell', 'Send test')}
        ${qa('data-ea-turn', rule.on ? 'pause' : 'play', rule.on ? 'Turn off' : 'Turn on')}
        ${qa('data-ea-delete', 'trash', 'Delete')}
      </div>
      ${strip([
        ['State', rule.on ? badge('On', 'green') : badge('Off', 'grey')],
        ['Severity', A.severityBadge(rule.severity)],
        ['Send to', esc(A.sendsTo(rule))],
        ['Last 7 days', A.firedThisWeek(rule)],
        ['Added by', esc(rule.from === 'builtin' ? 'There to start with' : R.personName(rule.by))],
      ])}
      ${section('What happens', whatHappens(rule, event))}
      ${section('How often', A.fields.howOften(rule, event))}
      ${section(`Only when${number}`, onlyWhen(rule, event))}
      ${LEARNED.includes(rule.event) ? section('Learning', learning()) : ''}
      ${section('Then', then(rule, event))}
      ${section(`Fired <small>${fired.length}</small>`, fired.length
        ? `<div class="dw-list">${fired.map(firedRow).join('')}</div>`
        : none('It has not fired yet.'))}`;
  }

  function addPicker(rule, isOpen) {
    const to = [...rule.to];
    A.fields.addPicker(panel.body, {
      to,
      getSeverity: () => rule.severity,
      changed: () => A.save(rule, { to }),
      isOpen,
    });
  }

  function redraw(rule) {
    const isListOpen = Boolean(panel.body.querySelector('.np-menu:popover-open'));
    const { scrollTop } = panel.body;
    draw(rule);
    addPicker(rule, isListOpen);
    panel.body.scrollTop = scrollTop;
  }

  function open(id) {
    const rule = A.ruleOf(id);
    draw(rule);
    addPicker(rule, false);
    panel.open('alert', id);
  }

  document.addEventListener('rabbidlab:alerts', () => {
    if (!panel.is('alert')) {
      return;
    }
    const rule = A.ruleOf(panel.key);
    if (rule) {
      redraw(rule);
    } else {
      panel.close();
    }
  });

  async function saveConditions(rule) {
    const conditions = conditionsOf(rule);
    if (!A.fields.areFilled(conditions)) {
      redraw(rule);
      return;
    }
    if (!await A.save(rule, { conditions })) {
      edited.id = '';
      redraw(rule);
    }
  }

  async function saveLearning(days) {
    try {
      await A.post('learning', { days });
      toast('Saved.', `Unusual sign-ins alert after ${days} days of learning.`);
    } catch (error) {
      oops(error);
    }
  }

  panel.el.addEventListener('click', ({ target }) => {
    const rule = panel.is('alert') && A.ruleOf(panel.key);
    if (!rule) {
      return;
    }

    if (target.closest('[data-ea-edit]')) {
      A.edit(rule.id);
    } else if (target.closest('[data-ea-test]')) {
      A.test(rule);
    } else if (target.closest('[data-ea-turn]')) {
      A.turn(rule, !rule.on);
    } else if (target.closest('[data-ea-delete]')) {
      A.remove([rule]);
    } else if (target.closest('[data-ea-learn]')) {
      saveLearning(Number(target.closest('[data-ea-learn]').dataset.eaLearn));
    } else if (A.fields.clickCondition(target, conditionsOf(rule), A.eventOf(rule.event))) {
      saveConditions(rule);
      if (target.closest('[data-ea-add]')) {
        panel.body.querySelector('.ea-cond:last-child input').focus();
      }
    } else {
      const change = A.fields.readClick(target, rule);
      const isChanged = change && Object.entries(change).some(([field, value]) => rule[field] !== value);
      if (isChanged) {
        A.save(rule, change);
      }
    }
  });

  panel.el.addEventListener('change', ({ target }) => {
    const rule = panel.is('alert') && A.ruleOf(panel.key);
    if (!rule) {
      return;
    }
    if (A.fields.changeCondition(target, conditionsOf(rule))) {
      saveConditions(rule);
      return;
    }
    const change = A.fields.readChange(target);
    if (change) {
      A.save(rule, change);
    }
  });

  A.open = open;
  A.forgetEdits = () => {
    edited.id = '';
  };
})();
