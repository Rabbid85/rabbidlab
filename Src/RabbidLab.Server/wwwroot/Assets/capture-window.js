// Imaging, Images: the window that captures an image from a reference computer
(() => {
  const R = window.RabbidLab;
  const I = R.imaging;
  const { $, toast, get, send, say, oops, options, sameText } = R;

  const dialog = $('im-cap-dialog');
  const NO_BOOT_IMAGE = 'Capturing uses the boot image, which has not been made for this version yet. Download it once under Boot media, then capture.';

  let computers = [];

  const pickedComputer = () => computers.find((computer) => computer.id === $('im-cap-pc').value);

  // sysprep resets windows, so a real computer takes typing its name
  function draw() {
    const picked = pickedComputer();
    const needsTyping = Boolean(picked && !picked.isVirtual);
    const isTyped = !needsTyping || sameText($('im-cap-type').value.trim(), picked.computer);

    $('im-cap-sure').hidden = !needsTyping;
    $('im-cap-sure-label').textContent = picked ? `Type ${picked.computer} to confirm` : '';
    $('im-cap-go').disabled = !picked || !isTyped || !$('im-cap-name').value.trim();
  }

  function choiceOf({ id, computer, model, isVirtual }) {
    const kind = isVirtual ? 'a virtual machine' : model;
    return [id, kind ? `${computer}, ${kind}` : computer];
  }

  // virtual machines are first, the first one is picked already
  function computerOptions() {
    if (!computers.length) {
      return options([['', 'No computers online']]);
    }
    const choices = computers.map(choiceOf);
    return options(computers[0].isVirtual ? choices : [['', 'Select a computer'], ...choices]);
  }

  async function open() {
    try {
      computers = await get('/api/imaging/images/from');
    } catch (error) {
      oops(error);
      return;
    }

    const { folder, ready } = I.images();
    $('im-cap-pc').innerHTML = computerOptions();
    $('im-cap-name').value = '';
    $('im-cap-type').value = '';
    $('im-cap-lead').textContent = 'The reference computer is generalized with Sysprep, then restarts into Rabbid Lab imaging, '
      + `which captures its drive to ${folder}.`;
    say('im-cap-problem', ready ? '' : NO_BOOT_IMAGE);
    draw();
    dialog.showModal();
  }

  async function capture() {
    const { id, computer } = pickedComputer();
    const name = $('im-cap-name').value.trim();

    $('im-cap-go').disabled = true;
    try {
      await send('/api/imaging/images/capture', { client: id, name, confirm: $('im-cap-type').value });
      dialog.close();
      toast(`Capturing ${name} from ${computer}.`, 'Its progress is in the list.');
      await I.loadImages();
    } catch (error) {
      if (!error.cancelled) {
        say('im-cap-problem', error.message);
      }
      draw();
    }
  }

  for (const id of ['im-cap-pc', 'im-cap-name', 'im-cap-type']) {
    $(id).addEventListener('input', draw);
  }
  $('im-img-new').addEventListener('click', open);
  $('im-cap-cancel').addEventListener('click', () => dialog.close());
  $('im-cap-go').addEventListener('click', capture);
})();
