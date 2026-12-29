// what a note may hold. Notes.BadText on the server refuses the rest
(() => {
  const R = window.RabbidLab;

  const TAGS = {
    A: 'a',
    B: 'b',
    BLOCKQUOTE: 'blockquote',
    BR: 'br',
    CODE: 'code',
    DEL: 's',
    DIV: 'div',
    EM: 'i',
    H1: 'h3',
    H2: 'h3',
    H3: 'h3',
    H4: 'h3',
    I: 'i',
    LI: 'li',
    OL: 'ol',
    P: 'p',
    PRE: 'pre',
    S: 's',
    STRIKE: 's',
    STRONG: 'b',
    U: 'u',
    UL: 'ul',
  };
  const NEVER = /^(SCRIPT|STYLE|TEMPLATE|NOSCRIPT|IFRAME|OBJECT|EMBED|SVG|MATH|HEAD|TITLE)$/;
  const LINK = /^(https?:\/\/|mailto:)/i;

  function copyAllowed(from, to) {
    for (const node of from.childNodes) {
      if (node.nodeType === Node.TEXT_NODE) {
        to.append(document.createTextNode(node.data));
      } else if (node.nodeType === Node.ELEMENT_NODE) {
        copyElement(node, to);
      }
    }
    return to;
  }

  function copyElement(node, to) {
    const name = node.tagName.toUpperCase();
    if (NEVER.test(name)) {
      return;
    }

    const tag = TAGS[name];
    const address = tag === 'a' ? node.getAttribute('href') || '' : '';
    const isAllowed = tag && (tag !== 'a' || LINK.test(address));

    // the tag goes, its words stay
    if (!isAllowed) {
      copyAllowed(node, to);
      return;
    }

    const copy = document.createElement(tag);
    if (address) {
      copy.setAttribute('href', address);
    }
    to.append(copyAllowed(node, copy));
  }

  // DOMParser runs nothing, so other people's html is safe in here
  function build(html) {
    const note = copyAllowed(new DOMParser().parseFromString(html, 'text/html').body, document.createDocumentFragment());
    for (const link of note.querySelectorAll('a')) {
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
    }
    return note;
  }

  function isEmptyEnd(node) {
    if (node.nodeName === 'BR') {
      return true;
    }
    return !node.textContent.trim() && !node.querySelector?.('br, li');
  }

  function read(editable) {
    const note = copyAllowed(editable, document.createElement('div'));
    while (note.lastChild && isEmptyEnd(note.lastChild)) {
      note.lastChild.remove();
    }
    return note.innerHTML;
  }

  function toAddress(typed) {
    if (LINK.test(typed)) {
      return typed;
    }
    return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(typed) ? `mailto:${typed}` : `https://${typed}`;
  }

  R.noteText = { build, read, toAddress, plain: (html) => build(html).textContent };
})();
