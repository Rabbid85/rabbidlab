// a bot's Posts page: the list, and writing one
(() => {
  const R = window.RabbidLab;
  const B = R.bots;
  const E = B.editor;
  const { $, esc, send, sure, panel, toast } = R;
  const { makeList, forEachRow, nameColumn, textColumn, timeColumn } = B.lists;

  let draft = null; // the post that is being written: { id, channel, title, text }, a new one has no id

  function nameOf({ title, text }) {
    return title || (B.open().platform === 'discord' ? R.chattext.plain(text) : text);
  }

  function channelWord({ channel }) {
    const name = B.channelName(channel);
    return name ? `#${name}` : 'Deleted channel';
  }

  function write(post) {
    draft = post;
    panel.close();
    B.draw();
  }

  function askToDelete(posts) {
    const isOne = posts.length === 1;
    const deleteOne = (post) => send(B.pathOf(B.open().id, `/posts/${encodeURIComponent(post.id)}/delete`));
    sure(
      isOne ? 'Delete this post?' : `Delete ${posts.length} posts?`,
      `${isOne ? 'It is' : 'They are'} deleted in ${B.open().platformName} too.`,
      'Delete',
      () => forEachRow('posts', posts, deleteOne, isOne ? 'Post deleted.' : 'Posts deleted.'),
    );
  }

  const COLUMNS = [
    nameColumn('Post', 260, 'message'),
    textColumn('channel', 'Channel', 150, channelWord),
    textColumn('by', 'Written by', 140),
    timeColumn('at', 'Last changed', 170),
  ];

  const list = makeList('posts', {
    icon: 'message',
    columns: () => COLUMNS,
    rows: () => (B.open()?.posts || []).map((post) => ({ ...post, name: nameOf(post) })),
    sort: () => ({ key: 'at', dir: -1 }),
    empty: 'No posts yet. Select New post to write one.',
    adder: () => ({ attribute: 'data-bt-post', label: 'New post' }),
    actions: (count) => [{ act: 'delete', label: 'Delete…', hint: String(count), danger: true }],
    run: (act, posts) => askToDelete(posts),
    buttons: (post) => [
      { isEdit: true, run: () => write({ id: post.id, channel: post.channel, title: post.title, text: post.text }) },
      { icon: 'trash', label: 'Delete', run: () => askToDelete([post]) },
    ],
    under: () => 'Posts',
    more: (post) => R.section('Text', `<div class="bt-text">${E.textHtml(post.text)}</div>`),
  });

  function drawPreview() {
    const text = draft.text.trim();
    E.drawPreview(E.post(draft.title, text && E.textHtml(text)));
  }

  function drawForm(body) {
    const title = `<input maxlength="256" data-bt-d="title" value="${esc(draft.title)}" autocomplete="off">`;
    body.insertAdjacentHTML('beforeend', E.html('posts', draft.id ? 'Edit post' : 'New post', `
      ${draft.id ? '' : E.channelBox(draft.channel)}
      ${B.field('Title (optional)', title)}
      ${E.textBox('Text', draft.text)}
      <div class="bt-foot">
        ${B.button('data-bt-cancel', '', 'Cancel')}
        ${B.button('data-bt-send', '', draft.id ? 'Save' : 'Post', true)}
      </div>`));
    drawPreview();
  }

  E.onTyped('posts', (box, value) => {
    draft[box] = value;
    drawPreview();
  });

  async function sendDraft(button) {
    const { id, channel, title, text } = draft;
    R.doing(button, id ? 'Saving' : 'Posting');
    try {
      await send(B.pathOf(B.open().id, '/posts'), { post: id, channel, title, text });
      toast(id ? 'Post saved.' : 'Posted.', `In #${B.channelName(channel)}.`);
      draft = null;
      await B.reload();
    } catch (error) {
      B.failed(error);
    } finally {
      R.doing(button);
    }
  }

  B.page.addEventListener('click', ({ target }) => {
    const button = target.closest('button');
    if (button?.matches('[data-bt-post]')) {
      write({ id: '', channel: '', title: '', text: '' });
    }
    if (button?.matches('[data-bt-cancel]')) {
      write(null);
    }
    if (button?.matches('[data-bt-send]')) {
      sendDraft(button);
    }
  });

  B.pages.posts = {
    ...list,
    draw: (body) => {
      if (draft) {
        drawForm(body);
      } else {
        list.draw(body);
      }
    },
    isWriting: () => Boolean(draft),
    forget: () => {
      draft = null;
    },
  };
})();
