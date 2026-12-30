// the Notes tab on computers, AD objects and GPOs
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, get, send, toast, noteText, noteEditor, panel } = R;

  const MOST_VIEWS = 12;
  const FRESH_FOR = 20000;

  // one per thing with notes, by seat:{id}, ad:{SID} or gpo:{id}
  const items = new Map();

  function itemFor(on) {
    if (!items.has(on)) {
      items.set(on, {
        on,
        name: '',
        notes: null,
        problem: '',
        askedAt: 0,
        reads: 0,
        redrawTabs: null,
        view: null, // kept while the panel is redrawn, there can be a half-written note in it
      });
    }
    return items.get(on);
  }

  function ago(time) {
    const seconds = (Date.now() - new Date(time)) / 1000;
    if (seconds < 60) {
      return 'Just now';
    }
    if (seconds < 3600) {
      return `${Math.floor(seconds / 60)} min ago`;
    }
    return seconds < 86400 ? `${Math.floor(seconds / 3600)} h ago` : R.daysAgo(time);
  }

  // --- reading ---
  const answerOf = (item) => ({ on: item.on, notes: item.notes, problem: item.problem });

  async function read(item) {
    item.reads += 1;
    item.askedAt = Date.now();
    const turn = item.reads;
    let answer;
    try {
      answer = { on: item.on, notes: await get(`/api/notes?on=${encodeURIComponent(item.on)}`), problem: '' };
    } catch (error) {
      // what we have beats an error
      answer = { on: item.on, notes: item.notes, problem: item.notes ? '' : error.message };
    }

    // asked again since, that answer is the one to show
    if (turn !== item.reads) {
      return answerOf(item);
    }
    return answer;
  }

  function show(answer) {
    const item = itemFor(answer.on);
    const before = count(item);
    item.notes = answer.notes;
    item.problem = answer.problem;

    if (item.view) {
      drawList(item);
    }
    if (count(item) !== before) {
      item.redrawTabs?.();
    }
  }

  const load = async (item) => show(await read(item));

  const count = (item) => {
    if (item.notes) {
      return item.notes.length;
    }
    return item.problem ? '–' : '';
  };

  // --- the tab ---
  function makeView(item) {
    const element = document.createElement('section');
    element.className = 'dw-sec notes';
    element.innerHTML = `
      <div class="dw-sec-head">
        <h3>Notes <small data-notes-count></small></h3>
        <label class="side-find notes-find" hidden>
          <svg><use href="#i-search"/></svg>
          <input type="search" placeholder="Search notes" aria-label="Search notes" autocomplete="off" spellcheck="false">
        </label>
      </div>
      <div class="note-new"></div>
      <div class="note-list"></div>`;

    const adding = noteEditor({
      placeholder: 'Add a note…',
      foot: `
        <span class="note-keys">Ctrl+Enter to add</span>
        <button type="button" class="primary" data-note-submit>Add note</button>`,
      submit: () => add(item),
    });
    element.querySelector('.note-new').append(adding.element);

    const view = {
      element,
      list: element.querySelector('.note-list'),
      find: element.querySelector('.notes-find input'),
      adding,
      editing: null, // { id, card, editor }
      focused: null,
    };

    view.find.addEventListener('input', () => drawList(item));
    view.list.addEventListener('click', (event) => {
      const card = event.target.closest('[data-note]');
      const note = item.notes?.find((n) => n.id === card?.dataset.note);
      if (!note) {
        return;
      }

      if (event.target.closest('[data-note-edit]')) {
        startEdit(item, note, card);
      } else if (event.target.closest('[data-note-delete]')) {
        askDelete(item, note);
      }
    });

    // the panel takes the focus away when it redraws, remember where it was
    element.addEventListener('focusin', (event) => {
      view.focused = event.target;
    });
    element.addEventListener('focusout', () => setTimeout(() => {
      if (element.isConnected) {
        view.focused = element.contains(document.activeElement) ? document.activeElement : null;
      }
    }));
    return view;
  }

  function noteCard(note) {
    const changed = `<span class="note-when" data-tip="Edited ${esc(R.when(note.changed))}">· edited</span>`;
    const edit = `
      <button type="button" class="at-more note-x" data-note-edit data-tip="Edit note" aria-label="Edit note">${svg('edit')}</button>`;
    const remove = `
      <button type="button" class="at-more note-x" data-note-delete data-tip="Delete note" aria-label="Delete note">${svg('trash')}</button>`;

    const card = document.createElement('article');
    card.className = 'note';
    card.dataset.note = note.id;
    card.innerHTML = `
      <div class="note-top">
        <span class="pic note-pic">${esc(R.initials(note.by))}</span>
        <b class="ell">${esc(R.personName(note.by))}</b>
        <span class="note-when" data-tip="${esc(R.when(note.at))}">${esc(ago(note.at))}</span>
        ${note.changed ? changed : ''}
        <span class="grow"></span>
        ${note.mine ? edit : ''}
        ${note.canDelete ? remove : ''}
      </div>
      <div class="note-body"></div>`;
    card.querySelector('.note-body').append(noteText.build(note.text));
    return card;
  }

  function drawList(item) {
    const { element, list, find } = item.view;
    const notes = item.notes || [];
    element.querySelector('[data-notes-count]').textContent = notes.length ? notes.length.toLocaleString() : '';
    element.querySelector('.notes-find').hidden = notes.length < 2;

    if (!item.notes) {
      if (item.problem) {
        list.innerHTML = `<p class="hint problem">${esc(item.problem)}</p>`;
      } else if (!list.firstChild) {
        R.skeleton(list, 'rows', 2);
      }
      return;
    }

    const words = find.value.trim().toLowerCase();
    const matches = notes.filter((n) => !words || `${R.personName(n.by)} ${noteText.plain(n.text)}`.toLowerCase().includes(words));

    if (!matches.some((n) => n.id === item.view.editing?.id)) {
      item.view.editing = null;
    }

    if (!matches.length) {
      list.innerHTML = R.none(notes.length ? 'No notes match the search.' : 'No notes yet.');
      return;
    }

    // the one being edited stays the same element, the typing is in it
    const { editing } = item.view;
    list.replaceChildren(...matches.map((n) => (n.id === editing?.id ? editing.card : noteCard(n))));
  }

  // --- add, edit, delete ---
  async function add(item) {
    const { adding } = item.view;
    if (adding.submitButton.disabled) {
      return;
    }

    R.doing(adding.submitButton, 'Adding');
    try {
      await send('/api/notes', { on: item.on, text: adding.text(), name: item.name });
      R.doing(adding.submitButton);
      adding.fill('');
    } catch (error) {
      R.doing(adding.submitButton);
      toast('Could not add the note.', error.message, { tone: 'warn' });
      return;
    }
    await load(item);
  }

  function startEdit(item, note, card) {
    const { view } = item;
    stopEdit(item);

    const editor = noteEditor({
      foot: `
        <button type="button" data-note-cancel>Cancel</button>
        <button type="button" class="primary" data-note-submit>Save</button>`,
      submit: () => save(item),
      cancel: () => stopEdit(item),
    });
    editor.fill(note.text);

    // stopEdit draws the list again when another note was open
    const target = card.isConnected ? card : view.list.querySelector(`[data-note="${CSS.escape(note.id)}"]`);
    target.querySelector('.note-body').replaceChildren(editor.element);
    for (const button of target.querySelectorAll('.note-x')) {
      button.hidden = true;
    }
    view.editing = { id: note.id, card: target, editor };
    editor.focusEnd();
  }

  function stopEdit(item) {
    if (item.view.editing) {
      item.view.editing = null;
      drawList(item);
    }
  }

  async function save(item) {
    const { id, editor } = item.view.editing;
    if (editor.submitButton.disabled) {
      return;
    }

    R.doing(editor.submitButton, 'Saving');
    try {
      await send(`/api/notes/${encodeURIComponent(id)}`, { text: editor.text(), name: item.name });
    } catch (error) {
      R.doing(editor.submitButton);
      toast('Could not save the note.', error.message, { tone: 'warn' });
      return;
    }

    await load(item);
    stopEdit(item);
  }

  function askDelete(item, note) {
    const lead = note.mine
      ? 'The note is deleted for all users.'
      : `This note was written by ${R.personName(note.by)}. It is deleted for all users.`;

    R.sure('Delete this note?', lead, 'Delete', async () => {
      try {
        await send(`/api/notes/${encodeURIComponent(note.id)}/delete`, { name: item.name });
      } catch (error) {
        toast('Could not delete the note.', error.message, { tone: 'warn' });
        return;
      }
      await load(item);
      toast('Note deleted.', item.name);
    });
  }

  // --- putting it in the panel ---
  const shownItem = () => {
    const host = panel.el.open ? panel.body.querySelector('[data-notes-host]') : null;
    return host ? itemFor(host.dataset.notesHost) : null;
  };

  const live = R.live({
    page: () => !!shownItem(),
    every: 30000,
    read: () => {
      const item = shownItem();
      return Date.now() - item.askedAt < FRESH_FOR ? answerOf(item) : read(item);
    },
    now: () => (shownItem() ? answerOf(shownItem()) : null),
    draw: show,
  });

  function dropOldViews(newest) {
    const others = [...items.values()].filter((item) => item.view && item !== newest);
    for (const item of others.slice(0, 1 - MOST_VIEWS)) {
      item.view = null;
    }
  }

  function putInPanel() {
    const host = panel.body.querySelector('[data-notes-host]');
    if (!host) {
      return;
    }

    const item = itemFor(host.dataset.notesHost);
    if (item.view && host.firstChild === item.view.element) {
      return;
    }

    if (!item.view) {
      item.view = makeView(item);
      dropOldViews(item);
    }

    const { view } = item;
    const { focused } = view;
    host.replaceChildren(view.element);
    drawList(item);
    if (focused && document.activeElement === document.body) {
      returnFocus(view, focused);
    }

    live.now();
  }

  function returnFocus(view, focused) {
    const editor = [view.adding, view.editing?.editor].find((e) => e?.editable === focused);
    if (editor) {
      editor.restoreCaret();
    } else {
      focused.focus();
    }
  }

  // the pages draw their panels as html, so wait for the empty host to show up
  new MutationObserver(putInPanel).observe(panel.body, { childList: true, subtree: true });

  R.notesTab = {
    // '' until they're read, redrawTabs is called when the number changes
    count(on, redrawTabs) {
      const item = itemFor(on);
      item.redrawTabs = redrawTabs;
      if (!item.reads) {
        load(item);
      }
      return count(item);
    },

    pane(on, name) {
      itemFor(on).name = name || '';
      return `<div class="notes-host" data-notes-host="${esc(on)}"></div>`;
    },
  };

  D.addTab({
    key: 'notes',
    label: 'Notes',
    can: () => true,
    count: (computer) => {
      const number = R.notesTab.count(`seat:${computer.id}`, () => D.panelAgain());
      return number === '' ? null : number;
    },
    draw: (computer) => R.notesTab.pane(`seat:${computer.id}`, computer.computer),
  });
})();
