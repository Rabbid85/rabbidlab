// A software package's own page (#seats/installs/new, #seats/installs/<id>), in place of the Devices banner and lists, on the job page's frame (jobs.css). The installer types
// down the left; the sections for the one chosen at the right; optional settings at the end as lines you tick, each adding its section. Saved with POST /api/devices/apps
// (DeviceApps.cs, PackageScripts.cs). An MSI, EXE or script package runs command lines as SYSTEM, so those types need Edit scripts as well as Install apps.
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, has, toast, send } = R;

  const KINDS = [
    ['msi', 'Windows Installer (MSI)', 'box', 'An .msi package. Its product code is read from the file and used for detection and uninstall.'],
    ['exe', 'Executable (EXE)', 'box', 'A setup program. Choose the installer framework to fill in its silent install switches.'],
    ['script', 'PowerShell script', 'code', 'A .ps1 script that installs or configures software, with a detection rule that confirms it worked.'],
    ['winget', 'winget package', 'download', 'A package from the winget repository, by its ID. winget installs it, or updates it if it is already installed.'],
  ];
  // The sections each installer type needs, then its optional settings.
  const NEEDS = { msi: ['installer', 'command', 'detect', 'behavior', 'uninst'], exe: ['installer', 'command', 'detect', 'behavior'], script: ['installer', 'command', 'detect', 'behavior'], winget: ['installer'] };
  const MAYBE = { msi: ['steps', 'files'], exe: ['uninst', 'steps', 'files'], script: ['uninst', 'steps', 'files'], winget: [] };
  const OPT = {
    uninst: ['trash', 'Uninstall command', 'Lets you uninstall it from computers.'],
    steps: ['list', 'Pre- and post-install steps', 'Commands or PowerShell that run before or after the install, such as closing the app first.'],
    files: ['folder', 'Additional files', 'Copied to the installer\'s folder before it runs: a transform (.mst), a settings file or a license file.'],
  };
  const FRAMEWORKS = [['nsis', 'NSIS', '/S'], ['inno', 'Inno Setup', '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'], ['ishield', 'InstallShield', '/s /v"/qn"'],
    ['adobe', 'Adobe', '/sAll /rs /msi EULA_ACCEPT=YES'], ['odt', 'Office Deployment Tool', '/configure config.xml'], ['other', 'Other', '']];
  const DETECTS = [['product', 'MSI product code'], ['file', 'File'], ['registry', 'Registry key'], ['script', 'Detection script']];
  const VALUE = { product: ['Product code', '{00000000-0000-0000-0000-000000000000}'], file: ['File path', '%ProgramFiles%\\Vendor\\App\\app.exe'],
    registry: ['Registry key', 'HKLM\\SOFTWARE\\Vendor\\App'], script: ['Detection script path', '\\\\server\\share\\folder\\Test-App.ps1'] };
  const RESTARTS = [['required', 'Restart only if the installer requires it'], ['never', 'Never restart'], ['always', 'Always restart after install']];
  const CODES = { 0: 'Success', 1707: 'Success', 3010: 'Restart required', 1641: 'Restart started', 1618: 'Retry' };
  const CATEGORIES = ['Browsers', 'Developer tools', 'Admin tools', 'Utilities', 'Office', 'Media', 'Runtimes', 'Other'];
  const usualCodes = (type) => (type === 'script' ? [0] : [0, 3010, 1641]);
  const code = () => has('seats.scripts.edit'); // MSI, EXE and script packages run command lines
  const fileOf = (path) => (path || '').split('\\').pop();

  let ed = null; // the package open: { p, was, on (optional settings turned on), edit (the step open, -1 for none), own (command written by hand), adding ('file' or 'code'), read }

  // --- The package as the form keeps it ---
  const blank = () => ({ id: null, name: '', type: '', winget: '', publisher: '', about: '', category: 'Other', shows: '', version: '', path: '', framework: 'other', switches: '', command: '',
    detect: { type: '', value: '', version: '' }, timeLimit: 30, codes: [0, 3010, 1641], restart: 'required', uninstall: '', steps: [], files: [] });
  const fromApp = (a) => ({ ...blank(), id: a.id, name: a.name, type: a.type, winget: a.winget || '', publisher: a.publisher || '', about: a.about || '', category: a.category || 'Other',
    shows: a.shows || '', version: a.version || '', path: a.path || '', framework: a.framework || 'other', switches: a.switches || '', command: a.command || '',
    detect: { type: a.detect?.type || '', value: a.detect?.value || '', version: a.detect?.version || '' }, timeLimit: a.timeLimit || 30, codes: a.codes?.length ? [...a.codes] : usualCodes(a.type),
    restart: a.restart || 'required', uninstall: a.uninstall || '', steps: (a.steps || []).map((s) => ({ ...s })), files: [...(a.files || [])] });
  // An installer type chosen: its defaults, where the package has none of its own.
  const setKind = (k) => {
    const p = ed.p;
    if (p.type === k) return;
    const was = p.type;
    p.type = k;
    if (k === 'msi') Object.assign(p, { framework: 'msi', switches: p.switches || '/qn /norestart', detect: p.detect.type === 'product' ? p.detect : { type: 'product', value: ed.read?.code || '', version: '' } });
    if (k === 'exe') Object.assign(p, { framework: p.framework === 'msi' ? 'other' : p.framework, detect: ['', 'product'].includes(p.detect.type) ? { type: 'file', value: '', version: '' } : p.detect });
    if (k === 'script' && ['', 'product'].includes(p.detect.type)) p.detect = { type: 'registry', value: '', version: '' };
    if (JSON.stringify(p.codes) === JSON.stringify(usualCodes(was || 'msi'))) p.codes = usualCodes(k);
    [...ed.on].forEach((x) => { if (!MAYBE[k].includes(x)) ed.on.delete(x); });
    if (k === 'msi' && ed.read?.code && !p.uninstall) p.uninstall = `msiexec /x ${ed.read.code} /qn`;
  };
  // The command line the server builds from the installer and its switches (PackageScripts.CommandLine).
  const commandLine = (p) => {
    const more = p.switches ? ` ${p.switches}` : '';
    return p.type === 'msi' ? `msiexec /i "${fileOf(p.path)}"${more}` : p.type === 'script' ? `powershell -NoProfile -ExecutionPolicy Bypass -File "${fileOf(p.path)}"${more}` : `"${fileOf(p.path)}"${more}`;
  };

  // --- Small parts ---
  const box = (attr, v, hold = '', cls = '', more = '') => `<input class="${cls}" ${attr} value="${esc(v ?? '')}" placeholder="${esc(hold)}" autocomplete="off" spellcheck="false"${more}>`;
  const sel = (attr, v, items) => `<select ${attr}>${items.map(([x, l]) => `<option value="${esc(x)}"${x === v ? ' selected' : ''}>${esc(l)}</option>`).join('')}</select>`;
  const field = (label, inner, cls = '') => `<label class="pk-f ${cls}"><span>${label}</span>${inner}</label>`;
  const line = (attr, on, icon, name, sub, off = false) => `<button type="button" class="pk-ln${on ? ' on' : ''}" ${attr}${off ? ' disabled' : ''}>${svg(icon)}<span><b>${esc(name)}</b><small>${esc(sub)}</small></span>${svg('check', 'pk-tick')}</button>`;
  const chip = (name, small, attr, tip) => `<span class="pk-chip"><b>${esc(name)}</b>${small ? `<small>${esc(small)}</small>` : ''}<button type="button" class="pk-ib" ${attr} aria-label="${esc(tip)}" data-tip="${esc(tip)}">${svg('x')}</button></span>`;
  const part = (n, title, body, about = '', right = '') => `<section class="jb-part" data-pk-part="${esc(title)}"><div class="jb-ph"><h3>${n ? `<i>${n}</i>` : ''}${title}</h3>${right ? `<span class="pk-phr">${right}</span>` : ''}</div>`
    + `${about ? `<p class="jb-about">${about}</p>` : ''}${body}</section>`;
  const title = (k) => ({ installer: ed.p.type === 'script' ? 'Script' : ed.p.type === 'winget' ? 'Package' : 'Installer', command: ed.p.type === 'script' ? 'Script command' : 'Install command',
    detect: 'Detection rule', behavior: 'Install behavior', uninst: 'Uninstall command', steps: 'Pre- and post-install steps', files: 'Additional files' }[k]);
  const ABOUT = {
    detect: 'Checks whether it is already installed. Computers where it is detected are skipped, and an install only succeeds if it is detected afterwards.',
    behavior: 'It runs as Local System on each computer. These say how long it may run and which exit codes count as success.',
  };
  const about = (k) => (k === 'uninst' && ed.p.type === 'msi' ? 'Built from the product code.' : OPT[k] && MAYBE[ed.p.type].includes(k) ? OPT[k][2] : ABOUT[k] || '');

  // --- Each section ---
  const details = (p) => `<div class="pk-two">${field('Publisher (optional)', box('data-pk="publisher"', p.publisher, 'Cisco', '', ' maxlength="80"'))}`
    + `${field('Category', sel('data-pk="category"', p.category, CATEGORIES.map((c) => [c, c])))}</div>`
    + field('Description (optional)', box('data-pk="about"', p.about, 'What it is', '', ' maxlength="200"'))
    + field('Name in Installed apps (optional)', box('data-pk="shows"', p.shows, 'The start of its name in Windows, if different from Name', '', ' maxlength="80"'));
  const readLine = () => {
    const r = ed.read;
    if (!r || r.saved) return ''; // a saved product code was not read from the file just now
    if (r.bad) return `<p class="pk-read bad">${svg('alert')}<span>${esc(r.bad)}</span></p>`;
    if (r.busy) return `<p class="pk-read">${svg('refresh')}<span>Reading the file…</span></p>`;
    const said = [r.name, r.version, r.publisher ? `by ${r.publisher}` : ''].filter(Boolean).join(' ');
    return `<p class="pk-read">${svg('check')}<span>${esc(`Read from the file${said ? `: ${said}` : ''}${r.code ? `, product code ${r.code}` : ''}.`)}</span></p>`;
  };
  const stepRow = (s, i, n) => (ed.edit === i
    ? `<div class="pk-step editing"><div class="pk-two">${field('Runs', sel(`data-pk-sw="${i}"`, s.when, [['before', 'Before the install'], ['after', 'After the install']]))}`
      + `${field('Type', sel(`data-pk-st="${i}"`, s.type, [['command', 'Command'], ['powershell', 'PowerShell']]))}</div>`
      + (s.type === 'powershell' ? field('PowerShell', `<textarea class="mono" data-pk-sv="${i}" rows="4" spellcheck="false" placeholder="Stop-Process -Name App -ErrorAction SilentlyContinue">${esc(s.text)}</textarea>`)
        : field('Command line', box(`data-pk-sv="${i}"`, s.text, 'taskkill /im app.exe /f', 'mono')))
      + `<div class="pk-sacts"><button type="button" data-pk-sx="${i}">Remove</button><button type="button" class="primary" data-pk-sdone${s.text.trim() ? '' : ' disabled'}>Done</button></div></div>`
    : `<div class="pk-step"><span class="pk-n">${n}</span>${svg(s.type === 'powershell' ? 'code' : 'list')}<span class="pk-st"><b>${esc(`${s.when === 'before' ? 'Pre-install' : 'Post-install'}: ${s.type === 'powershell' ? 'PowerShell' : 'Command'}`)}</b><code>${esc(s.text)}</code></span>`
      + `<button type="button" class="pk-ib" data-pk-sedit="${i}" aria-label="Edit the step" data-tip="Edit">${svg('edit')}</button><button type="button" class="pk-ib" data-pk-sx="${i}" aria-label="Remove the step" data-tip="Remove">${svg('trash')}</button></div>`);
  const steps = () => {
    let n = 0;
    const side = (w) => ed.p.steps.map((s, i) => [s, i]).filter(([s]) => s.when === w).map(([s, i]) => stepRow(s, i, ++n)).join('');
    return `<div class="pk-steps">${side('before')}<div class="pk-step inst"><span class="pk-n">${++n}</span>${svg('box')}<span class="pk-st"><b>Install</b><code>${esc(`Runs the ${title('command').toLowerCase()}`)}</code></span></div>${side('after')}</div>`;
  };
  const adding = (what) => (ed.adding !== what ? `<button type="button" class="jb-add" data-pk-add="${what}">${svg('plus')}${what === 'file' ? 'Add a file' : 'Add a code'}</button>`
    : `<span class="pk-adding">${what === 'file' ? box('data-pk-new', '', '\\\\server\\share\\folder\\settings.ini', 'mono', ' maxlength="260" aria-label="File path"') : box('data-pk-new', '', '1707', '', ' inputmode="numeric" maxlength="11" aria-label="Exit code"')}`
      + `<button type="button" class="primary" data-pk-put="${what}">Add</button><button type="button" data-pk-add="">Cancel</button></span>`);
  const bodyOf = (k) => {
    const p = ed.p;
    if (k === 'installer') {
      if (p.type === 'winget') return `<div class="pk-two">${field('Name', box('data-pk="name"', p.name, 'OBS Studio', '', ' maxlength="80"'))}${field('winget ID', box('data-pk="winget"', p.winget, 'OBSProject.OBSStudio', 'mono', ' maxlength="128"'))}</div>`
        + `<p class="pk-note">To find an ID, run winget search with the app's name. Packages that install for a single user cannot be installed this way.</p>${details(p)}`;
      return `<div class="pk-two">${field('Name', box('data-pk="name"', p.name, 'Cisco Webex', '', ' maxlength="80"'))}${field('Version (optional)', box('data-pk="version"', p.version, 'Read from the file', '', ' maxlength="40"'))}</div>`
        + field(p.type === 'script' ? 'Script path' : 'Installer path', box('data-pk="path"', p.path, `\\\\server\\share\\folder\\${p.type === 'script' ? 'Install-App.ps1' : `setup.${p.type}`}`, 'mono', ' maxlength="260"'))
        + readLine() + `<p class="pk-note">Each computer copies it from the share as its computer account, so Domain Computers need read access to the share and the folder.</p>${details(p)}`;
    }
    if (k === 'command') {
      return (p.type === 'script' ? field('Script arguments (optional)', box('data-pk="switches"', p.switches, 'None', 'mono', ' maxlength="1000"'))
        : p.type === 'msi' ? field('Silent install switches', box('data-pk="switches"', p.switches, '/qn /norestart', 'mono', ' maxlength="1000"'))
          : `<div class="pk-two">${field('Installer framework', sel('data-pk="framework"', p.framework, FRAMEWORKS.map(([x, l]) => [x, l])))}${field('Silent install switches', box('data-pk="switches"', p.switches, '/S', 'mono', ' maxlength="1000"'))}</div>`)
        + field('Command line', ed.own ? `<textarea class="mono" data-pk="command" rows="3" spellcheck="false" maxlength="2000">${esc(p.command)}</textarea>` : `<pre class="pk-pre" data-pk-cmd>${esc(p.path ? commandLine(p) : 'Enter the path first.')}</pre>`)
        + line('data-pk-own', ed.own, 'edit', 'Custom command line', ed.own ? 'Edited by hand. It runs in the folder the installer is copied to.' : 'Built from the path and switches. Tick to edit it yourself.');
    }
    if (k === 'detect') {
      const [label, hold] = VALUE[p.detect.type] || ['Value', ''];
      const types = DETECTS.filter(([x]) => x !== 'product' || p.type === 'msi');
      return `<div class="pk-two">${field('Rule type', sel('data-pk="dtype"', p.detect.type, [...(p.detect.type ? [] : [['', 'Choose a rule']]), ...types]))}`
        + `${p.detect.type ? field(label, box('data-pk="dvalue"', p.detect.value, hold, 'mono', ' maxlength="260"')) : ''}</div>`
        + (p.detect.type === 'file' ? field('Minimum version (optional)', box('data-pk="dversion"', p.detect.version, '24.8', '', ' maxlength="40"'), 'half') : '')
        + (p.detect.type === 'script' ? '<p class="pk-note">It is detected when the script exits with 0 and writes something.</p>' : '');
    }
    if (k === 'behavior') {
      return `<div class="pk-two">${field('Time limit (minutes)', box('data-pk="timeLimit"', String(p.timeLimit), '30', '', ' inputmode="numeric" maxlength="3"'))}${field('Restart behavior', sel('data-pk="restart"', p.restart, RESTARTS))}</div>`
        + `<p class="pk-sub">Success codes</p><div class="pk-chips">${p.codes.map((c, i) => chip(String(c), CODES[c] || 'Success', `data-pk-cx="${i}"`, 'Remove the code')).join('')}${adding('code')}</div>`;
    }
    if (k === 'uninst') return field('Command line', box('data-pk="uninstall"', p.uninstall, p.type === 'msi' ? 'msiexec /x {product code} /qn' : '"C:\\Program Files\\App\\uninstall.exe" /S', 'mono', ' maxlength="2000"'));
    if (k === 'steps') return steps();
    if (k === 'files') return `<div class="pk-chips">${p.files.map((f, i) => chip(fileOf(f), f, `data-pk-fx="${i}"`, 'Remove the file')).join('')}${adding('file')}</div>`;
    return '';
  };

  // --- The page ---
  const shown = () => (ed.p.type ? [...NEEDS[ed.p.type], ...MAYBE[ed.p.type].filter((k) => ed.on.has(k))] : []);
  const kindLine = ([k, name, icon, say]) => {
    const off = k !== 'winget' && !code();
    return `<button type="button" class="pk-kind${ed.p.type === k ? ' on' : ''}" data-pk-kind="${k}"${off ? ' disabled' : ''}>${svg(icon)}<span><b>${esc(name)}</b><small>${esc(off ? 'Needs the Edit scripts permission, because it runs command lines.' : say)}</small></span>${svg('check', 'pk-tick')}</button>`;
  };
  const column = () => {
    const p = ed.p;
    if (!p.type) return `<div class="pk-pick">${svg('box')}<p>Choose the installer type. Only the settings for that type are shown.</p></div>`;
    const parts = shown().map((k, i) => part(i + 1, title(k), bodyOf(k), about(k), `${k === 'steps' ? `<button type="button" class="jb-add" data-pk-sadd>${svg('plus')}Add a step</button>` : ''}`
      + `${MAYBE[p.type].includes(k) ? `<button type="button" class="pk-ib" data-pk-off="${k}" aria-label="Remove" data-tip="Remove">${svg('x')}</button>` : ''}`)).join('');
    return parts + (MAYBE[p.type].length ? part(0, 'Optional settings', MAYBE[p.type].map((k) => line(`data-pk-on="${k}"`, ed.on.has(k), OPT[k][0], OPT[k][1], OPT[k][2])).join(''), 'Tick the ones this package needs. Each adds its section above.') : '');
  };
  const draw = () => {
    $('pk-edit').innerHTML = `<header class="jb-ehead"><div class="jb-etitle"><button type="button" class="jb-back" data-pk-leave>${svg('back')}Software</button><h1>${esc(ed.was ? `Edit ${ed.was}` : 'New software')}</h1></div>`
      + '<div class="jb-ebtns"><button type="button" data-pk-leave>Cancel</button><button type="button" class="primary" data-pk-save>Save</button></div></header>'
      + '<p class="hint problem" id="pk-problem" role="alert" hidden></p>'
      + `<div class="pk-page"><nav class="pk-menu" aria-label="Installer type"><p class="pk-mh">Installer type</p>${KINDS.map(kindLine).join('')}</nav><div class="pk-col" id="pk-col">${column()}</div></div>`;
  };
  const redraw = () => { const menu = $('pk-edit').querySelector('.pk-menu'); if (menu) menu.innerHTML = `<p class="pk-mh">Installer type</p>${KINDS.map(kindLine).join('')}`; $('pk-col').innerHTML = column(); };
  const seePart = (k) => setTimeout(() => $('pk-edit').querySelector(`[data-pk-part="${title(k)}"]`)?.scrollIntoView({ block: 'center', behavior: 'smooth' }), 60);
  const problem = (text) => { R.say('pk-problem', text); if (text) $('pk-problem').scrollIntoView({ block: 'center', behavior: 'smooth' }); };

  // An installer path entered: the server reads the file for its name, version, publisher and, for an MSI, its product code.
  const readFile = async () => {
    const p = ed.p;
    const path = p.path.trim();
    if (!path || !['msi', 'exe'].includes(p.type) || !code()) return;
    ed.read = { busy: true };
    redraw();
    try {
      const r = await send('/api/devices/apps/read', { path });
      if (!ed || ed.p.path.trim() !== path) return;
      ed.read = { name: r.name, version: r.version, publisher: r.publisher, code: r.productCode };
      if (!p.name) p.name = r.name || '';
      if (!p.version) p.version = r.version || '';
      if (!p.publisher) p.publisher = r.publisher || '';
      if (p.type === 'msi' && r.productCode) {
        if (p.detect.type === 'product') p.detect.value = r.productCode;
        if (!p.uninstall || /^msiexec \/x \{/i.test(p.uninstall)) p.uninstall = `msiexec /x ${r.productCode} /qn`;
      }
    } catch (e) {
      if (!ed || ed.p.path.trim() !== path) return;
      ed.read = { bad: `Could not read the file: ${e.message}` };
    }
    redraw();
  };

  // What is typed goes straight into the package; a drop-down change draws the column again.
  const typed = (t) => {
    const p = ed.p;
    const k = t.dataset.pk;
    const v = t.value;
    if (['name', 'winget', 'publisher', 'about', 'shows', 'version', 'path', 'switches', 'command', 'uninstall', 'category', 'restart'].includes(k)) p[k] = v;
    if (k === 'framework') { p.framework = v; p.switches = (FRAMEWORKS.find(([x]) => x === v) || [])[2] || p.switches; }
    if (k === 'timeLimit') p.timeLimit = Number(v) || p.timeLimit;
    if (k === 'dtype') p.detect = { type: v, value: v === 'product' ? ed.read?.code || '' : '', version: '' };
    if (k === 'dvalue') {
      p.detect.value = v;
      // A product code typed in gives the MSI's uninstall command, unless one of its own was written.
      if (p.detect.type === 'product' && (!p.uninstall || /^msiexec \/x \{/i.test(p.uninstall))) {
        p.uninstall = v.trim() ? `msiexec /x ${v.trim()} /qn` : '';
        const u = $('pk-edit').querySelector('[data-pk="uninstall"]');
        if (u) u.value = p.uninstall;
      }
    }
    if (k === 'dversion') p.detect.version = v;
    if (t.dataset.pkSw) p.steps[Number(t.dataset.pkSw)].when = v;
    if (t.dataset.pkSt) p.steps[Number(t.dataset.pkSt)].type = v;
    if (t.dataset.pkSv) { p.steps[Number(t.dataset.pkSv)].text = v; const done = $('pk-edit').querySelector('[data-pk-sdone]'); if (done) done.disabled = !v.trim(); }
    const pre = $('pk-edit').querySelector('[data-pk-cmd]');
    if (pre && (k === 'path' || k === 'switches')) pre.textContent = p.path ? commandLine(p) : 'Enter the path first.';
  };
  // One step open at a time: opening another closes the open one, and a new step left empty goes. Returns the index that went, or -1.
  const closeStep = () => { const i = ed.edit; ed.edit = -1; if (i >= 0 && !ed.p.steps[i].text.trim()) { ed.p.steps.splice(i, 1); return i; } return -1; };
  const turn = (k, on) => {
    if (on) ed.on.add(k); else ed.on.delete(k);
    if (on && k === 'steps' && !ed.p.steps.length) { ed.p.steps.push({ when: 'before', type: 'command', text: '' }); ed.edit = 0; }
    if (on && k === 'uninst' && !ed.p.uninstall && ed.read?.code) ed.p.uninstall = `msiexec /x ${ed.read.code} /qn`;
  };
  const put = (what) => {
    const v = ($('pk-edit').querySelector('[data-pk-new]')?.value || '').trim();
    if (what === 'file') {
      if (!/^\\\\[^\\]+\\[^\\]+\\.+/.test(v)) { problem('Enter the file as a path on a file share, such as \\\\server\\share\\folder\\settings.ini.'); return; }
      if (!ed.p.files.some((f) => f.toLowerCase() === v.toLowerCase())) ed.p.files.push(v);
    } else {
      if (!/^-?\d{1,10}$/.test(v)) { problem('Enter the exit code as a number, such as 1707.'); return; }
      if (!ed.p.codes.includes(Number(v))) ed.p.codes.push(Number(v));
    }
    problem('');
    ed.adding = '';
    redraw();
  };

  // What Save sends: only what the installer type has, and the optional settings that are turned on.
  const body = () => {
    const p = ed.p;
    const base = { id: p.id, name: p.name.trim(), type: p.type, publisher: p.publisher, about: p.about, category: p.category, shows: p.shows };
    if (p.type === 'winget') return { ...base, winget: p.winget.trim() };
    return { ...base, version: p.version, path: p.path.trim(), framework: p.framework, switches: p.switches, command: ed.own ? p.command : '',
      detect: p.detect.type ? { type: p.detect.type, value: p.detect.value.trim(), version: p.detect.version.trim() } : null, timeLimit: p.timeLimit, codes: p.codes, restart: p.restart,
      uninstall: p.type === 'msi' || ed.on.has('uninst') ? p.uninstall : '', steps: ed.on.has('steps') ? p.steps.filter((s) => s.text.trim()) : [], files: ed.on.has('files') ? p.files : [] };
  };
  const save = async (button) => {
    if (!ed.p.type) { problem('Choose the installer type first.'); return; }
    closeStep();
    problem('');
    R.doing(button, 'Saving');
    try {
      const made = await D.confirmed(() => send('/api/devices/apps', body()));
      const fresh = !ed.was;
      const name = ed.p.name.trim();
      ed = null;
      await D.loadApps();
      location.hash = '#seats/installs';
      D.draw();
      D.showApp(made.id);
      toast(fresh ? 'Package added.' : 'Package saved.', name);
    } catch (e) {
      if (!e.cancelled) problem(e.message);
      redraw();
    }
    R.doing(button);
  };

  $('pk-edit').addEventListener('click', (e) => {
    if (!ed) return;
    const on = (s) => e.target.closest(s);
    const n = (s, k) => Number(on(s).dataset[k]);
    if (on('[data-pk-leave]')) { ed = null; location.hash = '#seats/installs'; return; }
    if (on('[data-pk-save]')) { save(on('[data-pk-save]')); return; }
    if (on('[data-pk-kind]:not(:disabled)')) { setKind(on('[data-pk-kind]').dataset.pkKind); redraw(); return; }
    if (on('[data-pk-on]')) { const k = on('[data-pk-on]').dataset.pkOn; turn(k, !ed.on.has(k)); redraw(); if (ed.on.has(k)) seePart(k); return; }
    if (on('[data-pk-off]')) { turn(on('[data-pk-off]').dataset.pkOff, false); redraw(); return; }
    if (on('[data-pk-own]')) { ed.own = !ed.own; if (ed.own && !ed.p.command) ed.p.command = commandLine(ed.p); redraw(); if (ed.own) $('pk-edit').querySelector('[data-pk="command"]')?.focus(); return; }
    if (on('[data-pk-add]')) { ed.adding = on('[data-pk-add]').dataset.pkAdd; redraw(); $('pk-edit').querySelector('[data-pk-new]')?.focus(); return; }
    if (on('[data-pk-put]')) { put(on('[data-pk-put]').dataset.pkPut); return; }
    if (on('[data-pk-fx]')) { ed.p.files.splice(n('[data-pk-fx]', 'pkFx'), 1); redraw(); return; }
    if (on('[data-pk-cx]')) { ed.p.codes.splice(n('[data-pk-cx]', 'pkCx'), 1); redraw(); return; }
    if (on('[data-pk-sadd]')) { closeStep(); ed.p.steps.push({ when: 'after', type: 'command', text: '' }); ed.edit = ed.p.steps.length - 1; redraw(); $('pk-edit').querySelector(`[data-pk-sv="${ed.edit}"]`)?.focus(); return; }
    if (on('[data-pk-sedit]')) { let i = n('[data-pk-sedit]', 'pkSedit'); const gone = closeStep(); if (gone >= 0 && gone < i) i -= 1; ed.edit = i; redraw(); return; }
    if (on('[data-pk-sx]')) { const i = n('[data-pk-sx]', 'pkSx'); ed.p.steps.splice(i, 1); ed.edit = ed.edit === i ? -1 : ed.edit > i ? ed.edit - 1 : ed.edit; redraw(); return; }
    if (on('[data-pk-sdone]:not(:disabled)')) { ed.edit = -1; redraw(); }
  });
  const FIELDS = '[data-pk], [data-pk-sw], [data-pk-st], [data-pk-sv]';
  $('pk-edit').addEventListener('input', (e) => { if (ed && e.target.matches(FIELDS)) typed(e.target); });
  $('pk-edit').addEventListener('change', (e) => {
    if (!ed || !e.target.matches(FIELDS)) return;
    typed(e.target);
    if (e.target.tagName === 'SELECT') redraw();
    else if (e.target.dataset.pk === 'path') readFile();
  });
  $('pk-edit').addEventListener('keydown', (e) => {
    if (ed && e.key === 'Enter' && e.target.matches('[data-pk-new]')) { e.preventDefault(); put(ed.adding); }
  });

  // #seats/installs/new or #seats/installs/<id> opens the page; anything else puts the banner and lists back.
  const open = async (id) => {
    if (!has('seats.installs')) { location.hash = '#seats'; return; }
    // The list is read again when the package is not in it yet: added by someone else, or since the list was read.
    const want = id === 'new' ? null : decodeURIComponent(id);
    if (!D.apps().length || (want && !D.app(want))) {
      try { await D.loadApps(); } catch (e) { R.oops(e); return; }
    }
    const a = want ? D.app(want) : null;
    if (id !== 'new' && (!a || a.builtIn)) {
      toast(a ? 'Built-in apps cannot be edited.' : 'That package no longer exists.', '', { tone: 'warn' });
      location.hash = '#seats/installs';
      return;
    }
    const p = a ? fromApp(a) : blank();
    const on = new Set();
    if (p.steps.length) on.add('steps');
    if (p.files.length) on.add('files');
    if (p.uninstall && MAYBE[p.type]?.includes('uninst')) on.add('uninst');
    ed = { p, was: a?.name || '', on, edit: -1, own: !!p.command, adding: '', read: p.type === 'msi' && p.detect.type === 'product' && p.detect.value ? { code: p.detect.value, saved: true } : null };
    $('page-seats').classList.add('pk-open');
    $('pk-edit').hidden = false;
    draw();
    window.scrollTo(0, 0);
  };
  const close = () => {
    ed = null;
    $('pk-edit').hidden = true;
    $('pk-edit').innerHTML = '';
    if (!$('page-seats').querySelector('.pk-edit:not([hidden])')) $('page-seats').classList.remove('pk-open');
  };
  document.addEventListener('rabbidlab:show', (e) => {
    const [page, , rest] = e.detail;
    if (page === 'seats' && rest?.[0] === 'installs' && rest[1]) open(rest[1]);
    else if (!$('pk-edit').hidden) close();
  });
})();
