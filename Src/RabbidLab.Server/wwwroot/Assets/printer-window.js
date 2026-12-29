// Devices, Printers: the window that adds one, and the jobs that add, remove and test them
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, has, toast, get, send, say, many, names, BRAKE } = R;

  const KINDS = {
    tcpip: 'TCP/IP',
    lpr: 'LPR',
    ipp: 'IPP',
    wsd: 'WSD',
    share: 'Shared',
    universal: 'Universal Print',
    virtual: 'Virtual',
    local: 'Local',
  };

  // in the list even when no computer has reported a driver yet
  const WINDOWS_DRIVERS = [
    'Microsoft PCL6 Class Driver',
    'Microsoft PS Class Driver',
    'Microsoft IPP Class Driver',
    'Generic / Text Only',
  ];
  const NOT_FOR_PRINTERS = /OneNote|Print To PDF|Universal Print|Virtual Print|Point and Print/i;

  const FROM_DRIVER = 'Uses the selected driver. If the computer does not have it, the driver is installed from the driver file, if one is given.';
  const NOTES = {
    ipp: 'Uses the built-in Microsoft IPP Class Driver, so no download is needed. Most network printers from the last ten years support IPP.',
    tcpip: FROM_DRIVER,
    lpr: FROM_DRIVER,
    share: 'Added for all users at their next sign-in. The driver is installed from the print server.',
    url: 'For printers with a Web Services for Devices (WSD) address. Windows selects the driver.',
  };
  const FIELDS = ['pr-name', 'pr-address', 'pr-ipp', 'pr-queue', 'pr-share', 'pr-url', 'pr-driver-typed', 'pr-inf', 'pr-count'];

  const canChange = () => has('seats.actions');

  async function sendJob(computers, printer, count = 0) {
    const job = await send('/api/devices/run', {
      kind: 'printer',
      clients: computers.map((computer) => computer.id),
      printer,
      ...(count ? { count } : {}),
    });

    D.openJob(job.id);
    if (D.at() === 'jobs') {
      D.reload();
    }
  }

  // --- the window ---
  let request = null; // { computers, type, driver }, driver once they picked one

  function openWindow(selected) {
    const computers = selected.filter((computer) => computer.approved && !computer.server);
    if (!computers.length) {
      toast('No computers selected.', 'Select approved computers.', { tone: 'warn' });
      return;
    }

    request = { computers, type: 'ipp' };
    for (const id of FIELDS) {
      $(id).value = '';
    }
    $('pr-port').value = '9100';
    $('pr-lead').textContent = `On ${names(computers)}, for all users.`;
    $('pr-count-row').hidden = computers.length <= BRAKE;
    $('pr-count-label').textContent = `This affects ${computers.length} computers. Type ${computers.length} to confirm`;
    say('pr-problem', '');

    drawDrivers([]);
    draw();
    $('pr-dialog').showModal();
    $('pr-address').focus();
    readDrivers(request);
  }

  function draw() {
    const { type, computers } = request;
    const usesDriver = type === 'tcpip' || type === 'lpr';
    const where = computers.length > 1 ? ` on ${many(computers.length)}` : '';

    R.press($('pr-way'), 'way', type);
    for (const row of $('pr-dialog').querySelectorAll('[data-pr]')) {
      row.hidden = !row.dataset.pr.split(' ').includes(type);
    }
    $('pr-driver-typed-row').hidden = !usesDriver || $('pr-driver').value !== '';
    $('pr-note').textContent = `${NOTES[type]} Runs as a SYSTEM job${where}.`;
  }

  function drawDrivers(reported) {
    const drivers = [...new Set([...reported, ...WINDOWS_DRIVERS])].filter((driver) => !NOT_FOR_PRINTERS.test(driver));
    const choices = drivers.map((driver) => [driver, driver]);
    $('pr-driver').innerHTML = R.options([...choices, ['', 'Other driver…']], request.driver);
  }

  async function readDrivers(asked) {
    const answer = await get('/api/devices/printers').catch(() => null);

    // no answer, or the window is open for other computers by now
    if (!answer || request !== asked) {
      return;
    }

    const ids = new Set(asked.computers.map((computer) => computer.id));
    drawDrivers(answer.computers.filter((computer) => ids.has(computer.id)).flatMap((computer) => computer.drivers));
    draw();
  }

  const typed = (id) => $(id).value.trim();

  function readForm() {
    const { type } = request;
    const url = typed(type === 'ipp' ? 'pr-ipp' : 'pr-url');
    let name = typed('pr-name') || typed('pr-address');

    // http://10.1.2.3:631/ipp/print is called 10.1.2.3
    if (type === 'ipp' && !name) {
      name = url.replace(/^\w+:\/\//, '').split(/[:/]/)[0];
    }

    return {
      action: 'add',
      way: type,
      name,
      address: typed('pr-address'),
      url,
      port: Number(typed('pr-port')) || 9100,
      queue: typed('pr-queue'),
      share: typed('pr-share'),
      driver: $('pr-driver').value || typed('pr-driver-typed'),
      inf: typed('pr-inf'),
    };
  }

  async function add() {
    const { computers, type } = request;
    const printer = readForm();
    const count = computers.length > BRAKE ? Number(typed('pr-count')) : 0;

    R.doing($('pr-go'), 'Sending');
    try {
      await sendJob(computers, printer, count);
      $('pr-dialog').close();
      toast('Printer installation requested.', `${type === 'share' ? printer.share : printer.name} on ${names(computers)}.`);
    } catch (error) {
      if (!error.cancelled) {
        say('pr-problem', error.message);
      }
    }
    R.doing($('pr-go'));
  }

  $('pr-way').addEventListener('click', (event) => {
    const button = event.target.closest('[data-way]');
    if (button) {
      request.type = button.dataset.way;
      draw();
    }
  });
  $('pr-driver').addEventListener('change', () => {
    request.driver = $('pr-driver').value;
    draw();
  });
  $('pr-cancel').addEventListener('click', () => $('pr-dialog').close());
  $('pr-go').addEventListener('click', add);

  D.addAction({
    act: 'printer',
    menu: 'Install',
    label: 'Add printer…',
    can: canChange,
    run: openWindow,
  });

  D.printers = {
    kindName: (kind) => KINDS[kind] || kind,
    canChange,
    sendJob,
    openWindow,
  };
})();
