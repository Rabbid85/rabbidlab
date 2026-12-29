// Files and Registry: a tree on the left, what's in the open folder on the right
(() => {
  const R = window.RabbidLab;
  const T = R.tools;
  const { $, esc, svg } = R;

  // root is the top of the tree, its path is an empty string
  // parentOf, branchesOf(path, answer), draw(answer) and foot(answer) say what's different
  function addTree(tool) {
    const { id, name, icon, permission, root, parentOf } = tool;
    let state = null;

    const answerFor = (path) => state.answers.get(path);

    function reset() {
      state = { path: '', answers: new Map(), opened: new Set(), problem: '' };
      tool.reset();
    }

    // --- reading ---
    async function load(path) {
      const reading = state;
      let answer = null;

      try {
        answer = await T.computer().get(`${id}?path=${encodeURIComponent(path)}`);
        // it answers with the real name, whatever case was typed
        reading.answers.set(path && (answer.path || path), answer);
        reading.problem = path === reading.path ? '' : reading.problem;
      } catch (error) {
        reading.problem = path === reading.path ? error.message : reading.problem;
      }

      draw();
      return answer;
    }

    function openDownTo(path) {
      for (let folder = path; folder; folder = parentOf(folder)) {
        state.opened.add(folder);
      }
    }

    // the folders above it aren't always read yet, and the tree needs them
    function unreadAbove(path) {
      const unread = [];
      for (let folder = parentOf(path); folder; folder = parentOf(folder)) {
        if (!answerFor(folder)) {
          unread.push(folder);
        }
      }
      return unread;
    }

    async function open(path) {
      const reading = state;
      state.path = path;
      state.problem = '';
      openDownTo(path);
      tool.opened();
      draw();

      const [answer] = await Promise.all([path, ...unreadAbove(path)].map(load));
      if (!answer?.path || state !== reading || state.path !== path || answer.path === path) {
        return;
      }
      state.path = answer.path;
      openDownTo(answer.path);
      draw();
    }

    // --- drawing ---
    function branchHtml(branch, depth) {
      const isOpen = state.opened.has(branch.path);
      const tip = branch.tip ? ` data-tip="${esc(branch.tip)}"` : '';
      const arrow = branch.isEmpty ? ' disabled>' : `>${svg('right')}`;
      const looks = [branch.path === state.path && 'on', branch.isDim && 'dim'].filter(Boolean).join(' ');
      const menu = `
        <button type="button" class="tools-km" data-tree-menu="${esc(branch.path)}" data-tip="Actions"
          aria-label="Actions for ${esc(branch.label)}" aria-haspopup="menu">${svg('dots')}</button>`;

      return `
        <div class="tools-node ${looks}" data-d="${Math.min(depth, 9)}">
          <button type="button" class="tools-tw" data-tree-toggle="${esc(branch.path)}" aria-expanded="${isOpen}"
            aria-label="${isOpen ? 'Collapse' : 'Expand'} ${esc(branch.label)}"${arrow}</button>
          <button type="button" class="tools-tn" data-tree-open="${esc(branch.path)}"${tip}>
            ${svg(branch.icon)}<span>${esc(branch.label)}</span>
          </button>
          ${tool.openTreeMenu && !branch.isDim ? menu : ''}
        </div>
        ${isOpen ? branchesHtml(branch.path, depth + 1) : ''}`;
    }

    function branchesHtml(path, depth) {
      const answer = answerFor(path);
      return answer ? tool.branchesOf(path, answer).map((branch) => branchHtml(branch, depth)).join('') : '';
    }

    function treeHtml() {
      return `
        <button type="button" class="tools-tn tools-root${state.path ? '' : ' on'}" data-tree-open="">
          ${svg('monitor')}<span>${root}</span>
        </button>
        ${branchesHtml('', 0)}`;
    }

    function draw() {
      if (!T.isShown(id)) {
        return;
      }

      const answer = answerFor(state.path);
      const box = $('tools-path');
      if (document.activeElement !== box) {
        box.value = state.path || root;
      }
      $('tools-up').disabled = !state.path;
      $('tools-tree').innerHTML = treeHtml();
      $('tools-foot').textContent = tool.foot(state.path && answer);

      if (answer) {
        tool.draw(state.path, answer);
      } else {
        T.waitOrProblem(state.problem);
      }
    }

    function mount(pane) {
      pane.innerHTML = `
        <div class="fbar tools-bar">
          <button type="button" class="icon tools-up" id="tools-up" data-tip="${tool.upLabel}" aria-label="${tool.upLabel}">
            ${svg('arrow-up')}
          </button>
          <form class="fcombo tools-path" id="tools-go">
            <input id="tools-path" autocomplete="off" spellcheck="false" aria-label="${tool.pathLabel}">
          </form>
          ${tool.buttons}
        </div>
        <div class="tools-split">
          <nav class="tools-tree" id="tools-tree" aria-label="${tool.treeLabel}"></nav>
          <div class="tools-in">${T.LIST_BOX}</div>
        </div>
        <p class="tools-foot" id="tools-foot"></p>`;

      pane.addEventListener('click', clicked);
      $('tools-go').addEventListener('submit', submitted);
      tool.mounted(pane);

      draw();
      start();
    }

    async function start() {
      if (answerFor('')) {
        load(state.path);
        return;
      }

      const reading = state;
      const answer = await load('');
      if (answer && state === reading && !state.path) {
        open(tool.startAt(answer));
      }
    }

    // --- clicks ---
    async function submitted(event) {
      event.preventDefault();
      const typed = $('tools-path').value.trim().replaceAll('/', '\\');
      $('tools-path').blur();

      const path = await tool.pathFrom(typed);
      if (path === null) {
        draw();
        return;
      }
      open(path);
    }

    function toggle(path) {
      if (state.opened.has(path)) {
        state.opened.delete(path);
      } else {
        state.opened.add(path);
        if (!answerFor(path)) {
          load(path);
        }
      }
      draw();
    }

    function clicked(event) {
      const on = (selector) => event.target.closest(selector);

      if (on('[data-tree-toggle]')) {
        toggle(on('[data-tree-toggle]').dataset.treeToggle);
      } else if (on('[data-tree-menu]')) {
        const button = on('[data-tree-menu]');
        tool.openTreeMenu(button, button.dataset.treeMenu);
      } else if (on('[data-tree-open]')) {
        const path = on('[data-tree-open]').dataset.treeOpen;
        if (!tool.isLocked?.(path)) {
          open(path);
        }
      } else if (on('#tools-up')) {
        open(parentOf(state.path));
      }
    }

    T.add({ id, name, icon, permission, mount, reset });

    return {
      open,
      load,
      draw,
      answerFor,
      path: () => state.path,
      // only while the same computer is open
      reload: (computer, path) => (computer.isOpen() ? load(path) : null),
    };
  }

  T.addTree = addTree;
})();
