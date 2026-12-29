// the Tools tab in a computer's panel. every tool has its own file and adds itself here
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, svg, get, send, toast, has, panel, section } = R;

  const RETRY = 12000;
  const UNITS = [
    [2 ** 40, 'TB', 1],
    [2 ** 30, 'GB', 1],
    [2 ** 20, 'MB', 1],
    [2 ** 10, 'KB', 0],
  ];

  const tools = []; // in the order their scripts load
  let computer = null;
  let openTool = null;

  // keep this one for a whole job, the panel can be on another computer before it ends
  function connect(row) {
    const url = (path) => `/api/clients/${encodeURIComponent(row.id)}/tools/${path}`;
    const users = () => D.computers().find((other) => other.id === row.id)?.user || '';

    return {
      id: row.id,
      name: row.computer,
      url,
      get: (path) => get(url(path)),
      send: (path, body) => send(url(path), body),
      isOpen: () => computer.id === row.id,
      users: () => users().split(',').map((user) => user.trim()).filter(Boolean),
    };
  }

  function isShown(id) {
    return openTool?.id === id && panel.shows('seats', computer.id) && !!$('tools-pane');
  }

  // --- the tab ---
  function refusedHtml(row) {
    const why = row.groupWhy ? ` (${row.groupWhy})` : '';
    const who = row.groupBy ? `, where ${row.groupBy} put it${why}` : '';
    const lead = `${row.computer} is in ${R.groups.name(row.group) || 'a group'}${who}. `
      + 'Your roles view the computers there. Tools take View and run.';

    return section(`${svg('lock')}Your roles cannot work on ${esc(row.computer)}`, `
      <p class="dw-how">${esc(lead)}</p>
      <p class="dw-how">You can still read its details, software, updates and activity.</p>`);
  }

  function drawTab(row) {
    const allowed = tools.filter((tool) => has(tool.permission));
    const usable = allowed.filter((tool) => D.reaches(tool.permission, row));
    if (!usable.length) {
      stop();
      return refusedHtml(row);
    }

    if (computer?.id !== row.id) {
      stop();
      computer = connect(row);
      openTool = usable[0];
      tools.forEach((tool) => tool.reset());
    }
    if (!usable.includes(openTool)) {
      openTool = usable[0];
    }

    const buttons = allowed.map((tool) => {
      const look = tool === openTool ? ' class="on"' : '';
      const refused = usable.includes(tool) ? '' : ' disabled data-tip="Past your level"';
      return `
        <button type="button" data-tool="${tool.id}"${look}${refused}>
          ${svg(tool.icon)}${tool.name}
        </button>`;
    });

    // the panel puts this on the page after we return
    queueMicrotask(mount);
    return `
      <div class="tools">
        <nav class="tools-nav" aria-label="Tools">${buttons.join('')}</nav>
        <div class="tools-pane" id="tools-pane"></div>
      </div>`;
  }

  function mount() {
    const pane = $('tools-pane');
    if (pane && !pane.firstChild) {
      openTool.mount(pane, computer);
    }
  }

  function stop() {
    openTool?.stop?.();
  }

  function show(tool) {
    stop();
    openTool = tool;

    for (const button of panel.body.querySelectorAll('[data-tool]')) {
      button.classList.toggle('on', button.dataset.tool === tool.id);
    }

    // a new one, so the last tool's clicks go with the old
    const pane = document.createElement('div');
    pane.id = 'tools-pane';
    pane.className = 'tools-pane';
    $('tools-pane').replaceWith(pane);
    mount();
  }

  D.addTab({
    key: 'tools',
    label: 'Tools',
    can: (row) => !row.server && row.approved && tools.some((tool) => has(tool.permission)),
    draw: drawTab,
    left: stop,
  });

  panel.el.addEventListener('click', (event) => {
    const button = event.target.closest('[data-tool]');
    if (button) {
      show(tools.find((tool) => tool.id === button.dataset.tool));
    }
  });
  panel.el.addEventListener('close', stop);

  // --- what the tools share ---
  // asks the computer again and again while the tool is on screen
  function poll({ tool, every, path, onAnswer, onProblem }) {
    let timer = 0;
    let isReading = false;

    function later(wait) {
      clearTimeout(timer);
      timer = setTimeout(read, wait);
    }

    async function read() {
      clearTimeout(timer);
      if (!isShown(tool) || document.hidden) {
        return;
      }
      if (isReading) {
        later(300);
        return;
      }

      const asked = computer;
      const askedPath = path();
      let answer = null;
      let problem = '';

      isReading = true;
      try {
        answer = await asked.get(askedPath);
      } catch (error) {
        problem = error.message;
      }
      isReading = false;

      // other computer or other filter by now
      if (asked !== computer || askedPath !== path()) {
        read();
        return;
      }

      if (problem) {
        onProblem(problem);
      } else {
        onAnswer(answer);
      }
      later(problem ? RETRY : every);
    }

    document.addEventListener('visibilitychange', read);

    return { read, later, stop: () => clearTimeout(timer) };
  }

  // a small window with your own fields. read gives the answer, undefined keeps it open
  function ask({ title, lead, fields, button, look = '', ready, read }) {
    return new Promise((resolve) => {
      let answer = null;
      const dialog = document.createElement('dialog');
      dialog.className = `dialog tools-ask ${look}`;
      dialog.innerHTML = `
        <h2>${esc(title)}</h2>
        <p class="dialog-lead">${esc(lead)}</p>
        ${fields}
        <div class="dialog-foot">
          <button type="button" data-ask="cancel">Cancel</button>
          <button type="button" class="primary" data-ask="go">${esc(button)}</button>
        </div>`;

      function finish() {
        const typed = read(dialog);
        if (typed === undefined) {
          return;
        }
        answer = typed;
        dialog.close();
      }

      dialog.addEventListener('click', (event) => {
        const pressed = event.target.closest('[data-ask]')?.dataset.ask;
        if (pressed === 'go') {
          finish();
        } else if (pressed === 'cancel') {
          dialog.close();
        }
      });
      dialog.addEventListener('keydown', (event) => {
        if (event.key === 'Enter' && event.target.tagName === 'INPUT') {
          event.preventDefault();
          finish();
        }
      });
      dialog.addEventListener('close', () => {
        dialog.remove();
        resolve(answer);
      });

      document.body.append(dialog);
      ready?.(dialog);
      dialog.showModal();

      const first = dialog.querySelector('input, textarea');
      first.focus();
      first.select();
    });
  }

  function askName({ title, lead, name, button }) {
    return ask({
      title,
      lead,
      button,
      fields: `
        <div class="form-in">
          <label for="tools-name">Name</label>
          <input class="ds-input" id="tools-name" autocomplete="off" spellcheck="false" maxlength="255">
        </div>`,
      ready: () => {
        $('tools-name').value = name;
      },
      read: () => $('tools-name').value.trim() || null,
    });
  }

  function failed(what, error) {
    if (!error.cancelled) {
      toast(what, error.message, { tone: 'warn' });
    }
  }

  // the first six, 900 of them won't fit in a window
  function firstNames(rows) {
    const names = rows.slice(0, 6).map((row) => row.name).join(', ');
    return rows.length > 6 ? `${names} and ${(rows.length - 6).toLocaleString()} more` : names;
  }

  function size(bytes) {
    const unit = UNITS.find(([least]) => bytes >= least);
    if (!unit) {
      return `${bytes} bytes`;
    }

    const [least, name, decimals] = unit;
    return `${(bytes / least).toFixed(decimals)} ${name}`;
  }

  R.tools = {
    add: (tool) => tools.push(tool),
    computer: () => computer,
    isShown,
    poll,
    ask,
    askName,
    failed,
    firstNames,
    size,
  };
})();
