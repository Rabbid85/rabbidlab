// Are you sure: what happens, and a button that does it.
(() => {
  const R = window.RabbidLab;
  const { $ } = R;
  let run = null;
  let wanted = '';

  // code is shown as it will run, type has to be typed first, safe is a plain button, info only has the one
  function sure(title, lead, button, then, { code = '', safe = false, type = '', info = false } = {}) {
    run = then;
    wanted = type.toLowerCase();
    $('sure-title').textContent = title;
    $('sure-lead').textContent = lead;
    $('sure-code').textContent = code;
    $('sure-code').hidden = !code;
    $('sure-type').hidden = !type;
    $('sure-type-label').textContent = `Type ${type} to confirm`;
    $('sure-typed').value = '';
    $('sure-cancel').hidden = info;
    $('sure-go').textContent = button;
    $('sure-go').className = safe ? 'primary' : 'danger solid';
    $('sure-go').disabled = !!type;
    $('sure-dialog').showModal();
    if (type) {
      $('sure-typed').focus();
    }
  }

  $('sure-typed').addEventListener('input', () => {
    $('sure-go').disabled = $('sure-typed').value.trim().toLowerCase() !== wanted;
  });
  $('sure-typed').addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      $('sure-go').click();
    }
  });
  $('sure-cancel').addEventListener('click', () => $('sure-dialog').close());
  $('sure-go').addEventListener('click', () => {
    $('sure-dialog').close();
    run?.();
  });

  R.sure = sure;
})();
