// Your picture (Pictures.cs, /api/me/picture): by your name in the top bar and the account menu, on Settings, Account where you choose it, and kept in this browser for the sign-in page's Welcome back.
(() => {
  const R = window.RabbidLab;
  const { $, get, send, toast } = R;
  if (!$('acc-pic-source')) return;

  const LAST = 'rabbidlab.lastperson';
  const SIDE = 256; // a chosen picture is cropped to a square this size
  const MOST = 96 * 1024; // as Pictures.cs allows
  let me = null; // who is signed in
  let mine = null; // /api/me/picture: source, cloud, own, picture

  // This browser remembers the last person who signed in on it: their name, how they sign in and their picture. The sign-in page reads it there, so the server is never asked for anyone's picture by someone who has not signed in.
  const remember = () => {
    if (!me) return;
    try {
      localStorage.setItem(LAST, JSON.stringify({ name: $('acc-name').textContent || me.username, user: me.username, source: me.source, picture: mine?.picture || '' }));
    } catch { /* private browsing: the sign-in page stays plain */ }
  };
  // Signing out by hand forgets them here. Being signed out automatically does so in console.js (toSignIn).
  const forget = () => { try { localStorage.removeItem(LAST); } catch { /* nothing was kept */ } };

  const show = () => {
    const picture = mine?.picture || '';
    for (const id of ['avatar', 'avatar-big', 'acc-pic']) {
      const el = $(id);
      el.classList.toggle('has-pic', !!picture);
      if (picture) el.style.setProperty('--pic', `url("${picture}")`);
      else el.style.removeProperty('--pic');
    }
    $('acc-pic').textContent = $('avatar').textContent;
    const from = [mine?.cloud && ['cloud', 'From Microsoft 365'], ['own', 'My own picture'], ['none', 'No picture']].filter(Boolean);
    $('acc-pic-source').innerHTML = from.map(([k, t]) => `<option value="${k}"${k === mine?.source ? ' selected' : ''}>${t}</option>`).join('');
    $('acc-pic-choose').hidden = mine?.source !== 'own';
    $('acc-pic-about').textContent = mine?.source === 'cloud' ? 'The picture you have in Teams and Outlook. It follows changes there.'
      : mine?.source === 'own' ? 'A picture you chose here. Only this console uses it.' : 'Your initials are shown.';
  };
  const took = (answer) => {
    mine = answer;
    show();
    remember();
  };
  const read = async () => {
    try {
      took(await get('/api/me/picture'));
    } catch {
      remember(); // their name is still worth greeting them by
    }
  };
  const save = async (body, said) => {
    try {
      took(await send('/api/me/picture', body));
      toast(said);
    } catch (err) {
      show();
      toast('Could not change your picture.', err.message, { tone: 'warn' });
    }
  };

  // A chosen file is cropped to a square from its middle and made small enough to keep.
  // The file is read as a data URL: the page's content security policy lets pictures come from the server or from data, nothing else.
  const squared = (file) => new Promise((done, failed) => {
    const img = new Image();
    const reader = new FileReader();
    reader.onerror = () => failed(new Error('That file could not be read.'));
    reader.onload = () => { img.src = reader.result; };
    img.onload = () => {
      const side = Math.min(img.naturalWidth, img.naturalHeight);
      if (!side) return failed(new Error('That file is not a picture.'));
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = SIDE;
      canvas.getContext('2d').drawImage(img, (img.naturalWidth - side) / 2, (img.naturalHeight - side) / 2, side, side, 0, 0, SIDE, SIDE);
      for (const quality of [0.86, 0.72, 0.58, 0.44]) {
        const data = canvas.toDataURL('image/jpeg', quality);
        if (data.length * 0.75 < MOST) return done(data);
      }
      return failed(new Error('That picture could not be made small enough.'));
    };
    img.onerror = () => failed(new Error('That file is not a picture.'));
    reader.readAsDataURL(file);
  });

  $('acc-pic-source').addEventListener('change', () => {
    const source = $('acc-pic-source').value;
    if (source === 'own' && !mine?.own) return $('acc-pic-file').click(); // nothing chosen yet: choose one first
    return save({ source }, source === 'none' ? 'Your picture was removed.' : 'Your picture was changed.');
  });
  $('acc-pic-choose').addEventListener('click', () => $('acc-pic-file').click());
  $('acc-pic-file').addEventListener('change', async () => {
    const [file] = $('acc-pic-file').files;
    $('acc-pic-file').value = '';
    if (!file) return show();
    try {
      await save({ source: 'own', picture: await squared(file) }, 'Your picture was changed.');
    } catch (err) {
      show();
      toast('Could not use that picture.', err.message, { tone: 'warn' });
    }
  });
  // Cancelling the file window leaves the box on My own picture with nothing chosen: put it back.
  $('acc-pic-file').addEventListener('cancel', show);
  for (const id of ['signout', 'idle-out']) $(id)?.addEventListener('click', forget);
  // The console says who is signed in just before it writes their name on the page, so this waits a moment for the name.
  document.addEventListener('rabbidlab:me', (e) => { me = e.detail; setTimeout(read, 0); });
})();
