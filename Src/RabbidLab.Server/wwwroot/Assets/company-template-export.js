// Settings, Company templates: Export, what the file is called and whether the installers go in it
(() => {
  const R = window.RabbidLab;
  const T = R.companyTemplates;
  const { $, esc, svg, get, send, toast, formPart } = R;

  const page = $('ct-edit');
  const MEGABYTE = 1024 * 1024;
  const GIGABYTE = 1024 * MEGABYTE;

  // { template, file, withInstallers, packages, problem }, packages is null until the server looked for the files
  let exported = null;

  const sizeText = (bytes) => (bytes >= GIGABYTE
    ? `${(bytes / GIGABYTE).toFixed(1)} GB`
    : `${Math.max(1, Math.round(bytes / MEGABYTE))} MB`);
  const againButton = `<div><button type="button" class="small" data-ct-again>${svg('refresh')}Check again</button></div>`;

  // --- the installers ---
  function packageRow({ name, size, problem }) {
    return `
      <div>
        <span class="pic small">${svg('box')}</span>
        <b>${esc(name)}</b>
        <span class="${problem ? 'bad' : 'muted'}">${esc(problem || sizeText(size))}</span>
      </div>`;
  }

  function installersHtml() {
    const { packages, withInstallers, problem } = exported;
    if (problem) {
      return `<p class="hint problem">${esc(problem)}</p>${againButton}`;
    }
    if (!packages.length) {
      return '<p class="jb-more">None of the packages in this template has an installer on a share.</p>';
    }

    const missing = packages.filter((item) => item.problem).length;
    const total = packages.reduce((sum, item) => sum + item.size, 0);
    let hint = '';
    if (!withInstallers) {
      hint = '<p class="hint">The packages go in the file without their installers. Copy those to the next company yourself.</p>';
    } else if (missing) {
      const which = missing === 1 ? 'this package' : 'these packages';
      hint = `<p class="hint">Fix ${which}, or clear Include the installers.</p>${againButton}`;
    }
    return `
      <label class="ct-with">
        <input type="checkbox" data-ct-with${withInstallers ? ' checked' : ''}>
        <span>Include the installers${missing ? '' : ` (${sizeText(total)})`}</span>
      </label>
      <div class="ct-apps${withInstallers ? '' : ' off'}">${packages.map(packageRow).join('')}</div>
      ${hint}`;
  }

  // nothing can be exported with installers we can't read
  function isBlocked() {
    const { packages, withInstallers, problem } = exported;
    const isWaiting = !packages && !problem;
    const isMissing = !!problem || !!packages?.some((item) => item.problem);
    return isWaiting || (withInstallers && isMissing);
  }

  function drawInstallers() {
    if (exported.packages || exported.problem) {
      $('ct-inst').innerHTML = installersHtml();
    } else {
      R.skeleton($('ct-inst'), 'rows', 2);
    }
    page.querySelector('[data-ct-export]').disabled = isBlocked();
  }

  async function lookForInstallers() {
    const mine = exported;
    mine.packages = null;
    mine.problem = '';
    drawInstallers();
    try {
      mine.packages = await get(T.urlOf(mine.template, '/installers'));
    } catch (error) {
      mine.problem = error.message;
    }
    if (exported === mine) {
      drawInstallers();
    }
  }

  // --- the page ---
  T.openExport = (template) => {
    exported = { template, file: template.name, withInstallers: true, packages: null, problem: '' };
    const keys = T.withNeeds(template.picks);
    const hasPackages = T.data().things.some((thing) => thing.kind === 'app' && keys.has(thing.key));
    const installers = formPart(
      2,
      'Installers',
      '<div class="ct-inst" id="ct-inst"></div>',
      'The files your software packages install from.',
    );
    const file = `
      <div class="ct-file">
        <input data-ct-name value="${esc(exported.file)}" maxlength="80" aria-label="File name" autocomplete="off" spellcheck="false">
        <span>.rabbidlab</span>
      </div>`;
    page.innerHTML = `
      ${T.headHtml({
        title: `Export ${template.name}`,
        backTo: 'Company templates',
        backAttribute: 'data-ct-leave',
        buttons: '<button type="button" data-ct-leave>Cancel</button><button type="button" class="primary" data-ct-export>Export</button>',
        problemId: 'ct-e-problem',
      })}
      <div class="jb-epage">
        <div class="jb-emain">
          ${formPart(1, 'File name', file)}
          ${hasPackages ? installers : ''}
        </div>
        ${T.sideHtml(T.questionsHtml(keys))}
      </div>`;
    if (hasPackages) {
      lookForInstallers();
    }
  };

  T.isExporting = () => !!exported;
  T.closeExport = () => {
    exported = null;
  };

  async function download(button) {
    const mine = exported;
    R.say('ct-e-problem', '');
    R.doing(button, 'Exporting');
    try {
      const { file, link } = await send(T.urlOf(mine.template, '/export'), { file: mine.file, installers: mine.withInstallers });
      const anchor = document.createElement('a');
      anchor.href = link;
      anchor.download = '';
      anchor.click();
      toast(`${file} is downloading.`);
      // they may be somewhere else by now
      if (exported === mine) {
        T.go();
      }
    } catch (error) {
      if (exported === mine) {
        R.doing(button);
        T.sayProblem('ct-e-problem', error.cancelled ? '' : error.message);
      } else if (!error.cancelled) {
        toast(`${mine.template.name} was not exported.`, error.message, { tone: 'warn' });
      }
    }
  }

  // --- clicks ---
  page.addEventListener('input', ({ target }) => {
    if (target.matches('[data-ct-name]')) {
      exported.file = target.value;
    }
  });

  page.addEventListener('change', ({ target }) => {
    if (target.matches('[data-ct-with]')) {
      exported.withInstallers = target.checked;
      drawInstallers();
    }
  });

  page.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-ct-export]');
    if (button) {
      download(button);
    } else if (target.closest('[data-ct-again]')) {
      lookForInstallers();
    }
  });
})();
