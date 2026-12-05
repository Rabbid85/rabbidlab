// The recovery file, in Settings, Devices (Recovery.cs): this server's identity and every computer's uninstall code in
// one file encrypted with a passphrase, made here and restored here into a server that was built again.
(() => {
  const R = window.RabbidLab;
  const { $, has, toast, send, get, say, when } = R;
  if (!$('rc-make')) return;

  let min = 12;
  // Under Make a recovery file: when one was last made, and how the computers have changed since.
  const load = async () => {
    if (!has('seats.recovery')) return;
    try {
      const s = await get('/api/recovery');
      min = s.minPassphrase || 12;
      $('rc-last').textContent = !s.at ? 'None has been made yet.'
        : `Last made ${when(s.at)} by ${s.by || 'someone'}, with ${s.computers} computer${s.computers === 1 ? '' : 's'}.${s.now !== s.computers ? ` There are ${s.now} now: make a new one.` : ''}`;
    } catch {
      $('rc-last').textContent = '';
    }
  };
  document.addEventListener('rabbidlab:show', (e) => { if (e.detail[0] === 'settings') load(); });
  document.addEventListener('rabbidlab:me', load);

  // --- Make: a passphrase, twice, then the file is saved by the browser ------------------------------------------------
  $('rc-make').addEventListener('click', () => {
    $('rc-pass').value = $('rc-pass2').value = '';
    $('rc-pass').placeholder = `At least ${min} characters`;
    say('rc-make-problem', '');
    $('rc-make-dialog').showModal();
    $('rc-pass').focus();
  });
  $('rc-make-cancel').addEventListener('click', () => $('rc-make-dialog').close());
  for (const id of ['rc-pass', 'rc-pass2']) $(id).addEventListener('keydown', (e) => { if (e.key === 'Enter') $('rc-make-go').click(); });
  $('rc-make-go').addEventListener('click', async () => {
    const [a, b] = [$('rc-pass').value, $('rc-pass2').value];
    if (a.length < min) { say('rc-make-problem', `Enter a passphrase of at least ${min} characters.`); $('rc-pass').focus(); return; }
    if (a !== b) { say('rc-make-problem', 'The two passphrases are not the same.'); $('rc-pass2').focus(); return; }
    $('rc-make-go').disabled = true;
    try {
      const made = await send('/api/recovery/make', { passphrase: a });
      const link = document.createElement('a');
      link.href = URL.createObjectURL(new Blob([made.file], { type: 'application/json' }));
      link.download = made.name;
      document.body.append(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(link.href), 30000);
      $('rc-make-dialog').close();
      $('rc-pass').value = $('rc-pass2').value = '';
      toast('Recovery file downloaded.', 'Keep it and its passphrase somewhere other than this server.');
      load();
    } catch (e) {
      if (!e.cancelled) say('rc-make-problem', e.message);
    }
    $('rc-make-go').disabled = false;
  });

  // --- Restore: the file, what it is, its passphrase -------------------------------------------------------------------
  let text = ''; // the chosen file's text
  $('rc-restore').addEventListener('click', () => {
    text = '';
    $('rc-file').value = '';
    $('rc-open').value = '';
    $('rc-what').textContent = 'No file chosen.';
    $('rc-restore-go').disabled = true;
    say('rc-restore-problem', '');
    $('rc-restore-dialog').showModal();
  });
  $('rc-restore-cancel').addEventListener('click', () => $('rc-restore-dialog').close());
  $('rc-file').addEventListener('change', async () => {
    const file = $('rc-file').files[0];
    text = '';
    $('rc-restore-go').disabled = true;
    say('rc-restore-problem', '');
    if (!file) return;
    if (file.size > 20 * 1024 * 1024) { $('rc-what').textContent = 'No file chosen.'; say('rc-restore-problem', 'That file is too large to be a recovery file.'); return; }
    try {
      const read = await file.text();
      // What the file says of itself, before its passphrase: which server made it, when, and how many computers.
      const it = await send('/api/recovery/look', { file: read });
      text = read;
      $('rc-what').textContent = `${file.name}: made ${when(it.made)} on ${it.server}, with ${it.computers} computer${it.computers === 1 ? '' : 's'}.`;
      $('rc-restore-go').disabled = false;
      $('rc-open').focus();
    } catch (e) {
      $('rc-what').textContent = 'No file chosen.';
      say('rc-restore-problem', e.message);
    }
  });
  $('rc-open').addEventListener('keydown', (e) => { if (e.key === 'Enter' && !$('rc-restore-go').disabled) $('rc-restore-go').click(); });
  $('rc-restore-go').addEventListener('click', async () => {
    if (!text) return;
    if (!$('rc-open').value) { say('rc-restore-problem', "Enter the file's passphrase."); $('rc-open').focus(); return; }
    $('rc-restore-go').disabled = true;
    try {
      const done = await send('/api/recovery/restore', { file: text, passphrase: $('rc-open').value });
      $('rc-restore-dialog').close();
      $('rc-open').value = '';
      text = '';
      toast('Recovery file restored.', `${done.added} computer${done.added === 1 ? '' : 's'} added${done.here ? `, ${done.here} already here` : ''}.${done.added ? ` ${done.added === 1 ? 'It shows' : 'They show'} as offline until ${done.added === 1 ? 'its client checks' : 'their clients check'} in.` : ''}`);
      load();
    } catch (e) {
      if (!e.cancelled) say('rc-restore-problem', e.message);
      $('rc-restore-go').disabled = false;
    }
  });
})();
