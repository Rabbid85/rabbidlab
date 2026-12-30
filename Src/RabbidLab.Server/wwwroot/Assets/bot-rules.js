// a bot's Rules page: one post with the rules, read the way BotRules.cs reads them
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc, send, sure, toast } = R;
  const E = B.editor;

  let typed = null; // { channel, text, agree } while they aren't what is saved

  const rules = () => B.open().rules;

  function saved() {
    const { channel, text, agree } = rules();
    const usual = B.open().channels?.find(({ name }) => name === 'rules');
    return { channel: channel || usual?.id || '', text, agree };
  }

  const now = () => typed || saved();

  // a name without its marks: "## **1. Be kind**" is "Be kind"
  function bareName(line) {
    return line
      .replace(/(\*\*|__|~~)(.+?)\1/g, '$2')
      .replace(/^(?:#{1,3}|-#|>|[-*])\s+/, '')
      .replace(/^\d{1,2}[.)]\s+/, '');
  }

  // an empty line starts the next rule, and its first line is its name. One in italics has no name
  function rulesIn(text) {
    const blocks = text.trim().split(/\n[ \t]*\n\s*/).filter(Boolean);
    return blocks.map((block) => {
      const [first, ...rest] = block.split('\n');
      const isClosing = /^\*[^*\s].*\*$/s.test(block);
      return isClosing ? { name: '', text: block } : { name: bareName(first), text: rest.join('\n') };
    });
  }

  function drawPreview() {
    const { text, agree } = now();
    let number = 0;
    const list = rulesIn(text).map((rule, index) => {
      number += rule.name ? 1 : 0;
      return `
        <div class="bt-rule" data-bt-rule="${index}">
          ${rule.name ? `<b>${number}. ${esc(rule.name)}</b>` : ''}
          ${rule.text ? E.textHtml(rule.text) : ''}
        </div>`;
    });
    E.drawPreview(E.post('Server rules', list.join(''), agree ? '<span class="bt-agree">I agree</span>' : ''));
  }

  const textBox = () => $('bt-body').querySelector('[data-bt-editor="rules"] .cht-box');

  // the browser puts a new list inside the line it was
  function linesOf(element) {
    const blocks = ':scope > :is(div, ul, ol, blockquote, h1, h2, h3, h6)';
    return [...element.children].flatMap((child) => {
      const isWrapper = child.matches('div, blockquote') && child.querySelector(blocks);
      return isWrapper ? linesOf(child) : [child];
    });
  }

  // each line with the number of its rule, and whether it is the rule's name
  function ruleLines() {
    let number = -1;
    let startsRule = true;
    return linesOf(textBox()).map((line) => {
      const isEmpty = !line.textContent.trim();
      const isName = startsRule && !isEmpty;
      number += isName ? 1 : 0;
      startsRule = isEmpty;
      return { line, number, isName };
    });
  }

  // names are bold in the box as well
  function markNames() {
    const isItalic = (line) => line.childNodes.length === 1 && line.firstChild.nodeName === 'I';
    textBox().querySelectorAll('.cht-name').forEach((line) => line.classList.remove('cht-name'));
    for (const { line, isName } of ruleLines()) {
      if (isName && line.matches('div') && !isItalic(line)) {
        line.classList.add('cht-name');
      }
    }
  }

  // the rule that is being written stays in sight at the right
  function followRule() {
    const spot = getSelection().anchorNode;
    const { number } = ruleLines().find(({ line }) => line.contains(spot)) || {};
    const preview = $('bt-preview');
    const rule = preview.querySelector(`[data-bt-rule="${number}"]`)?.getBoundingClientRect();
    if (!rule) {
      return;
    }

    const box = preview.getBoundingClientRect();
    if (rule.bottom > box.bottom - 12) {
      preview.scrollTop += rule.bottom - box.bottom + 24;
    } else if (rule.top < box.top + 12) {
      preview.scrollTop -= box.top - rule.top + 24;
    }
  }

  function form() {
    const { channel, text, agree } = now();
    const about = 'The first line of a rule is its name. An empty line starts the next one.';
    const save = B.button('data-bt-save-rules', '', rules().posted ? 'Save' : 'Post the rules', true);
    return `
      ${E.channelBox(channel)}
      ${E.textBox('Rules', text, about)}
      <label class="bt-tick">
        <input type="checkbox" data-bt-d="agree"${agree ? ' checked' : ''}${B.lock()}>
        <span>
          <b>New members must agree</b>
          <small>They see only this channel until they select I agree. Everybody who is in the server now keeps every channel.</small>
        </span>
      </label>
      ${B.mayManage() ? `<div class="bt-foot">${save}</div>` : ''}`;
  }

  function draw(body) {
    body.insertAdjacentHTML('beforeend', E.html('rules', 'The post', form()));
    markNames();
    drawPreview();
  }

  E.onTyped('rules', (box, value) => {
    const written = { ...now(), [box]: value };
    const kept = saved();
    typed = Object.keys(kept).every((key) => kept[key] === written[key]) ? null : written;

    markNames();
    drawPreview();
    if (box === 'text') {
      followRule();
    }
  });

  async function save(wanted, detail) {
    const { id } = B.open();
    R.busy($('bt-body'), 'Saving the rules', detail);
    try {
      await send(B.pathOf(id, '/rules'), wanted);
      typed = null;
      toast('Rules saved.', `They are in #${B.channelName(wanted.channel)}.`);
      await B.reload();
    } catch (error) {
      toast('The rules were not saved.', error.message, { tone: 'warn' });
    } finally {
      R.busy($('bt-body'), '');
    }
  }

  function askToSave() {
    const wanted = now();
    if (!wanted.agree || rules().agree) {
      save(wanted, '');
      return;
    }

    const lead = 'Everybody who is in the server now gets a Member role. After that, @everyone sees only the rules channel, '
      + 'and I agree gives the role.';
    const detail = 'Giving everybody who is in the server the Member role first…';
    sure('New members must agree?', lead, 'Turn on', () => save(wanted, detail));
  }

  B.page.addEventListener('click', ({ target }) => {
    if (target.closest('[data-bt-save-rules]')) {
      askToSave();
    }
  });

  B.pages.rules = {
    draw,
    isWriting: () => Boolean(typed),
    forget: () => {
      typed = null;
    },
  };
})();
