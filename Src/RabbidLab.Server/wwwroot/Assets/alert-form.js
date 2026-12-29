// the New alert window: what can happen on the left, how it alerts on the right. Edit opens the same one filled in
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const { $, esc, svg, say, settingRow, toast } = R;

  const FIELDS = [
    'event', 'name', 'times', 'minutes', 'per', 'distinct', 'conditions',
    'computers', 'after', 'percent', 'severity', 'to', 'quiet', 'workflow',
  ];

  let editing = '';
  let draft = null;
  let area = ''; // listed on its own until a word is typed

  function newDraft() {
    return {
      event: '',
      name: '',
      times: 1,
      minutes: 10,
      per: 'account',
      distinct: '',
      conditions: [],
      computers: '',
      after: 15,
      percent: 90,
      severity: 'warning',
      to: [...A.data().startTo],
      quiet: false,
      workflow: '',
    };
  }

  // --- what can happen ---
  function eventButton(event) {
    const note = event.notYet || event.note;
    const state = ` aria-current="${draft.event === event.id}"${event.notYet ? ' disabled' : ''}`;
    return `
      <button type="button" class="ea-ev" data-ea-event="${esc(event.id)}"${state}>
        <span class="ea-pic">${svg(A.AREA_ICONS[event.area] || 'bell')}</span>
        <span><b>${esc(event.name)}</b>${note ? `<small>${esc(note)}</small>` : ''}</span>
      </button>`;
  }

  function drawEvents() {
    const typed = $('ea-build-find').value.trim().toLowerCase();
    const found = A.data().events.filter((event) => {
      const words = `${event.name} ${event.area} ${event.note || ''}`.toLowerCase();
      return typed ? words.includes(typed) : !area || event.area === area;
    });

    const byArea = Map.groupBy(found, (event) => event.area);
    const lists = [...byArea].map(([name, events]) => {
      const heading = byArea.size > 1 || !area ? `<p class="ea-grp">${esc(name)}</p>` : '';
      return heading + events.map(eventButton).join('');
    });
    $('ea-build-events').innerHTML = lists.join('')
      || '<p class="hint">Nothing matches. Try another word, or clear the search.</p>';
  }

  // --- how it alerts ---
  function settingRows(event) {
    const { fields } = A;
    const name = `
      <input class="ds-input" data-ea-field="name" value="${esc(draft.name)}" placeholder="${esc(event.name)}" maxlength="60"
        autocomplete="off" aria-label="Name">`;
    const hold = `
      <input type="checkbox" class="switch" data-ea-hold aria-label="Hold it in quiet hours"${draft.quiet ? '' : ' checked'}>`;
    const rows = [
      settingRow(esc(event.name), esc(event.note || ''), `<span class="ea-in">${esc(event.area)}</span>`),
      settingRow('Name', 'Shown in the list and on the alert.', name),
      settingRow('Only when', 'How much, or how often, before it alerts.', fields.howOften(draft, event)),
      ...fields.limits(draft, event).map((limit) => settingRow(limit.name, limit.about, limit.control)),
    ];

    if (event.fields.length) {
      rows.push(`
        <div class="ds-row ea-wide">
          <div class="ds-l">
            <b>Conditions</b>
            <span>It alerts only when every one of them is true.</span>
            ${fields.conditions(draft.conditions, event)}
          </div>
        </div>`);
    }

    const aboutSeverity = 'Critical, Warning or Info. It sets the colour and the order it is listed in.';
    rows.push(settingRow('Severity', aboutSeverity, fields.severity(draft.severity)));
    rows.push(settingRow('Send to', 'Notification channels to send this alert to.', fields.sendTo));
    if (event.user) {
      const run = fields.workflow(draft, 'Nothing', (flow) => `${flow.name} on the user, after someone approves`);
      rows.push(settingRow('Run', `What ${esc(R.app())} does when the alert is raised.`, run));
    }
    const aboutQuiet = 'Hold it until quiet hours end. Turn this off to send it at once, even in quiet hours.';
    rows.push(settingRow('Quiet hours', aboutQuiet, hold));
    return rows.join('');
  }

  function drawSave() {
    $('ea-build-save').disabled = !draft.event || !A.fields.areFilled(draft.conditions);
  }

  function drawSettings() {
    const event = A.eventOf(draft.event);
    drawSave();
    if (!event) {
      $('ea-build-rows').innerHTML = '<p class="muted ea-none">Select what can happen, at the left.</p>';
      return;
    }
    $('ea-build-rows').innerHTML = settingRows(event);
    A.fields.addPicker($('ea-build-rows'), { to: draft.to, getSeverity: () => draft.severity });
  }

  // --- opening it ---
  async function open(rule = null) {
    await A.needData();
    if (!A.data()) {
      return;
    }

    editing = rule ? rule.id : '';
    draft = newDraft();
    if (rule) {
      Object.assign(draft, structuredClone(rule), { workflow: rule.workflow || '' });
    }
    area = rule ? A.areaOf(rule) : A.shownArea();

    $('ea-build-find').value = '';
    $('ea-build-find').placeholder = area ? `Search ${area}, or type to search every area` : 'Search by name, or by what it watches';
    $('ea-build-what').textContent = area ? `What can happen in ${area}` : 'What can happen';
    $('ea-build-lead').textContent = area ? `An alert for ${area}.` : 'An alert for anything that can happen.';
    $('ea-build-title').textContent = rule ? `Edit ${A.nameOf(rule)}` : 'New alert';
    $('ea-build-save').textContent = rule ? 'Save' : 'Add the alert';
    say('ea-build-problem', '');
    drawEvents();
    drawSettings();
    $('ea-build').showModal();
    $('ea-build-find').focus();
  }

  function pickEvent(id) {
    const event = A.eventOf(id);
    Object.assign(draft, {
      event: id,
      severity: event.severity,
      times: event.times,
      minutes: event.minutes,
      per: event.per,
      distinct: event.distinct,
      conditions: [],
      computers: '',
    });
    if (!event.user) {
      draft.workflow = '';
    }
    drawEvents();
    drawSettings();
  }

  async function save() {
    const rule = Object.fromEntries(FIELDS.map((field) => [field, draft[field]]));
    const event = A.eventOf(draft.event);
    R.busy($('ea-build'), 'Saving the alert', draft.name || event.name);
    try {
      const { id } = editing
        ? await A.post(`rules/${editing}`, rule)
        : await A.post('rules', { ...rule, from: 'new' });
      $('ea-build').close();
      A.forgetEdits();
      toast('Alert saved.', A.sentence(A.ruleOf(id)));
      if (R.where()[0] !== 'alerts') {
        location.hash = '#alerts';
      }
      A.showTab('rules', event.area);
      A.open(id);
    } catch (error) {
      say('ea-build-problem', error.message);
    } finally {
      R.busy($('ea-build'), '');
    }
  }

  // --- the boxes ---
  $('ea-build-find').addEventListener('input', drawEvents);
  $('ea-build').addEventListener('input', ({ target }) => {
    if (target.dataset.eaPart === 'value') {
      A.fields.changeCondition(target, draft.conditions);
      drawSave();
    }
  });
  $('ea-build').addEventListener('change', ({ target }) => {
    if (target.dataset.eaPart === 'value') {
      return;
    }
    if (target.matches('[data-ea-hold]')) {
      draft.quiet = !target.checked;
      return;
    }

    const change = A.fields.readChange(target);
    if (change) {
      Object.assign(draft, change);
    }
    if (change || A.fields.changeCondition(target, draft.conditions)) {
      drawSettings();
    }
  });
  $('ea-build').addEventListener('click', ({ target }) => {
    const event = target.closest('[data-ea-event]');
    if (event) {
      pickEvent(event.dataset.eaEvent);
      return;
    }

    const change = A.fields.readClick(target, draft);
    if (change) {
      Object.assign(draft, change);
      drawSettings();
    } else if (A.fields.clickCondition(target, draft.conditions, A.eventOf(draft.event))) {
      drawSettings();
      if (target.closest('[data-ea-add]')) {
        $('ea-build-rows').querySelector('.ea-cond:last-child input').focus();
      }
    }
  });
  $('ea-build-cancel').addEventListener('click', () => $('ea-build').close());
  $('ea-build-save').addEventListener('click', save);

  A.addNew = () => open();
  A.edit = async (id) => {
    await A.needData();
    const rule = A.ruleOf(id);
    if (rule) {
      open(rule);
    }
  };
})();
