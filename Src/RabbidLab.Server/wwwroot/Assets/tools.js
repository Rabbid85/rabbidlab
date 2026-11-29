// Devices: the Tools tab of a computer's panel. The tools are listed down the left and the open one fills the rest:
// Processes (what is running now, and End), Services (Start, Stop, Restart), Command line (one PowerShell command at
// a time, as SYSTEM or as someone who is signed in) and Event log (the newest events, to filter and read). Each is its
// own permission, works only on computers in the tiers the person's roles reach (tiers.js), and asks the computer's
// client over the request it keeps open. The lists are live while they show and stop when they don't. The page itself
// is console.js.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, get, toast, sure, clock, has, panel, section, none } = R;

  // id, name, icon, permission, and how often it is read again while it shows (0: never by itself)
  const TOOLS = [['processes', 'Processes', 'activity', 'seats.processes', 3000], ['services', 'Services', 'gear', 'seats.services', 8000], ['shell', 'Command line', 'code', 'seats.shell', 0],
    ['events', 'Event log', 'history', 'seats.events', 20000]];
  const SLOW = 12000; // how soon a list that could not be read is tried again
  const HOME = 'C:\\Windows\\System32'; // where SYSTEM's command line starts, until the computer says where a command ended
  const mine = () => TOOLS.filter((t) => has(t[3]));
  // The tools that are files of their own (files.js, registry.js, drives.js, screen.js): each draws its own pane, reads
  // for itself, and stops and starts over with the panel. before: the tool it goes in front of in the list.
  const MORE = {};
  // A small window that asks for a name (New folder, Rename): the name typed, or null when cancelled.
  const askName = (title, lead, value = '', button = 'Save') => new Promise((done) => {
    const d = document.createElement('dialog');
    d.className = 'dialog tools-named';
    d.innerHTML = `<h2>${esc(title)}</h2><p class="dialog-lead">${esc(lead)}</p><div class="form-in"><label for="tools-named-box">Name</label><input class="ds-input" id="tools-named-box" autocomplete="off" spellcheck="false" maxlength="255"></div>`
      + `<div class="dialog-foot"><button type="button" data-named="no">Cancel</button><button type="button" class="primary" data-named="yes">${esc(button)}</button></div>`;
    document.body.append(d);
    const box = d.querySelector('input');
    box.value = value;
    let answer = null;
    const close = (yes) => { answer = yes ? box.value.trim() || null : null; d.close(); };
    d.addEventListener('click', (e) => { const b = e.target.closest('[data-named]'); if (b) close(b.dataset.named === 'yes'); });
    box.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); close(true); } });
    d.addEventListener('close', () => { d.remove(); done(answer); });
    d.showModal();
    box.focus();
    box.select();
  });
  R.tools = {
    add: (t) => {
      const at = t.before ? TOOLS.findIndex((x) => x[0] === t.before) : -1;
      TOOLS.splice(at < 0 ? TOOLS.length : at, 0, [t.id, t.name, t.icon, t.perm, 0]);
      MORE[t.id] = t;
    },
    // What a tool of its own needs from here: the computer open in the panel, its tools' address, and whether this tool shows.
    id: () => st.id,
    computer: () => D.computers().find((c) => c.id === st.id),
    url: (path) => `/api/clients/${encodeURIComponent(st.id)}/tools/${path}`,
    shows: (id) => showing() && st.tool === id,
    failed: (what, e) => failed(what, e),
    named: askName,
    // A tree of folders or keys (Files, Registry): the root, then each open node's children, as far as they are known.
    // kids(key) gives [{ key, label, icon, dim, tip, more }] or null while unknown; open holds the opened keys, on the one
    // shown; p is the tool's attribute prefix: data-<p>-go on a node, data-<p>-twist on its arrow.
    tree: ({ root, kids, open, on, p, menu = false }) => {
      const node = (n, depth) => {
        const isOpen = open.has(n.key);
        const below = isOpen ? kids(n.key) : null;
        return `<div class="tools-node${n.key === on ? ' on' : ''}${n.dim ? ' dim' : ''}" data-d="${Math.min(depth, 9)}">`
          + `<button type="button" class="tools-tw" data-${p}-twist="${esc(n.key)}" aria-label="${isOpen ? 'Collapse' : 'Expand'} ${esc(n.label)}" aria-expanded="${isOpen}"${n.more === false ? ' disabled' : ''}>${n.more === false ? '' : svg('right')}</button>`
          + `<button type="button" class="tools-tn" data-${p}-go="${esc(n.key)}"${n.tip ? ` data-tip="${esc(n.tip)}"` : ''}>${svg(n.icon)}<span>${esc(n.label)}</span></button>`
          + `${menu && !n.dim ? `<button type="button" class="tools-km" data-${p}-kmore="${esc(n.key)}" data-tip="Actions" aria-label="Actions for ${esc(n.label)}" aria-haspopup="menu">${svg('dots')}</button>` : ''}</div>`
          + (below ? below.map((k) => node(k, depth + 1)).join('') : '');
      };
      return `<button type="button" class="tools-tn tools-root${on === root.key ? ' on' : ''}" data-${p}-go="${esc(root.key)}">${svg(root.icon)}<span>${esc(root.label)}</span></button>`
        + (kids(root.key) || []).map((k) => node(k, 0)).join('');
    },
    size: (n) => (n >= 2 ** 40 ? `${(n / 2 ** 40).toFixed(1)} TB` : n >= 2 ** 30 ? `${(n / 2 ** 30).toFixed(1)} GB` : n >= 2 ** 20 ? `${(n / 2 ** 20).toFixed(1)} MB` : n >= 1024 ? `${Math.round(n / 1024)} KB` : `${n} bytes`),
  };
  // The command line of one computer: who it runs as now, and a session for each (its lines, its folder, what was typed).
  const newShell = () => ({ who: 'system', of: {} });
  // The event log's filter (no log ticked is every log), the event that is open, and what the computer said of its answer.
  const newEvents = () => ({ logs: new Set(), levels: new Set(['1', '2', '3']), hours: 24, open: -1, more: false, warning: '' });
  const st = { id: '', tool: '', find: '', rows: {}, error: '', busy: {}, picked: new Set(), timer: 0, reading: false, shell: newShell(), ev: newEvents() };
  const computer = () => D.computers().find((c) => c.id === st.id);
  const showing = () => !!st.id && panel.shows('seats', st.id) && !!panel.body.querySelector('#tools-pane');
  const url = (path) => `/api/clients/${encodeURIComponent(st.id)}/tools/${path}`;
  const failed = (what, e) => { if (!e.cancelled) toast(what, e.message, { tone: 'warn' }); };

  // --- The tab ----------------------------------------------------------------------------------------------------------
  const tabs0 = D.hooks.seatTabs;
  D.hooks.seatTabs = (c) => [...(tabs0?.(c) || []), ...(!c.server && c.approved && mine().length ? [['tools', 'Tools', '']] : [])];
  const pane0 = D.hooks.seatPane;
  D.hooks.seatPane = (c, tab) => {
    if (tab !== 'tools') {
      stop();
      return pane0 ? pane0(c, tab) : null;
    }
    const reach = mine().filter((t) => D.reaches(t[3], c));
    // Above their roles' tier: it says why, and nothing is asked of the computer.
    if (!reach.length) {
      stop();
      return section(`${svg('lock')}Your roles cannot work on ${esc(c.computer)}`, `<p class="dw-how">${esc(`${c.computer} is in tier ${c.tier}${c.tierBy ? `, where ${c.tierBy} put it${c.tierWhy ? ` (${c.tierWhy})` : ''}` : ''}. A role works only on computers in its own tier and the tiers below it.`)}</p>`
        + '<p class="dw-how">You can still read its details, software, updates and activity.</p>');
    }
    // Another computer starts clean. The same one keeps what it had: its lists, its ticks and its command line.
    if (st.id !== c.id) {
      Object.assign(st, { id: c.id, tool: reach[0][0], find: '', rows: {}, error: '', busy: {}, picked: new Set(), shell: newShell(), ev: newEvents() });
      Object.values(MORE).forEach((t) => t.reset?.());
    }
    if (!reach.some((t) => t[0] === st.tool)) st.tool = reach[0][0];
    // The panel is drawn after this returns. Drawn again with nothing changed, the tool that is open is left as it is.
    queueMicrotask(() => { const pane = panel.body.querySelector('#tools-pane'); if (pane && !pane.firstChild) mount(); });
    return `<div class="tools"><nav class="tools-nav" aria-label="Tools">${mine().map(([id, label, icon, perm]) => `<button type="button" data-tools-tool="${id}"${id === st.tool ? ' class="on"' : ''}`
      + `${D.reaches(perm, c) ? '' : ' disabled data-tip="Above your tier"'}>${svg(icon)}${label}</button>`).join('')}</nav><div class="tools-pane" id="tools-pane"></div></div>`;
  };

  // --- Processes and Services: a tick and one menu button on each row, and Actions in the bar for the ticked rows ---------
  const words = { Running: ['online', 'Running'], Stopped: ['offline', 'Stopped'], StartPending: ['waiting', 'Starting'], StopPending: ['waiting', 'Stopping'], Paused: ['waiting', 'Paused'],
    PausePending: ['waiting', 'Pausing'], ContinuePending: ['waiting', 'Resuming'] };
  const VERBS = [['restart', 'Restart', 'Restarting', 'restarted'], ['stop', 'Stop', 'Stopping', 'stopped'], ['start', 'Start', 'Starting', 'started']];
  const mb = (bytes) => `${Math.round(bytes / 1048576).toLocaleString()} MB`;
  const key = (r) => String(st.tool === 'processes' ? r.pid : r.name);
  const named = (r) => (st.tool === 'processes' ? r.name : r.display);
  const count = (n, one, many) => (n === 1 ? `1 ${one}` : `${n.toLocaleString()} ${many}`);
  // What a service takes now: nothing while it is being changed.
  const takes = (s) => (st.busy[`s${s.name}`] ? [] : s.status === 'Running' ? (s.canStop ? ['restart', 'stop'] : []) : s.status === 'Stopped' && s.start !== 'Disabled' ? ['start'] : []);
  const lead = () => ({ w: 18, head: '<label class="tk"><input type="checkbox" data-tools-pick-all aria-label="Select all"></label>',
    cell: (r) => `<label class="tk"><input type="checkbox" data-tools-pick="${esc(key(r))}" aria-label="Select ${esc(named(r))}"></label>` });
  const tail = () => ({ w: 34, cell: (r) => `<button type="button" class="tools-more" data-tools-more="${esc(key(r))}" data-tip="Actions" aria-label="Actions for ${esc(named(r))}" aria-haspopup="menu">${svg('dots')}</button>` });
  const row = (r) => ` data-tools-row="${esc(key(r))}"`;
  const grids = {
    processes: (el, rows) => R.grid({
      el, key: 'tools-processes', headButton: true, sort: { key: 'cpu', dir: -1 }, redraw: draw, empty: st.find ? 'No process matches.' : 'No processes.', lead, tail, row,
      cols: [
        { key: 'name', label: 'Name', w: 170, fixed: true, get: (p) => p.name, cell: (p) => `<b class="ell">${esc(p.name)}</b>` },
        { key: 'pid', label: 'PID', w: 60, on: true, get: (p) => p.pid, text: (p) => String(p.pid), cell: (p) => `<span class="muted">${p.pid}</span>` },
        { key: 'user', label: 'User', w: 150, on: true, get: (p) => p.user || '', cell: (p) => `<span class="muted ell">${esc(p.user || '-')}</span>` },
        { key: 'cpu', label: 'CPU', w: 70, on: true, get: (p) => p.cpu, text: (p) => `${p.cpu.toFixed(1)}%`,
          cell: (p) => (st.busy[`p${p.pid}`] ? '<span class="state waiting">Ending</span>' : `<span class="tools-num${p.cpu >= 25 ? ' hot' : ''}">${p.cpu.toFixed(1)}%</span>`) },
        { key: 'memory', label: 'Memory', w: 85, on: true, get: (p) => p.memory, text: (p) => mb(p.memory), cell: (p) => `<span class="tools-num">${mb(p.memory)}</span>` },
        { key: 'path', label: 'Path', w: 320, get: (p) => p.path || '', cell: (p) => `<span class="muted ell">${esc(p.path || '-')}</span>` },
      ],
    }).draw(rows),
    services: (el, rows) => R.grid({
      el, key: 'tools-services', headButton: true, sort: { key: 'display', dir: 1 }, redraw: draw, empty: st.find ? 'No service matches.' : 'No services.', lead, tail, row,
      cols: [
        { key: 'display', label: 'Name', w: 230, fixed: true, get: (s) => s.display, cell: (s) => `<b class="ell">${esc(s.display)}</b>` },
        { key: 'name', label: 'Service', w: 140, on: true, get: (s) => s.name, cell: (s) => `<span class="muted ell">${esc(s.name)}</span>` },
        { key: 'status', label: 'Status', w: 100, on: true, get: (s) => (words[s.status] || ['', s.status])[1],
          cell: (s) => (st.busy[`s${s.name}`] ? `<span class="state waiting">${st.busy[`s${s.name}`]}</span>` : `<span class="state ${(words[s.status] || ['waiting'])[0]}">${esc((words[s.status] || ['', s.status])[1])}</span>`) },
        { key: 'start', label: 'Startup', w: 150, on: true, get: (s) => s.start || '', cell: (s) => `<span class="muted">${esc(s.start || '-')}</span>` },
      ],
    }).draw(rows),
  };
  const listed = () => {
    const q = st.find.trim().toLowerCase();
    const rows = st.rows[st.tool] || [];
    return !q ? rows : rows.filter((r) => (st.tool === 'processes' ? `${r.name} ${r.pid} ${r.user}` : `${r.display} ${r.name}`).toLowerCase().includes(q));
  };
  // The ticks, and the number on Actions, without drawing the list again.
  const drawPicked = () => {
    const el = panel.body.querySelector('#tools-grid');
    if (el) R.grid.ticks(el, 'toolsPick', st.picked);
    const acts = panel.body.querySelector('#tools-acts');
    if (!acts) return;
    const n = st.picked.size;
    acts.disabled = !n;
    acts.dataset.tip = n ? `${n.toLocaleString()} selected` : 'Select rows first';
    acts.querySelector('.cnt').hidden = !n;
    acts.querySelector('.cnt').textContent = n.toLocaleString();
  };
  function draw() {
    const el = panel.body.querySelector('#tools-grid');
    if (!el || !grids[st.tool] || !st.rows[st.tool]) return;
    grids[st.tool](el, listed());
    drawPicked();
  }
  // One change for each row, one after another. The first asks who's there when that is due; when that is refused the
  // rest are left. busy: what its row says meanwhile.
  const each = async (list, mark, busy, change) => {
    let done = 0;
    let wrong = null;
    for (const r of list) {
      st.busy[mark(r)] = busy;
      draw();
      try {
        await D.confirmed(() => change(r));
        done++;
      } catch (e) {
        wrong = e;
      }
      delete st.busy[mark(r)];
      if (wrong?.cancelled) break;
    }
    st.picked.clear();
    return [done, wrong];
  };
  const doServices = async (list, what) => {
    const c = computer();
    const [, , doing, did] = VERBS.find((v) => v[0] === what);
    if (!c || !list.length) return;
    const [done, wrong] = await each(list, (s) => `s${s.name}`, doing, (s) => send(url('services/do'), { name: s.name, what }));
    if (done) toast(list.length === 1 ? `${list[0].display} was ${did} on ${c.computer}.` : `${count(done, 'service was', 'services were')} ${did} on ${c.computer}.`);
    if (wrong) failed(list.length === 1 ? `Could not ${what} ${list[0].display} on ${c.computer}.` : `Could not ${what} ${count(list.length - done, 'service', 'services')} on ${c.computer}.`, wrong);
    again(0);
  };
  // Ending asks first, in the app's own window.
  const endProcesses = (list) => {
    const c = computer();
    if (!c || !list.length) return;
    const one = list.length === 1;
    sure(one ? `End ${list[0].name}?` : `End ${count(list.length, 'process', 'processes')}?`, one ? `It closes on ${c.computer} at once, and anything not saved in it is lost.`
      : `${list.slice(0, 6).map((p) => p.name).join(', ')}${list.length > 6 ? ` and ${list.length - 6} more` : ''}. They close on ${c.computer} at once, and anything not saved in them is lost.`, 'End', async () => {
      const [done, wrong] = await each(list, (p) => `p${p.pid}`, true, (p) => send(url('processes/end'), { pid: p.pid, name: p.name }));
      if (done) toast(one ? `${list[0].name} was ended on ${c.computer}.` : `${count(done, 'process was', 'processes were')} ended on ${c.computer}.`);
      if (wrong) failed(one ? `Could not end ${list[0].name} on ${c.computer}.` : `Could not end ${count(list.length - done, 'process', 'processes')} on ${c.computer}.`, wrong);
      again(0);
    });
  };
  // The menu for these rows: one row's, from its own button, or the ticked rows', from Actions.
  const openMenu = (button, list) => {
    if (st.tool === 'processes') {
      R.actions.open(button, { items: [{ act: 'end', label: list.length === 1 ? 'End process…' : `End ${count(list.length, 'process', 'processes')}…`, danger: true }], pick: () => endProcesses(list) });
      return;
    }
    R.actions.open(button, {
      items: VERBS.map(([act, label]) => ({ act, label, disabled: !list.some((s) => takes(s).includes(act)) })),
      pick: (what) => doServices(list.filter((s) => takes(s).includes(what)), what),
    });
  };
  const mountList = (pane) => {
    const name = TOOLS.find((t) => t[0] === st.tool)[1].toLowerCase();
    pane.innerHTML = `<div class="fbar tools-bar"><span class="fcombo"><input type="search" id="tools-find" autocomplete="off" spellcheck="false" placeholder="Filter ${name}" aria-label="Filter ${name}" value="${esc(st.find)}"></span>`
      + `<button type="button" class="small tools-acts" id="tools-acts" aria-haspopup="menu" disabled data-tip="Select rows first">Actions<b class="cnt" hidden></b>${svg('chevron-down', 'chev')}</button>`
      + '<span class="tools-live" id="tools-live"><i></i>Live</span></div>'
      + (st.rows[st.tool] ? '<div class="table" id="tools-grid"></div>' : st.error ? none(st.error) : '<div id="tools-wait"></div>');
    const wait = pane.querySelector('#tools-wait');
    if (wait) R.skeleton(wait, 'rows', 6);
    pane.querySelector('#tools-live').hidden = !st.rows[st.tool];
    pane.querySelector('#tools-acts').hidden = !st.rows[st.tool];
    draw();
  };

  // --- The command line: a tab for SYSTEM and one for each person signed in, each with a session of its own ----------------
  const people = () => (computer()?.user || '').split(',').map((u) => u.trim()).filter(Boolean);
  const session = () => {
    const sh = st.shell;
    if (sh.who !== 'system' && !people().includes(sh.who) && !sh.of[sh.who]?.busy) sh.who = 'system'; // they signed out
    return (sh.of[sh.who] ||= { lines: [], folder: '', typed: [], at: -1, busy: false });
  };
  const term = (s) => s.lines.map(([kind, text]) => `<div class="tools-l-${kind}">${esc(text)}</div>`).join('') + (s.busy ? '<div class="tools-l-note">Running…</div>' : '');
  // Someone's own command line starts in their profile folder, which the computer names with the first answer.
  const prompt = (s) => `PS${s.folder || st.shell.who === 'system' ? ` ${s.folder || HOME}` : ''}>`;
  const runs = () => ['system', ...people()].map((who) => `<button type="button" role="tab" data-tools-as="${esc(who)}" aria-selected="${who === st.shell.who}">${svg(who === 'system' ? 'shield' : 'user')}${esc(who === 'system' ? 'SYSTEM' : who)}</button>`).join('');
  const mountShell = (pane) => {
    const s = session();
    pane.innerHTML = '<div class="fbar tools-bar"><span class="tools-as">Every command is recorded in the activity log.</span><button type="button" class="tlink" id="tools-clear">Clear</button></div>'
      + `<div class="tools-runs" id="tools-runs" role="tablist" aria-label="Runs as">${runs()}</div>`
      + `<div class="tools-term" id="tools-term"><div id="tools-out">${term(s)}</div><form id="tools-shell"><span id="tools-prompt">${esc(prompt(s))}</span>`
      + `<input id="tools-cmd" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="4000" aria-label="Command"${s.busy ? ' disabled' : ''}></form></div>`;
    panel.body.scrollTop = 1e9; // the line to type on, at the foot: the panel is the one thing that scrolls
  };
  const drawShell = () => {
    const out = panel.body.querySelector('#tools-out');
    if (!out) return;
    const s = session();
    out.innerHTML = term(s);
    $('tools-runs').innerHTML = runs();
    $('tools-prompt').textContent = prompt(s);
    $('tools-cmd').disabled = s.busy;
    panel.body.scrollTop = 1e9;
    if (!s.busy) $('tools-cmd').focus();
  };
  const runShell = async (typed) => {
    const [c, who, s] = [computer(), st.shell.who, session()];
    const command = typed.trim();
    if (!c || !command || s.busy) return;
    s.lines.push(['in', `${prompt(s)} ${command}`]);
    if (s.typed[s.typed.length - 1] !== command) s.typed.push(command);
    Object.assign(s, { at: -1, busy: true });
    drawShell();
    try {
      const said = await D.confirmed(() => send(url('shell'), { command, folder: s.folder, ...(who === 'system' ? {} : { as: 'user', user: who }) }));
      if (said.output) s.lines.push(['out', said.output]);
      if (said.warning) s.lines.push(['note', said.warning]);
      else if (said.exit) s.lines.push(['note', `Exit code ${said.exit}.`]);
      if (said.folder) s.folder = said.folder;
    } catch (e) {
      s.lines.push(['err', e.cancelled ? 'Not run: your identity was not confirmed.' : e.message]);
    }
    s.busy = false;
    if (st.tool === 'shell' && showing()) drawShell();
  };
  panel.el.addEventListener('submit', (e) => {
    if (e.target.id !== 'tools-shell') return;
    e.preventDefault();
    const box = $('tools-cmd');
    const typed = box.value;
    box.value = '';
    runShell(typed);
  });

  // --- The event log: a list you filter, newest first. A row opens under itself -----------------------------------------
  const LOGS = ['System', 'Application', 'Security'];
  const LEVELS = [['1', 'Critical', 'red'], ['2', 'Error', 'red'], ['3', 'Warning', 'amber'], ['4', 'Information', 'grey']];
  const TONE = Object.fromEntries(LEVELS.map(([, name, tone]) => [name, tone]));
  const HOURS = [[1, 'Last hour'], [24, 'Last 24 hours'], [168, 'Last 7 days']];
  const levelName = () => {
    const on = [...st.ev.levels].sort().join('');
    return on === '1234' ? 'All' : on === '123' ? 'Warning and above' : on === '12' ? 'Error and above' : LEVELS.filter(([k]) => st.ev.levels.has(k)).map(([, name]) => name).join(', ');
  };
  // What is asked of the computer. No level ticked is every level.
  const asked = () => `events?logs=${encodeURIComponent([...st.ev.logs].join(','))}&levels=${[...st.ev.levels].sort().join(',') || '1,2,3,4'}&hours=${st.ev.hours}`;
  const fresh = () => !st.find && !st.ev.logs.size && [...st.ev.levels].sort().join('') === '123' && st.ev.hours === 24;
  const chips = () => {
    const chip = (which, name, value) => `<button type="button" class="fchip${value ? ' set' : ''}" data-tools-chip="${which}" aria-haspopup="menu"><span>${name}</span>${value ? `<b>${esc(value)}</b>` : ''}${svg('chevron-down', 'chev')}</button>`;
    return chip('log', 'Log', LOGS.filter((l) => st.ev.logs.has(l)).join(', ')) + chip('level', 'Level', levelName()) + chip('hours', 'Time', HOURS.find((h) => h[0] === st.ev.hours)[1])
      + (fresh() ? '' : '<button type="button" class="tlink" id="tools-ev-clear">Clear</button>');
  };
  // Today's by the time alone, as the lists of a day are.
  const logged = (iso) => {
    const [at, now] = [new Date(iso), new Date()];
    const days = Math.round((new Date(now.getFullYear(), now.getMonth(), now.getDate()) - new Date(at.getFullYear(), at.getMonth(), at.getDate())) / 86400000);
    return days === 0 ? clock(iso) : `${days === 1 ? 'Yesterday' : at.toLocaleDateString([], { month: 'short', day: 'numeric' })}, ${clock(iso)}`;
  };
  const seen = () => {
    const q = st.find.trim().toLowerCase();
    return (st.rows.events || []).map((e, i) => ({ ...e, i })).filter((e) => !q || `${e.source} ${e.id} ${e.text}`.toLowerCase().includes(q));
  };
  const more = (e) => `<div class="tools-ev-more"><p>${esc(e.text || 'This event has no message.')}</p><dl><dt>Log</dt><dd>${esc(e.log)}</dd><dt>Event ID</dt><dd>${e.id}</dd><dt>Source</dt><dd>${esc(e.source)}</dd>`
    + `<dt>Logged</dt><dd>${esc(R.when(e.at))}</dd></dl><div class="tools-ev-acts"><button type="button" class="small" data-tools-ev-copy="${e.i}">${svg('copy')}Copy</button>`
    + `<button type="button" class="small" data-tools-ev-same="${e.id}">${svg('filter')}Only event ${e.id}</button></div></div>`;
  const drawEvents = () => {
    const body = panel.body.querySelector('#tools-ev');
    if (!body) return;
    $('tools-chips').innerHTML = chips();
    if (!st.rows.events) {
      body.innerHTML = st.error ? none(st.error) : '<div id="tools-wait"></div>';
      if (!st.error) R.skeleton(body.firstChild, 'rows', 6);
      return;
    }
    const rows = seen();
    body.innerHTML = `<div class="tools-count"><span>${count(rows.length, 'event', 'events')}, newest first.${st.ev.more ? ' These are the newest only: narrow the level or the time to see the rest.' : ''}${st.ev.warning ? ` ${esc(st.ev.warning)}` : ''}</span>`
      + '<span class="tools-live"><i></i>Live</span></div><div class="tools-evs"><div class="tools-ev tools-ev-th"><span>Level</span><span>Logged</span><span>Source</span><span>ID</span><span>Event</span></div>'
      + (rows.map((e) => `<div class="tools-ev${st.ev.open === e.i ? ' on' : ''}" data-tools-ev="${e.i}" role="button" tabindex="0" aria-expanded="${st.ev.open === e.i}"><span class="ubadge ${TONE[e.level] || 'grey'}">${esc(e.level)}</span>`
        + `<span>${esc(logged(e.at))}</span><span>${esc(e.source)}</span><span class="tools-ev-id">${e.id}</span><span>${esc(e.text)}</span></div>${st.ev.open === e.i ? more(e) : ''}`).join('')
        || `<p class="tools-ev-none">${st.rows.events.length ? 'No events match this filter.' : 'No events of these levels in this time.'}</p>`) + '</div>';
  };
  const mountEvents = (pane) => {
    pane.innerHTML = `<div class="fbar tools-bar"><span class="fcombo"><input type="search" id="tools-find" autocomplete="off" spellcheck="false" placeholder="Filter events" aria-label="Filter events" value="${esc(st.find)}"></span>`
      + '<span class="fchips" id="tools-chips"></span></div><div id="tools-ev"></div>';
    drawEvents();
  };
  // Other logs, levels or time: what was read is no longer the answer, so the computer is asked again. A moment is
  // left for a second tick.
  const refilter = () => {
    st.ev.open = -1;
    delete st.rows.events;
    st.error = '';
    drawEvents();
    again(350);
  };
  const openEvent = (i) => {
    st.ev.open = st.ev.open === i ? -1 : i;
    drawEvents();
    panel.body.querySelector(`[data-tools-ev="${i}"]`)?.focus();
  };

  // --- The pane of the open tool ----------------------------------------------------------------------------------------
  function mount() {
    const pane = panel.body.querySelector('#tools-pane');
    if (!pane) return;
    if (MORE[st.tool]) {
      MORE[st.tool].mount(pane);
      return;
    }
    if (st.tool === 'shell') mountShell(pane);
    else if (st.tool === 'events') mountEvents(pane);
    else mountList(pane);
    if (st.tool !== 'shell' && !st.timer) again(0);
  }

  // --- Reading, while it shows ------------------------------------------------------------------------------------------
  function stop() {
    clearTimeout(st.timer);
    st.timer = 0;
    Object.values(MORE).forEach((t) => t.stop?.());
  }
  function again(ms) {
    clearTimeout(st.timer);
    st.timer = setTimeout(read, ms);
  }
  async function read() {
    st.timer = 0;
    if (!showing() || st.tool === 'shell' || MORE[st.tool]) return; // the command line has nothing to read until a command is typed; the others read for themselves
    if (st.reading) { again(300); return; } // one read at a time
    if (document.visibilityState !== 'visible') { again(1500); return; } // not asked while the tab is hidden
    const [id, tool] = [st.id, st.tool];
    const path = tool === 'events' ? asked() : tool;
    st.reading = true;
    try {
      const got = await get(url(path));
      if (st.id !== id) return;
      if (tool === 'events' && path !== asked()) { again(0); return; } // the filter changed meanwhile
      const first = !st.rows[tool];
      // The open event stays open: found again by what it is, not by where it was.
      const open = tool === 'events' ? st.rows.events?.[st.ev.open] : null;
      st.rows[tool] = got[tool] || [];
      st.error = '';
      if (tool === 'events') {
        Object.assign(st.ev, { more: !!got.more, warning: got.warning || '', open: open ? st.rows.events.findIndex((e) => e.at === open.at && e.id === open.id && e.log === open.log && e.source === open.source) : -1 });
      } else if (st.tool === tool) {
        // What is gone is no longer ticked.
        const there = new Set(st.rows[tool].map(key));
        [...st.picked].filter((k) => !there.has(k)).forEach((k) => st.picked.delete(k));
      }
      if (st.tool === tool) {
        if (tool === 'events') drawEvents();
        else if (first) mount();
        else draw();
      }
      again(TOOLS.find((t) => t[0] === tool)[4]);
    } catch (e) {
      if (st.id !== id) return;
      delete st.rows[tool];
      st.error = e.message;
      if (st.tool === tool) mount();
      again(SLOW);
    } finally {
      st.reading = false;
    }
  }
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible' && showing()) again(0); });

  // --- Typing and clicks ------------------------------------------------------------------------------------------------
  panel.el.addEventListener('input', (e) => {
    if (e.target.id !== 'tools-find') return;
    st.find = e.target.value;
    if (st.tool === 'events') { st.ev.open = -1; drawEvents(); } else draw();
  });
  panel.el.addEventListener('keydown', (e) => {
    // Up and Down go through what was typed before, as in a console window.
    if (e.target.id === 'tools-cmd' && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) {
      const s = session();
      if (!s.typed.length) return;
      e.preventDefault();
      s.at = e.key === 'ArrowUp' ? (s.at < 0 ? s.typed.length - 1 : Math.max(0, s.at - 1)) : s.at < 0 || s.at >= s.typed.length - 1 ? -1 : s.at + 1;
      e.target.value = s.at < 0 ? '' : s.typed[s.at];
    } else if (e.target.dataset?.toolsEv !== undefined && (e.key === 'Enter' || e.key === ' ')) {
      e.preventDefault();
      openEvent(Number(e.target.dataset.toolsEv));
    }
  });
  panel.el.addEventListener('click', async (e) => {
    if (!panel.body.querySelector('#tools-pane')) return;
    const on = (attr) => e.target.closest(`[${attr}]`);
    const tool = on('data-tools-tool');
    if (tool && !tool.disabled) {
      Object.assign(st, { tool: tool.dataset.toolsTool, find: '', error: '', picked: new Set() });
      panel.body.querySelectorAll('[data-tools-tool]').forEach((b) => b.classList.toggle('on', b === tool));
      mount();
      again(0);
      return;
    }
    // Processes and Services.
    const grid = panel.body.querySelector('#tools-grid');
    if (grid?.contains(e.target)) {
      const ticked = R.grid.tick(e, grid, 'toolsPick', st.picked);
      if (ticked !== null) { if (ticked) drawPicked(); return; }
      const menu = on('data-tools-more');
      if (menu) {
        const r = (st.rows[st.tool] || []).find((x) => key(x) === menu.dataset.toolsMore);
        if (r) openMenu(menu, [r]);
        return;
      }
      // A click anywhere else on a row ticks it.
      const tr = on('data-tools-row');
      if (tr && !e.target.closest('button, a, input')) {
        const k = tr.dataset.toolsRow;
        if (st.picked.has(k)) st.picked.delete(k);
        else st.picked.add(k);
        drawPicked();
      }
      return;
    }
    if (e.target.closest('#tools-acts')) { openMenu($('tools-acts'), (st.rows[st.tool] || []).filter((r) => st.picked.has(key(r)))); return; }
    // The command line.
    const as = on('data-tools-as');
    if (as) { st.shell.who = as.dataset.toolsAs; drawShell(); return; }
    if (e.target.closest('#tools-clear')) { session().lines = []; drawShell(); return; }
    // A click in its window types there, unless text is being selected to copy.
    if (e.target.closest('#tools-term')) { if (!String(getSelection())) $('tools-cmd')?.focus(); return; }
    // The event log.
    const chip = on('data-tools-chip');
    if (chip) {
      const which = chip.dataset.toolsChip;
      if (which === 'log') R.picker.open(chip, { key: 'tools.log', stars: false, items: LOGS.map((l) => ({ key: l, label: l })), picked: st.ev.logs, change: refilter });
      else if (which === 'level') R.picker.open(chip, { key: 'tools.level', stars: false, items: LEVELS.map(([k, label]) => ({ key: k, label })), picked: st.ev.levels, change: refilter });
      else R.picker.menu(chip, HOURS.map(([hours, label]) => ({ label, on: hours === st.ev.hours, run: () => { st.ev.hours = hours; refilter(); } })), { key: 'tools.hours' });
      return;
    }
    if (e.target.closest('#tools-ev-clear')) {
      Object.assign(st, { find: '', ev: newEvents() });
      $('tools-find').value = '';
      refilter();
      return;
    }
    const copy = on('data-tools-ev-copy');
    if (copy) {
      const ev = st.rows.events?.[Number(copy.dataset.toolsEvCopy)];
      if (!ev) return;
      try {
        await navigator.clipboard.writeText(`${ev.level}, ${ev.log}, ${ev.source}, event ${ev.id}, ${R.when(ev.at)}\n${ev.text}`);
        toast('Copied the event.');
      } catch {
        // Over plain HTTP browsers have no clipboard: the message is selected to copy by hand.
        getSelection().selectAllChildren(copy.closest('.tools-ev-more').querySelector('p'));
        toast('Press Ctrl+C to copy the event.');
      }
      return;
    }
    const same = on('data-tools-ev-same');
    if (same) {
      st.find = same.dataset.toolsEvSame;
      $('tools-find').value = st.find;
      st.ev.open = -1;
      drawEvents();
      return;
    }
    const ev = on('data-tools-ev');
    if (ev) openEvent(Number(ev.dataset.toolsEv));
  });
  panel.el.addEventListener('close', stop);
})();
