// the Set up manually window: a script their admin runs, then the two IDs it prints
(() => {
  const R = window.RabbidLab;
  const { $, svg, send, toast } = R;
  const { cloud } = R;

  const ID = /^\s*[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\s*$/i;
  const COPIED_FOR = 2000;
  let dialog = null;

  function idField(id, label) {
    return `
      <div>
        <label for="${id}">${label}</label>
        <input class="ds-input" id="${id}" maxlength="40" placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
          autocomplete="off" spellcheck="false">
      </div>`;
  }

  // the i sits tight against the code, pre keeps every space
  const windowHtml = () => `
    <h2 id="cl-m-title">Set up manually</h2>
    <p class="dialog-lead">Run this once in PowerShell, on any computer, and sign in as a Privileged Role Administrator or a Global Administrator. It makes the app registration and prints two IDs. Rabbid Lab never sees the sign-in.</p>
    <div class="copybox cl-script" tabindex="0" role="button" aria-label="Copy the script">
      <code class="cmd"></code>
      <i>${svg('copy')}<span>Click to copy</span></i>
    </div>
    <div class="cl-ids">
      ${idField('cl-m-tenant', 'Tenant ID')}
      ${idField('cl-m-app', 'App ID')}
    </div>
    <div class="dialog-foot">
      <button type="button" data-cl-m-back>Back</button>
      <button type="button" class="primary" data-cl-m-go disabled>Check and connect</button>
    </div>`;

  async function copyScript() {
    const box = dialog.querySelector('.copybox');
    const code = box.querySelector('code');
    const label = box.querySelector('i span');
    try {
      await navigator.clipboard.writeText(code.textContent);
      label.textContent = 'Copied';
      box.classList.add('done');
    } catch {
      getSelection().selectAllChildren(code);
      label.textContent = 'Press Ctrl+C';
    }
    setTimeout(() => {
      label.textContent = 'Click to copy';
      box.classList.remove('done');
    }, COPIED_FOR);
  }

  function setReady() {
    const isReady = ID.test($('cl-m-tenant').value) && ID.test($('cl-m-app').value);
    dialog.querySelector('[data-cl-m-go]').disabled = !isReady;
  }

  async function check(button) {
    R.doing(button, 'Checking');
    try {
      await send('/api/cloud/manual', { tenant: $('cl-m-tenant').value.trim(), app: $('cl-m-app').value.trim() });
      dialog.close();
      cloud.connect.setAway(false);
      await cloud.connect.readAndPoll();
    } catch (error) {
      if (!error.cancelled) {
        toast('Could not check the app.', error.message, { tone: 'warn' });
      }
    }
    R.doing(button);
    setReady();
    cloud.draw();
  }

  function makeWindow() {
    dialog = document.createElement('dialog');
    dialog.className = 'dialog cl-manual';
    dialog.setAttribute('aria-labelledby', 'cl-m-title');
    dialog.innerHTML = windowHtml();
    document.body.append(dialog);
    dialog.addEventListener('input', setReady);
    dialog.addEventListener('click', (event) => {
      if (event.target.closest('.copybox')) {
        copyScript();
      } else if (event.target.closest('[data-cl-m-back]')) {
        dialog.close();
      } else if (event.target.closest('[data-cl-m-go]')) {
        check(event.target.closest('[data-cl-m-go]'));
      }
    });
    dialog.querySelector('.copybox').addEventListener('keydown', (event) => {
      if (event.key === 'Enter' || event.key === ' ') {
        event.preventDefault();
        copyScript();
      }
    });
  }

  cloud.openManual = async () => {
    if (!dialog) {
      makeWindow();
    }
    const code = dialog.querySelector('code');
    code.textContent = 'Getting the script…';
    dialog.showModal();
    try {
      code.textContent = (await send('/api/cloud/manual/script')).script;
    } catch (error) {
      code.textContent = `Could not get the script: ${error.message}`;
    }
  };
})();
