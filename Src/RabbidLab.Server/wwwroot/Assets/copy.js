// Copying to the clipboard: boxes with a line to copy, small Copy buttons, and copyText for menus.
(() => {
  const R = window.RabbidLab;
  const { svg, toast } = R;
  const SHOWN_FOR = 2000;

  // browsers have no clipboard over plain http, the old way still works there
  function copyOldWay(text) {
    const box = document.createElement('textarea');
    box.value = text;
    // nothing behind an open window can be selected
    const windows = document.querySelectorAll('dialog:modal');
    (windows[windows.length - 1] || document.body).append(box);
    box.select();
    const isDone = document.execCommand('copy');
    box.remove();
    return isDone;
  }

  async function isCopied(text) {
    try {
      await navigator.clipboard.writeText(text);
      return true;
    } catch {
      return copyOldWay(text);
    }
  }

  function sayHow(tell = toast) {
    tell('Could not copy to the clipboard.', 'Select the text and press Ctrl+C.', { tone: 'warn' });
  }

  async function copyText(text, what, next = '', tell = toast) {
    if (await isCopied(text)) {
      tell(`Copied ${what}.`, next);
    } else {
      sayHow(tell);
    }
  }

  // copies what stands in one element, and another one says so for a moment
  async function copyFrom(element, words) {
    words.dataset.before ??= words.innerHTML;
    const isDone = await isCopied(element.textContent);
    if (!isDone) {
      getSelection().selectAllChildren(element);
    }

    words.textContent = isDone ? 'Copied' : 'Press Ctrl+C';
    setTimeout(() => {
      words.innerHTML = words.dataset.before;
    }, SHOWN_FOR);
    return isDone;
  }

  async function copyBox(box) {
    const isDone = await copyFrom(box.querySelector('code'), box.querySelector('i span'));
    box.classList.toggle('done', isDone);
    setTimeout(() => box.classList.remove('done'), SHOWN_FOR);
  }

  for (const box of document.querySelectorAll('.copybox')) {
    box.addEventListener('click', () => copyBox(box));
    box.addEventListener('keydown', (event) => {
      if (event.key === 'Enter' || event.key === ' ') {
        event.preventDefault();
        copyBox(box);
      }
    });
  }

  function copyButton(text) {
    return `
      <button type="button" class="ds-btn ds-ibtn" data-copy="${R.esc(text)}" data-tip="Copy" aria-label="Copy">
        ${svg('copy')}
      </button>`;
  }

  // the icon is a tick for a moment
  document.addEventListener('click', async (event) => {
    const button = event.target.closest('[data-copy]');
    if (!button) {
      return;
    }

    if (await isCopied(button.dataset.copy)) {
      button.innerHTML = svg('check');
      setTimeout(() => {
        button.innerHTML = svg('copy');
      }, SHOWN_FOR);
    } else {
      sayHow();
    }
  });

  Object.assign(R, { copyText, copyFrom, copyButton });
})();
