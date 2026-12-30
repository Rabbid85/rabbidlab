// text with discord's formatting. html(text) is how discord shows it, plain(text) only its words,
// read(root) what the box in it says, written the way discord writes it, such as **bold**
(() => {
  const R = window.RabbidLab;
  const { esc } = R;

  // the tag, how discord writes it, and its name in the list
  const LINE_KINDS = [
    ['div', '', 'Normal text'],
    ['h1', '# ', 'Large heading'],
    ['h2', '## ', 'Heading'],
    ['h3', '### ', 'Small heading'],
    ['h6', '-# ', 'Small text'],
    ['blockquote', '> ', 'Quote'],
    ['ul', '- ', 'Bulleted list'],
    ['ol', '1. ', 'Numbered list'],
  ];
  const GAP = '\u200b'; // keeps two marks apart that would run together

  const tagOf = (mark) => LINE_KINDS.find(([, written]) => written === mark)[0];

  // --- from discord's text to the page ---
  const MARKED = new RegExp([
    /(?<slash>\\[^\n])/,
    /`(?<code>[^`]+)`/,
    /\[(?<words>[^\]]+)\]\((?<url>https?:\/\/[^\s)]+)\)/,
    /\|\|(?<spoiler>.+?)\|\|/,
    /~~(?<strike>.+?)~~/,
    /__(?<under>.+?)__(?!_)/,
    /\*\*(?<bold>.+?)\*\*(?!\*)/,
    /\*(?=\S)(?<star>(?:\*\*.+?\*\*|[^*])+?)\*(?!\*)/,
    /\b_(?=\S)(?<line>(?:__.+?__|[^_])+?)_\b/,
  ].map((mark) => mark.source).join('|'), 'g');

  // spoiler and code are sub and sup, so the browser turns them on and off, and undoes them, like bold
  const TAGS = {
    spoiler: 'sub',
    strike: 's',
    under: 'u',
    bold: 'b',
    star: 'i',
    line: 'i',
  };

  function markedHtml(found) {
    if (found.slash) {
      return esc(found.slash);
    }
    if (found.code) {
      return `<sup>${esc(found.code)}</sup>`;
    }
    if (found.url) {
      return `<a href="${esc(found.url)}" target="_blank" rel="noopener">${lineHtml(found.words)}</a>`;
    }
    const kind = Object.keys(TAGS).find((name) => found[name]);
    return `<${TAGS[kind]}>${lineHtml(found[kind])}</${TAGS[kind]}>`;
  }

  function lineHtml(text) {
    let html = '';
    let end = 0;
    for (const match of text.matchAll(MARKED)) {
      html += esc(text.slice(end, match.index)) + markedHtml(match.groups);
      end = match.index + match[0].length;
    }
    return (html + esc(text.slice(end))).replaceAll(GAP, '');
  }

  function listOf(bullet, number) {
    if (bullet) {
      return 'ul';
    }
    return number ? 'ol' : '';
  }

  function html(text) {
    let page = '';
    let openList = '';
    for (const line of text.split('\n')) {
      const [, bullet, number, mark, words] = /^(?:([-*]) |(\d+)\. |(# |## |### |-# |> ))?(.*)$/.exec(line);
      const list = listOf(bullet, number);
      if (openList && openList !== list) {
        page += `</${openList}>`;
      }
      if (list && openList !== list) {
        page += list === 'ol' ? `<ol start="${Number(number)}">` : '<ul>';
      }
      openList = list;

      const tag = list ? 'li' : tagOf(mark || '');
      page += `<${tag}>${lineHtml(words) || '<br>'}</${tag}>`;
    }
    return openList ? `${page}</${openList}>` : page;
  }

  function plain(text) {
    const element = document.createElement('div');
    // a space where a line ends, or its last word runs into the next one
    element.innerHTML = html(text).replace(/<\/(?=div|li|h\d|blockquote)/g, ' </');
    return element.textContent.replace(/\s+/g, ' ').trim();
  }

  // --- from the page to discord's text ---
  const STYLES = {
    B: 'b',
    STRONG: 'b',
    I: 'i',
    EM: 'i',
    U: 'u',
    S: 's',
    STRIKE: 's',
    DEL: 's',
    SUB: 'sub',
    SUP: 'sup',
  };
  // from the outside in. a link has no mark of its own, it's written [words](address)
  const MARKS = [
    ['link', ''],
    ['sub', '||'],
    ['s', '~~'],
    ['u', '__'],
    ['b', '**'],
    ['i', '*'],
    ['sup', '`'],
  ];

  function markWords(text, mark, link) {
    if (!text.trim()) {
      return text;
    }
    // discord doesn't take a mark with a space on its inside
    const [, before, words, after] = /^(\s*)([\s\S]*?)(\s*)$/.exec(text);
    const marked = mark ? mark + words + mark : `[${words}](${link})`;
    return before + marked + after;
  }

  // pieces next to each other with the same style share one pair of marks
  function writePieces(pieces, level = 0) {
    if (level === MARKS.length) {
      return pieces.map((piece) => piece.text).join('');
    }

    const [style, mark] = MARKS[level];
    let written = '';
    let start = 0;
    while (start < pieces.length) {
      const value = pieces[start][style];
      let end = start;
      while (end < pieces.length && pieces[end][style] === value) {
        end += 1;
      }

      let words = writePieces(pieces.slice(start, end), level + 1);
      if (value) {
        words = markWords(words, mark, value);
      }
      written += written.endsWith('*') && words.startsWith('*') ? GAP + words : words;
      start = end;
    }
    return written;
  }

  function writeText(box) {
    const lines = [];
    let pieces = [];

    function endLine(mark) {
      lines.push(mark + writePieces(pieces));
      pieces = [];
    }

    function endStarted(mark) {
      if (pieces.length) {
        endLine(mark);
      }
    }

    function addWords(data, style, mark) {
      const parts = data.replaceAll(GAP, '').replaceAll('\u00a0', ' ').split('\n');
      parts.forEach((text, index) => {
        if (index) {
          endLine(mark);
        }
        if (text) {
          pieces.push({ ...style, text });
        }
      });
    }

    function addLine(element, style, outerMark, ownMark) {
      endStarted(outerMark);
      const linesBefore = lines.length;
      addChildren(element, style, ownMark);
      if (pieces.length || lines.length === linesBefore) {
        endLine(ownMark);
      }
    }

    function styleOf(element, style) {
      if (element.nodeName === 'A' && element.getAttribute('href')) {
        return { ...style, link: element.getAttribute('href') };
      }
      const own = STYLES[element.nodeName];
      return own ? { ...style, [own]: true } : style;
    }

    function addChildren(parent, style, mark) {
      let number = Number(parent.getAttribute('start') || 1);
      for (const child of parent.childNodes) {
        const name = child.nodeName;
        const kind = LINE_KINDS.find(([tag]) => tag === name.toLowerCase());
        if (child.nodeType === Node.TEXT_NODE) {
          addWords(child.data, style, mark);
        } else if (name === 'BR') {
          endLine(mark);
        } else if (name === 'UL' || name === 'OL') {
          endStarted(mark);
          addChildren(child, style, mark);
        } else if (name === 'LI') {
          addLine(child, style, mark, parent.nodeName === 'OL' ? `${number}. ` : '- ');
          number += 1;
        } else if (kind || name === 'P') {
          addLine(child, style, mark, kind?.[1] || mark);
        } else if (child.nodeType === Node.ELEMENT_NODE) {
          addChildren(child, styleOf(child, style), mark);
        }
      }
    }

    addChildren(box, {}, '');
    endStarted('');
    return lines.join('\n').trim();
  }

  R.chattext = {
    LINE_KINDS,
    tagOf,
    html,
    lineHtml,
    plain,
    read: (root) => writeText(root.querySelector('.cht-box')),
  };
})();
