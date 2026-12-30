// the box you write discord text in. bold looks bold as you type.
// R.chattext.box(text, label, isLocked, end) is the box, with its formatting under it and end at the right of that
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;
  const { LINE_KINDS, tagOf, html, lineHtml } = R.chattext;

  // the browser's command, the icon and the name
  const TOOLS = [
    ['bold', 'bold', 'Bold'],
    ['italic', 'italic', 'Italic'],
    ['underline', 'underline', 'Underline'],
    ['strikeThrough', 'strike', 'Strikethrough'],
    ['subscript', 'eye-off', 'Spoiler'],
    ['superscript', 'code', 'Code'],
    ['link', 'link', 'Link'],
  ];
  const LIST_COMMANDS = { ul: 'insertUnorderedList', ol: 'insertOrderedList' };

  const command = (name, value) => document.execCommand(name, false, value);

  // --- drawing ---
  function formattingBar() {
    const kinds = LINE_KINDS.map(([tag, , name]) => `<option value="${tag}">${name}</option>`).join('');
    const tools = TOOLS.map(([name, icon, label]) => (
      `<button type="button" class="small" data-cht="${name}" aria-pressed="false">${svg(icon)}${label}</button>`
    )).join('');
    return `
      <div class="cht-bar" role="toolbar" aria-label="Formatting">
        <select data-cht-kind aria-label="Kind of line">${kinds}</select>
        ${tools}
      </div>
      <form class="cht-link" hidden>
        <input placeholder="https://" maxlength="500" autocomplete="off" spellcheck="false" aria-label="Address">
        <button class="small primary">Add link</button>
        <button type="button" class="small" data-cht-no>Cancel</button>
      </form>`;
  }

  function box(value, label, isLocked, end) {
    const words = html(value); // nothing around them, the box shows every space
    return `
      <div class="cht">
        <div
          class="cht-box"
          contenteditable="${!isLocked}"
          role="textbox"
          aria-multiline="true"
          aria-label="${esc(label)}"
        >${words}</div>
        ${isLocked ? '' : `<div class="cht-foot">${formattingBar()}${end}</div>`}
      </div>`;
  }

  // --- where the cursor is ---
  let lastSelection = null; // for when a list or the address takes the focus

  const boxOf = (element) => element?.closest?.('.cht')?.querySelector('.cht-box');
  const isBoldAlready = (element) => /^h[123]$/.test(kindAt(element)) || !!around(element, '.cht-name');

  function around(element, selector) {
    const node = getSelection().anchorNode;
    const start = node?.nodeType === Node.ELEMENT_NODE ? node : node?.parentElement;
    const hit = start?.closest(selector);
    return hit && hit !== element && element.contains(hit) ? hit : null;
  }

  function kindAt(element) {
    const hit = around(element, 'li, h1, h2, h3, h6, blockquote');
    if (!hit) {
      return 'div';
    }
    const line = hit.nodeName === 'LI' ? hit.parentElement : hit;
    return line.nodeName.toLowerCase();
  }

  function returnTo(element) {
    element.focus();
    if (!lastSelection || !element.contains(lastSelection.commonAncestorContainer)) {
      return;
    }
    getSelection().removeAllRanges();
    getSelection().addRange(lastSelection);
  }

  function isOn(element, tool) {
    if (tool.dataset.cht === 'link') {
      return !!around(element, 'a');
    }
    return !tool.disabled && document.queryCommandState(tool.dataset.cht);
  }

  function showFormatting(element) {
    const root = element.closest('.cht');
    root.querySelector('[data-cht-kind]').value = kindAt(element);
    root.querySelector('[data-cht="bold"]').disabled = isBoldAlready(element);
    for (const tool of root.querySelectorAll('[data-cht]')) {
      tool.setAttribute('aria-pressed', String(isOn(element, tool)));
    }
  }

  // the browser doesn't always say so itself after a list or a kind of line
  const tellPage = (element) => element.dispatchEvent(new Event('input', { bubbles: true }));

  // --- the kind of line ---
  function clearKind(element, kind) {
    if (LIST_COMMANDS[kind]) {
      command(LIST_COMMANDS[kind]);
      return;
    }
    if (kind === 'div') {
      return;
    }
    command('formatBlock', 'div');
    if (kind === 'blockquote' && around(element, 'blockquote')) {
      command('outdent');
    }
  }

  function setKind(element, kind) {
    const old = kindAt(element);
    if (old === kind) {
      return;
    }
    clearKind(element, old);
    if (LIST_COMMANDS[kind]) {
      command(LIST_COMMANDS[kind]);
    } else if (kind !== 'div') {
      command('formatBlock', kind);
    }
  }

  // --- links ---
  function showAddress(root, isAsking) {
    const form = root.querySelector('.cht-link');
    root.querySelector('.cht-bar').hidden = isAsking;
    form.hidden = !isAsking;
    if (!isAsking) {
      returnTo(boxOf(root));
      return;
    }
    const address = form.querySelector('input');
    address.value = around(boxOf(root), 'a')?.getAttribute('href') || '';
    address.focus();
  }

  function cleanAddress(typed) {
    const address = typed.trim().replace(/\s/g, encodeURIComponent);
    return !address || /^https?:\/\//i.test(address) ? address : `https://${address}`;
  }

  function addLink(form) {
    const address = cleanAddress(form.querySelector('input').value);
    showAddress(form.closest('.cht'), false);
    if (!address) {
      return;
    }

    // a bracket would end the address in discord's text
    const link = address.replaceAll('(', '%28').replaceAll(')', '%29');
    if (getSelection().isCollapsed) {
      const words = address.replace(/^https?:\/\//i, '');
      command('insertHTML', `<a href="${esc(link)}">${esc(words)}</a>&nbsp;`);
    } else {
      command('createLink', link);
    }
  }

  function removeLink(element) {
    getSelection().selectAllChildren(around(element, 'a'));
    command('unlink');
    getSelection().collapseToEnd();
    showFormatting(element);
  }

  function useTool(root, tool) {
    const element = boxOf(root);
    if (document.activeElement !== element) {
      returnTo(element);
    }
    if (tool !== 'link') {
      command(tool);
      showFormatting(element);
    } else if (around(element, 'a') && getSelection().isCollapsed) {
      removeLink(element);
    } else {
      showAddress(root, true);
    }
  }

  // --- as you type: a mark becomes what it means as soon as it's closed ---
  const LINE_MARK = /^(?:([-*])|(\d+)\.|(#{1,3}|-#|>)) $/;
  const LINK = /\[([^\]]+)\]\((https?:\/\/[^\s)]+)\)$/;
  const CLOSED_MARKS = [
    ['link', LINK],
    ['bold', /\*\*(?=\S)([^*]*[^\s*])\*\*$/],
    ['underline', /__(?=\S)([^_]*[^\s_])__$/],
    ['strikeThrough', /~~(?=\S)([^~]*[^\s~])~~$/],
    ['subscript', /\|\|(?=\S)([^|]*[^\s|])\|\|$/],
    ['superscript', /`([^`]+)`$/],
    ['italic', /(?<![*\w])\*(?=[^\s*])([^*]*[^\s*])\*$/],
    ['italic', /(?<![_\w])_(?=[^\s_])([^_]*[^\s_])_$/],
  ];

  function kindTyped([, bullet, number, mark]) {
    if (bullet) {
      return 'ul';
    }
    return number ? 'ol' : tagOf(`${mark} `);
  }

  function formatLine(element, node, typed) {
    const line = LINE_MARK.exec(typed);
    if (!line || node.previousSibling || kindAt(element) !== 'div') {
      return false;
    }
    getSelection().setBaseAndExtent(node, 0, node, typed.length);
    command('delete');
    setKind(element, kindTyped(line));
    return true;
  }

  function formatWords(element, node, typed) {
    const selection = getSelection();
    const [tool, pattern] = CLOSED_MARKS.find(([, closed]) => closed.test(typed)) || [];
    if (!tool) {
      return false;
    }

    const { index, 1: words, 2: address } = pattern.exec(typed);
    selection.setBaseAndExtent(node, index, node, typed.length);
    command('insertText', words);
    selection.setBaseAndExtent(
      selection.anchorNode,
      selection.anchorOffset - words.length,
      selection.anchorNode,
      selection.anchorOffset,
    );

    if (tool === 'link') {
      command('createLink', address);
      selection.collapseToEnd();
    } else if (tool === 'bold' && isBoldAlready(element)) {
      selection.collapseToEnd();
    } else {
      command(tool);
      selection.collapseToEnd();
      command(tool); // off again for what's typed next
    }
    return true;
  }

  function formatTyped(element) {
    const { isCollapsed, anchorNode, anchorOffset } = getSelection();
    if (!isCollapsed || anchorNode?.nodeType !== Node.TEXT_NODE) {
      return false;
    }
    const typed = anchorNode.data.slice(0, anchorOffset).replaceAll('\u00a0', ' ');
    if (!formatLine(element, anchorNode, typed) && !formatWords(element, anchorNode, typed)) {
      return false;
    }
    showFormatting(element);
    return true;
  }

  // --- events ---
  document.addEventListener('selectionchange', () => {
    const element = document.activeElement;
    if (!element?.matches('.cht-box') || !element.isContentEditable) {
      return;
    }
    if (getSelection().rangeCount) {
      lastSelection = getSelection().getRangeAt(0).cloneRange();
    }
    showFormatting(element);
  });

  // the words stay selected
  document.addEventListener('mousedown', (event) => {
    if (event.target.closest('[data-cht]')) {
      event.preventDefault();
    }
  });

  document.addEventListener('click', (event) => {
    const root = event.target.closest('.cht');
    if (!root) {
      return;
    }
    if (event.target.closest('[data-cht-no]')) {
      showAddress(root, false);
    }
    const tool = event.target.closest('[data-cht]')?.dataset.cht;
    if (tool) {
      useTool(root, tool);
    }
  });

  document.addEventListener('change', (event) => {
    if (!event.target.matches('[data-cht-kind]')) {
      return;
    }
    const element = boxOf(event.target);
    const kind = event.target.value;
    returnTo(element);
    setKind(element, kind);
    showFormatting(element);
    tellPage(element);
  });

  document.addEventListener('submit', (event) => {
    if (event.target.matches('.cht-link')) {
      event.preventDefault();
      addLink(event.target);
    }
  });

  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && event.target.closest('.cht-link')) {
      event.stopPropagation();
      showAddress(event.target.closest('.cht'), false);
    }
  });

  let isFormatting = false; // a command raises input of its own
  document.addEventListener('input', (event) => {
    if (isFormatting || event.inputType !== 'insertText' || !event.target.matches?.('.cht-box')) {
      return;
    }
    isFormatting = true;
    const hasChanged = formatTyped(event.target);
    isFormatting = false;
    if (hasChanged) {
      tellPage(event.target);
    }
  });

  // only the words come in, never the look of another page. one line goes into the line the cursor is on
  document.addEventListener('paste', (event) => {
    if (!event.target.closest?.('.cht-box')) {
      return;
    }
    event.preventDefault();
    const text = event.clipboardData.getData('text/plain').replace(/\r/g, '');
    command('insertHTML', text.includes('\n') ? html(text) : lineHtml(text));
  });

  document.addEventListener('drop', (event) => {
    if (event.target.closest?.('.cht-box')) {
      event.preventDefault();
    }
  });

  R.chattext.box = box;
})();
