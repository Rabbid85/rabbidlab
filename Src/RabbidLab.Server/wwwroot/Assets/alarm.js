// The red bar over every page: an alert stays there until somebody acknowledges it (Banners.cs). One about a watched program has Actions
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, toast, say } = R;

  const SOUND_AGAIN = 9000;
  const bar = $('alarm');
  const SIREN = `
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <path d="M7 18v-5a5 5 0 0 1 10 0v5M4 21h16M12 3v2M4.4 6.4l1.4 1.4M19.6 6.4l-1.4 1.4"/>
    </svg>`;

  let items = [];
  let version = 0;
  let isWatching = false;
  let known = new Set(); // only a new one sounds
  let ending = ''; // the program being ended

  // --- the siren ---
  // browsers stay silent until the page has been clicked or typed in
  let audio = null;

  function playTone(at) {
    const tone = audio.createOscillator();
    const gain = audio.createGain();
    tone.type = 'square';
    tone.frequency.setValueAtTime(880, at);
    tone.frequency.setValueAtTime(660, at + 0.25);
    gain.gain.setValueAtTime(0.04, at);
    gain.gain.setValueAtTime(0, at + 0.48);
    tone.connect(gain).connect(audio.destination);
    tone.start(at);
    tone.stop(at + 0.5);
  }

  function soundSiren(times) {
    try {
      audio ||= new window.AudioContext();
      if (audio.state === 'suspended') {
        audio.resume().catch(() => {});
      }
      for (let i = 0; i < times; i++) {
        playTone(audio.currentTime + i * 0.5);
      }
    } catch {
      // no sound here, the bar still shows
    }
  }

  setInterval(() => {
    if (items.length && !document.hidden) {
      soundSiren(2);
    }
  }, SOUND_AGAIN);

  // --- the bar ---
  function stateText(program) {
    const parts = [];
    if (program.ended) {
      parts.push('It was ended.');
    } else if (program.gone) {
      parts.push('It is no longer running.');
    } else {
      parts.push(program.endProblem ? `The client could not end it: ${program.endProblem}` : 'It was not ended.');
    }
    if (program.fileBlocked) {
      parts.push('Its file is blocked.');
    }
    if (program.blocked) {
      parts.push('The network is blocked.');
    }
    return parts.join(' ');
  }

  function textHtml({ text, program }) {
    if (!program?.isProcess || !program.path) {
      return esc(text);
    }
    const who = program.user ? `Run by ${program.user} from` : 'Run from';
    const path = esc(program.path).replaceAll('\\', '\\<wbr>'); // a long path goes on after a \
    return `${esc(`${stateText(program)} ${who} `)}${path}`;
  }

  function actionsOf(program) {
    const actions = [];
    if (program?.canEnd) {
      actions.push({
        act: 'end',
        icon: 'x',
        label: 'End program',
        disabled: !program.canTell,
        hint: program.canTell ? '' : 'Needs a newer client',
      });
    }
    if (program?.canBlock) {
      actions.push({ act: 'block', icon: 'lock', label: 'Block network…' });
    }
    if (program?.canAllow) {
      actions.push({ act: 'allow', icon: 'check', label: program.isCommand ? 'Allow this command…' : 'Allow this program…' });
    }
    return actions;
  }

  function actionsButton(program) {
    if (ending && ending === program?.id) {
      return '<button type="button" class="alarm-act" disabled>Ending</button>';
    }
    if (!actionsOf(program).length) {
      return '';
    }
    return `<button type="button" class="alarm-act" data-alarm-actions aria-haspopup="menu">Actions${svg('chevron-down')}</button>`;
  }

  function draw() {
    document.body.classList.toggle('has-alarm', items.length > 0);
    bar.hidden = !items.length;
    if (!items.length) {
      bar.innerHTML = '';
      return;
    }

    const [item] = items;
    const more = items.length > 1 ? ` · 1 of ${items.length} not acknowledged` : '';
    const all = items.length > 1 ? '<button type="button" data-alarm-ack="">Acknowledge all</button>' : '';
    const html = `
      <div class="alarm-in">
        <span class="alarm-mark">${SIREN}</span>
        <div>
          <b>${esc(item.title)}</b>
          <span>${textHtml(item)}${esc(more)}</span>
        </div>
        ${actionsButton(item.program)}
        ${all}
        <button type="button" class="alarm-ack" data-alarm-ack="${esc(item.id)}">Acknowledge</button>
      </div>`;

    // an open menu hangs on its button, leave it alone when nothing changed
    if (html !== draw.html || !bar.firstChild) {
      draw.html = html;
      bar.innerHTML = html;
    }
  }

  function show(answer) {
    version = answer.version;
    items = answer.items;
    const isNew = items.some((item) => !known.has(item.id));
    known = new Set(items.map((item) => item.id));
    draw();
    R.needs?.look(); // they're under What needs you too
    if (isNew) {
      soundSiren(4);
    }
  }

  // waits on the server for the next change, as long as someone can see the page
  async function watch() {
    if (isWatching || document.hidden || !R.has('alerts.banner')) {
      return;
    }

    isWatching = true;
    let wait = 0;
    try {
      show(await R.get(`/api/banners${version ? `?since=${version}` : ''}`, { held: Boolean(version) }));
    } catch {
      wait = 5000;
    }
    isWatching = false;
    setTimeout(watch, wait);
  }

  async function reload() {
    show(await R.get('/api/banners'));
  }

  async function acknowledge(id) {
    show(await send('/api/banners/acknowledge', { id }));
  }

  // --- Actions ---
  function fileOf(program) {
    return program.isCommand ? program.path.split('\\').pop() : program.name;
  }

  async function endProgram(program) {
    ending = program.id;
    draw();
    try {
      const { ended } = await send(`/api/devices/watch/seen/${encodeURIComponent(program.id)}/end`, {});
      ending = '';
      await reload();
      toast(ended ? `${fileOf(program)} ended on ${program.computer}.` : `${fileOf(program)} was no longer running on ${program.computer}.`);
    } catch (error) {
      ending = '';
      draw();
      if (!error.cancelled) {
        toast(`Could not end ${fileOf(program)} on ${program.computer}.`, error.message, { tone: 'warn' });
      }
    }
  }

  let allowing = null; // the alert Allow was picked on

  function askAllow(item) {
    const { program } = item;
    allowing = item;
    $('al-title').textContent = program.isCommand ? 'Allow this command?' : `Allow ${program.name}?`;
    $('al-lead').textContent = program.isCommand
      ? 'The client no longer ends this exact command, and no alert is sent when it runs.'
      : 'The client no longer blocks this exact file, and no alert is sent when it is seen. Another version of the file is not allowed.';
    $('al-where').innerHTML = R.options([['', program.computer], ['all', 'All computers']], '');
    say('al-problem', '');
    $('al-dialog').showModal();
  }

  async function allow() {
    const { id, program } = allowing;
    const isEverywhere = $('al-where').value === 'all';
    R.doing($('al-go'), 'Allowing');
    try {
      const { waits } = await send(`/api/devices/watch/seen/${encodeURIComponent(program.id)}/allow`, { everywhere: isEverywhere });
      $('al-dialog').close();
      await acknowledge(id);
      const what = program.isCommand ? 'Command' : program.name;
      const where = isEverywhere ? 'all computers' : program.computer;
      const note = waits
        ? `A client older than ${waits} can still end it until it updates.`
        : 'Each computer follows at its next check-in, within 5 minutes.';
      toast(`${what} allowed on ${where}.`, note);
    } catch (error) {
      if (!error.cancelled) {
        say('al-problem', error.message);
      }
    }
    R.doing($('al-go'));
  }

  function openActions(button) {
    const [item] = items;
    R.actions.open(button, {
      items: actionsOf(item.program),
      pick(act) {
        if (act === 'end') {
          endProgram(item.program);
        } else if (act === 'allow') {
          askAllow(item);
        } else {
          D.askBlock(D.computers().filter((computer) => computer.id === item.program.client));
        }
      },
    });
  }

  bar.addEventListener('click', async (event) => {
    const actions = event.target.closest('[data-alarm-actions]');
    if (actions) {
      openActions(actions);
      return;
    }

    const button = event.target.closest('[data-alarm-ack]');
    if (!button) {
      return;
    }
    R.doing(button, 'Acknowledging');
    try {
      await acknowledge(button.dataset.alarmAck);
    } catch (error) {
      R.doing(button);
      toast('Could not acknowledge the alert.', error.message, { tone: 'warn' });
    }
  });

  $('al-go').addEventListener('click', allow);
  $('al-cancel').addEventListener('click', () => $('al-dialog').close());

  // blocked or not, the bar says which
  $('nb-dialog').addEventListener('close', () => {
    if (items.length) {
      reload().catch(() => {});
    }
  });

  R.alarms = { now: () => items, ack: acknowledge };
  document.addEventListener('rabbidlab:me', watch);
  document.addEventListener('visibilitychange', watch);
  watch();
})();
