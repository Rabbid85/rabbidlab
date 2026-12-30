// Settings, Company templates, Import: choosing the file and uploading it
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const I = R.templateImport;
  const { $, esc, svg } = R;

  const page = $('ti-page');
  // the file on its way up: { name, percent, request }
  let upload = null;

  const dropBox = () => page.querySelector('.ti-drop');

  function draw() {
    const box = dropBox();
    if (!box) {
      return;
    }
    box.disabled = !!upload;
    if (!upload) {
      box.innerHTML = `${svg('upload')}<b>Choose a file</b><span>or drop it here</span>`;
      return;
    }
    const { name, percent } = upload;
    box.innerHTML = `
      ${svg('upload')}
      <b>${esc(name)}</b>
      <progress max="100" value="${percent}" aria-label="Upload"></progress>
      <span>${percent < 100 ? `Uploading, ${percent}%` : 'Reading the file'}</span>`;
  }

  I.openChoose = () => {
    page.innerHTML = `
      ${T.headHtml({
        title: 'Import',
        backTo: 'Company templates',
        backAttribute: 'data-ti-back',
        buttons: '<button type="button" data-ti-leave>Cancel</button>',
        problemId: 'ti-problem',
      })}
      <p class="ti-lead">Choose a file that Company templates exported. You see what is in it before anything is imported.</p>
      <button type="button" class="ti-drop"></button>
      <input type="file" id="ti-file" accept=".rabbidlab" hidden>`;
    draw();
  };

  function readJson(text) {
    try {
      return JSON.parse(text);
    } catch {
      return {};
    }
  }

  // fetch can't say how much has gone up, so it's the old way
  function send(file) {
    return new Promise((resolve, reject) => {
      const request = new XMLHttpRequest();
      upload = { name: file.name, percent: 0, request };
      request.open('POST', '/api/templates/import');
      const headers = { 'X-Rabbid-Lab': '1', 'Content-Type': 'application/octet-stream', ...R.previewHeaders };
      for (const [name, value] of Object.entries(headers)) {
        request.setRequestHeader(name, value);
      }

      request.upload.onprogress = ({ loaded, total }) => {
        upload.percent = Math.floor((loaded * 100) / total);
        draw();
      };
      request.onload = () => {
        const answer = readJson(request.responseText);
        if (request.status < 300) {
          resolve(answer);
        } else {
          reject(new Error(answer.error || `Server returned HTTP ${request.status}.`));
        }
      };
      request.onerror = () => reject(new Error('The upload did not reach the server.'));
      request.onabort = () => reject(Object.assign(new Error('Cancelled.'), { cancelled: true }));
      request.send(file);
      draw();
    });
  }

  async function choose(file) {
    if (!file || upload) {
      return;
    }
    R.say('ti-problem', '');
    try {
      const { id } = await send(file);
      upload = null;
      if (I.isOpen()) {
        T.go(`/import/${id}`);
      }
    } catch (error) {
      upload = null;
      draw();
      if (!error.cancelled && dropBox()) {
        T.sayProblem('ti-problem', error.message);
      }
    }
  }

  I.cancelUpload = () => upload?.request.abort();

  page.addEventListener('click', ({ target }) => {
    if (target.closest('.ti-drop')) {
      $('ti-file').click();
    }
  });

  page.addEventListener('change', ({ target }) => {
    if (target.id === 'ti-file') {
      const [file] = target.files;
      // so the same file can be chosen again
      target.value = '';
      choose(file);
    }
  });

  page.addEventListener('dragover', (event) => {
    if (dropBox()) {
      event.preventDefault();
      dropBox().classList.add('over');
    }
  });

  page.addEventListener('dragleave', ({ relatedTarget }) => {
    if (!page.contains(relatedTarget)) {
      dropBox()?.classList.remove('over');
    }
  });

  page.addEventListener('drop', (event) => {
    if (dropBox()) {
      event.preventDefault();
      dropBox().classList.remove('over');
      choose(event.dataTransfer.files[0]);
    }
  });
})();
