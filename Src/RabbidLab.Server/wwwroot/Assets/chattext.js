// A box for text Discord shows with formatting (the honeypot's message, the rules, posts): bold looks bold as you type, and it is kept as Discord writes it, such as **bold**.
// R.chattext.box(text, label, off, end) is the box with its formatting under it and end at the right of that; R.chattext.read(root) is what it says; R.chattext.html(text) is how Discord shows it, and R.chattext.plain(text) only its words.
(() => {
  const R = window.RabbidLab;
  const { esc, svg } = R;
  const KINDS = [['div', '', 'Normal text'], ['h1', '# ', 'Large heading'], ['h2', '## ', 'Heading'], ['h3', '### ', 'Small heading'], ['h6', '-# ', 'Small text'], ['blockquote', '> ', 'Quote'], ['ul', '- ', 'Bulleted list'], ['ol', '1. ', 'Numbered list']];
  // Spoiler and code are kept as sub and sup, so the browser turns them on and off, and undoes them, like bold.
  const TOOLS = [['bold', 'bold', 'Bold'], ['italic', 'italic', 'Italic'], ['underline', 'underline', 'Underline'], ['strikeThrough', 'strike', 'Strikethrough'], ['subscript', 'eye-off', 'Spoiler'], ['superscript', 'code', 'Code'], ['link', 'link', 'Link']];
  const TAG = { B: 'b', STRONG: 'b', I: 'i', EM: 'i', U: 'u', S: 's', STRIKE: 's', DEL: 's', SUB: 'sub', SUP: 'sup' };
  const MARKS = [['a'], ['sub', '||'], ['s', '~~'], ['u', '__'], ['b', '**'], ['i', '*'], ['sup', '`']]; // from the outside in
  const GAP = '\u200b'; // between two marks that would run together
  const run = (cmd, value) => document.execCommand(cmd, false, value);

  // --- From Discord's text to the box ---
  const MARKED = /(\\[^\n])|`([^`]+)`|\[([^\]]+)\]\((https?:\/\/[^\s)]+)\)|\|\|(.+?)\|\||~~(.+?)~~|__(.+?)__(?!_)|\*\*(.+?)\*\*(?!\*)|\*(?=\S)((?:\*\*.+?\*\*|[^*])+?)\*(?!\*)|\b_(?=\S)((?:__.+?__|[^_])+?)_\b/g;
  const inline = (text) => {
    let out = '';
    let last = 0;
    for (const m of text.matchAll(MARKED)) {
      const [all, slash, code, words, url, spoiler, strike, under, bold, star, line] = m;
      const as = (tag, x) => `<${tag}>${inline(x)}</${tag}>`;
      out += esc(text.slice(last, m.index));
      out += slash ? esc(slash) : code ? `<sup>${esc(code)}</sup>` : url ? `<a href="${esc(url)}" target="_blank" rel="noopener">${inline(words)}</a>` : spoiler ? as('sub', spoiler) : strike ? as('s', strike) : under ? as('u', under) : bold ? as('b', bold) : as('i', star || line);
      last = m.index + all.length;
    }
    return (out + esc(text.slice(last))).replaceAll(GAP, '');
  };
  const html = (text) => {
    let out = '';
    let list = '';
    for (const line of text.split('\n')) {
      const [, item, number, mark, rest] = /^(?:([-*]) |(\d+)\. |(# |## |### |-# |> ))?(.*)$/.exec(line);
      const now = item ? 'ul' : number ? 'ol' : '';
      if (list && list !== now) out += `</${list}>`;
      if (now && list !== now) out += now === 'ol' ? `<ol start="${Number(number)}">` : '<ul>';
      list = now;
      const tag = now ? 'li' : KINDS.find(([, m]) => m === (mark || ''))[0];
      out += `<${tag}>${inline(rest) || '<br>'}</${tag}>`;
    }
    return out + (list ? `</${list}>` : '');
  };

  // The words alone, on one line.
  const plain = (text) => { const el = document.createElement('div'); el.innerHTML = html(text).replace(/<\/(?=div|li|h\d|blockquote)/g, ' </'); return el.textContent.replace(/\s+/g, ' ').trim(); };

  // --- From the box to Discord's text ---
  const wrap = (runs, at = 0) => {
    if (at === MARKS.length) return runs.map((r) => r.text).join('');
    const [k, mark] = MARKS[at];
    let out = '';
    for (let i = 0, j = 0; i < runs.length; i = j) {
      while (j < runs.length && runs[j][k] === runs[i][k]) j += 1;
      let x = wrap(runs.slice(i, j), at + 1);
      if (runs[i][k] && x.trim()) {
        const [, before, words, after] = /^(\s*)([\s\S]*?)(\s*)$/.exec(x); // a mark next to a space is not one
        x = `${before}${mark ? mark + words + mark : `[${words}](${runs[i].a})`}${after}`;
      }
      out += out.endsWith('*') && x.startsWith('*') ? GAP + x : x;
    }
    return out;
  };
  const text = (box) => {
    const lines = [];
    let runs = [];
    const end = (mark) => { lines.push(mark + wrap(runs)); runs = []; };
    const walk = (node, on, mark) => {
      let n = Number(node.getAttribute('start') || 1);
      for (const c of node.childNodes) {
        const name = c.nodeName;
        const kind = KINDS.find(([tag]) => tag === name.toLowerCase());
        if (c.nodeType === 3) {
          c.data.replaceAll(GAP, '').replaceAll('\u00a0', ' ').split('\n').forEach((x, i) => { if (i) end(mark); if (x) runs.push({ ...on, text: x }); });
        } else if (name === 'BR') end(mark);
        else if (name === 'UL' || name === 'OL') { if (runs.length) end(mark); walk(c, on, mark); } else if (kind || name === 'P' || name === 'LI') {
          if (runs.length) end(mark);
          const was = lines.length;
          const own = name !== 'LI' ? kind?.[1] || mark : node.nodeName === 'OL' ? `${n++}. ` : '- ';
          walk(c, on, own);
          if (runs.length || lines.length === was) end(own);
        } else if (c.nodeType === 1) walk(c, name === 'A' && c.getAttribute('href') ? { ...on, a: c.getAttribute('href') } : TAG[name] ? { ...on, [TAG[name]]: true } : on, mark);
      }
    };
    walk(box, {}, '');
    if (runs.length) end('');
    return lines.join('\n').trim();
  };

  // --- The box ---
  const box = (value, label, off, end) => `<div class="cht"><div class="cht-box" contenteditable="${!off}" role="textbox" aria-multiline="true" aria-label="${esc(label)}">${html(value)}</div>${off ? '' : `<div class="cht-foot"><div class="cht-bar" role="toolbar" aria-label="Formatting">`
    + `<select data-cht-kind aria-label="Kind of line">${KINDS.map(([k, , name]) => `<option value="${k}">${name}</option>`).join('')}</select>${TOOLS.map(([cmd, icon, name]) => `<button type="button" class="small" data-cht="${cmd}" aria-pressed="false">${svg(icon)}${name}</button>`).join('')}</div>`
    + `<form class="cht-link" hidden><input placeholder="https://" maxlength="500" autocomplete="off" spellcheck="false" aria-label="Address"><button class="small primary">Add link</button><button type="button" class="small" data-cht-no>Cancel</button></form>${end}</div>`}</div>`;

  let spot = null; // the selection in the box, for when a list or the address takes the focus
  const boxOf = (el) => el?.closest?.('.cht')?.querySelector('.cht-box');
  const within = (el, sel) => { const n = getSelection().anchorNode; const hit = (n?.nodeType === 1 ? n : n?.parentElement)?.closest(sel); return hit && el.contains(hit) && hit !== el ? hit : null; };
  const back = (el) => {
    el.focus();
    if (!spot || !el.contains(spot.commonAncestorContainer)) return;
    getSelection().removeAllRanges();
    getSelection().addRange(spot);
  };
  const kindOf = (el) => { const hit = within(el, 'li, h1, h2, h3, h6, blockquote'); return !hit ? 'div' : hit.nodeName === 'LI' ? hit.parentElement.nodeName.toLowerCase() : hit.nodeName.toLowerCase(); };
  const boldBy = (el) => /^h[123]$/.test(kindOf(el)) || !!within(el, '.cht-name'); // a heading and a name are bold already
  const mark = (el) => {
    const root = el.closest('.cht');
    const kind = kindOf(el);
    root.querySelector('[data-cht-kind]').value = kind;
    root.querySelectorAll('[data-cht]').forEach((b) => {
      const cmd = b.dataset.cht;
      b.setAttribute('aria-pressed', String(cmd === 'link' ? !!within(el, 'a') : !b.disabled && document.queryCommandState(cmd)));
      if (cmd === 'bold') b.disabled = boldBy(el);
    });
  };
  const setKind = (el, kind) => {
    const was = kindOf(el);
    if (was === kind) return;
    if (was === 'ul' || was === 'ol') run(was === 'ul' ? 'insertUnorderedList' : 'insertOrderedList');
    else if (was === 'blockquote') { run('formatBlock', 'div'); if (within(el, 'blockquote')) run('outdent'); } else if (was !== 'div') run('formatBlock', 'div');
    if (kind === 'ul' || kind === 'ol') run(kind === 'ul' ? 'insertUnorderedList' : 'insertOrderedList');
    else if (kind !== 'div') run('formatBlock', kind);
  };
  const askLink = (root, on) => {
    root.querySelector('.cht-bar').hidden = on;
    const form = root.querySelector('.cht-link');
    form.hidden = !on;
    if (!on) { back(boxOf(root)); return; }
    form.firstElementChild.value = within(boxOf(root), 'a')?.getAttribute('href') || '';
    form.firstElementChild.focus();
  };
  document.addEventListener('selectionchange', () => {
    const el = boxOf(document.activeElement);
    if (!el || el !== document.activeElement || !el.isContentEditable) return;
    if (getSelection().rangeCount) spot = getSelection().getRangeAt(0).cloneRange();
    mark(el);
  });
  document.addEventListener('mousedown', (e) => { if (e.target.closest('[data-cht]')) e.preventDefault(); }); // the words stay selected
  document.addEventListener('click', (e) => {
    const root = e.target.closest('.cht');
    if (!root) return;
    if (e.target.closest('[data-cht-no]')) askLink(root, false);
    const cmd = e.target.closest('[data-cht]')?.dataset.cht;
    if (!cmd) return;
    const el = boxOf(root);
    if (document.activeElement !== el) back(el);
    if (cmd !== 'link') { run(cmd); mark(el); } else if (within(el, 'a') && getSelection().isCollapsed) {
      getSelection().selectAllChildren(within(el, 'a'));
      run('unlink');
      getSelection().collapseToEnd();
      mark(el);
    } else askLink(root, true);
  });
  document.addEventListener('change', (e) => {
    if (!e.target.matches('[data-cht-kind]')) return;
    const el = boxOf(e.target);
    const kind = e.target.value;
    back(el);
    setKind(el, kind);
    mark(el);
    told(el);
  });
  document.addEventListener('submit', (e) => {
    if (!e.target.matches('.cht-link')) return;
    e.preventDefault();
    const root = e.target.closest('.cht');
    let url = e.target.firstElementChild.value.trim().replace(/[\s()]/g, encodeURIComponent);
    askLink(root, false);
    if (!url) return;
    if (!/^https?:\/\//i.test(url)) url = `https://${url}`;
    if (getSelection().isCollapsed) run('insertHTML', `<a href="${esc(url)}">${esc(url.replace(/^https?:\/\//i, ''))}</a>&nbsp;`);
    else run('createLink', url);
  });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && e.target.closest('.cht-link')) { e.stopPropagation(); askLink(e.target.closest('.cht'), false); } });
  // --- As you type: Discord's marks become what they mean, as soon as they are closed ---
  const LINE = /^(?:([-*])|(\d+)\.|(#{1,3}|-#|>)) $/;
  const CLOSED = [['bold', /\*\*(?=\S)([^*]*[^\s*])\*\*$/], ['underline', /__(?=\S)([^_]*[^\s_])__$/], ['strikeThrough', /~~(?=\S)([^~]*[^\s~])~~$/], ['subscript', /\|\|(?=\S)([^|]*[^\s|])\|\|$/],
    ['superscript', /`([^`]+)`$/], ['italic', /(?<![*\w])\*(?=[^\s*])([^*]*[^\s*])\*$/], ['italic', /(?<![_\w])_(?=[^\s_])([^_]*[^\s_])_$/]];
  const asTyped = (el) => {
    const s = getSelection();
    if (!s.isCollapsed || s.anchorNode?.nodeType !== 3) return false;
    const node = s.anchorNode;
    const typed = node.data.slice(0, s.anchorOffset).replaceAll('\u00a0', ' ');
    const line = LINE.exec(typed);
    if (line && !node.previousSibling && kindOf(el) === 'div') {
      s.setBaseAndExtent(node, 0, node, typed.length);
      run('delete');
      setKind(el, line[1] ? 'ul' : line[2] ? 'ol' : KINDS.find(([, m]) => m === `${line[3]} `)[0]);
      mark(el);
      return true;
    }
    const link = /\[([^\]]+)\]\((https?:\/\/[^\s)]+)\)$/.exec(typed);
    const [cmd, hit] = link ? ['link', link] : CLOSED.map(([c, re]) => [c, re.exec(typed)]).find(([, m]) => m) || [];
    if (!hit) return false;
    s.setBaseAndExtent(node, hit.index, node, typed.length);
    run('insertText', hit[1]);
    s.setBaseAndExtent(s.anchorNode, s.anchorOffset - hit[1].length, s.anchorNode, s.anchorOffset);
    const off = cmd === 'bold' && boldBy(el);
    if (cmd === 'link') run('createLink', hit[2]); else if (!off) run(cmd);
    s.collapseToEnd();
    if (cmd !== 'link' && !off) run(cmd); // what is typed next is plain again
    mark(el);
    return true;
  };
  // What a list or a kind of line did is said to the page too, as the browser does not always.
  const told = (el) => el.dispatchEvent(new Event('input', { bubbles: true }));
  let busy = false; // a command raises input of its own
  document.addEventListener('input', (e) => {
    if (busy || e.inputType !== 'insertText' || !e.target.matches?.('.cht-box')) return;
    busy = true;
    const changed = asTyped(e.target);
    busy = false;
    if (changed) told(e.target);
  });
  // Pasted Discord text comes in formatted. One line goes into the line the cursor is on.
  const putIn = (x) => run('insertHTML', x.includes('\n') ? html(x) : inline(x));
  // Only words come in from outside, never the look of another page.
  document.addEventListener('paste', (e) => {
    const el = e.target.closest?.('.cht-box');
    if (!el) return;
    e.preventDefault();
    putIn(e.clipboardData.getData('text/plain').replace(/\r/g, ''));
  });
  document.addEventListener('drop', (e) => { if (e.target.closest?.('.cht-box')) e.preventDefault(); });

  R.chattext = { box, html, plain, read: (root) => text(root.querySelector('.cht-box')) };
})();
