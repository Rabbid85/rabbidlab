// Tools, Command line: PowerShell on the computer, as SYSTEM or as someone signed in there
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg, panel } = R;

  const ID = 'shell';
  const HOME = 'C:\\Windows\\System32';

  let user = '';
  let sessions = {};

  // one session each, with its own folder and its own lines
  function session() {
    const isGone = user !== 'system' && !T.computer().users().includes(user);
    if (isGone && !sessions[user]?.isRunning) {
      user = 'system';
    }

    sessions[user] ||= { lines: [], folder: '', typed: [], at: 0, isRunning: false };
    return sessions[user];
  }

  function reset() {
    user = 'system';
    sessions = {};
  }

  function promptText({ folder }) {
    if (folder) {
      return `PS ${folder}>`;
    }
    // someone's own starts in their profile, we only know where after the first command
    return user === 'system' ? `PS ${HOME}>` : 'PS>';
  }

  function linesHtml({ lines, isRunning }) {
    const shown = isRunning ? [...lines, ['note', 'Running…']] : lines;
    return shown.map(([kind, text]) => `<div class="tools-l-${kind}">${esc(text)}</div>`).join('');
  }

  function usersHtml() {
    return ['system', ...T.computer().users()].map((name) => `
      <button type="button" role="tab" data-shell-user="${esc(name)}" aria-selected="${name === user}">
        ${svg(name === 'system' ? 'shield' : 'user')}${esc(name === 'system' ? 'SYSTEM' : name)}
      </button>`).join('');
  }

  function draw() {
    if (!T.isShown(ID)) {
      return;
    }

    const open = session();
    $('tools-users').innerHTML = usersHtml();
    $('tools-out').innerHTML = linesHtml(open);
    $('tools-prompt').textContent = promptText(open);
    $('tools-command').disabled = open.isRunning;

    // the panel is what scrolls, the prompt is at the bottom of it
    panel.body.scrollTop = panel.body.scrollHeight;
    if (!open.isRunning) {
      $('tools-command').focus();
    }
  }

  function mount(pane) {
    pane.innerHTML = `
      <div class="fbar tools-bar">
        <span class="tools-as">Every command is recorded in the activity log.</span>
        <button type="button" class="tlink" id="tools-clear">Clear</button>
      </div>
      <div class="tools-runs" id="tools-users" role="tablist" aria-label="Runs as"></div>
      <div class="tools-term" id="tools-term">
        <div id="tools-out"></div>
        <form id="tools-shell">
          <span id="tools-prompt"></span>
          <input id="tools-command" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="4000" aria-label="Command">
        </form>
      </div>`;

    pane.addEventListener('click', clicked);
    $('tools-command').addEventListener('keydown', browseTyped);
    $('tools-shell').addEventListener('submit', (event) => {
      event.preventDefault();
      const command = $('tools-command').value.trim();
      $('tools-command').value = '';
      run(command);
    });
    draw();
  }

  function clicked(event) {
    const tab = event.target.closest('[data-shell-user]');
    if (tab) {
      user = tab.dataset.shellUser;
      draw();
    } else if (event.target.closest('#tools-clear')) {
      session().lines = [];
      draw();
    } else if (event.target.closest('#tools-term') && !String(getSelection())) {
      // unless they're selecting something to copy
      $('tools-command').focus();
    }
  }

  // Up and Down go through what was typed before
  function browseTyped(event) {
    const open = session();
    const steps = { ArrowUp: -1, ArrowDown: 1 };
    const step = steps[event.key];
    if (!step || !open.typed.length) {
      return;
    }

    event.preventDefault();
    open.at = Math.min(Math.max(open.at + step, 0), open.typed.length);
    event.target.value = open.typed[open.at] || '';
  }

  async function run(command) {
    const open = session();
    if (!command || open.isRunning) {
      return;
    }

    open.lines.push(['in', `${promptText(open)} ${command}`]);
    if (open.typed.at(-1) !== command) {
      open.typed.push(command);
    }
    open.at = open.typed.length;
    open.isRunning = true;

    const runAs = user === 'system' ? {} : { as: 'user', user };
    const request = T.computer().send('shell', { command, folder: open.folder, ...runAs });
    draw();

    try {
      showAnswer(open, await request);
    } catch (error) {
      open.lines.push(['err', error.cancelled ? 'Not run: your identity was not confirmed.' : error.message]);
    }
    open.isRunning = false;
    draw();
  }

  function showAnswer(open, { output, warning, exit, folder }) {
    if (output) {
      open.lines.push(['out', output]);
    }
    if (warning) {
      open.lines.push(['note', warning]);
    } else if (exit) {
      open.lines.push(['note', `Exit code ${exit}.`]);
    }
    open.folder = folder || open.folder;
  }

  T.add({ id: ID, name: 'Command line', icon: 'code', permission: 'seats.shell', mount, reset });
})();
