// your picture, in the top bar, the account menu and on Settings, Account, where it's chosen
(() => {
  const R = window.RabbidLab;
  const { $, get, send, toast } = R;

  const SIDE = 256;
  const MOST_BYTES = 96 * 1024; // what the server takes
  const QUALITIES = [0.86, 0.72, 0.58, 0.44];

  const ABOUT = {
    cloud: 'The picture you have in Teams and Outlook. It follows changes there.',
    own: 'A picture you chose here. Only this console uses it.',
    none: 'Your initials are shown.',
  };

  let mine = null; // { source, cloud, own, picture }

  function draw() {
    const { source, picture } = mine;
    for (const id of ['avatar', 'avatar-big', 'acc-pic']) {
      const element = $(id);
      element.classList.toggle('has-pic', !!picture);
      if (picture) {
        element.style.setProperty('--pic', `url("${picture}")`);
      } else {
        element.style.removeProperty('--pic');
      }
    }

    const choices = [
      mine.cloud && ['cloud', 'From Microsoft 365'],
      ['own', 'My own picture'],
      ['none', 'No picture'],
    ].filter(Boolean);
    $('acc-pic').textContent = $('avatar').textContent;
    $('acc-pic-source').innerHTML = R.options(choices, source);
    $('acc-pic-choose').hidden = source !== 'own';
    $('acc-pic-about').textContent = ABOUT[source];
  }

  async function read() {
    try {
      mine = await get('/api/me/picture');
      draw();
    } catch {
      // the initials stay
    }
  }

  async function save(change, done) {
    try {
      mine = await send('/api/me/picture', change);
      toast(done);
    } catch (error) {
      toast('Could not change your picture.', error.message, { tone: 'warn' });
    }
    draw();
  }

  // --- a file from this computer ---
  async function readImage(file) {
    try {
      return await window.createImageBitmap(file);
    } catch {
      throw new Error('That file is not a picture.');
    }
  }

  // the middle of it, small enough for the server
  async function toSquare(file) {
    const image = await readImage(file);
    const side = Math.min(image.width, image.height);
    const canvas = document.createElement('canvas');
    canvas.width = SIDE;
    canvas.height = SIDE;
    canvas.getContext('2d').drawImage(image, (image.width - side) / 2, (image.height - side) / 2, side, side, 0, 0, SIDE, SIDE);

    for (const quality of QUALITIES) {
      const picture = canvas.toDataURL('image/jpeg', quality);
      // base64 is a third longer than what's in it
      if (picture.length * 0.75 < MOST_BYTES) {
        return picture;
      }
    }
    throw new Error('That picture could not be made small enough.');
  }

  async function saveFile(file) {
    try {
      await save({ source: 'own', picture: await toSquare(file) }, 'Your picture was changed.');
    } catch (error) {
      draw();
      toast('Could not use that picture.', error.message, { tone: 'warn' });
    }
  }

  const chooseFile = () => $('acc-pic-file').click();

  $('acc-pic-choose').addEventListener('click', chooseFile);
  $('acc-pic-source').addEventListener('change', () => {
    const source = $('acc-pic-source').value;
    if (source === 'own' && !mine.own) {
      chooseFile();
      return;
    }
    save({ source }, source === 'none' ? 'Your picture was removed.' : 'Your picture was changed.');
  });

  $('acc-pic-file').addEventListener('change', () => {
    const [file] = $('acc-pic-file').files;
    // so the same file can be chosen again
    $('acc-pic-file').value = '';
    if (file) {
      saveFile(file);
    }
  });
  // the box says My own picture by now, and there is none
  $('acc-pic-file').addEventListener('cancel', draw);

  // the initials are written right after this event
  document.addEventListener('rabbidlab:me', () => setTimeout(read));
})();
