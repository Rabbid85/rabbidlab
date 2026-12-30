// A search box with a list under it: type, and what the server finds drops down to pick from.
(() => {
  const R = window.RabbidLab;
  const { esc } = R;

  // one line of the list: a picture, a name and a detail
  function option(attributes, picture, name, detail) {
    return `
      <button type="button" class="opt"${attributes}>
        ${picture}
        <span class="t">
          <b>${esc(name)}</b>
          <span>${esc(detail || '')}</span>
        </span>
      </button>`;
  }

  function note(text) {
    return `<p class="drop-note">${esc(text)}</p>`;
  }

  // host has the box ([data-find]) and the list ([data-drop]), and draw(item, index) gives each line its data-pick
  function dropdown(host, { find, draw, pick, none = 'No results found.' }) {
    let timer = null;
    let found = [];
    let newest = 0;

    function list() {
      return host.querySelector('[data-drop]');
    }

    function hideList() {
      const box = list();
      if (box) {
        box.hidden = true;
      }
    }

    async function search(text, mine) {
      let html;
      try {
        const answer = await find(text);
        if (mine !== newest) {
          return;
        }
        found = Array.isArray(answer) ? answer : answer.items;
        html = (answer.note ? note(answer.note) : '') + (found.map(draw).join('') || note(none));
      } catch (error) {
        html = note(error.message);
      }

      // looked up again, the card may have been drawn anew meanwhile
      const box = list();
      if (mine === newest && box) {
        box.innerHTML = html;
        box.hidden = false;
      }
    }

    host.addEventListener('input', (event) => {
      if (!event.target.matches('[data-find]')) {
        return;
      }

      clearTimeout(timer);
      newest += 1;
      const mine = newest;
      timer = setTimeout(() => {
        const text = event.target.value.trim();
        if (text) {
          search(text, mine);
        } else {
          hideList();
        }
      }, 250);
    });

    host.addEventListener('click', (event) => {
      const line = event.target.closest('[data-pick]');
      if (!line || !host.contains(line)) {
        return;
      }

      const item = found[Number(line.dataset.pick)];
      const box = host.querySelector('[data-find]');
      if (box) {
        box.value = '';
      }
      hideList();
      newest += 1;
      if (item) {
        pick(item);
      }
    });
  }

  Object.assign(R, { option, dropdown });
})();
