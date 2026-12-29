// the box a note is typed in, with its toolbar
(() => {
  const R = window.RabbidLab;
  const { esc, svg, noteText } = R;

  const LINES = [
    { tag: 'div', label: 'Normal text' },
    { tag: 'h3', label: 'Heading' },
    { tag: 'pre', label: 'Code block' },
  ];
  const TOOLS = [
    [
      { does: 'bold', icon: 'bold', label: 'Bold' },
      { does: 'italic', icon: 'italic', label: 'Italic' },
      { does: 'underline', icon: 'underline', label: 'Underline' },
      { does: 'strikeThrough', icon: 'strike', label: 'Strikethrough' },
    ],
    [
      { does: 'quote', icon: 'quote', label: 'Quote' },
      { does: 'insertUnorderedList', icon: 'list-ul', label: 'Bulleted list' },
      { does: 'insertOrderedList', icon: 'list-ol', label: 'Numbered list' },
    ],
    [{ does: 'code', icon: 'code', label: 'Code' }],
    [{ does: 'link', icon: 'link', label: 'Link' }],
  ];
  const RULE = '<i class="note-rule"></i>';

  const caretKeepers = new WeakMap(); // editable -> its keepCaret

  function toolButton(tool) {
    return `
      <button type="button" class="note-t" data-note-tool="${tool.does}" data-tip="${tool.label}" aria-label="${tool.label}">
        ${svg(tool.icon)}
      </button>`;
  }

  function html(placeholder, foot) {
    return `
      <div class="note-box">
        <div class="note-tools" role="toolbar" aria-label="Formatting">
          <button type="button" class="note-block" data-note-line aria-haspopup="menu">
            <span>Normal text</span>
            ${svg('chevron-down', 'chev')}
          </button>
          ${RULE}
          ${TOOLS.map((group) => group.map(toolButton).join('')).join(RULE)}
        </div>
        <div class="note-edit blank" contenteditable="true" role="textbox" aria-multiline="true" aria-label="Note"
          data-ph="${esc(placeholder)}" data-note-text></div>
        <div class="note-url" hidden>
          <input type="text" placeholder="https://" aria-label="Link address" autocomplete="off" spellcheck="false">
          <button type="button" class="small primary" data-note-link="add">Add link</button>
          <button type="button" class="small" data-note-link="cancel">Cancel</button>
        </div>
      </div>
      <div class="note-foot">${foot}</div>`;
  }

  // needs [data-note-submit] in foot, [data-note-cancel] too when there's a cancel
  R.noteEditor = function noteEditor({ placeholder = '', foot, submit, cancel }) {
    const element = document.createElement('div');
    element.innerHTML = html(placeholder, foot);

    const editable = element.querySelector('[data-note-text]');
    const lineButton = element.querySelector('[data-note-line]');
    const linkRow = element.querySelector('.note-url');
    const linkInput = linkRow.querySelector('input');
    const submitButton = element.querySelector('[data-note-submit]');
    let caret = null; // not a Range, those reset when the panel is redrawn

    const isBlank = () => !editable.textContent.trim();

    function changed() {
      editable.classList.toggle('blank', isBlank());
      submitButton.disabled = isBlank();
    }

    function showLine() {
      const line = LINES.find(({ tag }) => tag !== 'div' && tagAtCaret(tag)) || LINES[0];
      lineButton.querySelector('span').textContent = line.label;
    }

    // --- the caret, menus and the link box take it away ---
    function keepCaret() {
      const selection = getSelection();
      if (selection.rangeCount && editable.contains(selection.anchorNode)) {
        const { startContainer, startOffset, endContainer, endOffset } = selection.getRangeAt(0);
        caret = { startContainer, startOffset, endContainer, endOffset };
        showLine();
      }
    }

    function hasCaret() {
      const selection = getSelection();
      return document.activeElement === editable && selection.rangeCount > 0 && editable.contains(selection.anchorNode);
    }

    function restoreCaret() {
      if (hasCaret()) {
        return;
      }

      // focus moves it, so take ours first
      const kept = caret;
      editable.focus();
      if (kept && editable.contains(kept.startContainer) && editable.contains(kept.endContainer)) {
        getSelection().setBaseAndExtent(kept.startContainer, kept.startOffset, kept.endContainer, kept.endOffset);
      }
    }

    function tagAtCaret(tag) {
      const selection = getSelection();
      const start = selection.anchorNode;
      const parent = start?.nodeType === Node.TEXT_NODE ? start.parentElement : start;
      const found = parent?.closest?.(tag);
      return found && found !== editable && editable.contains(found) ? found : null;
    }

    // --- formatting ---
    function toggleQuote() {
      if (!tagAtCaret('blockquote')) {
        document.execCommand('formatBlock', false, 'blockquote');
        return;
      }

      document.execCommand('formatBlock', false, 'div');
      if (tagAtCaret('blockquote')) {
        document.execCommand('outdent');
      }
    }

    function toggleCode() {
      const old = tagAtCaret('code');
      if (old) {
        const text = document.createTextNode(old.textContent);
        old.replaceWith(text);
        getSelection().setBaseAndExtent(text, 0, text, text.length);
        return;
      }

      // insertHTML turns it into a plain span
      const selection = getSelection();
      const code = document.createElement('code');
      code.textContent = selection.toString() || 'code';
      const range = selection.getRangeAt(0);
      range.deleteContents();
      range.insertNode(code);
      editable.querySelectorAll('code:empty').forEach((empty) => empty.remove());
      selection.selectAllChildren(code);
    }

    function openLink() {
      restoreCaret();
      keepCaret();
      linkInput.value = tagAtCaret('a')?.getAttribute('href') || '';
      linkRow.hidden = false;
      linkInput.focus();
    }

    function closeLink() {
      linkRow.hidden = true;
      restoreCaret();
    }

    function addLink() {
      const typed = linkInput.value.trim();
      closeLink();
      if (!typed) {
        return;
      }

      const address = noteText.toAddress(typed);
      if (getSelection().isCollapsed) {
        const words = esc(address.replace(/^mailto:/, ''));
        document.execCommand('insertHTML', false, `<a href="${esc(address)}">${words}</a>&nbsp;`);
      } else {
        document.execCommand('createLink', false, address);
      }
      changed();
    }

    function format(does) {
      restoreCaret();
      if (does === 'quote') {
        toggleQuote();
      } else if (does === 'code') {
        toggleCode();
      } else {
        document.execCommand(does);
      }
      keepCaret();
      changed();
    }

    function setLine(line) {
      restoreCaret();
      if (line.tag === 'div' && tagAtCaret('blockquote')) {
        document.execCommand('outdent');
      }
      document.execCommand('formatBlock', false, line.tag);
      showLine();
      changed();
    }

    function openLines() {
      keepCaret();
      const items = LINES.map((line) => ({ label: line.label, run: () => setLine(line) }));
      R.picker.menu(lineButton, items, { key: 'note-block' });
    }

    // --- clicks and keys ---
    // the toolbar must not take the caret
    element.addEventListener('mousedown', (event) => {
      if (event.target.closest('.note-tools')) {
        event.preventDefault();
      }
    });

    element.addEventListener('click', (event) => {
      const tool = event.target.closest('[data-note-tool]')?.dataset.noteTool;
      const link = event.target.closest('[data-note-link]')?.dataset.noteLink;

      if (tool === 'link') {
        openLink();
      } else if (tool) {
        format(tool);
      } else if (link === 'add') {
        addLink();
      } else if (link === 'cancel') {
        closeLink();
      } else if (event.target.closest('[data-note-line]')) {
        openLines();
      } else if (event.target.closest('[data-note-submit]')) {
        submit();
      } else if (event.target.closest('[data-note-cancel]')) {
        cancel();
      }
    });

    editable.addEventListener('input', changed);

    editable.addEventListener('keydown', (event) => {
      const withCtrl = event.ctrlKey || event.metaKey;
      if (event.key === 'Enter' && withCtrl) {
        event.preventDefault();
        submit();
      } else if (event.key.toLowerCase() === 'k' && withCtrl) {
        event.preventDefault();
        openLink();
      } else if (event.key === 'Escape' && cancel) {
        // or the whole panel closes
        event.stopPropagation();
        cancel();
      }
    });

    linkInput.addEventListener('keydown', (event) => {
      if (event.key === 'Enter') {
        event.preventDefault();
        addLink();
      } else if (event.key === 'Escape') {
        event.preventDefault();
        closeLink();
      }
    });

    // no styles from other web pages
    editable.addEventListener('paste', (event) => {
      event.preventDefault();
      document.execCommand('insertText', false, event.clipboardData.getData('text/plain'));
    });

    function fill(noteHtml) {
      caret = null;
      editable.replaceChildren(noteText.build(noteHtml));
      showLine();
      changed();
    }

    function focusEnd() {
      editable.focus();
      getSelection().selectAllChildren(editable);
      getSelection().collapseToEnd();
    }

    caretKeepers.set(editable, keepCaret);
    changed();

    return {
      element,
      editable,
      submitButton,
      isBlank,
      text: () => noteText.read(editable),
      fill,
      focusEnd,
      restoreCaret,
    };
  };

  document.addEventListener('selectionchange', () => {
    const start = getSelection().anchorNode;
    const parent = start?.nodeType === Node.TEXT_NODE ? start.parentElement : start;
    const editable = parent?.closest?.('[data-note-text]');
    if (editable) {
      caretKeepers.get(editable)?.();
    }
  });
})();
