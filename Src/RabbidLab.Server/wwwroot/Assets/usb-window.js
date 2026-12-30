// Imaging, Boot media: the window that makes a USB drive in one of the computers, and the wait for its job
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, toast, get, send, say, oops, options } = R;

  const dialog = $('im-usb-dialog');
  const READ_EVERY = 3000;
  // a minute without an answer and we stop asking
  const MAX_MISSES = 20;

  let drives = [];

  const showProblem = (text) => say('im-usb-problem', text);

  function drawHow() {
    $('im-usb-how').textContent = $('im-usb-for').value
      ? 'For a computer that refuses the other kind and shows no second entry for it in its boot menu.'
      : 'It has a partition for each of Microsoft\'s Secure Boot certificates, 2011 and 2023. '
        + 'If a computer refuses it, select the second entry for the USB drive in the boot menu.';
  }

  function drawDrives(emptyText) {
    const choices = drives.map(({ drive, label, disk, size }) => [
      drive,
      `${drive} ${label || disk || 'USB drive'}, ${Math.round(size / 1e9)} GB`,
    ]);
    $('im-usb-drive').innerHTML = options([['', drives.length ? 'Select a USB drive' : emptyText], ...choices]);
    drawButton();
  }

  function drawButton() {
    $('im-usb-go').disabled = !$('im-usb-drive').value;
  }

  async function loadDrives() {
    const client = $('im-usb-pc').value;
    drives = [];
    showProblem('');
    drawDrives(client ? 'Looking for USB drives…' : 'Select a computer first');
    if (!client) {
      return;
    }

    let found = [];
    let problem = '';
    try {
      const answer = await get(`/api/clients/${encodeURIComponent(client)}/tools/drives`);
      found = answer.drives.filter((drive) => drive.kind === 'usb' && drive.size > 0);
      problem = found.length ? '' : 'Plug a USB drive into that computer, then select the computer again.';
    } catch (error) {
      problem = error.message;
    }

    // slow computer, another one is picked by now
    if ($('im-usb-pc').value === client) {
      drives = found;
      drawDrives('No USB drive found');
      showProblem(problem);
    }
  }

  async function open() {
    let computers;
    let here;
    try {
      [computers, here] = await Promise.all([
        get('/api/clients'),
        // the console works without a client on this computer
        get('/api/clients/here').catch(() => null),
      ]);
    } catch (error) {
      oops(error);
      return;
    }

    const hereId = here?.seat?.id;
    const online = computers
      .filter((computer) => computer.approved && computer.online)
      .sort((a, b) => a.computer.localeCompare(b.computer));
    const choices = online.map(({ id, computer }) => [id, `${computer}${id === hereId ? ' (this computer)' : ''}`]);
    const isHereOnline = online.some((computer) => computer.id === hereId);

    const first = ['', online.length ? 'Select a computer' : 'No computers online'];

    $('im-usb-pc').innerHTML = options([first, ...choices], isHereOnline ? hereId : '');
    $('im-usb-for').value = '';
    drawHow();
    dialog.showModal();
    loadDrives();
  }

  // --- waiting for the job ---
  async function whyFailed(jobUrl, target) {
    if (target.problem) {
      return target.problem;
    }
    const answer = await get(`${jobUrl}/output/${encodeURIComponent(target.client)}`).catch(() => null);
    const lines = (answer?.output?.[0] || '').trim().split('\n');
    return lines[lines.length - 1] || 'See it in the Queue.';
  }

  async function waitFor(jobUrl) {
    let misses = 0;
    while (misses < MAX_MISSES) {
      await new Promise((resolve) => {
        setTimeout(resolve, READ_EVERY);
      });
      try {
        const { targets: [target] } = await get(jobUrl);
        if (target.state !== 'waiting' && target.state !== 'running') {
          return target;
        }
        misses = 0;
      } catch {
        misses += 1;
      }
    }
    return null;
  }

  async function follow(job, where) {
    const jobUrl = `/api/devices/jobs/${encodeURIComponent(job)}`;
    toast('Making the USB drive…', where, { stay: true, tone: 'work' });

    const target = await waitFor(jobUrl);
    if (!target) {
      toast('The USB drive could not be followed.', 'See how it went in the Queue.', { tone: 'warn' });
    } else if (target.state === 'done') {
      toast('The USB drive is ready.', 'Start a new computer from it, from its boot menu (F12 on a Dell).');
    } else {
      toast('Could not make the USB drive.', await whyFailed(jobUrl, target), { tone: 'warn' });
    }
  }

  async function make() {
    const { drive, size } = drives.find((one) => one.drive === $('im-usb-drive').value);
    const computer = $('im-usb-pc').selectedOptions[0].textContent.replace(' (this computer)', '');

    $('im-usb-go').disabled = true;
    try {
      const { job } = await send('/api/imaging/boot/usb', {
        client: $('im-usb-pc').value,
        drive,
        size,
        only2023: Boolean($('im-usb-for').value),
      });
      dialog.close();
      follow(job, `${drive} on ${computer}`);
    } catch (error) {
      if (!error.cancelled) {
        showProblem(error.message);
      }
      drawButton();
    }
  }

  $('im-usb-pc').addEventListener('change', loadDrives);
  $('im-usb-drive').addEventListener('change', drawButton);
  $('im-usb-for').addEventListener('change', drawHow);
  $('im-usb-cancel').addEventListener('click', () => dialog.close());
  $('im-usb-go').addEventListener('click', make);

  I.openUsbWindow = open;
})();
