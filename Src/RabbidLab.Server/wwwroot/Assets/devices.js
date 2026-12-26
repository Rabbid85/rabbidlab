// Devices: doing things on computers. Ticks and the Actions menu, WMI query, the script and workflow dialogs, and Confirm it's you. Plugs into console.js through RabbidLab.devices.
// The script library, Run history and workflows for computers are drawn on their pages under Automation (automation.js, jobs.js) from D.home, and those pages redraw on rabbidlab:devlist.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, get, toast, sure, panel, when, has, say, BRAKE, many, names, oops, qa, section, none, closeX } = R;

  const NEEDS = '1.1.168'; // the first client that takes jobs
  const canScripts = () => has('seats.scripts.run') || has('seats.scripts.edit');
  const canDo = () => canScripts() || has('seats.actions') || has('seats.installs');
  const canJobs = () => canDo() || has('seats.workflows');
  const canPick = () => canDo() || has('seats.approve') || has('seats.remove');
  // Whether a computer's client is older than the version given.
  const below = (c, version) => {
    const [a, b] = [c.version || '0', version].map((v) => v.split('.').map(Number));
    for (let i = 0; i < 3; i++) if ((a[i] || 0) !== b[i]) return (a[i] || 0) < b[i];
    return false;
  };
  const older = (c) => below(c, NEEDS);
  const LANG = { powershell: 'PowerShell', cmd: 'Command' };
  const head = (icon, title, sub) => `<div class="dw-head"><span class="pic dw-pic">${svg(icon)}</span><div class="dw-name"><h2 id="dw-title">${esc(title)}</h2><p>${sub}</p></div>`
    + `${closeX}</div>`;
  const facts = (rows) => `<ul class="does">${rows.filter(Boolean).map(([k, v]) => `<li><b>${esc(k)}</b><span>${esc(v)}</span></li>`).join('')}</ul>`;
  const pill = ([tone, label]) => `<span class="state ${tone}">${esc(label)}</span>`;
  const pressed = (seg, attr, value) => seg.querySelectorAll('button').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset[attr] === value)));

  // --- Confirm it's you ---
  // The server refuses to run or save anything until this session has confirmed recently, and says what it needs: an authenticator code or the password. confirmed() asks, then retries what was refused.
  let asking = null; // { how, ok, no } while the window is open
  const askConfirm = (how) => new Promise((ok, no) => {
    asking = { how, ok, no };
    const code = how === 'code';
    $('cf-lead').textContent = code ? 'Enter the code from your authenticator app. You will be asked again after 10 minutes.' : 'Enter your password. You will be asked again after 10 minutes.';
    for (const [id, show] of [['cf-code', code], ['cf-code-label', code], ['cf-password', !code], ['cf-password-label', !code]]) $(id).hidden = !show;
    $('cf-code').value = '';
    $('cf-password').value = '';
    say('cf-problem', '');
    $('confirm-dialog').showModal();
    $(code ? 'cf-code' : 'cf-password').focus();
  });
  const confirmGo = async () => {
    if (!asking) return;
    R.doing($('cf-go'), 'Confirming');
    const typed = asking.how === 'code' ? { code: $('cf-code').value } : { password: $('cf-password').value };
    $('cf-password').value = ''; // sent once, and not left in the page
    try {
      await send('/api/confirm', typed);
      const { ok } = asking;
      asking = null;
      $('confirm-dialog').close();
      ok();
    } catch (e) {
      say('cf-problem', e.message);
    }
    R.doing($('cf-go'));
  };
  $('cf-go').addEventListener('click', confirmGo);
  $('cf-cancel').addEventListener('click', () => $('confirm-dialog').close());
  for (const id of ['cf-code', 'cf-password']) $(id).addEventListener('keydown', (e) => { if (e.key === 'Enter') confirmGo(); });
  $('confirm-dialog').addEventListener('close', () => {
    $('cf-password').value = '';
    $('cf-code').value = '';
    if (!asking) return;
    const { no } = asking;
    asking = null;
    no(Object.assign(new Error('Cancelled.'), { cancelled: true }));
  });
  const confirmed = async (act) => {
    try {
      return await act();
    } catch (e) {
      if (!e.answer?.confirm) throw e;
      await askConfirm(e.answer.confirm);
      return act();
    }
  };

  // --- Lists under Tools ---
  let scripts = null; // /api/devices/scripts
  let jobs = null; // /api/devices/jobs
  let flows = null; // /api/devices/workflows
  const scriptOf = (id) => (scripts || []).find((s) => s.id === id);
  const jobTitle = (j) => (j.kind === 'job' ? `Job: ${j.title}` : j.kind === 'workflow' ? `Workflow: ${j.title}` : j.kind === 'script' ? (j.title === 'A script typed in' ? 'Run an ad hoc script' : `Run script: ${j.title}`) : j.title);
  const JOB_ICON = { job: 'history', script: 'code', restart: 'restart', updates: 'updates', workflow: 'org', printer: 'printer', check: 'refresh', lock: 'lock', signout: 'logout', shutdown: 'power', message: 'message', client: 'download', gpupdate: 'policy', install: 'box' };
  const STATE = { waiting: ['waiting', 'Pending'], running: ['run', 'Running'], done: ['online', 'Completed'], failed: ['bad', 'Failed'], refused: ['bad', 'Rejected'],
    noanswer: ['bad', 'No response'], cancelled: ['offline', 'Cancelled'], expired: ['offline', 'Expired'] };
  // How a job went across its computers, in a word or two.
  const result = (j) => {
    const of = (k) => j.states[k] || 0;
    const n = j.computers;
    const bad = of('failed') + of('refused') + of('noanswer');
    const open = of('waiting') + of('running');
    if (open) return [of('running') ? 'run' : 'waiting', open === n ? (of('running') ? 'Running' : 'Pending') : `${n - open} of ${n} completed`];
    if (bad) return ['bad', n === 1 ? STATE[Object.keys(j.states)[0]][1] : `Failed on ${bad} of ${n}`];
    if (of('done') === n) return ['online', 'Completed'];
    return of('done') ? ['waiting', `Completed on ${of('done')} of ${n}`] : ['offline', of('expired') ? 'Expired' : 'Cancelled'];
  };
  const open = (j) => (j.states.waiting || 0) + (j.states.running || 0) > 0;
  const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
  const clock = (time) => {
    const [h, m] = (time || '00:00').split(':').map(Number);
    return new Date(2000, 0, 1, h, m).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  };
  const WHEN = [['approved', 'A new computer is approved'], ['schedule', 'On a schedule'], ['online', 'A computer comes online'], ['updates', 'A computer is missing Windows updates'],
    ['restart', 'A computer has a restart pending'], ['disk', 'Low free space on C:']];
  const IF = [['always', 'All computers'], ['name', 'Computers named'], ['windows', 'OS name contains'], ['notwindows', 'OS name does not contain'], ['nobody', 'Computers with no user signed in']];
  const ACTIONS = [['updates', 'Install missing Windows updates'], ['restart', 'Restart'], ['restart-if-needed', 'Restart if a restart is pending']];
  const whenText = (w) => (w.when === 'schedule' ? `${w.days.length === 7 ? 'Every day' : w.days.map((d) => DAYS[d]).join(', ')} at ${clock(w.time)}`
    : w.when === 'disk' ? `Free space on C: below ${w.below}%` : WHEN.find((x) => x[0] === w.when)?.[1] || w.when);
  const ifText = (w) => (w.if === 'always' ? '' : w.if === 'nobody' ? 'No user signed in' : `${IF.find((x) => x[0] === w.if)?.[1] || w.if} ${w.ifText || ''}`);
  // An install step is named by its package on the Software page (installs.js keeps those).
  const appName = (id) => D.apps?.().find((a) => a.id === id)?.name;
  const stepText = (s) => (s.kind === 'script' ? `Run script: ${scriptOf(s.script) ? R.scriptOpts.title(scriptOf(s.script), R.scriptOpts.start(scriptOf(s.script), s.set ?? null)) : '(deleted script)'}`
    : s.kind === 'install' ? `Install ${appName(s.app) || '(deleted app)'}` : s.kind === 'job' ? `Run the job ${s.jobName || '(deleted job)'}` : ACTIONS.find((a) => a[0] === s.kind)?.[1] || s.kind);
  const ms = (iso) => (iso ? new Date(iso).getTime() : 0);

  let scriptsG = null;
  // Script categories (ScriptAccess.cs): the list, someone's own level in each, and which levels they may give. A script in several categories is a row under each, saying where else it is.
  let access = null; // /api/devices/scripts/access
  const LEVELS = () => access?.levels || ['No access', 'Run', 'View and run', 'View, run and edit', 'View, run, edit and delete'];
  const catNames = () => (access?.categories || []).map((c) => c.name);
  const editsIn = (c) => ((access?.categories || []).find((x) => x.name === c)?.mine || 0) >= 3;
  const scriptRows = () => (scripts || []).flatMap((s) => s.categories.map((c) => ({ ...s, cat: c, also: s.categories.filter((x) => x !== c) })));
  const loadScripts = async () => { [scripts, access] = await Promise.all([get('/api/devices/scripts'), get('/api/devices/scripts/access').catch(() => access)]); };
  // Who runs a script: every role with Run or more, for someone who sees roles; else their own level.
  const runners = (s) => (s.roles ? R.listed(['Administrator', ...s.roles.filter((r) => r.level >= 1).map((r) => r.name)]) : `Your roles: ${LEVELS()[s.level]}`);
  // The scripts ticked on the Scripts page, for its Actions and Run scripts.
  const pickedScripts = new Set();
  const runs = (s) => s.level >= 1 && has('seats.scripts.run');
  const scriptsGrid = () => (scriptsG ||= R.grid({
    el: $('dv-scripts'), key: 'scripts', group: { on: true, keys: ['cat'] }, picked: () => pickedScripts.size,
    lead: { w: 18, head: '<label class="tk"><input type="checkbox" data-sc-tick-all aria-label="Select all"></label>',
      cell: (s) => `<label class="tk"><input type="checkbox" data-sc-tick="${esc(s.id)}" aria-label="Select ${esc(s.name)}"${pickedScripts.has(s.id) ? ' checked' : ''}></label>` },
    cols: [
      { key: 'name', label: 'Name', w: 240, fixed: true, get: (s) => s.name,
        cell: (s) => `<b class="ell">${esc(s.name)}</b>${s.also?.length ? `<i class="sc-also">Also in ${esc(R.listed(s.also))}</i>` : ''}` },
      { key: 'cat', label: 'Category', w: 170, on: true, get: (s) => s.cat || '', group: { key: (s) => s.cat || '', rank: (s) => catNames().indexOf(s.cat) } },
      { key: 'runs', label: 'Allowed roles', w: 230, on: true, get: (s) => runners(s),
        cell: (s) => `<span class="ell">${esc(runners(s))}</span>${s.own ? '<i class="sc-own">Its own</i>' : ''}` },
      { key: 'language', label: 'Language', w: 100, on: true, get: (s) => LANG[s.language] },
      { key: 'about', label: 'Description', w: 280, on: true, get: (s) => s.about || '', cell: (s) => `<span class="ell muted">${esc(s.about || '')}</span>` },
      { key: 'asks', label: 'Options', w: 170, on: true, get: (s) => R.scriptOpts.asks(s), cell: (s) => (s.options.length ? `<span class="ell">${esc(R.scriptOpts.asks(s))}</span>` : '<span class="muted">None</span>') },
      { key: 'changed', label: 'Modified', w: 150, on: true, get: (s) => ms(s.changed), text: (s) => s.changed || '', cell: (s) => `<span class="muted">${esc(when(s.changed))}</span>` },
      { key: 'by', label: 'By', w: 110, on: true, get: (s) => (s.builtIn ? 'Built-in' : s.by || '') },
      { key: 'minutes', label: 'Time limit', w: 100, get: (s) => s.minutes, text: (s) => `${s.minutes} min`, cell: (s) => `<span class="muted">${s.minutes} min</span>` },
      { key: 'workflows', label: 'Workflows', w: 180, get: (s) => s.workflows.join(', ') },
    ],
    row: (s) => ` data-row="script:${esc(s.id)}"`, rowClass: (s) => (pickedScripts.has(s.id) ? 'picked' : ''),
    empty: () => D.home.scripts.empty(), loading: () => !scripts,
    redraw: () => changed('scripts'),
  }));
  let jobsG = null;
  const jobsGrid = () => (jobsG ||= R.grid({
    el: $('dv-jobs'), key: 'jobs', sort: { key: 'at', dir: -1 },
    cols: [
      { key: 'title', label: 'Job', w: 270, fixed: true, get: (j) => jobTitle(j), cell: (j) => `<b>${esc(jobTitle(j))}</b>` },
      { key: 'at', label: 'Started', w: 150, on: true, get: (j) => ms(j.at), text: (j) => j.at, cell: (j) => `<span class="muted">${esc(when(j.at))}</span>` },
      { key: 'by', label: 'By', w: 110, on: true, get: (j) => j.by },
      { key: 'on', label: 'Computers', w: 180, on: true, get: (j) => (j.computers <= 3 ? j.names.join(', ') : many(j.computers)), cell: (j) => `<span class="ell">${esc(j.computers <= 3 ? j.names.join(', ') : many(j.computers))}</span>` },
      { key: 'result', label: 'Result', w: 140, on: true, get: (j) => result(j)[1], cell: (j) => pill(result(j)) },
    ],
    row: (j) => ` data-row="job:${esc(j.id)}"`,
    empty: () => D.home.history.empty(), loading: () => !jobs,
    redraw: () => changed('history'),
  }));
  let flowsG = null;
  const flowsGrid = () => (flowsG ||= R.grid({
    el: $('dv-workflows'), key: 'workflows',
    cols: [
      { key: 'name', label: 'Workflow', w: 200, fixed: true, get: (w) => w.name, cell: (w) => `<b>${esc(w.name)}</b>` },
      { key: 'when', label: 'Trigger', w: 230, on: true, get: (w) => whenText(w), cell: (w) => `<span class="ell">${esc(whenText(w))}</span>` },
      { key: 'steps', label: 'Steps', w: 250, on: true, get: (w) => w.steps.map(stepText).join(', '), cell: (w) => `<span class="ell">${esc(w.steps.map(stepText).join(' → '))}</span>` },
      { key: 'on', label: 'State', w: 80, on: true, get: (w) => (w.on ? 0 : 1), text: (w) => (w.on ? 'Enabled' : 'Disabled'), cell: (w) => pill(w.on ? ['online', 'Enabled'] : ['offline', 'Disabled']) },
      { key: 'pub', label: 'Published', w: 140, on: true, get: (w) => (w.unpublished ? 2 : w.draft ? 1 : 0), text: (w) => published(w)[1], cell: (w) => pill(published(w)) },
      { key: 'lastRun', label: 'Last run', w: 130, on: true, get: (w) => ms(w.lastRun), text: (w) => w.lastRun || '', cell: (w) => `<span class="muted">${w.lastRun ? esc(when(w.lastRun)) : 'Never'}</span>` },
      { key: 'if', label: 'Computers', w: 200, get: (w) => ifText(w) || 'All computers' },
    ],
    row: (w) => ` data-row="flow:${esc(w.id)}"`,
    empty: () => D.home.flows.empty(), loading: () => !flows,
    redraw: () => changed('flows'),
  }));
  // The lists that live under Automation: Scripts, Jobs › Run history and Workflows › For computers. Their pages read them here and redraw when one changes.
  const changed = (key) => document.dispatchEvent(new CustomEvent('rabbidlab:devlist', { detail: key }));
  D.home = {
    scripts: { grid: scriptsGrid, rows: () => scripts || [], shown: scriptRows, adds: () => (access?.categories || []).some((c) => c.mine >= 3), can: () => canScripts() || has('seats.workflows'), noun: 'scripts',
      picked: pickedScripts, runs, run: (ids) => runScripts(ids), copy: (id) => openScriptEdit(scriptOf(id), true), copies: (id) => scriptOf(id)?.level >= 2 && D.home.scripts.adds(),
      load: loadScripts,
      empty: () => (!scripts ? 'Could not load the list.' : (access?.categories || []).some((c) => c.mine >= 3) ? 'No scripts yet. Select New script to add one.' : 'No scripts yet.'),
      add: () => openScriptEdit(null) },
    history: { grid: jobsGrid, rows: () => jobs || [], can: canJobs, noun: 'runs', running: () => (jobs || []).filter(open).length,
      load: async () => { jobs = await get('/api/devices/jobs'); },
      empty: () => (jobs ? 'Nothing has run on a computer yet.' : 'Could not load the list.') },
    flows: { grid: flowsGrid, rows: () => flows || [], can: () => has('seats.workflows'), noun: 'workflows',
      // A workflow's steps are shown by their script's name, or their app's.
      load: async () => { [flows] = await Promise.all([get('/api/devices/workflows'), loadScripts(), D.loadApps?.()?.catch(() => {})]); },
      empty: () => (flows ? 'No workflows for computers yet. Select New workflow to make one.' : 'Could not load the list.'),
      add: () => openFlowEdit(null) },
  };
  const historyShown = () => R.where()[0] === 'jobs' && R.where()[2]?.[0] === 'history';

  // --- WMI query ---
  // Anything in WMI, read on each selected computer as SYSTEM by its client (the client's Wmi.cs). The result is a list like the others: Columns, Export and Filter work on it, and a row opens in the panel.
  const WMI_FROM = '1.1.173'; // the first client that answers
  const WQ_EXAMPLES = [
    ['BIOS and serial number', '', 'SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SerialNumber FROM Win32_BIOS'],
    ['Manufacturer, model and memory', '', 'SELECT Manufacturer, Model, TotalPhysicalMemory, Domain, UserName FROM Win32_ComputerSystem'],
    ['Windows version and last boot time', '', 'SELECT Caption, Version, BuildNumber, InstallDate, LastBootUpTime FROM Win32_OperatingSystem'],
    ['Processor', '', 'SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor'],
    ['Memory modules', '', 'SELECT BankLabel, Capacity, Speed, Manufacturer, PartNumber FROM Win32_PhysicalMemory'],
    ['Drives and free space', '', 'SELECT DeviceID, VolumeName, FileSystem, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType = 3'],
    ['Physical disks', '', 'SELECT Model, MediaType, Size, SerialNumber, Status FROM Win32_DiskDrive'],
    ['Network adapters', '', 'SELECT Description, IPAddress, DefaultIPGateway, DNSServerSearchOrder, MACAddress, DHCPEnabled FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE'],
    ['Stopped automatic services', '', "SELECT Name, DisplayName, State, StartMode FROM Win32_Service WHERE StartMode = 'Auto' AND State <> 'Running'"],
    ['Startup programs', '', 'SELECT Name, Command, Location, User FROM Win32_StartupCommand'],
    ['Installed updates', '', 'SELECT HotFixID, Description, InstalledOn, InstalledBy FROM Win32_QuickFixEngineering'],
    ['User profiles', '', 'SELECT LocalPath, LastUseTime, Loaded FROM Win32_UserProfile WHERE Special = FALSE'],
    ['Printers', '', 'SELECT Name, PortName, DriverName, Shared, Network FROM Win32_Printer'],
    ['Shared folders', '', 'SELECT Name, Path, Description FROM Win32_Share'],
    ['Monitor serial numbers', 'root\\wmi', 'SELECT ManufacturerName, UserFriendlyName, SerialNumberID, YearOfManufacture FROM WmiMonitorID'],
    ['BitLocker status', 'root\\cimv2\\Security\\MicrosoftVolumeEncryption', 'SELECT DriveLetter, ProtectionStatus, ConversionStatus, EncryptionMethod FROM Win32_EncryptableVolume'],
    ['TPM', 'root\\cimv2\\Security\\MicrosoftTpm', 'SELECT IsActivated_InitialValue, IsEnabled_InitialValue, SpecVersion, ManufacturerVersion FROM Win32_Tpm'],
    ['Microsoft Defender', 'root\\Microsoft\\Windows\\Defender', 'SELECT AMProductVersion, AntivirusSignatureLastUpdated, RealTimeProtectionEnabled, QuickScanEndTime FROM MSFT_MpComputerStatus'],
    ['Antivirus products', 'root\\SecurityCenter2', 'SELECT displayName, productState, timestamp FROM AntiVirusProduct'],
    ['Battery', '', 'SELECT Name, EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery'],
    ['Running processes', '', 'SELECT Name, ProcessId, WorkingSetSize, ExecutablePath FROM Win32_Process'],
  ];
  // The last run's result: columns and their types, rows (with source computer), and what each non-answering computer said. want: the Computers choice to apply when the page next opens.
  const wq = { names: [], kinds: {}, rows: [], problems: [], cls: '', space: '', asked: false, want: '' };
  const dash = '<span class="muted">-</span>';
  // A column wide enough for its heading and what's in it, within reason.
  const wqWidth = (label, values) => Math.round(Math.min(320, Math.max(90, 7.4 * Math.max(label.length * 0.9, ...values.slice(0, 80).map((v) => String(v ?? '').length)) + 30)));
  let wqCols = [];
  const buildCols = () => {
    wqCols = [{ key: '@computer', label: 'Computer', w: 150, fixed: true, get: (r) => r['@computer'], cell: (r) => `<b>${esc(r['@computer'])}</b>` },
      ...wq.names.map((name) => {
        const number = wq.kinds[name] === 'number';
        return { key: name, label: name, w: wqWidth(name, wq.rows.map((r) => r[name])), on: true,
          get: (r) => (number && r[name] !== '' && r[name] != null ? Number(r[name]) : r[name] ?? ''), text: (r) => r[name] ?? '',
          cell: (r) => (r[name] === '' || r[name] == null ? dash : `<span class="ell">${esc(r[name])}</span>`) };
      })];
  };
  let wqG = null;
  const wqGrid = () => (wqG ||= R.grid({
    el: $('dv-wmi'), key: () => `wmi.${wq.cls || 'query'}`, cols: () => wqCols,
    row: (r) => ` data-row="wmi:${r['@i']}"`,
    empty: () => D.more.wmi.empty(),
    redraw: () => D.draw(),
  }));
  // Filter's fields: the computer, and each column by its kind; a column with few values offers them to pick.
  const wqFields = () => (!wq.names.length ? null : [
    ['Computer', [{ key: '@computer', label: 'Computer', type: 'choice', get: (r) => r['@computer'] }]],
    ['Properties', wq.names.map((name) => {
      const kind = wq.kinds[name];
      const type = kind === 'number' ? 'number' : kind === 'date' ? 'days' : kind === 'yes' || new Set(wq.rows.map((r) => r[name])).size <= 20 ? 'choice' : 'text';
      return { key: name, label: name, type, get: (r) => (r[name] === '' ? undefined : r[name]) };
    })],
  ]);
  D.lists.wmi = ['WMI query', 'list', 'Query WMI on one or more computers. Read-only.'];
  D.more.wmi = { table: 'dv-wmi', grid: wqGrid, rows: () => wq.rows, count: () => '', can: () => has('seats.wmi'), noun: 'rows', fields: wqFields,
    load: async () => {}, every: 0, // nothing to read again: a query runs when Run is clicked
    empty: () => (wq.asked ? 'The query returned no results.' : 'Select computers, enter a query or choose a built-in query, then click Run.') };

  // Computers: the ticked ones, every online one, or one by name.
  const wqTargets = () => {
    const v = $('wq-on').value;
    const approved = D.computers().filter((c) => c.approved);
    if (v === 'ticked') return approved.filter((c) => D.picked.has(c.id));
    if (v === 'online') return approved.filter((c) => D.stateOf(c) === 'online');
    return approved.filter((c) => `c:${c.id}` === v);
  };
  let wqOnHtml = '';
  const drawWqOn = () => {
    const approved = D.computers().filter((c) => c.approved).sort((a, b) => a.computer.localeCompare(b.computer));
    const ticked = approved.filter((c) => D.picked.has(c.id)).length;
    const online = approved.filter((c) => D.stateOf(c) === 'online').length;
    const html = (ticked ? `<option value="ticked">Selected computers (${ticked})</option>` : '') + `<option value="online">All online computers (${online})</option>`
      + (approved.length ? `<optgroup label="Single computer">${approved.map((c) => `<option value="c:${esc(c.id)}">${esc(c.computer)}${D.stateOf(c) === 'online' ? '' : ' (offline)'}${below(c, WMI_FROM) ? ' (client out of date)' : ''}</option>`).join('')}</optgroup>` : '');
    const was = wq.want || $('wq-on').value;
    wq.want = '';
    // Drawn again only when what it offers changes, so an open list isn't shut by the page's next look.
    if (html !== wqOnHtml) {
      $('wq-on').innerHTML = html;
      wqOnHtml = html;
    }
    const values = [...$('wq-on').options].map((o) => o.value);
    $('wq-on').value = values.includes(was) ? was : ticked ? 'ticked' : 'online';
  };
  let wqAsking = 0;
  const runWmi = async () => {
    const on = wqTargets();
    const query = $('wq-text').value.trim();
    if (!query) {
      $('wq-text').focus({ preventScroll: true }); // Ctrl+Enter runs it from here
      toast('Enter a query.', 'Or select one under Built-in queries.', { tone: 'warn' });
      return;
    }
    if (!on.length) {
      toast('No computers selected.', 'Select a computer under Computers, or select computers on the Computers list.', { tone: 'warn' });
      return;
    }
    const mine = ++wqAsking;
    const space = $('wq-space').value.trim() || 'root\\cimv2';
    R.doing($('wq-run'), 'Running');
    R.busy($('dv-lib'), `Querying ${names(on)}…`, 'This can take up to 40 seconds.');
    try {
      const j = await send('/api/devices/wmi', { clients: on.map((c) => c.id), space, query });
      if (mine !== wqAsking) return;
      const heads = [];
      const kinds = {};
      const rows = [];
      for (const res of j.results) {
        if (!res.ok) continue;
        res.columns.forEach((c, i) => {
          if (!(c in kinds)) {
            heads.push(c);
            kinds[c] = res.kinds[i] || 'text';
          }
        });
        for (const row of res.rows) {
          const r = { '@computer': res.computer, '@client': res.client, '@i': rows.length };
          res.columns.forEach((c, i) => { r[c] = row[i]; });
          rows.push(r);
        }
      }
      const cls = (/\bfrom\s+([A-Za-z0-9_]+)/i.exec(query) || /\bof\s*\{\s*([A-Za-z0-9_]+)/i.exec(query) || [])[1] || '';
      Object.assign(wq, { names: heads, kinds, rows, cls, space, asked: true,
        problems: j.results.filter((r) => !r.ok || r.more).map((r) => [r.computer || 'Unknown computer', r.ok ? `Showing the first ${r.rows.length.toLocaleString()} rows. Add a WHERE clause to narrow the results.` : r.error]) });
      buildCols();
      if (panel.is('devices') && String(panel.key).startsWith('wmi:')) panel.close();
    } catch (e) {
      if (mine === wqAsking) oops(e);
    } finally {
      if (mine === wqAsking) {
        R.busy($('dv-lib'), '');
        R.doing($('wq-run'));
      }
    }
    D.draw();
  };
  // A built-in query fills the boxes; Run runs it. It stays picked until the query is changed by hand.
  $('wq-examples').innerHTML = '<option value="" selected>Choose one</option>' + WQ_EXAMPLES.map(([label], i) => `<option value="${i}">${esc(label)}</option>`).join('');
  $('wq-examples').addEventListener('change', () => {
    const ex = WQ_EXAMPLES[Number($('wq-examples').value)];
    if (!ex) return;
    $('wq-space').value = ex[1] || 'root\\cimv2';
    $('wq-text').value = ex[2];
    $('wq-text').focus({ preventScroll: true }); // Ctrl+Enter runs it from here
  });
  for (const id of ['wq-text', 'wq-space']) $(id).addEventListener('input', () => { $('wq-examples').value = ''; });
  $('wq-run').addEventListener('click', runWmi);
  $('wq-text').addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      runWmi();
    }
  });
  // One row: every property it came back with, in the side panel.
  const openWmiRow = (i) => {
    const r = wq.rows[i];
    if (!r) return;
    panel.body.innerHTML = head('list', r['@computer'], esc(`${wq.cls || 'WMI query'} · ${wq.space}`))
      + section(`Properties <small>${wq.names.length}</small>`, `<ul class="does wide">${wq.names.map((n) => `<li><b>${esc(n)}</b><span>${r[n] === '' || r[n] == null ? dash : esc(r[n])}</span></li>`).join('')}</ul>`);
    panel.open('devices', `wmi:${i}`);
    mark();
  };

  // Class picker: namespaces down the left, classes on the right, read from one of the selected computers. Picking a class runs SELECT * FROM it.
  const wqc = { space: '', spaces: [], classes: [] };
  let wqcAsking = 0;
  const openClasses = async (space) => {
    const on = wqTargets().filter((c) => !below(c, WMI_FROM));
    const c = on.find((x) => D.stateOf(x) === 'online') || on[0];
    if (!c) {
      toast('Select a computer.', `The class list is read from a selected computer with client ${WMI_FROM} or later.`, { tone: 'warn' });
      return;
    }
    const mine = ++wqcAsking;
    if (!$('wqc-dialog').open) {
      $('wqc-find').value = '';
      $('wqc-dialog').showModal();
      $('wqc-find').focus();
    }
    $('wqc-lead').textContent = `Classes on ${c.computer}. Select a class to query all of its properties.`;
    $('wqc-list').innerHTML = `<p class="muted">Loading classes in ${esc(space)}…</p>`;
    $('wqc-count').textContent = '';
    try {
      const j = await send('/api/devices/wmi/classes', { clients: [c.id], space });
      if (mine !== wqcAsking) return;
      Object.assign(wqc, { space: j.space, spaces: j.spaces, classes: j.classes });
      drawSpaces();
      drawClassList();
    } catch (e) {
      if (mine === wqcAsking) $('wqc-list').innerHTML = `<p class="muted">${esc(e.message)}</p>`;
    }
  };
  const drawSpaces = () => {
    const parts = wqc.space.split('\\');
    const up = parts.map((_, i) => parts.slice(0, i + 1).join('\\'));
    $('wqc-spaces').innerHTML = '<p class="rail-label">Namespace</p>'
      + up.map((s, i) => `<a data-space="${esc(s)}"${i === up.length - 1 ? ' aria-current="page"' : ''}>${svg('folder')}<span class="nm">${esc(i ? parts[i] : s)}</span></a>`).join('')
      + (wqc.spaces.length ? `<div class="dkids open">${wqc.spaces.map((s) => `<a data-space="${esc(s)}"><span class="nm">${esc(s.split('\\').pop())}</span></a>`).join('')}</div>` : '');
  };
  const drawClassList = () => {
    const find = $('wqc-find').value.trim().toLowerCase();
    const list = wqc.classes.filter((c) => !find || c.toLowerCase().includes(find));
    const shown = list.slice(0, 500);
    $('wqc-list').innerHTML = (shown.map((c) => `<button type="button" data-class="${esc(c)}">${esc(c)}</button>`).join('')
      + (list.length > shown.length ? `<p class="muted">${(list.length - shown.length).toLocaleString()} more not shown. Use Find to narrow the list.</p>` : ''))
      || `<p class="muted">${wqc.classes.length ? 'No matching classes.' : 'No classes in this namespace.'}</p>`;
    $('wqc-count').textContent = `${list.length.toLocaleString()} of ${wqc.classes.length.toLocaleString()} classes`;
  };
  $('wq-classes').addEventListener('click', () => openClasses($('wq-space').value.trim() || 'root\\cimv2'));
  $('wqc-spaces').addEventListener('click', (e) => {
    const a = e.target.closest('[data-space]');
    if (a) openClasses(a.dataset.space);
  });
  $('wqc-find').addEventListener('input', drawClassList);
  $('wqc-list').addEventListener('click', (e) => {
    const b = e.target.closest('[data-class]');
    if (!b) return;
    $('wq-space').value = wqc.space;
    $('wq-text').value = `SELECT * FROM ${b.dataset.class}`;
    $('wqc-dialog').close();
    runWmi();
  });
  for (const id of ['wqc-x', 'wqc-cancel']) $(id).addEventListener('click', () => $('wqc-dialog').close());

  // --- Ticks, and what Actions does with them ------------------------------------------------------------------
  const ticked = () => D.computers().filter((c) => D.picked.has(c.id));
  D.hooks.lead = () => (canPick() ? { w: 18, head: '<label class="tk"><input type="checkbox" data-tick-all aria-label="Select all"></label>',
    cell: (c) => (c.server ? '' : `<label class="tk"><input type="checkbox" data-tick="${esc(c.id)}" aria-label="Select ${esc(c.computer)}"></label>`) } : null);
  // The ticks, each row's highlight and the count on Actions, without drawing the list again.
  const drawPicked = () => {
    const own = D.more[D.at()]?.acts; // a list with ticks of its own (Local admins)
    const n = own ? own.count() : D.picked.size;
    D.grid().recount?.(); // 3/7 Items selected
    const act = $('dv-act');
    act.hidden = own ? !own.can() : !canPick();
    act.disabled = !n;
    act.querySelector('.cnt').hidden = !n;
    act.querySelector('.cnt').textContent = n.toLocaleString();
    act.dataset.tip = own ? (n ? `${n.toLocaleString()} selected` : 'Select items first') : n ? `${many(n)} selected` : 'Select computers first';
    // Computers and Windows updates' own row per computer share the ticks.
    for (const table of TICKED.map((id) => $(id))) {
      R.grid.ticks(table, 'tick', D.picked);
    }
  };
  const TICKED = ['seats-table'];
  for (const id of TICKED) $(id).addEventListener('click', (e) => { if (R.grid.tick(e, $(id), 'tick', D.picked)) drawPicked(); });
  // Everything that can be done on computers, from one list: the Actions menu for ticked rows and the Actions button in a computer's panel (drawn by actions.js). Related actions share a sub-menu; a group of one is its own row. printers.js and installs.js add theirs through actItems.
  const E = (act, label, hint = '', danger = false) => ({ act, label, hint: hint ? String(hint) : '', danger });
  // A role has a level in each group of computers (server: DeviceGroups.cs). reaches() says whether a permission of this person works in a computer's group. An action that doesn't reach every target is greyed out, and a computer nothing reaches shows View only.
  const reaches = (perm, c) => has(perm) && !!R.groups?.works(perm, c.group);
  D.reaches = reaches;
  const TAKES = { script: ['seats.scripts.run', 'seats.scripts.edit'], wmi: ['seats.wmi'], install: ['seats.installs'], remove: ['seats.remove'], decommission: ['seats.decommission'], group: ['seats.groups'], block: ['seats.block'], unblock: ['seats.block'] }; // the rest: seats.actions
  const FREE = ['approve', 'export', 'clear', 'here'];
  const above = (act, on) => on.some((c) => !c.server && (c.approved || act === 'remove' || act === 'group') && !(TAKES[act] || ['seats.actions']).some((p) => reaches(p, c)));
  const gate = (items, on) => items.map((e) => (e === '-' ? e : e.sub ? { ...e, sub: gate(e.sub, on) } : FREE.includes(e.act) || !above(e.act, on) ? e : { ...e, disabled: true, hint: 'Past your level' }));
  const usable = (items) => items.some((e) => e !== '-' && (e.sub ? usable(e.sub) : !e.disabled && !FREE.includes(e.act)));
  // Everything one computer's menu has that is about the computer itself.
  // Decommission is for a computer that is leaving: its history is kept. Remove from Devices deletes it.
  const leaving = (on) => (has('seats.decommission') && on.some((c) => c.approved && !c.server) ? [E('decommission', 'Decommission…')] : []);
  const forOne = (c) => gate([...doItems([c]), ...(has('seats.groups') ? [E('group', 'Change group…')] : []), ...leaving([c]), ...(has('seats.remove') ? [E('remove', 'Remove from Devices…', '', true)] : [])], [c]);
  const group = (label, sub) => (!sub.length ? [] : sub.length === 1 ? sub : [{ label, sub }]);
  const doItems = (on) => {
    if (!on.some((c) => c.approved)) return [];
    const off = on.filter((c) => c.approved && !c.online && !c.server).length;
    const acts = has('seats.actions');
    const behind = on.filter((c) => c.approved && c.behind).length;
    return [
      ...group('Power', acts ? [E('restart', 'Restart…'), E('shutdown', 'Shut down…'), E('wake', 'Wake', off || '')] : []),
      ...group('Sessions', acts ? [E('lock', 'Lock…'), E('signout', 'Sign out all users…'), E('message', 'Send a message…')] : []),
      ...group('Run', [...(canScripts() ? [E('script', 'Run script…')] : []), ...(has('seats.wmi') ? [E('wmi', 'Run WMI query…')] : []), ...(acts ? [E('gpupdate', 'Run gpupdate…')] : [])]),
      ...group('Install', [...(acts ? [E('updates', 'Windows updates…'), E('check', 'Check for updates…'), E('client', 'Update client…', behind || '')] : []), ...(D.hooks.actItems?.(E) || [])]),
      // Block network and Unblock network, under a line of their own (netblock.js).
      ...(D.hooks.netItems?.(E, on) || []),
    ];
  };
  // Said over the menu when not every computer ticked takes everything in it.
  const noteFor = (on) => {
    const waiting = on.filter((c) => !c.approved && !c.rejected).length;
    const off = on.filter((c) => c.approved && !c.online && !c.server).length;
    const all = on.length;
    const some = (n) => (n === all ? (all === 1 ? 'It is' : 'They are') : `${n} of ${all} ${n === 1 ? 'is' : 'are'}`);
    const far = on.filter((c) => c.approved && !c.server && !usable(forOne(c))).length;
    return [far ? `${some(far)} in a group your roles only view. Actions do not reach ${far === 1 ? 'it' : 'them'}.` : '', waiting ? `${some(waiting)} pending approval. Only Approve and Remove apply${waiting === all ? '' : ` to ${waiting === 1 ? 'it' : 'them'}`}.` : '',
      off ? `${some(off)} offline. Jobs run on ${off === 1 ? 'it' : 'them'} when back online.` : ''].filter(Boolean).join(' ');
  };
  // One of those, on these computers: from the menu, or from one computer's panel.
  const doAct = async (act, on, fromPanel = false) => {
    if (act === 'wake') {
      // The offline ones; if none are offline, all of them (one that just went to sleep still shows online for a few minutes).
      const can = on.filter((c) => c.approved && !c.server);
      const off = can.filter((c) => !c.online);
      await wake(off.length ? off : can);
    } else if (act === 'wmi') {
      wq.want = fromPanel ? `c:${on[0].id}` : 'ticked';
      location.hash = '#seats/wmi';
    } else if (D.hooks.act?.(act, on)) {
      // done by another part of the page (printers.js)
    } else openRun(act, on);
  };
  // The Actions menu: for the ticked computers from the toolbar, or for one computer from its panel.
  let menuOn = []; // the computers the open menu is for
  let menuPanel = false; // opened from a computer's panel
  const openActs = (button, on, inPanel) => {
    menuOn = on;
    menuPanel = inPanel;
    // This server without the client: putting it on is all there is to do.
    if (on.length === 1 && on[0].server) {
      const started = D.hooks.hereStarted?.();
      R.actions.open(button, { items: [{ act: 'here', label: started ? 'Installing client…' : 'Install client on this server', disabled: !!started }], pick: picked });
      return;
    }
    const waiting = on.filter((c) => !c.approved && !c.rejected).length;
    let items = doItems(on);
    if (has('seats.groups')) items.push(E('group', 'Change group…'));
    if (!inPanel) items.push('-', ...(has('seats.approve') && waiting ? [E('approve', 'Approve', waiting)] : []), E('export', 'Export selected'), E('clear', 'Clear selection'));
    const last = [...leaving(on), ...(has('seats.remove') ? [E('remove', 'Remove from Devices…', '', true)] : [])];
    if (last.length) items.push('-', ...last);
    items = gate(items, on);
    R.actions.open(button, { items, pick: picked, note: noteFor(on) });
  };
  $('dv-act').addEventListener('click', () => {
    const own = D.more[D.at()]?.acts;
    if (own) own.open($('dv-act'));
    else openActs($('dv-act'), ticked(), false);
  });
  // A computer's panel has the one button; what it opens is the same menu.
  D.hooks.seatBar = (c) => ((c.server ? !has('seats.add') : !forOne(c).length) ? ''
    : !c.server && !usable(forOne(c)) ? `<span class="seat-lock" data-tip="${esc(`Your roles only view ${R.groups?.name(c.group) || 'its group'}`)}">${svg('lock')}View only</span>`
    : `<button type="button" class="small dw-acts" data-dv-menu aria-haspopup="menu">${svg('menu')}Actions${svg('chevron-down', 'chev')}</button>`);
  const each = async (list, path) => {
    let failed = 0;
    for (const c of list) {
      try {
        await send(`/api/clients/${encodeURIComponent(c.id)}/${path}`);
      } catch {
        failed++;
      }
    }
    D.reload();
    return failed;
  };
  // What was picked in the menu, for the computers it was opened for.
  async function picked(act) {
    const on = menuOn;
    if (act === 'here') D.hooks.installHere?.();
    else if (act === 'clear') {
      D.picked.clear();
      drawPicked();
    } else if (act === 'export') D.grid().csv(D.grid().sorted(on), 'devices-ticked');
    else if (act === 'group') D.hooks.changeGroup?.(on.filter((c) => !c.server)); // groups.js
    else if (act === 'approve') {
      const list = on.filter((c) => !c.approved && !c.rejected);
      const failed = await each(list, 'approve');
      toast(failed ? `Could not approve ${failed} of ${list.length} computers.` : `${many(list.length)} approved.`, '', failed ? { tone: 'warn' } : {});
    } else if (act === 'decommission') {
      // The approved ones: a computer that is waiting is rejected or removed instead.
      const list = on.filter((c) => c.approved && !c.server);
      const one = list.length === 1;
      const online = list.filter((c) => c.online).length;
      const when = online === list.length ? 'at its next check-in, within 5 minutes' : online ? 'at its next check-in, or when it is next on' : 'when it is next on';
      sure(one ? `Decommission ${list[0].computer}?` : `Decommission ${many(list.length)}?`, `${one ? '' : `${names(list)}. `}For a computer that is leaving. Its client is uninstalled ${when}, and the computer is kept under Decommissioned with its jobs, notes, activity and inventory. `
        + 'Until its client is told, Recommission brings it back as it was.', 'Decommission', async () => {
        const failed = await each(list, 'decommission');
        if (menuPanel) panel.close();
        else D.picked.clear();
        D.hooks.goneChanged?.();
        // Undo while the toast shows: back as they were, their clients not uninstalled.
        toast(failed ? `Could not decommission ${failed} of ${list.length} computers.` : `${one ? list[0].computer : many(list.length)} decommissioned.`, failed ? '' : `${one ? 'It is' : 'They are'} under Decommissioned, with ${one ? 'its' : 'their'} history.`,
          failed ? { tone: 'warn' } : { action: { label: 'Undo', run: async () => {
            const late = await each(list, 'recommission');
            D.hooks.goneChanged?.();
            if (late) toast(`Could not undo it for ${late === list.length && one ? list[0].computer : many(late)}.`, 'Its client has been told to uninstall. Install the client on it again to bring it back.', { tone: 'warn' });
          } } });

      });
    } else if (act === 'remove') {
      const one = on.length === 1;
      sure(one ? `Remove ${on[0].computer}?` : `Remove ${many(on.length)}?`, `${one ? '' : `${names(on)}. `}Everything kept about ${one ? 'it' : 'them'} is deleted: jobs, notes, activity and inventory. ${one ? 'Its client' : 'Each client'} reconnects and needs approval again. To keep the history, decommission ${one ? 'it' : 'them'} instead.`, 'Remove', async () => {

        const failed = await each(on, 'remove');
        if (menuPanel) panel.close();
        else D.picked.clear();
        toast(failed ? `Could not remove ${failed} of ${on.length} computers.` : `${one ? on[0].computer : many(on.length)} removed.`, '', failed ? { tone: 'warn' } : {});
      });
    } else await doAct(act, on, menuPanel);
  }

  // --- Running something on computers ---------------------------------------------------------------------------
  let run = null; // { kind, on, lang } while the window is open
  // Text per kind in the run dialog: title, button, description, the toast once sent, and whether it is for now only (an offline computer gets it within 15 minutes, not a day).
  const KINDS = {
    script: { title: () => 'Run script', go: 'Run', sent: 'Script sent.', note: 'Runs as SYSTEM. The script, its output and who ran it are recorded under Run history.' },
    updates: { title: () => 'Install Windows updates', go: 'Install', sent: 'Update installation started.', note: 'All missing updates are downloaded and installed. Computers are not restarted. Computers that need a restart are listed under Needs restart.' },
    check: { title: () => 'Check for updates', go: 'Check', sent: 'Update check started.', note: 'Each computer scans Windows Update for missing updates. Results appear under Windows updates within a few minutes.' },
    restart: { title: (n) => `Restart ${many(n)}?`, go: 'Restart', sent: 'Restart requested.', timer: 'restart' },
    shutdown: { title: (n) => `Shut down ${many(n)}?`, go: 'Shut down', sent: 'Shutdown requested.', now: true, timer: 'shutdown' },
    lock: { title: (n) => `Lock ${many(n)}?`, go: 'Lock', sent: 'Lock requested.', now: true, note: 'Signed-in users are returned to the sign-in screen. Their apps keep running, and they need their password to unlock.' },
    signout: { title: (n) => `Sign out all users on ${many(n)}?`, go: 'Sign out', sent: 'Sign-out requested.', now: true, note: 'All users are signed out immediately. Unsaved work is lost.' },
    message: { title: () => 'Send a message', go: 'Send', sent: 'Message sent.', now: true, note: 'The message appears for all signed-in users until they close it, for up to an hour.' },
    client: { title: (n) => `Update the client on ${many(n)}?`, go: 'Update', sent: 'Client update requested.', now: true, note: 'Each client installs the version on this server now instead of at its next scheduled check, then restarts. Clients already on that version only restart.' },
    gpupdate: { title: (n) => `Run gpupdate on ${many(n)}?`, go: 'Run gpupdate', sent: 'gpupdate requested.', now: true, note: 'Computer policy is reapplied now, and user policy for signed-in users. The Group Policy tabs refresh their results a minute or two later.' },
  };
  const kindOf = (kind) => KINDS[kind] || KINDS.script;
  const runNote = () => {
    const off = run.on.filter((c) => D.stateOf(c) === 'offline').length;
    const old = run.on.filter(older).length;
    const { note, timer, now } = kindOf(run.kind);
    const atOnce = timer && $('run-timer').value === '0';
    const base = !timer ? note : atOnce ? 'Signed-in users get no warning. Open apps are closed and unsaved work is lost.'
      : `Signed-in users are warned ${$('run-timer').selectedOptions[0].textContent} before the ${timer}. Work they have not saved by then is lost.`;
    const within = now || atOnce ? 'within 15 minutes' : 'within a day';
    const all = run.on.length;
    return base + (!off ? '' : off < all ? ` ${off} ${off === 1 ? 'is offline and receives' : 'are offline and receive'} the job when back online, ${within}.`
      : all === 1 ? ` The computer is offline. The job runs when it is back online, ${within}.` : ` The computers are offline. The job runs when they are back online, ${within}.`)
      + (!old ? '' : old === all && all === 1 ? ` The client is older than ${NEEDS}. The job runs after the client updates.`
        : ` ${old} ${old === 1 ? 'has' : 'have'} a client older than ${NEEDS} and ${old === 1 ? 'receives' : 'receive'} the job after updating.`);
  };
  // Someone who makes jobs gets the Run scripts page, with computers and a schedule; anyone else the window, for every approved computer.
  const runScripts = (ids) => {
    if (has('jobs.manage')) R.jobs.runScripts(ids);
    else openRun('script', ticked().length ? ticked() : D.computers().filter((c) => c.approved), ids[0] || '');
  };
  // What the script picked in the window asks for.
  const runOpts = R.scriptOpts.on($('run-opts'), {
    of: () => (run?.kind === 'script' && scriptOf($('run-script').value) ? { script: scriptOf($('run-script').value), set: run.set } : null),
    where: () => ({ clients: run.on.map((c) => c.id) }),
    changed: () => drawRun(),
  });
  const pickRun = () => {
    run.set = R.scriptOpts.start(scriptOf($('run-script').value));
    $('run-opts').innerHTML = runOpts.html('run');
    drawRun();
  };
  const drawRun = () => {
    const script = run.kind === 'script';
    const picked = $('run-script').value;
    const asks = script && scriptOf(picked)?.options.length > 0;
    const missing = asks ? R.scriptOpts.missing(scriptOf(picked), run.set) : '';
    $('run-opts').hidden = !asks;
    const typed = script && !picked && has('seats.scripts.edit');
    for (const id of ['run-script', 'run-script-label']) $(id).hidden = !script;
    $('run-typed').hidden = !typed;
    $('run-preview').hidden = !(script && picked) || asks; // its text has the options as they start, not as they are set
    $('run-preview').textContent = script && picked ? scriptOf(picked)?.text || '' : '';
    $('run-copy').hidden = !(script && picked && has('seats.scripts.edit'));
    $('run-save-row').hidden = !typed;
    $('run-test').hidden = !script || (!picked && !typed);
    const message = run.kind === 'message';
    for (const id of ['run-message', 'run-message-label']) $(id).hidden = !message;
    const { timer } = kindOf(run.kind);
    for (const id of ['run-timer', 'run-timer-label']) $(id).hidden = !timer;
    $('run-form').hidden = !script && !message && !timer && run.on.length <= BRAKE;
    $('run-go').disabled = $('run-test-go').disabled = !!missing;
    $('run-go').disabled ||= (script && !picked && !typed) || (message && !$('run-message').value.trim());
    pressed($('run-lang'), 'lang', run.lang);
    $('run-text').placeholder = run.lang === 'cmd' ? 'ipconfig /flushdns' : 'Get-Service Spooler';
  };
  // The scripts to pick: the library's own, then the built-in ones, then one typed in now.
  const fillScripts = (selected = '') => {
    const opt = (s) => `<option value="${esc(s.id)}"${s.id === selected ? ' selected' : ''}>${esc(s.name)} (${LANG[s.language]})</option>`;
    const mine = (scripts || []).filter((s) => !s.builtIn);
    const built = (scripts || []).filter((s) => s.builtIn);
    $('run-script').innerHTML = (has('seats.scripts.run') ? (mine.length ? `<optgroup label="Your scripts">${mine.map(opt).join('')}</optgroup>` : '')
      + (built.length ? `<optgroup label="Built-in">${built.map(opt).join('')}</optgroup>` : '') : '')
      + (has('seats.scripts.edit') ? `<option value=""${selected === null ? ' selected' : ''}>Enter a script</option>` : '') || '<option value="" disabled selected>No scripts in the library</option>';
  };
  const openRun = async (kind, on, preset = '') => {
    const list = on.filter((c) => c.approved);
    if (!list.length) {
      toast('No computers selected.', 'Select approved computers.', { tone: 'warn' });
      return;
    }
    if (kind === 'script') {
      try {
        await loadScripts();
      } catch (e) {
        oops(e);
        return;
      }
    }
    run = { kind, on: list, lang: 'powershell' };
    const n = list.length;
    $('run-title').textContent = kindOf(kind).title(n);
    $('run-message').value = '';
    $('run-timer').value = '5';
    $('run-lead').textContent = `On ${names(list)}.`;
    fillScripts(preset);
    $('run-text').value = '';
    // Test on one of them first: online ones first.
    $('run-test-on').innerHTML = [...list].sort((a, b) => (D.stateOf(a) === 'online' ? 0 : 1) - (D.stateOf(b) === 'online' ? 0 : 1))
      .map((c) => `<option value="${esc(c.id)}">${esc(c.computer)}${D.stateOf(c) === 'online' ? '' : ' (offline)'}</option>`).join('');
    $('run-test-out').hidden = true;
    $('run-save-form').hidden = true;
    $('run-save').hidden = false;
    testing = null;
    $('run-count').value = '';
    for (const id of ['run-count', 'run-count-label']) $(id).hidden = n <= BRAKE;
    $('run-count-label').textContent = `This affects ${n} computers. Type ${n} to confirm`;
    $('run-go').textContent = kindOf(kind).go;
    $('run-note').textContent = runNote();
    say('run-problem', '');
    pickRun();
    $('run-dialog').showModal();
    if (kind === 'message') $('run-message').focus();
  };
  $('run-script').addEventListener('change', pickRun);
  $('run-timer').addEventListener('change', () => { $('run-note').textContent = runNote(); });
  $('run-message').addEventListener('input', drawRun);
  $('run-lang').addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b) return;
    run.lang = b.dataset.lang;
    drawRun();
  });
  $('run-cancel').addEventListener('click', () => $('run-dialog').close());
  // A library or built-in script as the start of one typed in now.
  $('run-copy').addEventListener('click', () => {
    const s = scriptOf($('run-script').value);
    if (!s) return;
    $('run-script').value = '';
    run.lang = s.language;
    $('run-text').value = s.text.replace(/\r\n/g, '\n');
    pickRun();
    $('run-text').focus();
  });
  // What was typed, kept in the library; it's then the script picked.
  $('run-save').addEventListener('click', () => {
    $('run-save').hidden = true;
    $('run-save-form').hidden = false;
    $('run-save-name').value = '';
    $('run-save-name').focus();
  });
  const saveTyped = async () => {
    const name = $('run-save-name').value.trim();
    if (!name) {
      $('run-save-name').focus();
      return;
    }
    R.doing($('run-save-go'), 'Saving');
    try {
      const made = await confirmed(() => send('/api/devices/scripts', { name, language: run.lang, text: $('run-text').value, minutes: 10 }));
      await loadScripts();
      fillScripts(made.id);
      $('run-save-form').hidden = true;
      $('run-save').hidden = false;
      say('run-problem', '');
      pickRun();
      toast('Script saved.', `${name} was added to Scripts.`);
      changed('scripts');
    } catch (e) {
      if (!e.cancelled) say('run-problem', e.message);
    }
    R.doing($('run-save-go'));
  };
  $('run-save-go').addEventListener('click', saveTyped);
  $('run-save-name').addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); saveTyped(); } });

  // Test: the script on one computer, with what it wrote shown here, before it goes to all of them.
  let testing = null; // the test job being watched
  const showTest = (text, bad = false) => {
    $('run-test-out').hidden = false;
    $('run-test-out').textContent = text;
    $('run-test-out').classList.toggle('bad', bad);
  };
  $('run-test-go').addEventListener('click', async () => {
    const c = run.on.find((x) => x.id === $('run-test-on').value);
    if (!c) return;
    const body = { kind: 'script', clients: [c.id] };
    if ($('run-script').value) Object.assign(body, { script: $('run-script').value, set: run.set });
    else Object.assign(body, { language: run.lang, text: $('run-text').value });
    R.doing($('run-test-go'), 'Testing');
    try {
      const made = await confirmed(() => send('/api/devices/run', body));
      testing = made.id;
      say('run-problem', '');
      showTest(`Sent to ${c.computer}. Waiting for the client to start the job…`);
      const id = made.id;
      const until = Date.now() + 6 * 60000;
      while (testing === id && $('run-dialog').open && Date.now() < until) {
        await new Promise((r) => setTimeout(r, 1500));
        let j;
        try {
          j = await get(`/api/devices/jobs/${encodeURIComponent(id)}`);
        } catch {
          continue;
        }
        const t = j.targets.find((x) => x.client === c.id);
        if (!t) break;
        if (t.state === 'running') showTest(`Running on ${c.computer}…`);
        if (t.state === 'waiting' || t.state === 'running') continue;
        const out = await get(`/api/devices/jobs/${encodeURIComponent(id)}/output/${encodeURIComponent(c.id)}`).catch(() => ({ output: [] }));
        const step = t.steps[0] || {};
        const head = [`${c.computer}: ${(STATE[t.state] || ['', t.state])[1]}`, step.exit != null ? `exit ${step.exit}` : '', step.seconds != null ? secs(step.seconds) : '', t.problem || ''].filter(Boolean).join(' · ');
        showTest(`${head}\n\n${(out.output || []).join('\n').trim() || 'No output.'}`, t.state !== 'done' || (step.exit != null && step.exit !== 0));
        break;
      }
    } catch (e) {
      if (!e.cancelled) say('run-problem', e.message);
    }
    R.doing($('run-test-go'));
  });
  $('run-dialog').addEventListener('close', () => { testing = null; });
  $('run-go').addEventListener('click', async () => {
    const body = { kind: run.kind, clients: run.on.map((c) => c.id) };
    if (run.kind === 'script') {
      if ($('run-script').value) Object.assign(body, { script: $('run-script').value, set: run.set });
      else Object.assign(body, { language: run.lang, text: $('run-text').value });
    }
    if (run.kind === 'message') body.text = $('run-message').value;
    if (kindOf(run.kind).timer) body.timer = Number($('run-timer').value);
    if (run.on.length > BRAKE) body.count = Number($('run-count').value) || 0;
    R.doing($('run-go'), 'Sending');
    try {
      const made = await confirmed(() => send('/api/devices/run', body));
      $('run-dialog').close();
      toast(kindOf(run.kind).sent, `On ${names(run.on)}. View progress under Run history.`);
      await openJob(made.id);
      if (historyShown()) { await D.home.history.load(); changed('history'); }
    } catch (e) {
      if (!e.cancelled) say('run-problem', e.message);
    }
    R.doing($('run-go'));
  });

  // --- A job in the side panel: each computer and what each step wrote there ---
  let job = null; // the one that's open, as /api/devices/jobs/{id} gave it
  let jobSeen = ''; // and as text, so the panel is only drawn again when something changed
  const outputs = {}; // 'job:client' -> what each step wrote
  const wanted = new Set(); // 'job:client' whose output was asked for
  const secs = (s) => (s < 60 ? `${Math.round(s * 10) / 10} s` : `${Math.floor(s / 60)} min ${Math.round(s % 60)} s`);
  const drawJob = () => {
    const waiting = job.targets.filter((t) => t.state === 'waiting').length;
    const bar = waiting ? `<div class="dw-bar">${qa('data-job-cancel', 'x', `Cancel for the ${waiting === job.targets.length ? '' : `${waiting} `}computer${waiting === 1 ? '' : 's'} still pending`)}</div>` : '';
    const targets = job.targets.map((t) => {
      const c = D.computers().find((x) => x.id === t.client);
      const why = t.problem || (t.state !== 'waiting' ? '' : c && older(c) ? `The client is older than ${NEEDS}. The job runs after the client updates.`
        : c && D.stateOf(c) === 'offline' ? `Offline. The job runs when the computer is back online, until ${when(job.expires)}.` : 'The client starts the job within a few seconds.');
      const out = outputs[`${job.id}:${t.client}`];
      const steps = t.steps.map((s, i) => `<p class="job-step"><b>${esc(job.steps[i]?.title || `Step ${i + 1}`)}</b><small>${s.timedOut ? 'timed out' : `exit code ${s.exit ?? 'unknown'}`} · ${secs(s.seconds)}</small></p>`
        + (out ? `<pre class="code-box">${esc(out[i] || '(no output)')}</pre>` : '')).join('');
      const ask = t.steps.length && !out ? `<button type="button" class="small" data-job-out="${esc(t.client)}">${svg('eye')}Show output</button>` : '';
      return section(esc(t.computer), (why ? `<p class="dw-how">${esc(why)}</p>` : '') + steps + ask, pill(STATE[t.state] || ['offline', t.state]));
    }).join('');
    const what = job.steps.map((s) => `<details class="job-what"><summary><b>${esc(s.title)}</b><small>${LANG[s.language] || s.language} · time limit ${s.minutes} min</small></summary><pre class="code-box">${esc(s.text)}</pre></details>`).join('');
    panel.body.innerHTML = head(JOB_ICON[job.kind] || 'code', jobTitle(job), esc(`${when(job.at)} · by ${job.by}`)) + bar + targets + section('Steps', what);
  };
  // A computer's output is fetched once it has answered: automatically for a few computers, on click for many.
  const loadOutputs = () => {
    const few = job.targets.length <= 5;
    for (const t of job.targets) {
      const key = `${job.id}:${t.client}`;
      if (!t.steps.length || outputs[key] || (!few && !wanted.has(key))) continue;
      wanted.delete(key);
      outputs[key] = []; // asked for
      const id = job.id;
      get(`/api/devices/jobs/${id}/output/${encodeURIComponent(t.client)}`).then((got) => {
        outputs[key] = got.output;
        if (job?.id === id && panel.shows('devices', `job:${id}`)) drawJob();
      }).catch(() => { delete outputs[key]; });
    }
  };
  const jobOpen = () => job && panel.shows('devices', `job:${job.id}`);
  const readJob = async (id) => {
    const got = await get(`/api/devices/jobs/${id}`);
    const text = JSON.stringify(got);
    if (job?.id === id && text === jobSeen) return false;
    [job, jobSeen] = [got, text];
    return true;
  };
  // While something is waiting or running, the open job (and the Jobs list if shown) is re-read every 3 seconds. Stops when nothing is pending, when the page is hidden, and after 10 minutes.
  let watching = null;
  let watched = 0;
  const busyNow = () => (jobOpen() && job.targets.some((t) => t.state === 'waiting' || t.state === 'running')) || (historyShown() && (jobs || []).some(open));
  const watch = () => {
    if (watching || !busyNow()) return;
    watched = 0;
    watching = setInterval(async () => {
      watched += 3;
      if (!busyNow() || document.hidden || watched > 600) {
        clearInterval(watching);
        watching = null;
        return;
      }
      try {
        if (jobOpen() && await readJob(job.id) && jobOpen()) {
          drawJob();
          loadOutputs();
        }
        if (historyShown()) {
          jobs = await get('/api/devices/jobs');
          changed('history');
        }
      } catch {
        // Read again in three seconds.
      }
    }, 3000);
  };
  // The panel opens straight away with placeholder rows, and fills in once the job is read.
  const openJob = async (id) => {
    const here = () => panel.shows('devices', `job:${id}`);
    if (!here()) {
      const j = (jobs || []).find((x) => x.id === id);
      panel.body.innerHTML = head(JOB_ICON[j?.kind] || 'code', j ? jobTitle(j) : 'Job', j ? esc(`${when(j.at)} · by ${j.by}`) : '') + '<div data-job-skel></div>';
      R.skeleton(panel.body.querySelector('[data-job-skel]'), 'rows', 4);
      panel.open('devices', `job:${id}`);
      mark();
    }
    try {
      jobSeen = '';
      await readJob(id);
    } catch (e) {
      const sk = here() && panel.body.querySelector('[data-job-skel]');
      if (sk) sk.outerHTML = `<p class="hint problem">${esc(e.message)}</p>`;
      else oops(e);
      return;
    }
    if (!here()) return;
    drawJob();
    loadOutputs();
    watch();
  };

  // --- A script: in the side panel, and the window that writes one ---------------------------------------------
  let shown = null; // the script or workflow open in the side panel
  // A box that opens a list, as the role editor's levels are.
  const box = (attr, said, why = '') => `<button type="button" class="pp-lv sc-box" ${attr} aria-haspopup="menu" aria-expanded="false"${why ? ` disabled data-tip="${esc(why)}"` : ''}>`
    + `<span class="ell">${esc(said)}</span>${svg('chevron-down')}</button>`;
  const gives = (s) => `${R.listed(s.categories)} ${s.categories.length > 1 ? 'give' : 'gives'}`;
  const sameAs = (s) => (s.categories.length > 1 ? `Same as its categories, ${R.listed(s.categories)}` : `Same as its category, ${s.categories[0]}`);
  // Who may run it: for someone who sees roles, each role's level; one who changes roles also picks its categories' levels or its own, and sets each role's own.
  const whoRuns = (s) => {
    if (!s.roles) return `<p class="dw-how">${esc(`Your roles: ${LEVELS()[s.level]}.`)}</p>`;
    const manage = s.roles.some((r) => r.manage);
    const line = (r) => `<div class="pp-gl"><span class="pp-two"><b>${esc(r.name)}</b><small>${esc(r.fixed ? 'Always everything' : `${gives(s)} it ${LEVELS()[r.categories].toLowerCase()}`)}</small></span>`
      + (r.manage ? box(`data-sc-rlv="${esc(r.id)}"`, LEVELS()[r.level]) : `<span class="sc-said">${esc(LEVELS()[r.level])}</span>`) + '</div>';
    return (manage ? `<div class="sc-set">${box('data-sc-mode', s.own ? 'Its own' : sameAs(s))}</div>` : '')
      + (s.own ? `<div class="pp-access">${[{ name: 'Administrator', fixed: true, level: 4 }, ...s.roles].map(line).join('')}</div><p class="dw-how">These levels are its own: a change to ${esc(R.listed(s.categories))} does not change them.</p>`
        : `<p class="dw-how">${esc(`${runners(s)}, as ${gives(s)} them.`)}</p>`);
  };
  // After a change to a script: the list and its panel again, and who runs it now said.
  const afterScript = async (s, bold, more = '') => {
    await loadScripts();
    changed('scripts');
    const now = scriptOf(s.id);
    if (now && panel.is('devices')) openScript(now);
    toast(bold, more || (now ? `Who may run it: ${runners(now)}.` : 'Your roles no longer run it.'));
  };
  const scriptDo = async (act, s, bold, more) => {
    try {
      await confirmed(act);
      await afterScript(s, bold, more);
    } catch (e) {
      if (!e.cancelled) oops(e);
    }
  };
  const moveTo = (s, categories) => scriptDo(() => send(`/api/devices/scripts/${s.id}/categories`, { categories }), s, `${s.name} is in ${R.listed(categories)}.`);
  const setOwn = (s, own) => scriptDo(() => send(`/api/devices/scripts/${s.id}/own`, { own }), s, own ? `${s.name} has its own levels now.` : `${s.name} follows ${R.listed(s.categories)} again.`,
    own ? `Every role starts with what ${gives(s)} it.` : '');
  const setLevel = (s, r, level) => scriptDo(() => send(`/api/devices/scripts/${s.id}/level`, { role: r.id, level }), s, `${r.name}: ${LEVELS()[level]} for ${s.name}.`);
  // New category: a name. Every role has its level for every category in it until one is set apart; done(name) puts the script it was asked from in it.
  let catDlg = null;
  const newCategory = (done) => {
    if (!catDlg) {
      catDlg = document.createElement('dialog');
      catDlg.className = 'dialog grp-new-dialog';
      catDlg.setAttribute('aria-labelledby', 'scn-title');
      catDlg.innerHTML = '<h2 id="scn-title">New category</h2><p class="dialog-lead">Every role has its level for every category in it, until the category is set apart in the role.</p>'
        + '<div class="form"><label for="scn-name">Name</label><input id="scn-name" maxlength="40" autocomplete="off" placeholder="Printers, Onboarding, Lab"></div>'
        + '<p class="hint problem" id="scn-problem" role="alert" hidden></p><div class="dialog-foot"><button type="button" id="scn-cancel">Cancel</button><button type="button" class="primary" id="scn-go">Create category</button></div>';
      (document.querySelector('dialog:modal') || document.body).append(catDlg);
      $('scn-cancel').addEventListener('click', () => catDlg.close());
      $('scn-name').addEventListener('input', () => { $('scn-go').disabled = !$('scn-name').value.trim(); });
    }
    $('scn-name').value = '';
    $('scn-go').disabled = true;
    say('scn-problem', '');
    $('scn-go').onclick = async () => {
      R.doing($('scn-go'), 'Saving');
      try {
        const name = $('scn-name').value.trim();
        await send('/api/devices/scripts/categories', { name });
        catDlg.close();
        await loadScripts();
        done(name);
      } catch (e) {
        say('scn-problem', e.message);
      }
      R.doing($('scn-go'));
    };
    catDlg.showModal();
    $('scn-name').focus();
  };
  const openScript = (s) => {
    shown = s;
    const lv = s.level || 0;
    const where = s.own ? `It is listed under ${R.listed(s.categories)}. Its own levels decide who runs it.`
      : s.categories.length > 1 ? `A role needs access to ${s.categories.length === 2 ? 'both' : 'all of'} ${R.listed(s.categories)} to run it.` : `Roles with access to ${s.categories[0]} can run it.`;
    panel.body.innerHTML = head('code', s.name, esc(`${LANG[s.language]} · time limit ${s.minutes} minutes`))
      + `<div class="dw-bar">${R.editButton('data-sc-edit', s.builtIn ? 'Built-in scripts cannot be edited. Duplicate it to make an editable copy.' : lv < 3 ? 'Your roles cannot edit this script' : '')}`
      + `${qa('data-sc-run', 'right', 'Run…')}${lv >= 2 && D.home.scripts.adds() ? qa('data-sc-copy', 'copy', 'Duplicate') : ''}${lv >= 4 && !s.builtIn ? qa('data-sc-del', 'trash', 'Delete') : ''}</div>`
      + (s.builtIn ? `<p class="dw-how">Built into ${esc(R.app())}. Duplicate it to make an editable copy.</p>` : '')
      + (s.about ? section('About', `<p class="dw-how">${esc(s.about)}</p>`) : '')
      + (s.options.length ? section('Options', `<p class="dw-how">${esc(R.listed(s.options.map((o) => o.label)))}. They are set when the script runs.</p>`) : '')
      + section(s.categories.length > 1 ? 'Categories' : 'Category', `<div class="sc-set">${box('data-sc-cats', s.categories.join(' · '), lv < 3 ? 'Your roles cannot move this script' : '')}</div><p class="dw-how">${esc(where)}</p>`)
      + section('Allowed roles', whoRuns(s))
      + section('Script', s.text != null ? `<pre class="code-box">${esc(s.text)}</pre>` : '<p class="dw-how">Your roles run this script without seeing what is in it.</p>')
      + (s.workflows.length ? section(`Used by workflows <small>${s.workflows.length}</small>`, `<div class="dw-list">${s.workflows.map((w) => `<div class="mrow"><span class="pic small">${svg('org')}</span><div class="two"><b>${esc(w)}</b></div></div>`).join('')}</div>`) : '')
      + section('Modified', facts([['When', when(s.changed)], s.by && ['By', s.by]]));
    panel.open('devices', `script:${s.id}`);
    mark();
  };
  // A new script can start from a built-in one (BuiltInScripts.cs): things people run on computers all the time.
  const builtIns = () => (scripts || []).filter((s) => s.builtIn);
  let editing = { id: null, lang: 'powershell', cats: [] };
  // The categories it goes in: one or more, each a toggle; only where their roles edit scripts can one be put in or taken out.
  const drawCats = () => { $('sc-cats').innerHTML = (access?.add ? '<button type="button" data-cat-new>New category…</button>' : '') + catNames().map((c) => `<button type="button" data-cat="${esc(c)}" aria-pressed="${editing.cats.includes(c)}"${editsIn(c) ? '' : ' disabled data-tip="Your roles cannot add scripts here"'}>${esc(c)}</button>`).join(''); };
  $('sc-min').innerHTML = `${R.stepper('id="sc-minutes" min="1" max="240" value="10" aria-label="Minutes"')}<span>minutes</span>`;
  const openScriptEdit = async (s, copy = false) => {
    if (!scripts) {
      try {
        await loadScripts();
      } catch (e) {
        oops(e);
        return;
      }
    }
    const mine = (s?.categories || []).filter(editsIn);
    editing = { id: s && !copy ? s.id : null, lang: s?.language || 'powershell', cats: s && !copy ? [...s.categories] : mine.length ? mine : catNames().filter(editsIn).slice(0, 1) };
    drawCats();
    $('sc-title').textContent = editing.id ? 'Edit script' : 'New script';
    $('sc-name').value = s ? (copy ? `${s.name} (copy)`.slice(0, 80) : s.name) : '';
    $('sc-about').value = s?.about || '';
    $('sc-minutes').value = s?.minutes || 10;
    $('sc-text').value = s?.text || '';
    $('sc-start-row').hidden = !!s;
    $('sc-start').innerHTML = `<option value="">Blank script</option>${builtIns().map((x) => `<option value="${esc(x.id)}">${esc(x.name)} (${LANG[x.language]})</option>`).join('')}`;
    pressed($('sc-lang'), 'lang', editing.lang);
    say('sc-problem', '');
    $('script-dialog').showModal();
    $('sc-name').focus();
  };
  $('sc-lang').addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b) return;
    editing.lang = b.dataset.lang;
    pressed($('sc-lang'), 'lang', editing.lang);
  });
  $('sc-cats').addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b || b.disabled) return;
    if (b.hasAttribute('data-cat-new')) {
      newCategory((name) => { editing.cats = catNames().filter((x) => x === name || editing.cats.includes(x)); drawCats(); });
      return;
    }
    const c = b.dataset.cat;
    editing.cats = editing.cats.includes(c) ? editing.cats.filter((x) => x !== c) : catNames().filter((x) => x === c || editing.cats.includes(x));
    drawCats();
  });
  $('sc-start').addEventListener('change', () => {
    const x = builtIns().find((s) => s.id === $('sc-start').value);
    if (!x) return;
    [$('sc-name').value, editing.lang, $('sc-about').value, $('sc-text').value, $('sc-minutes').value] = [x.name, x.language, x.about || '', x.text, x.minutes];
    pressed($('sc-lang'), 'lang', editing.lang);
  });
  // Tab indents in a script; Escape still leaves the window.
  for (const id of ['sc-text', 'run-text']) {
    $(id).addEventListener('keydown', (e) => {
      if (e.key !== 'Tab' || e.shiftKey || e.ctrlKey || e.altKey) return;
      e.preventDefault();
      e.target.setRangeText('    ', e.target.selectionStart, e.target.selectionEnd, 'end');
    });
  }
  $('sc-cancel').addEventListener('click', () => $('script-dialog').close());
  $('sc-save').addEventListener('click', async () => {
    const form = { id: editing.id, name: $('sc-name').value, about: $('sc-about').value, language: editing.lang, text: $('sc-text').value, minutes: Number($('sc-minutes').value) || 10, categories: editing.cats };
    R.doing($('sc-save'), 'Saving');
    try {
      const made = await confirmed(() => send('/api/devices/scripts', form));
      $('script-dialog').close();
      await loadScripts();
      changed('scripts');
      toast(editing.id ? 'Script saved.' : 'Script created.', form.name.trim());
      if (panel.is('devices') && scriptOf(made.id)) openScript(scriptOf(made.id));
    } catch (e) {
      if (!e.cancelled) say('sc-problem', e.message);
    }
    R.doing($('sc-save'));
  });

  // --- A workflow: in the side panel, and the window that makes one ---------------------------------------------
  // The groups of computers a workflow runs in: where its steps worked for whoever saved it, or every group for an administrator's.
  const runsIn = (w) => (!w.groups ? 'Every group' : R.listed(w.groups.map((id) => R.groups?.name(id)).filter(Boolean)) || 'No group');
  // Changes are a draft until they are published; computers run what is published (the Still to decide mock's Workflows: saving, take C).
  const changes = (n) => `${n} change${n === 1 ? '' : 's'}`;
  const published = (w) => (w.unpublished ? ['offline', 'Not published'] : w.draft ? ['waiting', `Draft: ${changes(w.draft.changes)}`] : ['online', 'Published']);
  const openFlow = (w) => {
    shown = w;
    const row = (k, v, icon) => `<div class="mrow"><span class="pic small">${svg(icon)}</span><div class="two"><small>${esc(k)}</small><b>${esc(v)}</b></div></div>`;
    const lines = (x) => `<div class="dw-list seat-list fl-view">${row('Trigger', whenText(x), 'clock')}${row('Runs in', runsIn(x), 'folder')}${ifText(x) ? row('Computers', ifText(x), 'filter') : ''}`
      + `${x.steps.map((s, i) => row(i ? 'Then' : 'First', stepText(s), 'right')).join('')}</div>`;
    const publish = `<button type="button" class="small primary" data-fl-publish>${svg('upload')}Publish</button>`;
    const draft = w.unpublished ? section('Not published', `<p class="dw-how">Nothing runs it yet: not its trigger, Run now or a job. Publish it to make it live.</p><div class="seat-acts">${publish}</div>`)
      : w.draft ? section(`Draft: ${changes(w.draft.changes)}`, `<p class="dw-how">Saved ${esc(when(w.draft.changed))}${w.draft.by ? ` by ${esc(w.draft.by)}` : ''}. Computers run the published steps until it is published.</p>`
        + `${lines(w.draft)}<div class="seat-acts">${publish}<button type="button" class="small" data-fl-discard>${svg('x')}Discard the draft</button></div>`) : '';
    panel.body.innerHTML = head('org', w.draft?.name || w.name, `${pill(w.on ? ['online', 'Enabled'] : ['offline', 'Disabled'])} ${pill(published(w))}`)
      + `<div class="dw-bar">${R.editButton('data-fl-edit')}${qa('data-fl-toggle', 'power', w.on ? 'Disable' : 'Enable')}${w.unpublished ? '' : qa('data-fl-run', 'right', 'Run now')}${qa('data-fl-del', 'trash', 'Delete')}</div>`
      + draft
      + section(w.draft ? 'Published steps' : 'Steps', lines(w))
      + section('Last run', w.lastRun ? facts([['When', when(w.lastRun)]]) + (w.lastJob ? `<div class="seat-acts"><button type="button" class="small" data-job-open="${esc(w.lastJob)}">${svg('history')}Open job</button></div>` : w.lastJobRun ? '<p class="dw-how"><a href="#jobs/history">See it under Run history</a></p>' : '') : none('Not run yet.'))
      + section('Modified', facts([['When', when(w.changed)], w.by && ['By', w.by]]));
    panel.open('devices', `flow:${w.id}`);
    mark();
  };
  let flow = null; // the one being made or changed
  let libraryJobs = []; // the jobs a workflow can run, for whoever manages jobs: the ones that do not run a workflow themselves
  const loadJobs = async () => { libraryJobs = has('jobs.manage') ? (await get('/api/jobs')).jobs.filter((j) => j.canChange && !j.steps.some((s) => s.kind === 'workflow')) : []; };
  const erasing = (steps) => steps.map((s) => s.kind === 'job' && libraryJobs.find((j) => j.id === s.job)).find((j) => j && j.steps.some((s) => s.kind === 'reimage'));
  $('fl-when').innerHTML = WHEN.map(([k, label]) => `<option value="${k}">${esc(label)}</option>`).join('');
  $('fl-if').innerHTML = IF.map(([k, label]) => `<option value="${k}">${esc(label)}</option>`).join('');
  $('fl-hour').innerHTML = Array.from({ length: 24 }, (_, h) => `<option value="${String(h).padStart(2, '0')}">${esc(new Date(2000, 0, 1, h).toLocaleTimeString([], { hour: 'numeric' }))}</option>`).join('');
  $('fl-minute').innerHTML = ['00', '15', '30', '45'].map((m) => `<option value="${m}">:${m}</option>`).join('');
  $('fl-days').innerHTML = [1, 2, 3, 4, 5, 6, 0].map((d) => `<button type="button" data-day="${d}" aria-pressed="false">${DAYS[d]}</button>`).join('');
  $('fl-below-box').innerHTML = `${R.stepper('id="fl-below" min="1" max="90" value="10" aria-label="Percent"')}<span>% free</span>`;
  // What a workflow's scripts ask for, under each step.
  const flowOpts = R.scriptOpts.on($('fl-steps'), {
    of: (key) => { const s = flow?.steps[Number(key)]; return s?.kind === 'script' && scriptOf(s.script) ? { script: scriptOf(s.script), set: s.set } : null; },
    where: () => ({}),
    changed: (key) => { $('fl-steps').querySelector(`[data-fl-title="${key}"]`).textContent = stepText(flow.steps[Number(key)]); },
  });
  const drawFlow = () => {
    $('fl-time-row').hidden = $('fl-days-row').hidden = flow.when !== 'schedule';
    $('fl-below-row').hidden = flow.when !== 'disk';
    const words = ['name', 'windows', 'notwindows'].includes(flow.if);
    $('fl-if-row').hidden = !words;
    $('fl-if-label').textContent = flow.if === 'name' ? 'Name (* is a wildcard)' : 'Text';
    $('fl-if-text').placeholder = flow.if === 'name' ? 'SHOP-*' : 'Server';
    $('fl-days').querySelectorAll('button').forEach((b) => b.setAttribute('aria-pressed', String(flow.days.includes(Number(b.dataset.day)))));
    const last = flow.steps.length - 1;
    flowOpts.keep(() => { $('fl-steps').innerHTML = flow.steps.map((s, i) => `<div class="fl-step"><div class="mrow"><span class="pic small">${i + 1}</span><div class="two"><b data-fl-title="${i}">${esc(stepText(s))}</b></div>`
      + `<button type="button" class="icon" data-step-up="${i}" data-tip="Move up" aria-label="Move up"${i ? '' : ' disabled'}>${svg('chevron-up')}</button>`
      + `<button type="button" class="icon" data-step-down="${i}" data-tip="Move down" aria-label="Move down"${i < last ? '' : ' disabled'}>${svg('chevron-down')}</button>`
      + `<button type="button" class="icon" data-step-x="${i}" data-tip="Remove" aria-label="Remove this step">${svg('x')}</button></div>${flowOpts.html(String(i))}</div>`).join('') || none('No steps yet. Add a step below.'); });
    const run1 = has('seats.scripts.run') && (scripts || []).length ? `<optgroup label="Run script">${scripts.map((s) => `<option value="script:${esc(s.id)}">${esc(s.name)}</option>`).join('')}</optgroup>` : '';
    const acts = has('seats.actions') ? `<optgroup label="Actions">${ACTIONS.map(([k, label]) => `<option value="${k}">${esc(label)}</option>`).join('')}</optgroup>` : '';
    const installs = has('seats.installs') && D.apps?.().length ? `<optgroup label="Install software">${[...D.apps()].sort((a, b) => a.name.localeCompare(b.name))
      .map((a) => `<option value="install:${esc(a.id)}">${esc(a.name)}</option>`).join('')}</optgroup>` : '';
    const runJob = libraryJobs.length ? `<optgroup label="Run a job">${libraryJobs.map((j) => `<option value="job:${esc(j.id)}">${esc(j.name)}</option>`).join('')}</optgroup>` : '';
    $('fl-add').innerHTML = `<option value="" selected>Add a step…</option>${run1}${installs}${acts}${runJob}`;
    const erases = erasing(flow.steps);
    $('fl-note').hidden = !flow.steps.some((s) => s.kind === 'job');
    $('fl-note').textContent = erases ? `${erases.name} erases the computers this workflow runs on. It can start when a computer is approved, or on a schedule for computers chosen by name or Windows edition.`
      : 'A job’s steps run on the computers this workflow runs on. The job’s own computers and schedule are not used.';
  };
  const openFlowEdit = async (w) => {
    try {
      await Promise.all([loadScripts(), loadJobs(), D.loadApps?.()?.catch(() => {})]);
    } catch (e) {
      oops(e);
      return;
    }
    const d = w?.draft || w; // a draft is edited where it was left
    flow = w ? { id: w.id, name: d.name, on: w.on, when: d.when, days: [...d.days], time: d.time || '02:00', below: d.below, if: d.if, ifText: d.ifText || '', steps: d.steps.map((s) => ({ ...s })) }
      : { id: null, name: '', on: true, when: 'approved', days: [2], time: '02:00', below: 10, if: 'always', ifText: '', steps: [] };
    flow.steps.forEach((s) => { if (s.kind === 'script') s.set = R.scriptOpts.start(scriptOf(s.script), s.set); });
    $('fl-title').textContent = w ? 'Edit workflow' : 'New workflow';
    $('fl-name').value = flow.name;
    $('fl-when').value = flow.when;
    [$('fl-hour').value, $('fl-minute').value] = flow.time.split(':');
    if (!$('fl-minute').value) $('fl-minute').value = '00';
    $('fl-below').value = flow.below;
    $('fl-if').value = flow.if;
    $('fl-if-text').value = flow.ifText;
    $('fl-on').checked = flow.on;
    say('fl-problem', '');
    drawFlow();
    $('flow-dialog').showModal();
    $('fl-name').focus();
  };
  $('fl-when').addEventListener('change', () => { flow.when = $('fl-when').value; drawFlow(); });
  $('fl-if').addEventListener('change', () => { flow.if = $('fl-if').value; drawFlow(); });
  $('fl-days').addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b) return;
    const d = Number(b.dataset.day);
    flow.days = flow.days.includes(d) ? flow.days.filter((x) => x !== d) : [...flow.days, d];
    drawFlow();
  });
  $('fl-add').addEventListener('change', () => {
    const v = $('fl-add').value;
    if (!v) return;
    flow.steps.push(v.startsWith('script:') ? { kind: 'script', script: v.slice(7), set: R.scriptOpts.start(scriptOf(v.slice(7))) } : v.startsWith('install:') ? { kind: 'install', app: v.slice(8) }
      : v.startsWith('job:') ? { kind: 'job', job: v.slice(4), jobName: libraryJobs.find((j) => j.id === v.slice(4))?.name } : { kind: v });
    drawFlow();
  });
  $('fl-steps').addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b) return;
    const i = Number(b.dataset.stepUp ?? b.dataset.stepDown ?? b.dataset.stepX);
    if (b.dataset.stepX !== undefined) flow.steps.splice(i, 1);
    else {
      const j = b.dataset.stepUp !== undefined ? i - 1 : i + 1;
      [flow.steps[i], flow.steps[j]] = [flow.steps[j], flow.steps[i]];
    }
    drawFlow();
  });
  $('fl-cancel').addEventListener('click', () => $('flow-dialog').close());
  const readFlows = async () => {
    await D.home.flows.load();
    changed('flows');
  };
  // Save draft keeps the changes off computers; Publish makes them what computers run.
  const saveFlow = async (publish) => {
    const form = { ...flow, name: $('fl-name').value, time: `${$('fl-hour').value}:${$('fl-minute').value}`, below: Number($('fl-below').value) || 10, ifText: $('fl-if-text').value, on: $('fl-on').checked, publish };
    const button = $(publish ? 'fl-save' : 'fl-draft');
    R.doing(button, publish ? 'Publishing' : 'Saving');
    try {
      const made = await confirmed(() => send('/api/devices/workflows', form));
      $('flow-dialog').close();
      await readFlows();
      if (publish) toast('Workflow published.', form.on ? 'Computers run it from its next trigger.' : 'It is disabled and does not run until it is enabled.');
      else toast('Draft saved.', flow.id && !(flows || []).find((w) => w.id === made.id)?.unpublished ? 'Computers keep running what is published until you publish it.' : 'It runs nowhere until you publish it.');
      const now = (flows || []).find((w) => w.id === made.id);
      if (panel.is('devices') && now) openFlow(now);
    } catch (e) {
      if (!e.cancelled) say('fl-problem', e.message);
    }
    R.doing(button);
  };
  // Publishing one that reimages says so first: from then on it erases by itself.
  const askPublish = (name, on, erases, go) => (erases && on
    ? sure(`Publish ${name}?`, 'It reimages the computers it runs on. Their disks are erased each time it starts.', 'Publish', go) : go());
  $('fl-save').addEventListener('click', () => askPublish($('fl-name').value.trim() || 'this workflow', $('fl-on').checked, !!erasing(flow.steps), () => saveFlow(true)));
  $('fl-draft').addEventListener('click', () => saveFlow(false));
  // From the side panel: the draft, or a workflow never published, goes live as it was saved.
  const publishFlow = async (w) => {
    const d = w.draft || w;
    const form = { id: w.id, name: d.name, on: w.on, when: d.when, days: d.days, time: d.time, below: d.below, if: d.if, ifText: d.ifText, steps: d.steps, publish: true };
    askPublish(d.name, w.on, d.reimages, async () => {
      try {
        await confirmed(() => send('/api/devices/workflows', form));
        await readFlows();
        toast('Workflow published.', `${d.name}: computers run it from its next trigger.`);
        const now = flows.find((x) => x.id === w.id);
        if (now) openFlow(now);
      } catch (e) {
        oops(e);
      }
    });
  };
  // Runs it now. One that reimages more than a few computers comes back with how many, to be typed.
  const runFlow = (w, erased = 0) => sure(`Run ${w.name} now?`, `Runs on all approved computers in scope. ${w.reimages ? `${erased ? `${erased} computers are` : 'They are'} reimaged, and their disks erased. ` : ''}Offline computers run it when back online, within a day.`, 'Run now', async () => {
    try {
      const made = await confirmed(() => send(`/api/devices/workflows/${w.id}/run`, { count: erased || null }));
      toast('Workflow started.', `On ${many(made.computers)}. View progress under Run history.`);
      await readFlows();
      const now = flows.find((x) => x.id === w.id);
      if (now?.lastJob) openJob(now.lastJob);
      else if (now) openFlow(now);
    } catch (err) {
      if (err.answer?.count) runFlow(w, err.answer.count);
      else oops(err);
    }
  }, { type: erased ? String(erased) : '' });

  // --- Clicks: the three lists, New, and the side panel -------------------------------------------------------
  const mark = () => document.querySelectorAll('#page-seats [data-row], #dv-scripts [data-row], #dv-jobs [data-row], #dv-workflows [data-row]').forEach((el) => el.classList.toggle('dw-on', panel.shows('devices', el.dataset.row)));
  panel.el.addEventListener('close', mark);
  const openRow = (key) => {
    if (panel.shows('devices', key)) {
      panel.close();
      return;
    }
    const [kind, id] = key.split(':');
    if (kind === 'job') openJob(id);
    else if (kind === 'script' && scriptOf(id)) openScript(scriptOf(id));
    else if (kind === 'flow' && (flows || []).some((w) => w.id === id)) openFlow(flows.find((w) => w.id === id));
    else if (kind === 'wmi') openWmiRow(Number(id));
  };
  for (const id of ['dv-scripts', 'dv-jobs', 'dv-workflows', 'dv-wmi']) {
    $(id).addEventListener('click', (e) => {
      if (e.target.closest('.tk')) return;
      const row = e.target.closest('[data-row]');
      if (row) openRow(row.dataset.row);
    });
  }
  // New in the banner's bar: adds what the open list holds (Add computers elsewhere); its arrow lists everything this page can add. Add computers is console.js's, New software installs.js's,
  // New software group swgroups.js's, New program watch.js's.
  const ADDS = [
    ['computers', 'monitor', 'Add computers', () => has('seats.add'), () => D.hooks.addComputers?.()],
    ['installs', 'box', 'New software', () => has('seats.installs'), () => D.hooks.addApp?.()],
    ['swgroups', 'folder', 'New software group', () => has('seats.installs'), () => D.hooks.addSwGroup?.()],
    ['watch', 'shield', 'New program', () => has('seats.watch'), () => D.hooks.addWatch?.()],
    ['policies', 'policy', 'New policy', () => !!R.policies?.canMake(), () => D.hooks.addPolicy?.()],
  ];
  const addHere = () => { const ok = ADDS.filter((a) => a[3]()); return ok.find((a) => a[0] === D.at()) || ok[0]; };
  $('dv-new').addEventListener('click', () => addHere()?.[4]());
  $('dv-new-more').addEventListener('click', () => R.picker.menu($('dv-new-pair'),
    ADDS.filter((a) => a[3]()).map(([, icon, label, , run]) => ({ label, icon, run })), { key: 'dv.new' }));
  panel.el.addEventListener('click', async (e) => {
    const on = (attr) => e.target.closest(`[${attr}]`);
    // In a computer's panel (console.js draws it): Actions opens the same menu, for this one computer; and its jobs.
    const actsButton = on('data-dv-menu');
    if (actsButton && panel.is('seats')) {
      const c = D.rows().find((x) => x.id === panel.key); // this server's row too
      if (c) openActs(actsButton, [c], true);
      return;
    }
    const jobLink = on('data-job-open');
    if (jobLink) {
      openJob(jobLink.dataset.jobOpen);
      return;
    }
    if (!panel.is('devices')) return;
    try {
      if (on('data-job-out') && job) {
        wanted.add(`${job.id}:${on('data-job-out').dataset.jobOut}`);
        loadOutputs();
      } else if (on('data-job-cancel') && job) {
        await send(`/api/devices/jobs/${job.id}/cancel`);
        await openJob(job.id);
        if (historyShown()) { await D.home.history.load(); changed('history'); }
      } else if (on('data-sc-run')) runScripts([shown.id]);
      else if (on('data-sc-cats')) {
        // Its categories: a list you tick. The last one left can't be taken away, and only where their roles edit scripts can one be put in or taken out.
        const s = shown;
        R.actions.open(on('data-sc-cats'), { items: [...(access?.add ? [{ act: '+new', label: 'New category…' }, '-'] : []),
          ...catNames().map((c) => ({ act: c, label: c, on: s.categories.includes(c), hint: editsIn(c) ? '' : 'Not your roles\'', disabled: !editsIn(c) || (s.categories.length === 1 && s.categories[0] === c) }))],
        pick: (act) => (act === '+new' ? newCategory((name) => moveTo(s, [...s.categories, name]))
          : moveTo(s, s.categories.includes(act) ? s.categories.filter((x) => x !== act) : catNames().filter((x) => x === act || s.categories.includes(x)))) });
      } else if (on('data-sc-mode')) {
        const s = shown;
        R.actions.open(on('data-sc-mode'), { items: [{ act: 'cat', label: sameAs(s), hint: s.own ? '' : 'Now', disabled: !s.own }, { act: 'own', label: 'Its own', hint: s.own ? 'Now' : 'A level for each role', disabled: s.own }],
          pick: (act) => setOwn(s, act === 'own') });
      } else if (on('data-sc-rlv')) {
        // A role's own level for it: up to their own.
        const s = shown;
        const r = s.roles.find((x) => x.id === on('data-sc-rlv').dataset.scRlv);
        R.actions.open(on('data-sc-rlv'), { items: LEVELS().map((l, n) => ({ act: String(n), label: l, hint: n === r.level ? 'Now' : n > s.level ? 'Above your own' : '', disabled: n === r.level || n > s.level })),
          pick: (act) => setLevel(s, r, Number(act)) });
      } else if (on('data-sc-edit')) openScriptEdit(shown);
      else if (on('data-sc-copy')) openScriptEdit(shown, true);
      else if (on('data-sc-del')) {
        const s = shown;
        sure(`Delete ${s.name}?`, 'The script is removed from the library. Past jobs keep a copy of what they ran.', 'Delete', async () => {
          try {
            await confirmed(() => send(`/api/devices/scripts/${s.id}/delete`));
            panel.close();
            await loadScripts();
            changed('scripts');
            toast('Script deleted.', s.name);
          } catch (err) {
            oops(err);
          }
        });
      } else if (on('data-fl-edit')) openFlowEdit(shown);
      else if (on('data-fl-publish')) await publishFlow(shown);
      else if (on('data-fl-discard')) {
        const w = shown;
        sure(`Discard the draft of ${w.name}?`, `Its ${changes(w.draft.changes)} ${w.draft.changes === 1 ? 'is' : 'are'} lost. Computers keep running what is published.`, 'Discard', async () => {
          try {
            await send(`/api/devices/workflows/${w.id}/discard`);
            await readFlows();
            toast('Draft discarded.', w.name);
            const now = flows.find((x) => x.id === w.id);
            if (now) openFlow(now);
          } catch (err) {
            oops(err);
          }
        });
      }
      else if (on('data-fl-toggle')) {
        const w = shown;
        const turn = async () => {
          await confirmed(() => send(`/api/devices/workflows/${w.id}/on`, { on: !w.on }));
          await readFlows();
          const now = flows.find((x) => x.id === w.id);
          if (now) openFlow(now);
          toast(w.on ? 'Workflow disabled.' : 'Workflow enabled.', w.name);
        };
        if (w.on || !w.reimages) await turn();
        else sure(`Enable ${w.name}?`, 'It reimages the computers it runs on. Their disks are erased each time it starts.', 'Enable', () => turn().catch(oops));
      } else if (on('data-fl-run')) {
        runFlow(shown);
      } else if (on('data-fl-del')) {
        const w = shown;
        sure(`Delete ${w.name}?`, 'The workflow no longer runs. What it ran stays under Run history.', 'Delete', async () => {
          try {
            await send(`/api/devices/workflows/${w.id}/delete`);
            panel.close();
            await readFlows();
            toast('Workflow deleted.', w.name);
          } catch (err) {
            oops(err);
          }
        });
      }
    } catch (err) {
      oops(err);
    }
  });

  // --- Wake-on-LAN: the server, or a client on the computer's network, sends the magic packet ---
  const wakingAt = {}; // computer id -> when a wake-up went to it
  const WAKING = 3 * 60000; // State says Waking this long, unless it comes online first
  D.hooks.waking = (c) => !c.online && Date.now() - (wakingAt[c.id] || 0) < WAKING;
  const wake = async (on) => {
    try {
      const { results } = await send('/api/devices/wake', { clients: on.map((c) => c.id) });
      const sent = results.filter((r) => r.sent);
      const failed = results.filter((r) => !r.sent);
      sent.forEach((r) => { wakingAt[r.client] = Date.now(); });
      // Waking stops showing; one that still hasn't come online is said, with where to look.
      if (sent.length) {
        setTimeout(() => {
          D.draw();
          D.panelAgain();
          const asleep = sent.map((r) => D.computers().find((c) => c.id === r.client)).filter((c) => c && !c.online);
          if (asleep.length) toast(`${names(asleep)} did not wake.`, 'Check the Wake-on-LAN settings in the computer\'s panel. The BIOS must also allow wake from the network, with ErP or deep sleep disabled.', { tone: 'warn' });
        }, WAKING + 1000);
      }
      D.draw();
      D.panelAgain();
      const via = [...new Set(sent.flatMap((r) => r.via))].join(' and ');
      // One that shows Online is running: a wake-up can't turn its screen on.
      const running = on.length === 1 && on[0].online;
      if (!failed.length) toast(`Wake-on-LAN packet sent to ${names(sent)}.`, running ? `The computer is already online. Wake-on-LAN starts a computer that is asleep or shut down. It cannot turn on the display of a running computer.`
        : `Sent from ${via}. The computer shows as Online once Windows starts.`);
      else if (!sent.length) toast(failed.length === 1 ? `Could not wake ${failed[0].computer}.` : `Could not wake ${many(failed.length)}.`, failed[0].problem, { tone: 'warn' });
      else toast(`Wake-on-LAN packet sent to ${names(sent)}.`, `${names(failed)}: ${failed[0].problem}`, { tone: 'warn' });
    } catch (err) {
      oops(err);
    }
  };

  // --- A computer's side panel: what can be run on it, and its jobs ---------------------------------------------
  const seatJobs = {}; // computer id -> its jobs, once asked for
  const seatJobsWrong = {}; // computer id -> why its jobs couldn't be read
  D.hooks.seatTabs = (c) => (canJobs() && !c.server ? [['jobs', 'Run history', seatJobs[c.id] ? seatJobs[c.id].length : seatJobsWrong[c.id] ? '–' : null]] : []);
  D.hooks.seatPane = (c, tab) => {
    if (tab !== 'jobs') return null;
    const list = seatJobs[c.id];
    // Placeholder rows (the panel fills data-seat-skel) until they're read.
    return section(`Jobs <small>${list ? list.length : ''}</small>`, !list ? (seatJobsWrong[c.id] ? none(seatJobsWrong[c.id]) : '<div data-seat-skel></div>') : !list.length ? none('No jobs.')
      : `<div class="dw-list seat-list">${list.map((j) => `<div class="mrow job-row" data-job-open="${esc(j.id)}"><div class="two"><b>${esc(jobTitle(j))}</b><small>${esc(`${when(j.at)} · ${j.by}`)}</small></div>${pill(STATE[j.state] || ['offline', j.state])}</div>`).join('')}</div>`);
  };
  D.hooks.seatOpened = (c) => {
    if (!canJobs() || c.server) return;
    delete seatJobsWrong[c.id];
    get(`/api/devices/jobs?client=${encodeURIComponent(c.id)}`).then((list) => {
      seatJobs[c.id] = list;
      delete seatJobsWrong[c.id];
      D.panelAgain();
    }).catch((err) => {
      seatJobsWrong[c.id] = `Could not load jobs. ${err.message}`;
      D.panelAgain();
    });
  };

  // After the page drew: the ticks, what New adds here, the open row, and watching what's still running.
  D.hooks.drawn = () => {
    drawPicked();
    const at = D.at();
    R.newLabel($('dv-new'), addHere()?.[1] || 'plus', addHere()?.[2] || 'New');
    $('dv-new-pair').hidden = !addHere(); // nothing this person can add
    // WMI query: its box over the list, and what any computer that didn't answer said.
    $('dv-wq').hidden = at !== 'wmi';
    if (at === 'wmi') {
      drawWqOn();
      $('wq-problems').hidden = !wq.problems.length;
      $('wq-problems').innerHTML = wq.problems.map(([who, why]) => `<li><b>${esc(who)}</b>${esc(why)}</li>`).join('');
    }
    mark();
    watch();
  };
  // For printers.js and the rest: confirming who it is before a run, and opening a job in the panel.
  D.confirmed = confirmed;
  R.askConfirm = askConfirm; // send() in console.js asks with it, for changes on any page
  D.mark = mark;
  D.whenText = whenText; // a workflow's trigger in words, for the device policies that tick it (policies.js)
  D.drawPicked = drawPicked;
  D.openJob = (id) => openJob(id);
  D.run = (kind, on) => openRun(kind, on);
})();
