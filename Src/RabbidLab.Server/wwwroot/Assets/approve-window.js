// Imaging, New computers: the window that approves one, with its setup, its name and the disk to erase
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, panel, toast, get, send, say, oops, options } = R;

  const dialog = $('im-ap-dialog');
  const STARTED_FROM = { usb: 'the USB drive', iso: 'the ISO file', network: 'the network' };
  let computer = null;

  const disksOf = ({ disks }) => disks || [];

  function drawButton() {
    const needsDisk = disksOf(computer).length > 1 && !$('im-ap-disk').value;
    $('im-ap-go').disabled = !$('im-ap-setup').value || !$('im-ap-name').value.trim() || needsDisk;
  }

  // only a setup with an image can put windows on it
  function setupChoices({ setups, images }) {
    return setups.flatMap((setup) => {
      const image = images.find((one) => one.id === setup.image);
      return image ? [[setup.id, `${setup.name}, from ${image.name}`]] : [];
    });
  }

  function drawDisks() {
    const disks = disksOf(computer);
    const choices = disks.map((disk) => [disk.number, `Disk ${disk.number}: ${I.diskText(disk)}`]);
    $('im-ap-disk').innerHTML = options([['', 'Select the disk to erase'], ...choices]);
    for (const id of ['im-ap-disk', 'im-ap-disk-label']) {
      $(id).hidden = disks.length < 2;
    }

    const erased = disks.length === 1 ? `Everything on ${I.diskText(disks[0])} is erased. ` : '';
    $('im-ap-how').textContent = `${erased}The computer joins Devices with this name, already approved. `
      + 'Windows asks for its first account when it starts.';
  }

  async function open(wanted) {
    let setups;
    try {
      setups = setupChoices(await get('/api/imaging'));
    } catch (error) {
      oops(error);
      return;
    }

    computer = wanted;
    const model = I.modelOf(computer);
    const from = STARTED_FROM[computer.via] || 'the boot media';
    $('im-ap-title').textContent = `Approve ${computer.serial ? `serial ${computer.serial}` : model}`;
    $('im-ap-lead').textContent = `${model}, started from ${from}. Approving it erases its disk, puts Windows on it and runs the setup.`;
    $('im-ap-setup').innerHTML = options(setups.length ? setups : [['', 'No setup has an image']]);
    $('im-ap-name').value = '';
    drawDisks();
    say('im-ap-problem', setups.length ? '' : 'Select an image on a setup’s page first, under Setups.');
    drawButton();
    dialog.showModal();
    $('im-ap-name').focus();
  }

  async function approve() {
    const name = $('im-ap-name').value.trim().toUpperCase();
    const disk = $('im-ap-disk').value;
    const setup = $('im-ap-setup').selectedOptions[0];

    R.doing($('im-ap-go'), 'Approving');
    try {
      await send(`/api/imaging/new/${encodeURIComponent(computer.id)}/approve`, {
        setup: setup.value,
        name,
        disk: disk ? Number(disk) : null,
      });
      dialog.close();
      if (panel.is('newpc')) {
        panel.close();
      }
      toast(`${name} is approved.`, `It is being set up with ${setup.textContent}.`);
      await I.loadNewComputers();
    } catch (error) {
      if (!error.cancelled) {
        say('im-ap-problem', error.message);
      }
    }
    R.doing($('im-ap-go'));
    drawButton();
  }

  $('im-ap-go').addEventListener('click', approve);
  $('im-ap-cancel').addEventListener('click', () => dialog.close());
  $('im-ap-setup').addEventListener('change', drawButton);
  $('im-ap-disk').addEventListener('change', drawButton);
  $('im-ap-name').addEventListener('input', drawButton);
  $('im-ap-name').addEventListener('keydown', ({ key }) => {
    if (key === 'Enter' && !$('im-ap-go').disabled) {
      approve();
    }
  });

  I.openApprove = open;
})();
