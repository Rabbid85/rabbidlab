// Settings > Devices, the recovery file: what a rebuilt server needs to get its computers back
(() => {
  const R = window.RabbidLab;
  const { $, count, doing, get, has, say, send, toast, when } = R;

  const MAX_FILE = 20 * 1024 * 1024;
  let minLength = 12;
  let chosen = ''; // the file's text once we know it's a recovery file

  // --- when the last one was made ---
  function lastText(last) {
    if (!last.at) {
      return 'None has been made yet.';
    }
    const made = `Last made ${when(last.at)} by ${R.personName(last.by) || 'someone'}, with ${count(last.computers, 'computer')}.`;
    return last.now === last.computers ? made : `${made} There are ${last.now} now: make a new one.`;
  }

  async function load() {
    if (!has('seats.recovery')) {
      return;
    }

    try {
      const last = await get('/api/recovery');
      minLength = last.minPassphrase;
      $('rc-last').textContent = lastText(last);
    } catch {
      $('rc-last').textContent = '';
    }
  }

  document.addEventListener('rabbidlab:me', load);
  document.addEventListener('rabbidlab:show', (event) => {
    if (event.detail[0] === 'settings') {
      load();
    }
  });

  // Enter does what the button does
  function enterPresses(box, button) {
    $(box).addEventListener('keydown', (event) => {
      if (event.key === 'Enter' && !$(button).disabled) {
        $(button).click();
      }
    });
  }

  // --- making one ---
  function openMake() {
    $('rc-pass').value = '';
    $('rc-pass2').value = '';
    $('rc-pass').placeholder = `At least ${minLength} characters`;
    say('rc-make-problem', '');
    $('rc-make-dialog').showModal();
    $('rc-pass').focus();
  }

  async function make() {
    const passphrase = $('rc-pass').value;
    if (passphrase.length < minLength) {
      say('rc-make-problem', `Enter a passphrase of at least ${minLength} characters.`);
      $('rc-pass').focus();
      return;
    }
    if (passphrase !== $('rc-pass2').value) {
      say('rc-make-problem', 'The two passphrases are not the same.');
      $('rc-pass2').focus();
      return;
    }

    doing($('rc-make-go'), 'Making');
    try {
      const made = await send('/api/recovery/make', { passphrase });
      R.saveFile(made.name, [made.file], 'application/json');
      $('rc-make-dialog').close();
      toast('Recovery file downloaded.', 'Keep it and its passphrase somewhere other than this server.');
      load();
    } catch (error) {
      if (!error.cancelled) {
        say('rc-make-problem', error.message);
      }
    }
    doing($('rc-make-go'));
  }

  // the passphrase doesn't stay behind in a closed window
  $('rc-make-dialog').addEventListener('close', () => {
    $('rc-pass').value = '';
    $('rc-pass2').value = '';
  });
  $('rc-make').addEventListener('click', openMake);
  $('rc-make-cancel').addEventListener('click', () => $('rc-make-dialog').close());
  $('rc-make-go').addEventListener('click', make);
  enterPresses('rc-pass', 'rc-make-go');
  enterPresses('rc-pass2', 'rc-make-go');

  // --- restoring from one ---
  function forgetFile() {
    chosen = '';
    $('rc-what').textContent = 'No file chosen.';
    $('rc-restore-go').disabled = true;
    say('rc-restore-problem', '');
  }

  function openRestore() {
    forgetFile();
    $('rc-file').value = '';
    $('rc-restore-dialog').showModal();
  }

  // the server can tell whose file it is without the passphrase
  async function chooseFile() {
    const [file] = $('rc-file').files;
    forgetFile();
    if (!file) {
      return;
    }
    if (file.size > MAX_FILE) {
      say('rc-restore-problem', 'That file is too large to be a recovery file.');
      return;
    }

    try {
      const text = await file.text();
      const about = await send('/api/recovery/look', { file: text });
      if ($('rc-file').files[0] !== file) {
        return;
      }

      chosen = text;
      $('rc-what').textContent = `${file.name}: made ${when(about.made)} on ${about.server}, with ${count(about.computers, 'computer')}.`;
      $('rc-restore-go').disabled = false;
      $('rc-open').focus();
    } catch (error) {
      say('rc-restore-problem', error.message);
    }
  }

  function restoredText({ added, here }) {
    const already = here ? `, ${here} already here` : '';
    const text = `${count(added, 'computer')} added${already}.`;
    if (!added) {
      return text;
    }
    const wait = added === 1 ? 'It shows as offline until its client checks in.' : 'They show as offline until their clients check in.';
    return `${text} ${wait}`;
  }

  async function restore() {
    const passphrase = $('rc-open').value;
    if (!passphrase) {
      say('rc-restore-problem', "Enter the file's passphrase.");
      $('rc-open').focus();
      return;
    }

    doing($('rc-restore-go'), 'Restoring');
    try {
      const restored = await send('/api/recovery/restore', { file: chosen, passphrase });
      $('rc-restore-dialog').close();
      toast('Recovery file restored.', restoredText(restored));
      load();
    } catch (error) {
      if (!error.cancelled) {
        say('rc-restore-problem', error.message);
      }
    }
    doing($('rc-restore-go'));
  }

  $('rc-restore-dialog').addEventListener('close', () => {
    $('rc-open').value = '';
  });
  $('rc-restore').addEventListener('click', openRestore);
  $('rc-restore-cancel').addEventListener('click', () => $('rc-restore-dialog').close());
  $('rc-file').addEventListener('change', chooseFile);
  $('rc-restore-go').addEventListener('click', restore);
  enterPresses('rc-open', 'rc-restore-go');
})();
