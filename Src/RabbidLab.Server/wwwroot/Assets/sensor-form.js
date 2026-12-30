// Add a sensor and Edit. The fields of each kind are in sensor-fields.js
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg, say, options, settingRow } = R;
  const S = R.sensors;
  const F = S.form;

  // no group has a name that starts with a space
  const NEW_GROUP = ' new';
  const MOST_TAGS = 8;

  const dialog = $('sensor-dialog');
  const fields = $('sd-fields');
  const answerBox = $('sd-out');
  const moreRows = $('sd-more-rows');
  const every = $('sd-every');
  const downAfter = $('sd-down');
  const tagInput = $('sd-tag-in');

  // --- the kinds down the left ---
  const GROUPS = [
    ['answer', 'Availability'],
    ['health', 'Health'],
    ['seat', 'On a computer'],
  ];

  const kindLink = ([key, { name, icon, signsIn }]) => `
    <a href="#" data-kind="${key}"${key === F.kind ? ' aria-current="true"' : ''}>
      ${svg(icon)}<span>${name}</span>${signsIn ? svg('key', 'sd-key') : ''}
    </a>`;

  function drawKinds() {
    const search = $('sd-find').value.trim().toLowerCase();
    const found = Object.entries(S.KINDS).filter(([, { name, about }]) => `${name} ${about}`.toLowerCase().includes(search));
    const groups = GROUPS.map(([key, name]) => {
      const kinds = found.filter(([, { group }]) => group === key);
      return kinds.length ? `<p class="rail-label">${name}</p>${kinds.map(kindLink).join('')}` : '';
    });
    $('sd-type-list').innerHTML = groups.join('') || '<p class="hint sd-none">No matching sensor types.</p>';
  }

  // --- the form ---
  function drawMore() {
    const hasMore = S.isTimed(F);
    $('sd-more').hidden = !hasMore;
    if (hasMore) {
      $('sd-more-title').textContent = `${S.KINDS[F.kind].name} options`;
      moreRows.innerHTML = F.moreOptions();
    }
  }

  function drawFields() {
    fields.innerHTML = F.fields();
    answerBox.innerHTML = S.KINDS[F.kind].signsIn
      ? '<p class="hint">Check now signs in and lists what can be monitored.</p>'
      : '';
    drawMore();
  }

  const focusFirstField = () => fields.querySelector('input')?.focus();

  function setKind(kind) {
    F.kind = kind;
    const { name, about } = S.KINDS[kind];
    drawKinds();
    $('sd-kind-name').textContent = name;
    $('sd-kind-about').textContent = about;
    if (!F.editing) {
      chooseInterval(kind);
    }
    drawFields();
    drawAlerts();
  }

  // hardware and certificates don't change by the minute
  const SLOW = { hw: 300, disk: 300, cert: 3600 };

  function chooseInterval(kind) {
    every.value = SLOW[kind] || 60;
    downAfter.value = kind === 'cert' ? 1 : 2;
  }

  // --- its alerts ---
  function downText() {
    const misses = Number(downAfter.value);
    const seconds = misses * Number(every.value);
    let time = `${seconds} seconds`;
    if (seconds >= 3600) {
      time = R.count(Math.round(seconds / 3600), 'hour');
    } else if (seconds >= 90) {
      time = `${Math.round(seconds / 60)} minutes`;
    }
    const checks = misses === 1 ? '1 failed check' : `${misses} failed checks in a row`;
    return `Marked down after ${checks} (about ${time}).`;
  }

  function drawAlerts() {
    const { values, editing } = F;
    // not itself, and nothing that already waits for it
    const waiting = editing ? [editing.id, ...S.dependents(editing.id).map(({ id }) => id)] : [];
    const others = S.all.filter(({ id }) => !waiting.includes(id));
    const parent = others.find(({ id }) => id === values.dependsOn);
    if (!parent) {
      values.dependsOn = '';
    }

    const choices = [['', 'None'], ...others.map((sensor) => [sensor.id, `${sensor.name} · ${S.address(sensor)}`])];
    $('sd-alerts').innerHTML = S.alertTypeRow(values.rule) + settingRow(
      'Depends on',
      'While the selected sensor is down, this sensor does not alert.',
      `<select data-al="dep" aria-label="Depends on">${options(choices, values.dependsOn)}</select>`,
    );
    const quiet = parent ? ` No alerts while ${parent.name} is down.` : '';
    $('sd-alert-sum').innerHTML = `<p class="sd-sum">${svg('info')}<span>${esc(downText() + quiet)}</span></p>`;
  }

  $('sd-alerts').addEventListener('change', ({ target }) => {
    if (target.dataset.al === 'dep') {
      F.values.dependsOn = target.value;
      drawAlerts();
      return;
    }
    S.pickAlertType(target, F.values.rule, (id) => {
      F.values.rule = id;
      drawAlerts();
    });
  });
  every.addEventListener('change', drawAlerts);
  downAfter.addEventListener('change', drawAlerts);

  // --- tags ---
  const tagChip = (tag) => `
    <span class="sd-tag">${esc(tag)}<button type="button" data-untag="${esc(tag)}" aria-label="Remove tag ${esc(tag)}">×</button></span>`;

  function drawTags() {
    for (const chip of $('sd-tags').querySelectorAll('.sd-tag')) {
      chip.remove();
    }
    tagInput.insertAdjacentHTML('beforebegin', F.values.tags.map(tagChip).join(''));
  }

  function addTag() {
    const { tags } = F.values;
    const tag = tagInput.value.replace(/,/g, '').trim().toLowerCase();
    tagInput.value = '';
    if (tag && !tags.includes(tag) && tags.length < MOST_TAGS) {
      tags.push(tag);
      drawTags();
    }
  }

  tagInput.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' || e.key === ',') {
      e.preventDefault();
      addTag();
    } else if (e.key === 'Backspace' && !tagInput.value) {
      F.values.tags.pop();
      drawTags();
    }
  });
  tagInput.addEventListener('blur', addTag);
  $('sd-tags').addEventListener('click', ({ target }) => {
    if (target.dataset.untag === undefined) {
      tagInput.focus();
      return;
    }
    F.values.tags = F.values.tags.filter((tag) => tag !== target.dataset.untag);
    drawTags();
  });

  // --- its group ---
  function drawGroups(group) {
    const choices = [['', 'No group'], ...S.groups.map((name) => [name, name])];
    $('sd-group').innerHTML = R.newChoice(NEW_GROUP, 'New group…') + options(choices, group);
    $('sd-group-new').value = '';
    $('sd-group-new').hidden = true;
  }

  $('sd-group').addEventListener('change', ({ target }) => {
    const isNew = target.value === NEW_GROUP;
    $('sd-group-new').hidden = !isNew;
    if (isNew) {
      $('sd-group-new').focus();
    }
  });

  // --- opening it ---
  async function readLists() {
    [F.logins, F.computers] = await Promise.all([
      R.get('/api/sensors/logins'),
      R.get('/api/sensors/seats'),
      R.channels.load(),
    ]);
  }

  // prefill is { kind, name, values } for a new one that is half known already
  S.edit = async (sensor, group, prefill = {}) => {
    let problem = '';
    try {
      await readLists();
    } catch (err) {
      problem = err.message;
    }

    F.start(sensor);
    Object.assign(F.values, prefill.values);
    $('sd-title').textContent = sensor ? `Edit ${sensor.name}` : 'Add a sensor';
    $('sd-name').value = sensor ? sensor.name : prefill.name || '';
    $('sd-save').textContent = sensor ? 'Save' : 'Add sensor';
    $('sd-delete').hidden = !sensor;
    $('sd-dev').hidden = Boolean(sensor || prefill.kind);
    $('sd-find').value = '';
    tagInput.value = '';
    if (sensor) {
      every.value = sensor.every;
      downAfter.value = sensor.downAfter ?? (sensor.every >= 3600 ? 1 : 2);
    }
    drawTags();
    drawGroups(sensor ? sensor.group || '' : group ?? S.filteredGroup());
    setKind(sensor ? sensor.kind : prefill.kind || 'ping');
    say('sd-problem', problem);
    dialog.showModal();
    focusFirstField();
  };

  // a sign-in for a device we only see the page of
  S.signIn = (id) => {
    const device = S.deviceOf(S.find(id));
    const { kind, product } = S.signInFor(device);
    S.edit(null, device.group, S.signInPrefill(device, kind, product));
  };

  S.signInPrefill = ({ head, name }, kind, product = 'truenas') => ({
    kind,
    name,
    values: { product, target: S.hostOf(head), partOf: head.id },
  });

  $('sd-find').addEventListener('input', drawKinds);
  $('sd-types').addEventListener('click', (e) => {
    const link = e.target.closest('[data-kind]');
    if (link) {
      e.preventDefault();
      setKind(link.dataset.kind);
      focusFirstField();
    }
  });

  // --- typing in it ---
  function readField({ target }) {
    if (target.dataset.f) {
      F.values[target.dataset.f] = target.value;
    }
  }

  fields.addEventListener('input', readField);
  fields.addEventListener('change', (e) => {
    readField(e);
    // these show or hide other fields
    if (['login', 'value', 'privacy'].includes(e.target.dataset.f)) {
      drawFields();
    }
  });
  fields.addEventListener('click', ({ target }) => {
    if (target.dataset.v !== undefined) {
      F.values[target.dataset.f] = target.dataset.v;
      drawFields();
    }
  });

  moreRows.addEventListener('change', ({ target }) => {
    if (target.id === 'sd-cert') {
      F.values.certDays = Number(target.value);
    } else {
      F.values.invert = target.checked;
    }
  });
  moreRows.addEventListener('click', ({ target }) => {
    if (target.dataset.wait) {
      F.values.timeout = Number(target.dataset.wait);
      drawMore();
    }
  });

  // --- Check now ---
  const PART_STATES = { ok: 'OK', warn: 'Warning', bad: 'Critical' };

  function answerWords({ ok, ms, note, title, detail }) {
    if (!ok) {
      return { heading: note || 'No response', line: [detail, 'You can still add the sensor.'] };
    }

    const replied = ms === null ? '' : `Responded in ${S.milliseconds(ms)}`;
    switch (F.kind) {
      case 'ping':
        return { heading: replied, line: [detail] };
      case 'web':
        return { heading: replied, line: [note, detail] };
      case 'port':
        return { heading: `Port ${F.values.port} is open`, line: [replied, detail] };
      case 'dns':
        return { heading: note, line: [replied, detail] };
      default:
        return { heading: title || note || 'Responded', line: [detail] };
    }
  }

  function answerCard(answer) {
    const { heading, line } = answerWords(answer);
    const isFine = answer.ok && !answer.warn;
    let look = answer.warn ? ' ember' : '';
    if (!answer.ok) {
      look = ' bad';
    }
    return `
      <div class="ustatus">
        <span class="big-ic${look}">${svg(isFine ? 'check' : 'alert')}</span>
        <div class="ustatus-text">
          <b>${esc(heading)}</b>
          <span>${esc(line.filter(Boolean).join(' · '))}</span>
        </div>
      </div>`;
  }

  function partRow({ key, name, now, state }) {
    const watched = F.values.watch[F.kind];
    const isWatched = !watched || watched.includes(key);
    return `
      <label class="row sd-watch">
        <input type="checkbox" data-watch="${esc(key)}"${isWatched ? ' checked' : ''}>
        <span class="t">
          <b>${esc(name)}</b>
          <span>${esc(now)}</span>
        </span>
        <span class="sd-now ${state}">${PART_STATES[state] || ''}</span>
      </label>`;
  }

  function certificateNote(pin) {
    const bytes = pin.split(':');
    const short = `${bytes.slice(0, 4).join(':')}:…:${bytes.slice(-2).join(':')}`;
    return `
      <p class="sd-pin">
        ${svg('alert')}
        <span>
          The device uses a self-signed certificate. ${esc(R.app())} trusts this certificate
          (<code data-tip="${esc(pin)}">SHA-256 ${esc(short)}</code>) and warns if it changes.
        </span>
      </p>`;
  }

  function showAnswer(answer) {
    const parts = answer.parts?.length ? `<div class="rows">${answer.parts.map(partRow).join('')}</div>` : '';
    F.values.pins[F.pinKey()] = answer.pin;
    answerBox.innerHTML = answerCard(answer) + parts + (answer.pin ? certificateNote(answer.pin) : '');
  }

  answerBox.addEventListener('change', () => {
    const ticked = [...answerBox.querySelectorAll('[data-watch]:checked')];
    F.values.watch[F.kind] = ticked.map(({ dataset }) => dataset.watch);
  });

  $('sd-try').addEventListener('click', async () => {
    const asked = F.pinKey();
    say('sd-problem', '');
    answerBox.innerHTML = '';
    R.busy($('sd-pane'), 'Checking…');
    R.doing($('sd-try'), 'Checking');
    $('sd-save').disabled = true;
    try {
      const answer = await R.send('/api/sensors/try', formBody());
      // slow device, they picked another kind by now
      if (F.pinKey() === asked) {
        showAnswer(answer);
      }
    } catch (err) {
      say('sd-problem', err.message);
    } finally {
      R.busy($('sd-pane'), '');
      R.doing($('sd-try'));
      $('sd-save').disabled = false;
    }
  });

  // --- saving ---
  function formBody() {
    const group = $('sd-group').value;
    return {
      ...F.body(),
      name: $('sd-name').value,
      group: group === NEW_GROUP ? $('sd-group-new').value : group,
      every: Number(every.value),
      downAfter: Number(downAfter.value),
    };
  }

  const addressOf = (sensor) => `/api/sensors/${encodeURIComponent(sensor.id)}`;

  $('sd-save').addEventListener('click', async () => {
    R.doing($('sd-save'), 'Saving');
    try {
      S.take(await R.send(F.editing ? addressOf(F.editing) : '/api/sensors', formBody()));
      dialog.close();
      S.draw();
    } catch (err) {
      say('sd-problem', err.message);
    } finally {
      R.doing($('sd-save'));
    }
  });

  async function deleteSensor(sensor) {
    try {
      S.take(await R.send(`${addressOf(sensor)}/delete`, {}));
      dialog.close();
      S.draw();
    } catch (err) {
      say('sd-problem', err.message);
    }
  }

  $('sd-delete').addEventListener('click', () => {
    const sensor = F.editing;
    R.sure(`Delete ${sensor.name}?`, 'The sensor history is also deleted.', 'Delete', () => deleteSensor(sensor));
  });

  $('sd-cancel').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', F.forgetLogin);

  // --- Dev only: a sensor that works or fails on its own ---
  $('sd-dev').addEventListener('click', ({ target }) => {
    const { fill } = target.dataset;
    if (!fill) {
      return;
    }
    const number = String(1 + Math.floor(Math.random() * 99)).padStart(2, '0');
    F.values.target = `${fill}-${number}.rabbidlab.test`;
    $('sd-name').value = fill === 'down' ? 'Test sensor that goes down' : 'Test sensor';
    setKind('ping');
  });
})();
