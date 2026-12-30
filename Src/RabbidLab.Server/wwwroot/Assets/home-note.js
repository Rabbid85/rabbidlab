// Overview: the note, only for the one who writes it. it saves by itself
(() => {
  const R = window.RabbidLab;
  const O = R.overview;

  const SAVE_AFTER = 900;

  let note = '';
  let saved = ''; // as the server has it
  let timer = 0;

  async function save() {
    clearTimeout(timer);
    if (note === saved) {
      return;
    }
    const text = note;
    try {
      await R.send('/api/me/dashboard/note', { text });
      saved = text;
    } catch (error) {
      R.toast('The note was not saved.', error.message, { tone: 'warn' });
    }
  }

  function makeField(element) {
    element.innerHTML = '<textarea class="hm-note" rows="4" maxlength="5000" aria-label="Note"'
      + ' placeholder="Only you see what you write here."></textarea>';
    const field = element.firstChild;
    field.addEventListener('input', () => {
      note = field.value;
      clearTimeout(timer);
      timer = setTimeout(save, SAVE_AFTER);
    });
    field.addEventListener('blur', save);
  }

  function draw() {
    const place = O.find('note');
    if (!place) {
      return;
    }
    const { element } = place;
    const { preview } = R.me();
    if (preview) {
      const words = preview.role ? 'Everyone writes their own note here.' : `Only ${preview.name} can read this note.`;
      O.write(element, O.none(words));
      return;
    }

    if (!element.firstChild) {
      makeField(element);
    }
    if (element.firstChild !== document.activeElement) {
      element.firstChild.value = note;
    }
  }

  // not over something that isn't saved yet
  O.showNote = (text) => {
    if (note === saved) {
      // null in a preview
      note = text || '';
      saved = note;
      draw();
    }
  };

  O.parts.note = {
    title: 'Note',
    icon: 'edit',
    about: 'Your own text',
    group: 'Overview',
    can: () => true,
    draw,
    peek() {
      if (R.me().preview) {
        return 'Everyone writes their own note here.';
      }
      const lines = note.trim() ? note.trim().split('\n') : [];
      return O.firstThree(lines, (line) => ['', line, ''], 'Only you see what you write here.');
    },
  };
})();
