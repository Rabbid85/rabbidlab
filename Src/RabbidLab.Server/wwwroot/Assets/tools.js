// Devices: the Tools tab of a computer's panel. The tools are listed down the left and the open one fills the rest:
// Processes (what is running now, and End), Services (Start, Stop, Restart) and Command line (one PowerShell command
// at a time, as SYSTEM). Each is its own permission, works only
// on computers in the tiers the person's roles reach (tiers.js), and asks the computer's client over the request it
// keeps open. The lists are live while they show and stop when they don't. The page itself is console.js.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, get, toast, has, panel, section, none } = R;

  const TOOLS = [['processes', 'Processes', 'activity', 'seats.processes', 3000], ['services', 'Services', 'gear', 'seats.services', 8000], ['shell', 'Command line', 'code', 'seats.shell', 0]];
  const HOME = 'C:\\Windows\\System32'; // where the command line starts, until the computer says where a command ended
  const SLOW = 12000; // how soon a list that could not be read is tried again
  const mine = () => TOOLS.filter((t) => has(t[3]));
  // The command line of one computer: what was typed and what came back, the folder it is in, and what was typed before.
  const newShell = () => ({ lines: [], folder: '', busy: false, typed: [], at: -1 });
  const st = { id: '', tool: '', find: '', rows: { processes: null, services: null }, error: '', sure: 0, busy: {}, timer: 0, reading: false, shell: newShell() };
  const computer = () => D.computers().find((c) => c.id === st.id);
  const showing = () => !!st.id && panel.shows('seats', st.id) && !!panel.body.querySelector('#tools-pane');

  // --- The tab ----------------------------------------------------------------------------------------------------------
  const tabs0 = D.hooks.seatTabs;
  D.hooks.seatTabs = (c) => [...(tabs0?.(c) || []), ...(!c.server && c.approved && mine().length ? [['tools', 'Tools', '']] : [])];
  const pane0 = D.hooks.seatPane;
  D.hooks.seatPane = (c, tab) => {
    if (tab !== 'tools') {
      if (st.id) stop();
      return pane0 ? pane0(c, tab) : null;
    }
    const reach = mine().filter((t) => D.reaches(t[3], c));
    // Above their roles' tier: it says why, and nothing is asked of the computer.
    if (!reach.length) {
      stop();
      return section(`${svg('lock')}Your roles cannot work on ${esc(c.computer)}`, `<p class="dw-how">${esc(`${c.computer} is in tier ${c.tier}${c.tierBy ? `, where ${c.tierBy} put it${c.tierWhy ? ` (${c.tierWhy})` : ''}` : ''}. A role works only on computers in its own tier and the tiers below it.`)}</p>`
        + '<p class="dw-how">You can still read its details, software, updates and activity.</p>');
    }
    if (st.id !== c.id) Object.assign(st, { id: c.id, tool: reach[0][0], find: '', rows: { processes: null, services: null }, error: '', sure: 0, busy: {}, shell: newShell() });
    if (!reach.some((t) => t[0] === st.tool)) st.tool = reach[0][0];
    // The panel is drawn after this returns. Drawn again with nothing changed, the tool that is open is left as it is.
    queueMicrotask(() => { const pane = panel.body.querySelector('#tools-pane'); if (pane && !pane.firstChild) mount(); });
    return `<div class="tools"><nav class="tools-nav" aria-label="Tools">${mine().map(([id, label, icon, perm]) => `<button type="button" data-tools-tool="${id}"${id === st.tool ? ' class="on"' : ''}`
      + `${D.reaches(perm, c) ? '' : ' disabled data-tip="Above your tier"'}>${svg(icon)}${label}</button>`).join('')}</nav><div class="tools-pane" id="tools-pane"></div></div>`;
  };

  // --- The open tool ----------------------------------------------------------------------------------------------------
  const words = { Running: ['online', 'Running'], Stopped: ['offline', 'Stopped'], StartPending: ['waiting', 'Starting'], StopPending: ['waiting', 'Stopping'], Paused: ['waiting', 'Paused'],
    PausePending: ['waiting', 'Pausing'], ContinuePending: ['waiting', 'Resuming'] };
  const mb = (bytes) => `${Math.round(bytes / 1048576).toLocaleString()} MB`;
  const grids = {
    processes: (el, rows) => R.grid({
      el, key: 'tools-processes', headButton: true, sort: { key: 'cpu', dir: -1 }, redraw: draw, empty: st.find ? 'No process matches.' : 'No processes.',
      cols: [
        { key: 'name', label: 'Name', w: 160, fixed: true, get: (p) => p.name, cell: (p) => `<b class="ell">${esc(p.name)}</b>` },
        { key: 'pid', label: 'PID', w: 55, on: true, get: (p) => p.pid, text: (p) => String(p.pid), cell: (p) => `<span class="muted">${p.pid}</span>` },
        { key: 'user', label: 'User', w: 130, on: true, get: (p) => p.user || '', cell: (p) => `<span class="muted ell">${esc(p.user || '-')}</span>` },
        { key: 'cpu', label: 'CPU', w: 60, on: true, get: (p) => p.cpu, text: (p) => `${p.cpu.toFixed(1)}%`, cell: (p) => `<span class="tools-num${p.cpu >= 25 ? ' hot' : ''}">${p.cpu.toFixed(1)}%</span>` },
        { key: 'memory', label: 'Memory', w: 75, on: true, get: (p) => p.memory, text: (p) => mb(p.memory), cell: (p) => `<span class="tools-num">${mb(p.memory)}</span>` },
        { key: 'path', label: 'Path', w: 320, get: (p) => p.path || '', cell: (p) => `<span class="muted ell">${esc(p.path || '-')}</span>` },
      ],
      // End asks once more on the button itself.
      tail: () => ({ w: 150, cell: (p) => `<span class="acts"><button type="button" class="small${st.sure === p.pid ? ' danger solid' : ''}" data-tools-end="${p.pid}"${st.busy[`p${p.pid}`] ? ' disabled' : ''}>`
        + `${st.busy[`p${p.pid}`] ? 'Ending' : st.sure === p.pid ? `End ${esc(p.name)}?` : 'End'}</button></span>` }),
    }).draw(rows),
    services: (el, rows) => R.grid({
      el, key: 'tools-services', headButton: true, sort: { key: 'display', dir: 1 }, redraw: draw, empty: st.find ? 'No service matches.' : 'No services.',
      cols: [
        { key: 'display', label: 'Name', w: 200, fixed: true, get: (s) => s.display, cell: (s) => `<b class="ell">${esc(s.display)}</b>` },
        { key: 'name', label: 'Service', w: 120, on: true, get: (s) => s.name, cell: (s) => `<span class="muted ell">${esc(s.name)}</span>` },
        { key: 'status', label: 'Status', w: 90, on: true, get: (s) => (words[s.status] || ['', s.status])[1],
          cell: (s) => (st.busy[`s${s.name}`] ? `<span class="state waiting">${st.busy[`s${s.name}`]}</span>` : `<span class="state ${(words[s.status] || ['waiting'])[0]}">${esc((words[s.status] || ['', s.status])[1])}</span>`) },
        { key: 'start', label: 'Startup', w: 125, on: true, get: (s) => s.start || '', cell: (s) => `<span class="muted">${esc(s.start || '-')}</span>` },
      ],
      tail: () => ({ w: 140, cell: (s) => {
        const off = st.busy[`s${s.name}`] ? ' disabled' : '';
        const act = (what, label, no = false) => `<button type="button" class="small" data-tools-svc="${what}" data-name="${esc(s.name)}" data-display="${esc(s.display)}"${off || (no ? ' disabled' : '')}>${label}</button>`;
        return `<span class="acts">${s.status === 'Running' ? act('restart', 'Restart', !s.canStop) + act('stop', 'Stop', !s.canStop) : s.status === 'Stopped' ? act('start', 'Start', s.start === 'Disabled') : ''}</span>`;
      } }),
    }).draw(rows),
  };
  const shown = () => {
    const q = st.find.trim().toLowerCase();
    const rows = st.rows[st.tool] || [];
    return !q ? rows : rows.filter((r) => (st.tool === 'processes' ? `${r.name} ${r.pid} ${r.user}` : `${r.display} ${r.name}`).toLowerCase().includes(q));
  };
  function draw() {
    const el = panel.body.querySelector('#tools-grid');
    if (el && st.rows[st.tool]) grids[st.tool](el, shown());
  }
  // The pane of the open tool: its bar, then the list, or why there isn't one.
  const mount = () => {
    const pane = panel.body.querySelector('#tools-pane');
    if (!pane) return;
    if (st.tool === 'shell') { mountShell(pane); return; }
    const label = TOOLS.find((t) => t[0] === st.tool)[1].toLowerCase();
    pane.innerHTML = `<div class="fbar tools-bar"><span class="fcombo"><input type="search" id="tools-find" autocomplete="off" spellcheck="false" placeholder="Filter ${label}" aria-label="Filter ${label}" value="${esc(st.find)}"></span>`
      + '<span class="tools-live" id="tools-live"><i></i>Live</span></div>'
      + (st.rows[st.tool] ? '<div class="table" id="tools-grid"></div>' : st.error ? none(st.error) : '<div id="tools-wait"></div>');
    const wait = pane.querySelector('#tools-wait');
    if (wait) R.skeleton(wait, 'rows', 6);
    pane.querySelector('#tools-live').hidden = !st.rows[st.tool] || !!st.error;
    draw();
    if (!st.timer && !st.reading) read();
  };

  // --- The command line -------------------------------------------------------------------------------------------------
  const term = () => st.shell.lines.map(([kind, text]) => `<div class="tools-l-${kind}">${esc(text)}</div>`).join('') + (st.shell.busy ? '<div class="tools-l-note">Running…</div>' : '');
  const prompt = () => `PS ${st.shell.folder || HOME}>`;
  function mountShell(pane) {
    pane.innerHTML = `<div class="fbar tools-bar"><span class="tools-as">Runs as <b>SYSTEM</b> on ${esc(computer()?.computer || 'the computer')}. Every command is recorded in the activity log.</span>`
      + '<button type="button" class="tlink" id="tools-clear">Clear</button></div>'
      + `<div class="tools-term" id="tools-term"><div id="tools-out">${term()}</div><form id="tools-shell"><span id="tools-prompt">${esc(prompt())}</span>`
      + `<input id="tools-cmd" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="4000" aria-label="Command"${st.shell.busy ? ' disabled' : ''}></form></div>`;
    panel.body.scrollTop = 1e9; // the line to type on, at the foot: the panel is the one thing that scrolls
  }
  const drawShell = () => {
    const out = panel.body.querySelector('#tools-out');
    if (!out) return;
    out.innerHTML = term();
    $('tools-prompt').textContent = prompt();
    $('tools-cmd').disabled = st.shell.busy;
    panel.body.scrollTop = 1e9;
    if (!st.shell.busy) $('tools-cmd').focus();
  };
  const runShell = async (typed) => {
    const [c, sh] = [computer(), st.shell];
    const command = typed.trim();
    if (!c || !command || sh.busy) return;
    sh.lines.push(['in', `${prompt()} ${command}`]);
    if (sh.typed[sh.typed.length - 1] !== command) sh.typed.push(command);
    Object.assign(sh, { at: -1, busy: true });
    drawShell();
    try {
      const said = await D.confirmed(() => send(`/api/clients/${encodeURIComponent(c.id)}/tools/shell`, { command, folder: sh.folder }));
      if (said.output) sh.lines.push(['out', said.output]);
      if (said.warning) sh.lines.push(['note', said.warning]);
      else if (said.exit) sh.lines.push(['note', `Exit code ${said.exit}.`]);
      if (said.folder) sh.folder = said.folder;
    } catch (e) {
      sh.lines.push(['err', e.cancelled ? 'Not run: your identity was not confirmed.' : e.message]);
    }
    sh.busy = false;
    if (st.shell === sh && st.tool === 'shell') drawShell();
  };
  panel.el.addEventListener('submit', (e) => {
    if (e.target.id !== 'tools-shell') return;
    e.preventDefault();
    const box = $('tools-cmd');
    const typed = box.value;
    box.value = '';
    runShell(typed);
  });
  // Up and Down go through what was typed before, as in a console window.
  panel.el.addEventListener('keydown', (e) => {
    if (e.target.id !== 'tools-cmd' || (e.key !== 'ArrowUp' && e.key !== 'ArrowDown')) return;
    const sh = st.shell;
    if (!sh.typed.length) return;
    e.preventDefault();
    sh.at = e.key === 'ArrowUp' ? (sh.at < 0 ? sh.typed.length - 1 : Math.max(0, sh.at - 1)) : sh.at < 0 || sh.at >= sh.typed.length - 1 ? -1 : sh.at + 1;
    e.target.value = sh.at < 0 ? '' : sh.typed[sh.at];
  });

  // --- Reading, while it shows ------------------------------------------------------------------------------------------
  function stop() {
    clearTimeout(st.timer);
    Object.assign(st, { id: '', timer: 0, sure: 0 });
  }
  const again = (ms) => {
    clearTimeout(st.timer);
    st.timer = setTimeout(read, ms);
  };
  async function read() {
    st.timer = 0;
    if (!showing()) { stop(); return; }
    if (st.tool === 'shell') return; // nothing to read until a command is typed
    // Not asked while the tab is hidden, or while End waits for its second click (the row would move).
    if (document.visibilityState !== 'visible' || st.sure) { again(1500); return; }
    const [id, tool] = [st.id, st.tool];
    const every = TOOLS.find((t) => t[0] === tool)[4];
    st.reading = true;
    try {
      const got = await get(`/api/clients/${encodeURIComponent(id)}/tools/${tool}`);
      if (st.id !== id) return;
      const first = !st.rows[tool] || !!st.error;
      st.rows[tool] = got[tool] || [];
      st.error = '';
      if (st.tool === tool) { if (first) mount(); else draw(); }
      again(every);
    } catch (e) {
      if (st.id !== id) return;
      st.rows[tool] = null;
      st.error = e.message;
      if (st.tool === tool) mount();
      again(SLOW);
    } finally {
      st.reading = false;
    }
  }
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible' && showing() && !st.reading) again(0); });

  // --- Clicks -----------------------------------------------------------------------------------------------------------
  panel.el.addEventListener('input', (e) => {
    if (e.target.id !== 'tools-find') return;
    st.find = e.target.value;
    draw();
  });
  const failed = (what, e) => { if (!e.cancelled) toast(what, e.message, { tone: 'warn' }); };
  panel.el.addEventListener('click', async (e) => {
    const on = (attr) => e.target.closest(`[${attr}]`);
    const c = computer();
    const tool = on('data-tools-tool');
    if (tool && !tool.disabled) {
      Object.assign(st, { tool: tool.dataset.toolsTool, find: '', sure: 0, error: '' });
      panel.body.querySelectorAll('[data-tools-tool]').forEach((b) => b.classList.toggle('on', b === tool));
      mount();
      again(0);
      return;
    }
    const end = on('data-tools-end');
    if (end && c) {
      const pid = Number(end.dataset.toolsEnd);
      const p = (st.rows.processes || []).find((x) => x.pid === pid);
      if (!p) return;
      if (st.sure !== pid) { st.sure = pid; draw(); return; }
      st.sure = 0;
      st.busy[`p${pid}`] = true;
      draw();
      try {
        await D.confirmed(() => send(`/api/clients/${encodeURIComponent(c.id)}/tools/processes/end`, { pid, name: p.name }));
        toast(`${p.name} was ended on ${c.computer}.`);
      } catch (err) {
        failed(`Could not end ${p.name} on ${c.computer}.`, err);
      }
      delete st.busy[`p${pid}`];
      again(0);
      return;
    }
    const svc = on('data-tools-svc');
    if (svc && c) {
      const { toolsSvc: what, name, display } = svc.dataset;
      st.busy[`s${name}`] = { restart: 'Restarting', stop: 'Stopping', start: 'Starting' }[what];
      draw();
      try {
        await D.confirmed(() => send(`/api/clients/${encodeURIComponent(c.id)}/tools/services/do`, { name, what }));
        toast(`${display} was ${{ restart: 'restarted', stop: 'stopped', start: 'started' }[what]} on ${c.computer}.`);
      } catch (err) {
        failed(`Could not ${what} ${display} on ${c.computer}.`, err);
      }
      delete st.busy[`s${name}`];
      again(0);
      return;
    }
    if (e.target.closest('#tools-clear')) { st.shell.lines = []; drawShell(); return; }
    // A click in the command line's window types there, unless text is being selected to copy.
    if (e.target.closest('#tools-term') && !String(getSelection())) $('tools-cmd')?.focus();
    // A click anywhere else takes back End's question.
    if (st.sure) { st.sure = 0; draw(); }
  });
  panel.el.addEventListener('close', stop);
})();
