// Automation, Scripts: the window that writes a script, and the one for a new category
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { $, esc, send, toast, panel, say, oops, options } = R;
  const { categoryNames, canEditIn } = D.scripts;

  const dialog = $('script-dialog');
  let editing = { id: '', language: 'powershell', categories: [] };

  // keeps them in the order of the list
  function toggleCategory(categories, name) {
    if (categories.includes(name)) {
      return categories.filter((category) => category !== name);
    }
    return categoryNames().filter((category) => category === name || categories.includes(category));
  }

  // --- drawing ---
  function drawLanguage() {
    R.press($('sc-lang'), 'lang', editing.language);
  }

  function categoryButton(name) {
    const isPressed = editing.categories.includes(name);
    const problem = canEditIn(name) ? '' : ' disabled data-tip="Your roles cannot add scripts here"';
    return `<button type="button" data-cat="${esc(name)}" aria-pressed="${isPressed}"${problem}>${esc(name)}</button>`;
  }

  function drawCategories() {
    const add = D.scripts.canAddCategory() ? '<button type="button" data-cat-new>New category…</button>' : '';
    $('sc-cats').innerHTML = add + categoryNames().map(categoryButton).join('');
  }

  function fillForm({ name = '', about = '', text = '', minutes = 10, language = 'powershell' }) {
    $('sc-name').value = name;
    $('sc-about').value = about || '';
    $('sc-text').value = text || '';
    $('sc-minutes').value = minutes;
    editing.language = language;
    drawLanguage();
  }

  function startCategories(script, isCopy) {
    if (script && !isCopy) {
      return [...script.categories];
    }
    const own = (script?.categories || []).filter(canEditIn);
    return own.length ? own : categoryNames().filter(canEditIn).slice(0, 1);
  }

  async function open(script, isCopy = false) {
    if (!D.scripts.all().length) {
      try {
        await D.scripts.load();
      } catch (error) {
        oops(error);
        return;
      }
    }

    editing = { id: script && !isCopy ? script.id : '', categories: startCategories(script, isCopy) };
    fillForm(script || {});
    if (isCopy) {
      $('sc-name').value = `${script.name} (copy)`.slice(0, 80);
    }
    drawCategories();

    const builtIn = D.scripts.all().filter((s) => s.builtIn).map((s) => [s.id, `${s.name} (${D.languages[s.language]})`]);
    $('sc-start').innerHTML = options([['', 'Blank script'], ...builtIn], '');
    $('sc-start-row').hidden = !!script;
    $('sc-title').textContent = editing.id ? 'Edit script' : 'New script';
    say('sc-problem', '');
    dialog.showModal();
    $('sc-name').focus();
  }

  async function save() {
    const script = {
      id: editing.id || null,
      name: $('sc-name').value,
      about: $('sc-about').value,
      language: editing.language,
      text: $('sc-text').value,
      minutes: Number($('sc-minutes').value) || 10,
      categories: editing.categories,
    };

    R.doing($('sc-save'), 'Saving');
    try {
      const { id } = await send('/api/devices/scripts', script);
      dialog.close();
      await D.scripts.load();
      toast(script.id ? 'Script saved.' : 'Script created.', script.name.trim());
      if (panel.is('devices') && D.scripts.find(id)) {
        D.scripts.open(D.scripts.find(id));
      }
    } catch (error) {
      if (!error.cancelled) {
        say('sc-problem', error.message);
      }
    }
    R.doing($('sc-save'));
  }

  // tab indents, Escape still closes the window
  function indentOnTab(event) {
    if (event.key !== 'Tab' || event.shiftKey || event.ctrlKey || event.altKey) {
      return;
    }
    event.preventDefault();
    const box = event.target;
    box.setRangeText('    ', box.selectionStart, box.selectionEnd, 'end');
  }

  $('sc-min').innerHTML = `${R.stepper('id="sc-minutes" min="1" max="240" value="10" aria-label="Minutes"')}<span>minutes</span>`;
  $('sc-text').addEventListener('keydown', indentOnTab);
  $('run-text').addEventListener('keydown', indentOnTab);
  $('sc-save').addEventListener('click', save);
  $('sc-cancel').addEventListener('click', () => dialog.close());

  $('sc-lang').addEventListener('click', (event) => {
    const button = event.target.closest('button');
    if (button) {
      editing.language = button.dataset.lang;
      drawLanguage();
    }
  });

  $('sc-start').addEventListener('change', () => {
    const script = D.scripts.find($('sc-start').value);
    if (script) {
      fillForm(script);
    }
  });

  $('sc-cats').addEventListener('click', (event) => {
    const button = event.target.closest('button');
    if (!button) {
      return;
    }

    if ('cat' in button.dataset) {
      editing.categories = toggleCategory(editing.categories, button.dataset.cat);
      drawCategories();
    } else {
      newCategory((name) => {
        editing.categories = toggleCategory(editing.categories, name);
        drawCategories();
      });
    }
  });

  // --- New category ---
  let categoryDialog = null;
  let afterCategory = null;

  function makeCategoryDialog() {
    categoryDialog = document.createElement('dialog');
    categoryDialog.className = 'dialog grp-new-dialog';
    categoryDialog.setAttribute('aria-labelledby', 'scn-title');
    categoryDialog.innerHTML = `
      <h2 id="scn-title">New category</h2>
      <p class="dialog-lead">
        Every role has its level for every category in it, until the category is set apart in the role.
      </p>
      <div class="form">
        <label for="scn-name">Name</label>
        <input id="scn-name" maxlength="40" autocomplete="off" placeholder="Printers, Onboarding, Lab">
      </div>
      <p class="hint problem" id="scn-problem" role="alert" hidden></p>
      <div class="dialog-foot">
        <button type="button" id="scn-cancel">Cancel</button>
        <button type="button" class="primary" id="scn-go">Create category</button>
      </div>`;
    document.body.append(categoryDialog);

    $('scn-cancel').addEventListener('click', () => categoryDialog.close());
    $('scn-go').addEventListener('click', createCategory);
    $('scn-name').addEventListener('input', () => {
      $('scn-go').disabled = !$('scn-name').value.trim();
    });
  }

  async function createCategory() {
    const name = $('scn-name').value.trim();

    R.doing($('scn-go'), 'Saving');
    try {
      await send('/api/devices/scripts/categories', { name });
      categoryDialog.close();
      await D.scripts.load();
      afterCategory(name);
    } catch (error) {
      say('scn-problem', error.message);
    }
    R.doing($('scn-go'));
  }

  function newCategory(then) {
    if (!categoryDialog) {
      makeCategoryDialog();
    }

    afterCategory = then;
    $('scn-name').value = '';
    $('scn-go').disabled = true;
    say('scn-problem', '');
    categoryDialog.showModal();
    $('scn-name').focus();
  }

  Object.assign(D.scripts, { edit: open, toggleCategory, newCategory });
})();
