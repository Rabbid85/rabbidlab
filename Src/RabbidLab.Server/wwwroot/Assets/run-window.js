// Devices, the window that runs a script or a quick action on computers. Restart and updates have their own, in fix.js
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, send, get, toast, has, say, many, names, oops, options, BRAKE } = R;

  const dialog = $('run-dialog');
  const TEST_READ_EVERY = 1500;
  const TEST_WAIT = 6 * 60000;
  const SOON = 'within 15 minutes';
  const TODAY = 'within a day';

  // soon: a computer that's off gets 15 minutes to come back, not a day
  const ACTIONS = {
    script: {
      title: () => 'Run script',
      button: 'Run',
      sent: 'Script sent.',
      note: 'Runs as SYSTEM. The script, its output and who ran it are recorded in the Queue.',
    },
    check: {
      title: () => 'Check for updates',
      button: 'Check',
      sent: 'Update check started.',
      note: 'Each computer scans Windows Update for missing updates. Results appear under Windows updates within a few minutes.',
    },
    shutdown: {
      title: (computers) => `Shut down ${computers}?`,
      button: 'Shut down',
      sent: 'Shutdown requested.',
      soon: true,
      hasTimer: true,
    },
    lock: {
      title: (computers) => `Lock ${computers}?`,
      button: 'Lock',
      sent: 'Lock requested.',
      soon: true,
      note: 'Signed-in users are returned to the sign-in screen. Their apps keep running, and they need their password to unlock.',
    },
    signout: {
      title: (computers) => `Sign out all users on ${computers}?`,
      button: 'Sign out',
      sent: 'Sign-out requested.',
      soon: true,
      note: 'All users are signed out immediately. Unsaved work is lost.',
    },
    message: {
      title: () => 'Send a message',
      button: 'Send',
      sent: 'Message sent.',
      soon: true,
      note: 'The message appears for all signed-in users until they close it, for up to an hour.',
    },
    client: {
      title: (computers) => `Update the client on ${computers}?`,
      button: 'Update',
      sent: 'Client update requested.',
      soon: true,
      note: 'Each client installs the version on this server now instead of at its next scheduled check, then restarts. Clients already on that version only restart.',
    },
    gpupdate: {
      title: (computers) => `Run gpupdate on ${computers}?`,
      button: 'Run gpupdate',
      sent: 'gpupdate requested.',
      soon: true,
      note: 'Computer policy is reapplied now, and user policy for signed-in users. The Group Policy tabs refresh their results a minute or two later.',
    },
  };

  let run = null; // { kind, computers, language, set }
  let testing = null; // id of the test job we're waiting for

  const isOnline = (computer) => D.stateOf(computer) === 'online';
  const pickedScript = () => D.scripts.find($('run-script').value);
  const isTyped = () => run.kind === 'script' && !$('run-script').value && has('seats.scripts.edit');

  const scriptOptions = R.scriptOpts.on($('run-opts'), {
    of: () => {
      const script = run?.kind === 'script' && pickedScript();
      return script ? { script, set: run.set } : null;
    },
    where: () => ({ clients: run.computers.map((computer) => computer.id) }),
    changed: () => drawForm(),
  });

  // --- drawing ---
  function noteText() {
    const action = ACTIONS[run.kind];
    const isImmediate = action.hasTimer && $('run-timer').value === '0';
    let note = action.note;

    if (isImmediate) {
      note = 'Signed-in users get no warning. Open apps are closed and unsaved work is lost.';
    } else if (action.hasTimer) {
      const time = $('run-timer').selectedOptions[0].textContent;
      note = `Signed-in users are warned ${time} before the shutdown. Work they have not saved by then is lost.`;
    }

    return note + D.later(run.computers, action.soon ? SOON : TODAY);
  }

  function show(ids, visible) {
    for (const id of ids) {
      $(id).hidden = !visible;
    }
  }

  function drawForm() {
    const isScript = run.kind === 'script';
    const isMessage = run.kind === 'message';
    const { hasTimer } = ACTIONS[run.kind];
    const script = isScript ? pickedScript() : null;
    const typed = isTyped();
    const hasOptions = !!script?.options.length;
    const isBig = run.computers.length > BRAKE;

    show(['run-script', 'run-script-label'], isScript);
    show(['run-opts'], hasOptions);
    show(['run-typed', 'run-save-row'], typed);
    show(['run-copy'], script?.text && has('seats.scripts.edit'));
    show(['run-test'], script || typed);
    show(['run-message', 'run-message-label'], isMessage);
    show(['run-timer', 'run-timer-label'], hasTimer);
    show(['run-form'], isScript || isMessage || hasTimer || isBig);

    // the text shows the options as they start, not what was picked
    show(['run-preview'], script?.text && !hasOptions);
    $('run-preview').textContent = script?.text || '';

    const isIncomplete = hasOptions && !!R.scriptOpts.missing(script, run.set);
    const hasNothing = (isScript && !script && !typed) || (isMessage && !$('run-message').value.trim());
    $('run-test-go').disabled = isIncomplete;
    $('run-go').disabled = isIncomplete || hasNothing;

    R.press($('run-lang'), 'lang', run.language);
    $('run-text').placeholder = run.language === 'cmd' ? 'ipconfig /flushdns' : 'Get-Service Spooler';
  }

  function useScript() {
    run.set = R.scriptOpts.start(pickedScript());
    $('run-opts').innerHTML = scriptOptions.html('run');
    drawForm();
  }

  function scriptGroup(title, scripts, selected) {
    if (!scripts.length) {
      return '';
    }
    const choices = scripts.map((script) => [script.id, `${script.name} (${D.languages[script.language]})`]);
    return `<optgroup label="${title}">${options(choices, selected)}</optgroup>`;
  }

  function fillScripts(selected) {
    const scripts = has('seats.scripts.run') ? D.scripts.all() : [];
    const own = scripts.filter((script) => !script.builtIn);
    const builtIn = scripts.filter((script) => script.builtIn);
    const html = scriptGroup('Your scripts', own, selected)
      + scriptGroup('Built-in', builtIn, selected)
      + (has('seats.scripts.edit') ? '<option value="">Enter a script</option>' : '');

    $('run-script').innerHTML = html || '<option value="" disabled selected>No scripts in the library</option>';
  }

  function fillTestComputers() {
    const online = run.computers.filter(isOnline);
    const others = run.computers.filter((computer) => !isOnline(computer));
    const choices = [
      ...online.map((computer) => [computer.id, computer.computer]),
      ...others.map((computer) => [computer.id, `${computer.computer} (offline)`]),
    ];
    $('run-test-on').innerHTML = options(choices);
  }

  function clearForm() {
    testing = null;
    $('run-text').value = '';
    $('run-message').value = '';
    $('run-timer').value = '5';
    $('run-count').value = '';
    show(['run-test-out', 'run-save-form'], false);
    show(['run-save'], true);
    say('run-problem', '');
  }

  // --- opening ---
  async function openWindow(kind, computers, scriptId = '') {
    const approved = computers.filter((computer) => computer.approved);
    if (!approved.length) {
      toast('No computers selected.', 'Select approved computers.', { tone: 'warn' });
      return;
    }
    if (R.fix.does(kind)) {
      R.fix.open(kind, approved);
      return;
    }

    if (kind === 'script') {
      try {
        await D.scripts.load();
      } catch (error) {
        oops(error);
        return;
      }
    }

    run = { kind, computers: approved, language: 'powershell' };
    const action = ACTIONS[kind];
    const count = approved.length;

    clearForm();
    fillScripts(scriptId);
    fillTestComputers();
    $('run-title').textContent = action.title(many(count));
    $('run-lead').textContent = `On ${names(approved)}.`;
    $('run-go').textContent = action.button;
    $('run-count-label').textContent = `This affects ${count} computers. Type ${count} to confirm`;
    show(['run-count', 'run-count-label'], count > BRAKE);
    $('run-note').textContent = noteText();
    useScript();

    dialog.showModal();
    if (kind === 'message') {
      $('run-message').focus();
    }
  }

  // whoever can make jobs gets the full page, with a schedule
  function runScripts(ids) {
    if (has('jobs.manage')) {
      R.jobs.runScripts(ids);
      return;
    }

    const approved = D.computers().filter((computer) => computer.approved);
    const ticked = approved.filter((computer) => D.picked.has(computer.id));
    openWindow('script', ticked.length ? ticked : approved, ids[0]);
  }

  // --- saving what was typed ---
  function editCopy() {
    const script = pickedScript();
    $('run-script').value = '';
    $('run-text').value = script.text.replace(/\r\n/g, '\n');
    run.language = script.language;
    useScript();
    $('run-text').focus();
  }

  function askName() {
    show(['run-save'], false);
    show(['run-save-form'], true);
    $('run-save-name').value = '';
    $('run-save-name').focus();
  }

  async function saveTyped() {
    const name = $('run-save-name').value.trim();
    if (!name) {
      $('run-save-name').focus();
      return;
    }

    R.doing($('run-save-go'), 'Saving');
    try {
      const saved = await send('/api/devices/scripts', {
        name,
        language: run.language,
        text: $('run-text').value,
        minutes: 10,
      });
      await D.scripts.load();

      fillScripts(saved.id);
      show(['run-save-form'], false);
      show(['run-save'], true);
      say('run-problem', '');
      useScript();
      toast('Script saved.', `${name} was added to Scripts.`);
    } catch (error) {
      showProblem(error);
    }
    R.doing($('run-save-go'));
  }

  function showProblem(error) {
    if (!error.cancelled) {
      say('run-problem', error.message);
    }
  }

  // --- sending it ---
  function scriptToSend() {
    if ($('run-script').value) {
      return { script: $('run-script').value, set: run.set };
    }
    return { language: run.language, text: $('run-text').value };
  }

  async function sendRun() {
    const { kind, computers } = run;
    const action = ACTIONS[kind];
    const body = { kind, clients: computers.map((computer) => computer.id) };

    if (kind === 'script') {
      Object.assign(body, scriptToSend());
    }
    if (kind === 'message') {
      body.text = $('run-message').value;
    }
    if (action.hasTimer) {
      body.timer = Number($('run-timer').value);
    }
    if (computers.length > BRAKE) {
      body.count = Number($('run-count').value) || 0;
    }

    R.doing($('run-go'), 'Sending');
    try {
      const job = await send('/api/devices/run', body);
      dialog.close();
      toast(action.sent, `On ${names(computers)}.`, {
        action: { label: 'Queue', run: () => R.queue.open(`device:${job.id}`) },
      });
      if (!R.waiting.on()) {
        await D.openJob(job.id);
      }
    } catch (error) {
      showProblem(error);
    }
    R.doing($('run-go'));
  }

  // --- trying it on one computer first ---
  function showTest(text, isBad = false) {
    show(['run-test-out'], true);
    $('run-test-out').textContent = text;
    $('run-test-out').classList.toggle('bad', isBad);
  }

  async function showTestResult(id, computer, target) {
    const path = `/api/devices/jobs/${encodeURIComponent(id)}/output/${encodeURIComponent(computer.id)}`;
    const { output } = await get(path).catch(() => ({ output: [] }));
    if (testing !== id) {
      return;
    }

    const step = target.steps[0];
    const facts = [`${computer.computer}: ${D.jobStateName(target.state)}`];
    if (step) {
      facts.push(`exit ${step.exit ?? 'unknown'}`, R.duration(step.seconds));
    }
    if (target.problem) {
      facts.push(target.problem);
    }

    const written = output.join('\n').trim() || 'No output.';
    showTest(`${facts.join(' · ')}\n\n${written}`, target.state !== 'done' || !!step?.exit);
  }

  async function waitForTest(id, computer) {
    const stopAt = Date.now() + TEST_WAIT;

    while (testing === id && Date.now() < stopAt) {
      await new Promise((resolve) => {
        setTimeout(resolve, TEST_READ_EVERY);
      });

      const job = await get(`/api/devices/jobs/${encodeURIComponent(id)}`).catch(() => null);
      const target = job?.targets.find((t) => t.client === computer.id);
      if (!target || testing !== id || target.state === 'waiting') {
        continue;
      }
      if (target.state === 'running') {
        showTest(`Running on ${computer.computer}…`);
        continue;
      }

      await showTestResult(id, computer, target);
      return;
    }
  }

  async function testRun() {
    const computer = run.computers.find((c) => c.id === $('run-test-on').value);
    R.doing($('run-test-go'), 'Testing');

    try {
      const job = await send('/api/devices/run', { kind: 'script', clients: [computer.id], ...scriptToSend() });
      testing = job.id;
      say('run-problem', '');
      showTest(`Sent to ${computer.computer}. Waiting for the client to start the job…`);
      await waitForTest(job.id, computer);
    } catch (error) {
      showProblem(error);
    }
    R.doing($('run-test-go'));
  }

  // --- clicks ---
  $('run-script').addEventListener('change', useScript);
  $('run-message').addEventListener('input', drawForm);
  $('run-timer').addEventListener('change', () => {
    $('run-note').textContent = noteText();
  });
  $('run-lang').addEventListener('click', (event) => {
    const button = event.target.closest('button');
    if (button) {
      run.language = button.dataset.lang;
      drawForm();
    }
  });

  $('run-copy').addEventListener('click', editCopy);
  $('run-save').addEventListener('click', askName);
  $('run-save-go').addEventListener('click', saveTyped);
  $('run-save-name').addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      saveTyped();
    }
  });

  $('run-test-go').addEventListener('click', testRun);
  $('run-go').addEventListener('click', sendRun);
  $('run-cancel').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => {
    testing = null;
  });

  D.run = openWindow;
  D.runScripts = runScripts;
})();
