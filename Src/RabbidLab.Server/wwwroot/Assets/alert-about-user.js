// alerts about one user: the Alert me window and the Alerts tab in their side panel
(() => {
  const R = window.RabbidLab;
  const A = R.alerts;
  const { $, esc, svg, say, toast, sameText, listed } = R;

  let asked = null; // { user, events, severity, to }
  const nameOf = (user) => user.name || user.username;

  function rulesAbout(user) {
    const rules = A.data()?.rules || [];
    return rules.filter((rule) => (
      (rule.about && sameText(rule.about, user.username)) || (rule.aboutName && user.name && sameText(rule.aboutName, user.name))
    ));
  }

  function eventRow(event, isOnAlready) {
    const isPicked = isOnAlready || asked.events.has(event.id);
    const state = `${isPicked ? ' checked' : ''}${isOnAlready ? ' disabled' : ''}`;
    return `
      <label class="pk-row${isOnAlready ? ' ea-have' : ''}">
        <input type="checkbox" value="${esc(event.id)}"${state}>
        ${A.areaPicture(event.area)}
        <span class="pk-text">
          <b>${esc(event.user)}</b>
          <small>${isOnAlready ? 'Already on' : esc(event.area)}</small>
        </span>
      </label>`;
  }

  function draw() {
    const on = new Set(rulesAbout(asked.user).map((rule) => rule.event));
    const events = A.data().events.filter((event) => event.user && !event.notYet);
    $('ea-me-body').innerHTML = `
      <div class="pk-list ea-me-list">${events.map((event) => eventRow(event, on.has(event.id))).join('')}</div>
      <div class="ea-me-then">
        <div class="ea-then">
          <span>Severity</span>${A.fields.severity(asked.severity)}
          <span>Send to</span>${A.fields.sendTo}
        </div>
      </div>`;
    A.fields.addPicker($('ea-me-body'), { to: asked.to, getSeverity: () => asked.severity });
    drawSave();
  }

  function drawSave() {
    const { size } = asked.events;
    $('ea-me-save').disabled = !size;
    $('ea-me-save').textContent = size > 1 ? `Add ${size} alerts` : 'Add alert';
  }

  async function open(user) {
    await A.needData();
    if (!A.data()) {
      return;
    }
    asked = { user, events: new Set(), severity: 'warning', to: [...A.data().startTo] };
    const name = nameOf(user);
    $('ea-me-title').textContent = `Alert me about ${name}`;
    $('ea-me-lead').textContent = 'Pick what to hear about. '
      + `Alerts about ${name} are listed on the Alerts tab of their panel and in Alerts.`;
    say('ea-me-problem', '');
    draw();
    $('ea-me').showModal();
  }

  async function save() {
    const { user, events, severity, to } = asked;
    const name = nameOf(user);
    R.busy($('ea-me'), 'Adding the alerts', name);
    try {
      for (const event of events) {
        await A.post('rules', {
          event,
          about: user.username,
          aboutName: user.name || '',
          severity,
          to,
          from: 'user',
        });
      }
      $('ea-me').close();
      const happenings = [...events].map((id) => R.lowerFirst(A.eventOf(id).user));
      toast(events.size === 1 ? 'Alert added.' : `${events.size} alerts added.`, `You hear when ${name} ${listed(happenings)}.`, {
        action: { label: 'View', run: () => A.goToTab('rules') },
      });
    } catch (error) {
      say('ea-me-problem', error.message);
    } finally {
      R.busy($('ea-me'), '');
    }
  }

  $('ea-me').addEventListener('change', ({ target }) => {
    if (!target.matches('.ea-me-list input')) {
      return;
    }
    if (target.checked) {
      asked.events.add(target.value);
    } else {
      asked.events.delete(target.value);
    }
    drawSave();
  });
  $('ea-me').addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ea-severity]');
    if (button) {
      asked.severity = button.dataset.eaSeverity;
      draw();
    }
  });
  $('ea-me-cancel').addEventListener('click', () => $('ea-me').close());
  $('ea-me-save').addEventListener('click', save);

  // --- the Alerts tab ---
  function ruleRow(rule) {
    const event = A.eventOf(rule.event);
    return `
      <div class="mrow">
        ${A.areaPicture(event.area)}
        <div class="two">
          <b>${esc(event.user || A.nameOf(rule))}</b>
          <small>${esc(`${A.severityWord(rule.severity)} · ${A.sendsTo(rule)}`)}</small>
        </div>
        ${rule.on ? R.badge('On', 'green') : R.badge('Off', 'grey')}
      </div>`;
  }

  function userTab(user) {
    const rules = rulesAbout(user);
    const add = `
      <span class="dw-sec-do">
        <button type="button" class="small" data-ea-me="${esc(user.username)}" data-ea-me-name="${esc(user.name || '')}">
          ${svg('bell')}Alert me…
        </button>
      </span>`;
    const list = rules.length
      ? `<div class="dw-list">${rules.map(ruleRow).join('')}</div>`
      : R.none(`Nobody is alerted about ${nameOf(user)} yet.`);
    return R.section(`Alerts about ${esc(nameOf(user))} <small>${rules.length}</small>`, list, add);
  }

  R.panel.el.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ea-me]');
    if (button) {
      open({ username: button.dataset.eaMe, name: button.dataset.eaMeName });
    }
  });

  Object.assign(A, { rulesAbout, userTab, addAboutUser: open });
})();
