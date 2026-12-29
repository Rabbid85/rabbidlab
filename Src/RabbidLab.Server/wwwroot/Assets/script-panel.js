// Automation, Scripts: one script in the side panel, with who may run it
(() => {
  const R = window.RabbidLab;
  const D = R.devices;
  const { esc, svg, send, toast, sure, panel, has, oops, qa, head, section, listed } = R;
  const { LEVEL, levelName, categoryNames, canEditIn } = D.scripts;

  let script = null;

  const isMany = () => script.categories.length > 1;
  const isBelow = (level) => script.level < level;

  // --- drawing ---
  function menuButton(attribute, label, problem = '') {
    const disabled = problem ? ` disabled data-tip="${esc(problem)}"` : '';
    return `
      <button type="button" class="pp-lv sc-box" ${attribute} aria-haspopup="menu" aria-expanded="false"${disabled}>
        <span class="ell">${esc(label)}</span>${svg('chevron-down')}
      </button>`;
  }

  // "Network gives", "Network and Printing give"
  const categoriesGive = () => `${listed(script.categories)} ${isMany() ? 'give' : 'gives'}`;

  function sameAsLabel() {
    return `Same as its ${isMany() ? 'categories' : 'category'}, ${listed(script.categories)}`;
  }

  function roleHtml(role) {
    const from = role.fixed ? 'Always everything' : `${categoriesGive()} it ${levelName(role.categories).toLowerCase()}`;
    const level = role.manage
      ? menuButton(`data-sc-rlv="${esc(role.id)}"`, levelName(role.level))
      : `<span class="sc-said">${esc(levelName(role.level))}</span>`;

    return `
      <div class="pp-gl">
        <span class="pp-two">
          <b>${esc(role.name)}</b>
          <small>${esc(from)}</small>
        </span>
        ${level}
      </div>`;
  }

  function rolesHtml() {
    if (!script.roles) {
      return `<p class="dw-how">${esc(D.scripts.whoCanRun(script))}.</p>`;
    }

    const canManage = script.roles.some((role) => role.manage);
    const mode = canManage ? `<div class="sc-set">${menuButton('data-sc-mode', script.own ? 'Its own' : sameAsLabel())}</div>` : '';
    if (!script.own) {
      return `${mode}<p class="dw-how">${esc(`${D.scripts.whoCanRun(script)}, as ${categoriesGive()} them.`)}</p>`;
    }

    const administrator = { name: 'Administrator', fixed: true, level: LEVEL.delete };
    return `
      ${mode}
      <div class="pp-access">${[administrator, ...script.roles].map(roleHtml).join('')}</div>
      <p class="dw-how">These levels are its own: a change to ${esc(listed(script.categories))} does not change them.</p>`;
  }

  function categoryNote() {
    const categories = listed(script.categories);
    if (script.own) {
      return `It is listed under ${categories}. Its own levels decide who runs it.`;
    }
    if (isMany()) {
      const every = script.categories.length === 2 ? 'both' : 'all of';
      return `A role needs access to ${every} ${categories} to run it.`;
    }
    return `Roles with access to ${categories} can run it.`;
  }

  function categoriesHtml() {
    const problem = isBelow(LEVEL.edit) ? 'Your roles cannot move this script' : '';
    return `
      <div class="sc-set">${menuButton('data-sc-cats', script.categories.join(' · '), problem)}</div>
      <p class="dw-how">${esc(categoryNote())}</p>`;
  }

  function buttonsHtml() {
    let problem = '';
    if (script.builtIn) {
      problem = 'Built-in scripts cannot be edited. Duplicate it to make an editable copy.';
    } else if (isBelow(LEVEL.edit)) {
      problem = 'Your roles cannot edit this script';
    }

    const canDelete = !script.builtIn && !isBelow(LEVEL.delete);
    return `
      <div class="dw-bar">
        ${R.editButton('data-sc-edit', problem)}
        ${qa('data-sc-run', 'right', 'Run…')}
        ${D.scripts.canCopy(script) ? qa('data-sc-copy', 'copy', 'Duplicate') : ''}
        ${canDelete ? qa('data-sc-del', 'trash', 'Delete') : ''}
      </div>`;
  }

  function jobHtml(name) {
    return `
      <div class="mrow">
        <span class="pic small">${svg('history')}</span>
        <div class="two"><b>${esc(name)}</b></div>
      </div>`;
  }

  const sentence = (text) => `<p class="dw-how">${esc(text)}</p>`;
  const codeBox = (text) => `<pre class="code-box">${esc(text)}</pre>`;

  function open(found) {
    script = found;
    const { options, jobs, text } = script;
    const isHidden = text === null || text === undefined;
    const about = `${D.languages[script.language]} · time limit ${script.minutes} minutes`;

    const parts = [
      head('code', script.name, about),
      buttonsHtml(),
      script.builtIn && sentence(`Built into ${R.app()}. Duplicate it to make an editable copy.`),
      script.about && section('About', sentence(script.about)),
      options.length && section('Options', sentence(`${listed(options.map((option) => option.label))}. They are set when the script runs.`)),
      section(isMany() ? 'Categories' : 'Category', categoriesHtml()),
      section('Allowed roles', rolesHtml()),
      section('Script', isHidden ? sentence('Your roles run this script without seeing what is in it.') : codeBox(text)),
      jobs.length && section(`Used by jobs <small>${jobs.length}</small>`, `<div class="dw-list">${jobs.map(jobHtml).join('')}</div>`),
      R.modified(script.changed, script.by),
    ];

    panel.body.innerHTML = parts.filter(Boolean).join('');
    panel.open('devices', `script:${script.id}`);
    D.mark();
  }

  // --- changing it ---
  async function change(path, body, title, detail = '') {
    const { id } = script;

    try {
      await send(`/api/devices/scripts/${encodeURIComponent(id)}/${path}`, body);
      await D.scripts.load();
    } catch (error) {
      oops(error);
      return;
    }

    const now = D.scripts.find(id);
    if (now && panel.shows('devices', `script:${id}`)) {
      open(now);
    }
    toast(title, detail || (now ? `Who may run it: ${D.scripts.whoCanRun(now)}.` : 'Your roles no longer run it.'));
  }

  function moveTo(categories) {
    return change('categories', { categories }, `${script.name} is in ${listed(categories)}.`);
  }

  function pickCategories(button) {
    const items = categoryNames().map((name) => {
      const isIn = script.categories.includes(name);
      const isLast = isIn && !isMany();
      return {
        act: name,
        label: name,
        on: isIn,
        hint: canEditIn(name) ? '' : 'Not your roles\'',
        disabled: isLast || !canEditIn(name),
      };
    });
    if (D.scripts.canAddCategory()) {
      items.unshift({ act: '+new', label: 'New category…' }, '-');
    }

    R.actions.open(button, {
      items,
      pick: (name) => {
        if (name === '+new') {
          D.scripts.newCategory((made) => moveTo([...script.categories, made]));
        } else {
          moveTo(D.scripts.toggleCategory(script.categories, name));
        }
      },
    });
  }

  function pickMode(button) {
    const { own } = script;

    R.actions.open(button, {
      items: [
        { act: 'same', label: sameAsLabel(), hint: own ? '' : 'Now', disabled: !own },
        { act: 'own', label: 'Its own', hint: own ? 'Now' : 'A level for each role', disabled: own },
      ],
      pick: (act) => {
        if (act === 'own') {
          change('own', { own: true }, `${script.name} has its own levels now.`, `Every role starts with what ${categoriesGive()} it.`);
        } else {
          change('own', { own: false }, `${script.name} follows ${listed(script.categories)} again.`);
        }
      },
    });
  }

  function pickLevel(button) {
    const role = script.roles.find((r) => r.id === button.dataset.scRlv);

    const items = D.scripts.levelNames().map((label, level) => {
      const isNow = level === role.level;
      const isTooHigh = isBelow(level);
      const reason = isTooHigh ? 'Above your own' : '';
      return { act: String(level), label, hint: isNow ? 'Now' : reason, disabled: isNow || isTooHigh };
    });

    R.actions.open(button, {
      items,
      pick: (level) => change('level', { role: role.id, level: Number(level) }, `${role.name}: ${levelName(level)} for ${script.name}.`),
    });
  }

  function deleteScript() {
    const { id, name } = script;

    sure(`Delete ${name}?`, 'The script is removed from the library. Past jobs keep a copy of what they ran.', 'Delete', async () => {
      try {
        await send(`/api/devices/scripts/${encodeURIComponent(id)}/delete`);
        panel.close();
        await D.scripts.load();
        toast('Script deleted.', name);
      } catch (error) {
        oops(error);
      }
    });
  }

  const ACTIONS = {
    '[data-sc-edit]': () => D.scripts.edit(script),
    '[data-sc-copy]': () => D.scripts.edit(script, true),
    '[data-sc-run]': () => D.runScripts([script.id]),
    '[data-sc-del]': deleteScript,
    '[data-sc-cats]': pickCategories,
    '[data-sc-mode]': pickMode,
    '[data-sc-rlv]': pickLevel,
  };

  panel.el.addEventListener('click', (event) => {
    if (!script || !panel.shows('devices', `script:${script.id}`)) {
      return;
    }

    for (const [selector, action] of Object.entries(ACTIONS)) {
      const button = event.target.closest(selector);
      if (button) {
        action(button);
        return;
      }
    }
  });

  D.scripts.open = open;
})();
