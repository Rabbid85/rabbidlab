// Devices, WMI query: ask any WMI class on the selected computers, read-only
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, send, toast, panel, has, many, names, oops, head, section, below } = R;

  const FIRST_CLIENT = '1.1.173';
  const DEFAULT_SPACE = 'root\\cimv2';
  const MAX_CLASSES = 500;
  const NOTHING = '<span class="muted">-</span>';

  const EXAMPLES = [
    { name: 'BIOS and serial number', query: 'SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SerialNumber FROM Win32_BIOS' },
    { name: 'Manufacturer, model and memory', query: 'SELECT Manufacturer, Model, TotalPhysicalMemory, Domain, UserName FROM Win32_ComputerSystem' },
    { name: 'Windows version and last boot time', query: 'SELECT Caption, Version, BuildNumber, InstallDate, LastBootUpTime FROM Win32_OperatingSystem' },
    { name: 'Processor', query: 'SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor' },
    { name: 'Memory modules', query: 'SELECT BankLabel, Capacity, Speed, Manufacturer, PartNumber FROM Win32_PhysicalMemory' },
    { name: 'Drives and free space', query: 'SELECT DeviceID, VolumeName, FileSystem, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType = 3' },
    { name: 'Physical disks', query: 'SELECT Model, MediaType, Size, SerialNumber, Status FROM Win32_DiskDrive' },
    {
      name: 'Network adapters',
      query: 'SELECT Description, IPAddress, DefaultIPGateway, DNSServerSearchOrder, MACAddress, DHCPEnabled FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE',
    },
    { name: 'Stopped automatic services', query: "SELECT Name, DisplayName, State, StartMode FROM Win32_Service WHERE StartMode = 'Auto' AND State <> 'Running'" },
    { name: 'Startup programs', query: 'SELECT Name, Command, Location, User FROM Win32_StartupCommand' },
    { name: 'Installed updates', query: 'SELECT HotFixID, Description, InstalledOn, InstalledBy FROM Win32_QuickFixEngineering' },
    { name: 'User profiles', query: 'SELECT LocalPath, LastUseTime, Loaded FROM Win32_UserProfile WHERE Special = FALSE' },
    { name: 'Printers', query: 'SELECT Name, PortName, DriverName, Shared, Network FROM Win32_Printer' },
    { name: 'Shared folders', query: 'SELECT Name, Path, Description FROM Win32_Share' },
    {
      name: 'Monitor serial numbers',
      space: 'root\\wmi',
      query: 'SELECT ManufacturerName, UserFriendlyName, SerialNumberID, YearOfManufacture FROM WmiMonitorID',
    },
    {
      name: 'BitLocker status',
      space: 'root\\cimv2\\Security\\MicrosoftVolumeEncryption',
      query: 'SELECT DriveLetter, ProtectionStatus, ConversionStatus, EncryptionMethod FROM Win32_EncryptableVolume',
    },
    {
      name: 'TPM',
      space: 'root\\cimv2\\Security\\MicrosoftTpm',
      query: 'SELECT IsActivated_InitialValue, IsEnabled_InitialValue, SpecVersion, ManufacturerVersion FROM Win32_Tpm',
    },
    {
      name: 'Microsoft Defender',
      space: 'root\\Microsoft\\Windows\\Defender',
      query: 'SELECT AMProductVersion, AntivirusSignatureLastUpdated, RealTimeProtectionEnabled, QuickScanEndTime FROM MSFT_MpComputerStatus',
    },
    { name: 'Antivirus products', space: 'root\\SecurityCenter2', query: 'SELECT displayName, productState, timestamp FROM AntiVirusProduct' },
    { name: 'Battery', query: 'SELECT Name, EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery' },
    { name: 'Running processes', query: 'SELECT Name, ProcessId, WorkingSetSize, ExecutablePath FROM Win32_Process' },
  ];

  const result = {
    names: [],
    kinds: {},
    rows: [],
    problems: [],
    className: '',
    space: '',
    asked: false,
  };
  const recentQueries = R.recent('wmi');

  function setQuery(space, query) {
    $('wq-space').value = space || DEFAULT_SPACE;
    $('wq-text').value = query;
    // Ctrl+Enter runs it from here
    $('wq-text').focus({ preventScroll: true });
  }

  function currentSpace() {
    return $('wq-space').value.trim() || DEFAULT_SPACE;
  }

  // --- the list ---
  const isEmpty = (value) => value === '' || value === null || value === undefined;

  function columnWidth(name) {
    const lengths = result.rows.slice(0, 80).map((row) => String(row[name] ?? '').length);
    const longest = Math.max(name.length * 0.9, ...lengths);
    return Math.round(Math.min(320, Math.max(90, 7.4 * longest + 30)));
  }

  function propertyColumn(name) {
    const isNumber = result.kinds[name] === 'number';

    return {
      key: name,
      label: name,
      w: columnWidth(name),
      on: true,
      get: (row) => (isNumber && !isEmpty(row[name]) ? Number(row[name]) : row[name] ?? ''),
      text: (row) => row[name] ?? '',
      cell: (row) => (isEmpty(row[name]) ? NOTHING : R.ell(row[name])),
    };
  }

  // measured once per result, the grid asks for its columns all the time
  let columns = [];

  function buildColumns() {
    const computer = {
      key: '@computer',
      label: 'Computer',
      w: 150,
      fixed: true,
      get: (row) => row['@computer'],
      cell: (row) => `<b>${esc(row['@computer'])}</b>`,
    };
    columns = [computer, ...result.names.map(propertyColumn)];
  }

  let gridMade = null;

  function grid() {
    gridMade ||= R.grid({
      el: $('dv-wmi'),
      key: () => `wmi.${result.className || 'query'}`,
      cols: () => columns,
      row: (row) => ` data-row="wmi:${row['@i']}"`,
      empty: emptyText,
      redraw: () => D.draw(),
    });
    return gridMade;
  }

  function emptyText() {
    return result.asked
      ? 'The query returned no results.'
      : 'Select computers, enter a query or choose a built-in query, then click Run.';
  }

  function filterType(name) {
    const kind = result.kinds[name];
    if (kind === 'number') {
      return 'number';
    }
    if (kind === 'date') {
      return 'days';
    }

    const different = new Set(result.rows.map((row) => row[name])).size;
    return kind === 'yes' || different <= 20 ? 'choice' : 'text';
  }

  function filterFields() {
    if (!result.names.length) {
      return null;
    }

    const properties = result.names.map((name) => ({
      key: name,
      label: name,
      type: filterType(name),
      get: (row) => (row[name] === '' ? undefined : row[name]),
    }));

    return [
      ['Computer', [{ key: '@computer', label: 'Computer', type: 'choice', get: (row) => row['@computer'] }]],
      ['Properties', properties],
    ];
  }

  D.lists.wmi = ['WMI query', 'list', 'Query WMI on one or more computers. Read-only.'];
  D.more.wmi = {
    table: 'dv-wmi',
    grid,
    rows: () => result.rows,
    count: () => '',
    can: () => has('seats.wmi'),
    noun: 'rows',
    fields: filterFields,
    load: async () => {},
    every: 0,
    empty: emptyText,
  };

  // --- which computers ---
  let choice = ''; // set by Run WMI query on the Computers list, used when this page opens
  let choicesDrawn = '';

  const approvedComputers = () => D.computers().filter((computer) => computer.approved);
  const isOnline = (computer) => D.stateOf(computer) === 'online';
  const isTicked = (computer) => D.picked.has(computer.id);

  function chosenComputers() {
    const chosen = $('wq-on').value;
    if (chosen === 'ticked') {
      return approvedComputers().filter(isTicked);
    }
    if (chosen === 'online') {
      return approvedComputers().filter(isOnline);
    }
    return approvedComputers().filter((computer) => `c:${computer.id}` === chosen);
  }

  function computerOption(computer) {
    const offline = isOnline(computer) ? '' : ' (offline)';
    const old = below(computer.version, FIRST_CLIENT) ? ' (client out of date)' : '';
    return `<option value="c:${esc(computer.id)}">${esc(computer.computer)}${offline}${old}</option>`;
  }

  function drawComputers() {
    const computers = approvedComputers().sort((a, b) => a.computer.localeCompare(b.computer));
    const ticked = computers.filter(isTicked).length;
    const online = computers.filter(isOnline).length;
    const html = `
      ${ticked ? `<option value="ticked">Selected computers (${ticked})</option>` : ''}
      <option value="online">All online computers (${online})</option>
      ${computers.length ? `<optgroup label="Single computer">${computers.map(computerOption).join('')}</optgroup>` : ''}`;

    const box = $('wq-on');
    const wanted = choice || box.value;
    choice = '';

    // drawing it again would shut the list while someone has it open
    if (html !== choicesDrawn) {
      box.innerHTML = html;
      choicesDrawn = html;
    }

    const stillThere = [...box.options].some((option) => option.value === wanted);
    if (stillThere) {
      box.value = wanted;
    } else {
      box.value = ticked ? 'ticked' : 'online';
    }
  }

  // --- running it ---
  let runNumber = 0;

  function classIn(query) {
    const match = /\bfrom\s+([A-Za-z0-9_]+)/i.exec(query) || /\bof\s*\{\s*([A-Za-z0-9_]+)/i.exec(query);
    return match ? match[1] : '';
  }

  function keepResults(answers) {
    result.names = [];
    result.kinds = {};
    result.rows = [];
    result.problems = [];

    for (const answer of answers) {
      const computer = answer.computer || 'Unknown computer';
      if (!answer.ok) {
        result.problems.push([computer, answer.error]);
        continue;
      }
      if (answer.more) {
        const shown = answer.rows.length.toLocaleString();
        result.problems.push([computer, `Showing the first ${shown} rows. Add a WHERE clause to narrow the results.`]);
      }

      answer.columns.forEach((name, i) => {
        if (!(name in result.kinds)) {
          result.names.push(name);
          result.kinds[name] = answer.kinds[i] || 'text';
        }
      });

      for (const values of answer.rows) {
        const row = { '@computer': answer.computer, '@i': result.rows.length };
        answer.columns.forEach((name, i) => {
          row[name] = values[i];
        });
        result.rows.push(row);
      }
    }
  }

  async function runQuery() {
    const query = $('wq-text').value.trim();
    if (!query) {
      $('wq-text').focus({ preventScroll: true });
      toast('Enter a query.', 'Or select one under Built-in queries.', { tone: 'warn' });
      return;
    }

    const computers = chosenComputers();
    if (!computers.length) {
      toast('No computers selected.', 'Select a computer under Computers, or select computers on the Computers list.', { tone: 'warn' });
      return;
    }

    runNumber += 1;
    const thisRun = runNumber;
    const space = currentSpace();
    R.doing($('wq-run'), 'Running');
    R.busy($('dv-lib'), `Querying ${names(computers)}…`, 'This can take up to 40 seconds.');

    try {
      const clients = computers.map((computer) => computer.id);
      const answer = await send('/api/devices/wmi', { clients, space, query });
      if (thisRun !== runNumber) {
        return;
      }

      keepResults(answer.results);
      result.className = classIn(query);
      result.space = space;
      result.asked = true;
      buildColumns();

      recentQueries.add({
        id: JSON.stringify([space, query]),
        name: result.className || 'Query',
        computers: computers.length,
        rows: result.rows.length,
      });

      // that row is gone
      if (panel.is('devices') && String(panel.key).startsWith('wmi:')) {
        panel.close();
      }
    } catch (error) {
      if (thisRun === runNumber) {
        oops(error);
      }
    } finally {
      if (thisRun === runNumber) {
        R.busy($('dv-lib'), '');
        R.doing($('wq-run'));
      }
    }

    D.draw();
  }

  function openRow(index) {
    const row = result.rows[index];
    if (!row) {
      return;
    }

    const properties = result.names.map((name) => `
      <li>
        <b>${esc(name)}</b>
        <span>${isEmpty(row[name]) ? NOTHING : esc(row[name])}</span>
      </li>`).join('');

    panel.body.innerHTML = head('list', row['@computer'], `${result.className || 'WMI query'} · ${result.space}`)
      + section(`Properties <small>${result.names.length}</small>`, `<ul class="does wide">${properties}</ul>`);
    panel.open('devices', `wmi:${index}`);
    D.mark();
  }

  // --- the class picker ---
  let classes = [];
  let classSpace = '';
  let classRequest = 0;

  async function openClasses(space) {
    const usable = chosenComputers().filter((computer) => !below(computer.version, FIRST_CLIENT));
    const computer = usable.find(isOnline) || usable[0];
    if (!computer) {
      toast('Select a computer.', `The class list is read from a selected computer with client ${FIRST_CLIENT} or later.`, { tone: 'warn' });
      return;
    }

    if (!$('wqc-dialog').open) {
      $('wqc-find').value = '';
      $('wqc-dialog').showModal();
      $('wqc-find').focus();
    }
    $('wqc-lead').textContent = `Classes on ${computer.computer}. Select a class to query all of its properties.`;
    $('wqc-list').innerHTML = `<p class="muted">Loading classes in ${esc(space)}…</p>`;
    $('wqc-count').textContent = '';

    classRequest += 1;
    const thisRequest = classRequest;
    try {
      const answer = await send('/api/devices/wmi/classes', { clients: [computer.id], space });
      if (thisRequest !== classRequest) {
        return;
      }
      classes = answer.classes;
      classSpace = answer.space;
      drawSpaces(answer.spaces);
      drawClasses();
    } catch (error) {
      if (thisRequest === classRequest) {
        $('wqc-list').innerHTML = `<p class="muted">${esc(error.message)}</p>`;
      }
    }
  }

  function drawSpaces(children) {
    const parts = classSpace.split('\\');
    const above = parts.map((name, i) => {
      const path = parts.slice(0, i + 1).join('\\');
      const current = i === parts.length - 1 ? ' aria-current="page"' : '';
      return `<a data-space="${esc(path)}"${current}>${svg('folder')}<span class="nm">${esc(name)}</span></a>`;
    });
    const inside = children.map((path) => `<a data-space="${esc(path)}"><span class="nm">${esc(path.split('\\').pop())}</span></a>`);

    $('wqc-spaces').innerHTML = `
      <p class="rail-label">Namespace</p>
      ${above.join('')}
      ${inside.length ? `<div class="dkids open">${inside.join('')}</div>` : ''}`;
  }

  function drawClasses() {
    const text = $('wqc-find').value.trim().toLowerCase();
    const matching = classes.filter((name) => name.toLowerCase().includes(text));
    const hidden = matching.length - MAX_CLASSES;
    $('wqc-count').textContent = `${matching.length.toLocaleString()} of ${classes.length.toLocaleString()} classes`;

    if (!matching.length) {
      $('wqc-list').innerHTML = `<p class="muted">${classes.length ? 'No matching classes.' : 'No classes in this namespace.'}</p>`;
      return;
    }

    const buttons = matching.slice(0, MAX_CLASSES).map((name) => `<button type="button" data-class="${esc(name)}">${esc(name)}</button>`);
    if (hidden > 0) {
      buttons.push(`<p class="muted">${hidden.toLocaleString()} more not shown. Use Find to narrow the list.</p>`);
    }
    $('wqc-list').innerHTML = buttons.join('');
  }

  // --- clicks ---
  const exampleOptions = EXAMPLES.map((example, i) => `<option value="${i}">${esc(example.name)}</option>`);
  $('wq-examples').innerHTML = `<option value="" selected>Choose one</option>${exampleOptions.join('')}`;

  $('wq-examples').addEventListener('change', () => {
    const example = EXAMPLES[$('wq-examples').value];
    if (example) {
      setQuery(example.space, example.query);
    }
  });

  function forgetExample() {
    $('wq-examples').value = '';
  }

  $('wq-text').addEventListener('input', forgetExample);
  $('wq-space').addEventListener('input', forgetExample);
  $('wq-run').addEventListener('click', runQuery);
  $('wq-text').addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      runQuery();
    }
  });

  $('dv-wmi').addEventListener('click', (event) => {
    const row = event.target.closest('[data-row]');
    if (!row) {
      return;
    }

    if (panel.shows('devices', row.dataset.row)) {
      panel.close();
    } else {
      openRow(Number(row.dataset.row.split(':')[1]));
    }
  });

  $('wq-classes').addEventListener('click', () => openClasses(currentSpace()));
  $('wqc-find').addEventListener('input', drawClasses);
  $('wqc-x').addEventListener('click', () => $('wqc-dialog').close());
  $('wqc-cancel').addEventListener('click', () => $('wqc-dialog').close());

  $('wqc-spaces').addEventListener('click', (event) => {
    const link = event.target.closest('[data-space]');
    if (link) {
      openClasses(link.dataset.space);
    }
  });

  $('wqc-list').addEventListener('click', (event) => {
    const button = event.target.closest('[data-class]');
    if (!button) {
      return;
    }

    $('wq-space').value = classSpace;
    $('wq-text').value = `SELECT * FROM ${button.dataset.class}`;
    forgetExample();
    $('wqc-dialog').close();
    runQuery();
  });

  D.wmi = {
    draw() {
      drawComputers();
      $('wq-problems').hidden = !result.problems.length;
      $('wq-problems').innerHTML = result.problems.map(([computer, problem]) => `
        <li>
          <b>${esc(computer)}</b>${esc(problem)}
        </li>`).join('');
    },
    open(computers) {
      choice = computers.length === 1 ? `c:${computers[0].id}` : 'ticked';
      location.hash = '#seats/wmi';
    },
  };

  // --- Overview ---
  function recentRow(query) {
    return {
      id: query.id,
      name: query.name,
      v: [{ text: many(query.computers), n: query.computers }, { text: query.rows.toLocaleString(), n: query.rows }, { at: query.at }],
    };
  }

  function exampleRow({ name, space, query }) {
    return { id: JSON.stringify([space || '', query]), name, v: ['Built-in query', '', ''] };
  }

  R.homePart('wmi', {
    group: 'Devices',
    page: 'Devices',
    title: 'WMI query',
    icon: 'search',
    about: 'Your last queries, to run again',
    can: () => has('seats.wmi') && has('seats.view'),
    open: ['WMI query', '#seats/wmi'],
    cols: ['Query', 'Computers', 'Rows', 'Ran'],
    none: 'No queries yet.',
    now: () => recentQueries.list(),
    rows: (queries) => (queries.length ? queries.map(recentRow) : EXAMPLES.map(exampleRow)),
    go: (id) => R.after('#seats/wmi', () => D.at() === 'wmi', () => {
      setQuery(...JSON.parse(id));
      forgetExample();
    }),
  });
})();
