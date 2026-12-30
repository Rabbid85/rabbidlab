// writing as the bot, for the rules and the posts: the form at the left, and the post as it will look at the right
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const { $, esc } = R;

  // name is whose form it is, for onTyped
  function editor(name, title, form) {
    return `
      <div class="bt-half jb-edit" data-bt-editor="${name}">
        <section>
          <h3>${title}</h3>
          ${form}
        </section>
        <section>
          <h3>Preview in ${B.open().platformName}</h3>
          <div class="bt-pre" id="bt-preview" tabindex="0"></div>
        </section>
      </div>`;
  }

  // Slack has marks of its own, so there it is only text
  function textBox(label, text, note = '') {
    if (B.open().platform !== 'discord') {
      return `
        <label class="bt-f bt-grow">
          <span>${label}</span>
          <textarea maxlength="4000" data-bt-d="text">${esc(text)}</textarea>
        </label>`;
    }
    return `
      <div class="bt-f bt-grow" data-bt-d="text">
        <span>${label}</span>
        ${R.chattext.box(text, label, !B.mayManage(), '')}
        ${note ? `<small>${note}</small>` : ''}
      </div>`;
  }

  function channelBox(value) {
    return B.field('Channel', B.channelPick({ attributes: 'data-bt-d="channel"', value, channels: B.open().channels }));
  }

  // run gets the name of the box and what it says
  function onTyped(name, run) {
    B.page.addEventListener('input', ({ target }) => {
      const box = target.closest(`[data-bt-editor="${name}"] [data-bt-d]`);
      const chat = target.closest('.cht');
      // the formatting bar has boxes of its own
      if (!box || (chat && !target.matches('.cht-box'))) {
        return;
      }

      const plain = target.type === 'checkbox' ? target.checked : target.value;
      run(box.dataset.btD, chat ? R.chattext.read(chat) : plain);
    });
  }

  function textHtml(text) {
    return B.open().platform === 'discord'
      ? `<div class="cht-text">${R.chattext.html(text)}</div>`
      : `<p>${esc(text).replace(/\n/g, '<br>')}</p>`;
  }

  function post(title, text, under = '') {
    return `
      <div class="bt-msg">
        ${B.face()}
        <div>
          <p class="bt-by"><b>${esc(B.open().name)}</b><i>APP</i></p>
          <div class="bt-embed">
            ${title ? `<h4>${esc(title)}</h4>` : ''}
            ${text || '<p>Nothing written yet.</p>'}
          </div>
          ${under}
        </div>
      </div>`;
  }

  // stays where it was scrolled to, and at the end if it was there
  function drawPreview(html) {
    const box = $('bt-preview');
    const { scrollTop, clientHeight, scrollHeight } = box;
    const wasAtEnd = scrollTop > 0 && scrollTop + clientHeight >= scrollHeight - 2;
    box.innerHTML = html;
    box.scrollTop = wasAtEnd ? box.scrollHeight : scrollTop;
  }

  B.editor = { html: editor, textBox, channelBox, onTyped, textHtml, post, drawPreview };
})();
