// The top of a page: how it's doing beside its name, its numbers, what New makes, and the way back.
(() => {
  const R = window.RabbidLab;
  const { $, esc, svg } = R;

  // a word or two in a color, no text hides it
  function topState(element, text, tone = '', hint = '') {
    element.hidden = !text;
    element.className = `ptop-state${tone ? ` ${tone}` : ''}`;
    if (element.textContent !== text) {
      element.textContent = text;
    }
    if (hint) {
      element.dataset.tip = hint;
    } else {
      delete element.dataset.tip;
    }
  }

  // red above zero when it counts what went wrong
  function num(element, number, isWrong = false) {
    element.textContent = number;
    element.parentElement.classList.toggle('bad', isWrong && number > 0);
  }

  function newLabel(button, icon, text) {
    if (!button) {
      return;
    }
    button.innerHTML = `${svg(icon)}<span>${esc(text)}</span>`;
    delete button.dataset.tip;
  }

  function backLink(name, attributes = '') {
    return `
      <button type="button" class="backlink" ${attributes}>
        ${svg('back')}
        <span>Back to ${esc(name)}</span>
      </button>`;
  }

  // a window that was opened from another one gets it on top
  function wayBack(id, name, goBack) {
    const dialog = $(id);
    dialog.querySelector(':scope > .backlink')?.remove();
    if (name) {
      dialog.insertAdjacentHTML('afterbegin', backLink(name));
      dialog.querySelector(':scope > .backlink').addEventListener('click', goBack);
    }
  }

  Object.assign(R, { topState, num, newLabel, backLink, wayBack });
})();
