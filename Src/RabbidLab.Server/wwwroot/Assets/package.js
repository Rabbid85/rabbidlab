(() => {
  const R = window.RabbidLab;
  const devices = R.devices;
  const { $, esc, svg, has, toast, send, formPart, options, software: LABELS } = R;

  const TYPES = [
    { id: 'msi', icon: 'box', about: 'An .msi package. Its product code is read from the file and used for detection and uninstall.' },
    { id: 'exe', icon: 'box', about: 'A setup program. Choose the installer framework to fill in its silent install switches.' },
    { id: 'script', icon: 'code', about: 'A .ps1 script that installs or configures software, with a detection rule that confirms it worked.' },
    { id: 'winget', icon: 'download', about: 'A package from the winget repository, by its ID. winget installs it, or updates it if it is already installed.' },
  ];

  const REQUIRED = {
    msi: ['installer', 'command', 'detect', 'behavior', 'uninstall'],
    exe: ['installer', 'command', 'detect', 'behavior'],
    script: ['installer', 'command', 'detect', 'behavior'],
    winget: ['installer'],
  };

  const OPTIONAL = {
    msi: ['steps', 'files'],
    exe: ['uninstall', 'steps', 'files'],
    script: ['uninstall', 'steps', 'files'],
    winget: [],
  };

  const OPTION_LINES = {
    uninstall: { icon: 'trash', about: 'Lets you uninstall it from computers.' },
    steps: { icon: 'list', about: 'Commands or PowerShell that run before or after the install, such as closing the app first.' },
    files: { icon: 'folder', about: 'Copied to the installer\'s folder before it runs: a transform (.mst), a settings file or a license file.' },
  };

  const FRAMEWORKS = [
    { id: 'nsis', name: 'NSIS', switches: '/S' },
    { id: 'inno', name: 'Inno Setup', switches: '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' },
    { id: 'ishield', name: 'InstallShield', switches: '/s /v"/qn"' },
    { id: 'adobe', name: 'Adobe', switches: '/sAll /rs /msi EULA_ACCEPT=YES' },
    { id: 'odt', name: 'Office Deployment Tool', switches: '/configure config.xml' },
    { id: 'other', name: 'Other', switches: '' },
  ];

  const RULE_VALUES = {
    product: { label: 'Product code', example: '{00000000-0000-0000-0000-000000000000}' },
    file: { label: 'File path', example: '%ProgramFiles%\\Vendor\\App\\app.exe' },
    registry: { label: 'Registry key', example: 'HKLM\\SOFTWARE\\Vendor\\App' },
    script: { label: 'Detection script path', example: '\\\\server\\share\\folder\\Test-App.ps1' },
  };

  const EXIT_CODES = { 0: 'Success', 1707: 'Success', 3010: 'Restart required', 1641: 'Restart started', 1618: 'Retry' };
  const MSI_SWITCHES = '/qn /norestart';

  let editor = null;

  const canRunCommands = () => has('seats.scripts.edit');
  const fileName = (path) => path.split('\\').pop();
  const usualExitCodes = (type) => (type === 'script' ? [0] : [0, 3010, 1641]);
  const find = (selector) => $('pk-edit').querySelector(selector);

  function msiUninstall(productCode) {
    return `msiexec /x ${productCode} /qn`;
  }

  function hasBuiltUninstall(software) {
    return !software.uninstall || /^msiexec \/x \{/i.test(software.uninstall);
  }

  function emptyRule(type = '', value = '') {
    return { type, value, version: '' };
  }

  function emptyStep(when) {
    return { when, type: 'command', text: '' };
  }

  function emptySoftware() {
    return {
      id: null,
      name: '',
      type: '',
      winget: '',
      publisher: '',
      about: '',
      category: 'Other',
      shows: '',
      version: '',
      path: '',
      framework: 'other',
      switches: '',
      command: '',
      detect: emptyRule(),
      timeLimit: 30,
      codes: usualExitCodes('msi'),
      restart: 'required',
      uninstall: '',
      steps: [],
      files: [],
    };
  }

  // server sends null for blanks
  function withoutNulls(values) {
    return Object.fromEntries(Object.entries(values || {}).filter(([, value]) => value != null));
  }

  function copyForEditing(app) {
    const software = { ...emptySoftware(), ...withoutNulls(app) };

    software.detect = { ...emptyRule(), ...withoutNulls(app.detect) };
    software.codes = [...software.codes];
    software.files = [...software.files];
    software.steps = software.steps.map((step) => ({ ...step }));

    if (software.type !== 'exe') {
      software.framework = 'other';
    }

    return software;
  }

  // has to match PackageScripts.CommandLine or the preview lies
  function commandLine(software) {
    const file = `"${fileName(software.path)}"`;
    const switches = software.switches ? ` ${software.switches}` : '';

    if (software.type === 'msi') {
      return `msiexec /i ${file}${switches}`;
    }
    if (software.type === 'script') {
      return `powershell -NoProfile -ExecutionPolicy Bypass -File ${file}${switches}`;
    }
    return `${file}${switches}`;
  }

  function commandPreview() {
    return editor.software.path ? commandLine(editor.software) : 'Enter the path first.';
  }

  function changeType(type) {
    const { software, options: ticked } = editor;
    const before = software.type;
    if (before === type) {
      return;
    }

    // msiexec chokes on EXE switches, so every type keeps its own
    editor.commands[before] = { switches: software.switches, command: software.command, customCommand: editor.customCommand };
    const command = editor.commands[type] || { switches: type === 'msi' ? MSI_SWITCHES : '', command: '', customCommand: false };
    software.switches = command.switches;
    software.command = command.command;
    editor.customCommand = command.customCommand;

    if (String(software.codes) === String(usualExitCodes(before))) {
      software.codes = usualExitCodes(type);
    }

    software.type = type;
    software.detect = ruleFor(type);
    OPTIONAL[before]?.filter((option) => !OPTIONAL[type].includes(option)).forEach((option) => ticked.delete(option));

    if (type === 'msi' && editor.file?.productCode && !software.uninstall) {
      software.uninstall = msiUninstall(editor.file.productCode);
    }
  }

  function ruleFor(type) {
    const rule = editor.software.detect;
    const isMsiRule = rule.type === '' || rule.type === 'product';

    if (type === 'msi') {
      return rule.type === 'product' ? rule : emptyRule('product', editor.file?.productCode);
    }
    if (type === 'exe' && isMsiRule) {
      return emptyRule('file');
    }
    if (type === 'script' && isMsiRule) {
      return emptyRule('registry');
    }
    return rule;
  }

  function sectionTitle(section) {
    const { type } = editor.software;
    const installer = { script: 'Script', winget: 'Package' };

    return {
      installer: installer[type] || 'Installer',
      command: type === 'script' ? 'Script command' : 'Install command',
      detect: 'Detection rule',
      behavior: 'Install behavior',
      uninstall: 'Uninstall command',
      steps: 'Pre- and post-install steps',
      files: 'Additional files',
    }[section];
  }

  function sectionAbout(section) {
    if (section === 'uninstall' && editor.software.type === 'msi') {
      return 'Built from the product code.';
    }

    const about = {
      detect: 'Checks whether it is already installed. Computers where it is detected are skipped, and an install only succeeds if it is detected afterwards.',
      behavior: 'It runs as Local System on each computer. These say how long it may run and which exit codes count as success.',
    };
    return about[section] || OPTION_LINES[section]?.about || '';
  }

  function visibleSections() {
    const { type } = editor.software;
    if (!type) {
      return [];
    }
    return [...REQUIRED[type], ...OPTIONAL[type].filter((option) => editor.options.has(option))];
  }

  function field(label, control, className = '') {
    return `
      <label class="pk-f ${className}">
        <span>${label}</span>
        ${control}
      </label>`;
  }

  function pair(first, second) {
    return `<div class="pk-two">${first}${second}</div>`;
  }

  function textBox(name, placeholder, maxLength, className = '') {
    return `
      <input class="${className}" data-pk="${name}" value="${esc(editor.software[name])}" placeholder="${esc(placeholder)}"
        maxlength="${maxLength}" autocomplete="off" spellcheck="false">`;
  }

  function ruleBox(name, placeholder, maxLength, className = '') {
    return `
      <input class="${className}" data-pk-rule="${name}" value="${esc(editor.software.detect[name])}" placeholder="${esc(placeholder)}"
        maxlength="${maxLength}" autocomplete="off" spellcheck="false">`;
  }

  function tickLine(action, option, ticked, icon, name, about) {
    return `
      <button type="button" class="pk-ln${ticked ? ' on' : ''}" data-pk-do="${action}" data-option="${option}">
        ${svg(icon)}
        <span>
          <b>${esc(name)}</b>
          <small>${esc(about)}</small>
        </span>
        ${svg('check', 'pk-tick')}
      </button>`;
  }

  function iconButton(action, index, icon, hint, label = hint) {
    return `
      <button type="button" class="pk-ib" data-pk-do="${action}" data-index="${index}" aria-label="${label}" data-tip="${hint}">
        ${svg(icon)}
      </button>`;
  }

  function chip(name, detail, action, index, hint) {
    return `
      <span class="pk-chip">
        <b>${esc(name)}</b>
        <small>${esc(detail)}</small>
        ${iconButton(action, index, 'x', hint)}
      </span>`;
  }

  function detailFields() {
    const categories = LABELS.categories.map((category) => [category, category]);

    return pair(
      field('Publisher (optional)', textBox('publisher', 'Cisco', 80)),
      field('Category', `<select data-pk="category">${options(categories, editor.software.category)}</select>`),
    )
      + field('Description (optional)', textBox('about', 'What it is', 200))
      + field('Name in Installed apps (optional)', textBox('shows', 'The start of its name in Windows, if different from Name', 80));
  }

  function fileLine() {
    const { file } = editor;
    if (!file || file.fromSaved) {
      return '';
    }
    if (file.problem) {
      return `<p class="pk-read bad">${svg('alert')}<span>${esc(file.problem)}</span></p>`;
    }
    if (file.reading) {
      return `<p class="pk-read">${svg('refresh')}<span>Reading the file…</span></p>`;
    }

    const found = [file.name, file.version, file.publisher && `by ${file.publisher}`].filter(Boolean).join(' ');
    const name = found ? `: ${found}` : '';
    const productCode = file.productCode ? `, product code ${file.productCode}` : '';
    return `<p class="pk-read">${svg('check')}<span>${esc(`Read from the file${name}${productCode}.`)}</span></p>`;
  }

  function wingetSection() {
    return pair(
      field('Name', textBox('name', 'OBS Studio', 80)),
      field('winget ID', textBox('winget', 'OBSProject.OBSStudio', 128, 'mono')),
    )
      + '<p class="pk-note">To find an ID, run winget search with the app\'s name. Packages that install for a single user cannot be installed this way.</p>'
      + detailFields();
  }

  function installerSection() {
    const { type } = editor.software;
    if (type === 'winget') {
      return wingetSection();
    }

    const label = type === 'script' ? 'Script path' : 'Installer path';
    const line = fileLine();
    const file = type === 'script' ? 'Install-App.ps1' : `setup.${type}`;

    return pair(
      field('Name', textBox('name', 'Cisco Webex', 80)),
      field('Version (optional)', textBox('version', 'Read from the file', 40)),
    )
      + field(label, textBox('path', `\\\\server\\share\\folder\\${file}`, 260, 'mono'))
      + `<div data-pk-file${line ? '' : ' hidden'}>${line}</div>`
      + '<p class="pk-note">Each computer copies it from the share as its computer account, so Domain Computers need read access to the share and the folder.</p>'
      + detailFields();
  }

  function switchesFields() {
    const { type, framework } = editor.software;
    if (type === 'script') {
      return field('Script arguments (optional)', textBox('switches', 'None', 1000, 'mono'));
    }
    if (type === 'msi') {
      return field('Silent install switches', textBox('switches', MSI_SWITCHES, 1000, 'mono'));
    }

    const names = FRAMEWORKS.map(({ id, name }) => [id, name]);
    return pair(
      field('Installer framework', `<select data-pk="framework">${options(names, framework)}</select>`),
      field('Silent install switches', textBox('switches', '/S', 1000, 'mono')),
    );
  }

  function commandSection() {
    const { software, customCommand } = editor;
    const command = customCommand
      ? `<textarea class="mono" data-pk="command" rows="3" spellcheck="false" maxlength="2000">${esc(software.command)}</textarea>`
      : `<pre class="pk-pre" data-pk-command>${esc(commandPreview())}</pre>`;
    const about = customCommand
      ? 'Edited by hand. It runs in the folder the installer is copied to.'
      : 'Built from the path and switches. Tick to edit it yourself.';

    return switchesFields()
      + field('Command line', command)
      + tickLine('toggleCustomCommand', '', customCommand, 'edit', 'Custom command line', about);
  }

  function detectSection() {
    const { type, detect } = editor.software;
    const types = Object.entries(LABELS.detections).filter(([rule]) => rule !== 'product' || type === 'msi');
    if (!detect.type) {
      types.unshift(['', 'Choose a rule']);
    }

    const value = RULE_VALUES[detect.type];
    let html = pair(
      field('Rule type', `<select data-pk-rule="type">${options(types, detect.type)}</select>`),
      value ? field(value.label, ruleBox('value', value.example, 260, 'mono')) : '',
    );

    if (detect.type === 'file') {
      html += field('Minimum version (optional)', ruleBox('version', '24.8', 40), 'half');
    }
    if (detect.type === 'script') {
      html += '<p class="pk-note">It is detected when the script exits with 0 and writes something.</p>';
    }
    return html;
  }

  function behaviorSection() {
    const { codes, restart, timeLimit } = editor.software;
    const chips = codes.map((code, index) => chip(code, EXIT_CODES[code] || 'Success', 'removeCode', index, 'Remove the code'));

    return pair(
      field('Time limit (minutes)', `<input data-pk="timeLimit" value="${timeLimit}" placeholder="30" inputmode="numeric" maxlength="3" autocomplete="off">`),
      field('Restart behavior', `<select data-pk="restart">${options(Object.entries(LABELS.restarts), restart)}</select>`),
    )
      + '<p class="pk-sub">Success codes</p>'
      + `<div class="pk-chips">${chips.join('')}${addCode()}</div>`;
  }

  function uninstallSection() {
    const example = editor.software.type === 'msi' ? 'msiexec /x {product code} /qn' : '"C:\\Program Files\\App\\uninstall.exe" /S';
    return field('Command line', textBox('uninstall', example, 2000, 'mono'));
  }

  function filesSection() {
    const chips = editor.software.files.map((path, index) => chip(fileName(path), path, 'removeFile', index, 'Remove the file'));
    return `<div class="pk-chips">${chips.join('')}${addFile()}</div>`;
  }

  function addCode() {
    const input = '<input data-pk-new placeholder="1707" inputmode="numeric" maxlength="11" autocomplete="off" aria-label="Exit code">';
    return addBox('code', 'Add a code', input);
  }

  function addFile() {
    const example = '\\\\server\\share\\folder\\settings.ini';
    const input = `<input class="mono" data-pk-new placeholder="${example}" maxlength="260" autocomplete="off" spellcheck="false" aria-label="File path">`;
    return addBox('file', 'Add a file', input);
  }

  function addBox(kind, label, input) {
    if (editor.adding !== kind) {
      return `<button type="button" class="jb-add" data-pk-do="startAdding" data-option="${kind}">${svg('plus')}${label}</button>`;
    }

    return `
      <span class="pk-adding">
        ${input}
        <button type="button" class="primary" data-pk-do="add">Add</button>
        <button type="button" data-pk-do="cancelAdding">Cancel</button>
      </span>`;
  }

  function stepsSection() {
    const { steps } = editor.software;
    const before = steps.filter((step) => step.when === 'before');
    const after = steps.filter((step) => step.when === 'after');
    const row = (step, number) => stepRow(step, steps.indexOf(step), number);

    return `
      <div class="pk-steps">
        ${before.map((step, index) => row(step, index + 1)).join('')}
        <div class="pk-step inst">
          <span class="pk-n">${before.length + 1}</span>
          ${svg('box')}
          <span class="pk-st">
            <b>Install</b>
            <code>Runs the ${sectionTitle('command').toLowerCase()}</code>
          </span>
        </div>
        ${after.map((step, index) => row(step, before.length + index + 2)).join('')}
      </div>`;
  }

  function stepRow(step, index, number) {
    if (editor.openStep === index) {
      return openStepRow(step, index);
    }

    const isPowerShell = step.type === 'powershell';
    const when = step.when === 'before' ? 'Pre-install' : 'Post-install';

    return `
      <div class="pk-step">
        <span class="pk-n">${number}</span>
        ${svg(isPowerShell ? 'code' : 'list')}
        <span class="pk-st">
          <b>${when}: ${isPowerShell ? 'PowerShell' : 'Command'}</b>
          <code>${esc(step.text)}</code>
        </span>
        ${iconButton('editStep', index, 'edit', 'Edit', 'Edit the step')}
        ${iconButton('removeStep', index, 'trash', 'Remove', 'Remove the step')}
      </div>`;
  }

  function openStepRow(step, index) {
    const when = options([['before', 'Before the install'], ['after', 'After the install']], step.when);
    const type = options([['command', 'Command'], ['powershell', 'PowerShell']], step.type);

    return `
      <div class="pk-step editing">
        ${pair(field('Runs', `<select data-pk-step="when">${when}</select>`), field('Type', `<select data-pk-step="type">${type}</select>`))}
        ${stepText(step)}
        <div class="pk-sacts">
          <button type="button" data-pk-do="removeStep" data-index="${index}">Remove</button>
          <button type="button" class="primary" data-pk-do="finishStep"${step.text.trim() ? '' : ' disabled'}>Done</button>
        </div>
      </div>`;
  }

  function stepText(step) {
    if (step.type === 'powershell') {
      const example = 'Stop-Process -Name App -ErrorAction SilentlyContinue';
      const box = `<textarea class="mono" data-pk-step="text" rows="4" spellcheck="false" placeholder="${example}">${esc(step.text)}</textarea>`;
      return field('PowerShell', box);
    }

    const box = `<input class="mono" data-pk-step="text" value="${esc(step.text)}" placeholder="taskkill /im app.exe /f" autocomplete="off" spellcheck="false">`;
    return field('Command line', box);
  }

  const SECTIONS = {
    installer: installerSection,
    command: commandSection,
    detect: detectSection,
    behavior: behaviorSection,
    uninstall: uninstallSection,
    steps: stepsSection,
    files: filesSection,
  };

  function typeButton({ id, icon, about }) {
    const allowed = id === 'winget' || canRunCommands();

    return `
      <button type="button" class="pk-kind${editor.software.type === id ? ' on' : ''}" data-pk-do="chooseType" data-option="${id}"${allowed ? '' : ' disabled'}>
        ${svg(icon)}
        <span>
          <b>${esc(LABELS.types[id])}</b>
          <small>${esc(allowed ? about : 'Needs the Edit scripts permission, because it runs command lines.')}</small>
        </span>
        ${svg('check', 'pk-tick')}
      </button>`;
  }

  function sectionHtml(section, index) {
    const addStep = `<button type="button" class="jb-add" data-pk-do="addStep">${svg('plus')}Add a step</button>`;
    const remove = `
      <button type="button" class="pk-ib" data-pk-do="toggleOption" data-option="${section}" aria-label="Remove" data-tip="Remove">
        ${svg('x')}
      </button>`;
    const isOptional = OPTIONAL[editor.software.type].includes(section);
    const buttons = `${section === 'steps' ? addStep : ''}${isOptional ? remove : ''}`;

    return formPart(
      index + 1,
      sectionTitle(section),
      SECTIONS[section](),
      sectionAbout(section),
      buttons && `<span class="pk-phr">${buttons}</span>`,
    );
  }

  function optionalSettings() {
    const optional = OPTIONAL[editor.software.type];
    if (!optional.length) {
      return '';
    }

    const lines = optional.map((option) => {
      const { icon, about } = OPTION_LINES[option];
      return tickLine('toggleOption', option, editor.options.has(option), icon, sectionTitle(option), about);
    });
    return formPart(0, 'Optional settings', lines.join(''), 'Tick the ones this package needs. Each adds its section above.');
  }

  function sectionsHtml() {
    if (!editor.software.type) {
      return `
        <div class="pk-pick">
          ${svg('box')}
          <p>Choose the installer type. Only the settings for that type are shown.</p>
        </div>`;
    }
    return visibleSections().map(sectionHtml).join('') + optionalSettings();
  }

  function draw() {
    const title = editor.name ? `Edit ${editor.name}` : 'New software';

    $('pk-edit').innerHTML = `
      <header class="jb-ehead">
        <div class="jb-etitle">
          ${R.backLink('Software', 'data-pk-do="leave"')}
          <h1>${esc(title)}</h1>
        </div>
        <div class="jb-ebtns">
          <button type="button" data-pk-do="leave">Cancel</button>
          <button type="button" class="primary" data-pk-do="save">Save</button>
        </div>
      </header>
      <p class="hint problem" id="pk-problem" role="alert" hidden></p>
      <div class="pk-page">
        <nav class="pk-menu" aria-label="Installer type">
          <p class="pk-mh">Installer type</p>
          <div id="pk-types"></div>
        </nav>
        <div class="pk-col" id="pk-col"></div>
      </div>`;
    redraw();
  }

  function redraw() {
    $('pk-types').innerHTML = TYPES.map(typeButton).join('');
    $('pk-col').innerHTML = sectionsHtml();
  }

  function showProblem(text) {
    R.say('pk-problem', text);
    if (text) {
      $('pk-problem').scrollIntoView({ block: 'center', behavior: 'smooth' });
    }
  }

  function scrollToSection(section) {
    const index = visibleSections().indexOf(section);
    $('pk-col').children[index].scrollIntoView({ block: 'center', behavior: 'smooth' });
  }

  // don't redraw here, it kills the cursor while you're typing
  function fill(name, value) {
    editor.software[name] = value;
    const box = find(`[data-pk="${name}"]`);
    if (box) {
      box.value = value;
    }
  }

  function fillRuleValue(value) {
    editor.software.detect.value = value;
    const box = find('[data-pk-rule="value"]');
    if (box) {
      box.value = value;
    }
  }

  function showCommand() {
    const preview = find('[data-pk-command]');
    if (preview) {
      preview.textContent = commandPreview();
    }
  }

  function showFile(file) {
    editor.file = file;
    const line = find('[data-pk-file]');
    if (line) {
      line.innerHTML = fileLine();
      line.hidden = !line.innerHTML;
    }
  }

  async function readInstaller() {
    const opened = editor;
    const { software } = opened;
    const path = software.path.trim();

    if (!path || !['msi', 'exe'].includes(software.type) || !canRunCommands()) {
      showFile(null);
      return;
    }

    // slow share, path already changed
    const isOld = () => editor !== opened || software.path.trim() !== path;

    showFile({ reading: true });
    try {
      const file = await send('/api/devices/apps/read', { path });
      if (!isOld()) {
        showFile(file);
        useFile(file);
      }
    } catch (error) {
      if (!isOld()) {
        showFile({ problem: `Could not read the file: ${error.message}` });
      }
    }
  }

  function useFile(file) {
    const { software } = editor;

    if (!software.name && file.name) {
      fill('name', file.name);
    }
    if (!software.publisher && file.publisher) {
      fill('publisher', file.publisher);
    }
    if (!editor.versionTyped && file.version) {
      fill('version', file.version);
    }
    if (software.type !== 'msi' || !file.productCode) {
      return;
    }

    if (software.detect.type === 'product') {
      fillRuleValue(file.productCode);
    }
    if (hasBuiltUninstall(software)) {
      fill('uninstall', msiUninstall(file.productCode));
    }
  }

  function changeField(name, value) {
    const { software } = editor;

    if (name === 'timeLimit') {
      software.timeLimit = Number(value) || software.timeLimit;
      return;
    }

    software[name] = value;
    if (name === 'version') {
      editor.versionTyped = true;
    }
    if (name === 'framework') {
      software.switches = FRAMEWORKS.find(({ id }) => id === value).switches || software.switches;
    }
    if (name === 'path' || name === 'switches') {
      showCommand();
    }
  }

  function changeRule(name, value) {
    const { software, file } = editor;

    if (name === 'type') {
      software.detect = emptyRule(value, value === 'product' ? file?.productCode : '');
      return;
    }

    software.detect[name] = value;
    if (name === 'value' && software.detect.type === 'product' && hasBuiltUninstall(software)) {
      const productCode = value.trim();
      fill('uninstall', productCode ? msiUninstall(productCode) : '');
    }
  }

  function changeStep(name, value) {
    editor.software.steps[editor.openStep][name] = value;
    if (name === 'text') {
      find('[data-pk-do="finishStep"]').disabled = !value.trim();
    }
  }

  function changed(input) {
    const { pk, pkRule, pkStep } = input.dataset;

    if (pk) {
      changeField(pk, input.value);
    } else if (pkRule) {
      changeRule(pkRule, input.value);
    } else if (pkStep) {
      changeStep(pkStep, input.value);
    }
  }

  function closeStep() {
    const { steps } = editor.software;
    if (steps[editor.openStep]?.text.trim() === '') {
      steps.splice(editor.openStep, 1);
    }
    editor.openStep = -1;
  }

  function openNewStep(when) {
    const { steps } = editor.software;
    steps.push(emptyStep(when));
    editor.openStep = steps.length - 1;
  }

  function addNewCode(text) {
    const { codes } = editor.software;
    const code = Number(text);

    if (!/^-?\d{1,10}$/.test(text)) {
      return 'Enter the exit code as a number, such as 1707.';
    }
    if (!codes.includes(code)) {
      codes.push(code);
    }
    return '';
  }

  function addNewFile(path) {
    const { files } = editor.software;

    if (!/^\\\\[^\\]+\\[^\\]+\\.+/.test(path)) {
      return 'Enter the file as a path on a file share, such as \\\\server\\share\\folder\\settings.ini.';
    }
    if (!files.some((file) => R.sameText(file, path))) {
      files.push(path);
    }
    return '';
  }

  function valuesToSave() {
    const { software, options: ticked, customCommand } = editor;
    const { id, type, publisher, about, category, shows } = software;
    const name = software.name.trim();
    const details = { id, name, type, publisher, about, category, shows };

    if (type === 'winget') {
      return { ...details, winget: software.winget.trim() };
    }

    const { version, framework, switches, timeLimit, codes, restart, detect } = software;
    const rule = { type: detect.type, value: detect.value.trim(), version: detect.version.trim() };

    return {
      ...details,
      version,
      path: software.path.trim(),
      framework,
      switches,
      command: customCommand ? software.command : '',
      detect: detect.type ? rule : null,
      timeLimit,
      codes,
      restart,
      uninstall: type === 'msi' || ticked.has('uninstall') ? software.uninstall : '',
      steps: ticked.has('steps') ? software.steps.filter((step) => step.text.trim()) : [],
      files: ticked.has('files') ? software.files : [],
    };
  }

  async function save(button) {
    const opened = editor;
    if (!opened.software.type) {
      showProblem('Choose the installer type first.');
      return;
    }

    closeStep();
    redraw();
    showProblem('');
    R.doing(button, 'Saving');

    let saved;
    try {
      saved = await devices.confirmed(() => send('/api/devices/apps', valuesToSave()));
    } catch (error) {
      if (editor === opened) {
        R.doing(button);
        showProblem(error.cancelled ? '' : error.message);
      }
      return;
    }

    toast(opened.name ? 'Package saved.' : 'Package added.', opened.software.name.trim());
    await showSaved(saved.id, opened);
  }

  async function showSaved(id, opened) {
    try {
      await devices.loadApps();
    } catch (error) {
      R.oops(error);
    }

    devices.draw();
    if (editor === opened) {
      leave();
      devices.showApp(id);
    }
  }

  function leave() {
    editor = null;
    location.hash = '#seats/installs';
  }

  const ACTIONS = {
    leave,
    save,
    chooseType(button) {
      changeType(button.dataset.option);
      redraw();
    },
    toggleOption(button) {
      const { option } = button.dataset;
      const { software, options: ticked, file } = editor;

      if (ticked.has(option)) {
        ticked.delete(option);
        redraw();
        return;
      }

      ticked.add(option);
      if (option === 'steps' && !software.steps.length) {
        openNewStep('before');
      }
      if (option === 'uninstall' && !software.uninstall && file?.productCode) {
        software.uninstall = msiUninstall(file.productCode);
      }
      redraw();
      scrollToSection(option);
    },
    toggleCustomCommand() {
      const { software } = editor;
      editor.customCommand = !editor.customCommand;
      software.command ||= commandLine(software);
      redraw();
      find('[data-pk="command"]')?.focus();
    },
    startAdding(button) {
      editor.adding = button.dataset.option;
      redraw();
      find('[data-pk-new]').focus();
    },
    cancelAdding() {
      editor.adding = '';
      redraw();
    },
    add() {
      const text = find('[data-pk-new]').value.trim();
      const problem = editor.adding === 'file' ? addNewFile(text) : addNewCode(text);

      showProblem(problem);
      if (!problem) {
        editor.adding = '';
        redraw();
      }
    },
    removeFile(button) {
      editor.software.files.splice(button.dataset.index, 1);
      redraw();
    },
    removeCode(button) {
      editor.software.codes.splice(button.dataset.index, 1);
      redraw();
    },
    addStep() {
      closeStep();
      openNewStep('after');
      redraw();
      find('[data-pk-step="text"]').focus();
    },
    editStep(button) {
      const { steps } = editor.software;
      const step = steps[button.dataset.index];

      closeStep();
      editor.openStep = steps.indexOf(step);
      redraw();
    },
    removeStep(button) {
      const { steps } = editor.software;
      const open = steps[editor.openStep];

      steps.splice(button.dataset.index, 1);
      editor.openStep = steps.indexOf(open);
      redraw();
    },
    finishStep() {
      closeStep();
      redraw();
    },
  };

  async function open(id) {
    if (!has('seats.installs')) {
      location.hash = '#seats';
      return;
    }

    const appId = id === 'new' ? null : decodeURIComponent(id);

    // the console shows the page again whenever it rereads roles
    if (editor && editor.software.id === appId) {
      return;
    }

    // might be one somebody else just added
    if (!devices.apps().length || (appId && !devices.app(appId))) {
      try {
        await devices.loadApps();
      } catch (error) {
        R.oops(error);
        return;
      }
    }

    const app = appId ? devices.app(appId) : null;
    if (appId && (!app || app.builtIn)) {
      toast(app ? 'Built-in packages cannot be edited.' : 'That package no longer exists.', '', { tone: 'warn' });
      location.hash = '#seats/installs';
      return;
    }

    editor = startEditing(app);
    devices.openPage($('pk-edit'));
    draw();
    window.scrollTo(0, 0);
  }

  function startEditing(app) {
    const software = app ? copyForEditing(app) : emptySoftware();
    const productCode = software.detect.type === 'product' ? software.detect.value : '';
    const ticked = (OPTIONAL[software.type] || []).filter((option) => software[option].length);

    return {
      software,
      name: app?.name || '',
      options: new Set(ticked),
      commands: {},
      customCommand: Boolean(software.command),
      versionTyped: false,
      openStep: -1,
      adding: '',
      file: productCode ? { productCode, fromSaved: true } : null,
    };
  }

  function close() {
    editor = null;
    devices.closePage($('pk-edit'));
  }

  $('pk-edit').addEventListener('click', (event) => {
    const button = event.target.closest('[data-pk-do]');
    if (editor && button) {
      ACTIONS[button.dataset.pkDo](button);
    }
  });

  $('pk-edit').addEventListener('input', (event) => {
    if (editor) {
      changed(event.target);
    }
  });

  $('pk-edit').addEventListener('change', (event) => {
    if (!editor) {
      return;
    }
    if (event.target.tagName === 'SELECT') {
      redraw();
    } else if (event.target.dataset.pk === 'path') {
      readInstaller();
    }
  });

  $('pk-edit').addEventListener('keydown', (event) => {
    if (editor && event.key === 'Enter' && event.target.matches('[data-pk-new]')) {
      event.preventDefault();
      ACTIONS.add();
    }
  });

  document.addEventListener('rabbidlab:show', (event) => {
    const [page, , path] = event.detail;

    if (page === 'seats' && path?.[0] === 'installs' && path[1]) {
      open(path[1]);
    } else if (!$('pk-edit').hidden) {
      close();
    }
  });
})();
